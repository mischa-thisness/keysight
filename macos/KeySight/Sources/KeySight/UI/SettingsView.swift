import AppKit
import SwiftUI

public struct SettingsView: View {
    @ObservedObject var controller: KeySightController

    public var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                // Permissions Card
                settingsSection("Permissions & Live Engines") {
                    HStack {
                        VStack(alignment: .leading, spacing: 3) {
                            HStack(spacing: 7) {
                                Circle()
                                    .fill(controller.isAccessibilityTrusted ? Color(hex: "#45E6A6") : Color(hex: "#FFB84D"))
                                    .frame(width: 9, height: 9)
                                Text(controller.isAccessibilityTrusted ? "Accessibility Granted — All Live Engines Active" : "Accessibility Required for Live Menus, Hold-⌘ Peek & X-Ray")
                                    .font(.system(size: 13, weight: .semibold))
                            }
                            Text("KeySight never logs typed text. It reads menu bar shortcuts, visible buttons in X-Ray mode, and modifier holds cleanly.")
                                .font(.system(size: 11.5))
                                .foregroundColor(.secondary)
                        }
                        Spacer()
                        if !controller.isAccessibilityTrusted {
                            Button("Grant in System Settings…") {
                                controller.requestAccessibilityPermission()
                            }
                            .buttonStyle(.borderedProminent)
                        }
                    }

                    Divider()

                    VStack(alignment: .leading, spacing: 4) {
                        Text("Live Synced Local Config Sources (\(controller.syncedConfigSources.count)):")
                            .font(.system(size: 11.5, weight: .semibold))
                            .foregroundColor(.secondary)
                        Text(controller.syncedConfigSources.isEmpty ? "Curated defaults" : controller.syncedConfigSources.joined(separator: "  ·  "))
                            .font(.system(size: 11.5, design: .monospaced))
                            .foregroundColor(Color(hex: "#58F2C8"))
                    }
                }

                // Instant Peek & Overlay Triggers
                settingsSection("Instant Peek & Global Triggers (Zero Conflict)") {
                    Toggle("Hold Left ⌘ for Instant Context Overlay (Right ⌘ Omni PTT unaffected)", isOn: Binding(
                        get: { controller.state.settings.holdLeftCmdPeekEnabled },
                        set: { v in controller.updateSettings { $0.holdLeftCmdPeekEnabled = v } }
                    ))

                    HStack {
                        Text("Left ⌘ Hold Delay: \(String(format: "%.2fs", controller.state.settings.holdLeftCmdDelay))")
                            .font(.system(size: 12))
                            .foregroundColor(controller.state.settings.holdLeftCmdPeekEnabled ? .primary : .secondary)
                            .frame(width: 175, alignment: .leading)
                        Slider(value: Binding(
                            get: { controller.state.settings.holdLeftCmdDelay },
                            set: { v in controller.updateSettings { $0.holdLeftCmdDelay = v } }
                        ), in: 0.30...1.20, step: 0.05)
                        .disabled(!controller.state.settings.holdLeftCmdPeekEnabled)
                    }

                    Toggle("Hold Left ⌥ for Instant Spaceman / Option Layer Peek (Right ⌥ Hex unaffected)", isOn: Binding(
                        get: { controller.state.settings.holdLeftOptPeekEnabled },
                        set: { v in controller.updateSettings { $0.holdLeftOptPeekEnabled = v } }
                    ))

                    HStack {
                        Text("Left ⌥ Hold Delay: \(String(format: "%.2fs", controller.state.settings.holdLeftOptDelay))")
                            .font(.system(size: 12))
                            .foregroundColor(controller.state.settings.holdLeftOptPeekEnabled ? .primary : .secondary)
                            .frame(width: 175, alignment: .leading)
                        Slider(value: Binding(
                            get: { controller.state.settings.holdLeftOptDelay },
                            set: { v in controller.updateSettings { $0.holdLeftOptDelay = v } }
                        ), in: 0.30...1.20, step: 0.05)
                        .disabled(!controller.state.settings.holdLeftOptPeekEnabled)
                    }

                    Toggle("Include Global Layers (Spaceman, Power/Sleep/Lock, Hammerspoon) in Peek", isOn: Binding(
                        get: { controller.state.settings.showGlobalLayersInPeek },
                        set: { v in controller.updateSettings { $0.showGlobalLayersInPeek = v } }
                    ))

                    Toggle("Show Essentials Only During Hold-Peek", isOn: Binding(
                        get: { controller.state.settings.onlyEssentialsInPeek },
                        set: { v in controller.updateSettings { $0.onlyEssentialsInPeek = v } }
                    ))

                    HStack {
                        Text("Global Carbon Hotkeys:")
                            .font(.system(size: 12, weight: .semibold))
                        Spacer()
                        Text("⌃⌥⌘/ HUD · ⌃⌥⌘L Train · ⌃⌥⌘X X-Ray · ⌃⌥⌘H Strip · ⌃⌥⌘G Q12")
                            .font(.system(size: 10.5, design: .monospaced))
                            .foregroundColor(.secondary)
                    }
                }

                // Ambient Coaching Overlays
                settingsSection("Ambient Trainer & Habit-Building Overlays") {
                    Toggle("Mouse-to-Shortcut Coach (shows tip when you click a menu/button with a shortcut)", isOn: Binding(
                        get: { controller.state.settings.mouseToShortcutCoachEnabled },
                        set: { v in controller.updateSettings { $0.mouseToShortcutCoachEnabled = v } }
                    ))

                    Toggle("Live Keystroke Echo Pill (flashes chord + explanation when you press shortcuts)", isOn: Binding(
                        get: { controller.state.settings.keystrokeEchoEnabled },
                        set: { v in controller.updateSettings { $0.keystrokeEchoEnabled = v } }
                    ))

                    if controller.state.settings.keystrokeEchoEnabled {
                        Toggle("Echo Only Known Catalog / Menu Shortcuts (hide unrecognized chords)", isOn: Binding(
                            get: { controller.state.settings.keystrokeEchoOnlyKnownShortcuts },
                            set: { v in controller.updateSettings { $0.keystrokeEchoOnlyKnownShortcuts = v } }
                        ))
                        .padding(.leading, 18)
                    }

                    Toggle("Live Modifier-Hold Chord Ribbon (hold 2+ modifiers like ⌃⌥⌘ or ⌘⇧ to preview chords)", isOn: Binding(
                        get: { controller.state.settings.liveModifierRibbonEnabled },
                        set: { v in controller.updateSettings { $0.liveModifierRibbonEnabled = v } }
                    ))

                    Toggle("Show Always-On Pinned Practice Micro-Strip", isOn: Binding(
                        get: { controller.isPinnedStripVisible },
                        set: { visible in
                            if visible != controller.isPinnedStripVisible {
                                controller.togglePinnedStrip()
                            }
                        }
                    ))

                    Toggle("Pinned Practice Micro-Strip Click-Through Mode", isOn: Binding(
                        get: { controller.state.settings.pinnedStripClickThrough },
                        set: { v in controller.updateSettings { $0.pinnedStripClickThrough = v } }
                    ))

                    Toggle("Hide Mastered Shortcuts in HUD by Default", isOn: Binding(
                        get: { controller.state.settings.hideMasteredInHUD },
                        set: { v in controller.updateSettings { $0.hideMasteredInHUD = v } }
                    ))

                    HStack {
                        Text("Auto-Master shortcut after \(controller.state.settings.autoMasterAfterUses) real-world uses:")
                            .font(.system(size: 12))
                        Spacer()
                        Stepper("", value: Binding(
                            get: { controller.state.settings.autoMasterAfterUses },
                            set: { v in controller.updateSettings { $0.autoMasterAfterUses = max(2, min(20, v)) } }
                        ), in: 2...20)
                        .labelsHidden()
                    }
                }

                // Appearance, System & Folders
                settingsSection("Appearance, Startup & Files") {
                    HStack {
                        Text("HUD Glass Opacity (\(Int(controller.state.settings.hudOpacity * 100))%)")
                            .font(.system(size: 12))
                            .frame(width: 175, alignment: .leading)
                        Slider(value: Binding(
                            get: { controller.state.settings.hudOpacity },
                            set: { v in controller.updateSettings { $0.hudOpacity = v } }
                        ), in: 0.72...0.98, step: 0.02)
                    }

                    Toggle("Launch KeySight at Login", isOn: Binding(
                        get: { controller.state.settings.launchAtLogin },
                        set: { v in controller.updateSettings { $0.launchAtLogin = v } }
                    ))

                    Divider()

                    HStack(spacing: 10) {
                        Button("macOS Keyboard Settings…") {
                            if let url = URL(string: "x-apple.systempreferences:com.apple.Keyboard-Settings.extension") {
                                NSWorkspace.shared.open(url)
                            }
                        }
                        .buttonStyle(.bordered)
                        .controlSize(.small)

                        Button("Open State & Backups Folder…") {
                            NSWorkspace.shared.open(controller.persistence.stateURL.deletingLastPathComponent())
                        }
                        .buttonStyle(.bordered)
                        .controlSize(.small)

                        Spacer()
                    }
                }
            }
            .padding(.horizontal, 20)
            .padding(.top, 32)
            .padding(.bottom, 20)
        }
        .preferredColorScheme(.dark)
        .onExitCommand {
            controller.windowManager?.hideSettingsWindow()
        }
    }

    private func settingsSection<Content: View>(_ title: String, @ViewBuilder content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: 11) {
            Text(title.uppercased())
                .font(.system(size: 10.5, weight: .heavy, design: .rounded))
                .foregroundColor(Color(hex: "#8BB8FF"))
            VStack(alignment: .leading, spacing: 10) {
                content()
            }
            .padding(14)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(Color.white.opacity(0.05)))
            .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous).strokeBorder(Color.white.opacity(0.10), lineWidth: 0.8))
        }
    }
}
