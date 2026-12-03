import AppKit
import Combine
import SwiftUI

@MainActor
public final class ShortcutEditorVM: ObservableObject {
    @Published public var title: String = ""
    @Published public var description: String = ""
    @Published public var category: String = "Custom"
    @Published public var appID: String = ""
    @Published public var isGlobal: Bool = false
    @Published public var tokensText: String = ""
    @Published public var isRecording: Bool = false
    @Published public var applyToRealSystem: Bool = true
    @Published public var errorMessage: String? = nil
    private var monitor: Any? = nil

    public init(existing: ShortcutItem?, defaultAppID: String) {
        if let ex = existing {
            self.title = ex.title
            self.description = ex.description
            self.category = ex.category
            self.appID = ex.appID
            self.isGlobal = ex.isGlobal
            self.tokensText = ex.tokens.joined(separator: " ")
        } else {
            self.appID = defaultAppID
        }
    }

    /// The tokens in `tokensText`. A '+' key survives the round trip from `ex.tokens.joined(separator: " ")`.
    public var parsedTokens: [String] {
        Self.parseTokensText(tokensText)
    }

    nonisolated static func parseTokensText(_ text: String) -> [String] {
        KeyCodeMap.splitChordText(text)
            .map { KeyCodeMap.normalizeKeyLabel($0) }
            .filter { !$0.isEmpty }
    }

    public func toggleRecording() {
        if isRecording { stopRecording(); return }
        isRecording = true
        monitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] ev in
            guard let self else { return ev }
            let mods = KeyModifiers(nsFlags: ev.modifierFlags)
            if ev.keyCode == 53 && mods.isEmpty {
                self.stopRecording()
                return nil
            }
            let key = KeyCodeMap.label(forKeyCode: ev.keyCode)
            let tokens = mods.symbols + [key]
            self.tokensText = tokens.joined(separator: " ")
            self.stopRecording()
            return nil
        }
    }

    public func stopRecording() {
        isRecording = false
        if let m = monitor {
            NSEvent.removeMonitor(m)
            monitor = nil
        }
    }
}

/// Real Two-Way Shortcut Editor & Rebind Modal:
/// - Writes real system/app bindings (NSUserKeyEquivalents, Spaceman config.toml, Hammerspoon init.lua + reload,
///   Hex settings.json, Ghostty config, Antigravity CLI & VS Code keybindings.json)
/// - Or flashes the shortcut directly onto a physical Keychron Q12 HE key!
public struct ShortcutEditorView: View {
    @ObservedObject var controller: KeySightController
    public let existing: ShortcutItem?
    @ObservedObject public var vm: ShortcutEditorVM
    @Environment(\.dismiss) private var dismiss

    public init(controller: KeySightController, existing: ShortcutItem?, vm: ShortcutEditorVM) {
        self.controller = controller
        self.existing = existing
        self.vm = vm
    }

    private var isEditingMetadata: Bool {
        existing == nil || (existing?.isCustom == true)
    }

    public var body: some View {
        let backend: ShortcutRebindEngine.RebindBackend? = existing.map { controller.rebindEngine.backend(for: $0) }
        let activeInCatalog = CuratedCatalog.profile(forBundleID: controller.canonicalActiveAppID) != nil
        let existingInCatalog = CuratedCatalog.profile(forBundleID: vm.appID) != nil

        VStack(alignment: .leading, spacing: 14) {
            HStack {
                Text(existing == nil ? "Add Custom Shortcut" : (existing?.isCustom == true ? "Edit Custom Shortcut" : "Rebind Shortcut"))
                    .font(.system(size: 16, weight: .bold))
                Spacer()
                if let ex = existing, !ex.playableChords.isEmpty {
                    Button("Assign to Q12 HE Key…") {
                        dismiss()
                        controller.openKeychronStudio(preselectShortcut: ex)
                    }
                    .buttonStyle(.bordered)
                    .controlSize(.small)
                    .help("Flash this shortcut onto a physical Keychron Q12 HE key or knob!")
                }
            }

            if isEditingMetadata {
                VStack(alignment: .leading, spacing: 5) {
                    Text("App / Layer").font(.system(size: 11.5, weight: .semibold)).foregroundColor(.secondary)
                    Picker("", selection: $vm.appID) {
                        if !activeInCatalog {
                            Text("Current App (\(controller.activeAppName))").tag(controller.canonicalActiveAppID)
                            Divider()
                        }
                        if !existingInCatalog && vm.appID != controller.canonicalActiveAppID && !vm.appID.isEmpty {
                            Text(existing?.appName ?? vm.appID).tag(vm.appID)
                            Divider()
                        }
                        ForEach(CuratedCatalog.allProfiles) { p in
                            Text(p.displayName).tag(p.id)
                        }
                    }
                    .labelsHidden()
                }

                VStack(alignment: .leading, spacing: 5) {
                    Text("Feature / Option Name").font(.system(size: 11.5, weight: .semibold)).foregroundColor(.secondary)
                    TextField("e.g. Lock Screen or Move Window Right", text: $vm.title)
                        .textFieldStyle(.roundedBorder)
                }

                VStack(alignment: .leading, spacing: 5) {
                    Text("What It Does").font(.system(size: 11.5, weight: .semibold)).foregroundColor(.secondary)
                    TextField("Plain-English explanation of what this shortcut does", text: $vm.description)
                        .textFieldStyle(.roundedBorder)
                }

                HStack {
                    VStack(alignment: .leading, spacing: 5) {
                        Text("Category").font(.system(size: 11.5, weight: .semibold)).foregroundColor(.secondary)
                        TextField("Custom", text: $vm.category)
                            .textFieldStyle(.roundedBorder)
                    }
                    Toggle("Global (all apps)", isOn: $vm.isGlobal)
                        .padding(.top, 16)
                }
            } else if let ex = existing {
                VStack(alignment: .leading, spacing: 3) {
                    Text("\(ex.appName)  ·  \(ex.title)").font(.system(size: 14, weight: .semibold))
                    Text(ex.description).font(.system(size: 12)).foregroundColor(.secondary)
                }
            }

            VStack(alignment: .leading, spacing: 6) {
                Text("Shortcut Keys (Record live or type space-separated tokens like ⌃ ⌥ ⌘ K)")
                    .font(.system(size: 11.5, weight: .semibold))
                    .foregroundColor(.secondary)

                HStack(spacing: 8) {
                    TextField("⌘ ⇧ P", text: $vm.tokensText)
                        .textFieldStyle(.roundedBorder)

                    Button(vm.isRecording ? "Press Keys… (Esc cancels)" : "Record Chord") {
                        vm.toggleRecording()
                    }
                    .buttonStyle(.borderedProminent)
                    .tint(vm.isRecording ? .orange : .blue)
                }

                let previewTokens = vm.parsedTokens
                if !previewTokens.isEmpty {
                    HStack(spacing: 6) {
                        Text("Preview:").font(.system(size: 11)).foregroundColor(.secondary)
                        KeycapStripView(tokens: previewTokens, size: .regular)
                    }
                    .padding(.top, 2)
                }
            }

            // Real Two-Way System Rebind Panel
            if let be = backend, existing?.isCustom != true {
                VStack(alignment: .leading, spacing: 6) {
                    HStack(spacing: 6) {
                        Image(systemName: be.isRealSystemWrite ? "bolt.fill" : "info.circle")
                            .foregroundColor(be.isRealSystemWrite ? Color(hex: "#45E6A6") : Color(hex: "#8BB8FF"))
                        Text(be.summaryLabel)
                            .font(.system(size: 11.5))
                            .foregroundColor(.white.opacity(0.85))
                    }
                    if be.isRealSystemWrite {
                        Toggle("Apply directly to real app / system config (with automatic backup)", isOn: $vm.applyToRealSystem)
                            .font(.system(size: 11.5, weight: .semibold))
                    } else if let ex = existing {
                        Button("Open Native App / Keyboard Settings ↗") {
                            controller.rebindEngine.openExternalShortcutSettings(for: ex.appID)
                        }
                        .buttonStyle(.bordered)
                        .controlSize(.small)
                    }
                }
                .padding(10)
                .frame(maxWidth: .infinity, alignment: .leading)
                .background(RoundedRectangle(cornerRadius: 9).fill(Color.white.opacity(0.06)))
            }

            if let err = vm.errorMessage {
                Text(err)
                    .font(.system(size: 11.5, weight: .semibold))
                    .foregroundColor(Color(hex: "#FF7878"))
            }

            Divider()

            HStack {
                if let ex = existing {
                    if ex.isCustom {
                        Button("Delete", role: .destructive) {
                            controller.deleteCustomShortcut(ex.id)
                            dismiss()
                        }
                    } else if ex.isOverridden {
                        Button("Reset Default") {
                            controller.resetOverride(for: ex.id)
                            dismiss()
                        }
                    }
                }
                Spacer()
                Button("Cancel") { dismiss() }
                    .keyboardShortcut(.cancelAction)
                Button(existing != nil && existing?.isCustom != true && (backend?.isRealSystemWrite == true) && vm.applyToRealSystem ? "Apply Live Rebind" : "Save") {
                    save(backend: backend)
                }
                .buttonStyle(.borderedProminent)
                .keyboardShortcut(.defaultAction)
                .disabled(vm.parsedTokens.isEmpty || (isEditingMetadata && vm.title.trimmingCharacters(in: .whitespaces).isEmpty))
            }
        }
        .padding(20)
        .frame(width: 500)
        .preferredColorScheme(.dark)
        .onDisappear { vm.stopRecording() }
    }

    private func save(backend: ShortcutRebindEngine.RebindBackend?) {
        let tokens = vm.parsedTokens
        guard !tokens.isEmpty else { return }
        if let ex = existing {
            if ex.isCustom {
                let profileName = CuratedCatalog.profile(forBundleID: vm.appID)?.displayName
                    ?? (vm.appID == controller.canonicalActiveAppID ? controller.activeAppName : ex.appName)
                controller.updateCustomShortcut(
                    id: ex.id,
                    appID: vm.appID,
                    appName: profileName,
                    category: vm.category.trimmingCharacters(in: .whitespaces),
                    title: vm.title.trimmingCharacters(in: .whitespaces),
                    description: vm.description.trimmingCharacters(in: .whitespaces),
                    tokens: tokens,
                    isGlobal: vm.isGlobal
                )
                dismiss()
                return
            }
            let applyReal = (backend?.isRealSystemWrite == true) && vm.applyToRealSystem
            switch controller.saveRebind(for: ex, tokens: tokens, applyToSystem: applyReal) {
            case .success:
                dismiss()
            case .failure(let err):
                vm.errorMessage = err.localizedDescription
            }
        } else {
            let profileName = CuratedCatalog.profile(forBundleID: vm.appID)?.displayName ?? controller.activeAppName
            controller.addCustomShortcut(
                appID: vm.appID,
                appName: profileName,
                category: vm.category,
                title: vm.title.trimmingCharacters(in: .whitespaces),
                description: vm.description.trimmingCharacters(in: .whitespaces),
                tokens: tokens,
                isGlobal: vm.isGlobal
            )
            dismiss()
        }
    }
}
