import AppKit
import SwiftUI

/// Non-activating borderless NSPanel subclass that floats gracefully over full-screen apps and Spaceman workspaces.
public final class FloatingHUDPanel: NSPanel {
    public var allowKeyFocus: Bool = true
    public override var canBecomeKey: Bool { allowKeyFocus }
    public override var canBecomeMain: Bool { false }
}

/// Manages ALL 6 native macOS overlay windows across multi-display setups (external + built-in displays):
/// 1. Main Context Overlay HUD (centered on active screen)
/// 2. Interactive Trainer Studio Window
/// 3. Ambient Toast Pill (Mouse-to-Shortcut Coach & Keystroke Echo)
/// 4. Live Modifier-Hold Chord Ribbon (bottom-center floating strip)
/// 5. Always-On Pinned Practice Micro-Strip (draggable, optional click-through)
/// 6. Spatial X-Ray On-UI Badge Canvas (transparent click-through overlay anchored over frontmost window!)
@MainActor
public final class OverlayWindowManager {
    private unowned let controller: KeySightController

    private var mainHUDPanel: FloatingHUDPanel?
    private var trainerWindow: NSWindow?
    private var keychronWindow: NSWindow?
    private var settingsWindow: NSWindow?
    private var toastPanel: FloatingHUDPanel?
    private var ribbonPanel: FloatingHUDPanel?
    private var stripPanel: FloatingHUDPanel?
    private var xrayPanel: FloatingHUDPanel?
    private var xrayHostingView: NSHostingView<SpatialXRayOverlayView>?
    private var xrayEscLocalMonitor: Any?
    private var xrayEscGlobalMonitor: Any?
    private var observers: [NSObjectProtocol] = []

    public init(controller: KeySightController) {
        self.controller = controller
    }

    deinit {
        for obs in observers {
            NotificationCenter.default.removeObserver(obs)
        }
        if let m = xrayEscLocalMonitor { NSEvent.removeMonitor(m) }
        if let m = xrayEscGlobalMonitor { NSEvent.removeMonitor(m) }
    }

    private func activeScreen() -> NSScreen? {
        let mouse = NSEvent.mouseLocation
        return NSScreen.screens.first(where: { NSMouseInRect(mouse, $0.frame, false) })
            ?? NSScreen.main
            ?? NSScreen.screens.first
    }

    private func screen(containing cocoaRect: CGRect?) -> NSScreen? {
        guard let rect = cocoaRect, !rect.isNull, !rect.isEmpty else {
            return activeScreen()
        }
        let center = CGPoint(x: rect.midX, y: rect.midY)
        if let exact = NSScreen.screens.first(where: { $0.frame.contains(center) }) {
            return exact
        }
        // Fallback to largest intersection area
        return NSScreen.screens.max { a, b in
            let ia = a.frame.intersection(rect)
            let ib = b.frame.intersection(rect)
            let areaA = ia.isNull ? 0 : ia.width * ia.height
            let areaB = ib.isNull ? 0 : ib.width * ib.height
            return areaA < areaB
        } ?? activeScreen()
    }

    /// Used by EventMonitorEngine (via CGEventTap) to avoid dismissing Hold-Peek when clicking inside the HUD (e.g. Pin button).
    public func isCGPointInsideHUD(_ cgPoint: CGPoint) -> Bool {
        guard let panel = mainHUDPanel, panel.isVisible else { return false }
        let primaryH = NSScreen.screens.first(where: { $0.frame.origin == .zero })?.frame.height
            ?? NSScreen.screens.first?.frame.height ?? 0
        guard primaryH > 0 else { return false }
        let cocoaPt = NSPoint(x: cgPoint.x, y: primaryH - cgPoint.y)
        return panel.frame.contains(cocoaPt)
    }

    public func updateHUDOpacity(_ opacity: Double) {
        // SwiftUI ContextHUDView reads controller.state.settings.hudOpacity reactively;
        // refresh shadow & display if panel is currently visible.
        if let panel = mainHUDPanel, panel.isVisible {
            panel.invalidateShadow()
        }
    }

    // MARK: - 1. Main Context Overlay HUD

    public func showMainHUD(activateForSearch: Bool) {
        guard let screen = activeScreen() else { return }
        let sf = screen.visibleFrame
        let width = min(1180, max(820, sf.width * 0.78))
        let height = min(780, max(540, sf.height * 0.80))
        let frame = NSRect(
            x: sf.midX - width / 2,
            y: sf.midY - height / 2,
            width: width,
            height: height
        )

        if mainHUDPanel == nil {
            let panel = FloatingHUDPanel(
                contentRect: frame,
                styleMask: [.borderless, .nonactivatingPanel, .resizable],
                backing: .buffered,
                defer: false
            )
            panel.isFloatingPanel = true
            panel.level = .statusBar
            panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .transient]
            panel.backgroundColor = .clear
            panel.isOpaque = false
            panel.hasShadow = true
            panel.hidesOnDeactivate = false
            panel.isMovableByWindowBackground = true
            panel.appearance = NSAppearance(named: .darkAqua)
            panel.contentView = NSHostingView(rootView: ContextHUDView(controller: controller))
            mainHUDPanel = panel
        }

        guard let panel = mainHUDPanel else { return }
        let wasVisible = panel.isVisible
        panel.allowKeyFocus = activateForSearch
        if !wasVisible {
            panel.setFrame(frame, display: true)
            panel.alphaValue = 0
        }
        if activateForSearch {
            NSApp.activate(ignoringOtherApps: true)
            panel.makeKeyAndOrderFront(nil)
        } else {
            panel.orderFrontRegardless()
        }
        NSAnimationContext.runAnimationGroup { ctx in
            ctx.duration = wasVisible ? 0.08 : 0.14
            panel.animator().alphaValue = 1.0
        }
    }

    public func hideMainHUD() {
        guard let panel = mainHUDPanel, panel.isVisible else { return }
        NSAnimationContext.runAnimationGroup({ ctx in
            ctx.duration = 0.11
            panel.animator().alphaValue = 0
        }, completionHandler: { [weak self, weak panel] in
            Task { @MainActor in
                // Guard against race where HUD was reopened before fade-out completed
                guard let self, !self.controller.isHUDVisible else { return }
                panel?.orderOut(nil)
            }
        })
    }

    // MARK: - 2. Interactive Trainer Studio Window

    public func showTrainerWindow() {
        if trainerWindow == nil {
            guard let screen = activeScreen()?.visibleFrame else { return }
            let w: CGFloat = min(960, screen.width * 0.86)
            let h: CGFloat = min(700, screen.height * 0.84)
            let win = NSWindow(
                contentRect: NSRect(x: screen.midX - w / 2, y: screen.midY - h / 2, width: w, height: h),
                styleMask: [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView],
                backing: .buffered,
                defer: false
            )
            win.title = "KeySight — Interactive Shortcut Trainer"
            win.titlebarAppearsTransparent = true
            win.isReleasedWhenClosed = false
            win.appearance = NSAppearance(named: .darkAqua)
            win.backgroundColor = NSColor(red: 0.06, green: 0.07, blue: 0.10, alpha: 0.98)
            win.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
            win.contentView = NSHostingView(rootView: TrainerStudioView(controller: controller))

            let closeObs = NotificationCenter.default.addObserver(
                forName: NSWindow.willCloseNotification,
                object: win,
                queue: .main
            ) { [weak self] _ in
                Task { @MainActor in
                    self?.controller.closeTrainer()
                }
            }
            let resignObs = NotificationCenter.default.addObserver(
                forName: NSWindow.didResignKeyNotification,
                object: win,
                queue: .main
            ) { [weak self] _ in
                Task { @MainActor in
                    self?.controller.eventEngine.isTrainerCapturing = false
                    self?.controller.trainerLivePressedMods = []
                }
            }
            let becomeObs = NotificationCenter.default.addObserver(
                forName: NSWindow.didBecomeKeyNotification,
                object: win,
                queue: .main
            ) { [weak self] _ in
                Task { @MainActor in
                    // syncTrainerCapture re-checks NSApp.isActive and isKeyWindow before arming capture.
                    self?.controller.syncTrainerCapture()
                }
            }
            observers.append(contentsOf: [closeObs, resignObs, becomeObs])
            trainerWindow = win
        }

        NSApp.activate(ignoringOtherApps: true)
        trainerWindow?.makeKeyAndOrderFront(nil)
    }

    public func hideTrainerWindow() {
        trainerWindow?.orderOut(nil)
    }

    /// True only while KeySight is the active app and the trainer window is the key window.
    public var isTrainerWindowFocused: Bool {
        guard let win = trainerWindow else { return false }
        return NSApp.isActive && win.isKeyWindow && win.isVisible
    }

    // MARK: - 2b. Keychron Q12 HE Firmware Studio Window

    public func showKeychronStudioWindow() {
        if keychronWindow == nil {
            guard let screen = activeScreen()?.visibleFrame else { return }
            let w: CGFloat = min(1160, screen.width * 0.88)
            let h: CGFloat = min(760, screen.height * 0.84)
            let win = NSWindow(
                contentRect: NSRect(x: screen.midX - w / 2, y: screen.midY - h / 2, width: w, height: h),
                styleMask: [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView],
                backing: .buffered,
                defer: false
            )
            win.title = "KeySight — Keychron Q12 HE Firmware Studio"
            win.titlebarAppearsTransparent = true
            win.isReleasedWhenClosed = false
            win.appearance = NSAppearance(named: .darkAqua)
            win.backgroundColor = NSColor(red: 0.055, green: 0.065, blue: 0.095, alpha: 0.98)
            win.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
            win.contentView = NSHostingView(rootView: KeychronStudioView(controller: controller, vm: controller.keychronStudioVM))

            let closeObs = NotificationCenter.default.addObserver(
                forName: NSWindow.willCloseNotification,
                object: win,
                queue: .main
            ) { [weak self] _ in
                Task { @MainActor in
                    self?.controller.keychronStudioVM.stopRecording()
                }
            }
            observers.append(closeObs)
            keychronWindow = win
        }

        controller.refreshKeychronFirmware()
        NSApp.activate(ignoringOtherApps: true)
        keychronWindow?.makeKeyAndOrderFront(nil)
    }

    public func hideKeychronStudioWindow() {
        controller.keychronStudioVM.stopRecording()
        keychronWindow?.orderOut(nil)
    }

    // MARK: - 3. Settings Window

    public func showSettingsWindow() {
        if settingsWindow == nil {
            guard let screen = activeScreen()?.visibleFrame else { return }
            let w: CGFloat = 660
            let h: CGFloat = 640
            let win = NSWindow(
                contentRect: NSRect(x: screen.midX - w / 2, y: screen.midY - h / 2, width: w, height: h),
                styleMask: [.titled, .closable, .resizable, .fullSizeContentView],
                backing: .buffered,
                defer: false
            )
            win.title = "KeySight Settings"
            win.titlebarAppearsTransparent = true
            win.isReleasedWhenClosed = false
            win.appearance = NSAppearance(named: .darkAqua)
            win.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
            win.backgroundColor = NSColor(red: 0.07, green: 0.08, blue: 0.11, alpha: 0.98)
            win.contentView = NSHostingView(rootView: SettingsView(controller: controller))
            settingsWindow = win
        }
        NSApp.activate(ignoringOtherApps: true)
        settingsWindow?.makeKeyAndOrderFront(nil)
    }

    public func hideSettingsWindow() {
        settingsWindow?.orderOut(nil)
    }

    // MARK: - 4. Mouse-to-Shortcut Coach & Keystroke Echo Toast Pill

    public func showToastPill() {
        guard let sf = activeScreen()?.visibleFrame else { return }
        let w: CGFloat = 560
        let h: CGFloat = 74
        let frame = NSRect(x: sf.midX - w / 2, y: sf.maxY - h - 22, width: w, height: h)

        if toastPanel == nil {
            let panel = FloatingHUDPanel(
                contentRect: frame,
                styleMask: [.borderless, .nonactivatingPanel],
                backing: .buffered,
                defer: false
            )
            panel.allowKeyFocus = false
            panel.level = .screenSaver
            panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]
            panel.backgroundColor = .clear
            panel.isOpaque = false
            panel.hasShadow = true
            panel.ignoresMouseEvents = true
            panel.appearance = NSAppearance(named: .darkAqua)
            panel.contentView = NSHostingView(rootView: CoachToastPillView(controller: controller))
            toastPanel = panel
        }

        toastPanel?.setFrame(frame, display: true)
        toastPanel?.orderFrontRegardless()
    }

    public func hideToastPill() {
        toastPanel?.orderOut(nil)
    }

    // MARK: - 5. Live Modifier-Hold Chord Ribbon

    public func showModifierRibbon() {
        guard let sf = activeScreen()?.visibleFrame else { return }
        let w: CGFloat = min(980, sf.width * 0.84)
        let h: CGFloat = 96
        let frame = NSRect(x: sf.midX - w / 2, y: sf.minY + 34, width: w, height: h)

        if ribbonPanel == nil {
            let panel = FloatingHUDPanel(
                contentRect: frame,
                styleMask: [.borderless, .nonactivatingPanel],
                backing: .buffered,
                defer: false
            )
            panel.allowKeyFocus = false
            panel.level = .screenSaver
            panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]
            panel.backgroundColor = .clear
            panel.isOpaque = false
            panel.hasShadow = true
            panel.ignoresMouseEvents = true
            panel.appearance = NSAppearance(named: .darkAqua)
            panel.contentView = NSHostingView(rootView: ModifierChordRibbonView(controller: controller))
            ribbonPanel = panel
        }

        ribbonPanel?.setFrame(frame, display: true)
        ribbonPanel?.orderFrontRegardless()
    }

    public func hideModifierRibbon() {
        ribbonPanel?.orderOut(nil)
    }

    // MARK: - 6. Always-On Pinned Practice Micro-Strip

    public func showPinnedStrip() {
        guard let sf = activeScreen()?.visibleFrame else { return }
        let w: CGFloat = min(920, sf.width * 0.72)
        let h: CGFloat = 52
        let frame = NSRect(x: sf.midX - w / 2, y: sf.minY + 14, width: w, height: h)

        if stripPanel == nil {
            let panel = FloatingHUDPanel(
                contentRect: frame,
                styleMask: [.borderless, .nonactivatingPanel],
                backing: .buffered,
                defer: false
            )
            panel.allowKeyFocus = false
            panel.level = .floating
            panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
            panel.backgroundColor = .clear
            panel.isOpaque = false
            panel.hasShadow = true
            panel.isMovableByWindowBackground = true
            panel.appearance = NSAppearance(named: .darkAqua)
            panel.ignoresMouseEvents = controller.state.settings.pinnedStripClickThrough
            panel.contentView = NSHostingView(rootView: PinnedPracticeStripView(controller: controller))
            stripPanel = panel
        }

        stripPanel?.ignoresMouseEvents = controller.state.settings.pinnedStripClickThrough
        stripPanel?.orderFrontRegardless()
    }

    public func hidePinnedStrip() {
        stripPanel?.orderOut(nil)
    }

    public func refreshStripClickThrough(_ clickThrough: Bool) {
        stripPanel?.ignoresMouseEvents = clickThrough
    }

    // MARK: - 7. Spatial X-Ray On-UI Badges Overlay

    public func showXRayOverlay() {
        guard let targetScreen = screen(containing: controller.xrayTargetWindowFrame) else { return }
        let frame = targetScreen.frame

        if xrayPanel == nil {
            let panel = FloatingHUDPanel(
                contentRect: frame,
                styleMask: [.borderless, .nonactivatingPanel],
                backing: .buffered,
                defer: false
            )
            panel.allowKeyFocus = false
            panel.level = .screenSaver
            panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]
            panel.backgroundColor = .clear
            panel.isOpaque = false
            panel.hasShadow = false
            panel.ignoresMouseEvents = false
            panel.appearance = NSAppearance(named: .darkAqua)
            let host = NSHostingView(rootView: SpatialXRayOverlayView(controller: controller, screenFrame: frame))
            panel.contentView = host
            xrayHostingView = host
            xrayPanel = panel
        } else {
            xrayHostingView?.rootView = SpatialXRayOverlayView(controller: controller, screenFrame: frame)
        }

        guard let panel = xrayPanel else { return }
        panel.setFrame(frame, display: true)
        panel.orderFrontRegardless()
        installXRayEscMonitors()
    }

    public func hideXRayOverlay() {
        removeXRayEscMonitors()
        xrayPanel?.orderOut(nil)
    }

    private func installXRayEscMonitors() {
        removeXRayEscMonitors()
        xrayEscLocalMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] ev in
            if ev.keyCode == 53 { // Escape
                self?.controller.hideXRay()
                return nil
            }
            return ev
        }
        xrayEscGlobalMonitor = NSEvent.addGlobalMonitorForEvents(matching: .keyDown) { [weak self] ev in
            if ev.keyCode == 53 {
                Task { @MainActor in
                    self?.controller.hideXRay()
                }
            }
        }
    }

    private func removeXRayEscMonitors() {
        if let m = xrayEscLocalMonitor {
            NSEvent.removeMonitor(m)
            xrayEscLocalMonitor = nil
        }
        if let m = xrayEscGlobalMonitor {
            NSEvent.removeMonitor(m)
            xrayEscGlobalMonitor = nil
        }
    }
}
