import Foundation
import SwiftUI

// MARK: - Shortcut Origin / Source Layer

public enum ShortcutSource: String, Codable, CaseIterable, Sendable {
    case curated      = "Curated"
    case liveMenu     = "Live Menu"
    case spaceman     = "Spaceman"
    case hammerspoon  = "Hammerspoon"
    case hex          = "Hex"
    case raycast      = "Raycast"
    case macosSystem  = "macOS"
    case liveConfig   = "Live Config"
    case keychron     = "Keychron"
    case userOverride = "User Override"
    case custom       = "Custom"

    /// A name this build does not know (a source renamed or removed in another release) decodes as
    /// `.custom`, so one stale value cannot make the whole state file unreadable.
    public init(from decoder: Decoder) throws {
        let raw = try? decoder.singleValueContainer().decode(String.self)
        self = raw.flatMap { ShortcutSource(rawValue: $0) } ?? .custom
    }

    public var badgeLabel: String {
        switch self {
        case .curated:      return "App"
        case .liveMenu:     return "Menu"
        case .spaceman:     return "Spaceman"
        case .hammerspoon:  return "HS"
        case .hex:          return "Hex"
        case .raycast:      return "Raycast"
        case .macosSystem:  return "macOS"
        case .liveConfig:   return "Synced"
        case .keychron:     return "Q12 HE"
        case .userOverride: return "Rebound"
        case .custom:       return "Custom"
        }
    }

    public var accentColor: Color {
        switch self {
        case .curated:      return Color(red: 0.45, green: 0.68, blue: 1.0)
        case .liveMenu:     return Color(red: 0.36, green: 0.85, blue: 0.68)
        case .spaceman:     return Color(red: 0.72, green: 0.48, blue: 1.0)
        case .hammerspoon:  return Color(red: 1.0, green: 0.68, blue: 0.28)
        case .hex:          return Color(red: 1.0, green: 0.44, blue: 0.66)
        case .raycast:      return Color(red: 1.0, green: 0.39, blue: 0.39)
        case .macosSystem:  return Color(red: 0.56, green: 0.78, blue: 0.98)
        case .liveConfig:   return Color(red: 0.32, green: 0.90, blue: 0.78)
        case .keychron:     return Color(red: 0.77, green: 0.61, blue: 1.0)
        case .userOverride: return Color(red: 0.98, green: 0.82, blue: 0.32)
        case .custom:       return Color(red: 0.95, green: 0.58, blue: 0.92)
        }
    }
}

// MARK: - Tolerant Decoding Helper

fileprivate extension KeyedDecodingContainer {
    /// Decodes `key` when it is present and not null; otherwise returns `fallback` (the property default).
    /// Synthesized Decodable throws keyNotFound for a missing key even when the property has a default,
    /// which would make every older state.json unreadable as soon as a field is added.
    func value<T: Decodable>(_ key: Key, or fallback: T) throws -> T {
        try decodeIfPresent(T.self, forKey: key) ?? fallback
    }
}

// MARK: - App & System Profile Identifiers

public struct AppProfile: Identifiable, Hashable, Codable, Sendable {
    public let id: String             // Bundle ID or virtual layer ID (e.g. "com.google.antigravity", "layer.spaceman")
    public let displayName: String
    public let shortName: String
    public let sfSymbol: String
    public let isGlobalLayer: Bool
    public let bundleIDs: [String]    // Multiple bundle IDs that map to this profile (e.g. Chrome + Chrome PWAs)
    public let accentHex: String
    public let summary: String

    public init(
        id: String,
        displayName: String,
        shortName: String,
        sfSymbol: String,
        isGlobalLayer: Bool = false,
        bundleIDs: [String] = [],
        accentHex: String = "#6BA8FF",
        summary: String = ""
    ) {
        self.id = id
        self.displayName = displayName
        self.shortName = shortName
        self.sfSymbol = sfSymbol
        self.isGlobalLayer = isGlobalLayer
        self.bundleIDs = bundleIDs.isEmpty ? [id] : bundleIDs
        self.accentHex = accentHex
        self.summary = summary
    }
}

// MARK: - Core Shortcut Model

public struct ShortcutItem: Identifiable, Hashable, Codable, Sendable {
    public let id: String
    public var appID: String            // Matches AppProfile.id (bundleID or "layer.spaceman", "layer.macos", etc.)
    public var appName: String
    public var category: String
    public var title: String
    public var description: String      // Plain-English explanation of WHAT IT DOES
    public var tokens: [String]         // Tactile keycap tokens: ["⌥", "↑", "/", "↓"]
    public var defaultTokens: [String]
    public let source: ShortcutSource
    public let essential: Bool
    public var isGlobal: Bool
    public let menuPath: [String]?      // If sourced from AXMenuBar, full path ["File", "New Tab"] for live execution
    public let keywords: [String]       // Extra search synonyms ("lock", "sleep", "close", "switch chat", etc.)
    public var isDisabledOnSystem: Bool // e.g., macOS symbolic hotkey currently toggled OFF in System Settings
    public var isOverridden: Bool
    public var isCustom: Bool
    public var conflictNote: String?

    public init(
        id: String,
        appID: String,
        appName: String,
        category: String,
        title: String,
        description: String,
        tokens: [String],
        source: ShortcutSource = .curated,
        essential: Bool = false,
        isGlobal: Bool = false,
        menuPath: [String]? = nil,
        keywords: [String] = [],
        isDisabledOnSystem: Bool = false,
        isOverridden: Bool = false,
        isCustom: Bool = false,
        conflictNote: String? = nil
    ) {
        self.id = id
        self.appID = appID
        self.appName = appName
        self.category = category
        self.title = title
        self.description = description
        self.tokens = tokens
        self.defaultTokens = tokens
        self.source = source
        self.essential = essential
        self.isGlobal = isGlobal
        self.menuPath = menuPath
        self.keywords = keywords
        self.isDisabledOnSystem = isDisabledOnSystem
        self.isOverridden = isOverridden
        self.isCustom = isCustom
        self.conflictNote = conflictNote
    }

    enum CodingKeys: String, CodingKey {
        case id, appID, appName, category, title, description, tokens, defaultTokens, source, essential
        case isGlobal, menuPath, keywords, isDisabledOnSystem, isOverridden, isCustom, conflictNote
    }

    /// Only `id` is required; every other field falls back to a default when it is missing.
    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let decodedID = try c.decode(String.self, forKey: .id)
        let decodedTokens = try c.value(.tokens, or: [String]())
        self.id = decodedID
        self.appID = try c.value(.appID, or: "layer.custom")
        self.appName = try c.value(.appName, or: "Custom")
        self.category = try c.value(.category, or: "Custom")
        self.title = try c.value(.title, or: decodedID)
        self.description = try c.value(.description, or: "")
        self.tokens = decodedTokens
        self.defaultTokens = try c.value(.defaultTokens, or: decodedTokens)
        self.source = try c.value(.source, or: ShortcutSource.custom)
        self.essential = try c.value(.essential, or: false)
        self.isGlobal = try c.value(.isGlobal, or: false)
        self.menuPath = try c.decodeIfPresent([String].self, forKey: .menuPath)
        self.keywords = try c.value(.keywords, or: [String]())
        self.isDisabledOnSystem = try c.value(.isDisabledOnSystem, or: false)
        self.isOverridden = try c.value(.isOverridden, or: false)
        self.isCustom = try c.value(.isCustom, or: false)
        self.conflictNote = try c.decodeIfPresent(String.self, forKey: .conflictNote)
    }

    public var playableChords: [KeyChord] {
        KeyCodeMap.parseChords(from: tokens)
    }

    public var keyString: String {
        tokens.joined(separator: " ")
    }

    /// Check if this shortcut uses ALL of the currently held modifiers (used for Live Modifier-Hold Chord Ribbon)
    public func matchesHeldModifiers(_ held: KeyModifiers) -> Bool {
        guard !held.isEmpty else { return false }
        for chord in playableChords {
            if chord.modifiers == held {
                return true
            }
        }
        return false
    }
}

// MARK: - Spaced Repetition (SM-2) & Real-World Mastery State

public struct SM2CardState: Codable, Hashable, Sendable {
    public var repetitions: Int = 0
    public var intervalDays: Double = 0
    public var easeFactor: Double = 2.5
    public var nextReviewDate: Date = .distantPast
    public var streak: Int = 0
    public var totalCorrect: Int = 0
    public var totalWrong: Int = 0
    public var realWorldUses: Int = 0
    public var mouseMisses: Int = 0
    public var lastUsedDate: Date? = nil
    /// When the mouse coach last counted a miss; passive usage data expires after
    /// `PersistenceStore.usageRetentionDays` days.
    public var lastMissDate: Date? = nil
    public var averageReactionMs: Double? = nil

    public init() {}

    enum CodingKeys: String, CodingKey {
        case repetitions, intervalDays, easeFactor, nextReviewDate, streak, totalCorrect, totalWrong
        case realWorldUses, mouseMisses, lastUsedDate, lastMissDate, averageReactionMs
    }

    /// Missing fields keep their defaults (see `KeyedDecodingContainer.value(_:or:)`).
    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let d = SM2CardState()
        repetitions = try c.value(.repetitions, or: d.repetitions)
        intervalDays = try c.value(.intervalDays, or: d.intervalDays)
        easeFactor = try c.value(.easeFactor, or: d.easeFactor)
        nextReviewDate = try c.value(.nextReviewDate, or: d.nextReviewDate)
        streak = try c.value(.streak, or: d.streak)
        totalCorrect = try c.value(.totalCorrect, or: d.totalCorrect)
        totalWrong = try c.value(.totalWrong, or: d.totalWrong)
        realWorldUses = try c.value(.realWorldUses, or: d.realWorldUses)
        mouseMisses = try c.value(.mouseMisses, or: d.mouseMisses)
        lastUsedDate = try c.decodeIfPresent(Date.self, forKey: .lastUsedDate)
        lastMissDate = (try? c.decodeIfPresent(Date.self, forKey: .lastMissDate)) ?? nil
        averageReactionMs = try c.decodeIfPresent(Double.self, forKey: .averageReactionMs)
    }

    public mutating func recordDrill(quality: Int, reactionMs: Double? = nil) {
        // SM-2 algorithm (quality 0..5; >= 3 is recall success)
        let q = max(0, min(5, quality))
        if q >= 3 {
            totalCorrect += 1
            streak += 1
            if repetitions == 0 {
                intervalDays = 1
            } else if repetitions == 1 {
                intervalDays = 4
            } else {
                intervalDays = max(1, round(intervalDays * easeFactor))
            }
            repetitions += 1
        } else {
            totalWrong += 1
            streak = 0
            repetitions = 0
            intervalDays = 0.25
        }
        let delta = 0.1 - Double(5 - q) * (0.08 + Double(5 - q) * 0.02)
        easeFactor = max(1.3, easeFactor + delta)
        nextReviewDate = Date().addingTimeInterval(intervalDays * 86400)
        if let ms = reactionMs {
            if let prev = averageReactionMs {
                averageReactionMs = prev * 0.7 + ms * 0.3
            } else {
                averageReactionMs = ms
            }
        }
    }

    public mutating func recordRealWorldUse() {
        realWorldUses += 1
        streak += 1
        lastUsedDate = Date()
    }

    public mutating func recordMouseMiss() {
        mouseMisses += 1
        streak = 0
        nextReviewDate = Date() // Due immediately for training!
        lastMissDate = Date()
    }

    public var isDue: Bool {
        nextReviewDate <= Date()
    }

    public var masteryScore: Double {
        let weighted = Double(realWorldUses) * 0.22 + Double(totalCorrect) * 0.20 + Double(streak) * 0.12 - Double(mouseMisses) * 0.15
        return max(0.0, min(1.0, weighted))
    }
}

// MARK: - Overlay Modes & Filtering

public enum HUDScope: String, CaseIterable, Identifiable, Sendable {
    case activeApp      = "Current App"
    case activePlus     = "App + Global"
    case globalOnly     = "Global Layers"
    case liveMenus      = "Live Menus"
    case allApps        = "All Apps"
    case practicing     = "Practicing ★"
    case missed         = "Mouse Misses"
    case auditConflicts = "Audit & Conflicts"

    public var id: String { rawValue }

    /// The platform-neutral name used in config.json (`default_scope`) and the agent API, shared with
    /// Windows and the Python server (spec/config.schema.json). `rawValue` is the label shown in the UI.
    public var configName: String {
        switch self {
        case .activeApp:      return "ActiveApp"
        case .activePlus:     return "ActivePlus"
        case .globalOnly:     return "GlobalOnly"
        case .liveMenus:      return "LiveMenus"
        case .allApps:        return "AllApps"
        case .practicing:     return "Practicing"
        case .missed:         return "Missed"
        case .auditConflicts: return "AuditConflicts"
        }
    }

    /// Accepts a config name ("ActivePlus", any case) or a UI label ("App + Global", as older versions stored).
    public init?(configName: String) {
        let name = configName.trimmingCharacters(in: .whitespacesAndNewlines)
        guard let match = Self.allCases.first(where: {
            $0.configName.caseInsensitiveCompare(name) == .orderedSame || $0.rawValue == name
        }) else { return nil }
        self = match
    }

    public var icon: String {
        switch self {
        case .activeApp:      return "app.badge"
        case .activePlus:     return "square.stack.3d.up"
        case .globalOnly:     return "globe"
        case .liveMenus:      return "menubar.rectangle"
        case .allApps:        return "square.grid.3x3"
        case .practicing:     return "star.fill"
        case .missed:         return "cursorarrow.click.badge.clock"
        case .auditConflicts: return "exclamationmark.triangle.fill"
        }
    }
}

public struct HotkeyAuditEntry: Identifiable, Hashable, Codable, Sendable {
    public var id: String { "\(chord)|\(owner)|\(scope)" }
    public let chord: String
    public let owner: String
    public let status: String
    public let scope: String
    public let notes: String
    public let isConflict: Bool

    public init(chord: String, owner: String, status: String, scope: String, notes: String, isConflict: Bool) {
        self.chord = chord
        self.owner = owner
        self.status = status
        self.scope = scope
        self.notes = notes
        self.isConflict = isConflict
    }
}

public enum TrainerTab: String, CaseIterable, Identifiable, Sendable {
    case liveArena   = "Live Keypress Arena"
    case speedQuiz   = "4-Choice Quiz"
    case guidedTours = "Guided Tours"
    case analytics   = "Mastery & Weak Spots"

    public var id: String { rawValue }
}

// MARK: - Ambient Feedback & Spatial X-Ray Models

public struct CoachToast: Identifiable, Equatable, Sendable {
    public enum Kind: Sendable {
        case mouseCoach       // Clicked menu/button instead of pressing shortcut
        case keystrokeEcho    // Pressed shortcut in real app — shows what it does!
        case masteryUnlocked  // Graduated a shortcut to Mastered!
        case info
    }

    public let id = UUID()
    public let kind: Kind
    public let title: String
    public let subtitle: String
    public let tokens: [String]
    public let appName: String
    public let badge: String?
    public let timestamp = Date()
}

public struct XRayBadge: Identifiable, Hashable, Sendable {
    public let id: String
    public let shortcut: ShortcutItem
    public let screenRect: CGRect      // Cocoa global screen coordinates (bottom-left origin)
    public let controlTitle: String
}

public struct GuidedTour: Identifiable, Hashable, Sendable {
    public let id: String
    public let title: String
    public let subtitle: String
    public let sfSymbol: String
    public let accentHex: String
    public let shortcutIDs: [String]
}

// MARK: - User Preferences & Persistent Store Schema

public struct KeySightSettings: Codable, Equatable, Sendable {
    public var holdLeftCmdPeekEnabled: Bool = true
    public var holdLeftCmdDelay: Double = 0.55
    public var holdLeftOptPeekEnabled: Bool = true
    public var holdLeftOptDelay: Double = 0.65
    public var liveModifierRibbonEnabled: Bool = true
    public var mouseToShortcutCoachEnabled: Bool = true
    public var keystrokeEchoEnabled: Bool = true
    public var keystrokeEchoOnlyKnownShortcuts: Bool = true
    public var pinnedStripVisible: Bool = false
    public var pinnedStripClickThrough: Bool = false
    public var showGlobalLayersInPeek: Bool = true
    public var hideMasteredInHUD: Bool = false
    public var onlyEssentialsInPeek: Bool = false
    public var hudOpacity: Double = 0.94
    public var autoMasterAfterUses: Int = 5
    public var launchAtLogin: Bool = false
    public var defaultScope: String = HUDScope.activePlus.rawValue

    public init() {}

    enum CodingKeys: String, CodingKey {
        case holdLeftCmdPeekEnabled, holdLeftCmdDelay, holdLeftOptPeekEnabled, holdLeftOptDelay
        case liveModifierRibbonEnabled, mouseToShortcutCoachEnabled, keystrokeEchoEnabled
        case keystrokeEchoOnlyKnownShortcuts, pinnedStripVisible, pinnedStripClickThrough
        case showGlobalLayersInPeek, hideMasteredInHUD, onlyEssentialsInPeek, hudOpacity
        case autoMasterAfterUses, launchAtLogin, defaultScope
    }

    /// Missing settings keep their defaults, so a release that adds a setting still reads older files.
    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let d = KeySightSettings()
        holdLeftCmdPeekEnabled = try c.value(.holdLeftCmdPeekEnabled, or: d.holdLeftCmdPeekEnabled)
        holdLeftCmdDelay = try c.value(.holdLeftCmdDelay, or: d.holdLeftCmdDelay)
        holdLeftOptPeekEnabled = try c.value(.holdLeftOptPeekEnabled, or: d.holdLeftOptPeekEnabled)
        holdLeftOptDelay = try c.value(.holdLeftOptDelay, or: d.holdLeftOptDelay)
        liveModifierRibbonEnabled = try c.value(.liveModifierRibbonEnabled, or: d.liveModifierRibbonEnabled)
        mouseToShortcutCoachEnabled = try c.value(.mouseToShortcutCoachEnabled, or: d.mouseToShortcutCoachEnabled)
        keystrokeEchoEnabled = try c.value(.keystrokeEchoEnabled, or: d.keystrokeEchoEnabled)
        keystrokeEchoOnlyKnownShortcuts = try c.value(.keystrokeEchoOnlyKnownShortcuts, or: d.keystrokeEchoOnlyKnownShortcuts)
        pinnedStripVisible = try c.value(.pinnedStripVisible, or: d.pinnedStripVisible)
        pinnedStripClickThrough = try c.value(.pinnedStripClickThrough, or: d.pinnedStripClickThrough)
        showGlobalLayersInPeek = try c.value(.showGlobalLayersInPeek, or: d.showGlobalLayersInPeek)
        hideMasteredInHUD = try c.value(.hideMasteredInHUD, or: d.hideMasteredInHUD)
        onlyEssentialsInPeek = try c.value(.onlyEssentialsInPeek, or: d.onlyEssentialsInPeek)
        hudOpacity = try c.value(.hudOpacity, or: d.hudOpacity)
        autoMasterAfterUses = try c.value(.autoMasterAfterUses, or: d.autoMasterAfterUses)
        launchAtLogin = try c.value(.launchAtLogin, or: d.launchAtLogin)
        defaultScope = try c.value(.defaultScope, or: d.defaultScope)
    }
}

public struct PersistedState: Codable, Sendable {
    /// Version of the state.json layout this build writes. Raise it together with a step in
    /// `PersistenceStore.migrate` whenever a field changes meaning.
    /// Version 2: live keybindings.json items have content-derived ids (see `LiveKeybindingIDs`).
    public static let currentSchemaVersion = 2

    /// Files written before this field existed have the version 1 layout.
    public var schemaVersion: Int = PersistedState.currentSchemaVersion
    public var pinnedIDs: [String] = [
        "agy.prev_next_conversation",
        "agy.search_conversations",
        "agy.toggle_side_panel",
        "sm.switch_workspace",
        "sm.move_window_workspace",
        "sys.lock_screen",
        "sys.sleep_display"
    ]
    public var masteredIDs: [String] = []
    public var overrides: [String: [String]] = [:]
    public var customShortcuts: [ShortcutItem] = []
    public var cards: [String: SM2CardState] = [:]
    public var settings: KeySightSettings = KeySightSettings()
    public var totalShortcutsUsedLive: Int = 0
    public var totalMouseMissesCaught: Int = 0
    public var dailyStreakDays: Int = 1
    public var lastActiveDay: String = ""
    /// Set when a version 1 file is upgraded: overrides, cards and pins of live keybindings.json items still use
    /// positional ids and are moved to the stable ids after the next live config parse.
    public var pendingLiveIDMigration: Bool = false

    public init() {}

    enum CodingKeys: String, CodingKey {
        case schemaVersion, pinnedIDs, masteredIDs, overrides, customShortcuts, cards, settings
        case totalShortcutsUsedLive, totalMouseMissesCaught, dailyStreakDays, lastActiveDay
        case pendingLiveIDMigration
    }

    /// Missing fields keep their defaults, so a release that adds a field still reads older files.
    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let d = PersistedState()
        // A file without the field predates versioning: it has the version 1 layout, whatever
        // `currentSchemaVersion` is by now, so `PersistenceStore.migrate` still upgrades it.
        schemaVersion = try c.value(.schemaVersion, or: 1)
        pinnedIDs = try c.value(.pinnedIDs, or: d.pinnedIDs)
        masteredIDs = try c.value(.masteredIDs, or: d.masteredIDs)
        overrides = try c.value(.overrides, or: d.overrides)
        customShortcuts = try c.value(.customShortcuts, or: d.customShortcuts)
        cards = try c.value(.cards, or: d.cards)
        settings = try c.value(.settings, or: d.settings)
        totalShortcutsUsedLive = try c.value(.totalShortcutsUsedLive, or: d.totalShortcutsUsedLive)
        totalMouseMissesCaught = try c.value(.totalMouseMissesCaught, or: d.totalMouseMissesCaught)
        dailyStreakDays = try c.value(.dailyStreakDays, or: d.dailyStreakDays)
        lastActiveDay = try c.value(.lastActiveDay, or: d.lastActiveDay)
        pendingLiveIDMigration = try c.value(.pendingLiveIDMigration, or: d.pendingLiveIDMigration)
    }

    /// Counts the local day of `now` as active. Called whenever a drill or a real-world use is recorded (never
    /// at load, so launching alone is not activity), which also rolls the streak over at midnight in an
    /// instance that runs for days. Returns true when the streak or day changed.
    @discardableResult
    public mutating func recordActivityDay(now: Date = Date(), calendar: Calendar = .current) -> Bool {
        let fmt = DateFormatter()
        fmt.locale = Locale(identifier: "en_US_POSIX")
        fmt.calendar = Calendar(identifier: .gregorian)
        fmt.timeZone = calendar.timeZone
        fmt.dateFormat = "yyyy-MM-dd"
        let today = fmt.string(from: now)
        if lastActiveDay == today { return false }
        let yesterday = calendar.date(byAdding: .day, value: -1, to: now).map { fmt.string(from: $0) }
        dailyStreakDays = (yesterday != nil && lastActiveDay == yesterday) ? max(1, dailyStreakDays) + 1 : 1
        lastActiveDay = today
        return true
    }
}

// MARK: - Hex Color Helper

public extension Color {
    init(hex: String) {
        let cleaned = hex.trimmingCharacters(in: CharacterSet.alphanumerics.inverted)
        var int: UInt64 = 0
        Scanner(string: cleaned).scanHexInt64(&int)
        let r, g, b: UInt64
        if cleaned.count == 6 {
            (r, g, b) = ((int >> 16) & 0xFF, (int >> 8) & 0xFF, int & 0xFF)
        } else {
            (r, g, b) = (107, 168, 255)
        }
        self.init(red: Double(r) / 255, green: Double(g) / 255, blue: Double(b) / 255)
    }
}
