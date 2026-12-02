import AppKit
import SwiftUI

public struct ContextHUDView: View {
    @ObservedObject var controller: KeySightController
    @FocusState private var isSearchFocused: Bool

    public var body: some View {
        let items = controller.filteredHUDShortcuts()
        let grouped = groupItems(items)
        let categories = computeCategories()

        ZStack {
            VisualEffectBlur(material: .hudWindow, blendingMode: .behindWindow)
            Color(red: 0.045, green: 0.055, blue: 0.085)
                .opacity(controller.state.settings.hudOpacity)

            VStack(spacing: 0) {
                headerBar
                scopeAndSearchBar(categories: categories, count: items.count)
                if controller.hudScope == .allApps && controller.searchQuery.isEmpty {
                    allAppsStrip
                }
                if (controller.hudScope == .liveMenus || controller.hudScope == .activeApp) && controller.searchQuery.isEmpty && !controller.runningApps.isEmpty {
                    runningAppsLiveBar
                }
                if !controller.isAccessibilityTrusted {
                    accessibilityBanner
                }
                Divider().background(Color.white.opacity(0.10))
                contentGrid(grouped: grouped, totalCount: items.count)
                Divider().background(Color.white.opacity(0.10))
                footerBar
            }
        }
        .clipShape(RoundedRectangle(cornerRadius: 20, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 20, style: .continuous)
                .strokeBorder(
                    LinearGradient(
                        colors: [Color.white.opacity(0.24), Color.white.opacity(0.08)],
                        startPoint: .topLeading,
                        endPoint: .bottomTrailing
                    ),
                    lineWidth: 1.0
                )
        )
        .shadow(color: .black.opacity(0.65), radius: 34, x: 0, y: 18)
        .preferredColorScheme(.dark)
        .background(
            Button("") { isSearchFocused = true }
                .keyboardShortcut("f", modifiers: .command)
                .opacity(0)
                .allowsHitTesting(false)
        )
        .onAppear {
            if !controller.isHUDPeekMode {
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.05) {
                    isSearchFocused = true
                }
            }
        }
        .onChange(of: controller.isHUDVisible) { _, visible in
            if visible && !controller.isHUDPeekMode {
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.06) {
                    isSearchFocused = true
                }
            }
        }
        .onExitCommand {
            if !controller.searchQuery.isEmpty {
                controller.searchQuery = ""
            } else {
                controller.hideHUD()
            }
        }
        .sheet(item: $controller.editingShortcut) { item in
            if let vm = controller.editorVM {
                ShortcutEditorView(controller: controller, existing: item, vm: vm)
            }
        }
        .sheet(isPresented: $controller.isAddingCustom) {
            if let vm = controller.editorVM {
                ShortcutEditorView(controller: controller, existing: nil, vm: vm)
            }
        }
    }

    // MARK: - Header Bar

    private var headerBar: some View {
        HStack(spacing: 12) {
            // Active App Badge
            HStack(spacing: 9) {
                if let icon = controller.activeAppIcon {
                    Image(nsImage: icon)
                        .resizable()
                        .frame(width: 26, height: 26)
                        .clipShape(RoundedRectangle(cornerRadius: 6, style: .continuous))
                } else {
                    Image(systemName: "command.square.fill")
                        .font(.system(size: 22))
                        .foregroundColor(Color(hex: "#58F2C8"))
                }

                VStack(alignment: .leading, spacing: 1) {
                    HStack(spacing: 7) {
                        Text(controller.activeAppName)
                            .font(.system(size: 15, weight: .bold))
                            .foregroundColor(.white)
                        if controller.isHUDPeekMode {
                            Text("PEEK · Tap Space to Pin")
                                .font(.system(size: 10, weight: .heavy, design: .rounded))
                                .foregroundColor(Color(hex: "#58F2C8"))
                                .padding(.horizontal, 7)
                                .padding(.vertical, 2)
                                .background(Capsule().fill(Color(hex: "#58F2C8").opacity(0.18)))
                        }
                        if !controller.liveMenuShortcuts.isEmpty {
                            Text("\(controller.liveMenuShortcuts.count) Live Menu Keys")
                                .font(.system(size: 10, weight: .semibold, design: .rounded))
                                .foregroundColor(Color(hex: "#5CE0B2"))
                                .padding(.horizontal, 7)
                                .padding(.vertical, 2)
                                .background(Capsule().fill(Color(hex: "#5CE0B2").opacity(0.14)))
                        }
                    }
                    Text("Every feature, shortcut & plain-English action · live-synced with Spaceman, Hammerspoon, Hex, Q12 HE & macOS")
                        .font(.system(size: 11))
                        .foregroundColor(.white.opacity(0.56))
                }
            }

            Spacer()

            // Quick Mode Action Buttons
            HStack(spacing: 7) {
                Button(action: { controller.openTrainer(tab: .liveArena) }) {
                    Label("Train", systemImage: "gamecontroller.fill")
                        .font(.system(size: 11.5, weight: .semibold))
                }
                .buttonStyle(.borderedProminent)
                .tint(Color(hex: "#5865F2"))
                .controlSize(.small)
                .help("Open Interactive Live Keypress Trainer (⌃⌥⌘L)")

                Button(action: {
                    controller.hideHUD()
                    controller.toggleXRay()
                }) {
                    Label("X-Ray", systemImage: "viewfinder")
                        .font(.system(size: 11.5, weight: .semibold))
                }
                .buttonStyle(.bordered)
                .controlSize(.small)
                .help("Float shortcut badges directly over buttons in \(controller.activeAppName) (⌃⌥⌘X)")

                Button(action: { controller.togglePinnedStrip() }) {
                    Label("Strip", systemImage: controller.isPinnedStripVisible ? "pin.fill" : "pin")
                        .font(.system(size: 11.5, weight: .semibold))
                }
                .buttonStyle(.bordered)
                .tint(controller.isPinnedStripVisible ? Color(hex: "#FFD166") : nil)
                .controlSize(.small)
                .help("Toggle Always-On Pinned Practice Strip (⌃⌥⌘H)")

                Button(action: { controller.openKeychronStudio() }) {
                    HStack(spacing: 4) {
                        Circle()
                            .fill(controller.keychronSnapshot != nil ? Color(hex: "#45E6A6") : Color.white.opacity(0.35))
                            .frame(width: 6, height: 6)
                        Text("Q12 HE")
                            .font(.system(size: 11.5, weight: .semibold))
                    }
                }
                .buttonStyle(.bordered)
                .controlSize(.small)
                .help("Open Keychron Q12 HE Live Firmware Studio (⌃⌥⌘G)")

                Button(action: { controller.openEditor(for: nil) }) {
                    Image(systemName: "plus")
                        .font(.system(size: 11.5, weight: .bold))
                }
                .buttonStyle(.bordered)
                .controlSize(.small)
                .help("Add Custom Shortcut")

                Button(action: {
                    controller.reloadLiveConfig(reason: "manual refresh")
                    controller.refreshRunningApps()
                    controller.refreshKeychronFirmware()
                    controller.refreshLiveMenusForActiveApp(force: true)
                }) {
                    Image(systemName: "arrow.clockwise")
                        .font(.system(size: 11.5, weight: .semibold))
                }
                .buttonStyle(.bordered)
                .controlSize(.small)
                .help("Rescan Live App Menus & Config Files")

                Button(action: { controller.openSettings() }) {
                    Image(systemName: "gearshape.fill")
                        .font(.system(size: 11.5))
                }
                .buttonStyle(.bordered)
                .controlSize(.small)
                .help("KeySight Settings")

                if controller.isHUDPeekMode {
                    Button("Pin") { controller.pinPeekHUD() }
                        .buttonStyle(.borderedProminent)
                        .tint(Color(hex: "#58F2C8"))
                        .controlSize(.small)
                }

                Button(action: { controller.hideHUD() }) {
                    Image(systemName: "xmark")
                        .font(.system(size: 11, weight: .bold))
                        .foregroundColor(.white.opacity(0.65))
                        .frame(width: 24, height: 24)
                        .background(Circle().fill(Color.white.opacity(0.09)))
                }
                .buttonStyle(.plain)
                .help("Close Overlay (Esc)")
            }
        }
        .padding(.horizontal, 18)
        .padding(.top, 14)
        .padding(.bottom, 10)
    }

    // MARK: - Scope Tabs, Fuzzy Search & Category Chips

    private func scopeAndSearchBar(categories: [String], count: Int) -> some View {
        let conflictCount = controller.auditEntries.filter(\.isConflict).count
        return VStack(spacing: 9) {
            HStack(spacing: 10) {
                // Scope Segmented Pills
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 5) {
                        ForEach(HUDScope.allCases) { scope in
                            let selected = controller.hudScope == scope
                            let isAudit = scope == .auditConflicts
                            let activeBg = isAudit ? Color(hex: "#FFB84D") : Color(hex: "#58F2C8")
                            let inactiveBg = (isAudit && conflictCount > 0)
                                ? Color(hex: "#FFB84D").opacity(0.18)
                                : Color.white.opacity(0.08)
                            Button(action: {
                                controller.hudScope = scope
                                controller.selectedCategory = "All"
                                if scope == .allApps { controller.selectedAppFilterID = nil }
                            }) {
                                HStack(spacing: 5) {
                                    Image(systemName: scope.icon)
                                        .font(.system(size: 10.5))
                                    Text(isAudit && conflictCount > 0 ? "\(scope.rawValue) (\(conflictCount))" : scope.rawValue)
                                        .font(.system(size: 11.5, weight: selected ? .bold : .medium))
                                }
                                .foregroundColor(selected ? Color.black.opacity(0.92) : (isAudit && conflictCount > 0 ? Color(hex: "#FFD166") : Color.white.opacity(0.82)))
                                .padding(.horizontal, 10)
                                .padding(.vertical, 5.5)
                                .background(Capsule().fill(selected ? activeBg : inactiveBg))
                            }
                            .buttonStyle(.plain)
                        }
                    }
                }

                // Fuzzy Search Input
                HStack(spacing: 7) {
                    Image(systemName: "magnifyingglass")
                        .font(.system(size: 12))
                        .foregroundColor(.white.opacity(0.5))
                    TextField("Search any app, feature, or key (⌘F · e.g. spaceman, sleep, lock)…", text: $controller.searchQuery)
                        .textFieldStyle(.plain)
                        .font(.system(size: 12.5))
                        .foregroundColor(.white)
                        .focused($isSearchFocused)
                    if !controller.searchQuery.isEmpty {
                        Button(action: { controller.searchQuery = "" }) {
                            Image(systemName: "xmark.circle.fill")
                                .foregroundColor(.white.opacity(0.5))
                        }
                        .buttonStyle(.plain)
                    }
                    Text("\(count)")
                        .font(.system(size: 10.5, weight: .bold, design: .rounded))
                        .foregroundColor(.white.opacity(0.55))
                        .padding(.horizontal, 6)
                        .padding(.vertical, 2)
                        .background(Capsule().fill(Color.white.opacity(0.08)))
                }
                .padding(.horizontal, 11)
                .padding(.vertical, 6)
                .frame(minWidth: 280, maxWidth: 400)
                .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Color.white.opacity(0.08)))
                .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(isSearchFocused ? Color(hex: "#58F2C8").opacity(0.65) : Color.white.opacity(0.14), lineWidth: 1))
            }

            // Category Filter Chips + Hide Mastered Toggle (always reachable!)
            if controller.searchQuery.isEmpty && (categories.count > 2 || controller.state.settings.hideMasteredInHUD || controller.hudScope != .auditConflicts) {
                HStack(spacing: 8) {
                    if categories.count > 2 {
                        ScrollView(.horizontal, showsIndicators: false) {
                            HStack(spacing: 5) {
                                ForEach(categories, id: \.self) { cat in
                                    let active = controller.selectedCategory == cat
                                    Button(action: { controller.selectedCategory = cat }) {
                                        Text(cat)
                                            .font(.system(size: 11, weight: active ? .semibold : .medium))
                                            .foregroundColor(active ? .white : .white.opacity(0.65))
                                            .padding(.horizontal, 9)
                                            .padding(.vertical, 3.5)
                                            .background(Capsule().fill(active ? Color(hex: "#5865F2").opacity(0.75) : Color.white.opacity(0.06)))
                                    }
                                    .buttonStyle(.plain)
                                }
                            }
                        }
                    } else {
                        Spacer()
                    }

                    if controller.hudScope != .auditConflicts {
                        Toggle(isOn: Binding(
                            get: { controller.state.settings.hideMasteredInHUD },
                            set: { val in controller.updateSettings { $0.hideMasteredInHUD = val } }
                        )) {
                            Text("Hide Mastered")
                                .font(.system(size: 11, weight: .medium))
                                .foregroundColor(.white.opacity(0.72))
                        }
                        .toggleStyle(.checkbox)
                        .fixedSize()
                    }
                }
            }
        }
        .padding(.horizontal, 18)
        .padding(.bottom, 10)
    }

    // MARK: - Live Running Apps Bar (Inspect Any Currently Loaded App Instantly!)

    private var runningAppsLiveBar: some View {
        HStack(spacing: 8) {
            Text("LOADED APPS:")
                .font(.system(size: 9.5, weight: .heavy, design: .rounded))
                .foregroundColor(.white.opacity(0.45))

            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 5) {
                    ForEach(controller.runningApps) { app in
                        let isSelected = (app.id == controller.activeAppBundleID)
                        Button(action: { controller.inspectRunningApp(app) }) {
                            HStack(spacing: 5) {
                                if let ic = app.icon {
                                    Image(nsImage: ic)
                                        .resizable()
                                        .frame(width: 14, height: 14)
                                }
                                Text(app.name)
                                    .font(.system(size: 10.5, weight: isSelected ? .bold : .medium))
                                    .foregroundColor(isSelected ? .black : .white.opacity(0.82))
                            }
                            .padding(.horizontal, 8)
                            .padding(.vertical, 3.5)
                            .background(Capsule().fill(isSelected ? Color(hex: "#58F2C8") : Color.white.opacity(0.07)))
                        }
                        .buttonStyle(.plain)
                    }
                }
            }
        }
        .padding(.horizontal, 18)
        .padding(.bottom, 8)
    }

    // MARK: - All Apps Selector Strip

    private var allAppsStrip: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 6) {
                appFilterPill(id: nil, label: "Everything", icon: "square.grid.2x2")
                ForEach(CuratedCatalog.allProfiles) { profile in
                    appFilterPill(id: profile.id, label: profile.shortName, icon: profile.sfSymbol, hex: profile.accentHex)
                }
            }
            .padding(.horizontal, 18)
            .padding(.bottom, 9)
        }
    }

    private func appFilterPill(id: String?, label: String, icon: String, hex: String = "#6BA8FF") -> some View {
        let selected = controller.selectedAppFilterID == id
        return Button(action: {
            controller.selectedAppFilterID = id
            controller.selectedCategory = "All"
        }) {
            HStack(spacing: 5) {
                Image(systemName: icon)
                    .font(.system(size: 10.5))
                    .foregroundColor(selected ? .white : Color(hex: hex))
                Text(label)
                    .font(.system(size: 11, weight: selected ? .bold : .medium))
                    .foregroundColor(selected ? .white : .white.opacity(0.78))
            }
            .padding(.horizontal, 9)
            .padding(.vertical, 4.5)
            .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(selected ? Color(hex: hex).opacity(0.45) : Color.white.opacity(0.06)))
            .overlay(RoundedRectangle(cornerRadius: 8, style: .continuous).strokeBorder(selected ? Color(hex: hex) : Color.white.opacity(0.10), lineWidth: 0.8))
        }
        .buttonStyle(.plain)
    }

    // MARK: - Accessibility Banner (Sanctioned Prompt)

    private var accessibilityBanner: some View {
        HStack(spacing: 10) {
            Image(systemName: "hand.raised.circle.fill")
                .font(.system(size: 15))
                .foregroundColor(Color(hex: "#FFB84D"))
            Text("Enable Accessibility for KeySight to unlock Live Menu scraping for ANY app, Hold-Left-⌘ Peek, Mouse-to-Shortcut Coaching, and Spatial X-Ray badges.")
                .font(.system(size: 11.5))
                .foregroundColor(.white.opacity(0.88))
            Spacer()
            Button("Grant Accessibility…") {
                controller.requestAccessibilityPermission()
            }
            .buttonStyle(.borderedProminent)
            .tint(Color(hex: "#FFB84D"))
            .controlSize(.small)
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 7)
        .background(Color(hex: "#FFB84D").opacity(0.12))
        .clipShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
        .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(Color(hex: "#FFB84D").opacity(0.35), lineWidth: 0.8))
        .padding(.horizontal, 18)
        .padding(.bottom, 8)
    }

    // MARK: - Multi-Column Shortcut Grid

    private func contentGrid(grouped: [(String, [ShortcutItem])], totalCount: Int) -> some View {
        Group {
            if totalCount == 0 {
                VStack(spacing: 10) {
                    Image(systemName: controller.hudScope == .auditConflicts ? "checkmark.shield.fill" : "magnifyingglass")
                        .font(.system(size: 32))
                        .foregroundColor(controller.hudScope == .auditConflicts ? Color(hex: "#45E6A6") : .white.opacity(0.35))
                    Text(controller.hudScope == .auditConflicts
                         ? "No shortcut conflicts detected!"
                         : "No shortcuts match this view or search.")
                        .font(.system(size: 14, weight: .semibold))
                        .foregroundColor(.white.opacity(0.85))
                    Text(controller.hudScope == .missed
                         ? "Click a menu item with the mouse while Accessibility is enabled and KeySight will coach you automatically!"
                         : (controller.hudScope == .auditConflicts
                            ? "All audited global shortcuts and macOS system hotkeys are clean."
                            : "Try clearing the filter or switching to All Apps."))
                        .font(.system(size: 12))
                        .foregroundColor(.white.opacity(0.55))
                    Button("Show App + Global") {
                        controller.searchQuery = ""
                        controller.selectedCategory = "All"
                        controller.hudScope = .activePlus
                    }
                    .buttonStyle(.bordered)
                    .controlSize(.small)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                ScrollView {
                    LazyVGrid(
                        columns: [GridItem(.adaptive(minimum: 350, maximum: 560), spacing: 12, alignment: .top)],
                        spacing: 12
                    ) {
                        ForEach(grouped, id: \.0) { sectionTitle, sectionItems in
                            sectionCard(title: sectionTitle, items: sectionItems)
                        }
                    }
                    .padding(16)
                }
            }
        }
    }

    private func sectionCard(title: String, items: [ShortcutItem]) -> some View {
        let isConflictSection = title.localizedCaseInsensitiveContains("CONFLICT")
        return VStack(alignment: .leading, spacing: 0) {
            HStack {
                Text(title.uppercased())
                    .font(.system(size: 10.5, weight: .heavy, design: .rounded))
                    .foregroundColor(isConflictSection ? Color(hex: "#FFB84D") : Color(hex: "#8BB8FF"))
                Spacer()
                Text("\(items.count)")
                    .font(.system(size: 10, weight: .bold, design: .rounded))
                    .foregroundColor(.white.opacity(0.45))
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 8)
            .background(isConflictSection ? Color(hex: "#FFB84D").opacity(0.08) : Color.white.opacity(0.04))

            Divider().background(Color.white.opacity(0.07))

            VStack(spacing: 0) {
                ForEach(items) { item in
                    ShortcutRowView(
                        controller: controller,
                        item: item,
                        showAppBadge: controller.hudScope == .allApps || !controller.searchQuery.isEmpty,
                        isAuditRow: controller.hudScope == .auditConflicts
                    )
                    if item.id != items.last?.id {
                        Divider().background(Color.white.opacity(0.05)).padding(.leading, 12)
                    }
                }
            }
        }
        .background(RoundedRectangle(cornerRadius: 13, style: .continuous).fill(Color.white.opacity(0.045)))
        .overlay(
            RoundedRectangle(cornerRadius: 13, style: .continuous)
                .strokeBorder(isConflictSection ? Color(hex: "#FFB84D").opacity(0.35) : Color.white.opacity(0.10), lineWidth: 0.8)
        )
    }

    // MARK: - Footer Bar

    private var footerBar: some View {
        let knownIDs = Set(controller.curatedAndConfigShortcuts.map(\.id))
        let mastered = Set(controller.state.masteredIDs).intersection(knownIDs).count
        let total = max(1, knownIDs.count)
        let conflicts = controller.auditEntries.filter(\.isConflict).count

        return HStack(spacing: 12) {
            HStack(spacing: 6) {
                Image(systemName: "checkmark.seal.fill")
                    .font(.system(size: 11))
                    .foregroundColor(Color(hex: "#45E6A6"))
                Text("\(mastered)/\(total) mastered")
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundColor(.white.opacity(0.82))
                Text("· \(controller.state.totalShortcutsUsedLive) live uses · \(controller.state.totalMouseMissesCaught) mouse tips")
                    .font(.system(size: 11))
                    .foregroundColor(.white.opacity(0.5))
            }

            if conflicts > 0 {
                Button(action: {
                    controller.hudScope = .auditConflicts
                    controller.selectedCategory = "All"
                }) {
                    HStack(spacing: 4) {
                        Image(systemName: "exclamationmark.triangle.fill")
                            .font(.system(size: 10))
                        Text("\(conflicts) conflict\(conflicts == 1 ? "" : "s")")
                            .font(.system(size: 10.5, weight: .bold))
                    }
                    .foregroundColor(Color(hex: "#FFB84D"))
                    .padding(.horizontal, 7)
                    .padding(.vertical, 2)
                    .background(Capsule().fill(Color(hex: "#FFB84D").opacity(0.18)))
                }
                .buttonStyle(.plain)
                .help("Open Audit & Conflicts scope")
            }

            if !controller.spacemanRulesSummary.isEmpty {
                Divider().frame(height: 12).background(Color.white.opacity(0.18))
                Text("Spaceman: \(controller.spacemanRulesSummary)")
                    .font(.system(size: 10.5))
                    .foregroundColor(Color(hex: "#C59BFF").opacity(0.9))
                    .lineLimit(1)
            }

            Spacer()

            Text("Hold Left ⌘ Peek · ⌃⌥⌘/ HUD · ⌃⌥⌘L Train · ⌃⌥⌘X X-Ray · ⌃⌥⌘G Q12 HE")
                .font(.system(size: 10.5, design: .monospaced))
                .foregroundColor(.white.opacity(0.45))
        }
        .padding(.horizontal, 18)
        .padding(.vertical, 9)
        .background(Color.black.opacity(0.24))
    }

    // MARK: - Grouping Helpers

    private func computeCategories() -> [String] {
        var cats: [String] = ["All"]
        let sourcePool: [ShortcutItem]
        switch controller.hudScope {
        case .activeApp:
            sourcePool = controller.shortcutsForActiveApp()
        case .activePlus:
            sourcePool = controller.shortcutsForActiveApp() + controller.globalLayerShortcuts()
        case .globalOnly:
            sourcePool = controller.globalLayerShortcuts()
        case .liveMenus:
            sourcePool = controller.liveMenuShortcuts
        case .allApps:
            if let filter = controller.selectedAppFilterID {
                sourcePool = controller.curatedAndConfigShortcuts.filter { $0.appID == filter }
            } else {
                sourcePool = controller.curatedAndConfigShortcuts
            }
        case .auditConflicts:
            sourcePool = controller.buildAuditShortcuts()
        case .practicing, .missed:
            return ["All"]
        }

        if controller.hudScope == .globalOnly {
            for item in sourcePool where !cats.contains(item.appName) {
                cats.append(item.appName)
            }
        } else {
            for item in sourcePool where !cats.contains(item.category) {
                cats.append(item.category)
            }
        }
        return cats
    }

    private func groupItems(_ items: [ShortcutItem]) -> [(String, [ShortcutItem])] {
        var order: [String] = []
        var map: [String: [ShortcutItem]] = [:]
        for item in items {
            let groupKey: String
            if controller.hudScope == .activePlus {
                groupKey = item.appID == controller.canonicalActiveAppID
                    ? "\(item.appName) — \(item.category)"
                    : "\(item.appName) (Global) — \(item.category)"
            } else if controller.hudScope == .allApps && controller.selectedAppFilterID == nil {
                groupKey = "\(item.appName) — \(item.category)"
            } else if controller.hudScope == .globalOnly {
                groupKey = "\(item.appName) — \(item.category)"
            } else {
                groupKey = item.category
            }
            if map[groupKey] == nil {
                order.append(groupKey)
                map[groupKey] = []
            }
            map[groupKey]?.append(item)
        }
        return order.map { ($0, map[$0] ?? []) }
    }
}

private final class RowHoverState: ObservableObject {
    @Published var isHovered: Bool = false
}

/// Isolated row component with local hover state so moving the mouse across shortcuts
/// never triggers a full `ContextHUDView` diff/re-layout.
private struct ShortcutRowView: View {
    @ObservedObject var controller: KeySightController
    let item: ShortcutItem
    let showAppBadge: Bool
    let isAuditRow: Bool

    @StateObject private var hoverState = RowHoverState()

    var body: some View {
        let pinned = controller.isPinned(item.id)
        let mastered = controller.isMastered(item.id)
        let card = controller.state.cards[item.id] ?? SM2CardState()
        let showActions = !isAuditRow && (hoverState.isHovered || pinned)

        HStack(alignment: .top, spacing: 10) {
            if isAuditRow {
                Image(systemName: item.conflictNote != nil ? "exclamationmark.triangle.fill" : "checkmark.shield.fill")
                    .font(.system(size: 12))
                    .foregroundColor(item.conflictNote != nil ? Color(hex: "#FFB84D") : Color(hex: "#45E6A6"))
                    .frame(width: 14, height: 14)
                    .padding(.top, 2)
            } else {
                MasteryDotView(isMastered: mastered, score: card.masteryScore, uses: card.realWorldUses)
                    .padding(.top, 2)
            }

            VStack(alignment: .leading, spacing: 2.5) {
                HStack(spacing: 5) {
                    Text(item.title)
                        .font(.system(size: 12.5, weight: .semibold))
                        .foregroundColor(mastered && !isAuditRow ? .white.opacity(0.62) : .white.opacity(0.96))
                        .lineLimit(1)

                    SourceBadgeView(source: item.source)

                    if showAppBadge {
                        Text(item.appName)
                            .font(.system(size: 9.5, weight: .medium))
                            .foregroundColor(.white.opacity(0.55))
                            .lineLimit(1)
                    }
                    if card.mouseMisses > 0 && !isAuditRow {
                        Text("🖱️ \(card.mouseMisses)×")
                            .font(.system(size: 9.5, weight: .bold))
                            .foregroundColor(Color(hex: "#FFB84D"))
                    }
                    if item.isDisabledOnSystem {
                        Text("OFF")
                            .font(.system(size: 9, weight: .heavy))
                            .foregroundColor(.red.opacity(0.9))
                    }
                    if let note = item.conflictNote {
                        Text(note)
                            .font(.system(size: 9, weight: .heavy, design: .rounded))
                            .foregroundColor(Color(hex: "#FFB84D"))
                            .padding(.horizontal, 5)
                            .padding(.vertical, 1)
                            .background(Capsule().fill(Color(hex: "#FFB84D").opacity(0.18)))
                    }
                }

                Text(item.description)
                    .font(.system(size: 11))
                    .foregroundColor(.white.opacity(0.60))
                    .fixedSize(horizontal: false, vertical: true)
                    .lineLimit(2)
            }

            Spacer(minLength: 6)

            VStack(alignment: .trailing, spacing: 4) {
                KeycapStripView(tokens: item.tokens, size: .compact)

                if !isAuditRow {
                    HStack(spacing: 4) {
                        if item.menuPath != nil {
                            rowMiniButton(icon: "play.fill", color: Color(hex: "#58F2C8"), help: "Execute menu item now") {
                                controller.executeShortcut(item)
                            }
                        }
                        if !item.playableChords.isEmpty {
                            rowMiniButton(icon: "keyboard", color: Color(hex: "#C59BFF"), help: "Bind to physical Keychron Q12 HE key") {
                                controller.openKeychronStudio(preselectShortcut: item)
                            }
                        }
                        rowMiniButton(icon: pinned ? "star.fill" : "star", color: pinned ? Color(hex: "#FFD166") : .white.opacity(0.55), help: pinned ? "Unpin from Practice Strip" : "Pin to Practicing Now") {
                            controller.togglePin(item.id)
                        }
                        rowMiniButton(icon: mastered ? "checkmark.circle.fill" : "checkmark.circle", color: mastered ? Color(hex: "#45E6A6") : .white.opacity(0.55), help: mastered ? "Unmark mastered" : "Mark as mastered") {
                            controller.toggleMastered(item.id)
                        }
                        rowMiniButton(icon: "pencil", color: .white.opacity(0.55), help: "Edit / Rebind keys") {
                            controller.openEditor(for: item)
                        }
                    }
                    .frame(height: 19)
                    .opacity(showActions ? 1 : 0)
                    .allowsHitTesting(showActions)
                }
            }
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 8)
        .background(hoverState.isHovered ? Color.white.opacity(0.06) : Color.clear)
        .contentShape(Rectangle())
        .onHover { over in
            hoverState.isHovered = over
        }
        .onTapGesture(count: 2) {
            guard !isAuditRow else { return }
            if item.menuPath != nil {
                controller.executeShortcut(item)
            } else {
                controller.togglePin(item.id)
            }
        }
    }

    private func rowMiniButton(icon: String, color: Color, help: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: icon)
                .font(.system(size: 10, weight: .semibold))
                .foregroundColor(color)
                .frame(width: 19, height: 19)
                .background(RoundedRectangle(cornerRadius: 5).fill(Color.white.opacity(0.08)))
        }
        .buttonStyle(.plain)
        .help(help)
    }
}
