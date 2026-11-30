import SwiftUI

// MARK: - 1. Mouse-to-Shortcut Coach & Keystroke Echo Pill

public struct CoachToastPillView: View {
    @ObservedObject var controller: KeySightController

    public var body: some View {
        Group {
            if let toast = controller.activeToast {
                HStack(spacing: 14) {
                    ZStack {
                        Circle()
                            .fill(accentColor(for: toast.kind).opacity(0.22))
                            .frame(width: 34, height: 34)
                        Image(systemName: iconName(for: toast.kind))
                            .font(.system(size: 15, weight: .bold))
                            .foregroundColor(accentColor(for: toast.kind))
                    }

                    VStack(alignment: .leading, spacing: 2) {
                        HStack(spacing: 7) {
                            Text(toast.title)
                                .font(.system(size: 13.5, weight: .semibold))
                                .foregroundColor(.white)
                                .lineLimit(1)
                            if let badge = toast.badge {
                                Text(badge)
                                    .font(.system(size: 10, weight: .bold, design: .rounded))
                                    .foregroundColor(accentColor(for: toast.kind))
                                    .padding(.horizontal, 6)
                                    .padding(.vertical, 1.5)
                                    .background(Capsule().fill(accentColor(for: toast.kind).opacity(0.18)))
                            }
                        }
                        Text(toast.subtitle)
                            .font(.system(size: 11.5))
                            .foregroundColor(.white.opacity(0.72))
                            .lineLimit(1)
                    }

                    Spacer(minLength: 8)

                    KeycapStripView(tokens: toast.tokens, size: .regular, highlight: toast.kind == .mouseCoach)
                }
                .padding(.horizontal, 16)
                .padding(.vertical, 12)
                .background(
                    ZStack {
                        VisualEffectBlur(material: .hudWindow, blendingMode: .behindWindow)
                        Color(red: 0.05, green: 0.06, blue: 0.09).opacity(0.86)
                    }
                )
                .clipShape(RoundedRectangle(cornerRadius: 18, style: .continuous))
                .overlay(
                    RoundedRectangle(cornerRadius: 18, style: .continuous)
                        .strokeBorder(accentColor(for: toast.kind).opacity(0.55), lineWidth: 1.2)
                )
                .shadow(color: .black.opacity(0.55), radius: 18, x: 0, y: 8)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .preferredColorScheme(.dark)
    }

    private func accentColor(for kind: CoachToast.Kind) -> Color {
        switch kind {
        case .mouseCoach:      return Color(hex: "#FFB84D")
        case .keystrokeEcho:   return Color(hex: "#58F2C8")
        case .masteryUnlocked: return Color(hex: "#73F58C")
        case .info:            return Color(hex: "#6BA8FF")
        }
    }

    private func iconName(for kind: CoachToast.Kind) -> String {
        switch kind {
        case .mouseCoach:      return "lightbulb.fill"
        case .keystrokeEcho:   return "keyboard.fill"
        case .masteryUnlocked: return "star.circle.fill"
        case .info:            return "info.circle.fill"
        }
    }
}

// MARK: - 2. Live Modifier-Hold Chord Ribbon

public struct ModifierChordRibbonView: View {
    @ObservedObject var controller: KeySightController

    public var body: some View {
        Group {
            if !controller.heldModifiers.isEmpty {
                let matches = controller.shortcutsMatchingHeldModifiers(controller.heldModifiers)
                if !matches.isEmpty {
                    VStack(alignment: .leading, spacing: 6) {
                        HStack(spacing: 8) {
                            Text("HELD CHORD")
                                .font(.system(size: 10, weight: .heavy, design: .rounded))
                                .foregroundColor(.white.opacity(0.55))
                            KeycapStripView(tokens: controller.heldModifiers.symbols, size: .compact, highlight: true)
                            Text("in \(controller.activeAppName) + Global")
                                .font(.system(size: 11, weight: .medium))
                                .foregroundColor(.white.opacity(0.7))
                            Spacer()
                            Text("\(matches.count) available")
                                .font(.system(size: 10.5, weight: .semibold, design: .rounded))
                                .foregroundColor(Color(hex: "#58F2C8"))
                        }

                        ScrollView(.horizontal, showsIndicators: false) {
                            HStack(spacing: 8) {
                                ForEach(matches.prefix(14)) { item in
                                    HStack(spacing: 7) {
                                        KeycapStripView(tokens: item.tokens, size: .compact)
                                        VStack(alignment: .leading, spacing: 1) {
                                            Text(item.title)
                                                .font(.system(size: 11.5, weight: .semibold))
                                                .foregroundColor(.white)
                                                .lineLimit(1)
                                            Text(item.appName)
                                                .font(.system(size: 9.5))
                                                .foregroundColor(item.source.accentColor.opacity(0.9))
                                        }
                                    }
                                    .padding(.horizontal, 9)
                                    .padding(.vertical, 5)
                                    .background(RoundedRectangle(cornerRadius: 9, style: .continuous).fill(Color.white.opacity(0.08)))
                                    .overlay(RoundedRectangle(cornerRadius: 9, style: .continuous).strokeBorder(Color.white.opacity(0.14), lineWidth: 0.7))
                                }
                            }
                        }
                    }
                    .padding(.horizontal, 14)
                    .padding(.vertical, 10)
                    .background(
                        ZStack {
                            VisualEffectBlur(material: .hudWindow, blendingMode: .behindWindow)
                            Color(red: 0.04, green: 0.05, blue: 0.08).opacity(0.90)
                        }
                    )
                    .clipShape(RoundedRectangle(cornerRadius: 16, style: .continuous))
                    .overlay(
                        RoundedRectangle(cornerRadius: 16, style: .continuous)
                            .strokeBorder(Color(hex: "#58F2C8").opacity(0.42), lineWidth: 1)
                    )
                    .shadow(color: .black.opacity(0.55), radius: 18, x: 0, y: 8)
                }
            }
        }
        .preferredColorScheme(.dark)
    }
}

// MARK: - 3. Always-On Pinned Practice Micro-Strip

public struct PinnedPracticeStripView: View {
    @ObservedObject var controller: KeySightController

    public var body: some View {
        Group {
            if controller.isPinnedStripVisible {
                let pinSet = Set(controller.state.pinnedIDs)
                let activeID = controller.canonicalActiveAppID
                // Prioritize pinned shortcuts for the current app + global layers
                let pinned = controller.allKnownShortcuts
                    .filter { pinSet.contains($0.id) }
                    .sorted { a, b in
                        let aRel = (a.appID == activeID || a.isGlobal)
                        let bRel = (b.appID == activeID || b.isGlobal)
                        if aRel != bRel { return aRel }
                        return a.appName < b.appName
                    }

                HStack(spacing: 10) {
                    HStack(spacing: 5) {
                        Image(systemName: "star.fill")
                            .font(.system(size: 11, weight: .bold))
                            .foregroundColor(Color(hex: "#FFD166"))
                        Text("PRACTICING")
                            .font(.system(size: 10, weight: .heavy, design: .rounded))
                            .foregroundColor(.white.opacity(0.65))
                        if controller.state.settings.pinnedStripClickThrough {
                            Text("PASS-THROUGH")
                                .font(.system(size: 8.5, weight: .heavy, design: .rounded))
                                .foregroundColor(Color(hex: "#58F2C8"))
                                .padding(.horizontal, 5)
                                .padding(.vertical, 1.5)
                                .background(Capsule().fill(Color(hex: "#58F2C8").opacity(0.16)))
                        }
                    }

                    if pinned.isEmpty {
                        Text("Pin any shortcut with ★ in the HUD (⌃⌥⌘/) to practice here.")
                            .font(.system(size: 11.5))
                            .foregroundColor(.white.opacity(0.6))
                            .lineLimit(1)
                        Spacer()
                    } else {
                        ScrollView(.horizontal, showsIndicators: false) {
                            HStack(spacing: 8) {
                                ForEach(pinned.prefix(8)) { item in
                                    HStack(spacing: 6) {
                                        KeycapStripView(tokens: item.tokens, size: .compact)
                                        Text(item.title)
                                            .font(.system(size: 11.5, weight: .medium))
                                            .foregroundColor(.white.opacity(0.92))
                                            .lineLimit(1)
                                    }
                                    .padding(.horizontal, 8)
                                    .padding(.vertical, 4)
                                    .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Color.white.opacity(0.08)))
                                    .help("\(item.appName): \(item.description)")
                                }
                            }
                        }
                    }

                    Button(action: { controller.toggleHUD(forceOpen: true) }) {
                        Image(systemName: "rectangle.grid.2x2")
                            .font(.system(size: 11.5, weight: .semibold))
                            .foregroundColor(.white.opacity(0.75))
                    }
                    .buttonStyle(.plain)
                    .help("Open Full Overlay (⌃⌥⌘/)")

                    Button(action: { controller.togglePinnedStrip() }) {
                        Image(systemName: "xmark")
                            .font(.system(size: 10, weight: .bold))
                            .foregroundColor(.white.opacity(0.55))
                    }
                    .buttonStyle(.plain)
                    .help("Hide Practice Strip (⌃⌥⌘H)")
                }
                .padding(.horizontal, 14)
                .padding(.vertical, 8)
                .background(
                    ZStack {
                        VisualEffectBlur(material: .hudWindow, blendingMode: .behindWindow)
                        Color(red: 0.04, green: 0.05, blue: 0.08).opacity(0.84)
                    }
                )
                .clipShape(Capsule())
                .overlay(Capsule().strokeBorder(Color.white.opacity(0.18), lineWidth: 0.9))
                .shadow(color: .black.opacity(0.5), radius: 14, x: 0, y: 6)
            }
        }
        .preferredColorScheme(.dark)
    }
}

// MARK: - 4. Spatial X-Ray On-UI Badges Overlay

public struct SpatialXRayOverlayView: View {
    @ObservedObject var controller: KeySightController
    public let screenFrame: CGRect

    public var body: some View {
        ZStack(alignment: .topLeading) {
            // Subtle dim scrim so floating keycap labels pop effortlessly
            Color.black.opacity(0.16)
                .ignoresSafeArea()
                .onTapGesture { controller.hideXRay() }

            // Anchored keycap badges directly over matched visible controls!
            ForEach(controller.xrayBadges) { badge in
                // Convert Cocoa global bottom-left rect -> SwiftUI view top-left local coords
                let localX = badge.screenRect.midX - screenFrame.origin.x
                let localY = (screenFrame.maxY - badge.screenRect.midY)

                VStack(spacing: 2) {
                    KeycapStripView(tokens: badge.shortcut.tokens, size: .compact, highlight: true)
                    Text(badge.shortcut.title)
                        .font(.system(size: 9.5, weight: .semibold))
                        .foregroundColor(.white)
                        .lineLimit(1)
                        .padding(.horizontal, 5)
                        .padding(.vertical, 1.5)
                        .background(Capsule().fill(Color.black.opacity(0.82)))
                }
                .position(x: max(60, min(screenFrame.width - 60, localX)), y: max(36, min(screenFrame.height - 36, localY)))
                .help("\(badge.shortcut.title): \(badge.shortcut.description)")
            }

            // Docked Legend Card at Bottom-Center for ALL unmapped app + Spaceman + Power essentials
            VStack {
                Spacer()
                HStack(spacing: 14) {
                    HStack(spacing: 7) {
                        Image(systemName: "viewfinder.circle.fill")
                            .foregroundColor(Color(hex: "#58F2C8"))
                        Text("X-RAY · \(controller.activeAppName)")
                            .font(.system(size: 12, weight: .heavy, design: .rounded))
                            .foregroundColor(.white)
                        Text("\(controller.xrayBadges.count) UI controls mapped")
                            .font(.system(size: 11))
                            .foregroundColor(.white.opacity(0.7))
                    }

                    Divider().frame(height: 16).background(Color.white.opacity(0.2))

                    ScrollView(.horizontal, showsIndicators: false) {
                        HStack(spacing: 8) {
                            ForEach(controller.shortcutsForActiveApp().filter(\.essential).prefix(8)) { item in
                                HStack(spacing: 5) {
                                    KeycapStripView(tokens: item.tokens, size: .compact)
                                    Text(item.title)
                                        .font(.system(size: 11, weight: .medium))
                                        .foregroundColor(.white.opacity(0.9))
                                        .lineLimit(1)
                                }
                                .padding(.horizontal, 7)
                                .padding(.vertical, 4)
                                .background(RoundedRectangle(cornerRadius: 7).fill(Color.white.opacity(0.08)))
                            }
                        }
                    }

                    Button("Full HUD") {
                        controller.hideXRay()
                        controller.toggleHUD(forceOpen: true)
                    }
                    .buttonStyle(.borderedProminent)
                    .controlSize(.small)

                    Button("Close (Esc)") {
                        controller.hideXRay()
                    }
                    .buttonStyle(.bordered)
                    .controlSize(.small)
                }
                .padding(.horizontal, 16)
                .padding(.vertical, 10)
                .background(
                    ZStack {
                        VisualEffectBlur(material: .hudWindow, blendingMode: .behindWindow)
                        Color(red: 0.05, green: 0.06, blue: 0.09).opacity(0.92)
                    }
                )
                .clipShape(RoundedRectangle(cornerRadius: 16, style: .continuous))
                .overlay(RoundedRectangle(cornerRadius: 16).strokeBorder(Color(hex: "#58F2C8").opacity(0.45), lineWidth: 1.2))
                .contentShape(RoundedRectangle(cornerRadius: 16, style: .continuous))
                .onTapGesture { } // Isolate legend clicks from closing scrim
                .shadow(color: .black.opacity(0.6), radius: 22, x: 0, y: 10)
                .padding(.horizontal, 36)
                .padding(.bottom, 26)
            }
        }
        .frame(width: screenFrame.width, height: screenFrame.height)
        .preferredColorScheme(.dark)
    }
}
