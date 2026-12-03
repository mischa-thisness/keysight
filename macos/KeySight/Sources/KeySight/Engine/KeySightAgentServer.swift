import AppKit
import CryptoKit
import Darwin
import Foundation

// MARK: - Shared Cross-OS Configuration Store (~/.config/keysight/)

public enum KeySightSharedConfig {
    public static let defaultPort: UInt16 = 18430
    private static let fileLock = NSLock()

    /// Set only by the built-in --self-test, before anything is read, so it never reads or writes the user's
    /// ~/.config/keysight. Not an environment variable on purpose: nothing outside this process can set it.
    static var configDirOverride: URL?

    public static var configDir: URL {
        if let redirected = configDirOverride { return redirected }
        if let envDir = ProcessInfo.processInfo.environment["KEYSIGHT_CONFIG_DIR"],
           !envDir.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            return URL(fileURLWithPath: (envDir as NSString).expandingTildeInPath, isDirectory: true)
        }
        return FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent(".config/keysight", isDirectory: true)
    }

    public static var configURL: URL { configDir.appendingPathComponent("config.json") }
    public static var customShortcutsURL: URL { configDir.appendingPathComponent("custom_shortcuts.json") }
    public static var trainerStatsURL: URL { configDir.appendingPathComponent("trainer_stats.json") }
    public static var keychronProfilesURL: URL { configDir.appendingPathComponent("keychron_profiles.json") }
    public static var keychronBackupsDir: URL { configDir.appendingPathComponent("keychron-backups", isDirectory: true) }

    /// Per-install local API token file (mode 0600). Shared with the Python and Windows servers.
    public static let localTokenFileName = "agent_token"
    public static let localTokenMinLength = 32
    public static var localTokenURL: URL { configDir.appendingPathComponent(localTokenFileName) }

    /// Every config.json key with its default (spec/config.schema.json, shared with the Python and Windows servers).
    public static func defaultConfig() -> [String: Any] {
        KeySightSpec.defaultConfig()
    }

    /// Key `loadConfig()` adds (never written to disk) when config.json exists but cannot be used; its value says why.
    public static let configErrorKey = "config_error"
    /// Guardrails that fail closed, instead of falling back to their defaults, when config.json cannot be parsed.
    private static let failClosedKeys = ["agent_mcp_enabled", "agent_allow_hardware_flash", "agent_allow_remote"]
    /// Last config.json error reported to the log (guarded by fileLock).
    private static var lastConfigError: String?

    /// (contents, nil) for a usable config.json, (nil, nil) when there is none, and (nil, reason) when it exists
    /// but cannot be read or does not hold a JSON object. Call with fileLock held.
    private static func readConfigFile() -> (config: [String: Any]?, error: String?) {
        let url = configURL
        guard FileManager.default.fileExists(atPath: url.path) else { return (nil, nil) }
        let data: Data
        do {
            data = try Data(contentsOf: url)
        } catch {
            if !FileManager.default.fileExists(atPath: url.path) { return (nil, nil) }
            return (nil, "config.json cannot be read: \(error.localizedDescription)")
        }
        let parsed: Any
        do {
            parsed = try JSONSerialization.jsonObject(with: data)
        } catch {
            return (nil, "config.json is not valid JSON: \(error.localizedDescription)")
        }
        guard let obj = parsed as? [String: Any] else { return (nil, "config.json must contain a JSON object") }
        return (obj, nil)
    }

    /// Defaults merged with config.json. If config.json exists but cannot be used, the agent_* guardrails fail
    /// closed (API off, no flashing, no remote access) and `configErrorKey` says why.
    public static func loadConfig() -> [String: Any] {
        var merged = defaultConfig()
        fileLock.lock()
        defer { fileLock.unlock() }
        let (existing, error) = readConfigFile()
        if let error {
            for key in failClosedKeys { merged[key] = false }
            merged[configErrorKey] = error
            if error != lastConfigError {
                lastConfigError = error
                NSLog("KeySight: %@. The agent API stays off and config.json will not be overwritten until it is fixed.", error)
            }
            return merged
        }
        lastConfigError = nil
        for (k, v) in existing ?? [:] where k != configErrorKey { merged[k] = v }
        return merged
    }

    /// The reason config.json cannot be used, or nil when it is fine (or absent).
    public static func configError(_ cfg: [String: Any]) -> String? {
        cfg[configErrorKey] as? String
    }

    /// Writes config.json. Returns false, and leaves the file alone, when the write fails or when config.json
    /// exists but cannot be parsed, so the user's hand-written settings are never replaced.
    @discardableResult
    public static func saveConfig(_ cfg: [String: Any]) -> Bool {
        fileLock.lock()
        defer { fileLock.unlock() }
        if readConfigFile().error != nil { return false }
        var out = cfg
        out.removeValue(forKey: configErrorKey)
        return writeJSONObjectLocked(out, to: configURL)
    }

    /// Atomic JSON write (unique temp file, then replace). Returns false when the write failed.
    @discardableResult
    public static func saveJSONObject(_ obj: Any, to url: URL) -> Bool {
        fileLock.lock()
        defer { fileLock.unlock() }
        return writeJSONObjectLocked(obj, to: url)
    }

    /// Creates `dir` owner-only (0700), and tightens it when an older version left it readable by others.
    public static func ensurePrivateDirectory(_ dir: URL) {
        let fm = FileManager.default
        try? fm.createDirectory(at: dir, withIntermediateDirectories: true, attributes: [.posixPermissions: NSNumber(value: 0o700)])
        if let perms = (try? fm.attributesOfItem(atPath: dir.path))?[.posixPermissions] as? NSNumber, perms.intValue & 0o077 != 0 {
            try? fm.setAttributes([.posixPermissions: NSNumber(value: perms.intValue & 0o700)], ofItemAtPath: dir.path)
        }
    }

    /// Atomic JSON write into an owner-only folder; the file ends up 0600. Call with fileLock held.
    @discardableResult
    private static func writeJSONObjectLocked(_ obj: Any, to url: URL) -> Bool {
        ensurePrivateDirectory(url.deletingLastPathComponent())
        guard let data = try? JSONSerialization.data(withJSONObject: obj, options: [.prettyPrinted, .sortedKeys]) else { return false }
        var out = data
        out.append(0x0A)
        let fm = FileManager.default
        let ownerOnly: [FileAttributeKey: Any] = [.posixPermissions: NSNumber(value: 0o600)]
        let tmp = url.deletingLastPathComponent().appendingPathComponent("\(url.lastPathComponent).\(UUID().uuidString).tmp")
        do {
            try out.write(to: tmp, options: .atomic)
            try? fm.setAttributes(ownerOnly, ofItemAtPath: tmp.path)
            _ = try fm.replaceItemAt(url, withItemAt: tmp)
            // replaceItemAt keeps the old file's permissions, so tighten the result as well.
            try? fm.setAttributes(ownerOnly, ofItemAtPath: url.path)
            return true
        } catch {
            try? fm.removeItem(at: tmp)
            do {
                try out.write(to: url, options: .atomic)
                try? fm.setAttributes(ownerOnly, ofItemAtPath: url.path)
                return true
            } catch {
                return false
            }
        }
    }

    public static func resolvePort(cfg: [String: Any]? = nil) -> UInt16 {
        if let envPort = ProcessInfo.processInfo.environment["KEYSIGHT_MCP_PORT"],
           let p = UInt16(envPort.trimmingCharacters(in: .whitespacesAndNewlines)), p >= 1024 {
            return p
        }
        let c = cfg ?? loadConfig()
        if let p = c["agent_mcp_port"] as? Int, p >= 1024, p <= 65535 {
            return UInt16(p)
        }
        return defaultPort
    }

    public static func resolveEffectiveToken(cfg: [String: Any]? = nil) -> String {
        if let envTok = ProcessInfo.processInfo.environment["KEYSIGHT_MCP_TOKEN"]?.trimmingCharacters(in: .whitespacesAndNewlines),
           !envTok.isEmpty {
            return envTok
        }
        let c = cfg ?? loadConfig()
        return (c["agent_remote_token"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
    }

    /// The user-configured `agent_remote_token` only (no environment override); "" when unset.
    public static func configuredRemoteToken(cfg: [String: Any]? = nil) -> String {
        let c = cfg ?? loadConfig()
        return (c["agent_remote_token"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
    }

    public static func isWellFormedLocalToken(_ tok: String) -> Bool {
        let bytes = Array(tok.utf8)
        guard bytes.count >= localTokenMinLength else { return false }
        return bytes.allSatisfy { ($0 >= 48 && $0 <= 57) || ($0 >= 65 && $0 <= 90) || ($0 >= 97 && $0 <= 122) }
    }

    /// Returns the per-install random token every loopback request must present, creating it on first
    /// use (32 random bytes, hex) in an owner-only (0600) file. Returns "" only when the file can be
    /// neither read nor created.
    public static func loadOrCreateLocalToken() -> String {
        fileLock.lock()
        defer { fileLock.unlock() }
        let url = localTokenURL
        let path = url.path
        for attempt in 0..<4 {
            if let data = try? Data(contentsOf: url) {
                let tok = (String(data: data, encoding: .utf8) ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
                if isWellFormedLocalToken(tok) {
                    if let perms = (try? FileManager.default.attributesOfItem(atPath: path))?[.posixPermissions] as? NSNumber,
                       perms.intValue & 0o077 != 0 {
                        try? FileManager.default.setAttributes([.posixPermissions: NSNumber(value: 0o600)], ofItemAtPath: path)
                    }
                    return tok
                }
                if attempt < 2 {
                    Thread.sleep(forTimeInterval: 0.05) // possibly mid-write by another process: look again
                    continue
                }
                try? FileManager.default.removeItem(at: url) // empty or corrupt: regenerate
            }
            ensurePrivateDirectory(configDir)
            let fd = Darwin.open(path, O_WRONLY | O_CREAT | O_EXCL, 0o600)
            if fd < 0 {
                if errno == EEXIST { continue } // another KeySight process just created it
                return ""
            }
            var rng = SystemRandomNumberGenerator()
            let fresh = (0..<32).map { _ in String(format: "%02x", UInt8.random(in: 0...255, using: &rng)) }.joined()
            let line = Array((fresh + "\n").utf8)
            let written = line.withUnsafeBytes { Darwin.write(fd, $0.baseAddress, $0.count) }
            Darwin.close(fd)
            guard written == line.count else {
                Darwin.unlink(path)
                return ""
            }
            return fresh
        }
        return ""
    }

    /// The only config keys `keysight_config(action: "set")` may change: the keys of spec/config.schema.json not
    /// marked readOnly. The `agent_*` keys that guard the agent API itself (kill switch, port, remote access,
    /// tokens, hardware-flash opt-in) are readOnly: only the user can change them, by editing config.json by hand.
    private static var agentWritableConfigKeys: Set<String> { KeySightSpec.agentWritableConfigKeys }

    public static func isAgentWritableConfigKey(_ key: String) -> Bool {
        let k = key.lowercased()
        return !k.hasPrefix("agent_") && agentWritableConfigKeys.contains(k)
    }

    /// The value of a JSON boolean, or nil for anything else (the string "false", a number, null, a missing key).
    /// JSONSerialization returns numbers and booleans as NSNumber and `as? Bool` accepts 0 and 1, so only a
    /// CFBoolean (or a native Bool) counts. Guardrails are on only for a literal true.
    public static func strictBool(_ value: Any?) -> Bool? {
        guard let value else { return nil }
        if let n = value as? NSNumber {
            return CFGetTypeID(n) == CFBooleanGetTypeID() ? n.boolValue : nil
        }
        return value as? Bool
    }

    /// Checks a `keysight_config(action: "set")` value against spec/config.schema.json and returns the value to
    /// store, or nil when it does not fit. Booleans must be JSON booleans and strings JSON strings (enum values
    /// match case-insensitively and are stored in their spec spelling); numbers must be finite JSON numbers
    /// (integers whole numbers) and are clamped to the schema's minimum/maximum.
    public static func validatedConfigValue(key: String, value: Any) -> Any? {
        guard let prop = KeySightSpec.configProperties[key] else { return nil }
        let type = prop["type"] as? String ?? ""
        switch type {
        case "boolean":
            return strictBool(value)
        case "string":
            guard let s = value as? String else { return nil }
            guard let options = prop["enum"] as? [String] else { return s }
            let wanted = s.trimmingCharacters(in: .whitespaces).lowercased()
            return options.first { $0.lowercased() == wanted }
        case "number", "integer":
            guard let n = value as? NSNumber, CFGetTypeID(n) != CFBooleanGetTypeID() else { return nil }
            var d = n.doubleValue
            guard d.isFinite else { return nil }
            if type == "integer" && (d.rounded(.towardZero) != d || abs(d) > 1e15) { return nil }
            if let lo = (prop["minimum"] as? NSNumber)?.doubleValue { d = max(lo, d) }
            if let hi = (prop["maximum"] as? NSNumber)?.doubleValue { d = min(hi, d) }
            return type == "integer" ? Int(d) : d
        default:
            return value
        }
    }

    public static func isMcpEnabled(cfg: [String: Any]? = nil) -> Bool {
        let c = cfg ?? loadConfig()
        // Fail closed: anything but a literal true (e.g. the string "false") turns the agent API off.
        return strictBool(c["agent_mcp_enabled"]) == true
    }

    public static func isHardwareFlashAllowed(cfg: [String: Any]? = nil) -> Bool {
        let c = cfg ?? loadConfig()
        return strictBool(c["agent_allow_hardware_flash"]) == true
    }

    /// Minimum length of a token that may authorize a non-loopback caller (`agent_remote_token` or `KEYSIGHT_MCP_TOKEN`).
    public static let remoteTokenMinLength = 32

    /// True when config.json opts in to remote access with a strong enough token. KeySight.app itself always
    /// listens on 127.0.0.1 only; this decides whether mcp/keysight_mcp.py --http may bind another interface.
    public static func isRemoteAllowed(cfg: [String: Any]? = nil) -> Bool {
        let c = cfg ?? loadConfig()
        return strictBool(c["agent_allow_remote"]) == true && resolveEffectiveToken(cfg: c).count >= remoteTokenMinLength
    }

    public static func redactConfig(_ cfg: [String: Any]) -> [String: Any] {
        var copy = cfg
        // Any non-empty value is treated as a secret, whatever its JSON type.
        if let tok = copy["agent_remote_token"], !(tok is NSNull), (tok as? String)?.isEmpty != true {
            copy["agent_remote_token"] = "***REDACTED***"
        }
        if let envTok = ProcessInfo.processInfo.environment["KEYSIGHT_MCP_TOKEN"], !envTok.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            copy["env_token_override"] = "***REDACTED***"
        }
        copy["config_dir"] = configDir.path
        copy["config_path"] = configURL.path
        return copy
    }

    /// Most deleted ids custom_shortcuts.json remembers in `deleted_ids` (the oldest are dropped first).
    public static let maxCustomShortcutTombstones = 500

    /// The raw entries and `deleted_ids` of custom_shortcuts.json; `readable` is false when the file is missing
    /// or does not hold a shortcut list. Call with fileLock held.
    private static func readCustomShortcutsFileLocked() -> (entries: [[String: Any]], deleted: [String], readable: Bool) {
        guard let data = try? Data(contentsOf: customShortcutsURL),
              let obj = try? JSONSerialization.jsonObject(with: data) else { return ([], [], false) }
        if let a = obj as? [[String: Any]] { return (a, [], true) }
        if let d = obj as? [String: Any], let a = d["shortcuts"] as? [[String: Any]] {
            return (a, (d["deleted_ids"] as? [String]) ?? [], true)
        }
        return ([], [], false)
    }

    /// True when custom_shortcuts.json exists and holds a shortcut list (possibly an empty one).
    public static func customShortcutsFileIsReadable() -> Bool {
        fileLock.lock()
        defer { fileLock.unlock() }
        return readCustomShortcutsFileLocked().readable
    }

    /// Lower-cased ids deleted from custom_shortcuts.json. A stale copy (state.json, another app) must not
    /// bring these back.
    public static func loadCustomShortcutTombstones() -> Set<String> {
        fileLock.lock()
        defer { fileLock.unlock() }
        return Set(readCustomShortcutsFileLocked().deleted.map { $0.lowercased() })
    }

    public static func loadCustomShortcuts() -> [ShortcutItem] {
        fileLock.lock()
        let arr = readCustomShortcutsFileLocked().entries
        fileLock.unlock()

        return arr.compactMap { dict in
            guard let title = dict["title"] as? String, !title.isEmpty else { return nil }
            let id = (dict["id"] as? String) ?? "custom.\(UUID().uuidString.prefix(8))"
            let appID = (dict["app_id"] as? String) ?? "layer.custom"
            let appName = (dict["app_name"] as? String) ?? appID
            let category = (dict["category"] as? String) ?? "Custom"
            let desc = (dict["description"] as? String) ?? "Custom user shortcut."
            let isGlobal = (dict["is_global"] as? Bool) ?? false
            let tokens: [String]
            if let tArr = dict["tokens"] as? [String], !tArr.isEmpty {
                tokens = tArr
            } else if let keysStr = dict["keys"] as? String, !keysStr.isEmpty {
                tokens = KeySightAgentServer.parseChordString(keysStr)
            } else {
                return nil
            }
            let kws = (dict["keywords"] as? [String]) ?? [title.lowercased(), appName.lowercased(), "custom"]
            return ShortcutItem(
                id: id, appID: appID, appName: appName, category: category,
                title: title, description: desc, tokens: tokens,
                source: .custom, essential: false, isGlobal: isGlobal,
                keywords: kws, isCustom: true
            )
        }
    }

    private static func customShortcutEntry(_ it: ShortcutItem, iso: String) -> [String: Any] {
        [
            "id": it.id,
            "app_id": it.appID,
            "app_name": it.appName,
            "category": it.category,
            "title": it.title,
            "description": it.description,
            "tokens": it.tokens,
            "key_string": it.keyString,
            "is_global": it.isGlobal,
            "keywords": it.keywords,
            "updated_utc": iso
        ]
    }

    /// Writes custom_shortcuts.json. `deleted` becomes `deleted_ids`, minus any id that is live again. Call with fileLock held.
    @discardableResult
    private static func writeCustomShortcutsLocked(_ entries: [[String: Any]], deleted: [String], iso: String) -> Bool {
        let live = Set(entries.compactMap { ($0["id"] as? String)?.lowercased() })
        var seen = Set<String>()
        var tombstones: [String] = []
        for id in deleted.map({ $0.lowercased() }) where !live.contains(id) && seen.insert(id).inserted {
            tombstones.append(id)
        }
        if tombstones.count > maxCustomShortcutTombstones { tombstones = Array(tombstones.suffix(maxCustomShortcutTombstones)) }
        return writeJSONObjectLocked(["schema_version": 1, "updated_utc": iso, "shortcuts": entries, "deleted_ids": tombstones], to: customShortcutsURL)
    }

    /// Replaces the whole list. Existing `deleted_ids` are kept and `deletedIDs` are added to them.
    @discardableResult
    public static func saveCustomShortcuts(_ items: [ShortcutItem], deletedIDs: [String] = []) -> Bool {
        let iso = ISO8601DateFormatter().string(from: Date())
        fileLock.lock()
        defer { fileLock.unlock() }
        let old = readCustomShortcutsFileLocked()
        return writeCustomShortcutsLocked(items.map { customShortcutEntry($0, iso: iso) }, deleted: old.deleted + deletedIDs, iso: iso)
    }

    /// Adds or replaces one entry (by id, case-insensitive) and leaves the other entries on disk as they are.
    /// Without a file, `allItems` (the app's whole list) is written; a file that cannot be parsed is left alone.
    @discardableResult
    public static func upsertSharedCustomShortcut(_ item: ShortcutItem, allItems: [ShortcutItem]) -> Bool {
        let iso = ISO8601DateFormatter().string(from: Date())
        fileLock.lock()
        defer { fileLock.unlock() }
        let old = readCustomShortcutsFileLocked()
        if !old.readable {
            if FileManager.default.fileExists(atPath: customShortcutsURL.path) { return false }
            return writeCustomShortcutsLocked(allItems.map { customShortcutEntry($0, iso: iso) }, deleted: [], iso: iso)
        }
        var entries = old.entries
        let entry = customShortcutEntry(item, iso: iso)
        if let i = entries.firstIndex(where: { ($0["id"] as? String)?.caseInsensitiveCompare(item.id) == .orderedSame }) {
            entries[i] = entry
        } else {
            entries.append(entry)
        }
        return writeCustomShortcutsLocked(entries, deleted: old.deleted, iso: iso)
    }

    /// Removes one entry and records its id in `deleted_ids`, so no stale copy re-adds it. Without a file,
    /// `allItems` (the app's whole list, already without `id`) is written; a file that cannot be parsed is left alone.
    @discardableResult
    public static func deleteSharedCustomShortcut(_ id: String, allItems: [ShortcutItem]) -> Bool {
        let iso = ISO8601DateFormatter().string(from: Date())
        fileLock.lock()
        defer { fileLock.unlock() }
        let old = readCustomShortcutsFileLocked()
        if !old.readable {
            if FileManager.default.fileExists(atPath: customShortcutsURL.path) { return false }
            return writeCustomShortcutsLocked(allItems.map { customShortcutEntry($0, iso: iso) }, deleted: [id], iso: iso)
        }
        let entries = old.entries.filter { ($0["id"] as? String)?.caseInsensitiveCompare(id) != .orderedSame }
        return writeCustomShortcutsLocked(entries, deleted: old.deleted + [id], iso: iso)
    }

    @discardableResult
    public static func saveTrainerStats(from state: PersistedState, sessionRight: Int, sessionTotal: Int, sessionStreak: Int) -> Bool {
        let isoFmt = ISO8601DateFormatter()
        var cardsDict: [String: Any] = [:]
        for (id, card) in state.cards {
            cardsDict[id] = [
                "repetitions": card.repetitions,
                "interval_days": card.intervalDays,
                "ease_factor": (card.easeFactor * 1000).rounded() / 1000,
                "next_review_utc": isoFmt.string(from: card.nextReviewDate),
                "streak": card.streak,
                "total_correct": card.totalCorrect,
                "total_wrong": card.totalWrong,
                "real_world_uses": card.realWorldUses,
                "mouse_misses": card.mouseMisses,
                "mastery_score": (card.masteryScore * 1000).rounded() / 1000
            ]
        }
        let payload: [String: Any] = [
            "cards": cardsDict,
            "mastered_ids": state.masteredIDs,
            "pinned_ids": state.pinnedIDs,
            "total_shortcuts_used_live": state.totalShortcutsUsedLive,
            "total_mouse_misses_caught": state.totalMouseMissesCaught,
            "daily_streak_days": state.dailyStreakDays,
            "last_active_day": state.lastActiveDay,
            "session_right": sessionRight,
            "session_total": sessionTotal,
            "session_streak": sessionStreak,
            "updated_utc": isoFmt.string(from: Date())
        ]
        return saveJSONObject(payload, to: trainerStatsURL)
    }

    public static func loadKeychronProfiles() -> [String: Any] {
        fileLock.lock()
        let rawData = try? Data(contentsOf: keychronProfilesURL)
        fileLock.unlock()
        if let data = rawData, let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any] {
            return obj
        }
        let layerNames = ["L0: Mac Base", "L1: Mac Fn", "L2: Win Base", "L3: Win Fn", "L4: Custom 1", "L5: Custom 2", "L6: Custom 3", "L7: Custom 4"]
        let layers: [[String: Any]] = layerNames.enumerated().map { idx, name in
            ["index": idx, "name": name, "bindings": [String: String](), "encoder_cw": "0x00A9", "encoder_ccw": "0x00AA"]
        }
        return [
            "product_name": "Keychron Q12 HE",
            "vendor_id": 0x3434,
            "product_id": 0x0BC0,
            "via_protocol_version": 12,
            "layer_count": 8,
            "layers": layers,
            "macros": [String](),
            "updated_utc": ISO8601DateFormatter().string(from: Date())
        ]
    }
}

// MARK: - Embedded Streamable HTTP MCP + REST API v1 + OpenAPI 3.1 + SSE Server (:18430)

public final class KeySightAgentServer: @unchecked Sendable {
    public static let serverVersion = KeySightSpec.serverVersion
    public static let supportedProtocols: Set<String> = KeySightSpec.protocolVersions

    private weak var controller: KeySightController?
    private let sessionId = "keysightmac-" + UUID().uuidString.prefix(12).lowercased()
    private let stateLock = NSLock()
    private var listenFD: Int32 = -1
    private var running = false
    private let sseLock = NSLock()
    /// How long the on-screen flash confirmation waits before it denies on its own.
    public static let flashConfirmTimeout: TimeInterval = 30
    private let flashConfirmLock = NSLock()
    /// How long an agent request waits for an approved EEPROM write (pre-write backup read, write, readback and
    /// full re-read) before it answers with flash_pending instead of a result.
    static let hardwareFlashWaitSeconds: TimeInterval = 20
    private var sseClients: [SSEClient] = []
    /// SSE streams that passed the cap but are still sending their first frame (guarded by sseLock).
    private var sseReserved = 0
    private let connectionSlots = DispatchSemaphore(value: KeySightAgentServer.maxConnections)
    public private(set) var port: UInt16

    public init(controller: KeySightController) {
        self.controller = controller
        self.port = KeySightSharedConfig.resolvePort()
        syncSharedCustomShortcutsOnStartup()
    }

    /// Brings state.json and custom_shortcuts.json into agreement at launch: ids deleted elsewhere (`deleted_ids`)
    /// leave state.json, entries only in the file are added, and the merged list is written back so entries that
    /// only state.json had (from builds that did not write the file on UI edits) are kept. While the app runs,
    /// every UI and agent change writes the file, and keysight_reload takes the file as it is.
    private func syncSharedCustomShortcutsOnStartup() {
        let shared = KeySightSharedConfig.loadCustomShortcuts()
        let tombstones = KeySightSharedConfig.loadCustomShortcutTombstones()
        // A file that exists but cannot be parsed is left for the user to fix, never overwritten here.
        let fileReadable = KeySightSharedConfig.customShortcutsFileIsReadable()
        let fileMissing = !FileManager.default.fileExists(atPath: KeySightSharedConfig.customShortcutsURL.path)
        runOnMain { ctrl in
            let before = ctrl.state.customShortcuts.count
            ctrl.state.customShortcuts.removeAll { tombstones.contains($0.id.lowercased()) }
            var changed = ctrl.state.customShortcuts.count != before
            let existing = Set(ctrl.state.customShortcuts.map { $0.id.lowercased() })
            for sc in shared where !existing.contains(sc.id.lowercased()) {
                ctrl.state.customShortcuts.append(sc)
                changed = true
            }
            if changed {
                ctrl.rebuildCatalog()
                ctrl.saveState()
            }
            let stateIDs = Set(ctrl.state.customShortcuts.map { $0.id.lowercased() })
            let fileIDs = Set(shared.map { $0.id.lowercased() })
            if stateIDs != fileIDs && (fileReadable || fileMissing) {
                // For ids the file already has, its entry is written back, not the state.json copy: the file
                // may hold an edit another server made while this app was closed.
                var fileByID: [String: ShortcutItem] = [:]
                for sc in shared where fileByID[sc.id.lowercased()] == nil { fileByID[sc.id.lowercased()] = sc }
                KeySightSharedConfig.saveCustomShortcuts(ctrl.state.customShortcuts.map { fileByID[$0.id.lowercased()] ?? $0 })
            }
        }
    }

    public func start() {
        stateLock.lock()
        if running { stateLock.unlock(); return }
        running = true
        stateLock.unlock()

        // Make sure the per-install token exists (owner-only) before the first request arrives.
        _ = KeySightSharedConfig.loadOrCreateLocalToken()

        DispatchQueue.global(qos: .utility).async { [weak self] in
            self?.serveLoop()
        }
    }

    /// Why the agent server is not listening, or nil while it runs (or has not started yet).
    public private(set) var startError: String?

    /// Records a start-up failure, logs it and tells the user in a toast. The server stays off.
    private func reportStartFailure(_ message: String) {
        stateLock.lock()
        startError = message
        running = false
        stateLock.unlock()
        NSLog("KeySight agent server not started: %@", message)
        DispatchQueue.main.async { [weak self] in
            guard let ctrl = self?.controller else { return }
            MainActor.assumeIsolated {
                ctrl.showToast(CoachToast(
                    kind: .info,
                    title: "Agent API is off",
                    subtitle: message,
                    tokens: [],
                    appName: "KeySight",
                    badge: "MCP"
                ), duration: 15.0)
            }
        }
    }

    public func stop() {
        stateLock.lock()
        running = false
        let fd = listenFD
        listenFD = -1
        stateLock.unlock()
        if fd >= 0 { Darwin.close(fd) }

        // Only each stream's serveSSE thread closes its fd; stop() shuts the sockets down and wakes them.
        sseLock.lock()
        let clients = sseClients
        sseClients.removeAll()
        sseLock.unlock()
        for client in clients { client.shutDown() }
    }

    // MARK: - Main-Thread Helper

    private func runOnMain<T>(_ block: @MainActor (KeySightController) -> T) -> T? {
        guard let ctrl = controller else { return nil }
        if Thread.isMainThread {
            return MainActor.assumeIsolated { block(ctrl) }
        } else {
            return DispatchQueue.main.sync {
                MainActor.assumeIsolated { block(ctrl) }
            }
        }
    }

    // MARK: - Security & Auth

    public static func constantTimeEquals(_ a: String, _ b: String) -> Bool {
        let ab = Array(a.utf8)
        let bb = Array(b.utf8)
        guard ab.count == bb.count, !ab.isEmpty else { return false }
        var diff: UInt8 = 0
        for i in 0..<ab.count { diff |= ab[i] ^ bb[i] }
        return diff == 0
    }

    /// Pure authorization decision. A Bearer token is required on every request, loopback included.
    /// `KEYSIGHT_MCP_TOKEN` (when set) is the only accepted token; otherwise loopback callers may present
    /// the per-install token or `agent_remote_token`, and non-loopback callers must present `agent_remote_token`.
    public static func isAuthorized(isLoopback: Bool, bearerToken: String?, envToken: String, remoteToken: String, localToken: String) -> Bool {
        let presented = bearerToken?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        guard !presented.isEmpty else { return false }
        if !envToken.isEmpty { return constantTimeEquals(presented, envToken) }

        var ok = false
        if !remoteToken.isEmpty && constantTimeEquals(presented, remoteToken) { ok = true }
        if isLoopback && !localToken.isEmpty && constantTimeEquals(presented, localToken) { ok = true }
        return ok
    }

    /// DNS-rebinding guard: true only for the exact loopback authorities a local client uses to reach this
    /// listener. A page that reached the port through DNS rebinding sends its own hostname instead.
    public static func isAllowedLocalHost(_ hostHeader: String?, port: UInt16) -> Bool {
        let h = (hostHeader ?? "").trimmingCharacters(in: .whitespaces).lowercased()
        return h == "127.0.0.1:\(port)" || h == "localhost:\(port)" || h == "[::1]:\(port)"
    }

    public static func isJSONContentType(_ value: String?) -> Bool {
        let main = (value ?? "").split(separator: ";", maxSplits: 1, omittingEmptySubsequences: false).first.map { String($0) } ?? ""
        return main.trimmingCharacters(in: .whitespaces).lowercased() == "application/json"
    }

    public static func isLoopbackPeer(_ remoteIP: String) -> Bool {
        remoteIP == "127.0.0.1" || remoteIP == "::1"
    }

    public static func authorizeRequest(remoteIP: String, bearerToken: String?) -> Bool {
        let isLoopback = isLoopbackPeer(remoteIP)
        let cfg = KeySightSharedConfig.loadConfig()
        let envTok = ProcessInfo.processInfo.environment["KEYSIGHT_MCP_TOKEN"]?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        let localTok = (isLoopback && envTok.isEmpty) ? KeySightSharedConfig.loadOrCreateLocalToken() : ""
        return isAuthorized(isLoopback: isLoopback, bearerToken: bearerToken, envToken: envTok,
                            remoteToken: KeySightSharedConfig.configuredRemoteToken(cfg: cfg), localToken: localTok)
    }

    // MARK: - Server Handshake (a client proves it reached KeySight before it sends its token)

    /// `GET /api/v1/handshake?nonce=<hex>` needs no token. It answers HMAC-SHA256 proofs, one per token this listener
    /// accepts from the caller, so a client (the stdio proxy) can check that the listener already knows the token it is
    /// about to send. A program squatting on the port cannot produce a matching proof.
    public static let handshakeRoute = "api/v1/handshake"

    public static func isValidHandshakeNonce(_ nonce: String?) -> Bool {
        guard let nonce, (32...128).contains(nonce.utf8.count) else { return false }
        return nonce.utf8.allSatisfy { ($0 >= 48 && $0 <= 57) || ($0 >= 97 && $0 <= 102) }
    }

    /// hex(HMAC-SHA256(key: token, message: "keysight-handshake-v1:<port>:<nonce>")), the same in all three servers.
    public static func handshakeProof(token: String, port: UInt16, nonce: String) -> String {
        let mac = HMAC<SHA256>.authenticationCode(for: Data("keysight-handshake-v1:\(port):\(nonce)".utf8),
                                                  using: SymmetricKey(data: Data(token.utf8)))
        return mac.map { String(format: "%02x", $0) }.joined()
    }

    /// Every token this listener accepts from a caller (the same rules as `authorizeRequest`).
    public static func acceptedTokens(isLoopback: Bool) -> [String] {
        let envTok = ProcessInfo.processInfo.environment["KEYSIGHT_MCP_TOKEN"]?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        if !envTok.isEmpty { return [envTok] }
        var out: [String] = []
        let remote = KeySightSharedConfig.configuredRemoteToken(cfg: KeySightSharedConfig.loadConfig())
        if !remote.isEmpty { out.append(remote) }
        if isLoopback {
            let local = KeySightSharedConfig.loadOrCreateLocalToken()
            if !local.isEmpty { out.append(local) }
        }
        return out
    }

    public static func handshakeResponse(method: String, queryString: String, isLoopback: Bool, port: UInt16) -> (Int, Data) {
        guard method == "GET" || method == "HEAD" else {
            return (405, Data("{\"ok\":false,\"error\":\"method_not_allowed\"}".utf8))
        }
        guard let nonce = parseQuery(queryString)["nonce"], isValidHandshakeNonce(nonce) else {
            return (400, Data("{\"ok\":false,\"error\":\"invalid_nonce\",\"hint\":\"Send ?nonce=<32-128 lowercase hex characters>.\"}".utf8))
        }
        let proofs = acceptedTokens(isLoopback: isLoopback).map { handshakeProof(token: $0, port: port, nonce: nonce) }
        return (200, encodeJSON(["ok": true, "server": "keysight", "version": serverVersion, "proofs": proofs], pretty: false))
    }

    // MARK: - POSIX TCP HTTP Server (127.0.0.1:18430 by default)

    private func serveLoop() {
        let cfg = KeySightSharedConfig.loadConfig()
        let targetPort = KeySightSharedConfig.resolvePort(cfg: cfg)
        // Always loopback: the app never listens on other interfaces, because its plain-HTTP bearer token
        // would cross the network in clear text. Remote agents use an SSH tunnel to 127.0.0.1 (see
        // SECURITY.md), or mcp/keysight_mcp.py --http with TLS.
        if KeySightSharedConfig.strictBool(cfg["agent_allow_remote"]) == true {
            NSLog("KeySight: agent_allow_remote is set, but KeySight.app only listens on 127.0.0.1; use an SSH tunnel for remote agents (see SECURITY.md).")
        }

        let fd = Darwin.socket(AF_INET, SOCK_STREAM, 0)
        guard fd >= 0 else { return }

        var yes: Int32 = 1
        setsockopt(fd, SOL_SOCKET, SO_REUSEADDR, &yes, socklen_t(MemoryLayout<Int32>.size))
        setsockopt(fd, SOL_SOCKET, SO_NOSIGPIPE, &yes, socklen_t(MemoryLayout<Int32>.size))

        var addr = sockaddr_in()
        addr.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
        addr.sin_family = sa_family_t(AF_INET)
        addr.sin_port = targetPort.bigEndian
        inet_pton(AF_INET, "127.0.0.1", &addr.sin_addr)

        let bindRes = withUnsafePointer(to: &addr) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                Darwin.bind(fd, $0, socklen_t(MemoryLayout<sockaddr_in>.size))
            }
        }
        if bindRes != 0 {
            // Fail closed: never move to another port. Clients and the stdio proxies expect the configured
            // port, and whatever already holds it is not KeySight's to trust.
            let reason = String(cString: strerror(errno))
            Darwin.close(fd)
            reportStartFailure("127.0.0.1:\(targetPort) is not available (\(reason)). Another program may be using it; quit it or set agent_mcp_port in config.json, then restart KeySight.")
            return
        }

        var actualAddr = sockaddr_in()
        var actualLen = socklen_t(MemoryLayout<sockaddr_in>.size)
        _ = withUnsafeMutablePointer(to: &actualAddr) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                getsockname(fd, $0, &actualLen)
            }
        }
        self.port = UInt16(bigEndian: actualAddr.sin_port)

        guard Darwin.listen(fd, 32) == 0 else {
            let reason = String(cString: strerror(errno))
            Darwin.close(fd)
            reportStartFailure("listening on 127.0.0.1:\(targetPort) failed (\(reason)).")
            return
        }

        stateLock.lock()
        listenFD = fd
        stateLock.unlock()

        while true {
            stateLock.lock()
            let stillRunning = running
            stateLock.unlock()
            if !stillRunning { break }

            var clientAddr = sockaddr_in()
            var clientLen = socklen_t(MemoryLayout<sockaddr_in>.size)
            let cfd = withUnsafeMutablePointer(to: &clientAddr) {
                $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                    Darwin.accept(fd, $0, &clientLen)
                }
            }
            if cfd < 0 { continue }

            var noPipe: Int32 = 1
            setsockopt(cfd, SOL_SOCKET, SO_NOSIGPIPE, &noPipe, socklen_t(MemoryLayout<Int32>.size))
            var ipBuf = [CChar](repeating: 0, count: Int(INET_ADDRSTRLEN))
            var sinAddr = clientAddr.sin_addr
            inet_ntop(AF_INET, &sinAddr, &ipBuf, socklen_t(INET_ADDRSTRLEN))
            let remoteIP = String(cString: ipBuf)

            // At most maxConnections are served at once (SSE streams included); the rest get an immediate 503.
            guard connectionSlots.wait(timeout: .now()) == .success else {
                var sendTimeout = timeval(tv_sec: 1, tv_usec: 0)
                setsockopt(cfd, SOL_SOCKET, SO_SNDTIMEO, &sendTimeout, socklen_t(MemoryLayout<timeval>.size))
                _ = sendAll(fd: cfd, data: Self.tooManyConnectionsResponse)
                Darwin.close(cfd)
                continue
            }
            let slots = connectionSlots
            DispatchQueue.global(qos: .userInitiated).async { [weak self] in
                defer { slots.signal() }
                self?.handleConnection(fd: cfd, remoteIP: remoteIP)
            }
        }
    }

    /// At most this many connections are served at once (SSE streams included).
    public static let maxConnections = 32
    /// At most this many of them may be SSE streams; the cap is checked before anything is written.
    public static let maxSSEClients = 16
    /// Headers and body of a request must arrive within this many seconds, however slowly they trickle in.
    public static let requestDeadline: TimeInterval = 10

    private static let tooManyConnectionsResponse = Data(
        ("HTTP/1.1 503 Service Unavailable\r\nContent-Type: application/json; charset=utf-8\r\nCache-Control: no-store\r\n" +
         "Retry-After: 1\r\nContent-Length: 43\r\nConnection: close\r\n\r\n{\"ok\":false,\"error\":\"too_many_connections\"}").utf8)

    private func handleConnection(fd: Int32, remoteIP: String) {
        var keepOpenForSSE = false
        defer { if !keepOpenForSSE { Darwin.close(fd) } }

        var tv = timeval(tv_sec: 10, tv_usec: 0)
        setsockopt(fd, SOL_SOCKET, SO_RCVTIMEO, &tv, socklen_t(MemoryLayout<timeval>.size))
        setsockopt(fd, SOL_SOCKET, SO_SNDTIMEO, &tv, socklen_t(MemoryLayout<timeval>.size))

        let sep = Data([0x0D, 0x0A, 0x0D, 0x0A])
        var raw = Data()
        var buf = [UInt8](repeating: 0, count: 8192)
        var headerRange: Range<Data.Index>? = nil
        var contentLength = 0
        let maxBytes = 524288

        // SO_RCVTIMEO alone bounds each recv, not the request: a client could trickle one byte every few
        // seconds. Shrink the receive timeout to whatever is left of the whole-request deadline instead.
        let deadline = Date().addingTimeInterval(Self.requestDeadline)
        while raw.count < maxBytes {
            let remaining = deadline.timeIntervalSinceNow
            if remaining <= 0 { return }
            var left = timeval(tv_sec: Int(remaining), tv_usec: Int32((remaining - floor(remaining)) * 1_000_000))
            if left.tv_sec == 0 && left.tv_usec == 0 { left.tv_usec = 1000 }
            setsockopt(fd, SOL_SOCKET, SO_RCVTIMEO, &left, socklen_t(MemoryLayout<timeval>.size))
            let n = Darwin.recv(fd, &buf, buf.count, 0)
            if n <= 0 { break }
            raw.append(contentsOf: buf[0..<n])
            if headerRange == nil, let r = raw.range(of: sep) {
                headerRange = r
                let hdrStr = String(data: raw[..<r.lowerBound], encoding: .utf8) ?? ""
                for line in hdrStr.components(separatedBy: "\r\n").dropFirst() {
                    if line.lowercased().hasPrefix("content-length:") {
                        let val = line.dropFirst("content-length:".count).trimmingCharacters(in: .whitespaces)
                        if let cl = Int(val) { contentLength = min(max(0, cl), maxBytes) }
                        break
                    }
                }
            }
            if let r = headerRange, raw.count >= r.upperBound + contentLength { break }
        }

        guard let r = headerRange else { return }
        let headerText = String(data: raw[..<r.lowerBound], encoding: .utf8) ?? ""
        let bodyEnd = min(raw.count, r.upperBound + contentLength)
        let reqBody = bodyEnd > r.upperBound ? Data(raw[r.upperBound..<bodyEnd]) : Data()

        let lines = headerText.components(separatedBy: "\r\n")
        guard let first = lines.first else { return }
        let parts = first.split(separator: " ")
        guard parts.count >= 2 else { return }

        let method = String(parts[0]).uppercased()
        let rawPath = String(parts[1])
        let qParts = rawPath.split(separator: "?", maxSplits: 1, omittingEmptySubsequences: false)
        let routeKey = String(qParts[0]).trimmingCharacters(in: CharacterSet(charactersIn: "/"))
        let queryString = qParts.count > 1 ? String(qParts[1]) : ""

        var hasOrigin = false
        var bearerToken: String? = nil
        var hostHeader: String? = nil
        var contentTypeHeader: String? = nil
        for line in lines.dropFirst() where !line.isEmpty {
            let low = line.lowercased()
            if low.hasPrefix("origin:") {
                hasOrigin = true
            } else if low.hasPrefix("host:") {
                hostHeader = line.dropFirst("host:".count).trimmingCharacters(in: .whitespaces)
            } else if low.hasPrefix("content-type:") {
                contentTypeHeader = line.dropFirst("content-type:".count).trimmingCharacters(in: .whitespaces)
            } else if low.hasPrefix("authorization:") {
                let val = line.dropFirst("authorization:".count).trimmingCharacters(in: .whitespaces)
                if val.lowercased().hasPrefix("bearer ") {
                    bearerToken = String(val.dropFirst(7)).trimmingCharacters(in: .whitespaces)
                }
            }
        }

        if hasOrigin {
            sendHTTP(fd: fd, status: 403, contentType: "application/json",
                     body: Data("{\"ok\":false,\"error\":\"browser_origin_forbidden\"}".utf8),
                     extraHeaders: [:], isHead: method == "HEAD")
            return
        }

        // DNS-rebinding guard: a loopback caller must address this listener by a loopback name
        if Self.isLoopbackPeer(remoteIP) && !Self.isAllowedLocalHost(hostHeader, port: port) {
            sendHTTP(fd: fd, status: 403, contentType: "application/json",
                     body: Data("{\"ok\":false,\"error\":\"host_header_forbidden\"}".utf8),
                     extraHeaders: [:], isHead: method == "HEAD")
            return
        }

        // Server handshake (no token: it only proves this listener holds the client's token)
        if routeKey == Self.handshakeRoute {
            let (hsStatus, hsBody) = Self.handshakeResponse(method: method, queryString: queryString,
                                                            isLoopback: Self.isLoopbackPeer(remoteIP), port: port)
            sendHTTP(fd: fd, status: hsStatus, contentType: "application/json", body: hsBody,
                     extraHeaders: [:], isHead: method == "HEAD")
            return
        }

        // Bearer token guard: required on every other route, loopback included
        if !Self.authorizeRequest(remoteIP: remoteIP, bearerToken: bearerToken) {
            let denyBody = Self.isLoopbackPeer(remoteIP)
                ? "{\"ok\":false,\"error\":\"unauthorized_bearer_token\",\"hint\":\"Send 'Authorization: Bearer <token>'. Run 'keysight mcp-config' to get a client snippet with the local token.\"}"
                : "{\"ok\":false,\"error\":\"unauthorized_or_loopback_required\"}"
            sendHTTP(fd: fd, status: 403, contentType: "application/json",
                     body: Data(denyBody.utf8),
                     extraHeaders: [:], isHead: method == "HEAD")
            return
        }

        // POST bodies must be declared as JSON
        if method == "POST" && !Self.isJSONContentType(contentTypeHeader) {
            sendHTTP(fd: fd, status: 415, contentType: "application/json",
                     body: Data("{\"ok\":false,\"error\":\"unsupported_media_type\",\"hint\":\"Use Content-Type: application/json.\"}".utf8),
                     extraHeaders: [:], isHead: false)
            return
        }

        if routeKey == "api/v1/events" && method == "GET" {
            let sseCfg = KeySightSharedConfig.loadConfig()
            if !KeySightSharedConfig.isMcpEnabled(cfg: sseCfg) {
                sendHTTP(fd: fd, status: 503, contentType: "application/json",
                         body: Self.encodeJSON(Self.agentDisabledPayload(cfg: sseCfg), pretty: false),
                         extraHeaders: [:], isHead: false)
                return
            }
            keepOpenForSSE = true
            serveSSE(fd: fd)
            return
        }

        let (status, contentType, bodyData, extra) = handleHTTP(method: method, routeKey: routeKey, queryString: queryString, body: reqBody)
        sendHTTP(fd: fd, status: status, contentType: contentType, body: bodyData, extraHeaders: extra, isHead: method == "HEAD")
    }

    private func sendAll(fd: Int32, data: Data) -> Bool {
        data.withUnsafeBytes { raw in
            guard let base = raw.baseAddress else { return true }
            var sent = 0
            while sent < data.count {
                let n = Darwin.send(fd, base.advanced(by: sent), data.count - sent, 0)
                if n <= 0 { return false }
                sent += n
            }
            return true
        }
    }

    private func sendHTTP(fd: Int32, status: Int, contentType: String, body: Data, extraHeaders: [String: String], isHead: Bool) {
        let reason: String
        switch status {
        case 200: reason = "OK"
        case 202: reason = "Accepted"
        case 204: reason = "No Content"
        case 400: reason = "Bad Request"
        case 403: reason = "Forbidden"
        case 404: reason = "Not Found"
        case 405: reason = "Method Not Allowed"
        case 415: reason = "Unsupported Media Type"
        case 503: reason = "Service Unavailable"
        default: reason = "OK"
        }
        var hdr = "HTTP/1.1 \(status) \(reason)\r\n"
        if !contentType.isEmpty { hdr += "Content-Type: \(contentType); charset=utf-8\r\n" }
        hdr += "Cache-Control: no-store\r\n"
        hdr += "X-Content-Type-Options: nosniff\r\n"
        hdr += "Content-Length: \(body.count)\r\n"
        for (k, v) in extraHeaders { hdr += "\(k): \(v)\r\n" }
        hdr += "Connection: close\r\n\r\n"
        _ = sendAll(fd: fd, data: Data(hdr.utf8))
        if !isHead && !body.isEmpty { _ = sendAll(fd: fd, data: body) }
    }

    private func serveSSE(fd: Int32) {
        // The cap is checked, and the slot taken, before anything is written. Until the status frame has gone
        // out the fd is only reserved here; broadcasts start once it is in sseClients.
        sseLock.lock()
        if sseClients.count + sseReserved >= Self.maxSSEClients {
            sseLock.unlock()
            sendHTTP(fd: fd, status: 503, contentType: "application/json",
                     body: Data("{\"ok\":false,\"error\":\"too_many_sse_clients\"}".utf8), extraHeaders: [:], isHead: false)
            Darwin.close(fd)
            return
        }
        sseReserved += 1
        sseLock.unlock()

        let hdr = "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream; charset=utf-8\r\nCache-Control: no-cache, no-transform\r\nX-Content-Type-Options: nosniff\r\nConnection: keep-alive\r\nX-Accel-Buffering: no\r\n\r\n"
        // The SSE status leaves out the active app, so a listener cannot follow which app the user is in.
        var initStatus = buildStatusPayload(includeSources: true)
        initStatus.removeValue(forKey: "active_app")
        let initStr = Self.encodeJSONString(initStatus, pretty: false)
        let initEvt = "event: status\ndata: \(initStr.replacingOccurrences(of: "\n", with: " "))\n\n"
        let opened = sendAll(fd: fd, data: Data(hdr.utf8)) && sendAll(fd: fd, data: Data(initEvt.utf8))

        guard opened else {
            sseLock.lock()
            sseReserved -= 1
            sseLock.unlock()
            Darwin.close(fd)
            return
        }
        let client = SSEClient(fd: fd)
        sseLock.lock()
        sseReserved -= 1
        sseClients.append(client)
        sseLock.unlock()

        // This thread owns the fd: broadcasts and stop() only shut the socket down and wake it, so the
        // descriptor is closed exactly once and never written after its number could be reused.
        while true {
            _ = client.wake.wait(timeout: .now() + 20.0)
            stateLock.lock()
            let active = running
            stateLock.unlock()
            if !active { break }
            if !client.write(Data(": ping\n\n".utf8), using: sendAll) { break }
        }

        sseLock.lock()
        sseClients.removeAll { $0 === client }
        sseLock.unlock()
        client.closeOwnedFD()
    }

    public func broadcastSSE(event: String, payload: [String: Any]) {
        sseLock.lock()
        let clients = sseClients
        sseLock.unlock()
        guard !clients.isEmpty else { return }
        let jsonStr = Self.encodeJSONString(payload, pretty: false).replacingOccurrences(of: "\n", with: " ")
        let frame = Data("event: \(event)\ndata: \(jsonStr)\n\n".utf8)
        var dead: [SSEClient] = []
        for client in clients {
            if !client.write(frame, using: sendAll) { dead.append(client) }
        }
        if !dead.isEmpty {
            sseLock.lock()
            sseClients.removeAll { c in dead.contains { $0 === c } }
            sseLock.unlock()
        }
    }

    // MARK: - HTTP Dispatcher

    public func handleHTTP(method: String, routeKey: String, queryString: String, body: Data) -> (Int, String, Data, [String: String]) {
        let cfg = KeySightSharedConfig.loadConfig()

        if routeKey == ".well-known/agent.json" {
            guard method == "GET" || method == "HEAD" else { return jsonResp(405, ["ok": false, "error": "method_not_allowed"]) }
            return jsonResp(200, buildAgentManifest(cfg: cfg))
        }
        if routeKey == "openapi.json" {
            guard method == "GET" || method == "HEAD" else { return jsonResp(405, ["ok": false, "error": "method_not_allowed"]) }
            return jsonResp(200, buildOpenApiSchema())
        }

        guard KeySightSharedConfig.isMcpEnabled(cfg: cfg) else {
            return jsonResp(503, Self.agentDisabledPayload(cfg: cfg))
        }

        if routeKey == "mcp" {
            let extra = ["Mcp-Session-Id": sessionId]
            if method == "DELETE" { return (204, "", Data(), extra) }
            if method == "GET" {
                return (200, "application/json", Self.encodeJSON([
                    "name": "keysight",
                    "version": Self.serverVersion,
                    "platform": "macos",
                    "transport": "streamable-http",
                    "endpoint": "http://127.0.0.1:\(port)/mcp",
                    "events_sse": "http://127.0.0.1:\(port)/api/v1/events",
                    "openapi": "http://127.0.0.1:\(port)/openapi.json"
                ], pretty: false), extra)
            }
            guard method == "POST" else {
                return (405, "application/json", Data("{\"ok\":false,\"error\":\"method_not_allowed\"}".utf8), extra)
            }
            return handleMcpRpcHTTP(body: body, extraHeaders: extra)
        }

        if method == "GET" || method == "HEAD" {
            let qp = Self.parseQuery(queryString)
            switch routeKey {
            case "api/v1/status":
                return jsonResp(200, buildStatusPayload(includeSources: true))
            case "api/v1/config":
                return jsonResp(200, ["ok": true, "config": KeySightSharedConfig.redactConfig(cfg)])
            case "api/v1/apps":
                var args: [String: Any] = [:]
                if let ro = qp["running_only"] { args["running_only"] = (ro.lowercased() == "true") }
                return jsonResp(200, executeTool(name: "keysight_list_apps", args: args).1)
            case "api/v1/conflicts":
                var args: [String: Any] = [:]
                if let a = qp["app"] { args["app"] = a }
                if let co = qp["conflicts_only"] { args["conflicts_only"] = (co.lowercased() == "true") }
                // A plain GET reads the live catalog (kept current by the config watcher); it never re-parses.
                return jsonResp(200, executeAuditConflicts(args, refresh: false).1)
            case "api/v1/shortcuts":
                var args: [String: Any] = [:]
                if let q = qp["q"] ?? qp["query"] { args["query"] = q }
                if let a = qp["app"] { args["app"] = a }
                if let c = qp["category"] { args["category"] = c }
                if let k = qp["keys"] { args["keys"] = k }
                if let l = qp["limit"], let li = Int(l) { args["limit"] = li }
                return jsonResp(200, executeTool(name: "keysight_search_shortcuts", args: args).1)
            default:
                break
            }
        }

        if method == "POST" && routeKey.hasPrefix("api/v1/tool/") {
            let toolName = String(routeKey.dropFirst("api/v1/tool/".count))
            var args: [String: Any] = [:]
            if !body.isEmpty {
                guard let obj = (try? JSONSerialization.jsonObject(with: body)) as? [String: Any] else {
                    return jsonResp(400, ["ok": false, "error": "invalid_json"])
                }
                args = obj
            }
            let (ok, payload) = executeTool(name: toolName, args: args)
            return jsonResp(ok ? 200 : 400, payload)
        }

        return jsonResp(404, ["ok": false, "error": "not_found", "path": "/" + routeKey])
    }

    // MARK: - MCP JSON-RPC 2.0

    private func handleMcpRpcHTTP(body: Data, extraHeaders: [String: String]) -> (Int, String, Data, [String: String]) {
        guard !body.isEmpty, let req = (try? JSONSerialization.jsonObject(with: body)) as? [String: Any] else {
            return (400, "application/json", rpcErrorData(id: nil, code: -32700, message: "Parse error"), extraHeaders)
        }
        let method = req["method"] as? String ?? ""
        let id = req["id"]
        let params = req["params"] as? [String: Any] ?? [:]

        if id == nil || method.hasPrefix("notifications/") {
            return (202, "", Data(), extraHeaders)
        }

        switch method {
        case "initialize":
            let reqVer = params["protocolVersion"] as? String ?? KeySightSpec.fallbackProtocolVersion
            let negotiated = Self.supportedProtocols.contains(reqVer) ? reqVer : KeySightSpec.fallbackProtocolVersion
            return (200, "application/json", rpcResultData(id: id, result: [
                "protocolVersion": negotiated,
                "capabilities": [
                    "tools": ["listChanged": false],
                    "resources": ["subscribe": false, "listChanged": false],
                    "prompts": ["listChanged": false]
                ],
                "serverInfo": [
                    "name": KeySightSpec.serverName,
                    "title": KeySightSpec.serverTitle,
                    "version": Self.serverVersion
                ],
                "instructions": KeySightSpec.instructions
            ]), extraHeaders)

        case "ping":
            return (200, "application/json", rpcResultData(id: id, result: [:]), extraHeaders)

        case "tools/list":
            return (200, "application/json", rpcResultData(id: id, result: ["tools": Self.toolsSpec]), extraHeaders)

        case "tools/call":
            let toolName = params["name"] as? String ?? ""
            if let rawArgs = params["arguments"], !(rawArgs is NSNull), !(rawArgs is [String: Any]) {
                return (200, "application/json", rpcErrorData(id: id, code: -32602, message: "Invalid params: tools/call arguments must be a JSON object"), extraHeaders)
            }
            let args = params["arguments"] as? [String: Any] ?? [:]
            let (ok, payload) = executeTool(name: toolName, args: args)
            let prettyText = Self.encodeJSONString(payload, pretty: true)
            return (200, "application/json", rpcResultData(id: id, result: [
                "content": [["type": "text", "text": prettyText]],
                "structuredContent": payload,
                "isError": !ok
            ]), extraHeaders)

        case "resources/list":
            return (200, "application/json", rpcResultData(id: id, result: ["resources": Self.resourcesSpec]), extraHeaders)

        case "resources/read":
            let uri = params["uri"] as? String ?? ""
            guard let text = readResource(uri: uri) else {
                return (200, "application/json", rpcErrorData(id: id, code: -32602, message: "Unknown resource URI: \(uri)"), extraHeaders)
            }
            return (200, "application/json", rpcResultData(id: id, result: [
                "contents": [["uri": uri, "mimeType": "application/json", "text": text]]
            ]), extraHeaders)

        case "prompts/list":
            return (200, "application/json", rpcResultData(id: id, result: ["prompts": Self.promptsSpec]), extraHeaders)

        case "prompts/get":
            let pname = params["name"] as? String ?? ""
            if let rawArgs = params["arguments"], !(rawArgs is NSNull), !(rawArgs is [String: Any]) {
                return (200, "application/json", rpcErrorData(id: id, code: -32602, message: "Invalid params: prompts/get arguments must be a JSON object"), extraHeaders)
            }
            let pargs = params["arguments"] as? [String: Any] ?? [:]
            guard let prompt = getPrompt(name: pname, args: pargs) else {
                return (200, "application/json", rpcErrorData(id: id, code: -32602, message: "Unknown prompt: \(pname)"), extraHeaders)
            }
            return (200, "application/json", rpcResultData(id: id, result: prompt), extraHeaders)

        default:
            return (200, "application/json", rpcErrorData(id: id, code: -32601, message: "Method not found: \(method)"), extraHeaders)
        }
    }

    // MARK: - 10 MCP Tools Execution

    public func executeTool(name: String, args: [String: Any]) -> (Bool, [String: Any]) {
        switch name {
        case "keysight_status":
            let inc = (args["include_sources"] as? Bool) ?? true
            return (true, buildStatusPayload(includeSources: inc))
        case "keysight_search_shortcuts":
            return executeSearchShortcuts(args)
        case "keysight_list_apps":
            return executeListApps(args)
        case "keysight_audit_conflicts":
            return executeAuditConflicts(args)
        case "keysight_overlay":
            return executeOverlay(args)
        case "keysight_custom_shortcuts":
            return executeCustomShortcuts(args)
        case "keysight_trainer":
            return executeTrainer(args)
        case "keysight_keychron":
            return executeKeychron(args)
        case "keysight_config":
            return executeConfig(args)
        case "keysight_reload":
            return executeReload(args)
        default:
            return (false, ["ok": false, "error": "unknown_tool", "tool": name, "hint": "Call tools/list to inspect supported KeySight tools."])
        }
    }

    private func buildStatusPayload(includeSources: Bool) -> [String: Any] {
        let cfg = KeySightSharedConfig.loadConfig()
        let p = port
        return runOnMain { ctrl -> [String: Any] in
            let dueCards = ctrl.curatedAndConfigShortcuts.filter { s in
                guard let card = ctrl.state.cards[s.id] else { return true }
                return card.isDue
            }.count
            var out: [String: Any] = [
                "ok": true,
                "platform": "macos",
                "version": Self.serverVersion,
                "mode": "embedded_live",
                "running": true,
                "pid": Int(ProcessInfo.processInfo.processIdentifier),
                "active_app": [
                    "name": ctrl.activeAppName,
                    "bundle_id": ctrl.activeAppBundleID,
                    "canonical_id": ctrl.canonicalActiveAppID
                ],
                "overlay": [
                    "hud_visible": ctrl.isHUDVisible,
                    "peek_mode": ctrl.isHUDPeekMode,
                    "scope": ctrl.hudScope.rawValue,
                    "selected_app_filter": ctrl.selectedAppFilterID ?? "",
                    "xray_active": ctrl.isXRayActive,
                    "pinned_strip_visible": ctrl.isPinnedStripVisible,
                    "trainer_open": ctrl.isTrainerOpen
                ],
                "catalog": [
                    "total_shortcuts": ctrl.curatedAndConfigShortcuts.count,
                    "apps_count": CuratedCatalog.allProfiles.count,
                    "custom_shortcuts": ctrl.state.customShortcuts.count,
                    "live_menu_items": ctrl.liveMenuShortcuts.count,
                    "keychron_shortcuts": ctrl.keychronFirmwareShortcuts.count
                ],
                "conflicts_count": ctrl.auditEntries.filter(\.isConflict).count,
                "audit_entries_count": ctrl.auditEntries.count,
                "accessibility_trusted": ctrl.isAccessibilityTrusted,
                "trainer": [
                    "mastered": ctrl.state.masteredIDs.count,
                    "pinned": ctrl.state.pinnedIDs.count,
                    "tracked_cards": ctrl.state.cards.count,
                    "due_cards": dueCards,
                    "daily_streak_days": ctrl.state.dailyStreakDays
                ],
                "keychron": [
                    "connected": ctrl.keychronSnapshot != nil,
                    "product": ctrl.keychronSnapshot?.productName ?? "Keychron Q12 HE",
                    "via_version": ctrl.keychronSnapshot?.viaProtocolVersion ?? 0,
                    "layers": ctrl.keychronSnapshot?.layerCount ?? 8,
                    "hardware_flash_enabled": KeySightSharedConfig.isHardwareFlashAllowed(cfg: cfg)
                ],
                "mcp": [
                    "enabled": KeySightSharedConfig.isMcpEnabled(cfg: cfg),
                    "port": Int(p),
                    "endpoint": "http://127.0.0.1:\(p)/mcp",
                    "sse_endpoint": "http://127.0.0.1:\(p)/api/v1/events",
                    "openapi_endpoint": "http://127.0.0.1:\(p)/openapi.json",
                    "auth_required": true,
                    "auth_configured": true
                ],
                "config_dir": KeySightSharedConfig.configDir.path
            ]
            if includeSources { out["live_parsers"] = ctrl.syncedConfigSources }
            return out
        } ?? ["ok": false, "error": "controller_unavailable"]
    }

    // MARK: - Untrusted Text
    // Everything not from KeySight's own curated catalog was written by someone else (other apps' menus and
    // configs, extensions, scripts, or whoever saved a custom shortcut). It reaches agents as data: tagged with
    // its provenance, stripped of control and invisible formatting characters, and length-limited. The same
    // rules apply in the Python and C# servers.

    public static let provenanceCurated = "curated"
    public static let provenanceUser = "user"
    public static let provenanceThirdParty = "third_party_untrusted"
    public static let untrustedTitleMax = 160
    public static let untrustedTextMax = 400
    public static let untrustedNameMax = 80

    private static let curatedIDs: Set<String> = Set(CuratedCatalog.allShortcuts.map { $0.id.lowercased() })

    public static func provenance(_ s: ShortcutItem) -> String {
        if s.source == .custom || s.source == .userOverride || s.isCustom { return provenanceUser }
        return curatedIDs.contains(s.id.lowercased()) ? provenanceCurated : provenanceThirdParty
    }

    /// Each curated shortcut's own description: live parsers may replace it with text built from other apps' config files.
    private static let curatedDescriptions: [String: String] = Dictionary(
        CuratedCatalog.allShortcuts.map { ($0.id.lowercased(), $0.description) }, uniquingKeysWith: { first, _ in first })

    /// True when the description is the curated catalog's own text (not a live-config override).
    static func hasCuratedDescription(_ s: ShortcutItem) -> Bool {
        curatedDescriptions[s.id.lowercased()] == s.description
    }

    /// Control, format (zero-width, bidi, tag) and line/paragraph-separator characters become spaces, runs of
    /// whitespace collapse to one space, and the result is cut to `maxLen` code points (ending in an ellipsis).
    public static func untrustedText(_ value: String?, maxLen: Int) -> String {
        guard let value, !value.isEmpty else { return "" }
        var scalars: [Unicode.Scalar] = []
        scalars.reserveCapacity(value.unicodeScalars.count)
        var pendingSpace = false
        for sc in value.unicodeScalars {
            let blank: Bool
            switch sc.properties.generalCategory {
            case .control, .format, .lineSeparator, .paragraphSeparator: blank = true
            default: blank = sc.properties.isWhitespace
            }
            if blank { pendingSpace = !scalars.isEmpty; continue }
            if pendingSpace { scalars.append(" "); pendingSpace = false }
            scalars.append(sc)
        }
        func string(_ part: ArraySlice<Unicode.Scalar>) -> String {
            var view = String.UnicodeScalarView()
            view.append(contentsOf: part)
            return String(view)
        }
        if scalars.count <= maxLen { return string(scalars[...]) }
        let head = string(scalars.prefix(max(0, maxLen - 1)))
        return head.replacingOccurrences(of: "\\s+$", with: "", options: .regularExpression) + "\u{2026}"
    }

    private func serializeShortcut(_ s: ShortcutItem) -> [String: Any] {
        let prov = Self.provenance(s)
        let foreign = prov != Self.provenanceCurated
        // A curated shortcut can still carry a description that a live parser built from another app's config file.
        let foreignDescription = foreign || !Self.hasCuratedDescription(s)
        var d: [String: Any] = [
            "id": s.id,
            "app_id": s.appID,
            "app_name": foreign ? Self.untrustedText(s.appName, maxLen: Self.untrustedNameMax) : s.appName,
            "category": foreign ? Self.untrustedText(s.category, maxLen: Self.untrustedNameMax) : s.category,
            "title": foreign ? Self.untrustedText(s.title, maxLen: Self.untrustedTitleMax) : s.title,
            "description": foreignDescription ? Self.untrustedText(s.description, maxLen: Self.untrustedTextMax) : s.description,
            "tokens": s.tokens,
            "key_string": s.keyString,
            "source": s.source.rawValue,
            "provenance": prov,
            "essential": s.essential,
            "is_global": s.isGlobal,
            "is_custom": s.isCustom,
            "is_overridden": s.isOverridden,
            "is_disabled": s.isDisabledOnSystem
        ]
        if let cn = s.conflictNote { d["conflict_note"] = Self.untrustedText(cn, maxLen: Self.untrustedTextMax) }
        return d
    }

    private func executeSearchShortcuts(_ args: [String: Any]) -> (Bool, [String: Any]) {
        let query = ((args["query"] as? String) ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        let app = ((args["app"] as? String) ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        let category = ((args["category"] as? String) ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        let keys = ((args["keys"] as? String) ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        let globalOnly = (args["global_only"] as? Bool) ?? false
        let essentialOnly = (args["essential_only"] as? Bool) ?? false
        let includeDisabled = (args["include_disabled"] as? Bool) ?? true
        let limit = max(1, min(200, Self.intArg(args, "limit") ?? 25))

        guard let (all, activeID) = runOnMain({ ($0.allKnownShortcuts, $0.canonicalActiveAppID) }) else {
            return (false, ["ok": false, "error": "controller_unavailable"])
        }

        var filtered = all
        if globalOnly { filtered = filtered.filter(\.isGlobal) }
        if essentialOnly { filtered = filtered.filter(\.essential) }
        if !includeDisabled { filtered = filtered.filter { !$0.isDisabledOnSystem } }
        if !app.isEmpty {
            filtered = filtered.filter {
                $0.appID.localizedCaseInsensitiveContains(app) || $0.appName.localizedCaseInsensitiveContains(app)
            }
        }
        if !category.isEmpty {
            filtered = filtered.filter { $0.category.localizedCaseInsensitiveContains(category) }
        }
        if !keys.isEmpty {
            let normKeys = Self.parseChordString(keys).joined(separator: " ")
            filtered = filtered.filter {
                $0.keyString.localizedCaseInsensitiveContains(keys) ||
                (!normKeys.isEmpty && $0.keyString.localizedCaseInsensitiveContains(normKeys)) ||
                $0.tokens.joined(separator: "+").localizedCaseInsensitiveContains(keys)
            }
        }

        let matched: [ShortcutItem]
        if !query.isEmpty {
            let qLow = query.lowercased()
            let terms = qLow.split(separator: " ").map(String.init)
            matched = filtered.compactMap { it -> (ShortcutItem, Int)? in
                let hay = "\(it.title) \(it.description) \(it.appName) \(it.appID) \(it.category) \(it.keyString) \(it.keywords.joined(separator: " "))".lowercased()
                for t in terms where !hay.contains(t) { return nil }
                var sc = 10
                let tl = it.title.lowercased()
                if tl == qLow { sc += 120 }
                else if tl.hasPrefix(qLow) { sc += 80 }
                else if tl.contains(qLow) { sc += 50 }
                if it.appName.localizedCaseInsensitiveContains(qLow) { sc += 35 }
                if it.keyString.localizedCaseInsensitiveContains(qLow) { sc += 30 }
                if it.appID == activeID { sc += 20 }
                if it.essential { sc += 8 }
                return (it, sc)
            }.sorted { $0.1 > $1.1 }.map(\.0)
        } else {
            matched = filtered.sorted { a, b in
                if (a.appID == activeID) != (b.appID == activeID) { return a.appID == activeID }
                if a.essential != b.essential { return a.essential }
                return a.title.localizedCaseInsensitiveCompare(b.title) == .orderedAscending
            }
        }

        let items = matched.prefix(limit).map { serializeShortcut($0) }
        return (true, ["ok": true, "total_matches": matched.count, "returned": items.count, "query": query, "app": app, "shortcuts": items])
    }

    private func executeListApps(_ args: [String: Any]) -> (Bool, [String: Any]) {
        let includeGlobal = (args["include_global_layers"] as? Bool) ?? true
        let runningOnly = (args["running_only"] as? Bool) ?? false

        guard let (all, runningSet) = runOnMain({ ctrl -> ([ShortcutItem], Set<String>) in
            ctrl.refreshRunningApps()
            var rset = Set<String>()
            for r in ctrl.runningApps {
                rset.insert(r.id)
                if let prof = CuratedCatalog.profile(forBundleID: r.id) { rset.insert(prof.id) }
            }
            return (ctrl.allKnownShortcuts, rset)
        }) else { return (false, ["ok": false, "error": "controller_unavailable"]) }

        var byApp: [String: [ShortcutItem]] = [:]
        for it in all { byApp[it.appID, default: []].append(it) }

        var apps: [[String: Any]] = []
        var covered = Set<String>()
        for prof in CuratedCatalog.allProfiles {
            if !includeGlobal && prof.isGlobalLayer { continue }
            let isRunning = prof.isGlobalLayer || runningSet.contains(prof.id) || prof.bundleIDs.contains { runningSet.contains($0) }
            if runningOnly && !isRunning { continue }
            covered.insert(prof.id)
            let lst = byApp[prof.id] ?? []
            apps.append([
                "id": prof.id,
                "display_name": prof.displayName,
                "short_name": prof.shortName,
                "is_global_layer": prof.isGlobalLayer,
                "running": isRunning,
                "shortcut_count": lst.count,
                "essential_count": lst.filter(\.essential).count,
                "summary": prof.summary
            ])
        }
        for (aid, lst) in byApp where !covered.contains(aid) && !runningOnly {
            let first = lst[0]
            let appName = Self.untrustedText(first.appName, maxLen: Self.untrustedNameMax) // custom or live-synced: not curated text
            apps.append([
                "id": aid,
                "display_name": appName,
                "short_name": appName,
                "is_global_layer": lst.allSatisfy(\.isGlobal),
                "running": false,
                "shortcut_count": lst.count,
                "essential_count": lst.filter(\.essential).count,
                "summary": "User custom or live-synced application profile."
            ])
        }
        return (true, ["ok": true, "count": apps.count, "apps": apps])
    }

    /// Minimum time between two re-parses started through the agent API, so a caller looping
    /// keysight_audit_conflicts cannot keep the main thread busy rebuilding the catalog.
    static let auditRefreshInterval: TimeInterval = 30
    /// When the last API-triggered re-parse ran (guarded by stateLock).
    private var lastAuditRefresh = Date.distantPast

    /// True (and records the time) when an API-triggered re-parse may run now.
    func claimAuditRefresh() -> Bool {
        stateLock.lock()
        defer { stateLock.unlock() }
        let now = Date()
        guard now.timeIntervalSince(lastAuditRefresh) >= Self.auditRefreshInterval else { return false }
        lastAuditRefresh = now
        return true
    }

    /// The conflict audit. With `refresh: false` (GET /api/v1/conflicts, keysight://conflicts) it only reads the
    /// live catalog; the keysight_audit_conflicts tool re-parses first, at most once per auditRefreshInterval.
    private func executeAuditConflicts(_ args: [String: Any], refresh: Bool = true) -> (Bool, [String: Any]) {
        let appFilter = ((args["app"] as? String) ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        let conflictsOnly = (args["conflicts_only"] as? Bool) ?? false
        let includeErg = (args["include_ergonomic_suggestions"] as? Bool) ?? true

        // Parse on this server thread (cached per source); the main actor only merges the result.
        let fresh: LiveConfigParser.LiveSyncResult? = (refresh && claimAuditRefresh()) ? LiveConfigParser.shared.parseAll() : nil
        guard let (audits, all) = runOnMain({ ctrl -> ([HotkeyAuditEntry], [ShortcutItem]) in
            if let fresh { ctrl.applyLiveConfig(fresh) }
            return (ctrl.auditEntries, ctrl.allKnownShortcuts)
        }) else { return (false, ["ok": false, "error": "controller_unavailable"]) }

        var combined = audits
        // Also detect per-app duplicate chords
        var byApp: [String: [ShortcutItem]] = [:]
        for it in all where !it.isGlobal && !it.isDisabledOnSystem { byApp[it.appID, default: []].append(it) }
        for (_, items) in byApp {
            var byChord: [String: [ShortcutItem]] = [:]
            for it in items {
                let chords = it.playableChords
                guard chords.count <= 2 else { continue }
                for ch in chords where !ch.modifiers.isEmpty {
                    let k = "\(ch.modifiers.rawValue):\(ch.key.uppercased())"
                    if !(byChord[k]?.contains(where: { $0.id == it.id }) ?? false) {
                        byChord[k, default: []].append(it)
                    }
                }
            }
            for (_, grp) in byChord where grp.count > 1 {
                let names = grp.map(\.title).joined(separator: " vs ")
                combined.append(HotkeyAuditEntry(
                    chord: grp[0].keyString,
                    owner: "\(grp[0].appName): \(names)",
                    status: "APP SHADOW",
                    scope: grp[0].appName,
                    notes: "Multiple active shortcuts inside \(grp[0].appName) share chord (\(grp[0].keyString)).",
                    isConflict: true
                ))
            }
        }

        if !appFilter.isEmpty {
            combined = combined.filter {
                $0.owner.localizedCaseInsensitiveContains(appFilter) || $0.scope.localizedCaseInsensitiveContains(appFilter)
            }
        }
        if conflictsOnly { combined = combined.filter(\.isConflict) }

        var suggestions: [[String: Any]] = []
        if includeErg {
            if all.filter(\.isCustom).isEmpty {
                suggestions.append(["area": "custom_shortcuts", "suggestion": "No custom shortcuts saved yet. Use keysight_custom_shortcuts(action='upsert') to index personal macros."])
            }
            if combined.filter(\.isConflict).isEmpty {
                suggestions.append(["area": "conflict_hygiene", "suggestion": "Zero cross-layer chord collisions detected."])
            }
        }

        let entriesOut: [[String: Any]] = combined.map { e in
            ["chord": e.chord, "owner": Self.untrustedText(e.owner, maxLen: Self.untrustedTextMax), "status": e.status,
             "scope": Self.untrustedText(e.scope, maxLen: Self.untrustedTitleMax),
             "notes": Self.untrustedText(e.notes, maxLen: Self.untrustedTextMax), "is_conflict": e.isConflict]
        }
        return (true, [
            "ok": true,
            "total_entries": entriesOut.count,
            "conflicts_count": combined.filter(\.isConflict).count,
            "entries": entriesOut,
            "ergonomic_suggestions": suggestions
        ])
    }

    private func executeOverlay(_ args: [String: Any]) -> (Bool, [String: Any]) {
        let action = ((args["action"] as? String) ?? "toggle").lowercased()
        let app = (args["app"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines)
        let query = args["query"] as? String
        let scopeStr = (args["scope"] as? String)?.lowercased()

        let parsedScope: HUDScope?
        switch scopeStr {
        case "active_app", "activeapp": parsedScope = .activeApp
        case "active_plus", "activeplus": parsedScope = .activePlus
        case "global_only", "globalonly": parsedScope = .globalOnly
        case "live_menus", "livemenus": parsedScope = .liveMenus
        case "all_apps", "allapps": parsedScope = .allApps
        case "practicing": parsedScope = .practicing
        case "missed": parsedScope = .missed
        case "audit_conflicts", "auditconflicts": parsedScope = .auditConflicts
        default: parsedScope = nil
        }

        guard let res = runOnMain({ ctrl -> (Bool, [String: Any]) in
            var scope = parsedScope
            if let a = app, !a.isEmpty {
                let prof = CuratedCatalog.allProfiles.first {
                    $0.id.caseInsensitiveCompare(a) == .orderedSame ||
                    $0.displayName.localizedCaseInsensitiveContains(a) ||
                    $0.shortName.caseInsensitiveCompare(a) == .orderedSame
                }
                ctrl.selectedAppFilterID = prof?.id ?? a
                if scope == nil { scope = .allApps }
            }
            switch action {
            case "show": ctrl.toggleHUD(forceOpen: true, scope: scope, initialQuery: query)
            case "hide": ctrl.hideHUD()
            case "toggle": ctrl.toggleHUD(forceOpen: false, scope: scope, initialQuery: query)
            case "filter": ctrl.toggleHUD(forceOpen: true, scope: scope ?? .allApps, initialQuery: query ?? "")
            case "xray": ctrl.toggleXRay()
            case "strip": ctrl.togglePinnedStrip()
            default:
                return (false, ["ok": false, "error": "invalid_action", "action": action])
            }
            return (true, [
                "ok": true,
                "action": action,
                "hud_visible": ctrl.isHUDVisible,
                "scope": ctrl.hudScope.rawValue,
                "selected_app_filter": ctrl.selectedAppFilterID ?? "",
                // Echo only the query this call set: the HUD's own search box holds what the user typed.
                "search_query": query ?? "",
                "xray_active": ctrl.isXRayActive,
                "pinned_strip_visible": ctrl.isPinnedStripVisible
            ])
        }) else { return (false, ["ok": false, "error": "controller_unavailable"]) }

        if res.0 { broadcastSSE(event: "overlay", payload: res.1) }
        return res
    }

    private func executeCustomShortcuts(_ args: [String: Any]) -> (Bool, [String: Any]) {
        let action = ((args["action"] as? String) ?? "list").lowercased()
        switch action {
        case "list", "export":
            let list = runOnMain { $0.state.customShortcuts } ?? KeySightSharedConfig.loadCustomShortcuts()
            return (true, [
                "ok": true,
                "action": action,
                "path": KeySightSharedConfig.customShortcutsURL.path,
                "count": list.count,
                "shortcuts": list.map { serializeShortcut($0) }
            ])

        case "upsert":
            let title = ((args["title"] as? String) ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            guard !title.isEmpty else { return (false, ["ok": false, "error": "missing_title"]) }
            let tokens = Self.parseTokensArg(args["tokens"] ?? args["keys"])
            guard !tokens.isEmpty else { return (false, ["ok": false, "error": "missing_tokens"]) }
            let id = ((args["id"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines)).flatMap { $0.isEmpty ? nil : $0 } ?? "custom.\(UUID().uuidString.prefix(8))"
            let appID = ((args["app_id"] as? String) ?? "layer.custom").trimmingCharacters(in: .whitespacesAndNewlines)
            let appName = ((args["app_name"] as? String) ?? appID).trimmingCharacters(in: .whitespacesAndNewlines)
            let cat = ((args["category"] as? String) ?? "Custom").trimmingCharacters(in: .whitespacesAndNewlines)
            let desc = ((args["description"] as? String) ?? "Custom user shortcut.").trimmingCharacters(in: .whitespacesAndNewlines)
            let isGlobal = (args["is_global"] as? Bool) ?? appID.lowercased().hasPrefix("layer.")
            let kws = (args["keywords"] as? [String]) ?? [title.lowercased(), appName.lowercased(), "custom"]

            let item = ShortcutItem(id: id, appID: appID, appName: appName, category: cat, title: title, description: desc, tokens: tokens, source: .custom, essential: false, isGlobal: isGlobal, keywords: kws, isCustom: true)
            // custom_shortcuts.json is written first; the app's list changes only when that write succeeded.
            let (created, total, written) = runOnMain { ctrl -> (Bool, Int, Bool) in
                var list = ctrl.state.customShortcuts
                var isNew = true
                if let idx = list.firstIndex(where: { $0.id.caseInsensitiveCompare(id) == .orderedSame }) {
                    list[idx] = item
                    isNew = false
                } else {
                    list.append(item)
                }
                guard KeySightSharedConfig.saveCustomShortcuts(list) else { return (isNew, ctrl.state.customShortcuts.count, false) }
                ctrl.state.customShortcuts = list
                ctrl.rebuildCatalog()
                ctrl.saveState()
                return (isNew, list.count, true)
            } ?? (true, 1, false)
            guard written else { return (false, Self.customShortcutsWriteFailed) }
            broadcastSSE(event: "custom_shortcuts", payload: ["action": "upsert", "id": id, "count": total])
            return (true, ["ok": true, "created": created, "shortcut": serializeShortcut(item), "total_custom": total])

        case "delete":
            let id = ((args["id"] as? String) ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            guard !id.isEmpty else { return (false, ["ok": false, "error": "missing_id"]) }
            let result = runOnMain { ctrl -> (Bool, Int, Bool) in
                let before = ctrl.state.customShortcuts.count
                // Matches ids case-insensitively, like upsert. custom_shortcuts.json is written first, and the
                // app's list changes only when that write succeeded (the controller then writes it again).
                let matches = ctrl.state.customShortcuts.filter { $0.id.caseInsensitiveCompare(id) == .orderedSame }.map(\.id)
                guard !matches.isEmpty else { return (false, before, true) }
                let remaining = ctrl.state.customShortcuts.filter { $0.id.caseInsensitiveCompare(id) != .orderedSame }
                guard KeySightSharedConfig.saveCustomShortcuts(remaining, deletedIDs: matches) else { return (false, before, false) }
                for match in matches { ctrl.deleteCustomShortcut(match) }
                return (ctrl.state.customShortcuts.count < before, ctrl.state.customShortcuts.count, true)
            } ?? (false, 0, true)
            guard result.2 else { return (false, Self.customShortcutsWriteFailed) }
            guard result.0 else { return (false, ["ok": false, "error": "not_found", "id": id]) }
            broadcastSSE(event: "custom_shortcuts", payload: ["action": "delete", "id": id, "count": result.1])
            return (true, ["ok": true, "deleted": id, "remaining_custom": result.1])

        case "import":
            guard let arr = args["shortcuts"] as? [[String: Any]] else {
                return (false, ["ok": false, "error": "missing_shortcuts_array"])
            }
            let merge = (args["merge"] as? Bool) ?? true
            let res = runOnMain { ctrl -> (Int, Int, Bool) in
                let previous = ctrl.state.customShortcuts
                let previousIDs = previous.map(\.id)
                if !merge { ctrl.state.customShortcuts.removeAll() }
                var count = 0
                for dict in arr {
                    guard let title = dict["title"] as? String, !title.isEmpty else { continue }
                    let toks = Self.parseTokensArg(dict["tokens"] ?? dict["keys"])
                    guard !toks.isEmpty else { continue }
                    let id = (dict["id"] as? String) ?? "custom.\(UUID().uuidString.prefix(8))"
                    let appID = (dict["app_id"] as? String) ?? "layer.custom"
                    let appName = (dict["app_name"] as? String) ?? appID
                    let item = ShortcutItem(
                        id: id, appID: appID, appName: appName,
                        category: (dict["category"] as? String) ?? "Custom",
                        title: title, description: (dict["description"] as? String) ?? "Imported custom shortcut.",
                        tokens: toks, source: .custom, isGlobal: (dict["is_global"] as? Bool) ?? false,
                        keywords: (dict["keywords"] as? [String]) ?? [], isCustom: true
                    )
                    if let idx = ctrl.state.customShortcuts.firstIndex(where: { $0.id.caseInsensitiveCompare(id) == .orderedSame }) {
                        ctrl.state.customShortcuts[idx] = item
                    } else {
                        ctrl.state.customShortcuts.append(item)
                    }
                    count += 1
                }
                // A replacing import (merge: false) deletes the old entries; record them so they stay deleted.
                // When custom_shortcuts.json cannot be written, the app's list is put back as it was.
                guard KeySightSharedConfig.saveCustomShortcuts(ctrl.state.customShortcuts, deletedIDs: merge ? [] : previousIDs) else {
                    ctrl.state.customShortcuts = previous
                    return (0, previous.count, false)
                }
                ctrl.rebuildCatalog()
                ctrl.saveState()
                return (count, ctrl.state.customShortcuts.count, true)
            } ?? (0, 0, false)
            guard res.2 else { return (false, Self.customShortcutsWriteFailed) }
            return (true, ["ok": true, "imported": res.0, "total_custom": res.1, "merge": merge])

        default:
            return (false, ["ok": false, "error": "invalid_action", "action": action])
        }
    }

    static var customShortcutsWriteFailed: [String: Any] {
        ["ok": false, "error": "custom_shortcuts_write_failed",
         "hint": "~/.config/keysight/custom_shortcuts.json could not be written (locked, read-only or disk full); nothing was changed."]
    }

    static var trainerStatsWriteFailed: [String: Any] {
        ["ok": false, "error": "trainer_stats_write_failed",
         "hint": "~/.config/keysight/trainer_stats.json could not be written (locked, read-only or disk full); the result was not saved there."]
    }

    private func executeTrainer(_ args: [String: Any]) -> (Bool, [String: Any]) {
        let action = ((args["action"] as? String) ?? "stats").lowercased()
        let appFilter = ((args["app"] as? String) ?? "").trimmingCharacters(in: .whitespacesAndNewlines)

        guard let out = runOnMain({ ctrl -> (Bool, [String: Any]) in
            var pool = ctrl.allKnownShortcuts.filter { !$0.isDisabledOnSystem && !$0.tokens.isEmpty }
            if !appFilter.isEmpty {
                pool = pool.filter { $0.appID.localizedCaseInsensitiveContains(appFilter) || $0.appName.localizedCaseInsensitiveContains(appFilter) }
                // Never fall back to the whole deck for an app that matches nothing: a typo would make
                // reset_deck wipe every card while reporting a scoped reset.
                if pool.isEmpty {
                    return (false, ["ok": false, "error": "app_not_found", "app": appFilter,
                                    "hint": "No shortcut matches this app id or name. Call keysight_list_apps for the exact names."])
                }
            }

            switch action {
            case "stats":
                let tc = ctrl.state.cards.values.reduce(0) { $0 + $1.totalCorrect }
                let tw = ctrl.state.cards.values.reduce(0) { $0 + $1.totalWrong }
                let acc = (tc + tw) > 0 ? (Double(tc) * 1000.0 / Double(tc + tw)).rounded() / 10.0 : 100.0
                let due = pool.filter { ctrl.state.cards[$0.id]?.isDue ?? true }.count
                return (true, [
                    "ok": true, "action": "stats", "deck_size": pool.count,
                    "tracked_cards": ctrl.state.cards.count, "due_cards": due,
                    "mastered_count": ctrl.state.masteredIDs.count, "pinned_count": ctrl.state.pinnedIDs.count,
                    "total_correct": tc, "total_wrong": tw, "accuracy_pct": acc,
                    "live_uses": ctrl.state.totalShortcutsUsedLive, "mouse_misses": ctrl.state.totalMouseMissesCaught,
                    "daily_streak_days": ctrl.state.dailyStreakDays
                ])

            case "next_card":
                guard !pool.isEmpty else { return (false, ["ok": false, "error": "empty_deck"]) }
                let mSet = Set(ctrl.state.masteredIDs)
                let pSet = Set(ctrl.state.pinnedIDs)
                let ranked = pool.sorted { a, b in
                    let ca = ctrl.state.cards[a.id] ?? SM2CardState()
                    let cb = ctrl.state.cards[b.id] ?? SM2CardState()
                    let sa = (ca.mouseMisses * 40) + (ca.isDue ? 20 : 0) + (pSet.contains(a.id) ? 18 : 0) + (!mSet.contains(a.id) ? 12 : 0) + (a.essential ? 6 : 0)
                    let sb = (cb.mouseMisses * 40) + (cb.isDue ? 20 : 0) + (pSet.contains(b.id) ? 18 : 0) + (!mSet.contains(b.id) ? 12 : 0) + (b.essential ? 6 : 0)
                    return sa > sb
                }
                let chosen = ranked[0]
                let distractors = Array(pool.filter { $0.id != chosen.id && $0.keyString != chosen.keyString }.prefix(3))
                let choices: [[String: Any]] = (distractors + [chosen]).sorted { $0.id < $1.id }.map {
                    ["shortcut_id": $0.id, "key_string": $0.keyString, "tokens": $0.tokens]
                }
                let card = ctrl.state.cards[chosen.id] ?? SM2CardState()
                return (true, [
                    "ok": true, "action": "next_card",
                    "card": [
                        "shortcut_id": chosen.id, "app_id": chosen.appID,
                        "app_name": Self.untrustedText(chosen.appName, maxLen: Self.untrustedNameMax),
                        "category": Self.untrustedText(chosen.category, maxLen: Self.untrustedNameMax),
                        "title": Self.untrustedText(chosen.title, maxLen: Self.untrustedTitleMax),
                        "description": Self.untrustedText(chosen.description, maxLen: Self.untrustedTextMax),
                        "provenance": Self.provenance(chosen),
                        "essential": chosen.essential, "repetitions": card.repetitions, "streak": card.streak,
                        "ease_factor": (card.easeFactor * 100).rounded() / 100
                    ],
                    "choices": choices
                ])

            case "submit_answer":
                let sid = ((args["shortcut_id"] as? String) ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
                guard !sid.isEmpty else { return (false, ["ok": false, "error": "missing_shortcut_id"]) }
                guard let target = pool.first(where: { $0.id.caseInsensitiveCompare(sid) == .orderedSame }) else {
                    return (false, ["ok": false, "error": "shortcut_not_found", "shortcut_id": sid])
                }
                let expCorrect = args["correct"] as? Bool
                let expQuality = Self.intArg(args, "quality")
                let reactionMs = args["reaction_ms"] as? Double
                let isCorrect: Bool
                if let c = expCorrect { isCorrect = c }
                else if let ans = args["answer"] {
                    let toks = Self.parseTokensArg(ans)
                    isCorrect = toks.joined(separator: " ").caseInsensitiveCompare(target.keyString) == .orderedSame ||
                                toks.joined(separator: "+").caseInsensitiveCompare(target.tokens.joined(separator: "+")) == .orderedSame
                } else if let q = expQuality { isCorrect = q >= 3 }
                else { return (false, ["ok": false, "error": "missing_answer"]) }

                let quality = expQuality ?? (isCorrect ? ((reactionMs ?? 3000) < 2500 ? 5 : 4) : 1)
                var card = ctrl.state.cards[target.id] ?? SM2CardState()
                card.recordDrill(quality: quality, reactionMs: reactionMs)
                ctrl.state.cards[target.id] = card
                ctrl.state.recordActivityDay()
                var newlyMastered = false
                if isCorrect && card.streak >= 3 && !ctrl.state.masteredIDs.contains(target.id) {
                    ctrl.state.masteredIDs.append(target.id)
                    newlyMastered = true
                }
                ctrl.saveState()
                // state.json is the app's own store; trainer_stats.json is the copy agents and the CLI read.
                guard KeySightSharedConfig.saveTrainerStats(from: ctrl.state, sessionRight: ctrl.arenaSessionRight, sessionTotal: ctrl.arenaSessionTotal, sessionStreak: ctrl.arenaSessionStreak) else {
                    return (false, Self.trainerStatsWriteFailed)
                }
                return (true, [
                    "ok": true, "action": "submit_answer", "shortcut_id": target.id, "correct": isCorrect,
                    "quality": quality, "expected_tokens": target.tokens, "expected_key_string": target.keyString,
                    "newly_mastered": newlyMastered,
                    "card": [
                        "repetitions": card.repetitions, "interval_days": card.intervalDays,
                        "ease_factor": (card.easeFactor * 100).rounded() / 100, "streak": card.streak,
                        "next_review_utc": ISO8601DateFormatter().string(from: card.nextReviewDate),
                        "mastery_score": (card.masteryScore * 100).rounded() / 100
                    ]
                ])

            case "reset_deck":
                if appFilter.isEmpty && KeySightSharedConfig.strictBool(args["confirm"]) != true {
                    return (false, ["ok": false, "error": "confirmation_required",
                                    "hint": "reset_deck without 'app' clears the whole deck. Pass confirm=true to do that, or 'app' to reset one app."])
                }
                if !appFilter.isEmpty {
                    let ids = Set(pool.map(\.id))
                    for id in ids { ctrl.state.cards.removeValue(forKey: id) }
                    ctrl.state.masteredIDs.removeAll { ids.contains($0) }
                } else {
                    ctrl.state.cards.removeAll()
                    ctrl.state.masteredIDs.removeAll()
                }
                ctrl.saveState()
                guard KeySightSharedConfig.saveTrainerStats(from: ctrl.state, sessionRight: 0, sessionTotal: 0, sessionStreak: 0) else {
                    return (false, Self.trainerStatsWriteFailed)
                }
                return (true, ["ok": true, "action": "reset_deck", "scope": appFilter.isEmpty ? "all" : appFilter, "remaining_cards": ctrl.state.cards.count])

            default:
                return (false, ["ok": false, "error": "invalid_action", "action": action])
            }
        }) else { return (false, ["ok": false, "error": "controller_unavailable"]) }
        return out
    }

    private func executeKeychron(_ args: [String: Any]) -> (Bool, [String: Any]) {
        let action = ((args["action"] as? String) ?? "status").lowercased()
        let cfg = KeySightSharedConfig.loadConfig()
        let flashAllowed = KeySightSharedConfig.isHardwareFlashAllowed(cfg: cfg)
        let liveSnap = runOnMain { $0.keychronSnapshot } ?? nil
        var profile = KeySightSharedConfig.loadKeychronProfiles()
        let layerNames = ["L0: Mac Base", "L1: Mac Fn", "L2: Win Base", "L3: Win Fn", "L4: Custom 1", "L5: Custom 2", "L6: Custom 3", "L7: Custom 4"]

        switch action {
        case "status":
            return (true, [
                "ok": true,
                "connected": liveSnap != nil,
                "product_name": liveSnap?.productName ?? (profile["product_name"] as? String) ?? "Keychron Q12 HE",
                "vendor_id": String(format: "0x%04X", liveSnap?.vendorID ?? 0x3434),
                "product_id": String(format: "0x%04X", liveSnap?.productID ?? 0x0BC0),
                "via_protocol_version": liveSnap?.viaProtocolVersion ?? 12,
                "layer_count": liveSnap?.layerCount ?? 8,
                "macro_count": liveSnap?.macroCount ?? 16,
                "hardware_flash_enabled": flashAllowed,
                "profiles_path": KeySightSharedConfig.keychronProfilesURL.path
            ])

        case "list_layers":
            let count = liveSnap?.layerCount ?? 8
            let savedLayers = profile["layers"] as? [[String: Any]] ?? []
            var layersOut: [[String: Any]] = []
            for l in 0..<count {
                let lname = l < layerNames.count ? layerNames[l] : "Layer \(l)"
                var remapped: [[String: Any]] = []
                if let snap = liveSnap {
                    for phys in QMKKeycodeCodec.q12HELayout {
                        let code = snap.keycode(layer: l, row: phys.row, col: phys.col)
                        let fac = phys.factoryCode(forLayer: l)
                        if code != fac && code != 0x0000 && code != 0x0001 {
                            let dec = QMKKeycodeCodec.decode(code)
                            remapped.append(["key": phys.id, "legend": phys.physicalLegend, "row": phys.row, "col": phys.col, "code": String(format: "0x%04X", code), "label": dec.shortLabel, "name": dec.fullName])
                        }
                    }
                } else if l < savedLayers.count, let bMap = savedLayers[l]["bindings"] as? [String: String] {
                    for (k, rawCode) in bMap.sorted(by: { $0.key < $1.key }) {
                        let code = Self.parseHexKeycode(rawCode) ?? 0
                        let dec = QMKKeycodeCodec.decode(code)
                        remapped.append(["key": k, "code": String(format: "0x%04X", code), "label": dec.shortLabel, "name": dec.fullName])
                    }
                }
                let cw = (liveSnap != nil && l < liveSnap!.encodersCW.count) ? liveSnap!.encodersCW[l] : 0x00A9
                let ccw = (liveSnap != nil && l < liveSnap!.encodersCCW.count) ? liveSnap!.encodersCCW[l] : 0x00AA
                layersOut.append([
                    "layer": l, "name": lname, "source": liveSnap != nil ? "live_eeprom" : "saved_profile",
                    "custom_bindings_count": remapped.count, "custom_bindings": remapped,
                    "encoder_cw": ["code": String(format: "0x%04X", cw), "label": QMKKeycodeCodec.decode(cw).shortLabel],
                    "encoder_ccw": ["code": String(format: "0x%04X", ccw), "label": QMKKeycodeCodec.decode(ccw).shortLabel]
                ])
            }
            return (true, ["ok": true, "connected": liveSnap != nil, "layers": layersOut])

        case "set_layer_binding":
            // Default layer: this host's base layer (L0 Mac Base here, L2 Win Base on Windows), as spec/ says.
            let layer = max(0, min(7, Self.intArg(args, "layer") ?? 0))
            // encoder_direction is "cw", "ccw" or absent; anything else is refused before anything is written.
            var encDir: String? = nil
            if let rawDir = args["encoder_direction"], !(rawDir is NSNull) {
                let d = (rawDir as? String)?.trimmingCharacters(in: .whitespaces).lowercased() ?? "?"
                guard d.isEmpty || d == "cw" || d == "ccw" else {
                    return (false, ["ok": false, "error": "invalid_encoder_direction",
                                    "hint": "encoder_direction must be 'cw' or 'ccw'; omit it to bind a key (row/col or key)."])
                }
                encDir = d.isEmpty ? nil : d
            }
            let rawKc = (args["keycode"] as? String) ?? (Self.intArg(args, "keycode").map { String($0) } ?? "")
            guard !rawKc.isEmpty else { return (false, ["ok": false, "error": "missing_keycode"]) }

            var codeOpt = Self.parseHexKeycode(rawKc)
            if codeOpt == nil {
                let toks = Self.parseChordString(rawKc)
                let chords = KeyCodeMap.parseChords(from: toks)
                if let first = chords.first { codeOpt = QMKKeycodeCodec.encode(chord: first) }
            }
            guard let code = codeOpt else { return (false, ["ok": false, "error": "invalid_keycode", "raw": rawKc]) }
            guard QMKKeycodeCodec.isAgentSafeKeycode(code) else {
                return (false, [
                    "ok": false,
                    "error": "keycode_not_allowed",
                    "keycode": String(format: "0x%04X", code),
                    "hint": "Agents may bind basic HID keys (incl. media and modifiers), modifier chords, mod-tap/layer-tap, layer switching and macros M0-M15 only. Bootloader, EEPROM, lighting, wireless and vendor keycodes must be set by the user in Keychron Studio."
                ])
            }
            let dec = QMKKeycodeCodec.decode(code)
            let flashEeprom = (args["flash_eeprom"] as? Bool) ?? false
            if flashEeprom && !flashAllowed {
                return (false, [
                    "ok": false,
                    "error": "hardware_flash_disabled",
                    "hint": "USB EEPROM writes are off. Only the user can turn them on, by editing agent_allow_hardware_flash in ~/.config/keysight/config.json (this API cannot change it); each flash is then confirmed on screen. Omit flash_eeprom to save to keychron_profiles.json."
                ])
            }

            var row = Self.intArg(args, "row") ?? -1
            var col = Self.intArg(args, "col") ?? -1
            if encDir == nil {
                if (row < 0 || col < 0), let keyRef = (args["key"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines), !keyRef.isEmpty {
                    if let phys = QMKKeycodeCodec.q12HELayout.first(where: { $0.id.caseInsensitiveCompare(keyRef) == .orderedSame || $0.physicalLegend.caseInsensitiveCompare(keyRef) == .orderedSame }) {
                        row = phys.row; col = phys.col
                    }
                }
                guard row >= 0, row < QMKKeycodeCodec.matrixRows, col >= 0, col < QMKKeycodeCodec.matrixCols else {
                    return (false, ["ok": false, "error": "invalid_key_position"])
                }
            }

            // Every EEPROM write needs the user's on-screen approval (default deny, auto-deny on timeout).
            // Asked before anything is saved, so a declined request changes nothing.
            if flashEeprom && controller != nil {
                let flashTarget: String
                if let ed = encDir {
                    flashTarget = "Layer \(layer), rotary encoder \(ed == "cw" ? "clockwise" : "counter-clockwise")"
                } else {
                    flashTarget = "Layer \(layer), key r\(row)c\(col)"
                }
                if let denyReason = confirmHardwareFlash(target: flashTarget, keycodeHex: String(format: "0x%04X", code), keycodeName: dec.fullName) {
                    return (false, [
                        "ok": false,
                        "error": denyReason,
                        "hint": "The user did not approve this EEPROM write on screen, so nothing was saved or flashed. Omit flash_eeprom to save to keychron_profiles.json only."
                    ])
                }
            }

            var layersArr = (profile["layers"] as? [[String: Any]]) ?? []
            while layersArr.count <= layer {
                let idx = layersArr.count
                layersArr.append(["index": idx, "name": idx < layerNames.count ? layerNames[idx] : "Layer \(idx)", "bindings": [String: String](), "encoder_cw": "0x00A9", "encoder_ccw": "0x00AA"])
            }
            var layerObj = layersArr[layer]
            let slotLabel: String
            if let ed = encDir {
                layerObj[ed == "cw" ? "encoder_cw" : "encoder_ccw"] = String(format: "0x%04X", code)
                slotLabel = "encoder_\(ed)"
            } else {
                var bMap = (layerObj["bindings"] as? [String: String]) ?? [:]
                slotLabel = "r\(row)c\(col)"
                bMap[slotLabel] = String(format: "0x%04X", code)
                layerObj["bindings"] = bMap
            }
            layersArr[layer] = layerObj
            profile["layers"] = layersArr
            profile["updated_utc"] = ISO8601DateFormatter().string(from: Date())
            guard KeySightSharedConfig.saveJSONObject(profile, to: KeySightSharedConfig.keychronProfilesURL) else {
                return (false, ["ok": false, "error": "profile_write_failed", "hint": "keychron_profiles.json could not be written; nothing was saved or flashed."])
            }

            var flashed = false
            var flashPending = false
            var msg = "Saved to keychron_profiles.json (EEPROM flashing needs flash_eeprom=true, the user-set agent_allow_hardware_flash opt-in and an on-screen confirmation)."
            if flashEeprom, let ctrl = controller {
                // The completion runs on the main queue after the HID work (pre-write backup read, write,
                // readback, full re-read), so its result is handed over through a locked box, never captured vars.
                let sem = DispatchSemaphore(value: 0)
                let box = FlashResultBox()
                if let ed = encDir {
                    ctrl.keychronEngine.writeEncoder(layer: layer, clockwise: ed == "cw", keycode: code) { res in
                        switch res {
                        case .success: box.set(flashed: true, message: "Flashed encoder \(ed.uppercased()) to Q12 HE EEPROM.")
                        case .failure(let err): box.set(flashed: false, message: err.localizedDescription)
                        }
                        sem.signal()
                    }
                } else {
                    ctrl.keychronEngine.writeKeycode(layer: layer, row: row, col: col, keycode: code) { res in
                        switch res {
                        case .success: box.set(flashed: true, message: "Flashed 0x\(String(format: "%04X", code)) to L\(layer) (\(row),\(col)) & verified.")
                        case .failure(let err): box.set(flashed: false, message: err.localizedDescription)
                        }
                        sem.signal()
                    }
                }
                if sem.wait(timeout: .now() + Self.hardwareFlashWaitSeconds) == .timedOut {
                    flashPending = true
                    msg = "Saved to keychron_profiles.json; the EEPROM write is still running and its result is not known yet. Check keysight_keychron(action=\"status\") in a few seconds before retrying."
                } else if let result = box.get() {
                    flashed = result.flashed
                    msg = result.message
                }
            }

            return (true, [
                "ok": true, "layer": layer, "slot": slotLabel,
                "keycode": String(format: "0x%04X", code), "decoded_label": dec.shortLabel, "decoded_name": dec.fullName,
                "saved_profile": KeySightSharedConfig.keychronProfilesURL.path,
                "flashed_eeprom": flashed, "flash_pending": flashPending, "message": msg
            ])

        case "export_profile":
            KeySightSharedConfig.ensurePrivateDirectory(KeySightSharedConfig.keychronBackupsDir)
            let df = DateFormatter(); df.locale = Locale(identifier: "en_US_POSIX"); df.dateFormat = "yyyy-MM-dd_HH-mm-ss"
            let outURL = KeySightSharedConfig.keychronBackupsDir.appendingPathComponent("keychron_profile_\(df.string(from: Date())).json")
            // Macro text (often typed secrets) never leaves through the agent API: the export keeps the layers,
            // encoders and macro count only. Full backups stay in Keychron Studio.
            // (Any spelling of the key, as in the Python and C# servers: keychron_profiles.json is shared.)
            // Like Windows: a connected keyboard exports its live firmware snapshot, otherwise the saved profile.
            let liveObj = liveSnap.flatMap { Self.snapshotJSONObject($0) }
            let source = liveObj != nil ? "live_eeprom" : "saved_profile"
            let exported = (liveObj ?? profile).filter { $0.key.lowercased() != "macros" }
            guard KeySightSharedConfig.saveJSONObject(exported, to: outURL) else {
                return (false, ["ok": false, "error": "export_write_failed", "hint": "The export file could not be written to keychron-backups."])
            }
            return (true, ["ok": true, "source": source, "export_path": outURL.path,
                           "macros_omitted": true, "profile": exported])

        default:
            return (false, ["ok": false, "error": "invalid_action", "action": action])
        }
    }

    /// Shows a modal, floating alert on the main thread and returns `nil` only when the user explicitly
    /// clicks "Allow This Flash". Return (default button) and the timeout deny; a second request while
    /// one prompt is open is refused instead of stacking alerts. Returns the deny reason otherwise.
    private func confirmHardwareFlash(target: String, keycodeHex: String, keycodeName: String) -> String? {
        guard controller != nil else { return "hardware_flash_confirmation_unavailable" }
        guard flashConfirmLock.try() else { return "hardware_flash_confirmation_pending" }
        defer { flashConfirmLock.unlock() }

        let ask: () -> Bool = {
            MainActor.assumeIsolated { () -> Bool in
                let alert = NSAlert()
                alert.alertStyle = .warning
                alert.messageText = "Allow an AI agent to flash your keyboard?"
                alert.informativeText = "Target: \(target)\nNew binding: \(keycodeName) (\(keycodeHex))\n\nThe change is stored on the keyboard itself and follows it to every computer. Allow it only if you asked for this change. This prompt closes without flashing after \(Int(Self.flashConfirmTimeout)) seconds."
                alert.addButton(withTitle: "Don't Allow")      // first button: default (Return)
                let allowButton = alert.addButton(withTitle: "Allow This Flash")
                allowButton.keyEquivalent = ""                  // never triggered from the keyboard by accident
                alert.window.level = .floating

                let timer = Timer(timeInterval: Self.flashConfirmTimeout, repeats: false) { _ in
                    MainActor.assumeIsolated { NSApp.abortModal() }
                }
                RunLoop.main.add(timer, forMode: .modalPanel)
                NSApp.activate(ignoringOtherApps: true)
                let response = alert.runModal()
                timer.invalidate()
                return response == .alertSecondButtonReturn
            }
        }
        let approved = Thread.isMainThread ? ask() : DispatchQueue.main.sync(execute: ask)
        return approved ? nil : "hardware_flash_declined"
    }

    private func executeConfig(_ args: [String: Any]) -> (Bool, [String: Any]) {
        let action = ((args["action"] as? String) ?? "get").lowercased()
        var cfg = KeySightSharedConfig.loadConfig()

        if action == "get" {
            overlayLiveSettings(into: &cfg)
            return (true, ["ok": true, "config": KeySightSharedConfig.redactConfig(cfg)])
        }

        if action == "set" {
            if let cfgError = KeySightSharedConfig.configError(cfg) {
                return (false, Self.configUnreadablePayload(cfgError))
            }
            let values = (args["values"] as? [String: Any]) ?? args
            var applied: [String: Any] = [:]
            var rejected: Set<String> = []
            for (k, v) in values {
                let kl = k.lowercased()
                if kl == "action" || kl == "values" { continue }
                // agent_* guardrails (and unknown keys) are never writable through the agent API
                guard KeySightSharedConfig.isAgentWritableConfigKey(kl) else {
                    rejected.insert(kl)
                    continue
                }
                // Wrong JSON type for the key (per spec/config.schema.json): rejected, never stored.
                guard let stored = KeySightSharedConfig.validatedConfigValue(key: kl, value: v) else {
                    rejected.insert(kl)
                    continue
                }
                cfg[kl] = stored
                applied[kl] = stored
            }
            // `applied` lists every key saved to config.json. Those this app does not use live (theme, hotkeys,
            // Windows-only peek keys) are also listed in `ignored`, so an agent knows nothing visible changed.
            let ignored = applied.keys.filter { !Self.liveConfigKeys.contains($0) }
            if !applied.isEmpty {
                guard KeySightSharedConfig.saveConfig(cfg) else {
                    if let nowError = KeySightSharedConfig.configError(KeySightSharedConfig.loadConfig()) {
                        return (false, Self.configUnreadablePayload(nowError))
                    }
                    return (false, ["ok": false, "error": "config_write_failed", "hint": "config.json could not be written; nothing was changed."])
                }
                // Only the keys in this request touch the settings. The user's other preferences live in
                // state.json and must not be reset to whatever config.json (usually the defaults) holds.
                let changes = applied
                runOnMain { ctrl in
                    ctrl.updateSettings { s in Self.applyConfigValues(changes, to: &s) }
                }
                broadcastSSE(event: "config", payload: ["applied": applied])
            }
            overlayLiveSettings(into: &cfg)
            var result: [String: Any] = ["ok": true, "applied": applied, "ignored": ignored.sorted(), "rejected": rejected.sorted(), "config": KeySightSharedConfig.redactConfig(cfg)]
            var hints: [String] = []
            if !ignored.isEmpty {
                hints.append("Ignored: saved to config.json, but this app does not use these keys live (theme, hotkeys and keys for the other platform), so nothing visible changes.")
            }
            if !rejected.isEmpty {
                hints.append("Rejected: agent_* safety keys and unknown keys (only the user can change those, by editing ~/.config/keysight/config.json), and values whose type does not match spec/config.schema.json.")
            }
            if !hints.isEmpty { result["hint"] = hints.joined(separator: " ") }
            return (true, result)
        }

        return (false, ["ok": false, "error": "invalid_action", "action": action])
    }

    /// config.json keys that this app applies to its live settings (or, for keychron_backup_macros, reads from
    /// config.json each time it is needed). Every other writable key is stored but also reported as `ignored`.
    static let liveConfigKeys: Set<String> = [
        "overlay_opacity", "default_scope",
        "hold_left_cmd_peek_enabled", "hold_left_cmd_delay", "hold_left_opt_peek_enabled", "hold_left_opt_delay",
        "live_modifier_ribbon_enabled", "mouse_to_shortcut_coach_enabled",
        "keystroke_echo_enabled", "keystroke_echo_only_known_shortcuts",
        "hide_mastered_in_hud", "only_essentials_in_peek", "auto_master_after_uses",
        "keychron_backup_macros"
    ]

    /// Applies validated config values to the settings. Only the keys present in `values` change.
    static func applyConfigValues(_ values: [String: Any], to s: inout KeySightSettings) {
        func number(_ key: String) -> Double? { (values[key] as? NSNumber)?.doubleValue }
        if let d = number("overlay_opacity") { s.hudOpacity = max(0.4, min(1.0, d)) }
        if let ds = values["default_scope"] as? String, let scope = HUDScope(configName: ds) { s.defaultScope = scope.rawValue }
        if let b = values["hold_left_cmd_peek_enabled"] as? Bool { s.holdLeftCmdPeekEnabled = b }
        if let d = number("hold_left_cmd_delay") { s.holdLeftCmdDelay = max(0.30, min(1.20, d)) }
        if let b = values["hold_left_opt_peek_enabled"] as? Bool { s.holdLeftOptPeekEnabled = b }
        if let d = number("hold_left_opt_delay") { s.holdLeftOptDelay = max(0.30, min(1.20, d)) }
        if let b = values["live_modifier_ribbon_enabled"] as? Bool { s.liveModifierRibbonEnabled = b }
        if let b = values["mouse_to_shortcut_coach_enabled"] as? Bool { s.mouseToShortcutCoachEnabled = b }
        if let b = values["keystroke_echo_enabled"] as? Bool { s.keystrokeEchoEnabled = b }
        if let b = values["keystroke_echo_only_known_shortcuts"] as? Bool { s.keystrokeEchoOnlyKnownShortcuts = b }
        if let b = values["hide_mastered_in_hud"] as? Bool { s.hideMasteredInHUD = b }
        if let b = values["only_essentials_in_peek"] as? Bool { s.onlyEssentialsInPeek = b }
        if let i = number("auto_master_after_uses") { s.autoMasterAfterUses = max(1, min(50, Int(i))) }
    }

    /// Replaces the config.json copies of UI-managed preferences with the live values from state.json.
    private func overlayLiveSettings(into cfg: inout [String: Any]) {
        guard let live = runOnMain({ ctrl -> [String: Any] in
            let s = ctrl.state.settings
            return [
                "overlay_opacity": (s.hudOpacity * 100).rounded() / 100,
                // Settings keep the HUDScope raw value; config.json and the API use the shared spec names.
                "default_scope": HUDScope(configName: s.defaultScope)?.configName ?? s.defaultScope,
                "hold_left_cmd_peek_enabled": s.holdLeftCmdPeekEnabled,
                "hold_left_cmd_delay": s.holdLeftCmdDelay,
                "hold_left_opt_peek_enabled": s.holdLeftOptPeekEnabled,
                "hold_left_opt_delay": s.holdLeftOptDelay,
                "live_modifier_ribbon_enabled": s.liveModifierRibbonEnabled,
                "mouse_to_shortcut_coach_enabled": s.mouseToShortcutCoachEnabled,
                "keystroke_echo_enabled": s.keystrokeEchoEnabled,
                "keystroke_echo_only_known_shortcuts": s.keystrokeEchoOnlyKnownShortcuts,
                "hide_mastered_in_hud": s.hideMasteredInHUD,
                "only_essentials_in_peek": s.onlyEssentialsInPeek,
                "auto_master_after_uses": s.autoMasterAfterUses
            ]
        }) else { return }
        for (k, v) in live { cfg[k] = v }
    }

    static func configUnreadablePayload(_ detail: String) -> [String: Any] {
        [
            "ok": false,
            "error": "config_unreadable",
            "detail": detail,
            "hint": "config.json exists but cannot be parsed. KeySight will not overwrite it; the user must fix or remove ~/.config/keysight/config.json by hand."
        ]
    }

    /// The 503 body for a disabled agent API; says when the cause is an unparseable config.json.
    static func agentDisabledPayload(cfg: [String: Any]) -> [String: Any] {
        if let err = KeySightSharedConfig.configError(cfg) {
            return [
                "ok": false,
                "error": "agent_mcp_disabled",
                "reason": "config_unreadable",
                "detail": err,
                "hint": "config.json cannot be parsed, so the agent API is off until the user fixes it."
            ]
        }
        return [
            "ok": false,
            "error": "agent_mcp_disabled",
            "hint": "Set agent_mcp_enabled=true in ~/.config/keysight/config.json to re-enable AI agent & MCP access."
        ]
    }

    private func executeReload(_ args: [String: Any]) -> (Bool, [String: Any]) {
        let includeKeychron = (args["include_keychron"] as? Bool) ?? true
        let includeLiveMenus = (args["include_live_menus"] as? Bool) ?? true
        let fresh = LiveConfigParser.shared.parseAll() // off the main thread
        guard let res = runOnMain({ ctrl -> [String: Any] in
            // custom_shortcuts.json is kept current by every UI and agent change, so it is taken as it is
            // (an empty list included). Without a readable file, the in-app list stays.
            if KeySightSharedConfig.customShortcutsFileIsReadable() {
                ctrl.state.customShortcuts = KeySightSharedConfig.loadCustomShortcuts()
                ctrl.saveState()
            }
            ctrl.applyLiveConfig(fresh)
            ctrl.refreshRunningApps()
            if includeKeychron { ctrl.refreshKeychronFirmware() }
            if includeLiveMenus { ctrl.refreshLiveMenusForActiveApp(force: true) }
            return [
                "ok": true,
                "reloaded": true,
                "total_shortcuts": ctrl.curatedAndConfigShortcuts.count,
                "custom_shortcuts": ctrl.state.customShortcuts.count,
                "synced_sources": ctrl.syncedConfigSources,
                "conflicts_count": ctrl.auditEntries.filter(\.isConflict).count
            ]
        }) else { return (false, ["ok": false, "error": "controller_unavailable"]) }
        broadcastSSE(event: "reload", payload: res)
        return (true, res)
    }

    // MARK: - Resources, Prompts, OpenAPI & Manifest

    private func readResource(uri: String) -> String? {
        switch uri {
        case "keysight://status": return Self.encodeJSONString(buildStatusPayload(includeSources: true), pretty: true)
        case "keysight://shortcuts": return Self.encodeJSONString(executeSearchShortcuts(["limit": 200]).1, pretty: true)
        case "keysight://conflicts": return Self.encodeJSONString(executeAuditConflicts([:], refresh: false).1, pretty: true)
        case "keysight://config": return Self.encodeJSONString(executeConfig(["action": "get"]).1, pretty: true)
        default: return nil
        }
    }

    private func getPrompt(name: String, args: [String: Any]) -> [String: Any]? {
        let text: String
        switch name {
        case "audit-my-shortcuts":
            text = "1. Call keysight_status to inspect active apps and synced config parsers.\n2. Call keysight_audit_conflicts(include_ergonomic_suggestions=true) to find global/per-app collisions.\n3. Propose clean, zero-conflict fixes via keysight_custom_shortcuts."
        case "learn-app-shortcuts":
            let app = (args["app"] as? String) ?? ""
            text = "1. Call keysight_list_apps and keysight_trainer(action='stats')\(app.isEmpty ? "" : " for \(app)").\n2. Call keysight_trainer(action='next_card') and quiz the user.\n3. Grade answers with keysight_trainer(action='submit_answer')."
        case "design-ergonomic-keymap":
            let wf = (args["workflow"] as? String) ?? "developer"
            text = "1. Call keysight_keychron(action='status') and keysight_keychron(action='list_layers').\n2. Call keysight_audit_conflicts to ensure candidate bindings for workflow '\(wf)' do not collide.\n3. Save ergonomic layer/encoder bindings with keysight_keychron(action='set_layer_binding')."
        default:
            return nil
        }
        return [
            "description": "KeySight AI workflow: \(name)",
            "messages": [["role": "user", "content": ["type": "text", "text": text]]]
        ]
    }

    private func buildAgentManifest(cfg: [String: Any]) -> [String: Any] {
        [
            "schema_version": "1.0",
            "name": "keysight",
            "title": "KeySight — Cross-OS Native Shortcut Overlay, Auditor, Trainer & Keychron QMK/VIA Studio",
            "version": Self.serverVersion,
            "platform": "macos",
            "mcp": [
                "enabled": KeySightSharedConfig.isMcpEnabled(cfg: cfg),
                "transport": "streamable-http",
                "url": "http://127.0.0.1:\(port)/mcp",
                "protocols": Array(Self.supportedProtocols).sorted()
            ],
            "rest": [
                "openapi": "http://127.0.0.1:\(port)/openapi.json",
                "status": "http://127.0.0.1:\(port)/api/v1/status",
                "events_sse": "http://127.0.0.1:\(port)/api/v1/events",
                "tool_invoke_template": "http://127.0.0.1:\(port)/api/v1/tool/{tool_name}"
            ],
            // Fixed design guarantees, then live state: the app only ever listens on 127.0.0.1 (see serveLoop()),
            // and hardware_flash_enabled reflects the user's agent_allow_hardware_flash setting right now.
            "security": [
                "loopback_only_default": true,
                "listening_loopback_only": true,
                "remote_access_enabled": false,
                "hardware_flash_enabled": KeySightSharedConfig.isHardwareFlashAllowed(cfg: cfg),
                "browser_origin_csrf_rejected": true,
                "host_header_validated": true,
                "bearer_auth_supported": true,
                "bearer_auth_required": true,
                "secret_redaction": true,
                "hardware_flash_opt_in": true,
                "agent_guardrail_keys_read_only": true,
                "hardware_flash_user_confirmation": true,
                "hardware_keycode_allowlist": true
            ]
        ]
    }

    private func buildOpenApiSchema() -> [String: Any] {
        [
            "openapi": "3.1.0",
            "info": [
                "title": "KeySight Local Agent & MCP API",
                "version": Self.serverVersion,
                "description": "Loopback-only REST, SSE, and Streamable HTTP MCP API for KeySight macOS. Every route requires Authorization: Bearer <token>."
            ],
            "servers": [["url": "http://127.0.0.1:\(port)"]],
            "components": ["securitySchemes": ["bearerAuth": ["type": "http", "scheme": "bearer"]]],
            "security": [["bearerAuth": [String]()]],
            "paths": [
                "/mcp": ["post": ["summary": "Streamable HTTP MCP JSON-RPC 2.0 endpoint"], "get": ["summary": "MCP transport metadata"]],
                "/api/v1/status": ["get": ["summary": "Unified live KeySight status snapshot"]],
                "/api/v1/shortcuts": ["get": ["summary": "Search shortcuts across apps, categories, and key chords"]],
                "/api/v1/apps": ["get": ["summary": "List indexed application profiles and counts"]],
                "/api/v1/conflicts": ["get": ["summary": "Run cross-layer shortcut conflict audit"]],
                "/api/v1/config": ["get": ["summary": "Read sanitized ~/.config/keysight/config.json"]],
                "/api/v1/events": ["get": ["summary": "Real-time Server-Sent Events (SSE) state stream"]],
                "/api/v1/handshake": ["get": ["summary": "Server proof (no token): HMAC-SHA256 proofs over ?nonce= for each accepted token"]],
                "/api/v1/tool/{tool_name}": ["post": ["summary": "Invoke any of the 10 KeySight MCP tools via REST JSON"]]
            ]
        ]
    }

    // MARK: - Static Specs & Parsing Helpers

    // Tools, resources and prompts come from spec/ (KeySightSpec); only their behaviour lives here.
    static var toolsSpec: [[String: Any]] { KeySightSpec.tools }
    static var resourcesSpec: [[String: Any]] { KeySightSpec.resources }
    static var promptsSpec: [[String: Any]] { KeySightSpec.prompts }

    public static func parseChordString(_ expr: String) -> [String] {
        let trimmed = expr.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return [] }
        let parts = trimmed.split(whereSeparator: { $0 == "+" || $0 == " " }).map { String($0).trimmingCharacters(in: .whitespaces) }
        var mods: [String] = []
        var keys: [String] = []
        for p in parts where !p.isEmpty {
            switch p.lowercased() {
            case "ctrl", "control", "⌃": if !mods.contains("⌃") { mods.append("⌃") }
            case "alt", "opt", "option", "⌥": if !mods.contains("⌥") { mods.append("⌥") }
            case "shift", "⇧": if !mods.contains("⇧") { mods.append("⇧") }
            case "cmd", "command", "super", "meta", "win", "⌘": if !mods.contains("⌘") { mods.append("⌘") }
            default: keys.append(KeyCodeMap.normalizeKeyLabel(p))
            }
        }
        return mods + keys
    }

    /// Agent `tokens` arrays may spell modifiers any way ("control", "Win", "cmd"); they are stored with the
    /// modifier symbols KeySight's own UI writes, so display, conflicts and matching agree.
    static func parseTokensArg(_ val: Any?) -> [String] {
        if let arr = val as? [String] {
            return KeyCodeMap.normalizedModifierTokens(arr.map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty })
        }
        if let s = val as? String { return parseChordString(s) }
        return []
    }

    /// A firmware snapshot as a JSON object (camelCase keys, ISO-8601 sync time), for export_profile.
    static func snapshotJSONObject(_ snap: KeychronFirmwareSnapshot) -> [String: Any]? {
        let enc = JSONEncoder()
        enc.dateEncodingStrategy = .iso8601
        guard let data = try? enc.encode(snap) else { return nil }
        return (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
    }

    private static func parseHexKeycode(_ raw: String) -> UInt16? {
        let s = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        if s.lowercased().hasPrefix("0x") { return UInt16(s.dropFirst(2), radix: 16) }
        return UInt16(s, radix: 10)
    }

    /// Integer tool argument. JSON numbers arrive as NSNumber; huge or non-finite values (1e300)
    /// would trap in Int(Double), so anything outside +-1e15 is treated as missing.
    static func intArg(_ args: [String: Any], _ key: String) -> Int? {
        if let n = args[key] as? NSNumber {
            guard CFGetTypeID(n) != CFBooleanGetTypeID() else { return nil }
            let d = n.doubleValue
            guard d.isFinite, abs(d) <= 1e15 else { return nil }
            return Int(d.rounded())
        }
        if let s = args[key] as? String { return Int(s.trimmingCharacters(in: .whitespaces)) }
        return nil
    }

    /// application/x-www-form-urlencoded query: '+' is a space (as in Python's parse_qs), then %XX decoding.
    static func parseQuery(_ qs: String) -> [String: String] {
        var map: [String: String] = [:]
        guard !qs.isEmpty else { return map }
        func decode(_ raw: Substring) -> String {
            let spaced = raw.replacingOccurrences(of: "+", with: " ")
            return spaced.removingPercentEncoding ?? spaced
        }
        for part in qs.split(separator: "&") {
            let kv = part.split(separator: "=", maxSplits: 1)
            if kv.count == 2 {
                map[decode(kv[0]).lowercased()] = decode(kv[1])
            }
        }
        return map
    }

    private func jsonResp(_ status: Int, _ obj: Any) -> (Int, String, Data, [String: String]) {
        (status, "application/json", Self.encodeJSON(obj, pretty: false), [:])
    }

    private func rpcResultData(id: Any?, result: Any) -> Data {
        Self.encodeJSON(["jsonrpc": "2.0", "id": id ?? NSNull(), "result": result], pretty: false)
    }

    private func rpcErrorData(id: Any?, code: Int, message: String) -> Data {
        Self.encodeJSON(["jsonrpc": "2.0", "id": id ?? NSNull(), "error": ["code": code, "message": message]], pretty: false)
    }

    private static func encodeJSON(_ obj: Any, pretty: Bool) -> Data {
        let opts: JSONSerialization.WritingOptions = pretty ? [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes] : [.withoutEscapingSlashes]
        return (try? JSONSerialization.data(withJSONObject: obj, options: opts)) ?? Data("{}".utf8)
    }

    private static func encodeJSONString(_ obj: Any, pretty: Bool) -> String {
        String(data: encodeJSON(obj, pretty: pretty), encoding: .utf8) ?? "{}"
    }
}

/// Hands an EEPROM write's result from the HID completion (main queue) to the request thread waiting for it.
final class FlashResultBox: @unchecked Sendable {
    private let lock = NSLock()
    private var result: (flashed: Bool, message: String)?

    func set(flashed: Bool, message: String) {
        lock.lock()
        result = (flashed: flashed, message: message)
        lock.unlock()
    }

    func get() -> (flashed: Bool, message: String)? {
        lock.lock()
        defer { lock.unlock() }
        return result
    }
}

/// One SSE stream. Its serveSSE thread owns the fd and is the only code that closes it. Writers (pings and
/// broadcasts) go through `write`, which serialises frames; a failed write or `shutDown` marks the stream
/// dead, shuts the socket down (the fd number stays reserved until the owner closes it) and wakes the owner.
final class SSEClient: @unchecked Sendable {
    let fd: Int32
    let wake = DispatchSemaphore(value: 0)
    private let lock = NSLock()
    private var dead = false
    private var closed = false

    init(fd: Int32) { self.fd = fd }

    /// Sends one frame. Returns false once the stream is dead; never touches a closed fd.
    func write(_ data: Data, using send: (Int32, Data) -> Bool) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        if dead || closed { return false }
        if send(fd, data) { return true }
        markDeadLocked()
        return false
    }

    /// Ends the stream from another thread (server stop). The owner closes the fd.
    func shutDown() {
        lock.lock()
        if !dead && !closed { markDeadLocked() }
        lock.unlock()
        wake.signal()
    }

    /// Called only by the owning serveSSE thread.
    func closeOwnedFD() {
        lock.lock()
        defer { lock.unlock() }
        guard !closed else { return }
        closed = true
        dead = true
        Darwin.close(fd)
    }

    private func markDeadLocked() {
        dead = true
        Darwin.shutdown(fd, SHUT_RDWR)
        wake.signal()
    }
}
