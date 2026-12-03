import CryptoKit
import Foundation

/// Atomic JSON persistence for KeySight state (SM-2 cards, pins, mastery, overrides, custom shortcuts,
/// mouse misses, settings) + optional sync with Antigravity's shortcut-coach plugin state.
public final class PersistenceStore: @unchecked Sendable {
    public let dataDirectory: URL
    public let stateURL: URL
    public let statusURL: URL
    public let shortcutCoachStateURL: URL
    private let ioLock = NSLock()
    private let isDefaultStore: Bool
    /// Save ordering: each snapshot takes the next number when it is serialized, and a write is skipped when a
    /// newer snapshot has already reached disk, so a debounced background save never lands over a newer one.
    private let versionLock = NSLock()
    private var nextStateVersion: UInt64 = 0
    private var lastWrittenStateVersion: UInt64 = 0 // guarded by ioLock

    /// State files that were unreadable and could not be moved aside. Nothing is written over them for
    /// the rest of this run. Shared by every store instance (the controller loads through a second one).
    private final class BlockedPaths: @unchecked Sendable {
        private let lock = NSLock()
        private var paths = Set<String>()
        func insert(_ path: String) { lock.lock(); paths.insert(path); lock.unlock() }
        func remove(_ path: String) { lock.lock(); paths.remove(path); lock.unlock() }
        func contains(_ path: String) -> Bool { lock.lock(); defer { lock.unlock() }; return paths.contains(path) }
    }
    private static let saveBlocked = BlockedPaths()

    /// True when the unreadable state file could not be preserved under another name.
    public var isSaveBlocked: Bool { Self.saveBlocked.contains(stateURL.path) }

    /// - Parameter dataDirectory: alternative folder (fixtures and tests). The default is
    ///   `~/Library/Application Support/KeySight`.
    public init(dataDirectory: URL? = nil) {
        let appSupport = dataDirectory ?? FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/KeySight")
        self.isDefaultStore = dataDirectory == nil
        self.dataDirectory = appSupport
        self.stateURL = appSupport.appendingPathComponent("state.json")
        self.statusURL = appSupport.appendingPathComponent("keysight-status.json")
        self.shortcutCoachStateURL = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent(".gemini/antigravity/plugin_data/shortcut-coach/state.json")
    }

    public func load() -> PersistedState {
        loadWithNotice().state
    }

    /// Loads state.json. `notice` is non-nil when the saved state could not be used as-is; it says what
    /// happened and where the original file was kept. An unreadable file is never overwritten.
    public func loadWithNotice() -> (state: PersistedState, notice: String?) {
        let fm = FileManager.default
        Self.saveBlocked.remove(stateURL.path)
        guard fm.fileExists(atPath: stateURL.path) else {
            return (freshState(), nil)
        }

        let data: Data
        do {
            data = try Data(contentsOf: stateURL)
        } catch {
            // The file exists but cannot be read right now. It may be intact, so it is neither moved
            // nor overwritten.
            Self.saveBlocked.insert(stateURL.path)
            let notice = "Your saved KeySight progress could not be read (\(error.localizedDescription)). Starting with defaults; nothing will be saved this session so the file stays untouched: \(stateURL.path)"
            NSLog("KeySight: %@", notice)
            return (freshState(), notice)
        }

        do {
            var loaded = try Self.decodeState(data)
            var notice: String? = nil
            if loaded.schemaVersion > PersistedState.currentSchemaVersion {
                notice = keepCopyOfNewerState(foundVersion: loaded.schemaVersion)
            }
            Self.migrate(&loaded)
            Self.applyUsageRetention(&loaded)
            updateDailyStreak(&loaded)
            return (loaded, notice)
        } catch {
            // Unreadable content: keep the original under another name instead of overwriting it on the next save.
            let notice: String
            if let kept = moveAside(label: "corrupt") {
                notice = "Your saved KeySight progress could not be read and was kept as \(kept.lastPathComponent) in \(dataDirectory.path). Starting with defaults."
            } else {
                Self.saveBlocked.insert(stateURL.path)
                notice = "Your saved KeySight progress could not be read and could not be moved aside. Starting with defaults; nothing will be saved this session so the file stays untouched: \(stateURL.path)"
            }
            NSLog("KeySight: state file unreadable (%@). %@", String(describing: error), notice)
            return (freshState(), notice)
        }
    }

    /// Decodes state.json contents. Throws when the data is not a usable state object.
    public static func decodeState(_ data: Data) throws -> PersistedState {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .iso8601
        return try decoder.decode(PersistedState.self, from: data)
    }

    /// Passive usage data (live-use and mouse-miss counters and their timestamps) is kept this many days.
    public static let usageRetentionDays = 90

    /// Card ID for a mouse-coach miss on a control that matches no known shortcut. The clicked title is stored
    /// only as a short SHA-256 digest, so state.json and the agent API never hold the menu titles the user clicked.
    public static func missedCardID(appID: String, title: String) -> String {
        let digest = SHA256.hash(data: Data(title.lowercased().utf8))
        let hex = digest.prefix(8).map { String(format: "%02x", $0) }.joined()
        return "missed.\(appID).sha256-\(hex)"
    }

    /// True for a `missed.*` ID in the digest form above (older versions stored the clicked title itself).
    public static func isHashedMissedID(_ id: String) -> Bool {
        guard id.hasPrefix("missed."), let range = id.range(of: ".sha256-", options: .backwards) else { return false }
        let hex = id[range.upperBound...]
        return hex.count == 16 && hex.allSatisfy { $0.isHexDigit && !$0.isUppercase }
    }

    /// Expires passive usage tracking: live-use counts last used more than `days` ago and mouse-miss counts last
    /// seen that long ago are cleared, mouse-coach `missed.*` cards with nothing left are removed, and `missed.*`
    /// cards from older versions that still carry a clicked title are dropped. Drill progress (SM-2 schedule,
    /// totals, reaction times), mastery and pins are kept. A miss count from an older version without a timestamp
    /// starts its clock now. Returns the number of cards changed or removed.
    @discardableResult
    public static func applyUsageRetention(_ state: inout PersistedState, now: Date = Date(),
                                           days: Int = PersistenceStore.usageRetentionDays) -> Int {
        guard days > 0 else { return 0 }
        let cutoff = now.addingTimeInterval(-Double(days) * 86_400)
        var changed = 0
        for (id, original) in state.cards {
            var card = original
            if id.hasPrefix("missed.") && !isHashedMissedID(id) {
                state.cards.removeValue(forKey: id)
                changed += 1
                continue
            }
            if let used = card.lastUsedDate, used < cutoff {
                card.realWorldUses = 0
                card.lastUsedDate = nil
            }
            if card.mouseMisses > 0 {
                if let missed = card.lastMissDate {
                    if missed < cutoff {
                        card.mouseMisses = 0
                        card.lastMissDate = nil
                    }
                } else {
                    card.lastMissDate = now
                }
            }
            if id.hasPrefix("missed.") && card.realWorldUses == 0 && card.mouseMisses == 0
                && card.totalCorrect == 0 && card.totalWrong == 0 {
                state.cards.removeValue(forKey: id)
                changed += 1
            } else if card != original {
                state.cards[id] = card
                changed += 1
            }
        }
        return changed
    }

    /// Upgrades a decoded state to `PersistedState.currentSchemaVersion`, one version at a time.
    public static func migrate(_ state: inout PersistedState) {
        // Version 1 is the first versioned layout; a missing or invalid version means version 1.
        if state.schemaVersion < 1 { state.schemaVersion = 1 }
        if state.schemaVersion == 1 {
            // Live keybindings.json items had positional ids; the controller moves their entries to the stable
            // ids once it has parsed the files (`LiveKeybindingIDs.remapLegacyIDs`).
            state.pendingLiveIDMigration = true
            state.schemaVersion = 2
        }
        // Future layouts: if state.schemaVersion == 2 { ...convert...; state.schemaVersion = 3 }
        state.schemaVersion = PersistedState.currentSchemaVersion
    }

    private func freshState() -> PersistedState {
        var fresh = PersistedState()
        if isDefaultStore { importFromShortcutCoachIfPresent(&fresh) }
        updateDailyStreak(&fresh)
        return fresh
    }

    private static func fileStamp() -> String {
        let fmt = DateFormatter()
        fmt.locale = Locale(identifier: "en_US_POSIX")
        fmt.dateFormat = "yyyyMMdd-HHmmss"
        return fmt.string(from: Date())
    }

    /// Renames state.json to `state.<label>-<timestamp>.json` beside it (copy as a fallback).
    /// Returns the new location, or nil when the file could not be preserved under another name.
    private func moveAside(label: String) -> URL? {
        let fm = FileManager.default
        let target = dataDirectory.appendingPathComponent("state.\(label)-\(Self.fileStamp()).json")
        try? fm.removeItem(at: target)
        if (try? fm.moveItem(at: stateURL, to: target)) != nil { return target }
        if (try? fm.copyItem(at: stateURL, to: target)) != nil { return target }
        return nil
    }

    /// A newer KeySight wrote this file. This build saves only the fields it knows, so the original is copied first.
    private func keepCopyOfNewerState(foundVersion: Int) -> String? {
        let fm = FileManager.default
        let copy = dataDirectory.appendingPathComponent("state.from-v\(foundVersion)-\(Self.fileStamp()).json")
        try? fm.removeItem(at: copy)
        guard (try? fm.copyItem(at: stateURL, to: copy)) != nil else {
            NSLog("KeySight: could not copy newer-version state file")
            return nil
        }
        let notice = "Your saved KeySight progress was written by a newer version (layout \(foundVersion)). A copy was kept as \(copy.lastPathComponent) in \(dataDirectory.path)."
        NSLog("KeySight: %@", notice)
        return notice
    }

    public func serializeState(_ state: PersistedState) -> Data? {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        encoder.dateEncodingStrategy = .iso8601
        return try? encoder.encode(state)
    }

    public func save(_ state: PersistedState) {
        guard let data = serializeState(state) else { return }
        saveRawData(data, version: reserveStateVersion())
    }

    /// The order number for a snapshot serialized now. Take it on the thread that serialized the state,
    /// before handing the data to another queue.
    public func reserveStateVersion() -> UInt64 {
        versionLock.lock()
        defer { versionLock.unlock() }
        nextStateVersion += 1
        return nextStateVersion
    }

    /// Writes serialized state. With a `version` (from `reserveStateVersion`), the write is skipped when a newer
    /// snapshot was already written. Returns true when the data reached disk.
    @discardableResult
    public func saveRawData(_ data: Data, version: UInt64? = nil) -> Bool {
        if isSaveBlocked { return false }
        ioLock.lock()
        defer { ioLock.unlock() }
        if let version {
            if version <= lastWrittenStateVersion { return false }
            lastWrittenStateVersion = version
        }
        try? FileManager.default.createDirectory(at: dataDirectory, withIntermediateDirectories: true)
        let tmp = dataDirectory.appendingPathComponent("state.\(UUID().uuidString).tmp")
        do {
            try data.write(to: tmp, options: .atomic)
            _ = try FileManager.default.replaceItemAt(stateURL, withItemAt: tmp)
            return true
        } catch {
            try? FileManager.default.removeItem(at: tmp)
            return (try? data.write(to: stateURL, options: .atomic)) != nil
        }
    }

    public func writeStatusSnapshot(_ payload: [String: Any]) {
        ioLock.lock()
        defer { ioLock.unlock() }
        try? FileManager.default.createDirectory(at: dataDirectory, withIntermediateDirectories: true)
        guard let data = try? JSONSerialization.data(withJSONObject: payload, options: [.prettyPrinted, .sortedKeys]) else { return }
        let tmp = dataDirectory.appendingPathComponent("status.\(UUID().uuidString).tmp")
        do {
            try data.write(to: tmp, options: .atomic)
            _ = try FileManager.default.replaceItemAt(statusURL, withItemAt: tmp)
        } catch {
            try? data.write(to: statusURL, options: .atomic)
            try? FileManager.default.removeItem(at: tmp)
        }
    }

    private func updateDailyStreak(_ state: inout PersistedState) {
        let fmt = DateFormatter()
        fmt.dateFormat = "yyyy-MM-dd"
        let today = fmt.string(from: Date())
        if state.lastActiveDay.isEmpty {
            state.lastActiveDay = today
            state.dailyStreakDays = 1
        } else if state.lastActiveDay != today {
            if let prev = fmt.date(from: state.lastActiveDay),
               let yesterday = Calendar.current.date(byAdding: .day, value: -1, to: Date()),
               Calendar.current.isDate(prev, inSameDayAs: yesterday) {
                state.dailyStreakDays += 1
            } else {
                state.dailyStreakDays = 1
            }
            state.lastActiveDay = today
        }
    }

    private func importFromShortcutCoachIfPresent(_ state: inout PersistedState) {
        guard let data = try? Data(contentsOf: shortcutCoachStateURL),
              let raw = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return }

        // Map shortcut-coach IDs to KeySight IDs where matching
        let idMap: [String: String] = [
            "app.search_conversations": "agy.search_conversations",
            "app.toggle_side_panel": "agy.toggle_side_panel",
            "app.toggle_overview": "agy.toggle_overview",
            "app.focus_or_quote": "agy.focus_or_quote",
            "app.prev_next_conversation": "agy.prev_next_conversation"
        ]
        if let mastered = raw["mastered"] as? [String] {
            for m in mastered {
                let mapped = idMap[m] ?? m
                if !state.masteredIDs.contains(mapped) {
                    state.masteredIDs.append(mapped)
                }
            }
        }
    }
}
