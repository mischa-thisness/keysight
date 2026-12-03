import AppKit
import Carbon
import Foundation

// MARK: - Modifier Bitmask (Canonical)

public struct KeyModifiers: OptionSet, Codable, Hashable, Sendable {
    public let rawValue: UInt32
    public init(rawValue: UInt32) { self.rawValue = rawValue }

    public static let control = KeyModifiers(rawValue: 1 << 0)
    public static let option  = KeyModifiers(rawValue: 1 << 1)
    public static let shift   = KeyModifiers(rawValue: 1 << 2)
    public static let command = KeyModifiers(rawValue: 1 << 3)
    public static let fn      = KeyModifiers(rawValue: 1 << 4)

    public static let hyper3: KeyModifiers = [.control, .option, .command]
    public static let hyper4: KeyModifiers = [.control, .option, .shift, .command]

    public var symbols: [String] {
        var out: [String] = []
        if contains(.fn)      { out.append("🌐") }
        if contains(.control) { out.append("⌃") }
        if contains(.option)  { out.append("⌥") }
        if contains(.shift)   { out.append("⇧") }
        if contains(.command) { out.append("⌘") }
        return out
    }

    public init(cgFlags: CGEventFlags) {
        var m: KeyModifiers = []
        if cgFlags.contains(.maskControl)   { m.insert(.control) }
        if cgFlags.contains(.maskAlternate) { m.insert(.option) }
        if cgFlags.contains(.maskShift)     { m.insert(.shift) }
        if cgFlags.contains(.maskCommand)   { m.insert(.command) }
        if cgFlags.contains(.maskSecondaryFn) { m.insert(.fn) }
        self = m
    }

    public init(nsFlags: NSEvent.ModifierFlags) {
        var m: KeyModifiers = []
        if nsFlags.contains(.control)  { m.insert(.control) }
        if nsFlags.contains(.option)   { m.insert(.option) }
        if nsFlags.contains(.shift)    { m.insert(.shift) }
        if nsFlags.contains(.command)  { m.insert(.command) }
        if nsFlags.contains(.function) { m.insert(.fn) }
        self = m
    }

    /// Decode Accessibility `AXMenuItemCmdModifiers` bitmask:
    /// bit 0 (1) = Shift, bit 1 (2) = Option, bit 2 (4) = Control, bit 3 (8) = NO Command!
    /// (Default 0 means Command only.)
    public init(axMenuModifiers: Int) {
        var m: KeyModifiers = []
        if (axMenuModifiers & 4) != 0 { m.insert(.control) }
        if (axMenuModifiers & 2) != 0 { m.insert(.option) }
        if (axMenuModifiers & 1) != 0 { m.insert(.shift) }
        if (axMenuModifiers & 8) == 0 { m.insert(.command) }
        self = m
    }

    public var carbonFlags: UInt32 {
        var f: UInt32 = 0
        if contains(.command) { f |= UInt32(cmdKey) }
        if contains(.option)  { f |= UInt32(optionKey) }
        if contains(.control) { f |= UInt32(controlKey) }
        if contains(.shift)   { f |= UInt32(shiftKey) }
        return f
    }
}

// MARK: - Canonical Key Chord for Live Matching & Trainer

public struct KeyChord: Codable, Hashable, Sendable {
    public let modifiers: KeyModifiers
    public let key: String          // Normalized uppercase label: "K", "↑", "Tab", "Space", "1", etc.
    public let keyCode: UInt16?     // Optional ANSI hardware CGKeyCode

    public init(modifiers: KeyModifiers, key: String, keyCode: UInt16? = nil) {
        self.modifiers = modifiers
        self.key = KeyCodeMap.normalizeKeyLabel(key)
        self.keyCode = keyCode ?? KeyCodeMap.keyCode(forLabel: self.key)
    }

    public var tokens: [String] {
        modifiers.symbols + [key]
    }

    public var displayString: String {
        tokens.joined(separator: " ")
    }

    /// Match a live keyboard event against this chord (ignores Fn flag on arrow/F-keys automatically).
    public func matches(modifiers pressedMods: KeyModifiers, keyCode pressedCode: UInt16, characters: String?) -> Bool {
        let expectedMods = modifiers
        var actualMods = pressedMods

        // macOS automatically sets .maskSecondaryFn when arrow keys, Delete, Home/End, PageUp/Down, or F-keys are pressed.
        let autoFnKeys: Set<String> = [
            "↑", "↓", "←", "→", "⌦", "Home", "End", "PgUp", "PgDn",
            "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12", "F13", "F14", "F15", "F16", "F17", "F18", "F19", "F20"
        ]
        if autoFnKeys.contains(key) && !expectedMods.contains(.fn) {
            actualMods.remove(.fn)
        }
        // Special case: shifted punctuation like "?" (Shift + /), "+" (Shift + =), "_" (Shift + -), "!" (Shift + 1), "#" (Shift + 3)
        let shiftedSymbols: [String: String] = ["?": "/", "+": "=", "_": "-", "!": "1", "#": "3", "~": "`", "|": "\\", "@": "2"]
        if let baseKey = shiftedSymbols[key], !expectedMods.contains(.shift) {
            if actualMods.contains(.shift) {
                var modsWithoutShift = actualMods
                modsWithoutShift.remove(.shift)
                if modsWithoutShift == expectedMods {
                    if let baseCode = KeyCodeMap.keyCode(forLabel: baseKey), baseCode == pressedCode {
                        return true
                    }
                }
            }
        }

        if expectedMods != actualMods {
            return false
        }

        if let expectedCode = keyCode, expectedCode == pressedCode {
            return true
        }
        if let chars = characters, !chars.isEmpty {
            let norm = KeyCodeMap.normalizeKeyLabel(chars)
            if norm.caseInsensitiveCompare(key) == .orderedSame {
                return true
            }
        }
        return false
    }
}

// MARK: - Complete macOS Virtual KeyCode & AX Glyph Table

public enum KeyCodeMap {
    /// Device-specific modifier flags from IOKit/IOLLEvent.h
    public static let deviceLeftCmdMask: UInt64  = 0x00000008
    public static let deviceRightCmdMask: UInt64 = 0x00000010
    public static let deviceLeftOptMask: UInt64  = 0x00000020
    public static let deviceRightOptMask: UInt64 = 0x00000040
    public static let deviceLeftShiftMask: UInt64 = 0x00000002
    public static let deviceRightShiftMask: UInt64 = 0x00000004
    public static let deviceLeftCtrlMask: UInt64 = 0x00000001
    public static let deviceRightCtrlMask: UInt64 = 0x00002000

    public static let leftCmdKeyCode: UInt16  = 55
    public static let rightCmdKeyCode: UInt16 = 54
    public static let leftOptKeyCode: UInt16  = 58
    public static let rightOptKeyCode: UInt16 = 61
    public static let leftCtrlKeyCode: UInt16 = 59
    public static let rightCtrlKeyCode: UInt16 = 62
    public static let leftShiftKeyCode: UInt16 = 56
    public static let rightShiftKeyCode: UInt16 = 60

    public static let keyCodeToLabel: [UInt16: String] = [
        0: "A", 1: "S", 2: "D", 3: "F", 4: "H", 5: "G", 6: "Z", 7: "X", 8: "C", 9: "V",
        11: "B", 12: "Q", 13: "W", 14: "E", 15: "R", 16: "Y", 17: "T",
        18: "1", 19: "2", 20: "3", 21: "4", 22: "6", 23: "5", 24: "=", 25: "9", 26: "7",
        27: "-", 28: "8", 29: "0", 30: "]", 31: "O", 32: "U", 33: "[", 34: "I", 35: "P",
        36: "Enter", 37: "L", 38: "J", 39: "'", 40: "K", 41: ";", 42: "\\", 43: ",",
        44: "/", 45: "N", 46: "M", 47: ".", 48: "Tab", 49: "Space", 50: "`", 51: "⌫",
        53: "Esc",
        57: "Caps",
        64: "F17", 65: "KP.", 67: "KP*", 69: "KP+", 71: "Clear", 75: "KP/", 76: "KPEnt", 78: "KP-",
        79: "F18", 80: "F19", 81: "KP=",
        82: "KP0", 83: "KP1", 84: "KP2", 85: "KP3", 86: "KP4", 87: "KP5", 88: "KP6", 89: "KP7",
        90: "F20", 91: "KP8", 92: "KP9",
        96: "F5", 97: "F6", 98: "F7", 99: "F3", 100: "F8", 101: "F9", 103: "F11",
        105: "F13", 106: "F16", 107: "F14", 109: "F10", 111: "F12", 113: "F15",
        114: "Help",
        115: "Home", 116: "PgUp", 117: "⌦", 118: "F4", 119: "End", 120: "F2", 121: "PgDn", 122: "F1",
        123: "←", 124: "→", 125: "↓", 126: "↑"
    ]

    public static let labelToKeyCode: [String: UInt16] = {
        var map: [String: UInt16] = [:]
        for (code, label) in keyCodeToLabel {
            map[label.uppercased()] = code
            map[label] = code
        }
        // Aliases
        map["RETURN"] = 36
        map["ENTER"] = 36
        map["⏎"] = 36
        map["↩"] = 36
        map["ESCAPE"] = 53
        map["ESC"] = 53
        map["⎋"] = 53
        map["TAB"] = 48
        map["⇥"] = 48
        map["SPACE"] = 49
        map["SPACEBAR"] = 49
        map["␣"] = 49
        map["BACKSPACE"] = 51
        map["DELETE"] = 51
        map["⌫"] = 51
        map["FORWARDDELETE"] = 117
        map["DEL"] = 117
        map["⌦"] = 117
        map["LEFT"] = 123
        map["RIGHT"] = 124
        map["DOWN"] = 125
        map["UP"] = 126
        map["GRAVE"] = 50
        map["BACKTICK"] = 50
        map["TILDE"] = 50
        map["~"] = 50
        map["MINUS"] = 27
        map["_"] = 27
        map["EQUAL"] = 24
        map["PLUS"] = 24
        map["+"] = 24
        map["SLASH"] = 44
        map["?"] = 44
        map["BACKSLASH"] = 42
        map["|"] = 42
        map["COMMA"] = 43
        map["PERIOD"] = 47
        map["SEMICOLON"] = 41
        map["QUOTE"] = 39
        map["LEFTBRACKET"] = 33
        map["RIGHTBRACKET"] = 30
        map["PAGEUP"] = 116
        map["PAGEDOWN"] = 121
        map["PGUP"] = 116
        map["PGDN"] = 121
        map["CAPSLOCK"] = 57
        map["CAPS"] = 57
        return map
    }()

    /// Apple HIToolbox MenuGlyph constants (`AXMenuItemCmdGlyph`)
    public static let axGlyphToLabel: [Int: String] = [
        2: "Tab",
        3: "Tab",
        4: "Enter",
        5: "⇧",
        6: "⌃",
        7: "⌥",
        9: "Space",
        10: "⌦",
        11: "Enter",
        12: "Return",
        15: "Space",
        16: "Space",
        17: "⌘",
        18: "✓",
        19: "◆",
        20: "",
        23: "⌫",
        24: "←",
        25: "→",
        26: "↑",
        27: "Esc",
        28: "Clear",
        98: "PgUp",
        99: "Caps",
        100: "←",
        101: "→",
        102: "↖",
        103: "Help",
        104: "↑",
        105: "↘",
        106: "↓",
        107: "PgDn",
        108: "Home",
        109: "End",
        111: "F1", 112: "F2", 113: "F3", 114: "F4", 115: "F5", 116: "F6",
        117: "F7", 118: "F8", 119: "F9", 120: "F10", 121: "F11", 122: "F12",
        135: "F13", 136: "F14", 137: "F15", 140: "⏏",
        143: "F16", 144: "F17", 145: "F18", 146: "F19"
    ]

    public static func label(forKeyCode code: UInt16) -> String {
        keyCodeToLabel[code] ?? "Key(\(code))"
    }

    public static func keyCode(forLabel label: String) -> UInt16? {
        let trimmed = label.trimmingCharacters(in: .whitespacesAndNewlines)
        return labelToKeyCode[trimmed] ?? labelToKeyCode[trimmed.uppercased()]
    }

    /// Splits chord text into raw tokens on whitespace and '+', keeping '+' as a key wherever it is one: "⌘++",
    /// "⌘ +" (the editor's own space join of ["⌘", "+"]), "⌘ + +" and "+" all end in a "+" token. Labels that
    /// end in '+' ("KP+") stay whole.
    public static func splitChordText(_ expr: String) -> [String] {
        var tokens: [String] = []
        var cur = ""
        var expectKey = true      // at the start, or right after a '+' separator: a '+' here is the key
        var danglingPlus = false  // the last thing seen was a '+' separator with nothing after it yet
        func flush() {
            guard !cur.isEmpty else { return }
            tokens.append(cur)
            cur = ""
            expectKey = false
            danglingPlus = false
        }
        let chars = Array(expr)
        for (i, c) in chars.enumerated() {
            if c.isWhitespace { flush(); continue }
            if c != "+" { cur.append(c); continue }
            if !cur.isEmpty {
                let atTokenEnd = i + 1 >= chars.count || chars[i + 1].isWhitespace || chars[i + 1] == "+"
                if atTokenEnd && keyCode(forLabel: cur + "+") != nil {
                    cur.append("+")
                    flush()
                    continue
                }
                flush()
            } else if expectKey {
                tokens.append("+")
                expectKey = false
                danglingPlus = false
                continue
            }
            expectKey = true
            danglingPlus = true
        }
        flush()
        if danglingPlus { tokens.append("+") }
        return tokens
    }

    /// The modifier a token names, in any spelling or case KeySight's platforms and agents use ("⌘", "Cmd",
    /// "command", "Win", "super", "meta"; "⌃", "ctrl", "Control"; ...), or nil for a key or separator token.
    public static func modifier(forToken raw: String) -> KeyModifiers? {
        switch raw.trimmingCharacters(in: .whitespaces).lowercased() {
        case "⌘", "cmd", "command", "super", "meta", "win", "windows": return .command
        case "⌥", "opt", "option", "alt": return .option
        case "⌃", "ctrl", "control": return .control
        case "⇧", "shift": return .shift
        case "🌐", "fn", "globe": return .fn
        case "✦", "hyper": return .hyper4
        default: return nil
        }
    }

    /// `tokens` with every modifier spelling replaced by KeySight's macOS label (`["control", "k"]` becomes
    /// `["⌃", "k"]`); key and separator tokens are kept as they are.
    public static func normalizedModifierTokens(_ tokens: [String]) -> [String] {
        tokens.map { t in
            guard let m = modifier(forToken: t) else { return t }
            switch m {
            case .command: return "⌘"
            case .option: return "⌥"
            case .control: return "⌃"
            case .shift: return "⇧"
            case .fn: return "🌐"
            default: return "✦"
            }
        }
    }

    public static func isModifierToken(_ raw: String) -> Bool {
        switch raw.trimmingCharacters(in: .whitespaces).lowercased() {
        case "⌘", "cmd", "command", "super", "meta", "win", "windows",
             "⌥", "opt", "option", "alt",
             "⌃", "ctrl", "control",
             "⇧", "shift",
             "🌐", "fn", "globe",
             "✦", "hyper":
            return true
        default:
            return false
        }
    }

    /// Context-aware separator classifier shared by chord parsing and UI keycap rendering.
    /// Treats `"/"` as a keycap when standalone (`["/"]`) or directly following modifiers (`["⌃", "⌥", "⌘", "/"]`, `["⌘", "/"]`),
    /// and as an alternative separator when placed between two non-modifier expressions (`["⌥", "↑", "/", "↓"]`).
    public static func separatorIndices(in tokens: [String]) -> Set<Int> {
        var result: Set<Int> = []
        var segmentTokens: [String] = []

        for (i, raw) in tokens.enumerated() {
            let t = raw.trimmingCharacters(in: .whitespaces)
            let low = t.lowercased()
            if low == "or" || low == "then" || low == "to" || t == "–" {
                result.insert(i)
                segmentTokens.removeAll(keepingCapacity: true)
            } else if t == "/" {
                let hasNonModBefore = !segmentTokens.isEmpty && !segmentTokens.allSatisfy(isModifierToken)
                let hasNext = (i + 1) < tokens.count
                if hasNonModBefore && hasNext {
                    result.insert(i)
                    segmentTokens.removeAll(keepingCapacity: true)
                } else {
                    segmentTokens.append(t)
                }
            } else if !t.isEmpty {
                segmentTokens.append(t)
            }
        }
        return result
    }

    public static func isSeparatorToken(_ tokens: [String], at index: Int) -> Bool {
        guard index >= 0 && index < tokens.count else { return false }
        return separatorIndices(in: tokens).contains(index)
    }

    public static func normalizeKeyLabel(_ raw: String) -> String {
        let s = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        switch s.lowercased() {
        case "cmd", "command", "super", "meta", "win", "windows", "⌘": return "⌘"
        case "opt", "option", "alt", "⌥": return "⌥"
        case "ctrl", "control", "⌃": return "⌃"
        case "shift", "⇧": return "⇧"
        case "fn", "globe", "🌐": return "🌐"
        case "enter", "return", "⏎", "↩", "\r", "\n": return "Enter"
        case "esc", "escape", "⎋": return "Esc"
        case "tab", "⇥", "\t": return "Tab"
        case "space", "spacebar", "␣", " ": return "Space"
        case "backspace", "delete", "⌫", "\u{08}", "\u{7F}": return "⌫"
        case "del", "forwarddelete", "⌦": return "⌦"
        case "left", "←", "\u{F702}": return "←"
        case "right", "→", "\u{F703}": return "→"
        case "up", "↑", "\u{F700}": return "↑"
        case "down", "↓", "\u{F701}": return "↓"
        case "pageup", "pgup", "\u{F72C}": return "PgUp"
        case "pagedown", "pgdn", "\u{F72D}": return "PgDn"
        case "home", "\u{F729}": return "Home"
        case "end", "\u{F72B}": return "End"
        case "eject", "⏏": return "⏏"
        case "plus": return "+"
        case "minus": return "-"
        case "equal": return "="
        case "slash": return "/"
        case "backslash": return "\\"
        case "grave", "backtick": return "`"
        default:
            if s.count == 1 {
                return s.uppercased()
            }
            return s
        }
    }

    private static func expandDigitRange(start: String, end: String) -> [String]? {
        guard start.count == 1, end.count == 1,
              let s = Int(start), let e = Int(end),
              (0...9).contains(s), (0...9).contains(e) else {
            return nil
        }
        if s == 1 && e == 0 {
            return ["1", "2", "3", "4", "5", "6", "7", "8", "9", "0"]
        }
        guard s <= e else { return nil }
        return (s...e).map(String.init)
    }

    private static func isNonChordPhraseToken(_ t: String) -> Bool {
        let low = t.lowercased()
        if low == "to" || low == "then" { return true }
        return t.contains("Click") || t.contains("Hold") || t.contains("2×")
            || t.contains("Swipe") || t.contains("Button") || t.contains("Titlebar")
            || t.contains("Power") || t.contains("⏏") || t.contains("Double-tap")
            || t.contains("Drag") || t.contains("Knob")
    }

    /// Parse display tokens like `["⌘", "⇧", "P"]`, `["⌃", "⌥", "⌘", "/"]`, `["⌥", "↑", "/", "↓"]`,
    /// or `["⌘", "1", "–", "4"]` into playable KeyChords for live training and usage tracking.
    public static func parseChords(from tokens: [String]) -> [KeyChord] {
        guard !tokens.isEmpty else { return [] }

        // Multi-step sequences (`then`) or mouse/hardware gestures cannot be matched as a single keypress chord.
        for raw in tokens {
            let t = raw.trimmingCharacters(in: .whitespaces)
            if t.lowercased() == "then" || t.contains("Titlebar") || t.contains("Hold ") || t.contains("Click") || t.contains("Swipe") || t.contains("Drag") {
                return []
            }
        }

        // Split alternatives on context-aware "/" and "or" (preserving literal "/" keys like ⌃⌥⌘/ or /)
        let seps = separatorIndices(in: tokens)
        var segments: [[String]] = [[]]
        for (i, rawTok) in tokens.enumerated() {
            let t = rawTok.trimmingCharacters(in: .whitespaces)
            if t.isEmpty { continue }
            if seps.contains(i) && (t == "/" || t.lowercased() == "or") {
                if !segments[segments.count - 1].isEmpty {
                    segments.append([])
                }
            } else {
                segments[segments.count - 1].append(t)
            }
        }

        // First segment's modifiers may carry over to bare keys in subsequent segments (e.g. ["⌥", "↑", "/", "↓"])
        var inheritedMods: KeyModifiers = []
        var chords: [KeyChord] = []

        for (idx, seg) in segments.enumerated() {
            if seg.isEmpty { continue }
            var mods: KeyModifiers = []
            var keys: [String] = []
            var hasNonChordPhrase = false

            // Handle split numeric range inside a segment, e.g. ["⌘", "1", "–", "4"] or ["⌥", "1", "–", "0"]
            if let dashIdx = seg.firstIndex(of: "–"), dashIdx > 0, dashIdx + 1 < seg.count,
               let expanded = expandDigitRange(start: seg[dashIdx - 1], end: seg[dashIdx + 1]) {
                for tok in seg[0..<(dashIdx - 1)] {
                    if let m = modifier(forToken: tok) { mods.formUnion(m) } else { hasNonChordPhrase = true }
                }
                if !hasNonChordPhrase {
                    if idx == 0 { inheritedMods = mods }
                    else if mods.isEmpty && !inheritedMods.isEmpty { mods = inheritedMods }
                    for d in expanded {
                        chords.append(KeyChord(modifiers: mods, key: d))
                    }
                }
                continue
            }

            for t in seg {
                if isNonChordPhraseToken(t) || t == "–" {
                    hasNonChordPhrase = true
                    break
                }
                if let m = modifier(forToken: t) {
                    mods.formUnion(m)
                    continue
                }
                // Handle compact range token like "1–9", "1–4", "1–0"
                if t.contains("–") {
                    let parts = t.split(separator: "–", maxSplits: 1).map { String($0).trimmingCharacters(in: .whitespaces) }
                    if parts.count == 2, let expanded = expandDigitRange(start: parts[0], end: parts[1]) {
                        keys.append(contentsOf: expanded)
                    } else {
                        hasNonChordPhrase = true
                    }
                } else {
                    keys.append(normalizeKeyLabel(t))
                }
            }

            if hasNonChordPhrase { continue }
            if idx == 0 {
                inheritedMods = mods
            } else if mods.isEmpty && !inheritedMods.isEmpty {
                mods = inheritedMods
            }

            for k in keys {
                if keyCode(forLabel: k) != nil || k.count == 1 {
                    chords.append(KeyChord(modifiers: mods, key: k))
                }
            }
        }

        return chords
    }
}
