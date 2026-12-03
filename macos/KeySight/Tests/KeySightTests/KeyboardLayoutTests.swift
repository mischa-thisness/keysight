import XCTest
@testable import KeySight

/// Option character typing must never be treated as a shortcut by the passive usage tracker.
final class KeyboardLayoutTests: XCTestCase {
    func testOptionCharacterIsTyping() {
        XCTAssertTrue(KeyboardLayoutMap.isOptionCharacterTyping(modifiers: [.option], characters: "@"))
        XCTAssertTrue(KeyboardLayoutMap.isOptionCharacterTyping(modifiers: [.option, .shift], characters: "\u{20AC}"))
    }

    func testOptionDeadKeyIsTyping() {
        // US ⌥E starts an accent: the key-down reports no characters, but it is still text, not a shortcut.
        XCTAssertTrue(KeyboardLayoutMap.isOptionCharacterTyping(modifiers: [.option], characters: ""))
        XCTAssertFalse(KeyboardLayoutMap.isOptionCharacterTyping(modifiers: [.option, .command], characters: ""))
    }

    func testCommandOrControlChordsAreNotTyping() {
        XCTAssertFalse(KeyboardLayoutMap.isOptionCharacterTyping(modifiers: [.option, .command], characters: "l"))
        XCTAssertFalse(KeyboardLayoutMap.isOptionCharacterTyping(modifiers: [.option, .control], characters: "l"))
        XCTAssertFalse(KeyboardLayoutMap.isOptionCharacterTyping(modifiers: [.command], characters: "c"))
    }

    func testOptionNavigationKeysStayShortcuts() {
        // ⌥← reports a private-use function-key character; ⌥⌫ and ⌥Tab report control characters.
        XCTAssertFalse(KeyboardLayoutMap.isOptionCharacterTyping(modifiers: [.option, .fn], characters: "\u{F702}"))
        XCTAssertFalse(KeyboardLayoutMap.isOptionCharacterTyping(modifiers: [.option], characters: "\u{7F}"))
        XCTAssertFalse(KeyboardLayoutMap.isOptionCharacterTyping(modifiers: [.option], characters: "\t"))
        XCTAssertFalse(KeyboardLayoutMap.isOptionCharacterTyping(modifiers: [.option], characters: nil))
    }

    @MainActor
    func testResolveSkipsDigitsAndLowercasesLetters() {
        let table: [String: KeyboardLayoutMap.ResolvedKey] = [
            "z": .init(keyCode: 16, needsShift: false, needsOption: false),
            "1": .init(keyCode: 18, needsShift: true, needsOption: false)
        ]
        XCTAssertEqual(KeyboardLayoutMap.resolve("Z", in: table)?.keyCode, 16)
        XCTAssertNil(KeyboardLayoutMap.resolve("1", in: table))
        XCTAssertNil(KeyboardLayoutMap.resolve("F5", in: table))
    }
}
