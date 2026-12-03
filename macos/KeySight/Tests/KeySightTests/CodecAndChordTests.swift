import Foundation
import XCTest
@testable import KeySight

/// The Swift QMK codec against spec/qmk_golden.json, the file the Python and C# tests also read.
final class QMKCodecGoldenTests: XCTestCase {
    private var golden: [String: Any] = [:]

    override func setUpWithError() throws {
        let url = try XCTUnwrap(RepoFiles.find("spec/qmk_golden.json"), "spec/qmk_golden.json not found")
        golden = try XCTUnwrap(JSONSerialization.jsonObject(with: Data(contentsOf: url)) as? [String: Any])
    }

    private func hex(_ s: Any?) -> UInt16 {
        UInt16((s as? String ?? "").dropFirst(2), radix: 16) ?? 0xFFFF
    }

    private func modifiers(_ names: Any?) -> KeyModifiers {
        var m: KeyModifiers = []
        for n in names as? [String] ?? [] {
            switch n {
            case "Ctrl": m.insert(.control)
            case "Alt": m.insert(.option)
            case "Shift": m.insert(.shift)
            case "Win": m.insert(.command)
            default: XCTFail("unknown modifier \(n)")
            }
        }
        return m
    }

    /// Swift shows modifier symbols; the golden file uses canonical names.
    private func canonical(_ token: String) -> String {
        switch token {
        case "⌃": return "Ctrl"
        case "⌥": return "Alt"
        case "⇧": return "Shift"
        case "⌘": return "Win"
        default: return token
        }
    }

    func testBasicKeysDecodeAndEncode() {
        for case let c as [String: Any] in golden["keys"] as? [Any] ?? [] {
            let code = hex(c["hid"])
            let key = c["key"] as? String ?? ""
            XCTAssertEqual(QMKKeycodeCodec.decode(code).shortLabel, key)
            XCTAssertEqual(QMKKeycodeCodec.encode(chord: KeyChord(modifiers: [], key: key)), code, key)
        }
    }

    func testEncodeCases() {
        for case let c as [String: Any] in golden["encode"] as? [Any] ?? [] {
            let chord = KeyChord(modifiers: modifiers(c["mods"]), key: c["key"] as? String ?? "")
            XCTAssertEqual(QMKKeycodeCodec.encode(chord: chord), hex(c["code"]), "\(c)")
        }
    }

    func testDecodeCases() {
        for case let c as [String: Any] in golden["decode"] as? [Any] ?? [] {
            let d = QMKKeycodeCodec.decode(hex(c["code"]))
            let ctx = "\(c)"
            if let full = c["full_name"] as? String {
                XCTAssertEqual(d.fullName, full, ctx)
            }
            switch c["kind"] as? String ?? "" {
            case "basic":
                XCTAssertEqual(d.shortLabel, c["key"] as? String, ctx)
            case "chord", "mod_tap":
                let tokens = d.tokens.map(canonical)
                XCTAssertEqual(tokens.last, c["key"] as? String, ctx)
                XCTAssertEqual(Set(tokens.dropLast()), Set(c["mods"] as? [String] ?? []), ctx)
                XCTAssertTrue(d.isCustomShortcutChord, ctx)
                if (c["right"] as? Bool) == true {
                    XCTAssertTrue(d.fullName.hasPrefix("Right-"), ctx)
                }
            case "layer_tap":
                XCTAssertEqual(d.tokens, ["L\(c["layer"] as? Int ?? -1)", c["key"] as? String ?? ""], ctx)
            case "macro":
                XCTAssertEqual(d.shortLabel, "M\(c["index"] as? Int ?? -1)", ctx)
            default:
                break
            }
        }
    }

    func testAgentAllowlist() {
        let safe = golden["agent_safe"] as? [String: Any] ?? [:]
        for code in safe["allowed"] as? [String] ?? [] {
            XCTAssertTrue(QMKKeycodeCodec.isAgentSafeKeycode(hex(code)), code)
        }
        for code in safe["blocked"] as? [String] ?? [] {
            XCTAssertFalse(QMKKeycodeCodec.isAgentSafeKeycode(hex(code)), code)
        }
    }

    func testEncodeRejectsGlobeModifier() {
        XCTAssertNil(QMKKeycodeCodec.encode(chord: KeyChord(modifiers: [.fn], key: "F")))
    }
}

final class KeyCodeMapTests: XCTestCase {
    func testSimpleChord() {
        let chords = KeyCodeMap.parseChords(from: ["⌘", "⇧", "P"])
        XCTAssertEqual(chords.count, 1)
        XCTAssertEqual(chords.first?.modifiers, [.command, .shift])
        XCTAssertEqual(chords.first?.key, "P")
    }

    func testSlashAfterModifiersIsAKey() {
        let chords = KeyCodeMap.parseChords(from: ["⌃", "⌥", "⌘", "/"])
        XCTAssertEqual(chords.count, 1)
        XCTAssertEqual(chords.first?.key, "/")
        XCTAssertEqual(chords.first?.modifiers, [.control, .option, .command])
    }

    func testSlashBetweenKeysSeparatesAlternatives() {
        let chords = KeyCodeMap.parseChords(from: ["⌥", "↑", "/", "↓"])
        XCTAssertEqual(chords.map(\.key), ["↑", "↓"])
        XCTAssertTrue(chords.allSatisfy { $0.modifiers == [.option] })
    }

    func testDigitRangeExpands() {
        let chords = KeyCodeMap.parseChords(from: ["⌘", "1", "–", "4"])
        XCTAssertEqual(chords.map(\.key), ["1", "2", "3", "4"])
        XCTAssertTrue(chords.allSatisfy { $0.modifiers == [.command] })
    }

    func testWordModifiersAreAccepted() {
        let chords = KeyCodeMap.parseChords(from: ["Ctrl", "Shift", "K"])
        XCTAssertEqual(chords.first?.modifiers, [.control, .shift])
        XCTAssertEqual(chords.first?.key, "K")
    }

    func testModifierSpellingsFromOtherPlatformsAndAgents() {
        // Tokens synced from Windows or sent by agents use any spelling or case.
        let win = KeyCodeMap.parseChords(from: ["Ctrl", "Alt", "Win", "/"])
        XCTAssertEqual(win.count, 1)
        XCTAssertEqual(win.first?.modifiers, [.control, .option, .command])
        XCTAssertEqual(win.first?.key, "/")
        let lower = KeyCodeMap.parseChords(from: ["control", "k"])
        XCTAssertEqual(lower.first?.modifiers, [.control])
        XCTAssertEqual(lower.first?.key, "K")
        XCTAssertEqual(KeyCodeMap.parseChords(from: ["Command", "Option", "Shift", "P"]).first?.modifiers, [.command, .option, .shift])
        XCTAssertEqual(KeyCodeMap.parseChords(from: ["super", "1", "–", "3"]).map(\.modifiers), [[.command], [.command], [.command]])
        XCTAssertEqual(KeyCodeMap.normalizedModifierTokens(["control", "Win", "k"]), ["⌃", "⌘", "k"])
    }

    func testChordTextKeepsThePlusKey() {
        XCTAssertEqual(KeyCodeMap.splitChordText("⌘++"), ["⌘", "+"])
        XCTAssertEqual(KeyCodeMap.splitChordText("⌘ +"), ["⌘", "+"])
        XCTAssertEqual(KeyCodeMap.splitChordText("⌘ + +"), ["⌘", "+"])
        XCTAssertEqual(KeyCodeMap.splitChordText("+"), ["+"])
        XCTAssertEqual(KeyCodeMap.splitChordText("⌘ + ⇧ + P"), ["⌘", "⇧", "P"])
        XCTAssertEqual(KeyCodeMap.splitChordText("⌘+KP+"), ["⌘", "KP+"])
        XCTAssertEqual(KeyCodeMap.splitChordText("⌘+ K"), ["⌘", "K"])
    }

    func testShortcutEditorTextRoundTrips() {
        // The editor shows `tokens.joined(separator: " ")` and parses the text back on save.
        for tokens in [["⌘", "+"], ["⌃", "⇧", "+"], ["⌘", "⇧", "P"], ["⌘", "K", "then", "⌘", "S"], ["⌃", "KP+"]] {
            XCTAssertEqual(ShortcutEditorVM.parseTokensText(tokens.joined(separator: " ")), tokens)
        }
    }

    func testAgentTokensArrayIsNormalized() {
        XCTAssertEqual(KeySightAgentServer.parseTokensArg(["control", " shift ", "k"]), ["⌃", "⇧", "k"])
    }

    func testKeybindingSequencesParseAsThenSequences() {
        XCTAssertEqual(LiveConfigParser.parseKeySequenceToMacTokens("cmd+k cmd+s"), ["⌘", "K", "then", "⌘", "S"])
        XCTAssertEqual(LiveConfigParser.parseKeySequenceToMacTokens("ctrl+k v"), ["⌃", "K", "then", "V"])
        XCTAssertEqual(LiveConfigParser.parseKeySequenceToMacTokens("cmd+shift+p"), ["⌘", "⇧", "P"])
        XCTAssertEqual(LiveConfigParser.parseKeySequenceToMacTokens("ctrl + k"), ["⌃", "K"])
        XCTAssertEqual(LiveConfigParser.parseKeySequenceToMacTokens("cmd++"), ["⌘", "+"])
        // A sequence never yields its steps as single chords (no false conflict with ⌘S / Save).
        XCTAssertTrue(KeyCodeMap.parseChords(from: LiveConfigParser.parseKeySequenceToMacTokens("cmd+k cmd+s")).isEmpty)
    }

    func testLiveIDsDoNotCollide() {
        var seen: Set<String> = []
        XCTAssertEqual(LiveConfigParser.ghosttyLiveID(actionID: "new_tab", chord: "cmd+t", seen: &seen), "gh.live.new_tab")
        XCTAssertEqual(LiveConfigParser.ghosttyLiveID(actionID: "new_tab", chord: "ctrl+shift+t", seen: &seen),
                       "gh.livedup.ctrl_shift_t.new_tab")
        XCTAssertFalse(LiveConfigParser.ghosttyLiveID(actionID: "new_tab", chord: "cmd+n", seen: &seen).hasPrefix("gh.live."))
        XCTAssertEqual(LiveConfigParser.tmuxLiveID(table: "prefix", safeKey: "c"), "tmux.live.c")
        XCTAssertEqual(LiveConfigParser.tmuxLiveID(table: "root", safeKey: "c"), "tmux.live.root.c")
        XCTAssertEqual(LiveConfigParser.tmuxLiveID(table: "copy-mode-vi", safeKey: "v"), "tmux.live.copy-mode-vi.v")
    }

    func testExtensionVersionsCompareNumerically() {
        XCTAssertTrue(LiveConfigParser.extensionVersionIsNewer("1.10.0_0", than: "1.9.0_0"))
        XCTAssertFalse(LiveConfigParser.extensionVersionIsNewer("1.9.0_0", than: "1.10.0_0"))
        XCTAssertTrue(LiveConfigParser.extensionVersionIsNewer("2.0_1", than: "2.0_0"))
        XCTAssertFalse(LiveConfigParser.extensionVersionIsNewer("3.1", than: "3.1"))
    }

    func testSequencesAndGesturesAreNotChords() {
        XCTAssertTrue(KeyCodeMap.parseChords(from: ["⌘", "K", "then", "⌘", "S"]).isEmpty)
        XCTAssertTrue(KeyCodeMap.parseChords(from: ["⌘", "Click"]).isEmpty)
        XCTAssertTrue(KeyCodeMap.parseChords(from: []).isEmpty)
    }

    func testNormalizeKeyLabel() {
        XCTAssertEqual(KeyCodeMap.normalizeKeyLabel("return"), "Enter")
        XCTAssertEqual(KeyCodeMap.normalizeKeyLabel("escape"), "Esc")
        XCTAssertEqual(KeyCodeMap.normalizeKeyLabel("k"), "K")
        XCTAssertEqual(KeyCodeMap.normalizeKeyLabel("slash"), "/")
    }
}

final class JSONCTextTests: XCTestCase {
    func testStripsCommentsAndTrailingCommasOutsideStrings() throws {
        let raw = """
        {
          // line comment
          "url": "http://example.com/path", /* block */
          "list": [1, 2, 3,],
          "text": "keeps // and /* inside */ strings",
        }
        """
        let obj = try XCTUnwrap(JSONCText.parse(raw) as? [String: Any])
        XCTAssertEqual(obj["url"] as? String, "http://example.com/path")
        XCTAssertEqual((obj["list"] as? [Int])?.count, 3)
        XCTAssertEqual(obj["text"] as? String, "keeps // and /* inside */ strings")
    }

    func testBlankAndInvalid() {
        XCTAssertTrue(JSONCText.isBlank("  // nothing here\n /* or here */ "))
        XCTAssertFalse(JSONCText.isBlank("[]"))
        XCTAssertNil(JSONCText.parse("[ broken"))
    }
}
