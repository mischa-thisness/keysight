import Foundation

/// Atomic JSON persistence for KeySight state (SM-2 cards, pins, mastery, overrides, custom shortcuts,
/// mouse misses, settings) + optional sync with Antigravity's shortcut-coach plugin state.
public final class PersistenceStore: @unchecked Sendable {
    public let dataDirectory: URL
    public let stateURL: URL
    public let statusURL: URL
    public let shortcutCoachStateURL: URL
    private let ioLock = NSLock()

    public init() {
        let appSupport = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/KeySight")
        self.dataDirectory = appSupport
        self.stateURL = appSupport.appendingPathComponent("state.json")
        self.statusURL = appSupport.appendingPathComponent("keysight-status.json")
        self.shortcutCoachStateURL = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent(".gemini/antigravity/plugin_data/shortcut-coach/state.json")
    }

    public func load() -> PersistedState {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .iso8601

        if FileManager.default.fileExists(atPath: stateURL.path),
           let data = try? Data(contentsOf: stateURL),
           var loaded = try? decoder.decode(PersistedState.self, from: data) {
            updateDailyStreak(&loaded)
            return loaded
        }

        var fresh = PersistedState()
        importFromShortcutCoachIfPresent(&fresh)
        updateDailyStreak(&fresh)
        return fresh
    }

    public func serializeState(_ state: PersistedState) -> Data? {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        encoder.dateEncodingStrategy = .iso8601
        return try? encoder.encode(state)
    }

    public func save(_ state: PersistedState) {
        guard let data = serializeState(state) else { return }
        saveRawData(data)
    }

    public func saveRawData(_ data: Data) {
        ioLock.lock()
        defer { ioLock.unlock() }
        try? FileManager.default.createDirectory(at: dataDirectory, withIntermediateDirectories: true)
        let tmp = dataDirectory.appendingPathComponent("state.\(UUID().uuidString).tmp")
        do {
            try data.write(to: tmp, options: .atomic)
            _ = try FileManager.default.replaceItemAt(stateURL, withItemAt: tmp)
        } catch {
            try? data.write(to: stateURL, options: .atomic)
            try? FileManager.default.removeItem(at: tmp)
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
