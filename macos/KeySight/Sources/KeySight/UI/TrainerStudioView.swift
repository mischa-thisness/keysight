import AppKit
import SwiftUI

/// Interactive Shortcut Trainer Studio:
/// 1. Live Keypress Arena — physically press the real shortcut chord on your keyboard!
///    (Works BOTH with CGEventTap swallowing dangerous chords AND via NSEvent local monitor even before Accessibility!)
/// 2. 4-Choice Speed Quiz
/// 3. Guided App Tours (Antigravity, Spaceman, macOS Power/Sleep/Lock, Hammerspoon, Chrome, Finder+Ghostty, Beeper+Fastmail)
/// 4. Mastery & Mouse-Miss Weak-Spot Dashboard
@MainActor
private final class TrainerMonitorHolder {
    static let shared = TrainerMonitorHolder()
    var localMonitor: Any? = nil
    var flagsMonitor: Any? = nil
}

public struct TrainerStudioView: View {
    @ObservedObject var controller: KeySightController

    public var body: some View {
        VStack(spacing: 0) {
            topHeader
            Divider().background(Color.white.opacity(0.10))

            Group {
                switch controller.trainerTab {
                case .liveArena:   liveArenaView
                case .speedQuiz:   speedQuizView
                case .guidedTours: guidedToursView
                case .analytics:   analyticsView
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .background(Color(red: 0.055, green: 0.065, blue: 0.095))
        .preferredColorScheme(.dark)
        .onAppear { installLocalMonitors() }
        .onDisappear { removeLocalMonitors() }
        .onChange(of: controller.trainerTab) { _, newTab in
            controller.isArenaListening = (newTab == .liveArena)
            controller.eventEngine.isTrainerCapturing = (newTab == .liveArena)
            if newTab == .liveArena || newTab == .speedQuiz {
                controller.pickNextDrillCard()
            }
        }
    }

    // MARK: - Top Header & Tabs

    private var topHeader: some View {
        HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 2) {
                Text("KeySight Trainer Studio")
                    .font(.system(size: 16, weight: .bold))
                    .foregroundColor(.white)
                Text("SM-2 Spaced Repetition · Safe Physical Keypress Capture · Real-World Mastery Sync")
                    .font(.system(size: 11))
                    .foregroundColor(.white.opacity(0.55))
            }

            Spacer()

            HStack(spacing: 5) {
                ForEach(TrainerTab.allCases) { tab in
                    let active = controller.trainerTab == tab
                    Button(action: {
                        if controller.trainerTab != tab {
                            controller.activeTour = nil
                            controller.trainerTab = tab
                        }
                    }) {
                        Text(tab.rawValue)
                            .font(.system(size: 11.5, weight: active ? .bold : .medium))
                            .foregroundColor(active ? Color.black.opacity(0.92) : .white.opacity(0.82))
                            .padding(.horizontal, 11)
                            .padding(.vertical, 6)
                            .background(Capsule().fill(active ? Color(hex: "#58F2C8") : Color.white.opacity(0.08)))
                    }
                    .buttonStyle(.plain)
                }
            }
        }
        .padding(.horizontal, 20)
        .padding(.top, 28)
        .padding(.bottom, 12)
    }

    // MARK: - Scope Bar (Shared by Live Arena & Quiz)

    private var drillScopeBar: some View {
        HStack(spacing: 10) {
            if let tour = controller.activeTour {
                HStack(spacing: 8) {
                    Image(systemName: tour.sfSymbol)
                        .foregroundColor(Color(hex: tour.accentHex))
                    Text("Guided Tour: \(tour.title)")
                        .font(.system(size: 12.5, weight: .bold))
                        .foregroundColor(.white)
                    Text("Step \(min(controller.tourIndex + 1, tour.shortcutIDs.count)) / \(tour.shortcutIDs.count)")
                        .font(.system(size: 11, weight: .semibold, design: .rounded))
                        .foregroundColor(Color(hex: "#58F2C8"))
                        .padding(.horizontal, 7)
                        .padding(.vertical, 2)
                        .background(Capsule().fill(Color(hex: "#58F2C8").opacity(0.16)))
                    Button("Exit Tour") {
                        controller.activeTour = nil
                        controller.pickNextDrillCard()
                    }
                    .buttonStyle(.bordered)
                    .controlSize(.mini)
                }
            } else {
                Picker("Deck", selection: $controller.trainerScopeAppID) {
                    Text("\(controller.activeAppName) + Global").tag("__ACTIVE__")
                    Text("Mouse Misses (Weak Spots)").tag("__MISSED__")
                    Text("Practicing Now ★").tag("__PINNED__")
                    Text("All Apps & Layers").tag("__ALL__")
                    Divider()
                    ForEach(CuratedCatalog.allProfiles) { p in
                        Text(p.displayName).tag(p.id)
                    }
                }
                .pickerStyle(.menu)
                .frame(width: 240)
                .onChange(of: controller.trainerScopeAppID) { _, _ in
                    controller.pickNextDrillCard()
                }
            }

            Spacer()

            HStack(spacing: 14) {
                statPill(label: "Session", value: "\(controller.arenaSessionRight)/\(controller.arenaSessionTotal)", color: Color(hex: "#6BA8FF"))
                statPill(label: "Streak", value: "🔥 \(controller.arenaSessionStreak)", color: Color(hex: "#FFB84D"))
                statPill(label: "Mastered", value: "\(controller.state.masteredIDs.count)", color: Color(hex: "#45E6A6"))
            }
        }
        .padding(.horizontal, 24)
        .padding(.vertical, 12)
    }

    private func statPill(label: String, value: String, color: Color) -> some View {
        HStack(spacing: 5) {
            Text(label)
                .font(.system(size: 10.5))
                .foregroundColor(.white.opacity(0.55))
            Text(value)
                .font(.system(size: 11.5, weight: .bold, design: .rounded))
                .foregroundColor(color)
        }
        .padding(.horizontal, 9)
        .padding(.vertical, 4)
        .background(Capsule().fill(Color.white.opacity(0.06)))
    }

    // MARK: - Tab 1: Live Physical Keypress Arena

    private var liveArenaView: some View {
        VStack(spacing: 0) {
            drillScopeBar

            if let item = controller.currentDrillItem {
                let card = controller.state.cards[item.id] ?? SM2CardState()
                let isPlayable = !item.playableChords.isEmpty

                ScrollView {
                    VStack(spacing: 20) {
                        // Card Prompt
                        VStack(spacing: 10) {
                            HStack(spacing: 8) {
                                SourceBadgeView(source: item.source)
                                Text("\(item.appName)  ·  \(item.category)")
                                    .font(.system(size: 12, weight: .semibold))
                                    .foregroundColor(.white.opacity(0.65))
                                if card.mouseMisses > 0 {
                                    Text("Clicked with mouse \(card.mouseMisses)×")
                                        .font(.system(size: 11, weight: .bold))
                                        .foregroundColor(Color(hex: "#FFB84D"))
                                        .padding(.horizontal, 8)
                                        .padding(.vertical, 2)
                                        .background(Capsule().fill(Color(hex: "#FFB84D").opacity(0.18)))
                                }
                            }

                            Text(item.title)
                                .font(.system(size: 27, weight: .bold))
                                .foregroundColor(.white)
                                .multilineTextAlignment(.center)

                            Text(item.description)
                                .font(.system(size: 14))
                                .foregroundColor(.white.opacity(0.72))
                                .multilineTextAlignment(.center)
                                .frame(maxWidth: 640)
                        }
                        .padding(.top, 12)

                        // Interactive Keypress Stage
                        VStack(spacing: 14) {
                            if let winMsg = controller.arenaCorrectBanner {
                                VStack(spacing: 10) {
                                    KeycapStripView(tokens: item.tokens, size: .hero, highlight: true)
                                    Label(winMsg, systemImage: "checkmark.circle.fill")
                                        .font(.system(size: 15, weight: .bold))
                                        .foregroundColor(Color(hex: "#45E6A6"))
                                }
                            } else if !isPlayable {
                                // Hardware key / Trackpad gesture card (e.g. Power button or 3-Finger Swipe)
                                VStack(spacing: 12) {
                                    Text("Hardware / Gesture Shortcut — recall mentally then verify:")
                                        .font(.system(size: 12.5))
                                        .foregroundColor(.white.opacity(0.62))
                                    if controller.arenaHintLevel >= 1 {
                                        KeycapStripView(tokens: item.tokens, size: .hero, highlight: false)
                                        HStack(spacing: 12) {
                                            Button("Still Learning") { controller.markCurrentArenaSelfConfirm(knewIt: false) }
                                                .buttonStyle(.bordered)
                                            Button("Knew It ✓") { controller.markCurrentArenaSelfConfirm(knewIt: true) }
                                                .buttonStyle(.borderedProminent)
                                                .tint(Color(hex: "#45E6A6"))
                                        }
                                    } else {
                                        Button("Reveal Shortcut") { controller.arenaHintLevel = 2 }
                                            .buttonStyle(.borderedProminent)
                                            .controlSize(.large)
                                    }
                                }
                            } else {
                                // Live Modifier LEDs
                                HStack(spacing: 10) {
                                    modifierLED("⌃", active: controller.trainerLivePressedMods.contains(.control))
                                    modifierLED("⌥", active: controller.trainerLivePressedMods.contains(.option))
                                    modifierLED("⇧", active: controller.trainerLivePressedMods.contains(.shift))
                                    modifierLED("⌘", active: controller.trainerLivePressedMods.contains(.command))
                                }

                                Text("Press the real shortcut on your keyboard right now!")
                                    .font(.system(size: 13.5, weight: .medium))
                                    .foregroundColor(Color(hex: "#58F2C8"))

                                if !controller.arenaLastWrongTokens.isEmpty {
                                    HStack(spacing: 8) {
                                        Text("You pressed:")
                                            .font(.system(size: 12))
                                            .foregroundColor(Color(hex: "#FF7878"))
                                        KeycapStripView(tokens: controller.arenaLastWrongTokens, size: .regular)
                                        Text("— try again!")
                                            .font(.system(size: 12))
                                            .foregroundColor(Color(hex: "#FF7878"))
                                    }
                                }

                                // Progressive Hint Display
                                if controller.arenaHintLevel == 1, let firstChord = item.playableChords.first {
                                    HStack(spacing: 8) {
                                        Text("Hint (Modifiers):")
                                            .font(.system(size: 12, weight: .semibold))
                                            .foregroundColor(Color(hex: "#FFD166"))
                                        KeycapStripView(
                                            tokens: firstChord.modifiers.symbols.isEmpty ? ["No Modifiers"] : firstChord.modifiers.symbols + ["?"],
                                            size: .large
                                        )
                                    }
                                } else if controller.arenaHintLevel >= 2 {
                                    VStack(spacing: 6) {
                                        Text("Now press it to build muscle memory:")
                                            .font(.system(size: 12))
                                            .foregroundColor(.white.opacity(0.65))
                                        KeycapStripView(tokens: item.tokens, size: .hero)
                                    }
                                }
                            }
                        }
                        .frame(maxWidth: 680, minHeight: 165)
                        .padding(24)
                        .background(RoundedRectangle(cornerRadius: 20, style: .continuous).fill(Color.white.opacity(0.045)))
                        .overlay(
                            RoundedRectangle(cornerRadius: 20, style: .continuous)
                                .strokeBorder(
                                    controller.arenaCorrectBanner != nil
                                        ? Color(hex: "#45E6A6").opacity(0.8)
                                        : Color.white.opacity(0.12),
                                    lineWidth: 1.2
                                )
                        )

                        // Action Footer Controls
                        HStack(spacing: 12) {
                            Button(controller.arenaHintLevel == 0 ? "Hint: Modifiers (Esc)" : "Reveal Answer (Esc)") {
                                controller.arenaHintLevel = min(2, controller.arenaHintLevel + 1)
                            }
                            .buttonStyle(.bordered)
                            .disabled(controller.arenaHintLevel >= 2)

                            Button("Skip →") {
                                controller.pickNextDrillCard()
                            }
                            .buttonStyle(.bordered)

                            Button(controller.isPinned(item.id) ? "★ Pinned" : "☆ Pin to Strip") {
                                controller.togglePin(item.id)
                            }
                            .buttonStyle(.bordered)
                        }

                        Text(controller.isAccessibilityTrusted
                             ? "Safe Sandbox Capture ACTIVE — pressing ⌘W, ⌘Q, or ⌃⌘Q here is safely intercepted and will NOT close windows or lock your Mac."
                             : "Tip: Grant Accessibility for full system-chord swallowing (⌘Q/⌃⌘Q); standard app shortcuts work right now.")
                            .font(.system(size: 11))
                            .foregroundColor(.white.opacity(0.45))
                            .padding(.bottom, 16)
                    }
                    .padding(.horizontal, 28)
                    .frame(maxWidth: .infinity)
                }
            } else {
                Text("No shortcuts available in this deck.")
                    .foregroundColor(.white.opacity(0.6))
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }
    }

    private func modifierLED(_ symbol: String, active: Bool) -> some View {
        Text(symbol)
            .font(.system(size: 18, weight: .bold, design: .rounded))
            .foregroundColor(active ? .black : .white.opacity(0.38))
            .frame(width: 44, height: 38)
            .background(
                RoundedRectangle(cornerRadius: 9, style: .continuous)
                    .fill(active ? Color(hex: "#58F2C8") : Color.white.opacity(0.06))
            )
            .overlay(
                RoundedRectangle(cornerRadius: 9, style: .continuous)
                    .strokeBorder(active ? Color.white.opacity(0.7) : Color.white.opacity(0.14), lineWidth: 1)
            )
            .animation(.easeOut(duration: 0.08), value: active)
    }

    // MARK: - Tab 2: 4-Choice Speed Quiz

    private var speedQuizView: some View {
        VStack(spacing: 0) {
            drillScopeBar
            if let item = controller.currentDrillItem {
                ScrollView {
                    VStack(spacing: 22) {
                        VStack(spacing: 8) {
                            Text("\(item.appName)  ·  \(item.category)")
                                .font(.system(size: 12, weight: .semibold))
                                .foregroundColor(item.source.accentColor)
                            Text(item.title)
                                .font(.system(size: 25, weight: .bold))
                                .foregroundColor(.white)
                                .multilineTextAlignment(.center)
                            Text(item.description)
                                .font(.system(size: 13.5))
                                .foregroundColor(.white.opacity(0.70))
                                .multilineTextAlignment(.center)
                                .frame(maxWidth: 620)
                        }

                        LazyVGrid(columns: [GridItem(.flexible(), spacing: 14), GridItem(.flexible(), spacing: 14)], spacing: 14) {
                            ForEach(Array(controller.drillChoices.enumerated()), id: \.element.id) { idx, choice in
                                let answered = controller.quizPickedID != nil
                                let isRight = choice.id == item.id
                                let isPicked = choice.id == controller.quizPickedID

                                Button(action: { controller.submitQuizChoice(choice) }) {
                                    ZStack(alignment: .topLeading) {
                                        HStack {
                                            Spacer()
                                            KeycapStripView(tokens: choice.tokens, size: .large, highlight: answered && isRight)
                                            Spacer()
                                        }
                                        .padding(.vertical, 20)

                                        Text("\(idx + 1)")
                                            .font(.system(size: 10, weight: .heavy, design: .rounded))
                                            .foregroundColor(.white.opacity(0.42))
                                            .padding(.horizontal, 9)
                                            .padding(.vertical, 6)
                                    }
                                    .background(
                                        RoundedRectangle(cornerRadius: 14, style: .continuous)
                                            .fill(
                                                answered && isRight ? Color(hex: "#45E6A6").opacity(0.22)
                                                : answered && isPicked ? Color(hex: "#FF6B6B").opacity(0.22)
                                                : Color.white.opacity(0.06)
                                            )
                                    )
                                    .overlay(
                                        RoundedRectangle(cornerRadius: 14, style: .continuous)
                                            .strokeBorder(
                                                answered && isRight ? Color(hex: "#45E6A6")
                                                : answered && isPicked ? Color(hex: "#FF6B6B")
                                                : Color.white.opacity(0.14),
                                                lineWidth: 1.2
                                            )
                                    )
                                }
                                .buttonStyle(.plain)
                                .disabled(answered)
                            }
                        }
                        .frame(maxWidth: 640)

                        if controller.quizPickedID != nil {
                            HStack(spacing: 14) {
                                let ok = controller.quizPickedID == item.id
                                Text(ok ? "✓ Spot on!" : "Correct shortcut: \(item.keyString)")
                                    .font(.system(size: 14, weight: .bold))
                                    .foregroundColor(ok ? Color(hex: "#45E6A6") : Color(hex: "#FFB84D"))
                                Button("Next Card (Enter) →") {
                                    controller.pickNextDrillCard()
                                }
                                .buttonStyle(.borderedProminent)
                                .tint(Color(hex: "#58F2C8"))
                            }
                        } else {
                            Text("Tip: Press keys 1–4 to answer rapidly, then Enter for next card.")
                                .font(.system(size: 11))
                                .foregroundColor(.white.opacity(0.45))
                        }
                    }
                    .padding(28)
                    .frame(maxWidth: .infinity)
                }
            } else {
                VStack(spacing: 10) {
                    Text("No shortcuts available in this deck.")
                        .font(.system(size: 14, weight: .semibold))
                        .foregroundColor(.white.opacity(0.75))
                    Button("Switch to All Apps") {
                        controller.trainerScopeAppID = "__ALL__"
                        controller.pickNextDrillCard()
                    }
                    .buttonStyle(.bordered)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }
    }

    // MARK: - Tab 3: Guided App Tours

    private var guidedToursView: some View {
        ScrollView {
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 380), spacing: 14)], spacing: 14) {
                ForEach(CuratedCatalog.guidedTours) { tour in
                    let masteredInTour = tour.shortcutIDs.filter { controller.isMastered($0) }.count
                    let pct = Double(masteredInTour) / Double(max(1, tour.shortcutIDs.count))

                    VStack(alignment: .leading, spacing: 12) {
                        HStack(spacing: 10) {
                            ZStack {
                                RoundedRectangle(cornerRadius: 10, style: .continuous)
                                    .fill(Color(hex: tour.accentHex).opacity(0.20))
                                    .frame(width: 38, height: 38)
                                Image(systemName: tour.sfSymbol)
                                    .font(.system(size: 17, weight: .bold))
                                    .foregroundColor(Color(hex: tour.accentHex))
                            }
                            VStack(alignment: .leading, spacing: 2) {
                                Text(tour.title)
                                    .font(.system(size: 15, weight: .bold))
                                    .foregroundColor(.white)
                                Text("\(tour.shortcutIDs.count) essential shortcuts · \(masteredInTour) mastered")
                                    .font(.system(size: 11.5))
                                    .foregroundColor(.white.opacity(0.6))
                            }
                            Spacer()
                        }

                        Text(tour.subtitle)
                            .font(.system(size: 12.5))
                            .foregroundColor(.white.opacity(0.75))
                            .fixedSize(horizontal: false, vertical: true)

                        ProgressView(value: pct)
                            .tint(Color(hex: tour.accentHex))

                        HStack {
                            Spacer()
                            Button("Start Live Keypress Tour →") {
                                controller.openTrainer(tab: .liveArena, tour: tour)
                            }
                            .buttonStyle(.borderedProminent)
                            .tint(Color(hex: tour.accentHex))
                            .controlSize(.small)
                        }
                    }
                    .padding(16)
                    .background(RoundedRectangle(cornerRadius: 15, style: .continuous).fill(Color.white.opacity(0.05)))
                    .overlay(RoundedRectangle(cornerRadius: 15, style: .continuous).strokeBorder(Color.white.opacity(0.12), lineWidth: 0.9))
                }
            }
            .padding(22)
        }
    }

    // MARK: - Tab 4: Mastery Analytics & Mouse-Miss Weak Spots

    private var analyticsView: some View {
        let missedItems = controller.allKnownShortcuts
            .filter { (controller.state.cards[$0.id]?.mouseMisses ?? 0) > 0 }
            .sorted { (controller.state.cards[$0.id]?.mouseMisses ?? 0) > (controller.state.cards[$1.id]?.mouseMisses ?? 0) }
        let knownIDs = Set(controller.curatedAndConfigShortcuts.map(\.id))
        let trackedMastered = Set(controller.state.masteredIDs).intersection(knownIDs).count

        return ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                HStack(spacing: 12) {
                    metricCard("Mastered", value: "\(trackedMastered)", sub: "of \(knownIDs.count) tracked", hex: "#45E6A6")
                    metricCard("Real-World Uses", value: "\(controller.state.totalShortcutsUsedLive)", sub: "detected passively in apps", hex: "#6BA8FF")
                    metricCard("Mouse Misses Caught", value: "\(controller.state.totalMouseMissesCaught)", sub: "menu/button clicks coached", hex: "#FFB84D")
                    metricCard("Daily Streak", value: "\(controller.state.dailyStreakDays)d", sub: "active training streak", hex: "#B57BFF")
                }

                // Weak Spots Section
                VStack(alignment: .leading, spacing: 10) {
                    HStack {
                        Text("MOUSE-CLICKED WEAK SPOTS (HIGHEST ROI TO DRILL)")
                            .font(.system(size: 11, weight: .heavy, design: .rounded))
                            .foregroundColor(Color(hex: "#FFB84D"))
                        Spacer()
                        if !missedItems.isEmpty {
                            Button("Drill Weak Spots Now →") {
                                controller.trainerScopeAppID = "__MISSED__"
                                controller.trainerTab = .liveArena
                            }
                            .buttonStyle(.borderedProminent)
                            .tint(Color(hex: "#FFB84D"))
                            .controlSize(.small)
                        }
                    }

                    if missedItems.isEmpty {
                        Text("No mouse misses recorded yet! Keep KeySight running — whenever you click a menu item that has a keyboard shortcut, it will automatically appear here for targeted practice.")
                            .font(.system(size: 12.5))
                            .foregroundColor(.white.opacity(0.58))
                            .padding(14)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .background(RoundedRectangle(cornerRadius: 12).fill(Color.white.opacity(0.04)))
                    } else {
                        ForEach(missedItems.prefix(10)) { item in
                            let misses = controller.state.cards[item.id]?.mouseMisses ?? 0
                            HStack {
                                VStack(alignment: .leading, spacing: 2) {
                                    Text("\(item.title)  ·  \(item.appName)")
                                        .font(.system(size: 12.5, weight: .semibold))
                                        .foregroundColor(.white)
                                    Text(item.description)
                                        .font(.system(size: 11))
                                        .foregroundColor(.white.opacity(0.6))
                                        .lineLimit(1)
                                }
                                Spacer()
                                Text("Clicked \(misses)×")
                                    .font(.system(size: 11, weight: .bold))
                                    .foregroundColor(Color(hex: "#FFB84D"))
                                KeycapStripView(tokens: item.tokens, size: .compact, highlight: true)
                            }
                            .padding(10)
                            .background(RoundedRectangle(cornerRadius: 10).fill(Color.white.opacity(0.05)))
                        }
                    }
                }

                // Per-App Mastery Progress
                VStack(alignment: .leading, spacing: 10) {
                    Text("MASTERY BY APP & SYSTEM LAYER")
                        .font(.system(size: 11, weight: .heavy, design: .rounded))
                        .foregroundColor(Color(hex: "#8BB8FF"))

                    LazyVGrid(columns: [GridItem(.adaptive(minimum: 260), spacing: 10)], spacing: 10) {
                        ForEach(CuratedCatalog.allProfiles) { profile in
                            let appItems = controller.curatedAndConfigShortcuts.filter { $0.appID == profile.id }
                            let done = appItems.filter { controller.isMastered($0.id) }.count
                            let frac = Double(done) / Double(max(1, appItems.count))
                            VStack(alignment: .leading, spacing: 6) {
                                HStack {
                                    Image(systemName: profile.sfSymbol)
                                        .foregroundColor(Color(hex: profile.accentHex))
                                    Text(profile.displayName)
                                        .font(.system(size: 12.5, weight: .semibold))
                                        .foregroundColor(.white)
                                        .lineLimit(1)
                                    Spacer()
                                    Text("\(done)/\(appItems.count)")
                                        .font(.system(size: 11, weight: .bold, design: .rounded))
                                        .foregroundColor(.white.opacity(0.65))
                                }
                                ProgressView(value: frac)
                                    .tint(Color(hex: profile.accentHex))
                            }
                            .padding(11)
                            .background(RoundedRectangle(cornerRadius: 11).fill(Color.white.opacity(0.045)))
                        }
                    }
                }
            }
            .padding(22)
        }
    }

    private func metricCard(_ title: String, value: String, sub: String, hex: String) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(title.uppercased())
                .font(.system(size: 10, weight: .heavy, design: .rounded))
                .foregroundColor(.white.opacity(0.55))
            Text(value)
                .font(.system(size: 26, weight: .bold, design: .rounded))
                .foregroundColor(Color(hex: hex))
            Text(sub)
                .font(.system(size: 11))
                .foregroundColor(.white.opacity(0.5))
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: 13).fill(Color.white.opacity(0.05)))
        .overlay(RoundedRectangle(cornerRadius: 13).strokeBorder(Color(hex: hex).opacity(0.28), lineWidth: 0.9))
    }

    // MARK: - Local Event Monitors (Scoped Strictly to Trainer Window!)

    private func installLocalMonitors() {
        removeLocalMonitors()
        let ctrl = controller
        TrainerMonitorHolder.shared.flagsMonitor = NSEvent.addLocalMonitorForEvents(matching: .flagsChanged) { event in
            guard let win = event.window, win == NSApp.keyWindow, win.title.contains("Trainer") else {
                return event
            }
            ctrl.trainerLivePressedMods = KeyModifiers(nsFlags: event.modifierFlags)
            return event
        }
        TrainerMonitorHolder.shared.localMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { event in
            // Strictly scope capture to the Trainer window so typing in HUD / Settings / Editor is never stolen!
            guard let win = event.window, win == NSApp.keyWindow, win.title.contains("Trainer") else {
                return event
            }
            if ctrl.trainerTab == .speedQuiz {
                let mods = KeyModifiers(nsFlags: event.modifierFlags)
                if mods.isEmpty {
                    if let ch = event.charactersIgnoringModifiers, let digit = Int(ch), digit >= 1, digit <= ctrl.drillChoices.count, ctrl.quizPickedID == nil {
                        ctrl.submitQuizChoice(ctrl.drillChoices[digit - 1])
                        return nil
                    }
                    if (event.keyCode == 36 || event.keyCode == 76) && ctrl.quizPickedID != nil {
                        ctrl.pickNextDrillCard()
                        return nil
                    }
                }
                return event
            }
            // If CGEventTap already handles capture, skip duplicate handling; otherwise capture cleanly here!
            if ctrl.eventEngine.isEventTapActive && ctrl.eventEngine.isTrainerCapturing {
                return event
            }
            guard ctrl.trainerTab == .liveArena else { return event }
            let mods = KeyModifiers(nsFlags: event.modifierFlags)
            let handled = ctrl.handleTrainerPhysicalKey(
                modifiers: mods,
                keyCode: event.keyCode,
                characters: event.charactersIgnoringModifiers
            )
            return handled ? nil : event
        }
    }

    private func removeLocalMonitors() {
        if let m = TrainerMonitorHolder.shared.localMonitor {
            NSEvent.removeMonitor(m)
            TrainerMonitorHolder.shared.localMonitor = nil
        }
        if let f = TrainerMonitorHolder.shared.flagsMonitor {
            NSEvent.removeMonitor(f)
            TrainerMonitorHolder.shared.flagsMonitor = nil
        }
    }
}
