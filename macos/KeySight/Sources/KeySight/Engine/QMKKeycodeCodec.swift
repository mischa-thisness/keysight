import Foundation

// MARK: - Physical Key Descriptor for Keychron Q12 HE (Southpaw ANSI 6x19 + Rotary Knob)

public struct Q12PhysicalKey: Identifiable, Hashable, Sendable {
    public let id: String
    public let row: Int
    public let col: Int
    public let x: Double          // Visual layout X in standard 1u units
    public let y: Double          // Visual layout Y in standard 1u units
    public let width: Double      // Width in 1u units
    public let height: Double     // Height in 1u units
    public let physicalLegend: String
    public let factoryMacCode: UInt16
    public let factoryWinCode: UInt16
    public let isEncoderClick: Bool

    public init(
        row: Int, col: Int, x: Double, y: Double,
        width: Double = 1.0, height: Double = 1.0,
        legend: String, factoryMacCode: UInt16 = 0, factoryWinCode: UInt16 = 0, isEncoderClick: Bool = false
    ) {
        self.id = "r\(row)c\(col)"
        self.row = row
        self.col = col
        self.x = x
        self.y = y
        self.width = width
        self.height = height
        self.physicalLegend = legend
        self.factoryMacCode = factoryMacCode
        self.factoryWinCode = factoryWinCode
        self.isEncoderClick = isEncoderClick
    }

    public func factoryCode(forLayer layer: Int) -> UInt16 {
        if layer == 2 {
            return factoryWinCode != 0 ? factoryWinCode : factoryMacCode
        }
        return factoryMacCode
    }
}

public struct QMKDecodedKey: Hashable, Sendable {
    public let code: UInt16
    public let shortLabel: String       // Fits on keycap (e.g. "F13", "⌃⌘Q", "M0", "MO1", "Vol+")
    public let fullName: String         // Human title (e.g. "Lock Screen / ⌃ ⌘ Q", "Bluetooth Host 1")
    public let description: String      // Plain-English explanation
    public let tokens: [String]         // KeySight keycap tokens if represents a chord/key
    public let category: String         // "Basic", "Shortcut Chord", "Layer", "Macro", "Media", "Keychron", "RGB", "Transparent"
    public let isCustomShortcutChord: Bool
}

// MARK: - Complete QMK / VIA v12 / Keychron Q12 HE Keycode Codec

public enum QMKKeycodeCodec {
    public static let matrixRows = 6
    public static let matrixCols = 19

    // Standard HID basic keycode table (0x0000 .. 0x00FF)
    public static let hidCodeToLabel: [UInt8: (short: String, full: String)] = [
        0x00: ("—", "None (No-Op)"),
        0x01: ("▽", "Transparent (Pass to lower layer)"),
        0x04: ("A", "A"), 0x05: ("B", "B"), 0x06: ("C", "C"), 0x07: ("D", "D"),
        0x08: ("E", "E"), 0x09: ("F", "F"), 0x0A: ("G", "G"), 0x0B: ("H", "H"),
        0x0C: ("I", "I"), 0x0D: ("J", "J"), 0x0E: ("K", "K"), 0x0F: ("L", "L"),
        0x10: ("M", "M"), 0x11: ("N", "N"), 0x12: ("O", "O"), 0x13: ("P", "P"),
        0x14: ("Q", "Q"), 0x15: ("R", "R"), 0x16: ("S", "S"), 0x17: ("T", "T"),
        0x18: ("U", "U"), 0x19: ("V", "V"), 0x1A: ("W", "W"), 0x1B: ("X", "X"),
        0x1C: ("Y", "Y"), 0x1D: ("Z", "Z"),
        0x1E: ("1", "1"), 0x1F: ("2", "2"), 0x20: ("3", "3"), 0x21: ("4", "4"), 0x22: ("5", "5"),
        0x23: ("6", "6"), 0x24: ("7", "7"), 0x25: ("8", "8"), 0x26: ("9", "9"), 0x27: ("0", "0"),
        0x28: ("Enter", "Return / Enter"), 0x29: ("Esc", "Escape"),
        0x2A: ("⌫", "Backspace"), 0x2B: ("Tab", "Tab"), 0x2C: ("Space", "Spacebar"),
        0x2D: ("-", "Minus (-)"), 0x2E: ("=", "Equal (=)"),
        0x2F: ("[", "Left Bracket ([)"), 0x30: ("]", "Right Bracket (])"), 0x31: ("\\", "Backslash (\\)"),
        0x33: (";", "Semicolon (;)"), 0x34: ("'", "Quote (')"), 0x35: ("`", "Grave / Backtick (`)"),
        0x36: (",", "Comma (,)"), 0x37: (".", "Period (.)"), 0x38: ("/", "Slash (/)"),
        0x39: ("Caps", "Caps Lock"),
        0x3A: ("F1", "F1"), 0x3B: ("F2", "F2"), 0x3C: ("F3", "F3"), 0x3D: ("F4", "F4"),
        0x3E: ("F5", "F5"), 0x3F: ("F6", "F6"), 0x40: ("F7", "F7"), 0x41: ("F8", "F8"),
        0x42: ("F9", "F9"), 0x43: ("F10", "F10"), 0x44: ("F11", "F11"), 0x45: ("F12", "F12"),
        0x46: ("PrtSc", "Print Screen"), 0x47: ("ScrLk", "Scroll Lock"), 0x48: ("Pause", "Pause"),
        0x49: ("Ins", "Insert"), 0x4A: ("Home", "Home"), 0x4B: ("PgUp", "Page Up"),
        0x4C: ("⌦", "Forward Delete"), 0x4D: ("End", "End"), 0x4E: ("PgDn", "Page Down"),
        0x4F: ("→", "Right Arrow"), 0x50: ("←", "Left Arrow"), 0x51: ("↓", "Down Arrow"), 0x52: ("↑", "Up Arrow"),
        0x53: ("Num", "Num Lock / Clear"), 0x54: ("KP/", "Numpad /"), 0x55: ("KP*", "Numpad *"),
        0x56: ("KP-", "Numpad -"), 0x57: ("KP+", "Numpad +"), 0x58: ("KPEnt", "Numpad Enter"),
        0x59: ("KP1", "Numpad 1"), 0x5A: ("KP2", "Numpad 2"), 0x5B: ("KP3", "Numpad 3"),
        0x5C: ("KP4", "Numpad 4"), 0x5D: ("KP5", "Numpad 5"), 0x5E: ("KP6", "Numpad 6"),
        0x5F: ("KP7", "Numpad 7"), 0x60: ("KP8", "Numpad 8"), 0x61: ("KP9", "Numpad 9"),
        0x62: ("KP0", "Numpad 0"), 0x63: ("KP.", "Numpad ."),
        0x68: ("F13", "F13"), 0x69: ("F14", "F14"), 0x6A: ("F15", "F15"), 0x6B: ("F16", "F16"),
        0x6C: ("F17", "F17"), 0x6D: ("F18", "F18"), 0x6E: ("F19", "F19"), 0x6F: ("F20", "F20"),
        0x70: ("F21", "F21"), 0x71: ("F22", "F22"), 0x72: ("F23", "F23"), 0x73: ("F24", "F24"),
        // System & Media consumer keycodes in QMK basic range (0xA5..0xC2)
        0xA5: ("Power", "System Power"), 0xA6: ("Sleep", "System Sleep"), 0xA7: ("Wake", "System Wake"),
        0xA8: ("Mute", "Audio Mute"), 0xA9: ("Vol+", "Volume Up"), 0xAA: ("Vol-", "Volume Down"),
        0xAB: ("Next", "Next Track"), 0xAC: ("Prev", "Previous Track"), 0xAD: ("Stop", "Media Stop"),
        0xAE: ("Play", "Play / Pause"), 0xAF: ("Media", "Media Select"), 0xB0: ("Eject", "Media Eject"),
        0xB1: ("Mail", "Launch Mail"), 0xB2: ("Calc", "Launch Calculator"), 0xB3: ("MyPC", "My Computer"),
        0xB4: ("Srch", "Browser Search"), 0xB5: ("BHome", "Browser Home"), 0xB6: ("Back", "Browser Back"),
        0xB7: ("Fwd", "Browser Forward"), 0xB8: ("BStop", "Browser Stop"), 0xB9: ("Refr", "Browser Refresh"),
        0xBA: ("Fav", "Browser Favorites"), 0xBB: ("FFwd", "Media Fast Forward"), 0xBC: ("Rew", "Media Rewind"),
        0xBD: ("Bri+", "Display Brightness Up"), 0xBE: ("Bri-", "Display Brightness Down"),
        0xBF: ("CtlP", "Control Panel"), 0xC0: ("Asst", "Voice Assistant"),
        // Mouse keys (QMK 0xCD..0xDF)
        0xCD: ("Ms↑", "Mouse Up"), 0xCE: ("Ms↓", "Mouse Down"), 0xCF: ("Ms←", "Mouse Left"), 0xD0: ("Ms→", "Mouse Right"),
        0xD1: ("Btn1", "Mouse Left Click"), 0xD2: ("Btn2", "Mouse Right Click"), 0xD3: ("Btn3", "Mouse Middle Click"),
        0xD9: ("Wh↑", "Mouse Wheel Up"), 0xDA: ("Wh↓", "Mouse Wheel Down"),
        // Modifiers
        0xE0: ("L⌃", "Left Control"), 0xE1: ("L⇧", "Left Shift"),
        0xE2: ("L⌥", "Left Option / Alt"), 0xE3: ("L⌘", "Left Command / GUI"),
        0xE4: ("R⌃", "Right Control"), 0xE5: ("R⇧", "Right Shift"),
        0xE6: ("R⌥", "Right Option / Alt"), 0xE7: ("R⌘", "Right Command / GUI")
    ]

    /// Shifted punctuation symbols that require setting the QMK Shift bit (0x02) on their base HID code.
    private static let shiftedSymbolToHID: [String: UInt8] = [
        "?": 0x38, // /
        "+": 0x2E, // =
        "_": 0x2D, // -
        "~": 0x35, // `
        "!": 0x1E, // 1
        "@": 0x1F, // 2
        "#": 0x20, // 3
        "|": 0x31  // \
    ]

    public static let keyLabelToHIDCode: [String: UInt8] = {
        var map: [String: UInt8] = [:]
        for (code, info) in hidCodeToLabel {
            map[info.short.uppercased()] = code
            map[info.short] = code
        }
        map["ENTER"] = 0x28; map["RETURN"] = 0x28
        map["ESC"] = 0x29; map["ESCAPE"] = 0x29
        map["⌫"] = 0x2A; map["BACKSPACE"] = 0x2A
        map["TAB"] = 0x2B; map["SPACE"] = 0x2C
        map["⌦"] = 0x4C; map["DELETE"] = 0x4C; map["DEL"] = 0x4C
        map["→"] = 0x4F; map["←"] = 0x50; map["↓"] = 0x51; map["↑"] = 0x52
        map["PGUP"] = 0x4B; map["PGDN"] = 0x4E; map["HOME"] = 0x4A; map["END"] = 0x4D
        map["CAPSLOCK"] = 0x39; map["CAPS"] = 0x39
        return map
    }()

    /// Keychron Q12 HE custom keycodes (`0x7820..0x782A` RGB Matrix & `0x7E00..0x7E1F` Keychron Common)
    public static let keychronCustomNames: [UInt16: (short: String, full: String, desc: String, cat: String)] = [
        0x7820: ("RGB",  "RGB Toggle",          "Toggles keyboard RGB backlight on or off.", "RGB"),
        0x7821: ("RGB+", "RGB Next Mode",       "Cycles forward through Keychron RGB lighting effects.", "RGB"),
        0x7822: ("RGB-", "RGB Prev Mode",       "Cycles backward through Keychron RGB lighting effects.", "RGB"),
        0x7823: ("Hue+", "RGB Hue Up",          "Shifts RGB backlight hue forward.", "RGB"),
        0x7824: ("Hue-", "RGB Hue Down",        "Shifts RGB backlight hue backward.", "RGB"),
        0x7825: ("Sat+", "RGB Saturation Up",   "Increases RGB color saturation.", "RGB"),
        0x7826: ("Sat-", "RGB Saturation Down", "Decreases RGB color saturation.", "RGB"),
        0x7827: ("Val+", "RGB Brightness Up",   "Increases keyboard backlight brightness.", "RGB"),
        0x7828: ("Val-", "RGB Brightness Down", "Decreases keyboard backlight brightness.", "RGB"),
        0x7829: ("Spd+", "RGB Speed Up",        "Speeds up RGB lighting animation.", "RGB"),
        0x782A: ("Spd-", "RGB Speed Down",      "Slows down RGB lighting animation.", "RGB"),
        0x7E04: ("MCtl", "Mission Control",     "Opens macOS Mission Control (Keychron Mac F3).", "Keychron"),
        0x7E05: ("LPad", "Launchpad",           "Opens macOS Launchpad (Keychron Mac F4).", "Keychron"),
        0x7E08: ("Task", "Win Task View",       "Opens Windows Task View (Win+Tab).", "Keychron"),
        0x7E09: ("File", "Win File Explorer",   "Opens Windows File Explorer (Win+E).", "Keychron"),
        0x7E0A: ("Siri", "Siri / Dictation",    "Triggers macOS Siri / voice assistant.", "Keychron"),
        0x7E0B: ("Snap", "macOS Screenshot",    "Triggers macOS screenshot tool (⌘⇧4).", "Keychron"),
        0x7E0E: ("BT1",  "Bluetooth Host 1",    "Switches wireless keyboard to Bluetooth Host 1 (hold 4s to pair).", "Keychron"),
        0x7E0F: ("BT2",  "Bluetooth Host 2",    "Switches wireless keyboard to Bluetooth Host 2 (hold 4s to pair).", "Keychron"),
        0x7E10: ("BT3",  "Bluetooth Host 3",    "Switches wireless keyboard to Bluetooth Host 3 (hold 4s to pair).", "Keychron"),
        0x7E11: ("2.4G", "2.4GHz Wireless",     "Switches keyboard to 2.4GHz low-latency dongle mode.", "Keychron"),
        0x7E12: ("Batt", "Battery Indicator",   "Lights number row LEDs to show wireless battery percentage.", "Keychron"),
        0x7E16: ("Prof", "HE Profile / Game",   "Switches Keychron Hall Effect magnetic actuation profile.", "Keychron")
    ]

    private static func decodeModBits(_ modBits: UInt8) -> (tokens: [String], isRight: Bool) {
        let isRight = (modBits & 0x10) != 0
        var mods: [String] = []
        if (modBits & 0x01) != 0 { mods.append("⌃") }
        if (modBits & 0x04) != 0 { mods.append("⌥") }
        if (modBits & 0x02) != 0 { mods.append("⇧") }
        if (modBits & 0x08) != 0 { mods.append("⌘") }
        return (mods, isRight)
    }

    // MARK: - Decode 16-bit QMK Keycode

    public static func decode(_ code: UInt16) -> QMKDecodedKey {
        if code == 0x0000 {
            return QMKDecodedKey(code: code, shortLabel: "—", fullName: "Unassigned (KC_NO)", description: "Disabled key slot.", tokens: [], category: "Transparent", isCustomShortcutChord: false)
        }
        if code == 0x0001 {
            return QMKDecodedKey(code: code, shortLabel: "▽", fullName: "Transparent (KC_TRNS)", description: "Falls through to the active lower layer.", tokens: [], category: "Transparent", isCustomShortcutChord: false)
        }

        // 1. Basic HID keycode (0x0002..0x00FF)
        if code <= 0x00FF {
            let low = UInt8(code & 0xFF)
            if let info = hidCodeToLabel[low] {
                let isMedia = (0xA5...0xC0).contains(low)
                return QMKDecodedKey(
                    code: code,
                    shortLabel: info.short,
                    fullName: info.full,
                    description: "Hardware key \(info.full) (0x\(String(format: "%04X", code))).",
                    tokens: [info.short],
                    category: isMedia ? "Media" : "Basic",
                    isCustomShortcutChord: false
                )
            }
            return QMKDecodedKey(
                code: code,
                shortLabel: String(format: "0x%02X", low),
                fullName: String(format: "HID Key (0x%04X)", code),
                description: String(format: "Basic HID keycode 0x%04X.", code),
                tokens: [String(format: "0x%04X", code)],
                category: "Basic",
                isCustomShortcutChord: false
            )
        }

        // 2. QMK Modifier-Wrapped Shortcut Chord (0x0100..0x1FFF)
        // High byte bits: 0x01=Ctrl, 0x02=Shift, 0x04=Alt/Opt, 0x08=GUI/Cmd, 0x10=Right-side mods
        if code >= 0x0100 && code <= 0x1FFF {
            let modBits = UInt8((code >> 8) & 0x1F)
            let basic = UInt8(code & 0xFF)
            let keyShort = hidCodeToLabel[basic]?.short ?? String(format: "0x%02X", basic)
            let (mods, isRight) = decodeModBits(modBits)
            let tokens = mods + [keyShort]
            let sideTag = isRight ? "R" : ""
            let sideWord = isRight ? "Right-" : ""
            let compact = sideTag + tokens.joined()
            return QMKDecodedKey(
                code: code,
                shortLabel: compact,
                fullName: "\(sideWord)Hardware Chord \(tokens.joined(separator: " "))",
                description: "Single-tap QMK hardware shortcut sending \(sideWord.lowercased())\(tokens.joined(separator: " ")) directly from Keychron firmware.",
                tokens: tokens,
                category: "Shortcut Chord",
                isCustomShortcutChord: true
            )
        }

        // 3. Mod-Tap (0x2000..0x3FFF): Hold = Modifier, Tap = Basic Key
        if code >= 0x2000 && code <= 0x3FFF {
            let modBits = UInt8((code >> 8) & 0x1F)
            let basic = UInt8(code & 0xFF)
            let keyShort = hidCodeToLabel[basic]?.short ?? "?"
            let (mods, isRight) = decodeModBits(modBits)
            let sidePrefix = isRight ? "R" : ""
            let sideWord = isRight ? "Right " : ""
            let modStr = mods.count == 4 ? "✦" : (sidePrefix + mods.joined())
            return QMKDecodedKey(
                code: code,
                shortLabel: "\(modStr)/\(keyShort)",
                fullName: "Mod-Tap (Hold \(sideWord)\(mods.joined()), Tap \(keyShort))",
                description: "Tap for \(keyShort), or hold to act as \(sideWord)\(mods.joined(separator: "+")) in firmware.",
                tokens: mods + [keyShort],
                category: "Layer",
                isCustomShortcutChord: true
            )
        }

        // 4. Layer-Tap (0x4000..0x4FFF): LT(layer, kc)
        if code >= 0x4000 && code <= 0x4FFF {
            let layer = Int((code >> 8) & 0x0F)
            let basic = UInt8(code & 0xFF)
            let keyShort = hidCodeToLabel[basic]?.short ?? "?"
            return QMKDecodedKey(
                code: code,
                shortLabel: "L\(layer)/\(keyShort)",
                fullName: "Layer-Tap (Hold Layer \(layer), Tap \(keyShort))",
                description: "Tap for \(keyShort), or hold to momentarily activate Q12 HE Layer \(layer).",
                tokens: ["L\(layer)", keyShort],
                category: "Layer",
                isCustomShortcutChord: false
            )
        }

        // 4b. Layer-Mod (0x5000..0x51FF): LM(layer, mod)
        if code >= 0x5000 && code <= 0x51FF {
            let layer = Int((code >> 5) & 0x0F)
            let modBits = UInt8(code & 0x1F)
            let (mods, _) = decodeModBits(modBits)
            let modStr = mods.joined()
            return QMKDecodedKey(
                code: code,
                shortLabel: "LM\(layer)",
                fullName: "Layer-Mod (Layer \(layer) + \(modStr))",
                description: "Activates Layer \(layer) while holding \(modStr) in firmware.",
                tokens: ["LM\(layer)"] + mods,
                category: "Layer",
                isCustomShortcutChord: false
            )
        }

        // 5. Layer & One-Shot Mod Keys (QMK v0.21+ / VIA v12):
        // TO=0x5200, MO=0x5220, DF=0x5240, TG=0x5260, OSL=0x5280, OSM=0x52A0, TT=0x52C0, PDF=0x52E0
        if code >= 0x5200 && code <= 0x52FF {
            let low5 = UInt8(code & 0x1F)
            let kind = code & 0xFFE0
            if kind == 0x52A0 {
                let (mods, isRight) = decodeModBits(low5)
                let sideWord = isRight ? "Right " : ""
                let modStr = mods.isEmpty ? String(format: "0x%02X", low5) : mods.joined()
                return QMKDecodedKey(
                    code: code,
                    shortLabel: "OS\(modStr)",
                    fullName: "One-Shot \(sideWord)Modifier (\(modStr))",
                    description: "Applies \(sideWord)\(modStr) to the very next keypress without holding.",
                    tokens: mods.isEmpty ? [String(format: "0x%04X", code)] : mods,
                    category: "Layer",
                    isCustomShortcutChord: false
                )
            }
            let layer = Int(low5)
            let (short, full, desc): (String, String, String)
            switch kind {
            case 0x5200: (short, full, desc) = ("TO\(layer)",  "Switch to Layer \(layer)",           "Switches active Q12 HE keyboard layer to Layer \(layer).")
            case 0x5220: (short, full, desc) = ("Fn\(layer)",  "Momentary Layer \(layer) (MO)",      "Hold to activate Q12 HE Layer \(layer) while pressed.")
            case 0x5240: (short, full, desc) = ("DF\(layer)",  "Default Layer \(layer)",             "Sets Layer \(layer) as the base default layer.")
            case 0x5260: (short, full, desc) = ("TG\(layer)",  "Toggle Layer \(layer)",              "Toggles Q12 HE Layer \(layer) on or off.")
            case 0x5280: (short, full, desc) = ("OSL\(layer)", "One-Shot Layer \(layer)",            "Activates Layer \(layer) for the very next keypress.")
            case 0x52C0: (short, full, desc) = ("TT\(layer)",  "Tap-Toggle Layer \(layer)",          "Hold for Layer \(layer), or double-tap to lock Layer \(layer).")
            case 0x52E0: (short, full, desc) = ("PDF\(layer)", "Persistent Default Layer \(layer)",  "Persists Layer \(layer) as the default base layer in EEPROM.")
            default:     (short, full, desc) = ("L\(layer)",   "Layer Action \(layer)",              "Firmware layer control (\(String(format: "0x%04X", code))).")
            }
            return QMKDecodedKey(code: code, shortLabel: short, fullName: full, description: desc, tokens: [short], category: "Layer", isCustomShortcutChord: false)
        }

        // 6. Macros (VIA v12 QK_MACRO = 0x7700..0x771F)
        if code >= 0x7700 && code <= 0x771F {
            let idx = Int(code - 0x7700)
            return QMKDecodedKey(
                code: code,
                shortLabel: "M\(idx)",
                fullName: "Hardware Macro M\(idx)",
                description: "Fires Keychron firmware Macro M\(idx) stored in Q12 HE EEPROM.",
                tokens: ["M\(idx)"],
                category: "Macro",
                isCustomShortcutChord: true
            )
        }

        // 7. Keychron Custom & RGB Matrix
        if let kc = keychronCustomNames[code] {
            return QMKDecodedKey(
                code: code,
                shortLabel: kc.short,
                fullName: kc.full,
                description: kc.desc,
                tokens: [kc.short],
                category: kc.cat,
                isCustomShortcutChord: false
            )
        }

        return QMKDecodedKey(
            code: code,
            shortLabel: String(format: "%04X", code),
            fullName: String(format: "QMK Custom (0x%04X)", code),
            description: String(format: "Firmware keycode 0x%04X.", code),
            tokens: [String(format: "0x%04X", code)],
            category: "Keychron",
            isCustomShortcutChord: false
        )
    }

    // MARK: - Agent API Keycode Allowlist

    /// Allowlist of QMK keycodes the agent API may bind: basic HID (incl. media, mouse and modifiers),
    /// modifier-wrapped basic, mod-tap, layer-tap, layer-mod, layer switching and macros M0-M15.
    /// Everything else is rejected: persistent default layer, magic, lighting, the quantum range
    /// (bootloader, reboot, EEPROM clear) and the keyboard- and user-defined ranges.
    /// The Studio UI is not restricted by this list.
    public static func isAgentSafeKeycode(_ code: UInt16) -> Bool {
        if code <= 0x00E7 { return true }
        if code >= 0x0100 && code <= 0x4FFF { return (code & 0x00FF) <= 0x00E7 }
        if code >= 0x5000 && code <= 0x52DF { return true }
        return code >= 0x7700 && code <= 0x771F
    }

    // MARK: - Encode KeySight KeyChord -> 16-bit QMK Hardware Keycode

    /// Encodes any macOS/App/Spaceman/Hammerspoon chord (e.g. ⌃⌘Q, ⌥1, ⌃⌥⌘/, ⌘K) into a single
    /// 16-bit QMK modifier-wrapped keycode ready to flash directly into the Keychron Q12 HE EEPROM!
    /// Returns `nil` if the chord requires Apple's proprietary Globe/Fn modifier (not representable in QMK HID).
    public static func encode(chord: KeyChord) -> UInt16? {
        if chord.modifiers.contains(.fn) {
            return nil
        }
        var modBits: UInt16 = 0
        if chord.modifiers.contains(.control) { modBits |= 0x01 }
        if chord.modifiers.contains(.shift)   { modBits |= 0x02 }
        if chord.modifiers.contains(.option)  { modBits |= 0x04 }
        if chord.modifiers.contains(.command) { modBits |= 0x08 }

        if let shiftedHid = shiftedSymbolToHID[chord.key] {
            modBits |= 0x02 // Shifted punctuation requires Shift in HID
            return (modBits << 8) | UInt16(shiftedHid)
        }

        guard let hidBasic = keyLabelToHIDCode[chord.key.uppercased()] ?? keyLabelToHIDCode[chord.key] else {
            return nil
        }
        return (modBits << 8) | UInt16(hidBasic)
    }

    /// Quick presets for the Keychron Studio Remap Picker
    public static let specialPresets: [(label: String, desc: String, code: UInt16)] = {
        var presets: [(label: String, desc: String, code: UInt16)] = [
            ("Transparent (▽)", "Pass through to lower layer", 0x0001),
            ("None / Disable",  "Disable this key completely", 0x0000),
            ("Fn (MO Layer 1)", "Hold to access Mac Fn Layer 1", 0x5221),
            ("Fn (Win Layer 3)","Hold to access Windows Fn Layer 3", 0x5223),
            ("MO Layer 4",      "Hold to access Custom Layer 4", 0x5224),
            ("TG Layer 4",      "Toggle Custom Layer 4 on/off", 0x5264),
            ("Right ⌥ (Hex)",   "Right Option (triggers Hex Dictation)", 0x00E6),
            ("Right ⌘ (Omni)",  "Right Command (triggers Omni Voice PTT)", 0x00E7),
            ("Caps → Hyper ✦",  "Hold for ⌃⌥⇧⌘ Hyper, Tap for Esc", 0x2F29),
            ("Lock Screen ⌃⌘Q", "1-tap macOS Lock Screen", 0x0914),
            ("KeySight HUD",    "1-tap ⌃⌥⌘/ KeySight Overlay", 0x0D38),
            ("KeySight Train",  "1-tap ⌃⌥⌘L Live Trainer", 0x0D0F),
            ("KeySight X-Ray",  "1-tap ⌃⌥⌘X Spatial X-Ray", 0x0D1B),
            ("System Sleep",    "HID System Sleep keycode", 0x00A6),
            ("Mission Control", "Keychron macOS Mission Control", 0x7E04),
            ("Launchpad",       "Keychron macOS Launchpad", 0x7E05),
            ("Mute Audio",      "Audio Mute / Unmute", 0x00A8),
            ("Volume Up",       "Audio Volume Up", 0x00A9),
            ("Volume Down",     "Audio Volume Down", 0x00AA),
            ("Play / Pause",    "Media Play / Pause", 0x00AE),
            ("Next Track",      "Media Next Track", 0x00AB),
            ("Prev Track",      "Media Previous Track", 0x00AC),
            ("Brightness Up",   "Display Brightness Up", 0x00BD),
            ("Brightness Down", "Display Brightness Down", 0x00BE),
            ("F13", "Function Key F13", 0x0068),
            ("F14", "Function Key F14", 0x0069),
            ("F15", "Function Key F15", 0x006A),
            ("F19 (Hex Mic)",   "Function Key F19 (Hex 2nd Dictation)", 0x006E),
            ("RGB Toggle",      "Toggle Backlight On/Off", 0x7820),
            ("RGB Next Mode",   "Next Lighting Effect", 0x7821),
            ("Battery Level",   "Show Wireless Battery LEDs", 0x7E12)
        ]
        for idx in 0..<16 {
            presets.append(("Macro M\(idx)", "Trigger Firmware Macro M\(idx)", UInt16(0x7700 + idx)))
        }
        return presets
    }()

    // MARK: - Exact Keychron Q12 HE Physical Southpaw ANSI Layout (6 Rows x 19 Cols)

    public static let q12HELayout: [Q12PhysicalKey] = [
        // ROW 0 (y = 0): Knob + F13-F15 (Southpaw x=0..3) | gap 0.5 | Esc, F1-F12, Del, RGB (x=4.5..19.5)
        Q12PhysicalKey(row: 0, col: 0,  x: 0.0,  y: 0.0, legend: "Knob", factoryMacCode: 0x00A8, factoryWinCode: 0x00A8, isEncoderClick: true),
        Q12PhysicalKey(row: 0, col: 1,  x: 1.0,  y: 0.0, legend: "F13",  factoryMacCode: 0x0068, factoryWinCode: 0x0068),
        Q12PhysicalKey(row: 0, col: 2,  x: 2.0,  y: 0.0, legend: "F14",  factoryMacCode: 0x0069, factoryWinCode: 0x0069),
        Q12PhysicalKey(row: 0, col: 3,  x: 3.0,  y: 0.0, legend: "F15",  factoryMacCode: 0x006A, factoryWinCode: 0x006A),
        Q12PhysicalKey(row: 0, col: 4,  x: 4.5,  y: 0.0, legend: "Esc",  factoryMacCode: 0x0029, factoryWinCode: 0x0029),
        Q12PhysicalKey(row: 0, col: 5,  x: 5.5,  y: 0.0, legend: "F1",   factoryMacCode: 0x00BE, factoryWinCode: 0x003A),
        Q12PhysicalKey(row: 0, col: 6,  x: 6.5,  y: 0.0, legend: "F2",   factoryMacCode: 0x00BD, factoryWinCode: 0x003B),
        Q12PhysicalKey(row: 0, col: 7,  x: 7.5,  y: 0.0, legend: "F3",   factoryMacCode: 0x7E04, factoryWinCode: 0x003C),
        Q12PhysicalKey(row: 0, col: 8,  x: 8.5,  y: 0.0, legend: "F4",   factoryMacCode: 0x7E05, factoryWinCode: 0x003D),
        Q12PhysicalKey(row: 0, col: 9,  x: 9.5,  y: 0.0, legend: "F5",   factoryMacCode: 0x7828, factoryWinCode: 0x003E),
        Q12PhysicalKey(row: 0, col: 10, x: 10.5, y: 0.0, legend: "F6",   factoryMacCode: 0x7827, factoryWinCode: 0x003F),
        Q12PhysicalKey(row: 0, col: 11, x: 11.5, y: 0.0, legend: "F7",   factoryMacCode: 0x00AC, factoryWinCode: 0x0040),
        Q12PhysicalKey(row: 0, col: 12, x: 12.5, y: 0.0, legend: "F8",   factoryMacCode: 0x00AE, factoryWinCode: 0x0041),
        Q12PhysicalKey(row: 0, col: 13, x: 13.5, y: 0.0, legend: "F9",   factoryMacCode: 0x00AB, factoryWinCode: 0x0042),
        Q12PhysicalKey(row: 0, col: 14, x: 14.5, y: 0.0, legend: "F10",  factoryMacCode: 0x00A8, factoryWinCode: 0x0043),
        Q12PhysicalKey(row: 0, col: 15, x: 15.5, y: 0.0, legend: "F11",  factoryMacCode: 0x00AA, factoryWinCode: 0x0044),
        Q12PhysicalKey(row: 0, col: 16, x: 16.5, y: 0.0, legend: "F12",  factoryMacCode: 0x00A9, factoryWinCode: 0x0045),
        Q12PhysicalKey(row: 0, col: 17, x: 17.5, y: 0.0, legend: "Del",  factoryMacCode: 0x004C, factoryWinCode: 0x004C),
        Q12PhysicalKey(row: 0, col: 18, x: 18.5, y: 0.0, legend: "RGB",  factoryMacCode: 0x7821, factoryWinCode: 0x7821),

        // ROW 1 (y = 1.15): Numpad top | ` 1..0 - = Backspace(2u) PgUp
        Q12PhysicalKey(row: 1, col: 0,  x: 0.0,  y: 1.15, legend: "Num", factoryMacCode: 0x0053),
        Q12PhysicalKey(row: 1, col: 1,  x: 1.0,  y: 1.15, legend: "/",   factoryMacCode: 0x0054),
        Q12PhysicalKey(row: 1, col: 2,  x: 2.0,  y: 1.15, legend: "*",   factoryMacCode: 0x0055),
        Q12PhysicalKey(row: 1, col: 3,  x: 3.0,  y: 1.15, legend: "-",   factoryMacCode: 0x0056),
        Q12PhysicalKey(row: 1, col: 4,  x: 4.5,  y: 1.15, legend: "`",   factoryMacCode: 0x0035),
        Q12PhysicalKey(row: 1, col: 5,  x: 5.5,  y: 1.15, legend: "1",   factoryMacCode: 0x001E),
        Q12PhysicalKey(row: 1, col: 6,  x: 6.5,  y: 1.15, legend: "2",   factoryMacCode: 0x001F),
        Q12PhysicalKey(row: 1, col: 7,  x: 7.5,  y: 1.15, legend: "3",   factoryMacCode: 0x0020),
        Q12PhysicalKey(row: 1, col: 8,  x: 8.5,  y: 1.15, legend: "4",   factoryMacCode: 0x0021),
        Q12PhysicalKey(row: 1, col: 9,  x: 9.5,  y: 1.15, legend: "5",   factoryMacCode: 0x0022),
        Q12PhysicalKey(row: 1, col: 10, x: 10.5, y: 1.15, legend: "6",   factoryMacCode: 0x0023),
        Q12PhysicalKey(row: 1, col: 11, x: 11.5, y: 1.15, legend: "7",   factoryMacCode: 0x0024),
        Q12PhysicalKey(row: 1, col: 12, x: 12.5, y: 1.15, legend: "8",   factoryMacCode: 0x0025),
        Q12PhysicalKey(row: 1, col: 13, x: 13.5, y: 1.15, legend: "9",   factoryMacCode: 0x0026),
        Q12PhysicalKey(row: 1, col: 14, x: 14.5, y: 1.15, legend: "0",   factoryMacCode: 0x0027),
        Q12PhysicalKey(row: 1, col: 15, x: 15.5, y: 1.15, legend: "-",   factoryMacCode: 0x002D),
        Q12PhysicalKey(row: 1, col: 16, x: 16.5, y: 1.15, legend: "=",   factoryMacCode: 0x002E),
        Q12PhysicalKey(row: 1, col: 17, x: 17.5, y: 1.15, width: 2.0, legend: "⌫", factoryMacCode: 0x002A),
        Q12PhysicalKey(row: 1, col: 18, x: 19.5, y: 1.15, legend: "PgUp", factoryMacCode: 0x004B),

        // ROW 2 (y = 2.15): 7 8 9 +(2h) | Tab(1.5u) Q..P [ ] \(1.5u) PgDn
        Q12PhysicalKey(row: 2, col: 0,  x: 0.0,  y: 2.15, legend: "7",   factoryMacCode: 0x005F),
        Q12PhysicalKey(row: 2, col: 1,  x: 1.0,  y: 2.15, legend: "8",   factoryMacCode: 0x0060),
        Q12PhysicalKey(row: 2, col: 2,  x: 2.0,  y: 2.15, legend: "9",   factoryMacCode: 0x0061),
        Q12PhysicalKey(row: 2, col: 3,  x: 3.0,  y: 2.15, height: 2.0, legend: "+", factoryMacCode: 0x0057),
        Q12PhysicalKey(row: 2, col: 4,  x: 4.5,  y: 2.15, width: 1.5, legend: "Tab", factoryMacCode: 0x002B),
        Q12PhysicalKey(row: 2, col: 5,  x: 6.0,  y: 2.15, legend: "Q",   factoryMacCode: 0x0014),
        Q12PhysicalKey(row: 2, col: 6,  x: 7.0,  y: 2.15, legend: "W",   factoryMacCode: 0x001A),
        Q12PhysicalKey(row: 2, col: 7,  x: 8.0,  y: 2.15, legend: "E",   factoryMacCode: 0x0008),
        Q12PhysicalKey(row: 2, col: 8,  x: 9.0,  y: 2.15, legend: "R",   factoryMacCode: 0x0015),
        Q12PhysicalKey(row: 2, col: 9,  x: 10.0, y: 2.15, legend: "T",   factoryMacCode: 0x0017),
        Q12PhysicalKey(row: 2, col: 10, x: 11.0, y: 2.15, legend: "Y",   factoryMacCode: 0x001C),
        Q12PhysicalKey(row: 2, col: 11, x: 12.0, y: 2.15, legend: "U",   factoryMacCode: 0x0018),
        Q12PhysicalKey(row: 2, col: 12, x: 13.0, y: 2.15, legend: "I",   factoryMacCode: 0x000C),
        Q12PhysicalKey(row: 2, col: 13, x: 14.0, y: 2.15, legend: "O",   factoryMacCode: 0x0012),
        Q12PhysicalKey(row: 2, col: 14, x: 15.0, y: 2.15, legend: "P",   factoryMacCode: 0x0013),
        Q12PhysicalKey(row: 2, col: 15, x: 16.0, y: 2.15, legend: "[",   factoryMacCode: 0x002F),
        Q12PhysicalKey(row: 2, col: 16, x: 17.0, y: 2.15, legend: "]",   factoryMacCode: 0x0030),
        Q12PhysicalKey(row: 2, col: 17, x: 18.0, y: 2.15, width: 1.5, legend: "\\", factoryMacCode: 0x0031),
        Q12PhysicalKey(row: 2, col: 18, x: 19.5, y: 2.15, legend: "PgDn", factoryMacCode: 0x004E),

        // ROW 3 (y = 3.15): 4 5 6 | Caps(1.75u) A..L ; ' Enter(2.25u) Home
        Q12PhysicalKey(row: 3, col: 0,  x: 0.0,  y: 3.15, legend: "4",   factoryMacCode: 0x005C),
        Q12PhysicalKey(row: 3, col: 1,  x: 1.0,  y: 3.15, legend: "5",   factoryMacCode: 0x005D),
        Q12PhysicalKey(row: 3, col: 2,  x: 2.0,  y: 3.15, legend: "6",   factoryMacCode: 0x005E),
        Q12PhysicalKey(row: 3, col: 4,  x: 4.5,  y: 3.15, width: 1.75, legend: "Caps", factoryMacCode: 0x0039),
        Q12PhysicalKey(row: 3, col: 5,  x: 6.25, y: 3.15, legend: "A",   factoryMacCode: 0x0004),
        Q12PhysicalKey(row: 3, col: 6,  x: 7.25, y: 3.15, legend: "S",   factoryMacCode: 0x0016),
        Q12PhysicalKey(row: 3, col: 7,  x: 8.25, y: 3.15, legend: "D",   factoryMacCode: 0x0007),
        Q12PhysicalKey(row: 3, col: 8,  x: 9.25, y: 3.15, legend: "F",   factoryMacCode: 0x0009),
        Q12PhysicalKey(row: 3, col: 9,  x: 10.25, y: 3.15, legend: "G",  factoryMacCode: 0x000A),
        Q12PhysicalKey(row: 3, col: 10, x: 11.25, y: 3.15, legend: "H",  factoryMacCode: 0x000B),
        Q12PhysicalKey(row: 3, col: 11, x: 12.25, y: 3.15, legend: "J",  factoryMacCode: 0x000D),
        Q12PhysicalKey(row: 3, col: 12, x: 13.25, y: 3.15, legend: "K",  factoryMacCode: 0x000E),
        Q12PhysicalKey(row: 3, col: 13, x: 14.25, y: 3.15, legend: "L",  factoryMacCode: 0x000F),
        Q12PhysicalKey(row: 3, col: 14, x: 15.25, y: 3.15, legend: ";",  factoryMacCode: 0x0033),
        Q12PhysicalKey(row: 3, col: 15, x: 16.25, y: 3.15, legend: "'",  factoryMacCode: 0x0034),
        Q12PhysicalKey(row: 3, col: 16, x: 17.25, y: 3.15, width: 2.25, legend: "Enter", factoryMacCode: 0x0028),
        Q12PhysicalKey(row: 3, col: 17, x: 19.5,  y: 3.15, legend: "Home", factoryMacCode: 0x004A),

        // ROW 4 (y = 4.15): 1 2 3 KPEnter(2h) | LShift(2.25u) Z..M , . / RShift(1.75u) ↑
        Q12PhysicalKey(row: 4, col: 0,  x: 0.0,  y: 4.15, legend: "1",   factoryMacCode: 0x0059),
        Q12PhysicalKey(row: 4, col: 1,  x: 1.0,  y: 4.15, legend: "2",   factoryMacCode: 0x005A),
        Q12PhysicalKey(row: 4, col: 2,  x: 2.0,  y: 4.15, legend: "3",   factoryMacCode: 0x005B),
        Q12PhysicalKey(row: 4, col: 3,  x: 3.0,  y: 4.15, height: 2.0, legend: "Ent", factoryMacCode: 0x0058),
        Q12PhysicalKey(row: 4, col: 4,  x: 4.5,  y: 4.15, width: 2.25, legend: "L⇧", factoryMacCode: 0x00E1),
        Q12PhysicalKey(row: 4, col: 6,  x: 6.75, y: 4.15, legend: "Z",   factoryMacCode: 0x001D),
        Q12PhysicalKey(row: 4, col: 7,  x: 7.75, y: 4.15, legend: "X",   factoryMacCode: 0x001B),
        Q12PhysicalKey(row: 4, col: 8,  x: 8.75, y: 4.15, legend: "C",   factoryMacCode: 0x0006),
        Q12PhysicalKey(row: 4, col: 9,  x: 9.75, y: 4.15, legend: "V",   factoryMacCode: 0x0019),
        Q12PhysicalKey(row: 4, col: 10, x: 10.75, y: 4.15, legend: "B",  factoryMacCode: 0x0005),
        Q12PhysicalKey(row: 4, col: 11, x: 11.75, y: 4.15, legend: "N",  factoryMacCode: 0x0011),
        Q12PhysicalKey(row: 4, col: 12, x: 12.75, y: 4.15, legend: "M",  factoryMacCode: 0x0010),
        Q12PhysicalKey(row: 4, col: 13, x: 13.75, y: 4.15, legend: ",",  factoryMacCode: 0x0036),
        Q12PhysicalKey(row: 4, col: 14, x: 14.75, y: 4.15, legend: ".",  factoryMacCode: 0x0037),
        Q12PhysicalKey(row: 4, col: 16, x: 15.75, y: 4.15, legend: "/",  factoryMacCode: 0x0038),
        Q12PhysicalKey(row: 4, col: 17, x: 16.75, y: 4.15, width: 1.75, legend: "R⇧", factoryMacCode: 0x00E5),
        Q12PhysicalKey(row: 4, col: 18, x: 18.5,  y: 4.15, legend: "↑",  factoryMacCode: 0x0052),

        // ROW 5 (y = 5.15): 0(2u) . | LCtrl(1.25) LOpt(1.25) LCmd(1.25) Space(6.25) RCmd Fn/ROpt RCtrl ← ↓ →
        Q12PhysicalKey(row: 5, col: 1,  x: 0.0,  y: 5.15, width: 2.0,  legend: "0",   factoryMacCode: 0x0062),
        Q12PhysicalKey(row: 5, col: 2,  x: 2.0,  y: 5.15, legend: ".", factoryMacCode: 0x0063),
        Q12PhysicalKey(row: 5, col: 4,  x: 4.5,  y: 5.15, width: 1.25, legend: "L⌃",  factoryMacCode: 0x00E0, factoryWinCode: 0x00E0),
        Q12PhysicalKey(row: 5, col: 5,  x: 5.75, y: 5.15, width: 1.25, legend: "L⌥",  factoryMacCode: 0x00E2, factoryWinCode: 0x00E3),
        Q12PhysicalKey(row: 5, col: 6,  x: 7.0,  y: 5.15, width: 1.25, legend: "L⌘",  factoryMacCode: 0x00E3, factoryWinCode: 0x00E2),
        Q12PhysicalKey(row: 5, col: 10, x: 8.25, y: 5.15, width: 6.25, legend: "Space", factoryMacCode: 0x002C),
        Q12PhysicalKey(row: 5, col: 13, x: 14.5, y: 5.15, legend: "R⌘",  factoryMacCode: 0x00E7, factoryWinCode: 0x00E6),
        Q12PhysicalKey(row: 5, col: 14, x: 15.5, y: 5.15, legend: "Fn",  factoryMacCode: 0x5221, factoryWinCode: 0x5223),
        Q12PhysicalKey(row: 5, col: 15, x: 16.5, y: 5.15, legend: "R⌃",  factoryMacCode: 0x00E4, factoryWinCode: 0x00E4),
        Q12PhysicalKey(row: 5, col: 16, x: 17.5, y: 5.15, legend: "←",   factoryMacCode: 0x0050),
        Q12PhysicalKey(row: 5, col: 17, x: 18.5, y: 5.15, legend: "↓",   factoryMacCode: 0x0051),
        Q12PhysicalKey(row: 5, col: 18, x: 19.5, y: 5.15, legend: "→",   factoryMacCode: 0x004F)
    ]

    public static let layerNames: [String] = [
        "L0: Mac Base",
        "L1: Mac Fn",
        "L2: Win Base",
        "L3: Win Fn",
        "L4: Custom 1",
        "L5: Custom 2",
        "L6: Custom 3",
        "L7: Custom 4"
    ]
}
