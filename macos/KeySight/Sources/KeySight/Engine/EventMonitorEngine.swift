import AppKit
import ApplicationServices
import Carbon
import Foundation

/// Dual-path zero-conflict macOS input engine:
/// 1. Carbon `RegisterEventHotKey` global shortcuts (work 100% EVEN WITHOUT Accessibility permission!)
///    - ⌃⌥⌘/ : Toggle Pinned Context HUD
///    - ⌃⌥⌘L : Open Interactive Live Trainer Arena
///    - ⌃⌥⌘X : Toggle Spatial X-Ray On-UI Badges
///    - ⌃⌥⌘H : Toggle Always-On Pinned Practice Strip
/// 2. `CGEventTap` (auto-activates when Accessibility is trusted):
///    - Hold Left ⌘ (strictly Left ⌘ via NX_DEVICELCMDKEYMASK — zero collision with Right ⌘ Omni PTT!) -> Instant Context Peek
///    - Hold Left ⌥ (strictly Left ⌥ via NX_DEVICELALTKEYMASK — zero collision with Right ⌥ Hex Dictation!) -> Instant Spaceman/Option Peek
///    - Live Modifier-Hold Chord Ribbon (shows what keys do with currently held modifiers)
///    - Passive Real-World Shortcut Usage detector (never logs plain typing!)
///    - Mouse-to-Shortcut Coach (detects clicking an AXMenuItem or matched control that has a keyboard shortcut)
///    - Safe Trainer Arena key interception (swallows dangerous chords like ⌘W, ⌘Q, ⌃⌘Q while actively practicing!)
@MainActor
public final class EventMonitorEngine {
    public var onCarbonHotKey: ((UInt32) -> Void)?
    public var onHoldPeekStart: ((HoldPeekTrigger) -> Void)?
    public var onHoldPeekEnd: (() -> Void)?
    public var onPinPeekRequested: (() -> Void)?
    public var onHeldModifiersChanged: ((KeyModifiers) -> Void)?
    public var onTrainerModifiersChanged: ((KeyModifiers) -> Void)?
    public var onLiveKeyChordPressed: ((KeyModifiers, UInt16, String?) -> Void)?
    public var onMouseClickedAXElement: ((AXUIElement, CGPoint) -> Void)?
    public var onTrainerCapturedKey: ((KeyModifiers, UInt16, String?) -> Bool)?
    /// Returns true only while the trainer window is key and KeySight is the active app. Trainer capture
    /// never swallows a key unless this gate passes, so a trainer that never got focus cannot eat keystrokes.
    public var trainerCaptureGate: (() -> Bool)?
    /// Returns true if a mouse-down at the given CGEvent screen point (top-left origin) should NOT cancel Hold-Peek (e.g. clicking the Pin button inside the HUD).
    public var shouldIgnoreMouseDownAtPoint: ((CGPoint) -> Bool)?

    public enum HoldPeekTrigger: Sendable {
        case leftCommand
        case leftOption
    }

    // Settings mirrored for low-latency event tap checks
    public var holdLeftCmdEnabled: Bool = true
    public var holdLeftCmdDelay: Double = 0.55
    public var holdLeftOptEnabled: Bool = true
    public var holdLeftOptDelay: Double = 0.65
    public var liveModifierRibbonEnabled: Bool = true
    public var mouseCoachEnabled: Bool = false {
        didSet {
            if oldValue != mouseCoachEnabled && isEventTapActive {
                reconfigureTapMode()
            }
        }
    }
    public var isTrainerCapturing: Bool = false {
        didSet {
            if oldValue != isTrainerCapturing && isEventTapActive {
                reconfigureTapMode()
            }
        }
    }
    private var tapIsActiveFilter: Bool = false
    private var tapIncludesMouseUp: Bool = false
    private let mouseCoachQueue = DispatchQueue(label: "us.thisness.keysight.mousecoach", qos: .utility)
    private var lastMouseCoachAtNs: UInt64 = 0

    // Carbon HotKey IDs
    public static let hkToggleHUD: UInt32      = 101 // ⌃⌥⌘/
    public static let hkOpenTrainer: UInt32    = 102 // ⌃⌥⌘L
    public static let hkToggleXRay: UInt32     = 103 // ⌃⌥⌘X
    public static let hkToggleStrip: UInt32    = 104 // ⌃⌥⌘H
    public static let hkKeychronStudio: UInt32 = 105 // ⌃⌥⌘G

    private var carbonHotKeyRefs: [EventHotKeyRef] = []
    private var carbonHandlerRef: EventHandlerRef?

    private var eventTap: CFMachPort?
    private var runLoopSource: CFRunLoopSource?
    private var accessibilityPollTimer: Timer?
    private var isStarted = false
    public private(set) var isEventTapActive: Bool = false

    // State machine for strict Left-⌘ / Left-⌥ hold detection
    private enum HoldState {
        case idle
        case pending(HoldPeekTrigger)
        case active(HoldPeekTrigger)
        case chordIgnored

        var isActive: Bool {
            if case .active = self { return true }
            return false
        }
    }
    private var holdState: HoldState = .idle {
        didSet {
            if oldValue.isActive != holdState.isActive && isEventTapActive {
                reconfigureTapMode()
            }
        }
    }
    private var holdTimer: Timer?
    private var ribbonTimer: Timer?
    private var lastReportedHeldMods: KeyModifiers = []

    // Global static pointer for Carbon C callback
    private static weak var sharedInstance: EventMonitorEngine?

    public init() {
        EventMonitorEngine.sharedInstance = self
    }

    public func start() {
        isStarted = true
        registerCarbonHotKeys()
        tryStartEventTap()
        startAccessibilityWatcher()
    }

    public func stop() {
        isStarted = false
        unregisterCarbonHotKeys()
        stopEventTap()
        accessibilityPollTimer?.invalidate()
        accessibilityPollTimer = nil
    }

    /// Returns true if a keypress with the given modifiers/keyCode is a legitimate shortcut candidate
    /// rather than regular lowercase or uppercase (Shift + letter/digit/punctuation/Space) typing.
    public static func isShortcutCandidate(modifiers: KeyModifiers, keyCode: UInt16) -> Bool {
        // Any Cmd, Ctrl, Opt, or Fn chord is always a shortcut candidate
        if !modifiers.intersection([.command, .control, .option, .fn]).isEmpty {
            return true
        }
        // Function keys F1..F20 (with or without Shift)
        switch keyCode {
        case 64, 79, 80, 90, 96, 97, 98, 99, 100, 101, 103, 105, 106, 107, 109, 111, 113, 118, 120, 122:
            return true
        default:
            break
        }
        // Shift-only: strictly allow non-printable control/navigation keys (never Shift+letter/digit/punctuation/Space!)
        if modifiers == .shift {
            return keyCode == 48 /* Tab */ || keyCode == 36 /* Enter */ || keyCode == 53 /* Esc */ || keyCode == 51 /* ⌫ */ || keyCode == 117 /* ⌦ */
        }
        return false
    }

    // MARK: - 1. Carbon Global Hotkeys (Zero-Permission Instant Trigger)

    private func registerCarbonHotKeys() {
        var eventType = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(
            GetApplicationEventTarget(),
            { _, eventRef, _ -> OSStatus in
                var hkID = EventHotKeyID()
                let status = GetEventParameter(
                    eventRef,
                    EventParamName(kEventParamDirectObject),
                    EventParamType(typeEventHotKeyID),
                    nil,
                    MemoryLayout<EventHotKeyID>.size,
                    nil,
                    &hkID
                )
                if status == noErr {
                    let capturedID = hkID.id
                    DispatchQueue.main.async {
                        EventMonitorEngine.sharedInstance?.onCarbonHotKey?(capturedID)
                    }
                }
                return noErr
            },
            1,
            &eventType,
            nil,
            &carbonHandlerRef
        )

        let hyper3 = UInt32(controlKey | optionKey | cmdKey)
        let bindings: [(UInt32, UInt32, UInt32)] = [
            (Self.hkToggleHUD,      44, hyper3), // ⌃⌥⌘/
            (Self.hkOpenTrainer,    37, hyper3), // ⌃⌥⌘L
            (Self.hkToggleXRay,      7, hyper3), // ⌃⌥⌘X
            (Self.hkToggleStrip,     4, hyper3), // ⌃⌥⌘H
            (Self.hkKeychronStudio,  5, hyper3), // ⌃⌥⌘G
        ]
        for (id, keyCode, mods) in bindings {
            let hkID = EventHotKeyID(signature: OSType(0x4B534754), id: id) // 'KSGT'
            var ref: EventHotKeyRef?
            let status = RegisterEventHotKey(keyCode, mods, hkID, GetApplicationEventTarget(), 0, &ref)
            if status == noErr, let r = ref {
                carbonHotKeyRefs.append(r)
            }
        }
    }

    private func unregisterCarbonHotKeys() {
        for ref in carbonHotKeyRefs {
            UnregisterEventHotKey(ref)
        }
        carbonHotKeyRefs.removeAll()
        if let h = carbonHandlerRef {
            RemoveEventHandler(h)
            carbonHandlerRef = nil
        }
    }

    // MARK: - 2. CGEventTap (Accessibility-Powered Superpowers)

    private func startAccessibilityWatcher() {
        guard !isEventTapActive else {
            accessibilityPollTimer?.invalidate()
            accessibilityPollTimer = nil
            return
        }
        // Already polling: keep the running timer rather than restarting its interval.
        guard accessibilityPollTimer == nil else { return }
        accessibilityPollTimer = Timer.scheduledTimer(withTimeInterval: 2.5, repeats: true) { [weak self] _ in
            Task { @MainActor in
                guard let self else { return }
                if AXIsProcessTrusted() && !self.isEventTapActive {
                    self.tryStartEventTap()
                }
                if self.isEventTapActive {
                    self.accessibilityPollTimer?.invalidate()
                    self.accessibilityPollTimer = nil
                }
            }
        }
    }

    private func reconfigureTapMode() {
        let wantActive = isTrainerCapturing || holdState.isActive
        let wantMouseUp = mouseCoachEnabled
        if wantActive == tapIsActiveFilter && wantMouseUp == tapIncludesMouseUp && eventTap != nil { return }
        stopEventTap()
        tryStartEventTap()
    }

    /// DYLD_* variables in KeySight's environment (for example from a LaunchAgent's EnvironmentVariables or
    /// `launchctl setenv`) can load foreign code into a build that lacks the hardened runtime, where it would
    /// share KeySight's Accessibility grant. build.sh signs with the hardened runtime, under which dyld drops
    /// them; this is the fallback for builds signed another way.
    static let injectedLibraryVariables: [String] = ProcessInfo.processInfo.environment.keys
        .filter { $0.hasPrefix("DYLD_") }
        .sorted()
    private var loggedInjectionRefusal = false

    /// Called on a timer by the controller. Tears down a tap that can no longer deliver events (Accessibility
    /// revoked, or the system disabled it and it would not re-enable) and re-arms the trust poll, so the tap
    /// is recreated as soon as it can be instead of only after an app restart.
    public func verifyEventTap() {
        guard isStarted else { return }
        guard let tap = eventTap else {
            if !isEventTapActive { startAccessibilityWatcher() }
            return
        }
        if !AXIsProcessTrusted() {
            stopEventTap()
            startAccessibilityWatcher()
            return
        }
        if !CGEvent.tapIsEnabled(tap: tap) {
            CGEvent.tapEnable(tap: tap, enable: true)
            if !CGEvent.tapIsEnabled(tap: tap) {
                stopEventTap()
                tryStartEventTap()
            }
        }
    }

    public func tryStartEventTap() {
        guard AXIsProcessTrusted() else {
            // A tap created while trusted stops delivering events once trust is revoked: drop it so the next
            // start creates a fresh one, and keep polling for trust to come back.
            if eventTap != nil { stopEventTap() }
            isEventTapActive = false
            if isStarted { startAccessibilityWatcher() }
            return
        }
        guard Self.injectedLibraryVariables.isEmpty else {
            if !loggedInjectionRefusal {
                loggedInjectionRefusal = true
                NSLog("KeySight: not starting the keyboard event tap because %@ is set in the environment", Self.injectedLibraryVariables.joined(separator: ", "))
            }
            isEventTapActive = false
            return
        }
        if let existing = eventTap {
            if CGEvent.tapIsEnabled(tap: existing) {
                isEventTapActive = true
                return
            }
            stopEventTap()
        }

        let wantActiveFilter = isTrainerCapturing || holdState.isActive
        let wantMouseUp = mouseCoachEnabled
        var mask: CGEventMask =
            (1 << CGEventType.flagsChanged.rawValue) |
            (1 << CGEventType.keyDown.rawValue) |
            (1 << CGEventType.leftMouseDown.rawValue) |
            (1 << CGEventType.rightMouseDown.rawValue)
        if wantMouseUp {
            mask |= (1 << CGEventType.leftMouseUp.rawValue)
        }

        // The tap's run-loop source is added to the main run loop (below), so this C callback always runs on
        // the main thread. Say so to the compiler with MainActor.assumeIsolated (which also traps if that ever
        // stops being true) instead of touching main-actor state from a nonisolated context.
        let callback: CGEventTapCallBack = { _, type, event, refcon in
            guard let refcon else { return Unmanaged.passUnretained(event) }
            let engine = Unmanaged<EventMonitorEngine>.fromOpaque(refcon).takeUnretainedValue()

            var result: Unmanaged<CGEvent>? = Unmanaged.passUnretained(event)
            MainActor.assumeIsolated {
                if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
                    if let tap = engine.eventTap {
                        CGEvent.tapEnable(tap: tap, enable: true)
                    }
                    return
                }
                result = engine.handleCGEvent(type: type, event: event)
            }
            return result
        }

        let selfPtr = Unmanaged.passUnretained(self).toOpaque()
        guard let tap = CGEvent.tapCreate(
            tap: .cgSessionEventTap,
            place: .headInsertEventTap,
            options: wantActiveFilter ? .defaultTap : .listenOnly,
            eventsOfInterest: mask,
            callback: callback,
            userInfo: selfPtr
        ) else {
            isEventTapActive = false
            if isStarted { startAccessibilityWatcher() }
            return
        }

        let source = CFMachPortCreateRunLoopSource(kCFAllocatorDefault, tap, 0)
        CFRunLoopAddSource(CFRunLoopGetMain(), source, .commonModes)
        CGEvent.tapEnable(tap: tap, enable: true)

        self.eventTap = tap
        self.runLoopSource = source
        self.tapIsActiveFilter = wantActiveFilter
        self.tapIncludesMouseUp = wantMouseUp
        self.isEventTapActive = true
        self.accessibilityPollTimer?.invalidate()
        self.accessibilityPollTimer = nil
    }

    private func stopEventTap() {
        if let src = runLoopSource {
            CFRunLoopRemoveSource(CFRunLoopGetMain(), src, .commonModes)
            runLoopSource = nil
        }
        if let tap = eventTap {
            CGEvent.tapEnable(tap: tap, enable: false)
            CFMachPortInvalidate(tap)
            eventTap = nil
        }
        isEventTapActive = false
    }

    // Runs on Main RunLoop since we attached CFRunLoopGetMain()
    private func handleCGEvent(type: CGEventType, event: CGEvent) -> Unmanaged<CGEvent>? {
        switch type {
        case .leftMouseDown, .rightMouseDown:
            if type == .leftMouseDown, holdState.isActive,
               let check = shouldIgnoreMouseDownAtPoint, check(event.location) {
                // Allow clicking "Pin" or interacting inside the Peek HUD without dismissing it
                return Unmanaged.passUnretained(event)
            }
            cancelHoldPeek(markChordIgnored: true)
            clearModifierRibbon()
            return Unmanaged.passUnretained(event)

        case .leftMouseUp:
            if mouseCoachEnabled && !isTrainerCapturing {
                let pt = event.location
                checkMouseClickForCoach(at: pt)
            }
            return Unmanaged.passUnretained(event)

        case .keyDown:
            let keyCode = UInt16(event.getIntegerValueField(.keyboardEventKeycode))
            let mods = KeyModifiers(cgFlags: event.flags)
            let isRepeat = event.getIntegerValueField(.keyboardEventAutorepeat) != 0

            // 0) Capture is on but the trainer window is not key (activation refused, or focus lost without
            //    didResignKey): stop capturing (outside this tap callback) and treat the key as normal input.
            if isTrainerCapturing, let gate = trainerCaptureGate, !gate() {
                Task { @MainActor [weak self] in self?.isTrainerCapturing = false }
            } else if isTrainerCapturing {
                // 1) If Trainer Arena is actively capturing a physical keypress, safely swallow the chord!
                if isRepeat { return nil }
                var chars: String? = nil
                if let nsEv = NSEvent(cgEvent: event) {
                    chars = nsEv.charactersIgnoringModifiers
                }
                if let capture = onTrainerCapturedKey, capture(mods, keyCode, chars) {
                    return nil // Swallowed safely so ⌘W / ⌘Q / ⌃⌘Q never triggers OS actions!
                }
                return Unmanaged.passUnretained(event)
            }

            // 2) If Hold-Peek is active and user presses Space -> pin HUD open and swallow ⌘+Space!
            if case .active = holdState {
                if keyCode == 49 { // Space -> Pin!
                    cancelHoldTimer()
                    holdState = .idle
                    if let pinCb = onPinPeekRequested {
                        pinCb()
                    } else {
                        onCarbonHotKey?(Self.hkToggleHUD)
                    }
                    return nil
                }
                cancelHoldPeek(markChordIgnored: true)
            } else if case .pending = holdState {
                cancelHoldPeek(markChordIgnored: true)
            }

            clearModifierRibbon()

            // 3) Zero-lag fast path: skip regular lowercase AND uppercase (Shift+char) typing completely!
            guard !isRepeat, Self.isShortcutCandidate(modifiers: mods, keyCode: keyCode) else {
                return Unmanaged.passUnretained(event)
            }

            let nsEv = NSEvent(cgEvent: event)
            // Option + key that types a character (⌥L = @ on German layouts) is text, not a shortcut:
            // never count or echo it.
            if KeyboardLayoutMap.isOptionCharacterTyping(modifiers: mods, characters: nsEv?.characters) {
                return Unmanaged.passUnretained(event)
            }
            let chars: String? = nsEv?.charactersIgnoringModifiers
            onLiveKeyChordPressed?(mods, keyCode, chars)
            return Unmanaged.passUnretained(event)

        case .flagsChanged:
            handleFlagsChanged(event)
            return Unmanaged.passUnretained(event)

        default:
            return Unmanaged.passUnretained(event)
        }
    }

    private func handleFlagsChanged(_ event: CGEvent) {
        let rawFlags = event.flags.rawValue
        let keyCode = UInt16(event.getIntegerValueField(.keyboardEventKeycode))
        let mods = KeyModifiers(cgFlags: event.flags)

        if isTrainerCapturing {
            onTrainerModifiersChanged?(mods)
        }

        let leftCmdDown   = (rawFlags & KeyCodeMap.deviceLeftCmdMask) != 0
        let rightCmdDown  = (rawFlags & KeyCodeMap.deviceRightCmdMask) != 0
        let leftOptDown   = (rawFlags & KeyCodeMap.deviceLeftOptMask) != 0
        let rightOptDown  = (rawFlags & KeyCodeMap.deviceRightOptMask) != 0
        let ctrlDown      = mods.contains(.control)
        let shiftDown     = mods.contains(.shift)

        // Strict Left-Command Hold Peek (NEVER triggers on Right ⌘ used by Hammerspoon Omni PTT!)
        if keyCode == KeyCodeMap.leftCmdKeyCode {
            if leftCmdDown && !rightCmdDown && !leftOptDown && !rightOptDown && !ctrlDown && !shiftDown {
                if holdLeftCmdEnabled && !isTrainerCapturing {
                    beginPendingHold(.leftCommand, delay: holdLeftCmdDelay)
                }
            } else if !leftCmdDown {
                finishHoldIfMatching(.leftCommand)
            }
        } else if keyCode == KeyCodeMap.leftOptKeyCode {
            // Strict Left-Option Hold Peek (NEVER triggers on Right ⌥ used by Hex Dictation!)
            if leftOptDown && !rightOptDown && !leftCmdDown && !rightCmdDown && !ctrlDown && !shiftDown {
                if holdLeftOptEnabled && !isTrainerCapturing {
                    beginPendingHold(.leftOption, delay: holdLeftOptDelay)
                }
            } else if !leftOptDown {
                finishHoldIfMatching(.leftOption)
            }
        } else {
            // Any other modifier pressed (Right ⌘, Right ⌥, Ctrl, Shift) aborts single-key hold peek
            if case .pending = holdState {
                cancelHoldPeek(markChordIgnored: true)
            } else if case .active = holdState {
                cancelHoldPeek(markChordIgnored: true)
            }
        }

        // Live Modifier-Hold Chord Ribbon (for multi-modifier chords like ⌘⇧, ⌃⌥⌘, ⌥⇧, ⌥⌘, etc.)
        updateModifierRibbon(mods: mods, rightCmdOnly: rightCmdDown && !leftCmdDown && !ctrlDown && !shiftDown && !leftOptDown && !rightOptDown, rightOptOnly: rightOptDown && !leftOptDown && !ctrlDown && !shiftDown && !leftCmdDown && !rightCmdDown)
    }

    private func beginPendingHold(_ trigger: HoldPeekTrigger, delay: Double) {
        cancelHoldTimer()
        holdState = .pending(trigger)
        holdTimer = Timer.scheduledTimer(withTimeInterval: delay, repeats: false) { [weak self] _ in
            Task { @MainActor in
                guard let self else { return }
                if case .pending(let t) = self.holdState, t == trigger {
                    self.holdState = .active(trigger)
                    self.onHoldPeekStart?(trigger)
                }
            }
        }
    }

    private func finishHoldIfMatching(_ trigger: HoldPeekTrigger) {
        switch holdState {
        case .pending(let t) where t == trigger:
            cancelHoldTimer()
            holdState = .idle
        case .active(let t) where t == trigger:
            cancelHoldTimer()
            holdState = .idle
            onHoldPeekEnd?()
        case .chordIgnored:
            holdState = .idle
        default:
            break
        }
    }

    private func cancelHoldPeek(markChordIgnored: Bool) {
        cancelHoldTimer()
        if case .active = holdState {
            onHoldPeekEnd?()
        }
        holdState = markChordIgnored ? .chordIgnored : .idle
    }

    private func cancelHoldTimer() {
        holdTimer?.invalidate()
        holdTimer = nil
    }

    private func updateModifierRibbon(mods: KeyModifiers, rightCmdOnly: Bool, rightOptOnly: Bool) {
        ribbonTimer?.invalidate()
        ribbonTimer = nil

        // Never pop ribbon on Right ⌘ (Omni PTT) or Right ⌥ (Hex Dictation) alone
        if !liveModifierRibbonEnabled || isTrainerCapturing || mods.isEmpty || rightCmdOnly || rightOptOnly {
            clearModifierRibbon()
            return
        }

        // Only show live chord ribbon when 2+ modifiers are held (so normal single-Cmd/Shift typing stays calm!)
        let count = mods.symbols.count
        guard count >= 2 else {
            clearModifierRibbon()
            return
        }

        ribbonTimer = Timer.scheduledTimer(withTimeInterval: 0.28, repeats: false) { [weak self] _ in
            Task { @MainActor in
                guard let self else { return }
                if self.lastReportedHeldMods != mods {
                    self.lastReportedHeldMods = mods
                    self.onHeldModifiersChanged?(mods)
                }
            }
        }
    }

    private func clearModifierRibbon() {
        ribbonTimer?.invalidate()
        ribbonTimer = nil
        if !lastReportedHeldMods.isEmpty {
            lastReportedHeldMods = []
            onHeldModifiersChanged?([])
        }
    }

    private func checkMouseClickForCoach(at point: CGPoint) {
        let now = DispatchTime.now().uptimeNanoseconds
        guard now &- lastMouseCoachAtNs >= 750_000_000 else { return }
        lastMouseCoachAtNs = now
        let cb = onMouseClickedAXElement
        mouseCoachQueue.async {
            let sysWide = AXUIElementCreateSystemWide()
            var elRef: AXUIElement?
            guard AXUIElementCopyElementAtPosition(sysWide, Float(point.x), Float(point.y), &elRef) == .success,
                  let el = elRef else { return }
            DispatchQueue.main.async {
                cb?(el, point)
            }
        }
    }
}
