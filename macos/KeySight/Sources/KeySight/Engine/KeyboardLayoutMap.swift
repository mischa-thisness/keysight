import Carbon
import Foundation

/// Keyboard-layout helpers for the passive usage tracker. macOS key codes are physical positions, and on many
/// layouts Option types characters (German ⌥L = @). These helpers tell Option character typing apart from
/// shortcuts and map catalog characters to the keys the current layout really uses, instead of US-ANSI positions.
@MainActor
enum KeyboardLayoutMap {
    struct ResolvedKey {
        let keyCode: UInt16
        let needsShift: Bool
        let needsOption: Bool
    }

    /// True when an Option chord (no ⌘ or ⌃) produced a printable character: that is text, not a shortcut.
    /// Arrow, function and navigation keys report private-use characters (U+F700–U+F8FF) and stay shortcuts,
    /// as do Tab, Return, Esc and Delete (control characters). An Option dead key (US ⌥E, ⌥U, ⌥N for accents)
    /// reports an empty string and is typing too.
    nonisolated static func isOptionCharacterTyping(modifiers: KeyModifiers, characters: String?) -> Bool {
        guard modifiers.contains(.option), modifiers.intersection([.command, .control]).isEmpty else { return false }
        guard let characters else { return false }
        guard let scalar = characters.unicodeScalars.first else { return true }
        if (0xF700...0xF8FF).contains(scalar.value) { return false }
        if scalar.properties.generalCategory == .control { return false }
        return true
    }

    /// Character → key table for the current keyboard layout, built with UCKeyTranslate. A character reachable
    /// without modifiers wins over Shift, and Shift over Option. Returns nil if the layout has no Unicode key data.
    static func currentLayoutTable() -> [String: ResolvedKey]? {
        guard let source = TISCopyCurrentKeyboardLayoutInputSource()?.takeRetainedValue(),
              let raw = TISGetInputSourceProperty(source, kTISPropertyUnicodeKeyLayoutData) else { return nil }
        let layoutData = Unmanaged<CFData>.fromOpaque(raw).takeUnretainedValue() as Data
        let kbdType = UInt32(LMGetKbdType())
        let shiftState = UInt32((shiftKey >> 8) & 0xFF)
        let optionState = UInt32((optionKey >> 8) & 0xFF)
        let states: [(UInt32, Bool, Bool)] = [
            (0, false, false),
            (shiftState, true, false),
            (optionState, false, true),
            (shiftState | optionState, true, true)
        ]
        var table: [String: ResolvedKey] = [:]
        layoutData.withUnsafeBytes { (buf: UnsafeRawBufferPointer) in
            guard let base = buf.baseAddress else { return }
            let layout = base.assumingMemoryBound(to: UCKeyboardLayout.self)
            for (modState, shift, option) in states {
                for code in UInt16(0)..<UInt16(128) {
                    var deadKeyState: UInt32 = 0
                    var length = 0
                    var chars = [UniChar](repeating: 0, count: 4)
                    let status = UCKeyTranslate(layout, code, UInt16(kUCKeyActionDisplay), modState, kbdType,
                                                OptionBits(1 << kUCKeyTranslateNoDeadKeysBit), &deadKeyState,
                                                4, &length, &chars)
                    guard status == noErr, length == 1 else { continue }
                    let s = String(utf16CodeUnits: chars, count: length)
                    if table[s] == nil {
                        table[s] = ResolvedKey(keyCode: code, needsShift: shift, needsOption: option)
                    }
                }
            }
        }
        return table.isEmpty ? nil : table
    }

    /// Looks up a one-character catalog key (letters and punctuation; digits keep their positional key code).
    static func resolve(_ key: String, in table: [String: ResolvedKey]) -> ResolvedKey? {
        guard key.count == 1, let ch = key.first, !ch.isNumber, !ch.isWhitespace else { return nil }
        return table[ch.isLetter ? key.lowercased() : key]
    }
}
