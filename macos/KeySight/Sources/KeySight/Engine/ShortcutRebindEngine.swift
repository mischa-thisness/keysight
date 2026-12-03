import AppKit
import Foundation

/// Real Two-Way Shortcut Rebinding Engine:
/// Applies shortcut edits directly to the underlying macOS app / config backend (with automatic backup + validation)
/// instead of only updating KeySight's display overlay!
public final class ShortcutRebindEngine: Sendable {
    public enum RebindBackend: Equatable, Sendable {
        case nsUserKeyEquivalent(bundleID: String, menuTitle: String)
        case spacemanTOML(command: String, defaultChord: String)
        case hammerspoonLua(functionName: String, oldKey: String)
        case hexSettingsJSON(jsonKey: String)
        case ghosttyConfig(action: String)
        case antigravityCLIJSON(command: String)
        case vsCodeKeybindingsJSON(appFolder: String, command: String)
        case keySightOverlayOnly(openSettingsHint: String?)

        public var summaryLabel: String {
            switch self {
            case .nsUserKeyEquivalent(let bid, let title):
                return "Writes real macOS shortcut (NSUserKeyEquivalents) for “\(title)” in \(bid)"
            case .spacemanTOML(let cmd, _):
                return "Writes real [shortcuts.bindings] for \(cmd) into Spaceman config.toml (validated)"
            case .hammerspoonLua(let fn, _):
                return "Updates ~/.hammerspoon/init.lua for \(fn)() and hot-reloads Hammerspoon"
            case .hexSettingsJSON(let key):
                return "Updates real Hex hotkey (\(key)) in hex/settings.json"
            case .ghosttyConfig(let act):
                return "Updates real Ghostty keybind (\(act)) in ~/.config/ghostty/config"
            case .antigravityCLIJSON(let cmd):
                return "Writes real CLI override (\(cmd)) in ~/.gemini/antigravity-cli/keybindings.json"
            case .vsCodeKeybindingsJSON(let folder, let cmd):
                return "Updates real \(cmd) in \(folder) keybindings.json"
            case .keySightOverlayOnly(let hint):
                return hint ?? "Updates KeySight display override (app manages its own internal keymap)"
            }
        }

        public var isRealSystemWrite: Bool {
            if case .keySightOverlayOnly = self { return false }
            return true
        }
    }

    /// Home folder the writers resolve their target files under (tests pass a temporary folder).
    public let homeDirectory: URL

    public init(homeDirectory: URL = FileManager.default.homeDirectoryForCurrentUser) {
        self.homeDirectory = homeDirectory
    }

    /// Determine which real system/app config backend owns this shortcut.
    public func backend(for item: ShortcutItem) -> RebindBackend {
        // 1. Live AX Menu item or curated item with an attached menuPath -> native NSUserKeyEquivalents!
        if let menuPath = item.menuPath, let leafTitle = menuPath.last, !leafTitle.isEmpty,
           !item.appID.hasPrefix("layer.") {
            // The bundle ID of a live menu item comes from the app itself: only a plain reverse-DNS ID may become
            // a `defaults` domain or a plist file name.
            guard Self.isWritableBundleID(item.appID) else {
                return .keySightOverlayOnly(openSettingsHint: "Saved in KeySight only: this app's bundle ID cannot be written to macOS preferences safely")
            }
            return .nsUserKeyEquivalent(bundleID: item.appID, menuTitle: leafTitle)
        }

        // 2. Spaceman actions -> Spaceman config.toml [shortcuts.bindings]
        let spacemanMap: [String: (String, String)] = [
            "sm.back_and_forth": ("back-and-forth", "alt+tab"),
            "sm.focus_left": ("focus left", "alt+h"),
            "sm.focus_down": ("focus down", "alt+j"),
            "sm.focus_up": ("focus up", "alt+k"),
            "sm.focus_right": ("focus right", "alt+l"),
            "sm.cycle_window": ("focus next", "alt+`"),
            "sm.move_tile_left": ("move-direction left", "alt+shift+h"),
            "sm.move_tile_down": ("move-direction down", "alt+shift+j"),
            "sm.move_tile_up": ("move-direction up", "alt+shift+k"),
            "sm.move_tile_right": ("move-direction right", "alt+shift+l"),
            "sm.flip_split": ("layout", "alt+/"),
            "sm.shrink_tile": ("resize shrink", "alt+-"),
            "sm.grow_tile": ("resize grow", "alt+="),
            "sm.fullscreen_layout": ("fullscreen", "alt+shift+f"),
            "sm.toggle_float": ("float", "alt+shift+space"),
            "sm.balance_layout": ("balance", "alt+shift+b"),
            "sm.move_workspace_display": ("move-workspace next", "alt+shift+m")
        ]
        if let pair = spacemanMap[item.id] {
            return .spacemanTOML(command: pair.0, defaultChord: pair.1)
        }

        // 3. Hammerspoon init.lua bindings
        let hsMap: [String: (String, String)] = [
            "hs.chrome_zerobar": ("toggleChromeZeroBar", "B"),
            "hs.chrome_split":   ("toggleChromeSplitView", "S"),
            "hs.omni_toggle":    ("startOmniCapture", "O"),
            "hs.pixel_flex":     ("launchPixelFlexDisplay", "M"),
            "hs.pixel_mirror":   ("launchPixelFullMirror", "F"),
            "hs.airpods_mac":    ("claimAirPodsOnMac", "A"),
            "hs.airpods_pixel":  ("handoffAirPodsToPixel", "P"),
            "hs.adb_kill":       ("pixelADBKillSwitch", "K"),
            "hs.sonos_toggle":   ("sonosBeamToggle", "T"),
            "hs.sonos_vol_up":   ("sonosBeamVolume", "]"),
            "hs.sonos_vol_down": ("sonosBeamVolume", "["),
            "hs.sonos_mute":     ("sonosBeamMuteToggle", "\\")
        ]
        if let pair = hsMap[item.id] {
            return .hammerspoonLua(functionName: pair.0, oldKey: pair.1)
        }

        // 4. Hex settings.json
        let hexMap: [String: String] = [
            "hex.paste_last": "paste_last_hotkey",
            "hex.capture":    "capture.hotkey",
            "hex.dictate_f19": "second_dictation_hotkey"
        ]
        if let key = hexMap[item.id] {
            return .hexSettingsJSON(jsonKey: key)
        }

        // 5. Ghostty live config bindings. The ID holds the action with ':' turned into '_' (see LiveConfigParser);
        // the writer recovers the exact action text from the config line it belongs to.
        if item.appID == "com.mitchellh.ghostty", item.id.hasPrefix("gh.live.") {
            let action = String(item.id.dropFirst("gh.live.".count))
            return .ghosttyConfig(action: action)
        }

        // 6. Antigravity & VS Code live keybindings.json
        if item.id.hasPrefix("ide.live.") {
            let folder = item.appID == "com.microsoft.VSCode" ? "Code" : "Antigravity"
            return .vsCodeKeybindingsJSON(appFolder: folder, command: item.title)
        }

        // 7. Antigravity CLI keybindings.json
        let cliMap: [String: String] = [
            "cli.cycle_mode": "cli.cycle_mode",
            "cli.submit_alternate": "prompt.submit_alternate",
            "cli.cancel": "prompt.cancel",
            "cli.toggle_trajectory": "view.toggle_trajectory",
            "cli.review_artifact": "view.review_artifact",
            "cli.jump_subagent": "subagent.jump_to_waiting",
            "cli.approve_subagent": "subagent.approve_fast",
            "cli.swarm_board": "swarm.board",
            "cli.open_editor": "edit.open_editor",
            "cli.paste": "edit.paste"
        ]
        if let cmd = cliMap[item.id] {
            return .antigravityCLIJSON(command: cmd)
        }

        // 8. Chrome curated items that use NSUserKeyEquivalents
        if item.id == "chr.split_view" {
            return .nsUserKeyEquivalent(bundleID: "com.google.Chrome", menuTitle: "Add Tab to New Split View")
        }
        if item.id == "chr.vertical_tabs" {
            return .nsUserKeyEquivalent(bundleID: "com.google.Chrome", menuTitle: "Show Tabs Vertically")
        }
        if item.id == "chr.task_manager" {
            return .nsUserKeyEquivalent(bundleID: "com.google.Chrome", menuTitle: "Task Manager")
        }

        // 9. Internal-only apps — provide helpful settings hint
        if item.appID == "com.google.antigravity" || item.appID == "com.microsoft.VSCode" {
            return .keySightOverlayOnly(openSettingsHint: "Updates KeySight display; also change in \(item.appName) via ⌘K ⌘S (or bind to a Keychron Q12 HE key!).")
        }
        if item.appID == "layer.raycast" {
            return .keySightOverlayOnly(openSettingsHint: "Updates KeySight display; edit live inside Raycast Settings (⌘, → Extensions / Hyper Key).")
        }
        return .keySightOverlayOnly(openSettingsHint: nil)
    }

    // MARK: - Apply Real Rebind

    public func applyRealRebind(item: ShortcutItem, newTokens: [String]) -> Result<String, Error> {
        let target = backend(for: item)
        switch target {
        case .nsUserKeyEquivalent(let bundleID, let menuTitle):
            return writeNSUserKeyEquivalent(bundleID: bundleID, menuTitle: menuTitle, tokens: newTokens)
        case .spacemanTOML(let command, let defaultChord):
            return writeSpacemanBinding(command: command, defaultChord: defaultChord, tokens: newTokens)
        case .hammerspoonLua(let fnName, let oldKey):
            return writeHammerspoonBinding(functionName: fnName, oldKey: oldKey, currentTokens: item.tokens, tokens: newTokens)
        case .hexSettingsJSON(let jsonKey):
            return writeHexSetting(jsonKey: jsonKey, tokens: newTokens)
        case .ghosttyConfig(let action):
            return writeGhosttyBinding(action: action, tokens: newTokens)
        case .antigravityCLIJSON(let command):
            return writeAntigravityCLIBinding(command: command, tokens: newTokens)
        case .vsCodeKeybindingsJSON(let appFolder, let command):
            return writeVsCodeKeybinding(appFolder: appFolder, command: command, tokens: newTokens)
        case .keySightOverlayOnly:
            return .success("Saved in KeySight overlay.")
        }
    }

    public func resetRealRebind(item: ShortcutItem) -> Result<String, Error> {
        switch backend(for: item) {
        case .nsUserKeyEquivalent(let bundleID, let menuTitle):
            return removeNSUserKeyEquivalent(bundleID: bundleID, menuTitle: menuTitle)
        case .antigravityCLIJSON(let command):
            return removeAntigravityCLIBinding(command: command)
        case .spacemanTOML(let command, let defaultChord):
            return removeSpacemanBinding(command: command, defaultChord: defaultChord)
        case .vsCodeKeybindingsJSON(let appFolder, let command):
            return removeVsCodeKeybinding(appFolder: appFolder, command: command)
        default:
            return .success("Reset KeySight override.")
        }
    }

    // MARK: - Backend 1: macOS NSUserKeyEquivalents

    /// True for a bundle ID that is safe as a `defaults write` domain and as a file name under
    /// ~/Library/Preferences: letters, digits, '.', '-' and '_' only, starting with a letter or digit (never '-',
    /// which `defaults` reads as an option such as -g), no '..', and not the global domain.
    public static func isWritableBundleID(_ bundleID: String) -> Bool {
        guard !bundleID.isEmpty, bundleID.utf8.count <= 255, !bundleID.contains("..") else { return false }
        let lowered = bundleID.lowercased()
        guard lowered != "nsglobaldomain", lowered != ".globalpreferences" else { return false }
        for (i, b) in bundleID.utf8.enumerated() {
            let alnum = (b >= 0x30 && b <= 0x39) || (b >= 0x41 && b <= 0x5A) || (b >= 0x61 && b <= 0x7A)
            if i == 0 && !alnum { return false }
            if !(alnum || b == 0x2E || b == 0x2D || b == 0x5F) { return false }
        }
        return true
    }

    /// ~/Library/Preferences/<bundleID>.plist, or nil if the ID is unsafe or the path would leave that folder.
    func preferencesPlistURL(for bundleID: String) -> URL? {
        guard Self.isWritableBundleID(bundleID) else { return nil }
        let prefsDir = homeDirectory.appendingPathComponent("Library/Preferences", isDirectory: true).standardizedFileURL
        let url = prefsDir.appendingPathComponent("\(bundleID).plist").standardizedFileURL
        guard url.deletingLastPathComponent().path == prefsDir.path else { return nil }
        return url
    }

    private func writeNSUserKeyEquivalent(bundleID: String, menuTitle: String, tokens: [String]) -> Result<String, Error> {
        guard Self.isWritableBundleID(bundleID) else {
            return .failure(RebindError.validationFailed("Refusing to write preferences for an unsafe bundle ID."))
        }
        guard let encoded = encodeNSUserKeyEquivalent(tokens) else {
            return .failure(RebindError.invalidChord("Chord must contain a single key (e.g. ⌥ ⌘ S)."))
        }
        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: "/usr/bin/defaults")
        proc.arguments = ["write", bundleID, "NSUserKeyEquivalents", "-dict-add", menuTitle, encoded]
        do {
            try proc.run()
            proc.waitUntilExit()
            guard proc.terminationStatus == 0 else {
                return .failure(RebindError.commandFailed("defaults write failed (exit \(proc.terminationStatus))."))
            }
            return .success("Applied \(tokens.joined(separator: " ")) to “\(menuTitle)” in \(bundleID) (reopen app if menu doesn't refresh immediately).")
        } catch {
            return .failure(error)
        }
    }

    private func removeNSUserKeyEquivalent(bundleID: String, menuTitle: String) -> Result<String, Error> {
        guard Self.isWritableBundleID(bundleID) else {
            return .failure(RebindError.validationFailed("Refusing to edit preferences for an unsafe bundle ID."))
        }
        // Read and write through cfprefsd (the CFPreferences API, as `defaults` does), never the plist file:
        // cfprefsd caches preferences, so a direct file edit can be overwritten or never seen by the app.
        let key = "NSUserKeyEquivalents" as CFString
        let app = bundleID as CFString
        guard let current = CFPreferencesCopyAppValue(key, app) as? [String: Any], current[menuTitle] != nil else {
            return .success("No custom NSUserKeyEquivalents to remove.")
        }
        let remaining = Self.remainingKeyEquivalents(current, removing: menuTitle)
        CFPreferencesSetAppValue(key, remaining.map { $0 as CFDictionary as CFPropertyList }, app)
        guard CFPreferencesAppSynchronize(app) else {
            return .failure(RebindError.commandFailed("macOS did not save the preference change for \(bundleID)."))
        }
        return .success("Removed custom macOS menu binding for “\(menuTitle)” (reopen the app if its menu doesn't refresh).")
    }

    /// `current` without `menuTitle`, or nil when nothing is left (the whole key is then removed).
    static func remainingKeyEquivalents(_ current: [String: Any], removing menuTitle: String) -> [String: Any]? {
        var remaining = current
        remaining.removeValue(forKey: menuTitle)
        return remaining.isEmpty ? nil : remaining
    }

    public func encodeNSUserKeyEquivalent(_ tokens: [String]) -> String? {
        guard let chord = KeyCodeMap.parseChords(from: tokens).first else { return nil }
        var prefix = ""
        if chord.modifiers.contains(.control) { prefix += "^" }
        if chord.modifiers.contains(.option)  { prefix += "~" }
        if chord.modifiers.contains(.shift)   { prefix += "$" }
        if chord.modifiers.contains(.command) { prefix += "@" }

        let keyChar: String
        switch chord.key {
        case "Enter": keyChar = "\r"
        case "Tab":   keyChar = "\t"
        case "Space": keyChar = " "
        case "Esc":   keyChar = "\u{1B}"
        case "⌫":     keyChar = "\u{08}"
        case "↑":     keyChar = "\u{F700}"
        case "↓":     keyChar = "\u{F701}"
        case "←":     keyChar = "\u{F702}"
        case "→":     keyChar = "\u{F703}"
        default:
            if chord.key.count == 1 {
                keyChar = chord.key.lowercased()
            } else {
                return nil
            }
        }
        return prefix + keyChar
    }

    // MARK: - Backend 2: Spaceman config.toml (Section-Aware + Validated via `spaceman config check`)

    private func writeSpacemanBinding(command: String, defaultChord: String, tokens: [String]) -> Result<String, Error> {
        guard let chord = KeyCodeMap.parseChords(from: tokens).first else {
            return .failure(RebindError.invalidChord("Provide a single key chord for Spaceman."))
        }
        var parts: [String] = []
        if chord.modifiers.contains(.control) { parts.append("ctrl") }
        if chord.modifiers.contains(.option)  { parts.append("alt") }
        if chord.modifiers.contains(.shift)   { parts.append("shift") }
        if chord.modifiers.contains(.command) { parts.append("cmd") }
        parts.append(chord.key.lowercased())
        let spacemanChord = parts.joined(separator: "+")

        let cfgURL = homeDirectory
            .appendingPathComponent("Library/Application Support/Spaceman/config.toml")
        guard let original = try? String(contentsOf: cfgURL, encoding: .utf8) else {
            return .failure(RebindError.fileMissing(cfgURL.path))
        }

        // Section-aware TOML update inside [shortcuts.bindings] (never appends under [[rules]]!)
        var lines = original.replacingOccurrences(of: "\r\n", with: "\n").components(separatedBy: "\n")
        var secIdx = lines.firstIndex { $0.trimmingCharacters(in: .whitespaces).lowercased() == "[shortcuts.bindings]" }
        if secIdx == nil {
            lines.append("")
            lines.append("[shortcuts.bindings]")
            secIdx = lines.count - 1
        }
        let sIdx = secIdx!
        var secEnd = lines.count
        for i in (sIdx + 1)..<lines.count {
            let t = lines[i].trimmingCharacters(in: .whitespaces)
            if t.hasPrefix("[") && t.hasSuffix("]") {
                secEnd = i
                break
            }
        }

        // Remove stale lines for the same command, new chord, or default chord
        var i = secEnd - 1
        while i > sIdx {
            let t = lines[i].trimmingCharacters(in: .whitespaces)
            if !t.hasPrefix("#"), let eq = t.firstIndex(of: "=") {
                let lk = String(t[..<eq]).trimmingCharacters(in: CharacterSet(charactersIn: "\" ")).lowercased()
                let lv = String(t[t.index(after: eq)...]).trimmingCharacters(in: CharacterSet(charactersIn: "\" ")).lowercased()
                if lv == command.lowercased() || lk == spacemanChord.lowercased()
                    || (!defaultChord.isEmpty && lk == defaultChord.lowercased()) {
                    lines.remove(at: i)
                    secEnd -= 1
                }
            }
            i -= 1
        }

        if !defaultChord.isEmpty && defaultChord.lowercased() != spacemanChord.lowercased() {
            lines.insert("\"\(defaultChord)\" = \"none\"", at: secEnd)
            secEnd += 1
        }
        lines.insert("\"\(spacemanChord)\" = \"\(command)\"", at: secEnd)
        let updated = lines.joined(separator: "\n")

        let tmpURL = FileManager.default.temporaryDirectory.appendingPathComponent("spaceman-check-\(UUID().uuidString).toml")
        do {
            try updated.write(to: tmpURL, atomically: true, encoding: .utf8)
            defer { try? FileManager.default.removeItem(at: tmpURL) }

            let spacemanBin = "/opt/homebrew/bin/spaceman"
            if FileManager.default.isExecutableFile(atPath: spacemanBin) {
                let check = Process()
                check.executableURL = URL(fileURLWithPath: spacemanBin)
                check.arguments = ["config", "check", tmpURL.path]
                let errPipe = Pipe()
                check.standardError = errPipe
                try check.run()
                check.waitUntilExit()
                guard check.terminationStatus == 0 else {
                    let errTxt = String(data: errPipe.fileHandleForReading.readDataToEndOfFile(), encoding: .utf8) ?? "validation error"
                    return .failure(RebindError.validationFailed("Spaceman rejected config: \(errTxt.trimmingCharacters(in: .whitespacesAndNewlines))"))
                }
            }

            let bakURL = cfgURL.appendingPathExtension("keysight.bak")
            try? original.write(to: bakURL, atomically: true, encoding: .utf8)
            try updated.write(to: cfgURL, atomically: true, encoding: .utf8)
            return .success("Updated Spaceman config.toml (\(spacemanChord) → \(command)).")
        } catch {
            return .failure(error)
        }
    }

    private func removeSpacemanBinding(command: String, defaultChord: String) -> Result<String, Error> {
        let cfgURL = homeDirectory
            .appendingPathComponent("Library/Application Support/Spaceman/config.toml")
        guard let original = try? String(contentsOf: cfgURL, encoding: .utf8) else {
            return .success("No Spaceman config override to remove.")
        }
        var lines = original.replacingOccurrences(of: "\r\n", with: "\n").components(separatedBy: "\n")
        guard let sIdx = lines.firstIndex(where: { $0.trimmingCharacters(in: .whitespaces).lowercased() == "[shortcuts.bindings]" }) else {
            return .success("No Spaceman [shortcuts.bindings] override to remove.")
        }
        var secEnd = lines.count
        for i in (sIdx + 1)..<lines.count {
            let t = lines[i].trimmingCharacters(in: .whitespaces)
            if t.hasPrefix("[") && t.hasSuffix("]") { secEnd = i; break }
        }
        var i = secEnd - 1
        while i > sIdx {
            let t = lines[i].trimmingCharacters(in: .whitespaces)
            if !t.hasPrefix("#"), let eq = t.firstIndex(of: "=") {
                let lk = String(t[..<eq]).trimmingCharacters(in: CharacterSet(charactersIn: "\" ")).lowercased()
                let lv = String(t[t.index(after: eq)...]).trimmingCharacters(in: CharacterSet(charactersIn: "\" ")).lowercased()
                if lv == command.lowercased() || (!defaultChord.isEmpty && lk == defaultChord.lowercased() && lv == "none") {
                    lines.remove(at: i)
                }
            }
            i -= 1
        }
        try? lines.joined(separator: "\n").write(to: cfgURL, atomically: true, encoding: .utf8)
        return .success("Restored default Spaceman binding for \(command).")
    }

    // MARK: - Backend 3: Hammerspoon ~/.hammerspoon/init.lua + Live Reload

    private func writeHammerspoonBinding(functionName: String, oldKey: String, currentTokens: [String], tokens: [String]) -> Result<String, Error> {
        guard let chord = KeyCodeMap.parseChords(from: tokens).first else {
            return .failure(RebindError.invalidChord("Provide a valid single-chord binding for Hammerspoon."))
        }
        guard let hsKey = Self.hammerspoonKeyName(chord.key) else {
            return .failure(RebindError.invalidChord("Hammerspoon has no key name for \(chord.key); pick another key."))
        }
        let path = homeDirectory.appendingPathComponent(".hammerspoon/init.lua")
        guard let original = try? String(contentsOf: path, encoding: .utf8) else {
            return .failure(RebindError.fileMissing(path.path))
        }

        // Disambiguate functions shared across multiple keys (e.g. sonosBeamVolume for "]" vs "[")
        let activeKey = KeyCodeMap.parseChords(from: currentTokens).first?.key ?? oldKey
        guard let updated = Self.rewrittenHammerspoonInit(original, functionName: functionName,
                                                          matchKeys: [oldKey, activeKey],
                                                          sharedFunction: functionName == "sonosBeamVolume",
                                                          modifiers: chord.modifiers, key: hsKey) else {
            return .failure(RebindError.validationFailed("Could not locate active hs.hotkey.bind line for \(functionName)() [\(activeKey)] in ~/.hammerspoon/init.lua."))
        }

        // Check the new file with Hammerspoon's own Lua before it replaces init.lua, so a bad edit can never
        // take down every hotkey on the automatic reload.
        let check = Self.checkLuaSyntax(updated)
        if case .invalid(let message) = check {
            return .failure(RebindError.validationFailed("The edited init.lua would not load (\(message)), so it was left untouched."))
        }
        do {
            try Self.backupConfigFile(path)
            try updated.write(to: path, atomically: true, encoding: .utf8)
        } catch {
            return .failure(error)
        }
        guard case .valid = check else {
            return .success("Updated ~/.hammerspoon/init.lua for \(functionName)() → \(tokens.joined(separator: " ")). The file could not be checked here, so Hammerspoon was not reloaded: reload it yourself (a backup was saved).")
        }
        // The running Hammerspoon reads the real ~/.hammerspoon, so reload it only when that is the file edited here
        // (tests point homeDirectory at a temporary folder and must not reload the user's Hammerspoon).
        let editsRealHome = homeDirectory.standardizedFileURL.path
            == FileManager.default.homeDirectoryForCurrentUser.standardizedFileURL.path
        guard editsRealHome, let hs = Self.hammerspoonCLI else {
            return .success("Updated ~/.hammerspoon/init.lua for \(functionName)() → \(tokens.joined(separator: " ")). Reload Hammerspoon to use it (a backup was saved).")
        }
        let reload = Process()
        reload.executableURL = URL(fileURLWithPath: hs)
        reload.arguments = ["-c", "hs.reload()"]
        try? reload.run()
        return .success("Updated ~/.hammerspoon/init.lua for \(functionName)() → \(tokens.joined(separator: " ")) and reloaded Hammerspoon.")
    }

    /// The Hammerspoon key name (`hs.keycodes.map`) for KeySight's normalized key label, or nil.
    static func hammerspoonKeyName(_ label: String) -> String? {
        switch label {
        case "Enter": return "return"
        case "Tab": return "tab"
        case "Space": return "space"
        case "Esc": return "escape"
        case "⌫": return "delete"
        case "⌦": return "forwarddelete"
        case "←": return "left"
        case "→": return "right"
        case "↑": return "up"
        case "↓": return "down"
        case "PgUp": return "pageup"
        case "PgDn": return "pagedown"
        case "Home": return "home"
        case "End": return "end"
        case "Help": return "help"
        case "Clear": return "padclear"
        case "KPEnt": return "padenter"
        default: break
        }
        if label.hasPrefix("KP"), label.count >= 3 {
            let rest = String(label.dropFirst(2))
            if ["*", "+", "-", ".", "/", "="].contains(rest) || (rest.count == 1 && rest.first!.isNumber) { return "pad" + rest }
        }
        if label.count >= 2, label.hasPrefix("F"), let n = Int(label.dropFirst()), (1...20).contains(n) { return "f\(n)" }
        if label.unicodeScalars.count == 1, let scalar = label.unicodeScalars.first, scalar.isASCII {
            let c = Character(scalar)
            if c.isLetter || c.isNumber || "`-=[]\\;',./".contains(c) { return label }
        }
        return nil
    }

    /// A Lua double-quoted string literal.
    static func luaString(_ s: String) -> String {
        "\"" + s.replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: "\"", with: "\\\"") + "\""
    }

    /// The modifiers of a `hyper = { ... }` table defined in `init.lua`, or nil when it defines none.
    static func luaHyperModifiers(_ text: String) -> KeyModifiers? {
        guard let regex = try? NSRegularExpression(pattern: #"^\s*(?:local\s+)?hyper\s*=\s*\{([^{}]*)\}"#, options: [.anchorsMatchLines]),
              let m = regex.firstMatch(in: text, range: NSRange(location: 0, length: (text as NSString).length)) else { return nil }
        let body = (text as NSString).substring(with: m.range(at: 1)).lowercased()
        var mods: KeyModifiers = []
        for raw in body.split(whereSeparator: { $0 == "," }) {
            switch raw.trimmingCharacters(in: CharacterSet(charactersIn: " \t\r\n\"'")) {
            case "ctrl", "control", "⌃": mods.insert(.control)
            case "alt", "option", "opt", "⌥": mods.insert(.option)
            case "shift", "⇧": mods.insert(.shift)
            case "cmd", "command", "⌘": mods.insert(.command)
            case "": continue
            default: return nil
            }
        }
        return mods.isEmpty ? nil : mods
    }

    /// `init.lua` with the modifier and key arguments of the first matching `hs.hotkey.bind(` line replaced, and
    /// nothing else changed (indentation, `local x =` prefixes and the callback stay as they were). Returns nil
    /// when no line matches. The modifiers are written as an explicit table, or as `hyper` only when the file
    /// defines a `hyper` table with exactly those modifiers.
    static func rewrittenHammerspoonInit(_ text: String, functionName: String, matchKeys: [String], sharedFunction: Bool,
                                         modifiers: KeyModifiers, key: String) -> String? {
        guard let bindRegex = try? NSRegularExpression(
            pattern: #"hs\.hotkey\.bind\(\s*(\{[^{}]*\}|[A-Za-z_][A-Za-z0-9_.]*)\s*,\s*("(?:[^"\\]|\\.)*"|'(?:[^'\\]|\\.)*')"#)
        else { return nil }
        let hyperModifiers = luaHyperModifiers(text)
        var luaMods: [String] = []
        if modifiers.contains(.control) { luaMods.append("\"ctrl\"") }
        if modifiers.contains(.option)  { luaMods.append("\"alt\"") }
        if modifiers.contains(.shift)   { luaMods.append("\"shift\"") }
        if modifiers.contains(.command) { luaMods.append("\"cmd\"") }
        let modExpr = (hyperModifiers != nil && hyperModifiers == modifiers) ? "hyper"
            : (luaMods.isEmpty ? "{}" : "{ \(luaMods.joined(separator: ", ")) }")
        let wanted = Set(matchKeys.map { $0.lowercased() })

        var lines = text.components(separatedBy: "\n")
        for i in lines.indices {
            let line = lines[i]
            let trimmed = line.trimmingCharacters(in: .whitespaces)
            guard !trimmed.hasPrefix("--"), line.contains(functionName) else { continue }
            let ns = line as NSString
            guard let m = bindRegex.firstMatch(in: line, range: NSRange(location: 0, length: ns.length)) else { continue }
            let literal = ns.substring(with: m.range(at: 2))
            let current = String(literal.dropFirst().dropLast())
                .replacingOccurrences(of: "\\\\", with: "\u{0}")
                .replacingOccurrences(of: "\\\"", with: "\"")
                .replacingOccurrences(of: "\\'", with: "'")
                .replacingOccurrences(of: "\u{0}", with: "\\")
            // Match the specific key when the function is bound to several keys; otherwise the function is enough.
            guard !sharedFunction || wanted.contains(current.lowercased()) else { continue }
            let replaced = ns.replacingCharacters(in: m.range(at: 2), with: luaString(key)) as NSString
            lines[i] = replaced.replacingCharacters(in: m.range(at: 1), with: modExpr)
            return lines.joined(separator: "\n")
        }
        return nil
    }

    enum LuaSyntaxCheck: Equatable {
        case valid
        case invalid(String)
        case unavailable
    }

    static let hammerspoonCLI: String? = ["/opt/homebrew/bin/hs", "/usr/local/bin/hs"]
        .first { FileManager.default.isExecutableFile(atPath: $0) }

    /// Compiles `source` without running it: with `luac -p` when installed, else inside Hammerspoon (`hs -c`,
    /// which needs `require("hs.ipc")` in init.lua). `.unavailable` when neither can be used.
    static func checkLuaSyntax(_ source: String) -> LuaSyntaxCheck {
        let tmp = FileManager.default.temporaryDirectory.appendingPathComponent("keysight-init-check-\(UUID().uuidString).lua")
        guard (try? source.write(to: tmp, atomically: true, encoding: .utf8)) != nil else { return .unavailable }
        defer { try? FileManager.default.removeItem(at: tmp) }

        if let luac = ["/opt/homebrew/bin/luac", "/usr/local/bin/luac", "/usr/bin/luac"].first(where: { FileManager.default.isExecutableFile(atPath: $0) }),
           let r = runTool(luac, ["-p", tmp.path]) {
            return r.status == 0 ? .valid : .invalid(r.output.trimmingCharacters(in: .whitespacesAndNewlines))
        }
        if let hs = hammerspoonCLI {
            let code = "local f, e = loadfile([==[\(tmp.path)]==]); print(f and 'KEYSIGHT_LUA_OK' or ('KEYSIGHT_LUA_ERR ' .. tostring(e)))"
            if let r = runTool(hs, ["-c", code]), r.status == 0 {
                if r.output.contains("KEYSIGHT_LUA_OK") { return .valid }
                if let range = r.output.range(of: "KEYSIGHT_LUA_ERR ") {
                    return .invalid(String(r.output[range.upperBound...]).trimmingCharacters(in: .whitespacesAndNewlines))
                }
            }
        }
        return .unavailable
    }

    /// Runs a tool and returns its exit status and combined output, or nil if it cannot start or takes longer
    /// than `timeout` seconds (it is then terminated).
    static func runTool(_ path: String, _ args: [String], timeout: TimeInterval = 5) -> (status: Int32, output: String)? {
        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: path)
        proc.arguments = args
        let pipe = Pipe()
        proc.standardOutput = pipe
        proc.standardError = pipe
        let done = DispatchSemaphore(value: 0)
        proc.terminationHandler = { _ in done.signal() }
        do { try proc.run() } catch { return nil }
        // The tools used here print a line or two, well inside the pipe buffer, so reading after exit is safe.
        if done.wait(timeout: .now() + timeout) == .timedOut {
            proc.terminate()
            return nil
        }
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        return (proc.terminationStatus, String(decoding: data, as: UTF8.self))
    }

    // MARK: - Backend 4: Hex settings.json

    private func writeHexSetting(jsonKey: String, tokens: [String]) -> Result<String, Error> {
        guard let chord = KeyCodeMap.parseChords(from: tokens).first,
              let code = chord.keyCode else {
            return .failure(RebindError.invalidChord("Provide a valid chord for Hex."))
        }
        let path = homeDirectory
            .appendingPathComponent("Library/Application Support/hex/settings.json")
        guard let data = try? Data(contentsOf: path),
              var root = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            return .failure(RebindError.fileMissing(path.path))
        }

        var keysArr: [[String: Any]] = []
        if chord.modifiers.contains(.control) { keysArr.append(["modifier": "control", "side": "any"]) }
        if chord.modifiers.contains(.option)  { keysArr.append(["modifier": "option", "side": "any"]) }
        if chord.modifiers.contains(.shift)   { keysArr.append(["modifier": "shift", "side": "any"]) }
        if chord.modifiers.contains(.command) { keysArr.append(["modifier": "command", "side": "any"]) }
        keysArr.append(["code": Int(code), "label": chord.key])
        let hkObj: [String: Any] = ["keys": keysArr]

        if jsonKey == "capture.hotkey" {
            var cap = (root["capture"] as? [String: Any]) ?? [:]
            cap["hotkey"] = hkObj
            root["capture"] = cap
        } else {
            root[jsonKey] = hkObj
        }

        do {
            try? data.write(to: path.appendingPathExtension("keysight.bak"), options: .atomic)
            let out = try JSONSerialization.data(withJSONObject: root, options: [.prettyPrinted, .sortedKeys])
            try out.write(to: path, options: .atomic)
            return .success("Updated Hex \(jsonKey) → \(tokens.joined(separator: " ")) in settings.json.")
        } catch {
            return .failure(error)
        }
    }

    // MARK: - Backend 5: Ghostty config (In-place dedup + backup)

    private func writeGhosttyBinding(action: String, tokens: [String]) -> Result<String, Error> {
        guard let chord = KeyCodeMap.parseChords(from: tokens).first else {
            return .failure(RebindError.invalidChord("Provide a valid chord for Ghostty."))
        }
        let path = homeDirectory.appendingPathComponent(".config/ghostty/config")
        guard let trigger = Self.configChord(chord, style: .ghostty) else {
            return .failure(RebindError.invalidChord("Ghostty has no key name for \(chord.key); pick another key."))
        }

        guard let existing = try? String(contentsOf: path, encoding: .utf8) else {
            return .failure(RebindError.fileMissing(path.path))
        }
        guard let rewritten = Self.rewrittenGhosttyConfig(existing: existing, actionID: action, trigger: trigger) else {
            return .failure(RebindError.validationFailed("The Ghostty keybind for \(action) is no longer in ~/.config/ghostty/config, so nothing was changed. Reload KeySight and try again."))
        }
        let (updated, newLine) = rewritten
        do {
            try Self.backupConfigFile(path)
            try updated.write(to: path, atomically: true, encoding: .utf8)
            return .success("Updated \(newLine) in ~/.config/ghostty/config (press ⌘⇧, in Ghostty to reload).")
        } catch {
            return .failure(error)
        }
    }

    /// `keybind = <trigger>=<action>` split into its trigger and action, or nil for any other line.
    static func ghosttyKeybindParts(_ line: String) -> (trigger: String, action: String)? {
        let trimmed = line.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.hasPrefix("#"), let eq = trimmed.firstIndex(of: "="),
              trimmed[..<eq].trimmingCharacters(in: .whitespaces) == "keybind" else { return nil }
        let rhs = trimmed[trimmed.index(after: eq)...].trimmingCharacters(in: .whitespaces)
        guard let rhsEq = rhs.firstIndex(of: "=") else { return nil }
        let trigger = String(rhs[..<rhsEq]).trimmingCharacters(in: .whitespaces)
        let action = String(rhs[rhs.index(after: rhsEq)...]).trimmingCharacters(in: .whitespaces)
        guard !trigger.isEmpty, !action.isEmpty else { return nil }
        return (trigger, action)
    }

    /// Ghostty trigger prefixes (`global:`, `all:`, `unconsumed:`, `performable:`) at the start of `trigger`.
    static func ghosttyTriggerPrefixes(_ trigger: String) -> String {
        let known = ["global:", "all:", "unconsumed:", "performable:"]
        var rest = Substring(trigger)
        var prefixes = ""
        while let p = known.first(where: { rest.lowercased().hasPrefix($0) }) {
            prefixes += rest.prefix(p.count)
            rest = rest.dropFirst(p.count)
        }
        return prefixes
    }

    /// The config with the keybind line for `actionID` given the new `trigger`, plus the new line; nil when no
    /// line binds that action. `actionID` is either the exact action (`new_split:right`) or the ID form the live
    /// parser builds from it (`new_split_right`); the action text written back is always the one from the file,
    /// as are the line's indentation and trigger prefixes.
    static func rewrittenGhosttyConfig(existing: String, actionID: String, trigger: String) -> (String, String)? {
        var lines = existing.components(separatedBy: "\n")
        func find(_ matches: (String) -> Bool) -> Int? {
            lines.indices.first { i in
                guard let p = ghosttyKeybindParts(lines[i]) else { return false }
                return matches(p.action)
            }
        }
        guard let idx = find({ $0 == actionID }) ?? find({ $0.replacingOccurrences(of: ":", with: "_") == actionID }),
              let old = ghosttyKeybindParts(lines[idx]) else { return nil }
        let indent = String(lines[idx].prefix { $0 == " " || $0 == "\t" })
        let newLine = "keybind = \(ghosttyTriggerPrefixes(old.trigger))\(trigger)=\(old.action)"
        lines[idx] = indent + newLine + (lines[idx].hasSuffix("\r") ? "\r" : "")
        return (lines.joined(separator: "\n"), newLine)
    }

    // MARK: - Key names per target syntax

    /// Config-file syntax a chord is written in.
    public enum ChordKeyStyle: Sendable {
        /// VS Code / Antigravity and Antigravity CLI `keybindings.json`: `ctrl+alt+shift+cmd+up`.
        case vsCode
        /// Ghostty `keybind =` triggers: `super+ctrl+alt+shift+arrow_up`.
        case ghostty
    }

    /// Shifted symbols written as Shift plus the unshifted key (US layout), as the target apps expect.
    static let shiftedSymbolBase: [String: String] = [
        "~": "`", "!": "1", "@": "2", "#": "3", "$": "4", "%": "5", "^": "6", "&": "7", "*": "8", "(": "9", ")": "0",
        "_": "-", "+": "=", "{": "[", "}": "]", "|": "\\", ":": ";", "\"": "'", "<": ",", ">": ".", "?": "/"
    ]

    /// The name `style` uses for KeySight's normalized key label (`K`, `↑`, `⌫`, `F5`, `KP1`, `/`), or nil when
    /// that syntax has no name for it; callers then refuse the rebind instead of writing a binding the app ignores.
    static func configKeyName(_ label: String, style: ChordKeyStyle) -> String? {
        let vs = style == .vsCode
        switch label {
        case "Enter": return "enter"
        case "Tab": return "tab"
        case "Space": return "space"
        case "Esc": return "escape"
        case "⌫": return "backspace"
        case "⌦": return "delete"
        case "←": return vs ? "left" : "arrow_left"
        case "→": return vs ? "right" : "arrow_right"
        case "↑": return vs ? "up" : "arrow_up"
        case "↓": return vs ? "down" : "arrow_down"
        case "PgUp": return vs ? "pageup" : "page_up"
        case "PgDn": return vs ? "pagedown" : "page_down"
        case "Home": return "home"
        case "End": return "end"
        case "KP*": return "numpad_multiply"
        case "KP+": return "numpad_add"
        case "KP-": return "numpad_subtract"
        case "KP.": return "numpad_decimal"
        case "KP/": return "numpad_divide"
        case "KPEnt": return vs ? nil : "numpad_enter"
        case "KP=": return vs ? nil : "numpad_equal"
        // '=' and '+' would be read as Ghostty's own separators.
        case "=": return vs ? "=" : "equal"
        default: break
        }
        if label.count == 3, label.hasPrefix("KP"), let d = Int(label.dropFirst(2)) {
            return vs ? "numpad\(d)" : "numpad_\(d)"
        }
        if label.count >= 2, label.hasPrefix("F"), let n = Int(label.dropFirst()), n >= 1 {
            return n <= (vs ? 19 : 25) ? "f\(n)" : nil
        }
        if label.unicodeScalars.count == 1, let scalar = label.unicodeScalars.first, scalar.isASCII {
            let c = Character(scalar)
            if c.isLetter || c.isNumber { return label.lowercased() }
            if "`-[]\\;',./".contains(c) { return label }
        }
        return nil
    }

    /// `chord` in `style`'s syntax, or nil when the key has no name there.
    static func configChord(_ chord: KeyChord, style: ChordKeyStyle) -> String? {
        var mods = chord.modifiers
        var label = chord.key
        if let base = shiftedSymbolBase[label] {
            label = base
            mods.insert(.shift)
        }
        guard let key = configKeyName(label, style: style) else { return nil }
        var parts: [String] = []
        switch style {
        case .vsCode:
            if mods.contains(.control) { parts.append("ctrl") }
            if mods.contains(.option)  { parts.append("alt") }
            if mods.contains(.shift)   { parts.append("shift") }
            if mods.contains(.command) { parts.append("cmd") }
        case .ghostty:
            if mods.contains(.command) { parts.append("super") }
            if mods.contains(.control) { parts.append("ctrl") }
            if mods.contains(.option)  { parts.append("alt") }
            if mods.contains(.shift)   { parts.append("shift") }
        }
        parts.append(key)
        return parts.joined(separator: "+")
    }

    /// True when `tokens` is a multi-step sequence (`["⌘", "K", "then", "⌘", "S"]`).
    static func isKeySequence(_ tokens: [String]) -> Bool {
        tokens.contains { $0.trimmingCharacters(in: .whitespaces).lowercased() == "then" }
    }

    /// A "then" sequence in `style`'s syntax, steps separated by a space (`cmd+k cmd+s`), or nil when a step is
    /// not exactly one chord or uses a key that syntax has no name for.
    static func configSequence(_ tokens: [String], style: ChordKeyStyle) -> String? {
        var steps: [[String]] = [[]]
        for t in tokens {
            if t.trimmingCharacters(in: .whitespaces).lowercased() == "then" {
                steps.append([])
            } else {
                steps[steps.count - 1].append(t)
            }
        }
        var out: [String] = []
        for step in steps {
            let chords = KeyCodeMap.parseChords(from: step)
            guard chords.count == 1, let formatted = configChord(chords[0], style: style) else { return nil }
            out.append(formatted)
        }
        return out.joined(separator: " ")
    }

    // MARK: - Backend 6: Antigravity / VS Code keybindings.json (macOS parity!)

    private func writeVsCodeKeybinding(appFolder: String, command: String, tokens: [String]) -> Result<String, Error> {
        let formatted: String
        if Self.isKeySequence(tokens) {
            guard let seq = Self.configSequence(tokens, style: .vsCode) else {
                return .failure(RebindError.invalidChord("Each step of a key sequence must be one chord with a key \(appFolder) can name (e.g. ⌘ K then ⌘ S)."))
            }
            formatted = seq
        } else {
            guard let chord = KeyCodeMap.parseChords(from: tokens).first else {
                return .failure(RebindError.invalidChord("Provide a valid single chord for \(appFolder)."))
            }
            guard let single = Self.configChord(chord, style: .vsCode) else {
                return .failure(RebindError.invalidChord("\(appFolder) has no key name for \(chord.key); pick another key."))
            }
            formatted = single
        }

        let path = homeDirectory
            .appendingPathComponent("Library/Application Support/\(appFolder)/User/keybindings.json")
        let fm = FileManager.default
        var existing: String? = nil
        if fm.fileExists(atPath: path.path) {
            guard let raw = try? String(contentsOf: path, encoding: .utf8) else {
                return .failure(RebindError.validationFailed("Could not read \(appFolder) keybindings.json, so it was left untouched."))
            }
            existing = raw
        }
        // Never replace a file that exists but cannot be parsed: that would drop every other binding.
        guard let out = Self.mergedVsCodeKeybindings(existing: existing, command: command, key: formatted) else {
            return .failure(RebindError.validationFailed("\(appFolder) keybindings.json could not be parsed, so it was left untouched. Fix the file or change this shortcut inside \(appFolder)."))
        }
        do {
            try fm.createDirectory(at: path.deletingLastPathComponent(), withIntermediateDirectories: true)
            if existing != nil { try Self.backupConfigFile(path) }
            try out.write(to: path, options: .atomic)
            return .success("Updated \(command) → \(formatted) in \(appFolder) keybindings.json.")
        } catch {
            return .failure(error)
        }
    }

    private func removeVsCodeKeybinding(appFolder: String, command: String) -> Result<String, Error> {
        let path = homeDirectory
            .appendingPathComponent("Library/Application Support/\(appFolder)/User/keybindings.json")
        guard let raw = try? String(contentsOf: path, encoding: .utf8) else {
            return .success("No \(appFolder) keybinding override to remove.")
        }
        guard let out = Self.mergedVsCodeKeybindings(existing: raw, command: command, key: nil) else {
            return .failure(RebindError.validationFailed("\(appFolder) keybindings.json could not be parsed, so it was left untouched."))
        }
        do {
            try Self.backupConfigFile(path)
            try out.write(to: path, options: .atomic)
            return .success("Removed custom \(appFolder) binding for \(command).")
        } catch {
            return .failure(error)
        }
    }

    /// New keybindings.json contents with `command` bound to `key` (`key == nil` removes the command's
    /// entries). Returns nil when `existing` is not a JSONC array of objects; the caller must then leave
    /// the file untouched. Missing, empty and comment-only files count as an empty list.
    static func mergedVsCodeKeybindings(existing: String?, command: String, key: String?) -> Data? {
        var arr: [[String: Any]] = []
        if let raw = existing, !JSONCText.isBlank(raw) {
            guard let parsed = JSONCText.parse(raw) as? [[String: Any]] else { return nil }
            arr = parsed
        }
        if let key = key {
            if let idx = arr.firstIndex(where: { ($0["command"] as? String) == command }) {
                arr[idx]["key"] = key
            } else {
                arr.append(["key": key, "command": command])
            }
        } else {
            arr.removeAll { ($0["command"] as? String) == command }
        }
        return try? JSONSerialization.data(withJSONObject: arr, options: [.prettyPrinted, .sortedKeys])
    }

    /// New Antigravity CLI keybindings.json contents (`key == nil` removes the override). Returns nil when
    /// `existing` is not a JSON object; the caller must then leave the file untouched.
    static func mergedAntigravityCLIKeybindings(existing: String?, command: String, key: String?) -> Data? {
        var dict: [String: Any] = [:]
        if let raw = existing, !JSONCText.isBlank(raw) {
            guard let parsed = JSONCText.parse(raw) as? [String: Any] else { return nil }
            dict = parsed
        }
        if let key = key {
            dict[command] = [key]
        } else {
            dict.removeValue(forKey: command)
        }
        return try? JSONSerialization.data(withJSONObject: dict, options: [.prettyPrinted, .sortedKeys])
    }

    /// Copies `path` to `<name>.keysight.<timestamp>.bak` beside it and keeps only the newest `keep` copies.
    @discardableResult
    static func backupConfigFile(_ path: URL, keep: Int = 5, now: Date = Date()) throws -> URL {
        let fm = FileManager.default
        let stamp = DateFormatter()
        stamp.locale = Locale(identifier: "en_US_POSIX")
        stamp.dateFormat = "yyyyMMdd-HHmmss-SSS"
        let prefix = path.lastPathComponent + ".keysight."
        let suffix = ".bak"
        let dir = path.deletingLastPathComponent()
        let dest = dir.appendingPathComponent(prefix + stamp.string(from: now) + suffix)
        if fm.fileExists(atPath: dest.path) { try fm.removeItem(at: dest) }
        try fm.copyItem(at: path, to: dest)
        let backups = ((try? fm.contentsOfDirectory(atPath: dir.path)) ?? [])
            .filter { $0.hasPrefix(prefix) && $0.hasSuffix(suffix) && $0.count > prefix.count + suffix.count }
            .sorted()
        if backups.count > keep {
            for old in backups.prefix(backups.count - keep) {
                try? fm.removeItem(at: dir.appendingPathComponent(old))
            }
        }
        return dest
    }

    // MARK: - Backend 7: Antigravity CLI keybindings.json

    private func writeAntigravityCLIBinding(command: String, tokens: [String]) -> Result<String, Error> {
        guard let chord = KeyCodeMap.parseChords(from: tokens).first else {
            return .failure(RebindError.invalidChord("Provide a valid chord for Antigravity CLI."))
        }
        guard let formatted = Self.configChord(chord, style: .vsCode) else {
            return .failure(RebindError.invalidChord("Antigravity CLI has no key name for \(chord.key); pick another key."))
        }

        let path = homeDirectory.appendingPathComponent(".gemini/antigravity-cli/keybindings.json")
        let fm = FileManager.default
        var existing: String? = nil
        if fm.fileExists(atPath: path.path) {
            guard let raw = try? String(contentsOf: path, encoding: .utf8) else {
                return .failure(RebindError.validationFailed("Could not read the Antigravity CLI keybindings.json, so it was left untouched."))
            }
            existing = raw
        }
        guard let out = Self.mergedAntigravityCLIKeybindings(existing: existing, command: command, key: formatted) else {
            return .failure(RebindError.validationFailed("The Antigravity CLI keybindings.json could not be parsed, so it was left untouched."))
        }
        do {
            try fm.createDirectory(at: path.deletingLastPathComponent(), withIntermediateDirectories: true)
            if existing != nil { try Self.backupConfigFile(path) }
            try out.write(to: path, options: .atomic)
            return .success("Saved \(command) → \(formatted) in ~/.gemini/antigravity-cli/keybindings.json.")
        } catch {
            return .failure(error)
        }
    }

    private func removeAntigravityCLIBinding(command: String) -> Result<String, Error> {
        let path = homeDirectory.appendingPathComponent(".gemini/antigravity-cli/keybindings.json")
        guard let raw = try? String(contentsOf: path, encoding: .utf8) else {
            return .success("No CLI override to remove.")
        }
        guard let out = Self.mergedAntigravityCLIKeybindings(existing: raw, command: command, key: nil) else {
            return .failure(RebindError.validationFailed("The Antigravity CLI keybindings.json could not be parsed, so it was left untouched."))
        }
        do {
            try Self.backupConfigFile(path)
            try out.write(to: path, options: .atomic)
            return .success("Reset Antigravity CLI binding for \(command).")
        } catch {
            return .failure(error)
        }
    }

    // MARK: - Open Native App Shortcut Settings Helpers

    public func openExternalShortcutSettings(for appID: String) {
        switch appID {
        case "layer.spaceman", "anomaly.spaceman":
            let p = Process()
            p.executableURL = URL(fileURLWithPath: "/opt/homebrew/bin/spaceman")
            p.arguments = ["open", "shortcuts"]
            try? p.run()
        case "layer.keychron":
            openKeychronLauncher()
        case "layer.macos":
            if let u = URL(string: "x-apple.systempreferences:com.apple.Keyboard-Settings.extension") {
                NSWorkspace.shared.open(u)
            }
        default:
            if let u = URL(string: "x-apple.systempreferences:com.apple.Keyboard-Settings.extension") {
                NSWorkspace.shared.open(u)
            }
        }
    }

    public func openKeychronLauncher() {
        let pwa = homeDirectory
            .appendingPathComponent("Applications/Chrome Apps.localized/Keychron Launcher.app")
        if FileManager.default.fileExists(atPath: pwa.path) {
            NSWorkspace.shared.open(pwa)
        } else if let u = URL(string: "https://launcher.keychron.com") {
            NSWorkspace.shared.open(u)
        }
    }

    public enum RebindError: LocalizedError {
        case invalidChord(String)
        case fileMissing(String)
        case validationFailed(String)
        case commandFailed(String)

        public var errorDescription: String? {
            switch self {
            case .invalidChord(let m), .validationFailed(let m), .commandFailed(let m): return m
            case .fileMissing(let p): return "Config file not found: \(p)"
            }
        }
    }
}
