import Foundation

/// Live-parses local macOS configuration files so KeySight always reflects actual bindings
/// (Spaceman config.toml, Hammerspoon init.lua, Hex settings.json, InstantSpaceSwitcher plist,
/// Ghostty config, tmux.conf, Antigravity CLI keybindings.json, NSUserKeyEquivalents, and macOS symbolic hotkeys).
///
/// Each source's result is cached and keyed by the signature (inode, size, mtime) of the files it reads, so a
/// re-parse after one config change only re-reads that config. `parseAll()` is thread-safe and meant to run off
/// the main thread; `shared` is the instance both the controller and the agent server use.
public final class LiveConfigParser: @unchecked Sendable {
    public static let shared = LiveConfigParser()

    public struct LiveSyncResult: Sendable {
        public var extraShortcuts: [ShortcutItem] = []
        public var tokenOverrides: [String: [String]] = [:]
        public var descriptionOverrides: [String: String] = [:]
        public var disabledIDs: Set<String> = []
        public var auditEntries: [HotkeyAuditEntry] = []
        public var spacemanRulesSummary: String = ""
        public var syncedSources: [String] = []
        /// Preference plists that contained NSUserKeyEquivalents in this scan (watched individually for changes).
        public var userKeyEquivalentFiles: [String] = []
        /// Positional ids of live keybindings.json items from before state schema 2 (lower-cased), mapped to
        /// their stable ids (see `LiveKeybindingIDs`).
        public var legacyLiveIDs: [String: String] = [:]

        public init() {}

        /// Appends another source's result, with the same precedence as parsing it after this one.
        mutating func merge(_ other: LiveSyncResult) {
            extraShortcuts.append(contentsOf: other.extraShortcuts)
            tokenOverrides.merge(other.tokenOverrides) { _, new in new }
            descriptionOverrides.merge(other.descriptionOverrides) { _, new in new }
            disabledIDs.formUnion(other.disabledIDs)
            auditEntries.append(contentsOf: other.auditEntries)
            if !other.spacemanRulesSummary.isEmpty { spacemanRulesSummary = other.spacemanRulesSummary }
            syncedSources.append(contentsOf: other.syncedSources)
            userKeyEquivalentFiles.append(contentsOf: other.userKeyEquivalentFiles)
            legacyLiveIDs.merge(other.legacyLiveIDs) { _, new in new }
        }
    }

    private struct CachedSource {
        let signature: String
        let result: LiveSyncResult
    }

    private struct CachedEquivalents {
        let signature: String
        let equivalents: [String: String]
    }

    /// Serialises parses; guards every cache below.
    private let lock = NSLock()
    private var sourceCache: [String: CachedSource] = [:]
    private var equivalentsCache: [String: CachedEquivalents] = [:]
    private var extensionNamesCache: (signature: String, names: [String: String])?

    public init() {}

    public func parseAll() -> LiveSyncResult {
        lock.lock()
        defer { lock.unlock() }

        let home = FileManager.default.homeDirectoryForCurrentUser
        let appSupport = home.appendingPathComponent("Library/Application Support")
        let prefs = home.appendingPathComponent("Library/Preferences")
        var result = LiveSyncResult()

        func cached(_ key: String, _ inputs: [URL], extra: String = "", _ parse: (inout LiveSyncResult) -> Void) {
            let sig = inputs.map { Self.fileSignature($0.path) }.joined(separator: "|") + extra
            if let hit = sourceCache[key], hit.signature == sig {
                result.merge(hit.result)
                return
            }
            var fresh = LiveSyncResult()
            parse(&fresh)
            sourceCache[key] = CachedSource(signature: sig, result: fresh)
            result.merge(fresh)
        }

        cached("spaceman", [appSupport.appendingPathComponent("Spaceman/config.toml")]) { parseSpacemanConfig(into: &$0) }
        cached("hammerspoon", [home.appendingPathComponent(".hammerspoon/init.lua")]) { parseHammerspoonInit(into: &$0) }
        cached("hex", [appSupport.appendingPathComponent("hex/settings.json")]) { parseHexSettings(into: &$0) }
        cached("instantspaceswitcher", [prefs.appendingPathComponent("com.interversehq.InstantSpaceSwitcher.cmdtab.plist")]) {
            parseInstantSpaceSwitcher(into: &$0)
        }
        cached("ghostty", [home.appendingPathComponent(".config/ghostty/config")]) { parseGhosttyConfig(into: &$0) }
        cached("tmux", [home.appendingPathComponent(".tmux.conf")]) { parseTmuxConfig(into: &$0) }
        cached("ide", [
            appSupport.appendingPathComponent("Antigravity/User/keybindings.json"),
            appSupport.appendingPathComponent("Code/User/keybindings.json")
        ]) { parseVsCodeAndAntigravity(into: &$0) }
        cached("antigravity-cli", [home.appendingPathComponent(".gemini/antigravity-cli/keybindings.json")]) {
            parseAntigravityCLIKeybindings(into: &$0)
        }
        let chromeDefault = appSupport.appendingPathComponent("Google/Chrome/Default")
        let extensionNames = chromeExtensionNames(extDir: chromeDefault.appendingPathComponent("Extensions"))
        cached("chrome", [chromeDefault.appendingPathComponent("Preferences")], extra: "|ext:\(extensionNames.signature)") {
            parseChromeExtensions(into: &$0, extNames: extensionNames.names)
        }
        cached("symbolichotkeys", [prefs.appendingPathComponent("com.apple.symbolichotkeys.plist")]) { parseSymbolicHotkeys(into: &$0) }
        // NSUserKeyEquivalents keeps its own per-plist cache: a directory listing plus one stat per plist.
        parseUserKeyEquivalents(into: &result)
        return result
    }

    /// Cheap identity of a file: inode, size and modification time ("-" when missing).
    public static func fileSignature(_ path: String) -> String {
        var st = stat()
        guard stat(path, &st) == 0 else { return "-" }
        return "\(st.st_ino):\(st.st_size):\(st.st_mtimespec.tv_sec).\(st.st_mtimespec.tv_nsec)"
    }

    // MARK: - 1. Spaceman config.toml

    private static let spacemanCmdToID: [String: (id: String, defaultChord: String)] = [
        "back-and-forth": ("sm.back_and_forth", "alt+tab"),
        "focus left": ("sm.focus_left", "alt+h"),
        "focus down": ("sm.focus_down", "alt+j"),
        "focus up": ("sm.focus_up", "alt+k"),
        "focus right": ("sm.focus_right", "alt+l"),
        "focus next": ("sm.cycle_window", "alt+`"),
        "move-direction left": ("sm.move_tile_left", "alt+shift+h"),
        "move-direction down": ("sm.move_tile_down", "alt+shift+j"),
        "move-direction up": ("sm.move_tile_up", "alt+shift+k"),
        "move-direction right": ("sm.move_tile_right", "alt+shift+l"),
        "layout": ("sm.flip_split", "alt+/"),
        "resize shrink": ("sm.shrink_tile", "alt+-"),
        "resize grow": ("sm.grow_tile", "alt+="),
        "fullscreen": ("sm.fullscreen_layout", "alt+shift+f"),
        "float": ("sm.toggle_float", "alt+shift+space"),
        "balance": ("sm.balance_layout", "alt+shift+b"),
        "move-workspace next": ("sm.move_workspace_display", "alt+shift+m")
    ]

    private func parseSpacemanConfig(into result: inout LiveSyncResult) {
        let path = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/Spaceman/config.toml")
        guard let text = try? String(contentsOf: path, encoding: .utf8) else { return }
        result.syncedSources.append("Spaceman config.toml")

        // Extract workspace routing rules
        var routes: [(String, String)] = []
        var floats: [String] = []
        let blocks = text.components(separatedBy: "[[rules]]")
        for block in blocks.dropFirst() {
            let bundle = extractTOMLString(block, key: "bundle_id") ?? ""
            let action = extractTOMLString(block, key: "action") ?? ""
            let ws = extractTOMLValue(block, key: "workspace") ?? ""
            let niceApp = friendlyAppName(forBundleID: bundle)
            if action == "route", !ws.isEmpty, !niceApp.isEmpty {
                routes.append((ws, niceApp))
            } else if action == "float", !niceApp.isEmpty {
                floats.append(niceApp)
            }
        }

        if !routes.isEmpty {
            let sorted = routes.sorted { (Int($0.0) ?? 99) < (Int($1.0) ?? 99) }
            let routeText = sorted.map { "WS \($0.0) → \($0.1)" }.joined(separator: " · ")
            result.spacemanRulesSummary = routeText
            result.descriptionOverrides["sm.switch_workspace"] =
                "Switches directly to Spaceman workspace 1–10. Live routes: \(routeText)."
        }

        // Check if [labs] scratchpad = true
        if text.contains("scratchpad = true") {
            result.extraShortcuts.append(ShortcutItem(
                id: "sm.live_scratchpad_toggle",
                appID: "layer.spaceman",
                appName: "Spaceman",
                category: "Labs & Custom Rules",
                title: "Toggle Spaceman Scratchpad",
                description: "Summons or hides the next scratchpad floating window (enabled in Spaceman config.toml [labs]).",
                tokens: ["⌥", "⇧", "S"],
                source: .spaceman,
                isGlobal: true,
                keywords: ["spaceman", "scratchpad", "float"]
            ))
        }

        // Check custom [shortcuts] modifier override
        if let mod = extractTOMLString(text, key: "modifier") {
            let modTokens = parseModifierName(mod)
            if !modTokens.isEmpty && modTokens != ["⌥"] {
                result.tokenOverrides["sm.switch_workspace"] = modTokens + ["1", "–", "0"]
                result.tokenOverrides["sm.move_window_workspace"] = modTokens + ["⇧", "1", "–", "0"]
                result.tokenOverrides["sm.back_and_forth"] = modTokens + ["Tab"]
            }
        }

        // Parse custom [shortcuts.bindings] table (reflects real rebinds made via KeySight or hand-edits!)
        var section = ""
        let byDefaultChord = Dictionary(uniqueKeysWithValues: Self.spacemanCmdToID.values.map { ($0.defaultChord, $0.id) })
        for rawLine in text.components(separatedBy: "\n") {
            var line = rawLine.trimmingCharacters(in: .whitespaces)
            if let hashIdx = line.firstIndex(of: "#") {
                line = String(line[..<hashIdx]).trimmingCharacters(in: .whitespaces)
            }
            if line.isEmpty { continue }
            if line.hasPrefix("[") && line.hasSuffix("]") {
                section = String(line.dropFirst().dropLast()).trimmingCharacters(in: .whitespaces).lowercased()
                continue
            }
            guard section == "shortcuts.bindings", let eqIdx = line.firstIndex(of: "=") else { continue }
            let chordRaw = String(line[..<eqIdx]).trimmingCharacters(in: CharacterSet(charactersIn: "\" "))
            let cmdRaw = String(line[line.index(after: eqIdx)...]).trimmingCharacters(in: CharacterSet(charactersIn: "\" "))
            let chordKey = chordRaw.lowercased()
            let cmdKey = cmdRaw.lowercased()

            if cmdKey.isEmpty || cmdKey == "none" {
                if let disabledID = byDefaultChord[chordKey] {
                    result.disabledIDs.insert(disabledID)
                }
                continue
            }
            let tokens = parsePlusChordToMacTokens(chordRaw)
            guard !tokens.isEmpty else { continue }
            if let known = Self.spacemanCmdToID[cmdKey] {
                result.disabledIDs.remove(known.id)
                result.tokenOverrides[known.id] = tokens
            } else {
                result.extraShortcuts.append(ShortcutItem(
                    id: "sm.custom.\(cmdKey.replacingOccurrences(of: " ", with: "_"))",
                    appID: "layer.spaceman",
                    appName: "Spaceman",
                    category: "Custom Bindings",
                    title: "Spaceman: \(humanizeIdentifier(cmdRaw))",
                    description: "Custom binding in Spaceman config.toml (\(chordRaw) → \(cmdRaw)).",
                    tokens: tokens,
                    source: .spaceman,
                    isGlobal: true,
                    keywords: ["spaceman", cmdKey]
                ))
            }
        }
    }

    // MARK: - 2. Hammerspoon ~/.hammerspoon/init.lua

    private func parseHammerspoonInit(into result: inout LiveSyncResult) {
        let path = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent(".hammerspoon/init.lua")
        guard let text = try? String(contentsOf: path, encoding: .utf8) else { return }
        result.syncedSources.append("~/.hammerspoon/init.lua")

        // Map known curated Hammerspoon functions -> curated IDs so rebinds override cleanly instead of duplicating
        let fnToID: [String: String] = [
            "toggleChromeZeroBar": "hs.chrome_zerobar",
            "toggleChromeSplitView": "hs.chrome_split",
            "startOmniCapture": "hs.omni_toggle",
            "launchPixelFlexDisplay": "hs.pixel_flex",
            "launchPixelFullMirror": "hs.pixel_mirror",
            "claimAirPodsOnMac": "hs.airpods_mac",
            "handoffAirPodsToPixel": "hs.airpods_pixel",
            "pixelADBKillSwitch": "hs.adb_kill",
            "sonosBeamToggle": "hs.sonos_toggle",
            "sonosBeamMuteToggle": "hs.sonos_mute"
        ]

        let regex = try? NSRegularExpression(
            pattern: #"^\s*hs\.hotkey\.bind\(\s*(hyper|\{[^}]+\})\s*,\s*["']([^"']+)["']\s*,\s*function\(\)\s*([a-zA-Z0-9_]+)\(([^)]*)\)"#,
            options: [.anchorsMatchLines]
        )
        let ns = text as NSString
        let matches = regex?.matches(in: text, range: NSRange(location: 0, length: ns.length)) ?? []
        for m in matches {
            let modRaw = ns.substring(with: m.range(at: 1))
            let keyRaw = ns.substring(with: m.range(at: 2)).replacingOccurrences(of: "\\\\", with: "\\")
            let fnName = ns.substring(with: m.range(at: 3))
            let fnArgs = ns.substring(with: m.range(at: 4)).trimmingCharacters(in: .whitespaces)
            let normKey = KeyCodeMap.normalizeKeyLabel(keyRaw)

            let mods: [String] = (modRaw == "hyper")
                ? ["⌃", "⌥", "⌘"]
                : parseLuaModifierTable(modRaw)
            let tokens = mods + [normKey]

            if fnName == "sonosBeamVolume" {
                let targetID = fnArgs.contains("-") ? "hs.sonos_vol_down" : "hs.sonos_vol_up"
                result.tokenOverrides[targetID] = tokens
                continue
            }
            if let knownID = fnToID[fnName] {
                result.tokenOverrides[knownID] = tokens
                continue
            }

            let id = "hs.live.\(fnName.lowercased()).\(normKey.lowercased())"
            result.extraShortcuts.append(ShortcutItem(
                id: id,
                appID: "layer.hammerspoon",
                appName: "Hammerspoon",
                category: "Live init.lua Bindings",
                title: humanizeIdentifier(fnName),
                description: "Live hotkey discovered from ~/.hammerspoon/init.lua invoking \(fnName)().",
                tokens: tokens,
                source: .hammerspoon,
                isGlobal: true,
                keywords: ["hammerspoon", fnName.lowercased(), normKey.lowercased()]
            ))
        }
    }

    // MARK: - 3. Hex settings.json

    private func parseHexSettings(into result: inout LiveSyncResult) {
        let path = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/hex/settings.json")
        guard let data = try? Data(contentsOf: path),
              let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return }
        result.syncedSources.append("Hex settings.json")

        if let pasteDict = json["paste_last_hotkey"] as? [String: Any],
           let tokens = parseHexHotkey(pasteDict), !tokens.isEmpty {
            result.tokenOverrides["hex.paste_last"] = tokens
        }
        if let capDict = json["capture"] as? [String: Any] {
            if let hk = capDict["hotkey"] as? [String: Any],
               let tokens = parseHexHotkey(hk), !tokens.isEmpty {
                result.tokenOverrides["hex.capture"] = tokens
            }
            if (capDict["enabled"] as? Bool) == false {
                result.disabledIDs.insert("hex.capture")
                result.auditEntries.append(HotkeyAuditEntry(
                    chord: (result.tokenOverrides["hex.capture"] ?? ["⌥", "⇧", "S"]).joined(separator: " "),
                    owner: "Hex Annotate Capture",
                    status: "OFF IN HEX",
                    scope: "Global Hook",
                    notes: "Configured in hex/settings.json, but capture.enabled is false.",
                    isConflict: false
                ))
            }
        }
        if let secondDict = json["second_dictation_hotkey"] as? [String: Any],
           let tokens = parseHexHotkey(secondDict), !tokens.isEmpty {
            result.tokenOverrides["hex.dictate_f19"] = tokens
            if let labs = json["labs"] as? [String: Any],
               (labs["second_dictation_shortcut"] as? Bool) == false {
                result.disabledIDs.insert("hex.dictate_f19")
                result.auditEntries.append(HotkeyAuditEntry(
                    chord: tokens.joined(separator: " "),
                    owner: "Hex (2nd Dictation)",
                    status: "OFF IN LABS",
                    scope: "Global Hook",
                    notes: "Configured in hex/settings.json, but labs.second_dictation_shortcut is false.",
                    isConflict: false
                ))
            }
        }
        if let dictObj = json["dictation_hotkey"] as? [String: Any],
           let keys = dictObj["keys"] as? [[String: Any]],
           let first = keys.first,
           let mod = first["modifier"] as? String {
            let side = (first["side"] as? String)?.capitalized ?? ""
            let sym = KeyCodeMap.normalizeKeyLabel(mod)
            let label = side == "Any" || side.isEmpty ? "Hold \(sym)" : "Hold \(side) \(sym)"
            result.tokenOverrides["hex.dictate_hold"] = [label]
            if (json["double_tap_lock"] as? Bool) == true {
                let lockLabel = side == "Any" || side.isEmpty ? "2× \(sym)" : "2× \(side) \(sym)"
                result.tokenOverrides["hex.dictate_lock"] = [lockLabel]
            }
        }
    }

    private func parseHexHotkey(_ obj: [String: Any]) -> [String]? {
        guard let keys = obj["keys"] as? [[String: Any]] else { return nil }
        var out: [String] = []
        for k in keys {
            if let mod = k["modifier"] as? String {
                out.append(KeyCodeMap.normalizeKeyLabel(mod))
            } else if let label = k["label"] as? String {
                out.append(KeyCodeMap.normalizeKeyLabel(label))
            } else if let code = k["code"] as? Int {
                out.append(KeyCodeMap.label(forKeyCode: UInt16(code)))
            }
        }
        return out.isEmpty ? nil : out
    }

    // MARK: - 4. InstantSpaceSwitcher plist

    private func parseInstantSpaceSwitcher(into result: inout LiveSyncResult) {
        let path = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Preferences/com.interversehq.InstantSpaceSwitcher.cmdtab.plist")
        guard let data = try? Data(contentsOf: path),
              let plist = try? PropertyListSerialization.propertyList(from: data, format: nil) as? [String: Any] else { return }
        result.syncedSources.append("InstantSpaceSwitcher")

        if let leftData = plist["hotkey.left"] as? Data,
           let leftObj = try? JSONSerialization.jsonObject(with: leftData) as? [String: Any],
           let rightData = plist["hotkey.right"] as? Data,
           let rightObj = try? JSONSerialization.jsonObject(with: rightData) as? [String: Any] {
            let mods = carbonFlagsToTokens((leftObj["modifiers"] as? Int) ?? 4096)
            let leftKey = (leftObj["displayKey"] as? String) ?? "←"
            let rightKey = (rightObj["displayKey"] as? String) ?? "→"
            result.tokenOverrides["mac.space_left_right"] = mods + [leftKey, "/", rightKey]
        }
    }

    // MARK: - 5. Ghostty config

    private func parseGhosttyConfig(into result: inout LiveSyncResult) {
        let path = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent(".config/ghostty/config")
        guard let text = try? String(contentsOf: path, encoding: .utf8) else { return }
        result.syncedSources.append("~/.config/ghostty/config")

        var seenActionIDs: Set<String> = []
        for line in text.split(separator: "\n") {
            let trimmed = line.trimmingCharacters(in: .whitespaces)
            guard trimmed.hasPrefix("keybind"), !trimmed.hasPrefix("#") else { continue }
            guard let eqIdx = trimmed.firstIndex(of: "=") else { continue }
            let rhs = trimmed[trimmed.index(after: eqIdx)...].trimmingCharacters(in: .whitespaces)
            guard let rhsEq = rhs.firstIndex(of: "=") else { continue }
            let chordRaw = String(rhs[..<rhsEq]).trimmingCharacters(in: .whitespaces)
            let actionRaw = String(rhs[rhs.index(after: rhsEq)...]).trimmingCharacters(in: .whitespaces)
            if actionRaw.hasPrefix("goto_split:") || actionRaw.hasPrefix("resize_split:") {
                continue // Already represented in rich grouped entries
            }
            let tokens = parsePlusChordToMacTokens(chordRaw)
            if !tokens.isEmpty {
                let actionID = actionRaw.replacingOccurrences(of: ":", with: "_")
                result.extraShortcuts.append(ShortcutItem(
                    id: Self.ghosttyLiveID(actionID: actionID, chord: chordRaw, seen: &seenActionIDs),
                    appID: "com.mitchellh.ghostty",
                    appName: "Ghostty",
                    category: "Live Ghostty Config",
                    title: humanizeIdentifier(actionRaw),
                    description: "Custom Ghostty keybind from ~/.config/ghostty/config (\(actionRaw)).",
                    tokens: tokens,
                    source: .liveConfig,
                    keywords: ["ghostty", actionRaw.lowercased()]
                ))
            }
        }
    }

    /// `gh.live.<action>` for the first keybind of an action (ShortcutRebindEngine turns that ID back into the
    /// action it rewrites). A further keybind for the same action gets `gh.livedup.<chord>.<action>`, so it is
    /// listed too instead of being dropped as a duplicate ID, and is never mistaken for a rebind target.
    static func ghosttyLiveID(actionID: String, chord: String, seen: inout Set<String>) -> String {
        if seen.insert(actionID).inserted { return "gh.live.\(actionID)" }
        let chordID = chord.lowercased().map { $0.isLetter || $0.isNumber ? String($0) : "_" }.joined()
        return "gh.livedup.\(chordID).\(actionID)"
    }

    /// `tmux.live.<key>` for the prefix table (the IDs older releases used), `tmux.live.<table>.<key>` for root
    /// (`bind -n`) and named (`-T`) tables, so the same key bound in two tables yields two shortcuts.
    static func tmuxLiveID(table: String, safeKey: String) -> String {
        let safeTable = table.lowercased().filter { $0.isLetter || $0.isNumber || $0 == "-" || $0 == "_" }
        return safeTable == "prefix" ? "tmux.live.\(safeKey)" : "tmux.live.\(safeTable).\(safeKey)"
    }

    // MARK: - 6. tmux.conf (Live prefix & custom keybindings)

    private func parseTmuxConfig(into result: inout LiveSyncResult) {
        let path = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent(".tmux.conf")
        guard let text = try? String(contentsOf: path, encoding: .utf8) else { return }
        result.syncedSources.append("~/.tmux.conf")

        var prefixTokens: [String] = ["⌃", "B"]
        for rawLine in text.components(separatedBy: "\n") {
            let line = rawLine.trimmingCharacters(in: .whitespaces)
            if line.isEmpty || line.hasPrefix("#") { continue }
            // Match `set -g prefix C-a` / `set-option -g prefix C-Space`
            if line.contains("prefix "), (line.hasPrefix("set ") || line.hasPrefix("set-option ")) {
                let parts = line.split(whereSeparator: { $0.isWhitespace }).map(String.init)
                if let pIdx = parts.firstIndex(of: "prefix"), pIdx + 1 < parts.count {
                    let parsed = parseTmuxKeyToken(parts[pIdx + 1])
                    if !parsed.isEmpty { prefixTokens = parsed }
                }
            }
            // Match custom `bind` / `bind-key` entries (non-root-noise, simple single-line binds)
            if line.hasPrefix("bind ") || line.hasPrefix("bind-key ") {
                let parts = line.split(whereSeparator: { $0.isWhitespace }).map(String.init)
                var idx = 1
                var noPrefix = false
                var table = "prefix"
                while idx < parts.count && parts[idx].hasPrefix("-") {
                    if parts[idx] == "-n" { noPrefix = true; table = "root" }
                    if parts[idx] == "-T" {
                        if idx + 1 < parts.count { table = parts[idx + 1] }
                        idx += 1
                    }
                    idx += 1
                }
                guard idx + 1 < parts.count else { continue }
                let keyToken = parts[idx]
                let cmd = parts[(idx + 1)...].joined(separator: " ")
                let keyToks = parseTmuxKeyToken(keyToken)
                guard !keyToks.isEmpty else { continue }
                let fullTokens = noPrefix ? keyToks : (prefixTokens + ["then"] + keyToks)
                let safeID = keyToken.lowercased().filter { $0.isLetter || $0.isNumber }
                if !safeID.isEmpty {
                    let tmuxID = Self.tmuxLiveID(table: table, safeKey: safeID)
                    // tmux applies binds in order, so a later bind of the same key in the same table wins.
                    result.extraShortcuts.removeAll { $0.id == tmuxID }
                    result.extraShortcuts.append(ShortcutItem(
                        id: tmuxID,
                        appID: "com.mitchellh.ghostty",
                        appName: "Ghostty / tmux",
                        category: "Live ~/.tmux.conf",
                        title: "tmux: \(cmd.prefix(40))",
                        description: "Live binding from ~/.tmux.conf: \(line)",
                        tokens: fullTokens,
                        source: .liveConfig,
                        keywords: ["tmux", keyToken.lowercased(), cmd.lowercased()]
                    ))
                }
            }
        }
    }

    private func parseTmuxKeyToken(_ raw: String) -> [String] {
        let s = raw.trimmingCharacters(in: CharacterSet(charactersIn: "\"'"))
        if s.hasPrefix("C-") || s.hasPrefix("c-") {
            return ["⌃", KeyCodeMap.normalizeKeyLabel(String(s.dropFirst(2)))]
        }
        if s.hasPrefix("M-") || s.hasPrefix("m-") {
            return ["⌥", KeyCodeMap.normalizeKeyLabel(String(s.dropFirst(2)))]
        }
        return [KeyCodeMap.normalizeKeyLabel(s)]
    }

    // MARK: - 7. Antigravity & VS Code keybindings.json (macOS parity with Windows!)

    private func parseVsCodeAndAntigravity(into result: inout LiveSyncResult) {
        let appSupport = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support")
        let targets: [(url: URL, appID: String, appName: String, label: String)] = [
            (appSupport.appendingPathComponent("Antigravity/User/keybindings.json"), "com.google.antigravity", "Antigravity", "Antigravity keybindings.json"),
            (appSupport.appendingPathComponent("Code/User/keybindings.json"), "com.microsoft.VSCode", "VS Code", "VS Code keybindings.json")
        ]

        for t in targets {
            guard let raw = try? String(contentsOf: t.url, encoding: .utf8),
                  let cleanData = stripJSONC(raw).data(using: .utf8),
                  let arr = try? JSONSerialization.jsonObject(with: cleanData) as? [Any] else { continue }
            result.syncedSources.append(t.label)
            let bindings = LiveKeybindingIDs.bindings(from: arr)
            let ids = LiveKeybindingIDs.ids(appSlug: LiveKeybindingIDs.appSlug(appName: t.appName), bindings: bindings)
            // Releases before state schema 2 used the array position (and this slug) as the id.
            let legacySlug = t.appName.lowercased().replacingOccurrences(of: " ", with: "")
            for (binding, id) in zip(bindings, ids) {
                let key = binding.key
                let cmd = binding.command
                result.legacyLiveIDs["ide.live.\(legacySlug).\(binding.index)"] = id
                let toks = parsePlusChordToMacTokens(key)
                guard !toks.isEmpty else { continue }
                result.extraShortcuts.append(ShortcutItem(
                    id: id,
                    appID: t.appID,
                    appName: t.appName,
                    category: "Live User Keybindings",
                    title: cmd,
                    description: "Custom keybinding from \(t.label).",
                    tokens: toks,
                    source: .liveConfig,
                    keywords: [cmd.lowercased(), key.lowercased(), t.appName.lowercased()]
                ))
            }
        }
    }

    // MARK: - 8. Antigravity CLI keybindings.json

    private func parseAntigravityCLIKeybindings(into result: inout LiveSyncResult) {
        let path = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent(".gemini/antigravity-cli/keybindings.json")
        guard let data = try? Data(contentsOf: path),
              let dict = try? JSONSerialization.jsonObject(with: data) as? [String: [String]] else { return }
        result.syncedSources.append("Antigravity CLI keybindings.json")

        let commandMap: [String: String] = [
            "cli.cycle_mode": "cli.cycle_mode",
            "prompt.submit_alternate": "cli.submit_alternate",
            "prompt.cancel": "cli.cancel",
            "view.toggle_trajectory": "cli.toggle_trajectory",
            "view.review_artifact": "cli.review_artifact",
            "subagent.jump_to_waiting": "cli.jump_subagent",
            "subagent.approve_fast": "cli.approve_subagent",
            "swarm.board": "cli.swarm_board",
            "edit.open_editor": "cli.open_editor",
            "edit.paste": "cli.paste"
        ]
        for (cmd, combos) in dict {
            guard let id = commandMap[cmd], let first = combos.first else { continue }
            let tokens = parsePlusChordToMacTokens(first)
            if !tokens.isEmpty {
                result.tokenOverrides[id] = tokens
            }
        }
    }

    // MARK: - 9. Chrome Extensions (macOS Preferences + _locales parity with Windows!)

    /// Chrome version folders ("1.10.0_0") compared part by part as numbers, so 1.10 is newer than 1.9.
    /// Non-numeric parts compare as text.
    static func extensionVersionIsNewer(_ a: String, than b: String) -> Bool {
        let pa = a.split(whereSeparator: { $0 == "." || $0 == "_" }).map(String.init)
        let pb = b.split(whereSeparator: { $0 == "." || $0 == "_" }).map(String.init)
        for i in 0..<max(pa.count, pb.count) {
            let x = i < pa.count ? pa[i] : "0"
            let y = i < pb.count ? pb[i] : "0"
            if let nx = Int(x), let ny = Int(y) {
                if nx != ny { return nx > ny }
            } else if x != y {
                return x > y
            }
        }
        return false
    }

    /// Extension id -> display name from the newest version folder of each installed extension. Cached until an
    /// extension folder is added, removed or gains a new version folder (their mtimes are the signature).
    private func chromeExtensionNames(extDir: URL) -> (signature: String, names: [String: String]) {
        let ids = ((try? FileManager.default.contentsOfDirectory(atPath: extDir.path)) ?? []).sorted()
        let signature = Self.fileSignature(extDir.path) + "/" + ids.map {
            "\($0)=\(Self.fileSignature(extDir.appendingPathComponent($0).path))"
        }.joined(separator: ",")
        if let cachedNames = extensionNamesCache, cachedNames.signature == signature {
            return cachedNames
        }

        var extNames: [String: String] = [:]
        if let dirs = try? FileManager.default.contentsOfDirectory(at: extDir, includingPropertiesForKeys: nil) {
            for d in dirs {
                let eid = d.lastPathComponent
                guard let versions = try? FileManager.default.contentsOfDirectory(at: d, includingPropertiesForKeys: nil) else { continue }
                let sortedVers = versions.sorted { Self.extensionVersionIsNewer($0.lastPathComponent, than: $1.lastPathComponent) }
                guard let firstVer = sortedVers.first else { continue }
                let manURL = firstVer.appendingPathComponent("manifest.json")
                guard let mData = try? Data(contentsOf: manURL),
                      let mObj = try? JSONSerialization.jsonObject(with: mData) as? [String: Any],
                      var name = mObj["name"] as? String else { continue }
                if name.hasPrefix("__MSG_"), name.hasSuffix("__"), name.count > 8 {
                    let msgKey = String(name.dropFirst(6).dropLast(2))
                    for loc in ["en", "en_US"] {
                        let locURL = firstVer.appendingPathComponent("_locales/\(loc)/messages.json")
                        guard let lData = try? Data(contentsOf: locURL),
                              let lObj = try? JSONSerialization.jsonObject(with: lData) as? [String: [String: Any]] else { continue }
                        if let match = lObj.first(where: { $0.key.caseInsensitiveCompare(msgKey) == .orderedSame }),
                           let msg = match.value["message"] as? String {
                            name = msg
                        }
                        break
                    }
                }
                extNames[eid] = name
            }
        }
        extensionNamesCache = (signature, extNames)
        return (signature, extNames)
    }

    private func parseChromeExtensions(into result: inout LiveSyncResult, extNames: [String: String]) {
        let prefsURL = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/Google/Chrome/Default/Preferences")
        guard let data = try? Data(contentsOf: prefsURL),
              let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let extObj = root["extensions"] as? [String: Any],
              let cmdsObj = extObj["commands"] as? [String: [String: Any]] else { return }

        result.syncedSources.append("Chrome Extensions")
        for (key, info) in cmdsObj {
            guard key.lowercased().hasPrefix("mac:") else { continue }
            let chordStr = String(key.dropFirst(4))
            let eid = (info["extension"] as? String) ?? ""
            let cname = (info["command_name"] as? String) ?? ""
            let isGlobal = (info["global"] as? Bool) ?? false
            let installed = extNames[eid] != nil
            let displayExt = extNames[eid] ?? "Synced Ext (\(eid.prefix(8)))"
            let toks = parsePlusChordToMacTokens(chordStr)
            guard !toks.isEmpty else { continue }

            result.extraShortcuts.append(ShortcutItem(
                id: "chr.ext.\(eid.prefix(8)).\(cname)",
                appID: "com.google.Chrome",
                appName: "Google Chrome",
                category: "Chrome Extensions (Live)",
                title: "\(displayExt): \(cname.replacingOccurrences(of: "_execute_action", with: "Open Popup"))",
                description: installed
                    ? "Live Chrome extension shortcut for \(displayExt) (\(cname))."
                    : "Chrome synced command binding (extension not currently installed locally).",
                tokens: toks,
                source: .liveConfig,
                isGlobal: isGlobal,
                keywords: ["chrome", "extension", displayExt.lowercased(), cname.lowercased()],
                isDisabledOnSystem: !installed
            ))
        }

        if extNames["fcoeoabgfenejglbffodgkkbkcdhcgfn"] != nil {
            result.auditEntries.append(HotkeyAuditEntry(
                chord: "⌘ E",
                owner: "Claude Chrome Extension",
                status: "EXTENSION ACTIVE",
                scope: "Google Chrome",
                notes: "Claude Chrome extension is installed; check chrome://extensions/shortcuts for any conflicts.",
                isConflict: false
            ))
        }
    }

    // MARK: - 10. macOS Symbolic Hotkeys

    private func parseSymbolicHotkeys(into result: inout LiveSyncResult) {
        let path = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Preferences/com.apple.symbolichotkeys.plist")
        guard let data = try? Data(contentsOf: path),
              let plist = try? PropertyListSerialization.propertyList(from: data, format: nil) as? [String: Any],
              let hotkeys = plist["AppleSymbolicHotKeys"] as? [String: Any] else { return }
        result.syncedSources.append("macOS SymbolicHotKeys")

        if let hk118 = hotkeys["118"] as? [String: Any], (hk118["enabled"] as? Bool) == false {
            result.disabledIDs.insert("mac.jump_desktop")
            result.descriptionOverrides["mac.jump_desktop"] =
                "Jump straight to Desktop 1–9 (currently OFF in System Settings → Keyboard → Keyboard Shortcuts → Mission Control)."
            result.auditEntries.append(HotkeyAuditEntry(
                chord: "⌃ 1–9",
                owner: "macOS Switch to Desktop 1–9",
                status: "DISABLED (System Settings)",
                scope: "macOS SymbolicHotKeys",
                notes: "Symbolic hotkey 118 is disabled in System Settings → Keyboard → Mission Control.",
                isConflict: false
            ))
        }

        let spotlight = hotkeys["64"] as? [String: Any]
        if (spotlight?["enabled"] as? Bool) == true {
            result.auditEntries.append(HotkeyAuditEntry(
                chord: "⌘ Space",
                owner: "macOS Spotlight Search",
                status: "ACTIVE (System)",
                scope: "macOS SymbolicHotKeys",
                notes: "Spotlight Search is enabled on ⌘ Space (may shadow Raycast if both bind ⌘ Space).",
                isConflict: false
            ))
        }

        let screenshotFile = hotkeys["30"] as? [String: Any]
        if (screenshotFile?["enabled"] as? Bool) == false {
            result.disabledIDs.insert("mac.screenshot_area")
            result.auditEntries.append(HotkeyAuditEntry(
                chord: "⌘ ⇧ 4",
                owner: "macOS Screenshot Selection",
                status: "DISABLED (System Settings)",
                scope: "macOS SymbolicHotKeys",
                notes: "Symbolic hotkey 30 is turned OFF in System Settings → Keyboard → Screenshots.",
                isConflict: false
            ))
        }
    }

    // MARK: - 11. Custom NSUserKeyEquivalents across app domains

    private func parseUserKeyEquivalents(into result: inout LiveSyncResult) {
        let prefsDir = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Preferences")
        guard let files = try? FileManager.default.contentsOfDirectory(at: prefsDir, includingPropertiesForKeys: nil) else { return }
        var foundCount = 0
        var seenPaths = Set<String>()
        for file in files.sorted(by: { $0.lastPathComponent < $1.lastPathComponent }) where file.pathExtension == "plist" {
            let domain = file.deletingPathExtension().lastPathComponent
            if domain.hasPrefix("com.apple.") && domain != "com.apple.finder" && domain != "com.apple.Safari" {
                continue
            }
            // Only re-read plists whose inode/size/mtime changed since the last scan.
            let path = file.path
            seenPaths.insert(path)
            let sig = Self.fileSignature(path)
            let equivs: [String: String]
            if let hit = equivalentsCache[path], hit.signature == sig {
                equivs = hit.equivalents
            } else {
                if let data = try? Data(contentsOf: file),
                   let dict = try? PropertyListSerialization.propertyList(from: data, format: nil) as? [String: Any],
                   let found = dict["NSUserKeyEquivalents"] as? [String: String] {
                    equivs = found
                } else {
                    equivs = [:]
                }
                equivalentsCache[path] = CachedEquivalents(signature: sig, equivalents: equivs)
            }
            guard !equivs.isEmpty else { continue }
            result.userKeyEquivalentFiles.append(path)

            let appProfile = CuratedCatalog.profile(forBundleID: domain)
            let appID = appProfile?.id ?? domain
            let appName = appProfile?.displayName ?? friendlyAppName(forBundleID: domain)

            for (menuTitle, rawShortcut) in equivs {
                let tokens = decodeNSUserKeyEquivalent(rawShortcut)
                guard !tokens.isEmpty else { continue }
                foundCount += 1

                // Update known Chrome overrides cleanly instead of duplicating
                if domain == "com.google.Chrome" {
                    if menuTitle.localizedCaseInsensitiveContains("Split View") {
                        result.tokenOverrides["chr.split_view"] = tokens
                        continue
                    } else if menuTitle.localizedCaseInsensitiveContains("Show Tabs Vertically") || menuTitle.localizedCaseInsensitiveContains("Show Tabs Horizontally") {
                        result.tokenOverrides["chr.vertical_tabs"] = tokens
                        continue
                    } else if menuTitle.localizedCaseInsensitiveContains("Task Manager") {
                        result.tokenOverrides["chr.task_manager"] = tokens
                        continue
                    }
                }

                result.extraShortcuts.append(ShortcutItem(
                    id: "nske.\(domain).\(menuTitle.lowercased().replacingOccurrences(of: " ", with: "_"))",
                    appID: appID,
                    appName: appName,
                    category: "Custom System Keybindings",
                    title: menuTitle,
                    description: "Custom macOS NSUserKeyEquivalents menu shortcut bound for \(appName).",
                    tokens: tokens,
                    source: .liveConfig,
                    keywords: ["custom", menuTitle.lowercased(), appName.lowercased()]
                ))
            }
        }
        for stale in equivalentsCache.keys where !seenPaths.contains(stale) {
            equivalentsCache[stale] = nil
        }
        if foundCount > 0 {
            result.syncedSources.append("NSUserKeyEquivalents (\(foundCount))")
        }
    }

    // MARK: - 12. Cross-Layer Logical Conflict Detection (Windows parity!)

    public static func detectLogicalConflicts(allShortcuts: [ShortcutItem]) -> [HotkeyAuditEntry] {
        var byChord: [String: [ShortcutItem]] = [:]
        for item in allShortcuts where item.isGlobal && !item.isDisabledOnSystem {
            // Skip range shortcuts (e.g. ⌥ 1–0) that intentionally span digits
            let chords = item.playableChords
            guard chords.count <= 2 else { continue }
            for chord in chords {
                // Skip bare single-key bindings in global collision detection
                guard !chord.modifiers.isEmpty else { continue }
                let key = "\(chord.modifiers.rawValue):\(chord.key.uppercased())"
                byChord[key, default: []].append(item)
            }
        }

        var entries: [HotkeyAuditEntry] = []
        for (_, group) in byChord where group.count > 1 {
            // Ignore intentional duplicates within the same app layer with identical title
            let uniqueIDs = Set(group.map(\.id))
            guard uniqueIDs.count > 1 else { continue }
            let distinctLayers = Set(group.map(\.appID))
            let names = group.map { "\($0.appName): \($0.title)" }.joined(separator: " vs ")
            entries.append(HotkeyAuditEntry(
                chord: group[0].keyString,
                owner: names,
                status: distinctLayers.count > 1 ? "CONFLICT" : "DUPLICATE",
                scope: "Global",
                notes: "Multiple active global shortcuts claim the exact same chord (\(group[0].keyString)).",
                isConflict: true
            ))
        }
        return entries.sorted { $0.chord < $1.chord }
    }

    // MARK: - Parsing Helpers

    /// A VS Code-style key sequence ("cmd+k cmd+s", "ctrl+k v") becomes each chord's tokens joined by "then",
    /// which chord matching, conflict detection and usage counting treat as a multi-step sequence rather than as
    /// separate single chords. Anything else is one chord; spaces around '+' ("ctrl + k") still mean one chord.
    private func parsePlusChordToMacTokens(_ expr: String) -> [String] {
        Self.parseKeySequenceToMacTokens(expr)
    }

    static func parseKeySequenceToMacTokens(_ expr: String) -> [String] {
        let steps = expr.split(whereSeparator: { $0.isWhitespace }).map(String.init)
        if steps.count > 1 {
            let parsed = steps.map(parseSingleChordToMacTokens)
            let everyStepHasKey = parsed.allSatisfy { toks in toks.contains { !KeyCodeMap.isModifierToken($0) } }
            let noDanglingPlus = steps.allSatisfy { st in
                !st.hasPrefix("+") && (!st.hasSuffix("+") || st.hasSuffix("++"))
            }
            if everyStepHasKey && noDanglingPlus {
                var out: [String] = []
                for (i, toks) in parsed.enumerated() {
                    if i > 0 { out.append("then") }
                    out.append(contentsOf: toks)
                }
                return out
            }
        }
        return parseSingleChordToMacTokens(expr)
    }

    static func parseSingleChordToMacTokens(_ expr: String) -> [String] {
        let trimmed = expr.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return [] }
        let endsWithPlus = trimmed.hasSuffix("++") || trimmed == "+"
        let parts = trimmed.split(whereSeparator: { $0 == "+" || $0 == " " }).map { String($0).trimmingCharacters(in: .whitespaces) }
        var mods: [String] = []
        var keys: [String] = []
        for p in parts where !p.isEmpty {
            switch p.lowercased() {
            case "ctrl", "control", "⌃": if !mods.contains("⌃") { mods.append("⌃") }
            case "alt", "opt", "option", "⌥": if !mods.contains("⌥") { mods.append("⌥") }
            case "shift", "⇧": if !mods.contains("⇧") { mods.append("⇧") }
            case "cmd", "command", "super", "meta", "win", "⌘": if !mods.contains("⌘") { mods.append("⌘") }
            case "hyper", "✦":
                for m in ["⌃", "⌥", "⇧", "⌘"] where !mods.contains(m) { mods.append(m) }
            default:
                keys.append(KeyCodeMap.normalizeKeyLabel(p))
            }
        }
        if endsWithPlus && keys.last != "+" { keys.append("+") }
        return mods + keys
    }

    private func stripJSONC(_ raw: String) -> String {
        JSONCText.strip(raw)
    }

    private func decodeNSUserKeyEquivalent(_ raw: String) -> [String] {
        var mods: [String] = []
        var remainder = ""
        for ch in raw {
            switch ch {
            case "^": mods.append("⌃")
            case "~": mods.append("⌥")
            case "$": mods.append("⇧")
            case "@": mods.append("⌘")
            default: remainder.append(ch)
            }
        }
        guard !remainder.isEmpty else { return [] }
        return mods + [KeyCodeMap.normalizeKeyLabel(remainder)]
    }

    private func carbonFlagsToTokens(_ flags: Int) -> [String] {
        var out: [String] = []
        if (flags & 4096) != 0 { out.append("⌃") }
        if (flags & 2048) != 0 { out.append("⌥") }
        if (flags & 512)  != 0 { out.append("⇧") }
        if (flags & 256)  != 0 { out.append("⌘") }
        return out
    }

    private func extractTOMLString(_ block: String, key: String) -> String? {
        let pattern = #"(?m)^\s*"# + NSRegularExpression.escapedPattern(for: key) + #"\s*=\s*"([^"]+)""#
        guard let re = try? NSRegularExpression(pattern: pattern) else { return nil }
        let ns = block as NSString
        guard let m = re.firstMatch(in: block, range: NSRange(location: 0, length: ns.length)) else { return nil }
        return ns.substring(with: m.range(at: 1))
    }

    private func extractTOMLValue(_ block: String, key: String) -> String? {
        let pattern = #"(?m)^\s*"# + NSRegularExpression.escapedPattern(for: key) + #"\s*=\s*("?[^"\n#]+"?)"#
        guard let re = try? NSRegularExpression(pattern: pattern) else { return nil }
        let ns = block as NSString
        guard let m = re.firstMatch(in: block, range: NSRange(location: 0, length: ns.length)) else { return nil }
        return ns.substring(with: m.range(at: 1)).trimmingCharacters(in: CharacterSet(charactersIn: "\" "))
    }

    private func parseModifierName(_ mod: String) -> [String] {
        switch mod.lowercased() {
        case "alt", "option": return ["⌥"]
        case "ctrl-alt", "control-option", "ctrl+alt": return ["⌃", "⌥"]
        case "hyper": return ["⌃", "⌥", "⇧", "⌘"]
        default:
            return mod.split(separator: "+").map { KeyCodeMap.normalizeKeyLabel(String($0)) }
        }
    }

    private func parseLuaModifierTable(_ raw: String) -> [String] {
        var mods: [String] = []
        let low = raw.lowercased()
        if low.contains("ctrl") { mods.append("⌃") }
        if low.contains("alt") || low.contains("opt") { mods.append("⌥") }
        if low.contains("shift") { mods.append("⇧") }
        if low.contains("cmd") { mods.append("⌘") }
        return mods
    }

    private func friendlyAppName(forBundleID bundleID: String) -> String {
        if let p = CuratedCatalog.profile(forBundleID: bundleID) { return p.shortName }
        switch bundleID {
        case "com.google.Chrome.app.cinhimbnkkaeohfgghhklpknlkffjgod": return "YouTube Music"
        case "com.google.Chrome.app.fmgjjmmmlfnkbppncabfkddbjimcfncm": return "Gmail"
        case "com.google.Chrome.app.lodlkdfmihgonocnmddehnfgiljnadcf": return "X"
        case "io.tailscale.ipn.macsys": return "Tailscale"
        default:
            return bundleID.split(separator: ".").last.map(String.init)?.capitalized ?? bundleID
        }
    }

    private func humanizeIdentifier(_ raw: String) -> String {
        let cleaned = raw
            .replacingOccurrences(of: "_", with: " ")
            .replacingOccurrences(of: ":", with: " ")
        var out = ""
        for (idx, ch) in cleaned.enumerated() {
            if idx > 0 && ch.isUppercase {
                let prev = cleaned[cleaned.index(cleaned.startIndex, offsetBy: idx - 1)]
                if prev.isLowercase { out.append(" ") }
            }
            out.append(ch)
        }
        return out.prefix(1).uppercased() + out.dropFirst()
    }
}
