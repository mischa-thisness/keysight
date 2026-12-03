import AppKit
import ApplicationServices
import Combine
import Foundation
import ServiceManagement

public struct RunningAppInfo: Identifiable, Hashable {
    public let id: String        // bundleID
    public let name: String
    public let pid: pid_t
    public let icon: NSImage?
}

@MainActor
public final class KeySightController: ObservableObject {
    // MARK: - Active Frontmost App State (tracks last non-KeySight app)
    // Neutral until the first real app is captured (KeySight itself may be frontmost at launch).
    @Published public var activeAppBundleID: String = ""
    @Published public var activeAppName: String = "No active app"
    @Published public var activeAppPID: pid_t = 0
    @Published public var activeAppIcon: NSImage? = nil
    @Published public var runningApps: [RunningAppInfo] = []

    // MARK: - Merged Live Shortcut Data
    @Published public var curatedAndConfigShortcuts: [ShortcutItem] = []
    @Published public var liveMenuShortcuts: [ShortcutItem] = []
    @Published public var keychronFirmwareShortcuts: [ShortcutItem] = []
    @Published public var keychronSnapshot: KeychronFirmwareSnapshot? = nil
    @Published public var syncedConfigSources: [String] = []
    @Published public var auditEntries: [HotkeyAuditEntry] = []
    @Published public var spacemanRulesSummary: String = ""
    @Published public var lastLiveSyncEvent: String = "Initial sync"
    @Published public var isAccessibilityTrusted: Bool = AXIsProcessTrusted()

    // MARK: - Overlay UI State
    @Published public var isHUDVisible: Bool = false
    @Published public var isHUDPeekMode: Bool = false       // True while holding Left ⌘ / Left ⌥
    @Published public var hudScope: HUDScope = .activePlus
    @Published public var selectedAppFilterID: String? = nil // Used in "All Apps" mode
    @Published public var selectedCategory: String = "All"
    @Published public var searchQuery: String = ""
    @Published public var highlightedShortcutID: String? = nil
    @Published public var hoveredShortcutID: String? = nil
    @Published public var trainerLivePressedMods: KeyModifiers = []

    // MARK: - Ambient Overlays State
    @Published public var activeToast: CoachToast? = nil
    @Published public var heldModifiers: KeyModifiers = []
    @Published public var isXRayActive: Bool = false
    @Published public var xrayBadges: [XRayBadge] = []
    @Published public var xrayTargetWindowFrame: CGRect? = nil
    @Published public var isPinnedStripVisible: Bool = false

    // MARK: - Interactive Trainer State
    @Published public var isTrainerOpen: Bool = false
    @Published public var trainerTab: TrainerTab = .liveArena
    @Published public var trainerScopeAppID: String = "__ACTIVE__" // "__ACTIVE__", "__ALL__", "__MISSED__", or specific appID
    @Published public var activeTour: GuidedTour? = nil
    @Published public var tourIndex: Int = 0
    @Published public var currentDrillItem: ShortcutItem? = nil
    @Published public var drillChoices: [ShortcutItem] = []
    @Published public var quizPickedID: String? = nil
    @Published public var arenaHintLevel: Int = 0           // 0 = none, 1 = modifiers, 2 = full reveal
    @Published public var arenaLastWrongTokens: [String] = []
    @Published public var arenaCorrectBanner: String? = nil
    @Published public var arenaSessionRight: Int = 0
    @Published public var arenaSessionTotal: Int = 0
    @Published public var arenaSessionStreak: Int = 0
    @Published public var isArenaListening: Bool = false

    // MARK: - Modals & Settings
    @Published public var editingShortcut: ShortcutItem? = nil
    @Published public var isAddingCustom: Bool = false
    @Published public var editorVM: ShortcutEditorVM? = nil
    @Published public var isSettingsOpen: Bool = false

    public func openEditor(for existing: ShortcutItem?) {
        editorVM = ShortcutEditorVM(existing: existing, defaultAppID: canonicalActiveAppID)
        if let ex = existing {
            editingShortcut = ex
        } else {
            isAddingCustom = true
        }
    }

    // MARK: - Persistent User State
    @Published public var state: PersistedState

    // MARK: - Subsystems
    /// Shared with the agent server so both reuse the same per-source parse cache.
    public let liveConfigParser = LiveConfigParser.shared
    public let axMenuScraper = AXMenuScraper()
    public let xrayInspector = XRayInspector()
    public let persistence: PersistenceStore
    public let eventEngine = EventMonitorEngine()
    public let keychronEngine = KeychronHIDEngine()
    public let rebindEngine = ShortcutRebindEngine()
    public let keychronStudioVM = KeychronStudioVM()
    private var configWatcher: ConfigFileWatcher?
    /// Last live config parse; `rebuildCatalog()` merges it without touching the disk.
    private var lastLiveResult = LiveConfigParser.LiveSyncResult()
    /// Config parsing runs here, never on the main thread (except once at launch).
    private let liveParseQueue = DispatchQueue(label: "us.thisness.keysight.liveparse", qos: .utility)
    public var windowManager: OverlayWindowManager?

    private struct LiveChordKey: Hashable {
        let mods: KeyModifiers
        let keyCode: UInt16
    }

    /// Set when state.json was unreadable (kept aside) or came from a newer version; shown once.
    private var stateLoadNotice: String?
    private var toastHideTimer: Timer?
    private var saveDebounceTimer: Timer?
    private var cardPresentedAt: Date = Date()
    private var lastMouseCoachTime: Date = .distantPast
    private var lastEchoToastTime: Date = .distantPast
    private var liveChordIndex: [LiveChordKey: ShortcutItem] = [:]
    private var workspaceObserver: NSObjectProtocol?
    private var launchObserver: NSObjectProtocol?
    private var terminateObserver: NSObjectProtocol?
    private var trustPollTimer: Timer?

    /// - Parameters:
    ///   - persistence: state store; the default is `~/Library/Application Support/KeySight`. The self-test passes
    ///     one in a throwaway folder.
    ///   - parseLiveConfigs: false builds the catalog from the curated catalog and saved state only, without reading
    ///     this Mac's app configs (the self-test, so its result does not depend on what is installed).
    ///   - observeSystem: false skips adopting the frontmost app, the app-activation observer and the
    ///     Accessibility poll timer (the self-test and --diagnose, which run once and exit).
    public init(persistence: PersistenceStore? = nil, parseLiveConfigs: Bool = true, observeSystem: Bool = true) {
        let store = persistence ?? PersistenceStore()
        self.persistence = store
        let (loaded, loadNotice) = store.loadWithNotice()
        self.state = loaded
        self.stateLoadNotice = loadNotice
        self.isPinnedStripVisible = loaded.settings.pinnedStripVisible
        if let savedScope = HUDScope(configName: loaded.settings.defaultScope) {
            self.hudScope = savedScope
        }
        setupConfigFileWatcher()
        // Once, synchronously, so the catalog is complete at launch.
        applyLiveConfig(parseLiveConfigs ? liveConfigParser.parseAll() : LiveConfigParser.LiveSyncResult())
        refreshRunningApps()
        if observeSystem {
            captureCurrentFrontmostApp()
            setupWorkspaceObserver()
        }
        setupEventCallbacks()
        setupKeychronLiveSync()
        syncSettingsToEventEngine()
        if observeSystem { startTimers() }
    }

    public func attachWindowManager(_ wm: OverlayWindowManager) {
        self.windowManager = wm
        if state.settings.pinnedStripVisible {
            wm.showPinnedStrip()
        }
        if let notice = stateLoadNotice {
            stateLoadNotice = nil
            showToast(CoachToast(
                kind: .info,
                title: "Saved progress needs attention",
                subtitle: notice,
                tokens: [],
                appName: "KeySight",
                badge: "State"
            ), duration: 15.0)
        }
    }

    public func startMonitoring() {
        eventEngine.start()
        keychronEngine.startLiveSync()
        configWatcher?.start()
        writeLiveStatusSnapshot()
    }

    // MARK: - Catalog & Live Config Sync

    /// Re-parses every live config source on a background queue (cached per source, so unchanged files are not
    /// re-read) and then applies the result on the main actor. Use this for explicit refreshes and watcher events.
    public func reloadLiveConfig(reason: String? = nil) {
        let parser = liveConfigParser
        liveParseQueue.async { [weak self] in
            let live = parser.parseAll()
            Task { @MainActor in
                guard let self else { return }
                self.applyLiveConfig(live)
                if let reason {
                    self.lastLiveSyncEvent = "Live synced \(reason)"
                }
            }
        }
    }

    /// Adopts a parse result produced off the main thread and rebuilds the merged catalog from it.
    public func applyLiveConfig(_ live: LiveConfigParser.LiveSyncResult) {
        lastLiveResult = live
        configWatcher?.setUserKeyEquivalentFiles(live.userKeyEquivalentFiles)
        if state.pendingLiveIDMigration {
            // Once after upgrading a version 1 state.json: move entries off the old positional live ids.
            var copy = state
            LiveKeybindingIDs.remapLegacyIDs(&copy, legacyToNew: live.legacyLiveIDs)
            copy.pendingLiveIDMigration = false
            state = copy
            saveState()
        }
        rebuildCatalog()
    }

    /// Rebuilds the merged catalog (curated + last live parse + overrides + firmware + custom) without re-reading
    /// any config file. Call `reloadLiveConfig()` to pick up config changes.
    public func rebuildCatalog() {
        let live = lastLiveResult
        var sources = live.syncedSources
        if keychronSnapshot != nil && !sources.contains("Keychron Q12 HE EEPROM") {
            sources.append("Keychron Q12 HE EEPROM")
        }
        self.syncedConfigSources = sources
        self.spacemanRulesSummary = live.spacemanRulesSummary

        var merged: [ShortcutItem] = []
        var existingIDs: Set<String> = []
        for var item in CuratedCatalog.allShortcuts {
            if let tokOverride = live.tokenOverrides[item.id] {
                item.tokens = tokOverride
            }
            if let descOverride = live.descriptionOverrides[item.id] {
                item.description = descOverride
            }
            if live.disabledIDs.contains(item.id) {
                item.isDisabledOnSystem = true
            }
            if let userOv = state.overrides[item.id], !userOv.isEmpty {
                item.tokens = userOv
                item.isOverridden = true
            }
            existingIDs.insert(item.id)
            merged.append(item)
        }

        // Append live-parsed extras (init.lua new bindings, Ghostty, NSUserKeyEquivalents, Spaceman, IDE, Chrome, tmux)
        for var extra in live.extraShortcuts {
            if existingIDs.contains(extra.id) { continue }
            if let userOv = state.overrides[extra.id], !userOv.isEmpty {
                extra.tokens = userOv
                extra.isOverridden = true
            }
            existingIDs.insert(extra.id)
            merged.append(extra)
        }

        // Append live Keychron Q12 HE EEPROM firmware shortcuts
        merged.append(contentsOf: keychronFirmwareShortcuts)

        // Append user-created custom shortcuts
        merged.append(contentsOf: state.customShortcuts)
        self.curatedAndConfigShortcuts = merged

        // Build full Audit & Conflicts list (live config audits + Carbon hotkeys + cross-layer collisions)
        var audits = live.auditEntries
        audits.append(contentsOf: LiveConfigParser.detectLogicalConflicts(allShortcuts: merged))
        let ksHotkeys: [(String, String)] = [
            ("⌃ ⌥ ⌘ /", "KeySight Context HUD"),
            ("⌃ ⌥ ⌘ L", "KeySight Live Trainer"),
            ("⌃ ⌥ ⌘ X", "KeySight Spatial X-Ray"),
            ("⌃ ⌥ ⌘ H", "KeySight Practice Strip"),
            ("⌃ ⌥ ⌘ G", "KeySight Keychron Studio")
        ]
        for (chord, owner) in ksHotkeys {
            audits.append(HotkeyAuditEntry(
                chord: chord,
                owner: owner,
                status: "REGISTERED (KeySight)",
                scope: "Global Carbon",
                notes: "Zero-permission Carbon global hotkey registered by KeySight.",
                isConflict: false
            ))
        }
        self.auditEntries = audits

        rebuildLiveChordIndex()
        writeLiveStatusSnapshot()
    }

    private func rebuildLiveChordIndex() {
        var idx: [LiveChordKey: ShortcutItem] = [:]
        // US-ANSI fallback, used only when the current keyboard layout cannot be read.
        let shiftedToBase: [String: UInt16] = ["?": 44, "+": 24, "_": 27, "~": 50, "!": 18, "@": 19, "#": 20, "|": 42]
        let layoutTable = KeyboardLayoutMap.currentLayoutTable()
        let pool = shortcutsForActiveApp() + globalLayerShortcuts()
        for item in pool where !item.isDisabledOnSystem {
            for chord in item.playableChords {
                // Letters and punctuation are mapped through the current layout, so the index holds the key the
                // user really presses for that character rather than its US-ANSI position.
                if let table = layoutTable, let hit = KeyboardLayoutMap.resolve(chord.key, in: table) {
                    if hit.needsOption { continue } // Typed with Option on this layout: text, never a shortcut.
                    var layoutMods = chord.modifiers
                    if hit.needsShift {
                        // '+' also matches without Shift (⌘= zooms in).
                        if chord.key == "+", EventMonitorEngine.isShortcutCandidate(modifiers: layoutMods, keyCode: hit.keyCode) {
                            let key = LiveChordKey(mods: layoutMods, keyCode: hit.keyCode)
                            if idx[key] == nil { idx[key] = item }
                        }
                        layoutMods.insert(.shift)
                    }
                    if EventMonitorEngine.isShortcutCandidate(modifiers: layoutMods, keyCode: hit.keyCode) {
                        let key = LiveChordKey(mods: layoutMods, keyCode: hit.keyCode)
                        if idx[key] == nil { idx[key] = item }
                    }
                    continue
                }
                if let code = chord.keyCode, EventMonitorEngine.isShortcutCandidate(modifiers: chord.modifiers, keyCode: code) {
                    let key = LiveChordKey(mods: chord.modifiers, keyCode: code)
                    if idx[key] == nil { idx[key] = item }
                }
                if layoutTable == nil, let baseCode = shiftedToBase[chord.key], !chord.modifiers.contains(.shift) {
                    var shiftedMods = chord.modifiers
                    shiftedMods.insert(.shift)
                    if EventMonitorEngine.isShortcutCandidate(modifiers: shiftedMods, keyCode: baseCode) {
                        let key = LiveChordKey(mods: shiftedMods, keyCode: baseCode)
                        if idx[key] == nil { idx[key] = item }
                    }
                }
            }
        }
        self.liveChordIndex = idx
    }

    public func refreshRunningApps() {
        let selfBid = Bundle.main.bundleIdentifier
        let apps = NSWorkspace.shared.runningApplications
            .filter { $0.activationPolicy == .regular && $0.bundleIdentifier != selfBid }
            .compactMap { app -> RunningAppInfo? in
                guard let bid = app.bundleIdentifier else { return nil }
                return RunningAppInfo(
                    id: bid,
                    name: app.localizedName ?? bid,
                    pid: app.processIdentifier,
                    icon: app.icon
                )
            }
            .sorted { $0.name.localizedCaseInsensitiveCompare($1.name) == .orderedAscending }
        self.runningApps = apps
    }

    /// Inspect any currently loaded app in the HUD without stealing foreground focus from your active app!
    public func inspectRunningApp(_ app: RunningAppInfo) {
        activeAppBundleID = app.id
        activeAppName = app.name
        activeAppPID = app.pid
        activeAppIcon = app.icon
        selectedCategory = "All"
        rebuildLiveChordIndex()
        refreshLiveMenusForActiveApp(force: true)
    }

    public func refreshKeychronFirmware() {
        keychronEngine.refreshAsync(notifyIfUnchanged: true)
    }

    public func openKeychronStudio(preselectShortcut: ShortcutItem? = nil) {
        hideHUD()
        if let sc = preselectShortcut {
            keychronStudioVM.pendingBindShortcut = sc
            keychronStudioVM.activeTab = .keymap
        }
        windowManager?.showKeychronStudioWindow()
    }

    public func saveRebind(for item: ShortcutItem, tokens: [String], applyToSystem: Bool) -> Result<String, Error> {
        guard !tokens.isEmpty else {
            return .failure(ShortcutRebindEngine.RebindError.invalidChord("No keys specified."))
        }
        var result: Result<String, Error> = .success("Updated in KeySight overlay.")
        if applyToSystem {
            result = rebindEngine.applyRealRebind(item: item, newTokens: tokens)
        }
        if case .success(let msg) = result {
            saveOverride(for: item, tokens: tokens)
            axMenuScraper.invalidateCache(forBundleID: item.appID)
            refreshLiveMenusForActiveApp(force: true)
            lastLiveSyncEvent = "Rebound \(item.title)"
            showToast(CoachToast(
                kind: .info,
                title: "Shortcut Rebound: \(item.title)",
                subtitle: msg,
                tokens: tokens,
                appName: item.appName,
                badge: applyToSystem ? "Applied Live" : "Overlay"
            ), duration: 3.5)
        }
        return result
    }

    private func setupKeychronLiveSync() {
        keychronEngine.onSnapshotUpdated = { [weak self] snap, changed in
            Task { @MainActor in
                guard let self else { return }
                self.keychronSnapshot = snap
                if let snap {
                    self.keychronFirmwareShortcuts = KeychronHIDEngine.buildFirmwareShortcuts(from: snap)
                    self.keychronStudioVM.syncMacros(from: snap)
                    self.rebuildCatalog()
                    if changed {
                        self.lastLiveSyncEvent = "Keychron Q12 HE firmware updated"
                        self.showToast(CoachToast(
                            kind: .info,
                            title: "\(snap.productName) Firmware Synced",
                            subtitle: "Live VIA v\(snap.viaProtocolVersion) keymap & knob changes reflected in KeySight.",
                            tokens: ["Q12 HE", "VIA"],
                            appName: snap.productName,
                            badge: "Live EEPROM"
                        ), duration: 3.0)
                    }
                } else {
                    self.keychronFirmwareShortcuts = []
                    self.rebuildCatalog()
                }
            }
        }
    }

    private func setupConfigFileWatcher() {
        configWatcher = ConfigFileWatcher { [weak self] sourceLabel in
            Task { @MainActor in
                guard let self else { return }
                self.reloadLiveConfig(reason: sourceLabel)
                // Only App Shortcuts (NSUserKeyEquivalents) change what the menu bar scraper sees.
                if sourceLabel == ConfigFileWatcher.userKeyEquivalentsLabel {
                    self.axMenuScraper.invalidateCache()
                    self.refreshLiveMenusForActiveApp(force: true)
                }
            }
        }
    }

    public func refreshLiveMenusForActiveApp(force: Bool = false) {
        let pid = activeAppPID
        let bid = activeAppBundleID
        let name = activeAppName
        guard pid > 0, AXIsProcessTrusted() else {
            self.liveMenuShortcuts = []
            return
        }

        let scraper = self.axMenuScraper
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let scraped = scraper.scrapeMenus(pid: pid, bundleID: bid, appName: name, forceRefresh: force)
            Task { @MainActor in
                guard let self, self.activeAppPID == pid else { return }
                self.liveMenuShortcuts = scraped
                self.rebuildLiveChordIndex()
            }
        }
    }

    // MARK: - Combined Views & Queries

    public var canonicalActiveAppID: String {
        CuratedCatalog.profile(forBundleID: activeAppBundleID)?.id ?? activeAppBundleID
    }

    /// Merges curated shortcuts for the active app + live AXMenuBar items (deduplicating cleanly while preserving live menuPath for 1-click execution).
    public func shortcutsForActiveApp() -> [ShortcutItem] {
        let targetID = canonicalActiveAppID
        var base = curatedAndConfigShortcuts.filter { $0.appID == targetID }

        // Index live menus by normalized chord string + title
        var liveRemaining = liveMenuShortcuts
        for idx in base.indices {
            let sig = base[idx].tokens.joined().lowercased()
            if let matchIdx = liveRemaining.firstIndex(where: {
                $0.tokens.joined().lowercased() == sig ||
                $0.title.lowercased() == base[idx].title.lowercased()
            }) {
                let matched = liveRemaining.remove(at: matchIdx)
                if base[idx].menuPath == nil, let mp = matched.menuPath {
                    let b = base[idx]
                    var copy = ShortcutItem(
                        id: b.id, appID: b.appID, appName: b.appName, category: b.category,
                        title: b.title, description: b.description, tokens: b.tokens,
                        source: b.source, essential: b.essential, isGlobal: b.isGlobal,
                        menuPath: mp, keywords: b.keywords,
                        isDisabledOnSystem: b.isDisabledOnSystem, isOverridden: b.isOverridden, isCustom: b.isCustom,
                        conflictNote: b.conflictNote
                    )
                    copy.defaultTokens = b.defaultTokens
                    base[idx] = copy
                }
            }
        }

        // Attach tmux + Antigravity CLI seamlessly when Ghostty, Terminal, or Warp is focused!
        if targetID == "com.mitchellh.ghostty" || targetID == "com.apple.Terminal" || targetID == "dev.warp.Warp-Stable" {
            let termExtras = curatedAndConfigShortcuts.filter { $0.appID == "layer.tmux" || $0.appID == "layer.antigravity_cli" }
            base.append(contentsOf: termExtras)
        }

        return base + liveRemaining
    }

    public func globalLayerShortcuts() -> [ShortcutItem] {
        curatedAndConfigShortcuts.filter { $0.isGlobal }
    }

    public var allKnownShortcuts: [ShortcutItem] {
        var map: [String: ShortcutItem] = [:]
        for item in curatedAndConfigShortcuts { map[item.id] = item }
        for item in liveMenuShortcuts where map[item.id] == nil { map[item.id] = item }
        return Array(map.values)
    }

    public func buildAuditShortcuts() -> [ShortcutItem] {
        auditEntries.enumerated().map { idx, a in
            let parsed = a.chord.split(separator: " ").map(String.init)
            let cat = a.isConflict ? "Conflicts & Gaps" : (a.status.hasPrefix("DISABLED") || a.status.contains("OFF") ? "Disabled Hotkeys" : "Active Global Claims")
            return ShortcutItem(
                id: "audit.\(idx)",
                appID: "layer.audit",
                appName: a.owner,
                category: cat,
                title: "\(a.owner) [\(a.status)]",
                description: "\(a.scope) — \(a.notes)",
                tokens: parsed.isEmpty ? [a.chord] : parsed,
                source: a.isConflict ? .raycast : .liveConfig,
                essential: a.isConflict,
                isGlobal: false,
                keywords: ["audit", a.owner.lowercased(), a.status.lowercased(), a.chord.lowercased()],
                isDisabledOnSystem: a.status.contains("OFF") || a.status.hasPrefix("DISABLED")
            )
        }
    }

    public func filteredHUDShortcuts() -> [ShortcutItem] {
        let q = searchQuery.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()

        // If user is actively searching, search across EVERYTHING (active app live menus + all curated apps + global layers) unless narrowed!
        var pool: [ShortcutItem]
        if !q.isEmpty && hudScope != .liveMenus && hudScope != .practicing && hudScope != .missed && hudScope != .auditConflicts {
            pool = shortcutsForActiveApp() + curatedAndConfigShortcuts.filter { $0.appID != canonicalActiveAppID }
        } else {
            switch hudScope {
            case .activeApp:
                pool = shortcutsForActiveApp()
            case .activePlus:
                let appItems = shortcutsForActiveApp()
                let appIDs = Set(appItems.map(\.id))
                let globals = globalLayerShortcuts().filter { !appIDs.contains($0.id) }
                pool = appItems + globals
            case .globalOnly:
                pool = globalLayerShortcuts()
            case .liveMenus:
                pool = liveMenuShortcuts
            case .allApps:
                if let appFilter = selectedAppFilterID {
                    pool = curatedAndConfigShortcuts.filter { $0.appID == appFilter }
                    if appFilter == canonicalActiveAppID {
                        let ids = Set(pool.map(\.id))
                        pool.append(contentsOf: liveMenuShortcuts.filter { !ids.contains($0.id) })
                    }
                } else {
                    pool = shortcutsForActiveApp() + curatedAndConfigShortcuts.filter { $0.appID != canonicalActiveAppID }
                }
            case .practicing:
                let pinSet = Set(state.pinnedIDs)
                pool = allKnownShortcuts.filter { pinSet.contains($0.id) }
            case .missed:
                pool = allKnownShortcuts
                    .filter { (state.cards[$0.id]?.mouseMisses ?? 0) > 0 }
                    .sorted { (state.cards[$0.id]?.mouseMisses ?? 0) > (state.cards[$1.id]?.mouseMisses ?? 0) }
            case .auditConflicts:
                pool = buildAuditShortcuts()
            }
        }

        // Deduplicate by ID preserving order
        var seen: Set<String> = []
        pool = pool.filter { seen.insert($0.id).inserted }

        if state.settings.hideMasteredInHUD && q.isEmpty && hudScope != .missed && hudScope != .auditConflicts {
            let mSet = Set(state.masteredIDs)
            pool = pool.filter { !mSet.contains($0.id) }
        }
        if isHUDPeekMode && state.settings.onlyEssentialsInPeek && q.isEmpty {
            pool = pool.filter { $0.essential }
        }
        if selectedCategory != "All" && q.isEmpty {
            pool = pool.filter { $0.category == selectedCategory || $0.appName == selectedCategory }
        }

        if !q.isEmpty {
            let terms = q.split(separator: " ").map(String.init)
            let scored: [(ShortcutItem, Int)] = pool.compactMap { item in
                let score = matchScore(item: item, query: q, terms: terms)
                return score > 0 ? (item, score) : nil
            }
            return scored
                .sorted { lhs, rhs in
                    if lhs.1 != rhs.1 { return lhs.1 > rhs.1 }
                    let lActive = lhs.0.appID == canonicalActiveAppID
                    let rActive = rhs.0.appID == canonicalActiveAppID
                    if lActive != rActive { return lActive }
                    return lhs.0.essential && !rhs.0.essential
                }
                .map(\.0)
        }

        return pool
    }

    private func matchScore(item: ShortcutItem, query: String, terms: [String]) -> Int {
        let titleL = item.title.lowercased()
        let descL = item.description.lowercased()
        let appL = item.appName.lowercased()
        let catL = item.category.lowercased()
        let keysL = item.keyString.lowercased()
        let kwL = item.keywords.joined(separator: " ").lowercased()
        let hay = "\(titleL) \(descL) \(appL) \(catL) \(keysL) \(kwL)"

        for term in terms {
            if !hay.contains(term) { return 0 }
        }

        var score = 10
        if titleL == query { score += 120 }
        else if titleL.hasPrefix(query) { score += 80 }
        else if titleL.contains(query) { score += 50 }
        if appL.contains(query) { score += 35 }
        if kwL.contains(query) { score += 30 }
        if keysL.contains(query) { score += 25 }
        if descL.contains(query) { score += 15 }
        if item.appID == canonicalActiveAppID { score += 20 }
        if item.essential { score += 8 }
        return score
    }

    /// Shortcuts matching currently held modifiers (for the Live Modifier-Hold Chord Ribbon!)
    public func shortcutsMatchingHeldModifiers(_ mods: KeyModifiers) -> [ShortcutItem] {
        guard !mods.isEmpty else { return [] }
        let combined = shortcutsForActiveApp() + globalLayerShortcuts()
        var seen: Set<String> = []
        return combined.filter { item in
            guard seen.insert(item.id).inserted else { return false }
            return item.matchesHeldModifiers(mods)
        }
    }

    // MARK: - Overlay Visibility & Actions

    public func toggleHUD(forceOpen: Bool = false, scope: HUDScope? = nil, initialQuery: String? = nil) {
        if let s = scope {
            hudScope = s
            selectedCategory = "All"
        }
        if let q = initialQuery {
            searchQuery = q
        }
        if isHUDVisible && !isHUDPeekMode && !forceOpen {
            hideHUD()
        } else {
            isHUDPeekMode = false
            isHUDVisible = true
            refreshRunningApps()
            refreshLiveMenusForActiveApp()
            windowManager?.showMainHUD(activateForSearch: true)
        }
    }

    public func showPeekHUD(trigger: EventMonitorEngine.HoldPeekTrigger) {
        isHUDPeekMode = true
        searchQuery = ""
        selectedCategory = "All"
        switch trigger {
        case .leftCommand:
            hudScope = state.settings.showGlobalLayersInPeek ? .activePlus : .activeApp
        case .leftOption:
            hudScope = .globalOnly
            selectedCategory = "Spaceman"
        }
        isHUDVisible = true
        refreshLiveMenusForActiveApp()
        windowManager?.showMainHUD(activateForSearch: false)
    }

    public func hideHUD() {
        isHUDVisible = false
        isHUDPeekMode = false
        windowManager?.hideMainHUD()
    }

    public func pinPeekHUD() {
        isHUDPeekMode = false
        windowManager?.showMainHUD(activateForSearch: true)
    }

    public func openTrainer(tab: TrainerTab = .liveArena, tour: GuidedTour? = nil) {
        hideHUD()
        if let t = tour {
            activeTour = t
            tourIndex = 0
            trainerTab = .liveArena
        } else {
            activeTour = nil
            trainerTab = tab
        }
        isTrainerOpen = true
        isArenaListening = (trainerTab == .liveArena)
        pickNextDrillCard()
        windowManager?.showTrainerWindow()
        // Capture is armed only once the trainer window is key in the active app (here if that already
        // happened, otherwise by its didBecomeKey handler). Arming it before activation would swallow keys
        // typed in other apps whenever macOS refuses the activation.
        syncTrainerCapture()
    }

    /// Arms Live Arena key capture only while the trainer is open on Live Arena and its window is key.
    public func syncTrainerCapture() {
        let focused = windowManager?.isTrainerWindowFocused ?? false
        eventEngine.isTrainerCapturing = isTrainerOpen && trainerTab == .liveArena && isArenaListening && focused
    }

    public func closeTrainer() {
        isTrainerOpen = false
        isArenaListening = false
        eventEngine.isTrainerCapturing = false
        trainerLivePressedMods = []
        windowManager?.hideTrainerWindow()
    }

    public func toggleXRay() {
        if isXRayActive {
            hideXRay()
            return
        }
        guard AXIsProcessTrusted() else {
            showToast(CoachToast(
                kind: .info,
                title: "Enable Accessibility for Spatial X-Ray",
                subtitle: "Open KeySight Settings → Grant Accessibility to float keycaps over window buttons.",
                tokens: ["⌃", "⌥", "⌘", "/"],
                appName: "KeySight",
                badge: "Permission"
            ))
            return
        }
        let pid = activeAppPID
        let pool = shortcutsForActiveApp() + globalLayerShortcuts()
        let inspector = xrayInspector
        let primaryHeight = NSScreen.screens.first(where: { $0.frame.origin == .zero })?.frame.height
            ?? NSScreen.main?.frame.height ?? 1080
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let res = inspector.inspectFrontmostWindow(pid: pid, shortcuts: pool, primaryHeight: primaryHeight)
            Task { @MainActor in
                guard let self else { return }
                self.xrayBadges = res.badges
                self.xrayTargetWindowFrame = res.windowFrame
                self.isXRayActive = true
                self.windowManager?.showXRayOverlay()
            }
        }
    }

    public func hideXRay() {
        isXRayActive = false
        xrayBadges = []
        xrayTargetWindowFrame = nil
        windowManager?.hideXRayOverlay()
    }

    public func togglePinnedStrip() {
        isPinnedStripVisible.toggle()
        state.settings.pinnedStripVisible = isPinnedStripVisible
        saveState()
        if isPinnedStripVisible {
            windowManager?.showPinnedStrip()
        } else {
            windowManager?.hidePinnedStrip()
        }
    }

    public func openSettings() {
        isSettingsOpen = true
        windowManager?.showSettingsWindow()
    }

    /// Execute a shortcut's live menu action directly via Accessibility AXPress!
    public func executeShortcut(_ item: ShortcutItem) {
        guard let mp = item.menuPath, activeAppPID > 0 else { return }
        hideHUD()
        let pid = activeAppPID
        let scraper = axMenuScraper
        DispatchQueue.global(qos: .userInitiated).async {
            _ = scraper.executeMenuItem(pid: pid, menuPath: mp)
        }
    }

    // MARK: - Pin / Master / Edit / Custom Mutations

    public func isPinned(_ id: String) -> Bool {
        state.pinnedIDs.contains(id)
    }

    public func isMastered(_ id: String) -> Bool {
        state.masteredIDs.contains(id)
    }

    public func togglePin(_ id: String) {
        if let idx = state.pinnedIDs.firstIndex(of: id) {
            state.pinnedIDs.remove(at: idx)
        } else {
            state.pinnedIDs.append(id)
        }
        saveState()
    }

    public func toggleMastered(_ id: String) {
        if let idx = state.masteredIDs.firstIndex(of: id) {
            state.masteredIDs.remove(at: idx)
        } else {
            state.masteredIDs.append(id)
        }
        saveState()
    }

    public func saveOverride(for item: ShortcutItem, tokens: [String]) {
        guard !tokens.isEmpty else { return }
        if item.isCustom {
            if let idx = state.customShortcuts.firstIndex(where: { $0.id == item.id }) {
                state.customShortcuts[idx].tokens = tokens
                KeySightSharedConfig.upsertSharedCustomShortcut(state.customShortcuts[idx], allItems: state.customShortcuts)
            }
        } else {
            state.overrides[item.id] = tokens
        }
        rebuildCatalog()
        saveState()
    }

    public func updateCustomShortcut(
        id: String, appID: String, appName: String,
        category: String, title: String, description: String,
        tokens: [String], isGlobal: Bool
    ) {
        guard let idx = state.customShortcuts.firstIndex(where: { $0.id == id }) else { return }
        state.customShortcuts[idx].appID = appID
        state.customShortcuts[idx].appName = appName
        state.customShortcuts[idx].category = category.isEmpty ? "Custom" : category
        state.customShortcuts[idx].title = title
        state.customShortcuts[idx].description = description.isEmpty ? "Custom user shortcut." : description
        state.customShortcuts[idx].tokens = tokens
        state.customShortcuts[idx].isGlobal = isGlobal
        KeySightSharedConfig.upsertSharedCustomShortcut(state.customShortcuts[idx], allItems: state.customShortcuts)
        rebuildCatalog()
        saveState()
    }

    public func resetOverride(for id: String) {
        if let existing = curatedAndConfigShortcuts.first(where: { $0.id == id }) {
            _ = rebindEngine.resetRealRebind(item: existing)
        }
        state.overrides.removeValue(forKey: id)
        rebuildCatalog()
        saveState()
    }

    public func addCustomShortcut(appID: String, appName: String, category: String, title: String, description: String, tokens: [String], isGlobal: Bool) {
        let item = ShortcutItem(
            id: "custom.\(UUID().uuidString.prefix(8))",
            appID: appID,
            appName: appName,
            category: category.isEmpty ? "Custom" : category,
            title: title,
            description: description.isEmpty ? "Custom user shortcut." : description,
            tokens: tokens,
            source: .custom,
            essential: false,
            isGlobal: isGlobal,
            keywords: [title.lowercased(), appName.lowercased(), "custom"],
            isCustom: true
        )
        state.customShortcuts.append(item)
        KeySightSharedConfig.upsertSharedCustomShortcut(item, allItems: state.customShortcuts)
        rebuildCatalog()
        saveState()
    }

    public func deleteCustomShortcut(_ id: String) {
        state.customShortcuts.removeAll { $0.id == id }
        // custom_shortcuts.json is what keysight_reload and the next launch read; keep it in step with the UI.
        KeySightSharedConfig.deleteSharedCustomShortcut(id, allItems: state.customShortcuts)
        state.pinnedIDs.removeAll { $0 == id }
        state.masteredIDs.removeAll { $0 == id }
        state.cards.removeValue(forKey: id)
        rebuildCatalog()
        saveState()
    }

    public func updateSettings(_ transform: (inout KeySightSettings) -> Void) {
        let prevLaunch = state.settings.launchAtLogin
        let prevOpacity = state.settings.hudOpacity
        transform(&state.settings)
        syncSettingsToEventEngine()
        if state.settings.pinnedStripVisible != isPinnedStripVisible {
            isPinnedStripVisible = state.settings.pinnedStripVisible
            if isPinnedStripVisible { windowManager?.showPinnedStrip() }
            else { windowManager?.hidePinnedStrip() }
        }
        windowManager?.refreshStripClickThrough(state.settings.pinnedStripClickThrough)
        if state.settings.hudOpacity != prevOpacity {
            windowManager?.updateHUDOpacity(state.settings.hudOpacity)
        }
        if state.settings.launchAtLogin != prevLaunch {
            applyLaunchAtLogin(state.settings.launchAtLogin)
        }
        scheduleSaveState()
    }

    public func requestAccessibilityPermission() {
        let opts: NSDictionary = [kAXTrustedCheckOptionPrompt.takeUnretainedValue() as NSString: true]
        _ = AXIsProcessTrustedWithOptions(opts)
        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility") {
            NSWorkspace.shared.open(url)
        }
    }

    // MARK: - Interactive Trainer & SM-2 Engine

    public func trainerPool() -> [ShortcutItem] {
        if let tour = activeTour {
            let map = Dictionary(uniqueKeysWithValues: allKnownShortcuts.map { ($0.id, $0) })
            return tour.shortcutIDs.compactMap { map[$0] }
        }

        let base: [ShortcutItem]
        switch trainerScopeAppID {
        case "__ACTIVE__":
            base = shortcutsForActiveApp() + globalLayerShortcuts()
        case "__ALL__":
            base = curatedAndConfigShortcuts
        case "__MISSED__":
            let missed = allKnownShortcuts.filter { (state.cards[$0.id]?.mouseMisses ?? 0) > 0 }
            base = missed.isEmpty ? shortcutsForActiveApp() + globalLayerShortcuts() : missed
        case "__PINNED__":
            let pSet = Set(state.pinnedIDs)
            let pinned = allKnownShortcuts.filter { pSet.contains($0.id) }
            base = pinned.isEmpty ? shortcutsForActiveApp() + globalLayerShortcuts() : pinned
        default:
            base = curatedAndConfigShortcuts.filter { $0.appID == trainerScopeAppID }
        }

        // For Live Arena, prefer shortcuts with physically pressable chords
        if trainerTab == .liveArena {
            let playable = base.filter { !$0.playableChords.isEmpty }
            return playable.isEmpty ? base : playable
        }
        return base
    }

    public func pickNextDrillCard() {
        arenaHintLevel = 0
        arenaLastWrongTokens = []
        arenaCorrectBanner = nil
        quizPickedID = nil
        cardPresentedAt = Date()

        let pool = trainerPool()
        guard !pool.isEmpty else {
            currentDrillItem = nil
            drillChoices = []
            return
        }

        let chosen: ShortcutItem
        if activeTour != nil {
            let safeIdx = tourIndex % pool.count
            chosen = pool[safeIdx]
        } else {
            // Prioritize: (1) Mouse Misses, (2) Due SM-2 cards, (3) Pinned unmastered, (4) Unmastered essentials
            let mSet = Set(state.masteredIDs)
            let pSet = Set(state.pinnedIDs)
            let weighted = pool.filter { $0.id != currentDrillItem?.id }.sorted { a, b in
                let ca = state.cards[a.id] ?? SM2CardState()
                let cb = state.cards[b.id] ?? SM2CardState()
                let sa = (ca.mouseMisses * 40) + (ca.isDue ? 20 : 0) + (pSet.contains(a.id) ? 18 : 0) + (!mSet.contains(a.id) ? 12 : 0) + (a.essential ? 6 : 0)
                let sb = (cb.mouseMisses * 40) + (cb.isDue ? 20 : 0) + (pSet.contains(b.id) ? 18 : 0) + (!mSet.contains(b.id) ? 12 : 0) + (b.essential ? 6 : 0)
                return sa > sb
            }
            let topSlice = Array(weighted.prefix(min(6, weighted.count)))
            chosen = topSlice.randomElement() ?? pool.randomElement()!
        }

        currentDrillItem = chosen

        // Build 4 distinct choices for 4-Choice Quiz
        let targetKey = chosen.keyString
        var distractors: [ShortcutItem] = []
        for candidate in pool.shuffled() {
            if candidate.id == chosen.id { continue }
            if candidate.keyString == targetKey { continue }
            if distractors.contains(where: { $0.keyString == candidate.keyString }) { continue }
            distractors.append(candidate)
            if distractors.count == 3 { break }
        }
        drillChoices = ([chosen] + distractors).shuffled()
    }

    private func advanceTourIfCompleted() {
        guard let tour = activeTour else { return }
        tourIndex += 1
        let poolCount = max(1, trainerPool().count)
        if tourIndex >= poolCount {
            activeTour = nil
            tourIndex = 0
            showToast(CoachToast(
                kind: .masteryUnlocked,
                title: "Tour Completed: \(tour.title)!",
                subtitle: "Practiced all \(poolCount) shortcuts in this Guided Tour.",
                tokens: ["★", "DONE"],
                appName: "KeySight",
                badge: "Tour ✓"
            ), duration: 4.0)
        }
    }

    /// Evaluate a physical keypress captured safely in Live Trainer Arena
    public func handleTrainerPhysicalKey(modifiers: KeyModifiers, keyCode: UInt16, characters: String?) -> Bool {
        guard isTrainerOpen, trainerTab == .liveArena, isArenaListening,
              arenaCorrectBanner == nil, let target = currentDrillItem else {
            return false
        }

        // Plain Esc without modifiers reveals progressive hint — UNLESS target itself is Esc!
        let targetIsEsc = target.playableChords.contains { $0.keyCode == 53 && $0.modifiers.isEmpty }
        if keyCode == 53 && modifiers.isEmpty && !targetIsEsc {
            if arenaHintLevel < 2 {
                arenaHintLevel += 1
            } else {
                // Skip: in a Guided Tour the card is chosen by tourIndex, so move past it first.
                advanceTourIfCompleted()
                pickNextDrillCard()
            }
            return true
        }

        // Check if pressed chord matches any playable chord of target
        let matched = target.playableChords.contains { chord in
            chord.matches(modifiers: modifiers, keyCode: keyCode, characters: characters)
        }

        if matched {
            let elapsedMs = Date().timeIntervalSince(cardPresentedAt) * 1000
            let quality = arenaHintLevel == 0 ? (elapsedMs < 2400 ? 5 : 4) : (arenaHintLevel == 1 ? 3 : 2)
            recordDrillResult(for: target, correct: true, quality: quality, reactionMs: elapsedMs)
            arenaLastWrongTokens = []
            arenaCorrectBanner = String(format: "Nailed it in %.1fs!", elapsedMs / 1000.0)
            let capturedID = target.id
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.72) { [weak self] in
                guard let self, self.isTrainerOpen, self.currentDrillItem?.id == capturedID else { return }
                self.advanceTourIfCompleted()
                self.pickNextDrillCard()
            }
            return true
        } else {
            let keyLabel = KeyCodeMap.label(forKeyCode: keyCode)
            arenaLastWrongTokens = modifiers.symbols + [keyLabel]
            arenaSessionTotal += 1
            arenaSessionStreak = 0
            var card = state.cards[target.id] ?? SM2CardState()
            card.recordDrill(quality: 1)
            state.cards[target.id] = card
            state.recordActivityDay()
            scheduleSaveState()
            return true
        }
    }

    public func submitQuizChoice(_ chosen: ShortcutItem) {
        guard let target = currentDrillItem, quizPickedID == nil else { return }
        quizPickedID = chosen.id
        let ok = chosen.id == target.id
        recordDrillResult(for: target, correct: ok, quality: ok ? 4 : 1, reactionMs: Date().timeIntervalSince(cardPresentedAt) * 1000)
    }

    public func markCurrentArenaSelfConfirm(knewIt: Bool) {
        guard let target = currentDrillItem else { return }
        recordDrillResult(for: target, correct: knewIt, quality: knewIt ? 4 : 1, reactionMs: nil)
        if knewIt {
            advanceTourIfCompleted()
        }
        pickNextDrillCard()
    }

    private func recordDrillResult(for item: ShortcutItem, correct: Bool, quality: Int, reactionMs: Double?) {
        arenaSessionTotal += 1
        var card = state.cards[item.id] ?? SM2CardState()
        card.recordDrill(quality: quality, reactionMs: reactionMs)
        state.recordActivityDay()
        if correct {
            arenaSessionRight += 1
            arenaSessionStreak += 1
            if card.streak >= 3 && !state.masteredIDs.contains(item.id) {
                state.masteredIDs.append(item.id)
                showToast(CoachToast(
                    kind: .masteryUnlocked,
                    title: "Mastered: \(item.title)",
                    subtitle: "3× clean recall streak achieved!",
                    tokens: item.tokens,
                    appName: item.appName,
                    badge: "Mastered ✓"
                ))
            }
        } else {
            arenaSessionStreak = 0
        }
        state.cards[item.id] = card
        scheduleSaveState()
    }

    // MARK: - Passive Real-World Usage & Mouse-to-Shortcut Coach

    private func handleLiveRealWorldKey(modifiers: KeyModifiers, keyCode: UInt16, characters: String?) {
        guard !isHUDVisible && !isTrainerOpen else { return }
        guard EventMonitorEngine.isShortcutCandidate(modifiers: modifiers, keyCode: keyCode) else { return }

        // Normalize auto-Fn flag on arrows / F-keys for O(1) lookup
        var lookupMods = modifiers
        let matched: ShortcutItem?
        if let hit = liveChordIndex[LiveChordKey(mods: lookupMods, keyCode: keyCode)] {
            matched = hit
        } else if lookupMods.contains(.fn) {
            lookupMods.remove(.fn)
            matched = liveChordIndex[LiveChordKey(mods: lookupMods, keyCode: keyCode)]
        } else {
            matched = nil
        }

        guard let matched, !matched.isDisabledOnSystem else {
            // Respect Keystroke Echo for unknown shortcuts when user turns off "Only known shortcuts"
            if state.settings.keystrokeEchoEnabled && !state.settings.keystrokeEchoOnlyKnownShortcuts {
                let now = Date()
                if now.timeIntervalSince(lastEchoToastTime) >= 0.6 {
                    lastEchoToastTime = now
                    let toks = modifiers.symbols + [KeyCodeMap.label(forKeyCode: keyCode)]
                    showToast(CoachToast(
                        kind: .keystrokeEcho,
                        title: toks.joined(separator: " "),
                        subtitle: "Unmapped chord pressed in \(activeAppName)",
                        tokens: toks,
                        appName: activeAppName,
                        badge: "Key Echo"
                    ), duration: 1.8)
                }
            }
            return
        }

        var card = state.cards[matched.id] ?? SM2CardState()
        card.recordRealWorldUse()
        state.cards[matched.id] = card
        state.recordActivityDay()
        state.totalShortcutsUsedLive += 1

        let wasAlreadyMastered = state.masteredIDs.contains(matched.id)
        var justMastered = false
        if card.realWorldUses >= state.settings.autoMasterAfterUses && !wasAlreadyMastered {
            state.masteredIDs.append(matched.id)
            justMastered = true
        }
        scheduleSaveState()

        if justMastered {
            lastEchoToastTime = Date()
            showToast(CoachToast(
                kind: .masteryUnlocked,
                title: "Mastered in Real Use: \(matched.title)",
                subtitle: "Used \(card.realWorldUses)× naturally in \(matched.appName)",
                tokens: matched.tokens,
                appName: matched.appName,
                badge: "Mastered ✓"
            ))
        } else if state.settings.keystrokeEchoEnabled && !wasAlreadyMastered {
            let now = Date()
            if now.timeIntervalSince(lastEchoToastTime) >= 0.6 {
                lastEchoToastTime = now
                showToast(CoachToast(
                    kind: .keystrokeEcho,
                    title: matched.title,
                    subtitle: matched.description,
                    tokens: matched.tokens,
                    appName: matched.appName,
                    badge: "\(card.realWorldUses)× used"
                ), duration: 2.2)
            }
        }
    }

    private func handleMouseClickCoach(element: AXUIElement) {
        guard Date().timeIntervalSince(lastMouseCoachTime) > 1.8 else { return }

        var roleRef: CFTypeRef?
        AXUIElementCopyAttributeValue(element, kAXRoleAttribute as CFString, &roleRef)
        let role = (roleRef as? String) ?? ""

        // Case 1: User clicked a macOS Menu Item that literally carries a shortcut!
        if role == "AXMenuItem" {
            var titleRef: CFTypeRef?
            var cmdCharRef: CFTypeRef?
            var cmdModsRef: CFTypeRef?
            var cmdGlyphRef: CFTypeRef?
            AXUIElementCopyAttributeValue(element, kAXTitleAttribute as CFString, &titleRef)
            AXUIElementCopyAttributeValue(element, "AXMenuItemCmdChar" as CFString, &cmdCharRef)
            AXUIElementCopyAttributeValue(element, "AXMenuItemCmdModifiers" as CFString, &cmdModsRef)
            AXUIElementCopyAttributeValue(element, "AXMenuItemCmdGlyph" as CFString, &cmdGlyphRef)

            let title = (titleRef as? String) ?? ""
            let cmdChar = (cmdCharRef as? String) ?? ""
            let cmdGlyph = (cmdGlyphRef as? Int) ?? 0
            let cmdMods = (cmdModsRef as? Int) ?? 0

            let keyLabel: String?
            if cmdGlyph != 0, let mapped = KeyCodeMap.axGlyphToLabel[cmdGlyph] {
                keyLabel = mapped
            } else if !cmdChar.trimmingCharacters(in: .whitespaces).isEmpty {
                keyLabel = KeyCodeMap.normalizeKeyLabel(cmdChar)
            } else {
                keyLabel = nil
            }

            if let kl = keyLabel, !title.isEmpty {
                let tokens = KeyModifiers(axMenuModifiers: cmdMods).symbols + [kl]
                recordAndShowMouseCoach(title: title, tokens: tokens)
                return
            }
        }

        // Case 2: User clicked a window traffic light or labeled toolbar button that matches a shortcut!
        if role == "AXButton" {
            var subroleRef: CFTypeRef?
            var titleRef: CFTypeRef?
            var descRef: CFTypeRef?
            AXUIElementCopyAttributeValue(element, kAXSubroleAttribute as CFString, &subroleRef)
            AXUIElementCopyAttributeValue(element, kAXTitleAttribute as CFString, &titleRef)
            AXUIElementCopyAttributeValue(element, kAXDescriptionAttribute as CFString, &descRef)

            let subrole = (subroleRef as? String) ?? ""
            if subrole == "AXMinimizeButton" {
                recordAndShowMouseCoach(title: "Minimize Window", tokens: ["⌘", "M"], matchID: "mac.minimize")
            } else if subrole == "AXFullScreenButton" {
                recordAndShowMouseCoach(title: "Toggle Full Screen", tokens: ["⌃", "⌘", "F"], matchID: "mac.fullscreen_space")
            } else {
                let label = ((titleRef as? String) ?? (descRef as? String) ?? "").trimmingCharacters(in: .whitespaces)
                if label.count >= 3 {
                    let low = label.lowercased()
                    if let hit = shortcutsForActiveApp().first(where: { $0.title.lowercased() == low || $0.menuPath?.last?.lowercased() == low }) {
                        recordAndShowMouseCoach(title: hit.title, tokens: hit.tokens, matchID: hit.id)
                    }
                }
            }
        }
    }

    private func recordAndShowMouseCoach(title: String, tokens: [String], matchID: String? = nil) {
        lastMouseCoachTime = Date()
        let pool = shortcutsForActiveApp() + globalLayerShortcuts()
        let matched = (matchID.flatMap { id in pool.first(where: { $0.id == id }) })
            ?? pool.first(where: { $0.tokens == tokens || $0.title.caseInsensitiveCompare(title) == .orderedSame })

        // Only a miss on a known shortcut gets a card: a card for an unmatched control would never be shown,
        // drilled or referenced, and would only grow state and tracked_cards.
        var missCount = 1
        if let matched {
            var card = state.cards[matched.id] ?? SM2CardState()
            card.recordMouseMiss()
            state.cards[matched.id] = card
            missCount = card.mouseMisses
        }
        state.totalMouseMissesCaught += 1
        scheduleSaveState()

        showToast(CoachToast(
            kind: .mouseCoach,
            title: "Shortcut Tip: \(matched?.title ?? title)",
            subtitle: matched?.description ?? "Use this key combo instead of clicking in \(activeAppName).",
            tokens: tokens,
            appName: activeAppName,
            badge: "Clicked \(missCount)×"
        ), duration: 3.6)
    }

    public func showToast(_ toast: CoachToast, duration: TimeInterval = 3.0) {
        toastHideTimer?.invalidate()
        activeToast = toast
        windowManager?.showToastPill()
        toastHideTimer = Timer.scheduledTimer(withTimeInterval: duration, repeats: false) { [weak self] _ in
            Task { @MainActor in
                self?.activeToast = nil
                self?.windowManager?.hideToastPill()
            }
        }
    }

    // MARK: - Frontmost App & Event Wiring

    private func captureCurrentFrontmostApp() {
        if let app = NSWorkspace.shared.frontmostApplication,
           app.bundleIdentifier != Bundle.main.bundleIdentifier {
            updateActiveApp(app)
        }
    }

    private func setupWorkspaceObserver() {
        let nc = NSWorkspace.shared.notificationCenter
        workspaceObserver = nc.addObserver(
            forName: NSWorkspace.didActivateApplicationNotification,
            object: nil,
            queue: .main
        ) { [weak self] note in
            guard let app = note.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication else { return }
            Task { @MainActor in
                guard let self else { return }
                if app.bundleIdentifier == Bundle.main.bundleIdentifier { return }
                self.updateActiveApp(app)
                if self.isXRayActive {
                    self.hideXRay()
                }
            }
        }
        launchObserver = nc.addObserver(
            forName: NSWorkspace.didLaunchApplicationNotification,
            object: nil,
            queue: .main
        ) { [weak self] _ in
            Task { @MainActor in
                self?.refreshRunningApps()
                self?.lastLiveSyncEvent = "App launched — live list refreshed"
            }
        }
        terminateObserver = nc.addObserver(
            forName: NSWorkspace.didTerminateApplicationNotification,
            object: nil,
            queue: .main
        ) { [weak self] note in
            let bid = (note.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication)?.bundleIdentifier
            Task { @MainActor in
                self?.refreshRunningApps()
                if let bid { self?.axMenuScraper.invalidateCache(forBundleID: bid) }
            }
        }
    }

    private func updateActiveApp(_ app: NSRunningApplication) {
        let bid = app.bundleIdentifier ?? "unknown.app"
        let name = app.localizedName ?? bid
        let pid = app.processIdentifier
        if bid != activeAppBundleID || pid != activeAppPID {
            activeAppBundleID = bid
            activeAppName = name
            activeAppPID = pid
            activeAppIcon = app.icon
            rebuildLiveChordIndex()
            refreshLiveMenusForActiveApp()
        }
    }

    private func setupEventCallbacks() {
        eventEngine.onCarbonHotKey = { [weak self] id in
            guard let self else { return }
            switch id {
            case EventMonitorEngine.hkToggleHUD:      self.toggleHUD()
            case EventMonitorEngine.hkOpenTrainer:    self.openTrainer()
            case EventMonitorEngine.hkToggleXRay:     self.toggleXRay()
            case EventMonitorEngine.hkToggleStrip:    self.togglePinnedStrip()
            case EventMonitorEngine.hkKeychronStudio: self.openKeychronStudio()
            default: break
            }
        }

        eventEngine.onHoldPeekStart = { [weak self] trigger in
            self?.showPeekHUD(trigger: trigger)
        }

        eventEngine.onHoldPeekEnd = { [weak self] in
            guard let self, self.isHUDPeekMode else { return }
            self.hideHUD()
        }

        eventEngine.onPinPeekRequested = { [weak self] in
            self?.pinPeekHUD()
        }

        eventEngine.shouldIgnoreMouseDownAtPoint = { [weak self] cgPt in
            self?.windowManager?.isCGPointInsideHUD(cgPt) ?? false
        }

        eventEngine.onHeldModifiersChanged = { [weak self] mods in
            guard let self else { return }
            self.heldModifiers = mods
            if mods.isEmpty || self.isHUDVisible || self.isTrainerOpen {
                self.windowManager?.hideModifierRibbon()
            } else if !self.shortcutsMatchingHeldModifiers(mods).isEmpty {
                self.windowManager?.showModifierRibbon()
            } else {
                self.windowManager?.hideModifierRibbon()
            }
        }

        eventEngine.onTrainerModifiersChanged = { [weak self] mods in
            self?.trainerLivePressedMods = mods
        }

        eventEngine.onLiveKeyChordPressed = { [weak self] mods, code, chars in
            self?.handleLiveRealWorldKey(modifiers: mods, keyCode: code, characters: chars)
        }

        eventEngine.onMouseClickedAXElement = { [weak self] el, _ in
            self?.handleMouseClickCoach(element: el)
        }

        eventEngine.onTrainerCapturedKey = { [weak self] mods, code, chars in
            self?.handleTrainerPhysicalKey(modifiers: mods, keyCode: code, characters: chars) ?? false
        }

        eventEngine.trainerCaptureGate = { [weak self] in
            self?.windowManager?.isTrainerWindowFocused ?? false
        }
    }

    private func syncSettingsToEventEngine() {
        eventEngine.holdLeftCmdEnabled = state.settings.holdLeftCmdPeekEnabled
        eventEngine.holdLeftCmdDelay = state.settings.holdLeftCmdDelay
        eventEngine.holdLeftOptEnabled = state.settings.holdLeftOptPeekEnabled
        eventEngine.holdLeftOptDelay = state.settings.holdLeftOptDelay
        eventEngine.liveModifierRibbonEnabled = state.settings.liveModifierRibbonEnabled
        eventEngine.mouseCoachEnabled = state.settings.mouseToShortcutCoachEnabled
    }

    private func startTimers() {
        trustPollTimer = Timer.scheduledTimer(withTimeInterval: 2.0, repeats: true) { [weak self] _ in
            Task { @MainActor in
                guard let self else { return }
                let nowTrusted = AXIsProcessTrusted()
                if nowTrusted != self.isAccessibilityTrusted {
                    self.isAccessibilityTrusted = nowTrusted
                    if nowTrusted {
                        self.eventEngine.tryStartEventTap()
                        self.refreshLiveMenusForActiveApp(force: true)
                    }
                    self.writeLiveStatusSnapshot()
                }
                // Drops a tap that lost Accessibility or was disabled, and re-arms the trust poll.
                let wasActive = self.eventEngine.isEventTapActive
                self.eventEngine.verifyEventTap()
                if wasActive != self.eventEngine.isEventTapActive { self.writeLiveStatusSnapshot() }
            }
        }
        // No periodic catalog rebuild: ConfigFileWatcher re-arms after atomic saves, picks up files and folders
        // created after launch, and runs its own slow signature check that reports only real changes.
    }

    private func applyLaunchAtLogin(_ enabled: Bool) {
        if #available(macOS 13.0, *) {
            do {
                if enabled { try SMAppService.mainApp.register() }
                else { try SMAppService.mainApp.unregister() }
            } catch {
                // Non-fatal on unsigned ad-hoc dev bundles
            }
        }
    }

    public func scheduleSaveState() {
        saveDebounceTimer?.invalidate()
        saveDebounceTimer = Timer.scheduledTimer(withTimeInterval: 2.5, repeats: false) { [weak self] _ in
            Task { @MainActor in
                guard let self else { return }
                self.applyUsageRetention()
                guard let data = self.persistence.serializeState(self.state) else { return }
                let store = self.persistence
                // Numbered now, on the main thread: if a newer saveState() reaches disk first, this write is skipped.
                let version = store.reserveStateVersion()
                DispatchQueue.global(qos: .utility).async {
                    store.saveRawData(data, version: version)
                }
            }
        }
    }

    public func saveState() {
        saveDebounceTimer?.invalidate()
        saveDebounceTimer = nil
        applyUsageRetention()
        persistence.save(state)
    }

    /// Expires stale passive usage data in memory (see `PersistenceStore.applyUsageRetention`). Works on a copy
    /// and publishes only when something changed, so a routine save does not redraw the UI.
    private func applyUsageRetention() {
        var copy = state
        if PersistenceStore.applyUsageRetention(&copy) > 0 { state = copy }
    }

    public func writeLiveStatusSnapshot() {
        let auditPayload: [[String: Any]] = auditEntries.map { a in
            [
                "chord": a.chord,
                "owner": a.owner,
                "status": a.status,
                "scope": a.scope,
                "notes": a.notes,
                "isConflict": a.isConflict
            ]
        }
        let payload: [String: Any] = [
            "running": true,
            "pid": ProcessInfo.processInfo.processIdentifier,
            "active_app": activeAppName,
            "shortcuts_loaded": curatedAndConfigShortcuts.count,
            "live_menu_items": liveMenuShortcuts.count,
            "synced_sources": syncedConfigSources,
            "keychron_connected": keychronSnapshot != nil,
            "keychron_product": keychronSnapshot?.productName ?? "",
            "via_version": keychronSnapshot?.viaProtocolVersion ?? 0,
            "accessibility_trusted": isAccessibilityTrusted,
            "event_tap_active": eventEngine.isEventTapActive,
            "mastered": state.masteredIDs.count,
            "live_uses": state.totalShortcutsUsedLive,
            "mouse_misses": state.totalMouseMissesCaught,
            "conflicts": auditEntries.filter(\.isConflict).count,
            "entries": auditPayload,
            "state_path": persistence.stateURL.path
        ]
        let store = persistence
        DispatchQueue.global(qos: .utility).async {
            store.writeStatusSnapshot(payload)
        }
    }

    // MARK: - URL Scheme Routing (`keysight://...`)

    /// Where a `keysight://` command came from.
    public enum URLCommandSource {
        /// KeySightCLI over the 0600 command socket (peer verified as the same user).
        case cli
        /// A link or another app opened the URL (Launch Services); a web page can do this after a browser prompt.
        case urlScheme
        /// A DistributedNotification, which any process in the session can post (older CLIs, second launch).
        case broadcast
    }

    /// Every host the CLI help documents, plus their aliases. Anything else is ignored.
    static let urlCommandHosts: Set<String> = [
        "toggle", "hud", "show", "open", "hide", "search", "audit", "conflicts", "status",
        "train", "drill", "quiz", "tours", "xray", "strip", "keychron", "q12", "firmware", "settings", "refresh"
    ]
    /// The only commands a DistributedNotification may run: showing or hiding the HUD and refreshing the status file.
    static let broadcastCommandHosts: Set<String> = ["toggle", "hud", "show", "open", "hide", "status"]
    /// Commands that open a window and take focus: a link must be confirmed by the user first.
    static let linkConfirmHosts: Set<String> = [
        "train", "drill", "quiz", "tours", "keychron", "q12", "firmware", "settings", "refresh", "audit", "conflicts"
    ]
    /// Minimum seconds between full rescans started by `keysight://refresh` or `keysight://audit`.
    static let urlRescanInterval: TimeInterval = 10

    private var lastURLRescanAt: Date = .distantPast
    private var isConfirmingLinkCommand = false

    /// Pure routing policy (unit-tested): may a command for `host` from `source` run at all?
    static func isURLCommandAllowed(host: String, source: URLCommandSource) -> Bool {
        guard urlCommandHosts.contains(host) else { return false }
        if source == .broadcast { return broadcastCommandHosts.contains(host) }
        return true
    }

    private func allowURLRescan() -> Bool {
        let now = Date()
        guard now.timeIntervalSince(lastURLRescanAt) >= Self.urlRescanInterval else { return false }
        lastURLRescanAt = now
        return true
    }

    private func confirmLinkCommand(_ host: String) -> Bool {
        guard !isConfirmingLinkCommand else { return false }
        isConfirmingLinkCommand = true
        defer { isConfirmingLinkCommand = false }
        let alert = NSAlert()
        alert.alertStyle = .informational
        alert.messageText = "Open KeySight from a link?"
        alert.informativeText = "A link or another app asked KeySight to run \"\(host)\". Allow it only if you just clicked a KeySight link yourself."
        alert.addButton(withTitle: "Cancel")   // first button: default (Return)
        alert.addButton(withTitle: "Open")
        alert.window.level = .floating
        NSApp.activate(ignoringOtherApps: true)
        return alert.runModal() == .alertSecondButtonReturn
    }

    /// `source` has no default: every caller must say where the command came from, so a new entry point can
    /// never get the CLI's full trust by accident.
    public func handleURL(_ url: URL, source: URLCommandSource) {
        guard url.scheme == "keysight" else { return }
        let host = (url.host ?? "").lowercased()
        guard Self.isURLCommandAllowed(host: host, source: source) else {
            NSLog("[KeySight] ignored keysight:// command \"%@\" (unknown, or not allowed from this source)", host)
            return
        }
        if source == .urlScheme && Self.linkConfirmHosts.contains(host) && !confirmLinkCommand(host) {
            return
        }
        let comps = URLComponents(url: url, resolvingAgainstBaseURL: false)
        let query = comps?.queryItems?.first(where: { $0.name == "q" })?.value

        switch host {
        case "toggle", "hud":
            toggleHUD(initialQuery: query)
        case "show", "open":
            toggleHUD(forceOpen: true, initialQuery: query)
        case "hide":
            hideHUD()
        case "search":
            toggleHUD(forceOpen: true, scope: .allApps, initialQuery: query ?? "")
        case "audit", "conflicts":
            if allowURLRescan() { reloadLiveConfig() }
            toggleHUD(forceOpen: true, scope: .auditConflicts)
        case "status":
            writeLiveStatusSnapshot()
        case "train", "drill":
            openTrainer(tab: .liveArena)
        case "quiz":
            openTrainer(tab: .speedQuiz)
        case "tours":
            openTrainer(tab: .guidedTours)
        case "xray":
            toggleXRay()
        case "strip":
            togglePinnedStrip()
        case "keychron", "q12", "firmware":
            openKeychronStudio()
        case "settings":
            openSettings()
        case "refresh":
            guard allowURLRescan() else {
                NSLog("[KeySight] keysight://refresh ignored: a rescan ran less than %.0f s ago", Self.urlRescanInterval)
                return
            }
            reloadLiveConfig(reason: "manual refresh")
            refreshRunningApps()
            refreshKeychronFirmware()
            refreshLiveMenusForActiveApp(force: true)
        default:
            break // Unreachable: unknown hosts were rejected above.
        }
    }
}
