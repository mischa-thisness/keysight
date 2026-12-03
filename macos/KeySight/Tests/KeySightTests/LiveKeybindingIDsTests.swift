import Foundation
import XCTest
@testable import KeySight

/// Live keybindings.json ids against spec/live_keybinding_ids.json (also read by the Python and C# tests), and
/// the one-time move of state off the old positional ids.
final class LiveKeybindingIDsTests: XCTestCase {
    private var golden: [String: Any] = [:]

    override func setUpWithError() throws {
        let url = try XCTUnwrap(RepoFiles.find("spec/live_keybinding_ids.json"), "spec/live_keybinding_ids.json not found")
        golden = try XCTUnwrap(JSONSerialization.jsonObject(with: Data(contentsOf: url)) as? [String: Any])
    }

    func testHashMatchesTheSharedCases() throws {
        for c in try XCTUnwrap(golden["hash_cases"] as? [[String: Any]]) {
            let text = try XCTUnwrap(c["text"] as? String)
            XCTAssertEqual(LiveKeybindingIDs.fnv1a64Hex(text), c["fnv1a64"] as? String, text)
        }
    }

    func testIDsMatchTheSharedCases() throws {
        for f in try XCTUnwrap(golden["files"] as? [[String: Any]]) {
            let entries = try XCTUnwrap(f["entries"] as? [Any])
            let slug = try XCTUnwrap(f["app_slug"] as? String)
            let bindings = LiveKeybindingIDs.bindings(from: entries)
            let ids = LiveKeybindingIDs.ids(appSlug: slug, bindings: bindings)
            let got = zip(bindings, ids).map { "\($0.index)=\($1)" }
            let want = try XCTUnwrap(f["expected"] as? [[String: Any]]).map { "\($0["index"] as? Int ?? -1)=\($0["id"] as? String ?? "")" }
            XCTAssertEqual(got, want, f["name"] as? String ?? "")
        }
    }

    func testAppSlugsMatchTheSpec() throws {
        let slugs = try XCTUnwrap(golden["app_slugs"] as? [String: String])
        XCTAssertEqual(LiveKeybindingIDs.appSlug(appName: "VS Code"), slugs["VS Code"])
        XCTAssertEqual(LiveKeybindingIDs.appSlug(appName: "Antigravity"), slugs["Antigravity"])
    }

    func testEditingOtherLinesOrTheKeyKeepsIDs() {
        let before: [Any] = [
            ["key": "cmd+shift+p", "command": "workbench.action.showCommands"],
            ["key": "cmd+alt+k", "command": "my.command", "when": "editorFocus"]
        ]
        let after: [Any] = [
            ["key": "cmd+j", "command": "workbench.action.togglePanel"],
            ["key": "cmd+shift+p", "command": "workbench.action.showCommands"],
            ["key": "cmd+alt+j", "command": "my.command", "when": "editorFocus"]
        ]
        func idsByCommand(_ arr: [Any]) -> [String: String] {
            let b = LiveKeybindingIDs.bindings(from: arr)
            return Dictionary(uniqueKeysWithValues: zip(b.map(\.command), LiveKeybindingIDs.ids(appSlug: "vscode", bindings: b)))
        }
        let a = idsByCommand(before), b = idsByCommand(after)
        XCTAssertEqual(a["workbench.action.showCommands"], b["workbench.action.showCommands"])
        XCTAssertEqual(a["my.command"], b["my.command"])
    }

    func testRemapMovesPositionalStateOnce() {
        var st = PersistedState()
        st.pinnedIDs = ["ide.live.vscode.0", "ide.live.vscode.aaaaaaaaaaaaaaaa", "sys.lock_screen"]
        st.masteredIDs = ["ide.live.vscode.1"]
        st.overrides = ["ide.live.vscode.1": ["⌘", "J"]]
        var card = SM2CardState()
        card.totalCorrect = 4
        st.cards = ["ide.live.vscode.0": card, "ide.live.vscode.9": SM2CardState()]
        let map = ["ide.live.vscode.0": "ide.live.vscode.aaaaaaaaaaaaaaaa", "ide.live.vscode.1": "ide.live.vscode.bbbbbbbbbbbbbbbb"]

        LiveKeybindingIDs.remapLegacyIDs(&st, legacyToNew: map)

        XCTAssertEqual(st.pinnedIDs, ["ide.live.vscode.aaaaaaaaaaaaaaaa", "sys.lock_screen"])
        XCTAssertEqual(st.masteredIDs, ["ide.live.vscode.bbbbbbbbbbbbbbbb"])
        XCTAssertEqual(st.overrides["ide.live.vscode.bbbbbbbbbbbbbbbb"], ["⌘", "J"])
        XCTAssertEqual(st.cards["ide.live.vscode.aaaaaaaaaaaaaaaa"]?.totalCorrect, 4)
        XCTAssertNil(st.cards["ide.live.vscode.0"])
        XCTAssertNotNil(st.cards["ide.live.vscode.9"]) // nothing at that position now: left alone
    }

    func testVersionOneStateIsMarkedForTheMigration() {
        var st = PersistedState()
        st.schemaVersion = 1
        PersistenceStore.migrate(&st)
        XCTAssertTrue(st.pendingLiveIDMigration)
        XCTAssertEqual(st.schemaVersion, PersistedState.currentSchemaVersion)

        var fresh = PersistedState()
        PersistenceStore.migrate(&fresh)
        XCTAssertFalse(fresh.pendingLiveIDMigration)
    }
}
