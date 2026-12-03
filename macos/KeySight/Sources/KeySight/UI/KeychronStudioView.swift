import AppKit
import Combine
import SwiftUI

@MainActor
public final class KeychronStudioVM: ObservableObject {
    public enum StudioTab: String, CaseIterable, Identifiable {
        case keymap = "Visual Keymap & Knob"
        case macros = "Hardware Macros (M0–M15)"
        case backups = "Backups & Launcher"
        public var id: String { rawValue }
    }

    public enum SelectionTarget: Equatable {
        case matrixKey(Q12PhysicalKey)
        case encoderCW
        case encoderCCW
    }

    @Published public var activeTab: StudioTab = .keymap
    @Published public var selectedLayer: Int = 0
    @Published public var selection: SelectionTarget = .matrixKey(QMKKeycodeCodec.q12HELayout[1]) // F13 default
    @Published public var shortcutSearch: String = ""
    @Published public var rawHexInput: String = ""
    @Published public var isRecordingChord: Bool = false
    @Published public var recordedChord: KeyChord? = nil
    @Published public var statusMessage: String? = nil
    @Published public var isErrorStatus: Bool = false
    @Published public var isFlashing: Bool = false
    @Published public var macroDrafts: [String] = Array(repeating: "", count: 16)
    @Published public var macrosDirty: Bool = false
    @Published public var pendingBindShortcut: ShortcutItem? = nil
    @Published public var pendingRestoreURL: URL? = nil

    private var recordMonitor: Any? = nil

    public init() {}

    public func syncMacros(from snap: KeychronFirmwareSnapshot?, force: Bool = false) {
        guard let snap else { return }
        if macrosDirty && !force { return }
        var arr = snap.macros
        while arr.count < 16 { arr.append("") }
        macroDrafts = Array(arr.prefix(16))
        macrosDirty = false
    }

    public func toggleRecordChord() {
        if isRecordingChord { stopRecording(); return }
        isRecordingChord = true
        recordedChord = nil
        recordMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] ev in
            guard let self else { return ev }
            if ev.keyCode == 53 && KeyModifiers(nsFlags: ev.modifierFlags).isEmpty {
                self.stopRecording()
                return nil
            }
            let mods = KeyModifiers(nsFlags: ev.modifierFlags)
            let key = KeyCodeMap.label(forKeyCode: ev.keyCode)
            self.recordedChord = KeyChord(modifiers: mods, key: key, keyCode: ev.keyCode)
            self.stopRecording()
            return nil
        }
    }

    public func stopRecording() {
        isRecordingChord = false
        if let m = recordMonitor {
            NSEvent.removeMonitor(m)
            recordMonitor = nil
        }
    }
}

public struct KeychronStudioView: View {
    @ObservedObject var controller: KeySightController
    @ObservedObject var vm: KeychronStudioVM

    private let unitSize: CGFloat = 39

    public var body: some View {
        VStack(spacing: 0) {
            headerBar
            Divider().background(Color.white.opacity(0.10))

            if let snap = controller.keychronSnapshot {
                switch vm.activeTab {
                case .keymap:  keymapWorkspace(snap: snap)
                case .macros:  macrosWorkspace(snap: snap)
                case .backups: backupsWorkspace(snap: snap)
                }
            } else {
                disconnectedView
            }
        }
        .background(Color(red: 0.055, green: 0.065, blue: 0.095))
        .preferredColorScheme(.dark)
        .onAppear {
            controller.refreshKeychronFirmware()
            vm.syncMacros(from: controller.keychronSnapshot)
        }
        .onDisappear {
            vm.stopRecording()
        }
        .onExitCommand {
            if vm.isRecordingChord {
                vm.stopRecording()
            } else if vm.pendingBindShortcut != nil {
                vm.pendingBindShortcut = nil
            } else {
                controller.windowManager?.hideKeychronStudioWindow()
            }
        }
        .alert("Restore Keychron Q12 HE EEPROM?", isPresented: Binding(
            get: { vm.pendingRestoreURL != nil },
            set: { if !$0 { vm.pendingRestoreURL = nil } }
        )) {
            Button("Cancel", role: .cancel) { vm.pendingRestoreURL = nil }
            Button("Restore Firmware", role: .destructive) {
                if let url = vm.pendingRestoreURL {
                    vm.pendingRestoreURL = nil
                    performRestore(from: url)
                }
            }
        } message: {
            Text("This overwrites all 8 layers, rotary knob bindings, and macros in \(vm.pendingRestoreURL?.lastPathComponent ?? "the backup"). KeySight automatically saves a pre-restore safety backup first.")
        }
    }

    // MARK: - Header Bar

    private var headerBar: some View {
        HStack(spacing: 12) {
            HStack(spacing: 10) {
                ZStack {
                    RoundedRectangle(cornerRadius: 9, style: .continuous)
                        .fill(Color(hex: "#58F2C8").opacity(0.18))
                        .frame(width: 34, height: 34)
                    Image(systemName: "keyboard.badge.ellipsis")
                        .font(.system(size: 16, weight: .bold))
                        .foregroundColor(Color(hex: "#58F2C8"))
                }
                VStack(alignment: .leading, spacing: 2) {
                    HStack(spacing: 8) {
                        Text(controller.keychronSnapshot?.productName ?? "Keychron Q12 HE Firmware Studio")
                            .font(.system(size: 15, weight: .bold))
                            .foregroundColor(.white)
                        if let snap = controller.keychronSnapshot {
                            Text("LIVE · VIA v\(snap.viaProtocolVersion) · \(snap.layerCount) Layers · \(snap.macroCount) Macros")
                                .font(.system(size: 10, weight: .heavy, design: .rounded))
                                .foregroundColor(Color(hex: "#45E6A6"))
                                .padding(.horizontal, 7)
                                .padding(.vertical, 2)
                                .background(Capsule().fill(Color(hex: "#45E6A6").opacity(0.16)))
                        } else {
                            Text("DISCONNECTED")
                                .font(.system(size: 10, weight: .heavy, design: .rounded))
                                .foregroundColor(Color(hex: "#FFB84D"))
                                .padding(.horizontal, 7)
                                .padding(.vertical, 2)
                                .background(Capsule().fill(Color(hex: "#FFB84D").opacity(0.16)))
                        }
                    }
                    Text("Direct native Raw HID (0xFF60/0x61) read/write — changes flash directly to keyboard EEPROM & auto-sync with Keychron Launcher.")
                        .font(.system(size: 11))
                        .foregroundColor(.white.opacity(0.56))
                }
            }

            Spacer()

            HStack(spacing: 6) {
                ForEach(KeychronStudioVM.StudioTab.allCases) { tab in
                    let active = vm.activeTab == tab
                    Button(action: {
                        vm.stopRecording()
                        vm.activeTab = tab
                        if tab == .macros { vm.syncMacros(from: controller.keychronSnapshot) }
                    }) {
                        Text(tab.rawValue)
                            .font(.system(size: 11, weight: active ? .bold : .medium))
                            .foregroundColor(active ? .black : .white.opacity(0.82))
                            .padding(.horizontal, 10)
                            .padding(.vertical, 5.5)
                            .background(Capsule().fill(active ? Color(hex: "#58F2C8") : Color.white.opacity(0.08)))
                    }
                    .buttonStyle(.plain)
                }

                Button(action: {
                    controller.refreshKeychronFirmware()
                    vm.syncMacros(from: controller.keychronSnapshot)
                }) {
                    Image(systemName: "arrow.clockwise")
                        .font(.system(size: 11.5, weight: .semibold))
                }
                .buttonStyle(.bordered)
                .controlSize(.small)
                .help("Re-read live firmware EEPROM now")

                Button("Keychron Launcher ↗") {
                    controller.rebindEngine.openKeychronLauncher()
                }
                .buttonStyle(.bordered)
                .controlSize(.small)
                .help("Open Keychron Launcher for Hall Effect actuation & Rapid Trigger")
            }
        }
        .padding(.horizontal, 18)
        .padding(.top, 28)
        .padding(.bottom, 12)
    }

    // MARK: - Tab 1: Visual Keymap + Live Remapper

    private func keymapWorkspace(snap: KeychronFirmwareSnapshot) -> some View {
        VStack(spacing: 0) {
            // Pending shortcut banner when launched from "Bind to Q12 HE Key"
            if let pending = vm.pendingBindShortcut {
                HStack(spacing: 10) {
                    Image(systemName: "bolt.circle.fill").foregroundColor(Color(hex: "#58F2C8"))
                    Text("Click any physical key on the Q12 HE below to assign:")
                        .font(.system(size: 12, weight: .semibold))
                    Text("\(pending.appName) — \(pending.title)")
                        .font(.system(size: 12, weight: .bold))
                        .foregroundColor(Color(hex: "#58F2C8"))
                    KeycapStripView(tokens: pending.tokens, size: .compact, highlight: true)
                    Spacer()
                    Button("Cancel") { vm.pendingBindShortcut = nil }
                        .buttonStyle(.bordered)
                        .controlSize(.mini)
                }
                .padding(.horizontal, 18)
                .padding(.vertical, 8)
                .background(Color(hex: "#58F2C8").opacity(0.12))
            }

            // Layer Bar + Rotary Knob Quick Buttons
            HStack(spacing: 8) {
                Text("LAYER:")
                    .font(.system(size: 10.5, weight: .heavy, design: .rounded))
                    .foregroundColor(.white.opacity(0.5))

                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 5) {
                        ForEach(0..<min(snap.layerCount, QMKKeycodeCodec.layerNames.count), id: \.self) { l in
                            let selected = vm.selectedLayer == l
                            Button(action: { vm.selectedLayer = l }) {
                                Text(QMKKeycodeCodec.layerNames[l])
                                    .font(.system(size: 11, weight: selected ? .bold : .medium))
                                    .foregroundColor(selected ? .black : .white.opacity(0.8))
                                    .padding(.horizontal, 9)
                                    .padding(.vertical, 4.5)
                                    .background(Capsule().fill(selected ? Color(hex: "#B57BFF") : Color.white.opacity(0.08)))
                            }
                            .buttonStyle(.plain)
                        }
                    }
                }

                Divider().frame(height: 16).background(Color.white.opacity(0.18))

                // Rotary Knob CCW / CW direct selectors
                let ccwCode = vm.selectedLayer < snap.encodersCCW.count ? snap.encodersCCW[vm.selectedLayer] : 0
                let cwCode = vm.selectedLayer < snap.encodersCW.count ? snap.encodersCW[vm.selectedLayer] : 0
                encoderPill(label: "↺ Knob CCW", code: ccwCode, isSelected: vm.selection == .encoderCCW) {
                    vm.selection = .encoderCCW
                }
                encoderPill(label: "↻ Knob CW", code: cwCode, isSelected: vm.selection == .encoderCW) {
                    vm.selection = .encoderCW
                }
            }
            .padding(.horizontal, 18)
            .padding(.vertical, 10)

            // Physical Keychron Q12 HE Board Diagram (6x19 Southpaw)
            ScrollView(.horizontal, showsIndicators: false) {
                ZStack(alignment: .topLeading) {
                    RoundedRectangle(cornerRadius: 14, style: .continuous)
                        .fill(Color.black.opacity(0.45))
                        .overlay(RoundedRectangle(cornerRadius: 14).strokeBorder(Color.white.opacity(0.12), lineWidth: 1))
                        .frame(width: unitSize * 20.5 + 24, height: unitSize * 6.15 + 24)

                    ForEach(QMKKeycodeCodec.q12HELayout) { key in
                        let code = snap.keycode(layer: vm.selectedLayer, row: key.row, col: key.col)
                        let decoded = QMKKeycodeCodec.decode(code)
                        let isSelected = (vm.selection == .matrixKey(key))
                        let factory = key.factoryCode(forLayer: vm.selectedLayer)
                        let isRemapped = (factory != 0 && code != factory)

                        Button(action: {
                            vm.selection = .matrixKey(key)
                            if let pending = vm.pendingBindShortcut,
                               let chord = pending.playableChords.first,
                               let encoded = QMKKeycodeCodec.encode(chord: chord) {
                                flashSelected(keycode: encoded, label: "\(pending.title) (\(pending.keyString))")
                                vm.pendingBindShortcut = nil
                            }
                        }) {
                            VStack(spacing: 1) {
                                Text(decoded.shortLabel)
                                    .font(.system(size: decoded.shortLabel.count > 4 ? 8.5 : 10.5, weight: .bold, design: .rounded))
                                    .foregroundColor(
                                        code == 0x0001 ? .white.opacity(0.32)
                                        : (isSelected ? .black : .white.opacity(0.95))
                                    )
                                    .lineLimit(1)
                                    .minimumScaleFactor(0.7)
                                if isRemapped || decoded.isCustomShortcutChord {
                                    Text(key.physicalLegend)
                                        .font(.system(size: 7.5, weight: .medium))
                                        .foregroundColor(isSelected ? .black.opacity(0.65) : Color(hex: "#58F2C8").opacity(0.85))
                                        .lineLimit(1)
                                }
                            }
                            .frame(
                                width: CGFloat(key.width) * unitSize - 3,
                                height: CGFloat(key.height) * unitSize - 3
                            )
                            .background(
                                RoundedRectangle(cornerRadius: key.isEncoderClick ? 18 : 6.5, style: .continuous)
                                    .fill(keyFill(isSelected: isSelected, isRemapped: isRemapped, decoded: decoded, code: code))
                            )
                            .overlay(
                                RoundedRectangle(cornerRadius: key.isEncoderClick ? 18 : 6.5, style: .continuous)
                                    .strokeBorder(
                                        isSelected ? Color.white
                                        : isRemapped ? Color(hex: "#58F2C8").opacity(0.85)
                                        : decoded.isCustomShortcutChord ? Color(hex: "#B57BFF").opacity(0.85)
                                        : Color.white.opacity(0.18),
                                        lineWidth: isSelected ? 1.8 : (isRemapped || decoded.isCustomShortcutChord ? 1.2 : 0.7)
                                    )
                            )
                        }
                        .buttonStyle(.plain)
                        .position(
                            x: 12 + CGFloat(key.x + key.width / 2) * unitSize,
                            y: 12 + CGFloat(key.y + key.height / 2) * unitSize
                        )
                        .help("[\(key.physicalLegend)] (R\(key.row),C\(key.col)) → \(decoded.fullName) (0x\(String(format: "%04X", code)))")
                    }
                }
                .padding(.horizontal, 18)
                .padding(.bottom, 10)
            }

            Divider().background(Color.white.opacity(0.10))

            // Bottom Split: Left = Selected Key Inspector & Record/Presets, Right = Bind ANY KeySight Shortcut!
            HStack(alignment: .top, spacing: 14) {
                selectedKeyInspector(snap: snap)
                    .frame(width: 440)
                Divider().background(Color.white.opacity(0.10))
                bindKeySightShortcutPanel
            }
            .padding(16)
            .frame(maxHeight: .infinity)
        }
    }

    private func encoderPill(label: String, code: UInt16, isSelected: Bool, action: @escaping () -> Void) -> some View {
        let dec = QMKKeycodeCodec.decode(code)
        return Button(action: action) {
            HStack(spacing: 5) {
                Text(label)
                    .font(.system(size: 10.5, weight: .semibold))
                Text(dec.shortLabel)
                    .font(.system(size: 10.5, weight: .bold, design: .rounded))
                    .foregroundColor(isSelected ? .black : Color(hex: "#58F2C8"))
            }
            .foregroundColor(isSelected ? .black : .white.opacity(0.85))
            .padding(.horizontal, 9)
            .padding(.vertical, 4.5)
            .background(Capsule().fill(isSelected ? Color(hex: "#58F2C8") : Color.white.opacity(0.08)))
        }
        .buttonStyle(.plain)
    }

    private func keyFill(isSelected: Bool, isRemapped: Bool, decoded: QMKDecodedKey, code: UInt16) -> Color {
        if isSelected { return Color(hex: "#58F2C8") }
        if code == 0x0001 || code == 0x0000 { return Color.white.opacity(0.04) }
        if isRemapped { return Color(hex: "#58F2C8").opacity(0.22) }
        if decoded.isCustomShortcutChord { return Color(hex: "#B57BFF").opacity(0.26) }
        if decoded.category == "Keychron" || decoded.category == "RGB" { return Color(hex: "#6BA8FF").opacity(0.18) }
        if decoded.category == "Layer" { return Color(hex: "#FFB84D").opacity(0.22) }
        return Color.white.opacity(0.10)
    }

    private func encoderFactoryCode(layer: Int, clockwise: Bool) -> UInt16 {
        switch layer {
        case 0, 2: return clockwise ? 0x00A9 : 0x00AA   // Vol+ / Vol-
        case 1, 3: return clockwise ? 0x7827 : 0x7828   // RGB Val+ / RGB Val-
        default:   return 0x0001                        // Transparent on custom layers L4–L7
        }
    }

    private func selectedKeyInspector(snap: KeychronFirmwareSnapshot) -> some View {
        let (title, currentCode, factoryCode): (String, UInt16, UInt16?) = {
            switch vm.selection {
            case .matrixKey(let k):
                let c = snap.keycode(layer: vm.selectedLayer, row: k.row, col: k.col)
                let fac = k.factoryCode(forLayer: vm.selectedLayer)
                return ("Physical [\(k.physicalLegend)] · Row \(k.row), Col \(k.col)", c, fac != 0 ? fac : nil)
            case .encoderCW:
                let c = vm.selectedLayer < snap.encodersCW.count ? snap.encodersCW[vm.selectedLayer] : 0
                return ("Rotary Knob Turn Clockwise (CW)", c, encoderFactoryCode(layer: vm.selectedLayer, clockwise: true))
            case .encoderCCW:
                let c = vm.selectedLayer < snap.encodersCCW.count ? snap.encodersCCW[vm.selectedLayer] : 0
                return ("Rotary Knob Turn Counter-Clockwise (CCW)", c, encoderFactoryCode(layer: vm.selectedLayer, clockwise: false))
            }
        }()
        let dec = QMKKeycodeCodec.decode(currentCode)

        return ScrollView {
            VStack(alignment: .leading, spacing: 12) {
                HStack {
                    VStack(alignment: .leading, spacing: 2) {
                        Text(title)
                            .font(.system(size: 13, weight: .bold))
                            .foregroundColor(.white)
                        Text(String(format: "Live EEPROM: %@ (0x%04X)", dec.fullName, currentCode))
                            .font(.system(size: 11.5, design: .monospaced))
                            .foregroundColor(Color(hex: "#58F2C8"))
                    }
                    Spacer()
                    if let fac = factoryCode, fac != 0 && fac != currentCode {
                        Button("Reset Factory") {
                            flashSelected(keycode: fac, label: "Factory \(QMKKeycodeCodec.decode(fac).shortLabel)")
                        }
                        .buttonStyle(.bordered)
                        .controlSize(.small)
                        .disabled(vm.isFlashing)
                    }
                }

                Text(dec.description)
                    .font(.system(size: 11.5))
                    .foregroundColor(.white.opacity(0.68))

                if let msg = vm.statusMessage {
                    Text(msg)
                        .font(.system(size: 11.5, weight: .semibold))
                        .foregroundColor(vm.isErrorStatus ? Color(hex: "#FF7878") : Color(hex: "#45E6A6"))
                        .padding(8)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(RoundedRectangle(cornerRadius: 8).fill((vm.isErrorStatus ? Color.red : Color.green).opacity(0.14)))
                }

                // Record Any Keyboard Chord & Flash to EEPROM!
                VStack(alignment: .leading, spacing: 8) {
                    Text("RECORD ANY KEY OR SHORTCUT CHORD → FLASH TO HARDWARE")
                        .font(.system(size: 10, weight: .heavy, design: .rounded))
                        .foregroundColor(Color(hex: "#8BB8FF"))

                    HStack(spacing: 8) {
                        Button(vm.isRecordingChord ? "Listening… (Esc cancels)" : "Record Key / Chord") {
                            vm.toggleRecordChord()
                        }
                        .buttonStyle(.borderedProminent)
                        .tint(vm.isRecordingChord ? .orange : Color(hex: "#5865F2"))
                        .controlSize(.small)

                        if let rec = vm.recordedChord {
                            KeycapStripView(tokens: rec.tokens, size: .compact, highlight: true)
                            if let encoded = QMKKeycodeCodec.encode(chord: rec) {
                                Button("Flash to Q12 HE") {
                                    flashSelected(keycode: encoded, label: rec.displayString)
                                    vm.recordedChord = nil
                                }
                                .buttonStyle(.borderedProminent)
                                .tint(Color(hex: "#45E6A6"))
                                .controlSize(.small)
                                .disabled(vm.isFlashing)
                            }
                        }
                    }

                    // Raw Hex QMK Keycode Entry (cross-OS parity with Windows)
                    HStack(spacing: 6) {
                        TextField("Raw QMK hex (e.g. 0x0914, 0x7700)…", text: $vm.rawHexInput)
                            .textFieldStyle(.roundedBorder)
                            .font(.system(size: 11, design: .monospaced))
                        Button("Flash Hex") {
                            flashRawHex()
                        }
                        .buttonStyle(.bordered)
                        .controlSize(.small)
                        .disabled(vm.isFlashing || vm.rawHexInput.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                    }
                }
                .padding(10)
                .background(RoundedRectangle(cornerRadius: 10).fill(Color.white.opacity(0.05)))

                // Quick Special QMK / Keychron Hardware Presets (including Macros M0–M15)
                VStack(alignment: .leading, spacing: 7) {
                    Text("QUICK QMK / KEYCHRON & MACRO PRESETS (1-CLICK FLASH)")
                        .font(.system(size: 10, weight: .heavy, design: .rounded))
                        .foregroundColor(Color(hex: "#B57BFF"))

                    LazyVGrid(columns: [GridItem(.adaptive(minimum: 112), spacing: 6)], spacing: 6) {
                        ForEach(QMKKeycodeCodec.specialPresets, id: \.code) { preset in
                            Button(action: {
                                flashSelected(keycode: preset.code, label: preset.label)
                            }) {
                                Text(preset.label)
                                    .font(.system(size: 10.5, weight: .semibold))
                                    .foregroundColor(.white.opacity(0.9))
                                    .lineLimit(1)
                                    .frame(maxWidth: .infinity)
                                    .padding(.vertical, 5)
                                    .padding(.horizontal, 6)
                                    .background(RoundedRectangle(cornerRadius: 7).fill(Color.white.opacity(0.08)))
                            }
                            .buttonStyle(.plain)
                            .disabled(vm.isFlashing)
                            .help(preset.desc)
                        }
                    }
                }
            }
        }
    }

    private func flashRawHex() {
        var cleaned = vm.rawHexInput.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if cleaned.hasPrefix("0x") { cleaned = String(cleaned.dropFirst(2)) }
        guard !cleaned.isEmpty, let code = UInt16(cleaned, radix: 16) else {
            vm.isErrorStatus = true
            vm.statusMessage = "✗ Invalid 16-bit hex QMK keycode (expected 0x0000–0xFFFF)."
            return
        }
        let decoded = QMKKeycodeCodec.decode(code)
        vm.rawHexInput = ""
        flashSelected(keycode: code, label: decoded.fullName)
    }

    private var bindKeySightShortcutPanel: some View {
        let q = vm.shortcutSearch.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let encodable: [(ShortcutItem, UInt16)] = controller.allKnownShortcuts.compactMap { item in
            guard let chord = item.playableChords.first,
                  let qmk = QMKKeycodeCodec.encode(chord: chord) else { return nil }
            if !q.isEmpty {
                let hay = "\(item.title) \(item.appName) \(item.description) \(item.keyString) \(item.keywords.joined(separator: " "))".lowercased()
                guard hay.contains(q) else { return nil }
            }
            return (item, qmk)
        }

        return VStack(alignment: .leading, spacing: 9) {
            Text("BIND ANY MACOS / APP / SPACEMAN SHORTCUT TO THIS PHYSICAL KEY")
                .font(.system(size: 10, weight: .heavy, design: .rounded))
                .foregroundColor(Color(hex: "#58F2C8"))

            HStack(spacing: 6) {
                Image(systemName: "magnifyingglass").foregroundColor(.white.opacity(0.5))
                TextField("Filter shortcuts (e.g. Lock Screen, Spaceman, Conversation, Sonos, AirPods)…", text: $vm.shortcutSearch)
                    .textFieldStyle(.plain)
                    .font(.system(size: 12))
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 6)
            .background(RoundedRectangle(cornerRadius: 9).fill(Color.white.opacity(0.08)))

            ScrollView {
                LazyVStack(spacing: 5) {
                    ForEach(encodable.prefix(50), id: \.0.id) { item, qmkCode in
                        HStack(spacing: 8) {
                            VStack(alignment: .leading, spacing: 1) {
                                Text("\(item.appName) · \(item.title)")
                                    .font(.system(size: 11.5, weight: .semibold))
                                    .foregroundColor(.white)
                                    .lineLimit(1)
                                Text(item.description)
                                    .font(.system(size: 10.5))
                                    .foregroundColor(.white.opacity(0.55))
                                    .lineLimit(1)
                            }
                            Spacer()
                            KeycapStripView(tokens: item.tokens, size: .compact)
                            Button("Flash") {
                                flashSelected(keycode: qmkCode, label: "\(item.title) (\(item.keyString))")
                            }
                            .buttonStyle(.borderedProminent)
                            .tint(Color(hex: "#58F2C8"))
                            .controlSize(.mini)
                            .disabled(vm.isFlashing)
                        }
                        .padding(.horizontal, 9)
                        .padding(.vertical, 6)
                        .background(RoundedRectangle(cornerRadius: 8).fill(Color.white.opacity(0.045)))
                    }
                }
            }
        }
    }

    // MARK: - Tab 2: Hardware Macros (M0..M15)

    private func macrosWorkspace(snap: KeychronFirmwareSnapshot) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                VStack(alignment: .leading, spacing: 2) {
                    Text("Hardware Macros Stored in Q12 HE EEPROM (\(snap.macroBufferSize) bytes total)")
                        .font(.system(size: 13.5, weight: .bold))
                    Text("Assign any Macro M0–M15 onto a physical key in the Visual Keymap tab, then flash your macro text below.")
                        .font(.system(size: 11.5))
                        .foregroundColor(.white.opacity(0.6))
                }
                Spacer()
                if vm.macrosDirty {
                    Button("Reload from EEPROM") {
                        vm.syncMacros(from: controller.keychronSnapshot, force: true)
                    }
                    .buttonStyle(.bordered)
                    .disabled(vm.isFlashing)
                }
                Button(vm.isFlashing ? "Flashing…" : "Flash All Macros to Q12 HE") {
                    guard !vm.isFlashing else { return }
                    vm.isFlashing = true
                    controller.keychronEngine.writeMacros(vm.macroDrafts) { res in
                        vm.isFlashing = false
                        switch res {
                        case .success:
                            vm.macrosDirty = false
                            vm.isErrorStatus = false
                            vm.statusMessage = "✓ Flashed all 16 macros to Keychron Q12 HE EEPROM."
                        case .failure(let err):
                            vm.isErrorStatus = true
                            vm.statusMessage = "✗ \(err.localizedDescription)"
                        }
                    }
                }
                .buttonStyle(.borderedProminent)
                .tint(Color(hex: "#58F2C8"))
                .disabled(vm.isFlashing)
            }

            if let msg = vm.statusMessage {
                Text(msg)
                    .font(.system(size: 11.5, weight: .semibold))
                    .foregroundColor(vm.isErrorStatus ? Color(hex: "#FF7878") : Color(hex: "#45E6A6"))
            }

            ScrollView {
                LazyVGrid(columns: [GridItem(.flexible(), spacing: 12), GridItem(.flexible(), spacing: 12)], spacing: 10) {
                    ForEach(0..<16, id: \.self) { idx in
                        HStack(spacing: 8) {
                            Text("M\(idx)")
                                .font(.system(size: 11.5, weight: .heavy, design: .monospaced))
                                .foregroundColor(Color(hex: "#B57BFF"))
                                .frame(width: 32)
                            TextField("Text to type when M\(idx) is pressed…", text: Binding(
                                get: { idx < vm.macroDrafts.count ? vm.macroDrafts[idx] : "" },
                                set: { val in
                                    if idx < vm.macroDrafts.count && vm.macroDrafts[idx] != val {
                                        vm.macroDrafts[idx] = val
                                        vm.macrosDirty = true
                                    }
                                }
                            ))
                            .textFieldStyle(.roundedBorder)
                        }
                        .padding(8)
                        .background(RoundedRectangle(cornerRadius: 9).fill(Color.white.opacity(0.045)))
                    }
                }
            }
        }
        .padding(18)
    }

    // MARK: - Tab 3: Firmware Backups & Keychron Launcher

    private func backupsWorkspace(snap: KeychronFirmwareSnapshot) -> some View {
        let backups = controller.keychronEngine.listBackups()
        return VStack(alignment: .leading, spacing: 14) {
            HStack(spacing: 10) {
                Button("Save Snapshot Backup Now") {
                    if let url = controller.keychronEngine.saveBackup(snap, label: "manual") {
                        vm.isErrorStatus = false
                        vm.statusMessage = "✓ Saved firmware backup: \(url.lastPathComponent)"
                    } else {
                        vm.isErrorStatus = true
                        vm.statusMessage = "✗ Could not write backup file to \((controller.keychronEngine.backupsDirectory.path as NSString).abbreviatingWithTildeInPath)."
                    }
                }
                .buttonStyle(.borderedProminent)
                .tint(Color(hex: "#58F2C8"))

                Button("Open Keychron Launcher (Hall Effect / Rapid Trigger) ↗") {
                    controller.rebindEngine.openKeychronLauncher()
                }
                .buttonStyle(.bordered)

                Spacer()
            }

            if let msg = vm.statusMessage {
                Text(msg)
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundColor(vm.isErrorStatus ? Color(hex: "#FF7878") : Color(hex: "#45E6A6"))
            }

            Text("SAVED Q12 HE FIRMWARE SNAPSHOTS (COMPATIBLE WITH BOTH MACOS & WINDOWS KEYSIGHT BACKUPS)")
                .font(.system(size: 10.5, weight: .heavy, design: .rounded))
                .foregroundColor(Color(hex: "#8BB8FF"))

            if backups.isEmpty {
                Text("No firmware backups saved yet. Click 'Save Snapshot Backup Now' to archive your current 8-layer Q12 HE layout.")
                    .font(.system(size: 12))
                    .foregroundColor(.white.opacity(0.6))
            } else {
                ScrollView {
                    VStack(spacing: 6) {
                        ForEach(backups, id: \.path) { url in
                            HStack {
                                Image(systemName: "doc.badge.gearshape").foregroundColor(Color(hex: "#58F2C8"))
                                Text(url.lastPathComponent)
                                    .font(.system(size: 12, design: .monospaced))
                                Spacer()
                                Button("Restore to Q12 HE") {
                                    vm.pendingRestoreURL = url
                                }
                                .buttonStyle(.bordered)
                                .controlSize(.small)
                                .disabled(vm.isFlashing)
                            }
                            .padding(10)
                            .background(RoundedRectangle(cornerRadius: 9).fill(Color.white.opacity(0.05)))
                        }
                    }
                }
            }

            Spacer()
        }
        .padding(18)
    }

    private func performRestore(from url: URL) {
        guard !vm.isFlashing else { return }
        vm.isFlashing = true
        vm.isErrorStatus = false
        vm.statusMessage = "Restoring \(url.lastPathComponent) (8 layers + knob + macros)…"
        controller.keychronEngine.restoreBackup(from: url) { res in
            vm.isFlashing = false
            switch res {
            case .success(let snap):
                vm.syncMacros(from: snap, force: true)
                vm.isErrorStatus = false
                vm.statusMessage = "✓ Restored \(url.lastPathComponent) directly into Q12 HE firmware!"
            case .failure(let err):
                vm.isErrorStatus = true
                vm.statusMessage = "✗ Restore failed: \(err.localizedDescription)"
            }
        }
    }

    private var disconnectedView: some View {
        VStack(spacing: 14) {
            Image(systemName: "keyboard.badge.exclamationmark")
                .font(.system(size: 40))
                .foregroundColor(Color(hex: "#FFB84D"))
            Text("Keychron Q12 HE Not Detected on USB Raw HID")
                .font(.system(size: 16, weight: .bold))
            Text("Connect your Keychron Q12 HE via USB cable (or check if Keychron Launcher currently holds an exclusive lock), then click Rescan.")
                .font(.system(size: 12.5))
                .foregroundColor(.white.opacity(0.65))
                .multilineTextAlignment(.center)
                .frame(maxWidth: 460)
            HStack(spacing: 10) {
                Button("Rescan USB HID") { controller.refreshKeychronFirmware() }
                    .buttonStyle(.borderedProminent)
                Button("Open Keychron Launcher ↗") { controller.rebindEngine.openKeychronLauncher() }
                    .buttonStyle(.bordered)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    // MARK: - Flash Action Helper

    private func flashSelected(keycode: UInt16, label: String) {
        guard !vm.isFlashing else { return }
        vm.isFlashing = true
        vm.statusMessage = "Flashing \(label) to Keychron Q12 HE EEPROM…"
        vm.isErrorStatus = false

        let targetName: String
        switch vm.selection {
        case .matrixKey(let k): targetName = "[\(k.physicalLegend)] on Layer \(vm.selectedLayer)"
        case .encoderCW:        targetName = "Rotary Knob CW on Layer \(vm.selectedLayer)"
        case .encoderCCW:       targetName = "Rotary Knob CCW on Layer \(vm.selectedLayer)"
        }

        let done: (Result<KeychronFirmwareSnapshot, Error>) -> Void = { res in
            vm.isFlashing = false
            switch res {
            case .success:
                vm.isErrorStatus = false
                vm.statusMessage = String(format: "✓ Flashed %@ (0x%04X) to %@ & verified via readback!", label, keycode, targetName)
            case .failure(let err):
                vm.isErrorStatus = true
                vm.statusMessage = "✗ \(err.localizedDescription)"
            }
        }

        switch vm.selection {
        case .matrixKey(let k):
            controller.keychronEngine.writeKeycode(layer: vm.selectedLayer, row: k.row, col: k.col, keycode: keycode, completion: done)
        case .encoderCW:
            controller.keychronEngine.writeEncoder(layer: vm.selectedLayer, clockwise: true, keycode: keycode, completion: done)
        case .encoderCCW:
            controller.keychronEngine.writeEncoder(layer: vm.selectedLayer, clockwise: false, keycode: keycode, completion: done)
        }
    }
}
