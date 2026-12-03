import Foundation
import XCTest
@testable import KeySight

/// The JSON rebind writers against fixture files under a temporary home folder (never the real one).
final class RebindWriterTests: XCTestCase {
    private var home: TempFolder!
    private var engine: ShortcutRebindEngine!

    private let vsCodeRel = "Library/Application Support/Code/User/keybindings.json"
    private let cliRel = ".gemini/antigravity-cli/keybindings.json"

    override func setUp() {
        super.setUp()
        home = TempFolder("keysight-home")
        engine = ShortcutRebindEngine(homeDirectory: home.url)
    }

    override func tearDown() {
        home.cleanup()
        super.tearDown()
    }

    private func vsCodeItem(_ command: String) -> ShortcutItem {
        ShortcutItem(id: "ide.live.test", appID: "com.microsoft.VSCode", appName: "VS Code", category: "Editor",
                     title: command, description: "", tokens: ["⌘", "P"])
    }

    private func cliItem() -> ShortcutItem {
        ShortcutItem(id: "cli.cancel", appID: "layer.cli", appName: "CLI", category: "CLI",
                     title: "Cancel", description: "", tokens: ["⌃", "C"])
    }

    private func isSuccess(_ r: Result<String, Error>) -> Bool {
        if case .success = r { return true }
        return false
    }

    private func backups(_ rel: String) -> [String] {
        let file = home.url.appendingPathComponent(rel)
        let names = (try? FileManager.default.contentsOfDirectory(atPath: file.deletingLastPathComponent().path)) ?? []
        return names.filter { $0.hasPrefix(file.lastPathComponent + ".keysight.") && $0.hasSuffix(".bak") }
    }

    // MARK: VS Code keybindings.json

    func testVsCodeUpdatesJsoncAndKeepsOtherBindings() throws {
        let original = """
        // Place your key bindings in this file
        [
          { "key": "cmd+shift+t", "command": "workbench.action.terminal.new" }, // keep me
          /* block comment */
          { "key": "cmd+p", "command": "workbench.action.quickOpen", },
        ]
        """
        home.write(vsCodeRel, original)
        XCTAssertTrue(isSuccess(engine.applyRealRebind(item: vsCodeItem("workbench.action.quickOpen"), newTokens: ["⌃", "⌥", "K"])))

        let arr = try XCTUnwrap(parseJSONC(home.read(vsCodeRel)) as? [[String: Any]])
        XCTAssertEqual(arr.count, 2)
        XCTAssertTrue(arr.contains { ($0["command"] as? String) == "workbench.action.terminal.new" && ($0["key"] as? String) == "cmd+shift+t" })
        XCTAssertTrue(arr.contains { ($0["command"] as? String) == "workbench.action.quickOpen" && ($0["key"] as? String) == "ctrl+alt+k" })

        let baks = backups(vsCodeRel)
        XCTAssertEqual(baks.count, 1)
        let bakURL = home.url.appendingPathComponent(vsCodeRel).deletingLastPathComponent().appendingPathComponent(baks[0])
        XCTAssertEqual(try String(contentsOf: bakURL, encoding: .utf8), original)
    }

    func testVsCodeCreatesFileWhenMissing() throws {
        XCTAssertTrue(isSuccess(engine.applyRealRebind(item: vsCodeItem("my.command"), newTokens: ["⌘", "⇧", "J"])))
        let arr = try XCTUnwrap(parseJSONC(home.read(vsCodeRel)) as? [[String: Any]])
        XCTAssertEqual(arr.count, 1)
        XCTAssertEqual(arr[0]["key"] as? String, "shift+cmd+j")
        XCTAssertTrue(backups(vsCodeRel).isEmpty)
    }

    func testVsCodeNeverOverwritesUnparseableFile() {
        for broken in ["[ { \"key\": \"cmd+p\", \"command\": \"a\" ", "{ \"not\": \"an array\" }", "<<<<<<< merge conflict"] {
            home.write(vsCodeRel, broken)
            let result = engine.applyRealRebind(item: vsCodeItem("my.command"), newTokens: ["⌘", "K"])
            XCTAssertFalse(isSuccess(result), broken)
            XCTAssertEqual(home.read(vsCodeRel), broken)
            XCTAssertTrue(backups(vsCodeRel).isEmpty, broken)
        }
    }

    func testVsCodeResetRemovesOnlyThatCommand() throws {
        home.write(vsCodeRel, #"[ { "key": "cmd+k", "command": "mine" }, { "key": "cmd+j", "command": "other" } ]"#)
        XCTAssertTrue(isSuccess(engine.resetRealRebind(item: vsCodeItem("mine"))))
        let arr = try XCTUnwrap(parseJSONC(home.read(vsCodeRel)) as? [[String: Any]])
        XCTAssertEqual(arr.count, 1)
        XCTAssertEqual(arr[0]["command"] as? String, "other")
    }

    func testVsCodeResetLeavesUnparseableFileUntouched() {
        home.write(vsCodeRel, "[ broken")
        XCTAssertFalse(isSuccess(engine.resetRealRebind(item: vsCodeItem("mine"))))
        XCTAssertEqual(home.read(vsCodeRel), "[ broken")
    }

    func testMergedVsCodeKeybindingsTreatsBlankAndCommentOnlyAsEmpty() throws {
        for blank in [nil, "", "   \n", "// only a comment\n"] as [String?] {
            let data = try XCTUnwrap(ShortcutRebindEngine.mergedVsCodeKeybindings(existing: blank, command: "c", key: "cmd+k"))
            let arr = try XCTUnwrap(JSONSerialization.jsonObject(with: data) as? [[String: Any]])
            XCTAssertEqual(arr.count, 1)
        }
        XCTAssertNil(ShortcutRebindEngine.mergedVsCodeKeybindings(existing: "[1, 2]", command: "c", key: "cmd+k"))
    }

    // MARK: Antigravity CLI keybindings.json

    func testAntigravityCliWriteAndReset() throws {
        home.write(cliRel, #"{ "other.command": ["ctrl+o"], }"#)
        XCTAssertTrue(isSuccess(engine.applyRealRebind(item: cliItem(), newTokens: ["⌃", "Q"])))
        var dict = try XCTUnwrap(parseJSONC(home.read(cliRel)) as? [String: Any])
        XCTAssertEqual(dict["prompt.cancel"] as? [String], ["ctrl+q"])
        XCTAssertEqual(dict["other.command"] as? [String], ["ctrl+o"])

        XCTAssertTrue(isSuccess(engine.resetRealRebind(item: cliItem())))
        dict = try XCTUnwrap(parseJSONC(home.read(cliRel)) as? [String: Any])
        XCTAssertNil(dict["prompt.cancel"])
        XCTAssertNotNil(dict["other.command"])
    }

    func testAntigravityCliNeverOverwritesUnparseableFile() {
        home.write(cliRel, "{ nope")
        XCTAssertFalse(isSuccess(engine.applyRealRebind(item: cliItem(), newTokens: ["⌃", "Q"])))
        XCTAssertEqual(home.read(cliRel), "{ nope")
    }

    // MARK: Ghostty config

    private let ghosttyRel = ".config/ghostty/config"

    private func ghosttyItem(_ actionRaw: String) -> ShortcutItem {
        ShortcutItem(id: "gh.live.\(actionRaw.replacingOccurrences(of: ":", with: "_"))", appID: "com.mitchellh.ghostty",
                     appName: "Ghostty", category: "Live Ghostty Config", title: actionRaw, description: "", tokens: ["⌘", "D"])
    }

    func testGhosttyParameterizedActionKeepsItsColon() {
        home.write(ghosttyRel, "font-size = 13\nkeybind = super+d=new_split:right\nkeybind = super+t=new_tab\n")
        XCTAssertTrue(isSuccess(engine.applyRealRebind(item: ghosttyItem("new_split:right"), newTokens: ["⌘", "⇧", "D"])))
        XCTAssertEqual(home.read(ghosttyRel), "font-size = 13\nkeybind = super+shift+d=new_split:right\nkeybind = super+t=new_tab\n")
        XCTAssertEqual(backups(ghosttyRel).count, 1)
    }

    func testGhosttyKeepsTriggerPrefixesAndIndentation() {
        home.write(ghosttyRel, "  keybind = global:super+grave=toggle_quick_terminal\n")
        XCTAssertTrue(isSuccess(engine.applyRealRebind(item: ghosttyItem("toggle_quick_terminal"), newTokens: ["⌘", "⌥", "T"])))
        XCTAssertEqual(home.read(ghosttyRel), "  keybind = global:super+alt+t=toggle_quick_terminal\n")
    }

    func testGhosttyMissingBindingChangesNothing() {
        home.write(ghosttyRel, "keybind = super+t=new_tab\n")
        XCTAssertFalse(isSuccess(engine.applyRealRebind(item: ghosttyItem("goto_tab:3"), newTokens: ["⌘", "3"])))
        XCTAssertEqual(home.read(ghosttyRel), "keybind = super+t=new_tab\n")
        XCTAssertTrue(backups(ghosttyRel).isEmpty)
    }

    func testGhosttyKeybindParts() {
        typealias E = ShortcutRebindEngine
        XCTAssertEqual(E.ghosttyKeybindParts("keybind = ctrl+a=text:a=b")?.action, "text:a=b")
        XCTAssertNil(E.ghosttyKeybindParts("# keybind = ctrl+a=new_tab"))
        XCTAssertNil(E.ghosttyKeybindParts("keybinding-mode = x=y"))
        XCTAssertEqual(E.ghosttyTriggerPrefixes("global:unconsumed:super+a"), "global:unconsumed:")
    }

    // MARK: Key names per target

    func testConfigChordUsesEachTargetsKeyNames() {
        typealias E = ShortcutRebindEngine
        func chord(_ mods: KeyModifiers, _ key: String) -> KeyChord { KeyChord(modifiers: mods, key: key) }
        XCTAssertEqual(E.configChord(chord([.command], "↑"), style: .vsCode), "cmd+up")
        XCTAssertEqual(E.configChord(chord([.command], "↑"), style: .ghostty), "super+arrow_up")
        XCTAssertEqual(E.configChord(chord([.control, .option], "⌫"), style: .vsCode), "ctrl+alt+backspace")
        XCTAssertEqual(E.configChord(chord([.control], "⌫"), style: .ghostty), "ctrl+backspace")
        XCTAssertEqual(E.configChord(chord([.command], "Esc"), style: .vsCode), "cmd+escape")
        XCTAssertEqual(E.configChord(chord([.command], "PgDn"), style: .ghostty), "super+page_down")
        XCTAssertEqual(E.configChord(chord([.command], "+"), style: .vsCode), "shift+cmd+=")
        XCTAssertEqual(E.configChord(chord([.command], "+"), style: .ghostty), "super+shift+equal")
        XCTAssertEqual(E.configChord(chord([.control], "KP1"), style: .vsCode), "ctrl+numpad1")
        XCTAssertEqual(E.configChord(chord([.control], "K"), style: .ghostty), "ctrl+k")
        XCTAssertNil(E.configChord(chord([.control], "KPEnt"), style: .vsCode))
        XCTAssertNil(E.configChord(chord([.control], "F20"), style: .vsCode))
        XCTAssertEqual(E.configChord(chord([.control], "F20"), style: .ghostty), "ctrl+f20")
        XCTAssertNil(E.configChord(chord([.control], "Help"), style: .ghostty))
    }

    func testVsCodeSequenceRebindIsWrittenWhole() throws {
        XCTAssertTrue(isSuccess(engine.applyRealRebind(item: vsCodeItem("my.command"), newTokens: ["⌘", "K", "then", "⌘", "S"])))
        var arr = try XCTUnwrap(parseJSONC(home.read(vsCodeRel)) as? [[String: Any]])
        XCTAssertEqual(arr.first?["key"] as? String, "cmd+k cmd+s")
        XCTAssertTrue(isSuccess(engine.applyRealRebind(item: vsCodeItem("my.command"), newTokens: ["⌘", "K", "then", "V"])))
        arr = try XCTUnwrap(parseJSONC(home.read(vsCodeRel)) as? [[String: Any]])
        XCTAssertEqual(arr.first?["key"] as? String, "cmd+k v")
        XCTAssertFalse(isSuccess(engine.applyRealRebind(item: vsCodeItem("my.command"), newTokens: ["⌘", "K", "then", "⌘"])))
    }

    func testVsCodeArrowRebindWritesUp() throws {
        XCTAssertTrue(isSuccess(engine.applyRealRebind(item: vsCodeItem("my.command"), newTokens: ["⌘", "↑"])))
        let arr = try XCTUnwrap(parseJSONC(home.read(vsCodeRel)) as? [[String: Any]])
        XCTAssertEqual(arr.first?["key"] as? String, "cmd+up")
    }

    func testKeyWithoutTargetNameIsRefusedBeforeWriting() {
        home.write(vsCodeRel, "[]")
        XCTAssertFalse(isSuccess(engine.applyRealRebind(item: vsCodeItem("my.command"), newTokens: ["⌘", "F20"])))
        XCTAssertEqual(home.read(vsCodeRel), "[]")
        XCTAssertTrue(backups(vsCodeRel).isEmpty)
    }

    // MARK: Hammerspoon init.lua

    func testHammerspoonKeepsPrefixIndentationAndCallback() throws {
        let text = """
        local hyper = {"ctrl", "alt", "cmd"}
        if true then
          local hk = hs.hotkey.bind(hyper, "B", function() toggleChromeZeroBar() end) -- note
        end
        """
        let out = try XCTUnwrap(ShortcutRebindEngine.rewrittenHammerspoonInit(
            text, functionName: "toggleChromeZeroBar", matchKeys: ["B"], sharedFunction: false, modifiers: .hyper3, key: "N"))
        XCTAssertEqual(out, text.replacingOccurrences(of: #"(hyper, "B","#, with: #"(hyper, "N","#))
    }

    func testHammerspoonWritesExplicitTableWithoutHyperGlobal() throws {
        let text = #"hs.hotkey.bind(hyper, "B", function() toggleChromeZeroBar() end)"#
        let out = try XCTUnwrap(ShortcutRebindEngine.rewrittenHammerspoonInit(
            text, functionName: "toggleChromeZeroBar", matchKeys: ["B"], sharedFunction: false, modifiers: .hyper3, key: "B"))
        XCTAssertEqual(out, #"hs.hotkey.bind({ "ctrl", "alt", "cmd" }, "B", function() toggleChromeZeroBar() end)"#)
    }

    func testHammerspoonSharedFunctionMatchesTheRightKeyAndSkipsComments() throws {
        let text = """
        -- hs.hotkey.bind({"cmd"}, "[", function() sonosBeamVolume(-5) end)
        hs.hotkey.bind({"cmd"}, "]", function() sonosBeamVolume(5) end)
        hs.hotkey.bind({"cmd"}, '[', function() sonosBeamVolume(-5) end)
        """
        let out = try XCTUnwrap(ShortcutRebindEngine.rewrittenHammerspoonInit(
            text, functionName: "sonosBeamVolume", matchKeys: ["["], sharedFunction: true, modifiers: [.control, .shift], key: "-"))
        let lines = out.components(separatedBy: "\n")
        XCTAssertEqual(lines[0], #"-- hs.hotkey.bind({"cmd"}, "[", function() sonosBeamVolume(-5) end)"#)
        XCTAssertEqual(lines[1], #"hs.hotkey.bind({"cmd"}, "]", function() sonosBeamVolume(5) end)"#)
        XCTAssertEqual(lines[2], #"hs.hotkey.bind({ "ctrl", "shift" }, "-", function() sonosBeamVolume(-5) end)"#)
        XCTAssertNil(ShortcutRebindEngine.rewrittenHammerspoonInit(
            text, functionName: "missingFunction", matchKeys: ["X"], sharedFunction: false, modifiers: [.command], key: "x"))
    }

    func testHammerspoonUsesHyperOnlyWhenItsTableMatches() {
        XCTAssertEqual(ShortcutRebindEngine.luaHyperModifiers("local hyper = {\"cmd\", \"alt\", \"ctrl\", \"shift\"}"), .hyper4)
        XCTAssertNil(ShortcutRebindEngine.luaHyperModifiers("local meh = {\"ctrl\"}"))
        let text = "hyper = {\"ctrl\", \"alt\", \"cmd\", \"shift\"}\n" + #"hs.hotkey.bind(hyper, "B", function() toggleChromeZeroBar() end)"#
        let out = ShortcutRebindEngine.rewrittenHammerspoonInit(text, functionName: "toggleChromeZeroBar", matchKeys: ["B"],
                                                               sharedFunction: false, modifiers: .hyper3, key: "B")
        XCTAssertEqual(out?.components(separatedBy: "\n").last, #"hs.hotkey.bind({ "ctrl", "alt", "cmd" }, "B", function() toggleChromeZeroBar() end)"#)
    }

    func testHammerspoonQuotesAndKeyNames() {
        typealias E = ShortcutRebindEngine
        XCTAssertEqual(E.luaString("\""), #""\"""#)
        XCTAssertEqual(E.luaString("\\"), #""\\""#)
        XCTAssertEqual(E.hammerspoonKeyName("↑"), "up")
        XCTAssertEqual(E.hammerspoonKeyName("⌫"), "delete")
        XCTAssertEqual(E.hammerspoonKeyName("⌦"), "forwarddelete")
        XCTAssertEqual(E.hammerspoonKeyName("Enter"), "return")
        XCTAssertEqual(E.hammerspoonKeyName("KP1"), "pad1")
        XCTAssertEqual(E.hammerspoonKeyName("\\"), "\\")
        XCTAssertNil(E.hammerspoonKeyName("F21"))
        XCTAssertNil(E.hammerspoonKeyName("⏏"))
    }

    func testHammerspoonRebindWritesFileAndBackup() throws {
        let rel = ".hammerspoon/init.lua"
        home.write(rel, "local hyper = {\"ctrl\", \"alt\", \"cmd\"}\n  hs.hotkey.bind(hyper, \"B\", function() toggleChromeZeroBar() end)\n")
        let item = ShortcutItem(id: "hs.chrome_zerobar", appID: "layer.hammerspoon", appName: "Hammerspoon", category: "Hammerspoon",
                                title: "Zero Bar", description: "", tokens: ["⌃", "⌥", "⌘", "B"])
        XCTAssertTrue(isSuccess(engine.applyRealRebind(item: item, newTokens: ["⌃", "⌥", "⌘", "↑"])))
        XCTAssertEqual(home.read(rel), "local hyper = {\"ctrl\", \"alt\", \"cmd\"}\n  hs.hotkey.bind(hyper, \"up\", function() toggleChromeZeroBar() end)\n")
        XCTAssertEqual(backups(rel).count, 1)
    }

    // MARK: Backups and overlay-only items

    func testBackupRotationKeepsNewestFive() throws {
        let file = home.write("cfg/settings.json", "{}")
        let base = Date(timeIntervalSince1970: 1_700_000_000)
        for i in 0..<7 {
            try ShortcutRebindEngine.backupConfigFile(file, keep: 5, now: base.addingTimeInterval(Double(i)))
        }
        let baks = backups("cfg/settings.json").sorted()
        XCTAssertEqual(baks.count, 5)
        XCTAssertFalse(baks.contains { $0.contains(Self.stamp(base)) }, "oldest backup should be pruned")
        XCTAssertTrue(baks.contains { $0.contains(Self.stamp(base.addingTimeInterval(6))) })
    }

    private static func stamp(_ d: Date) -> String {
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX")
        f.dateFormat = "yyyyMMdd-HHmmss-SSS"
        return f.string(from: d)
    }

    func testOverlayOnlyItemWritesNothing() throws {
        let item = ShortcutItem(id: "some.curated.id", appID: "com.example.app", appName: "Example", category: "General",
                                title: "Something", description: "", tokens: ["⌘", "K"])
        XCTAssertTrue(isSuccess(engine.applyRealRebind(item: item, newTokens: ["⌘", "J"])))
        let contents = try FileManager.default.contentsOfDirectory(atPath: home.url.path)
        XCTAssertTrue(contents.isEmpty, "\(contents)")
    }

    // MARK: NSUserKeyEquivalents bundle IDs

    func testOnlyPlainBundleIDsAreWritable() {
        typealias E = ShortcutRebindEngine
        XCTAssertTrue(E.isWritableBundleID("com.google.Chrome"))
        XCTAssertTrue(E.isWritableBundleID("org.example.my-app_2"))
        for bad in ["", "-g", "-globalDomain", "NSGlobalDomain", "../../.ssh/config", "com.example/evil",
                    ".hidden", "com.example..x", "com example", "com.example\u{0}"] {
            XCTAssertFalse(E.isWritableBundleID(bad), bad)
        }
    }

    func testRemainingKeyEquivalentsDropsOnlyThatTitle() throws {
        typealias E = ShortcutRebindEngine
        let left = try XCTUnwrap(E.remainingKeyEquivalents(["Task Manager": "@~t", "Show Tabs Vertically": "@~v"], removing: "Task Manager"))
        XCTAssertEqual(left as? [String: String], ["Show Tabs Vertically": "@~v"])
        XCTAssertNil(E.remainingKeyEquivalents(["Task Manager": "@~t"], removing: "Task Manager"))
    }

    func testPlistPathStaysUnderPreferences() {
        let prefs = home.url.appendingPathComponent("Library/Preferences").standardizedFileURL.path
        XCTAssertEqual(engine.preferencesPlistURL(for: "com.example.app")?.deletingLastPathComponent().path, prefs)
        XCTAssertNil(engine.preferencesPlistURL(for: "../escape"))
    }

    func testLiveMenuItemWithUnsafeBundleIDFallsBackToOverlay() {
        let item = ShortcutItem(id: "missed.test", appID: "-g", appName: "Odd", category: "Menu",
                                title: "Do Thing", description: "", tokens: ["⌘", "K"], menuPath: ["File", "Do Thing"])
        XCTAssertFalse(engine.backend(for: item).isRealSystemWrite)
        XCTAssertTrue(isSuccess(engine.applyRealRebind(item: item, newTokens: ["⌘", "J"])))
    }

    func testDefaultHomeIsTheUsersHome() {
        XCTAssertEqual(ShortcutRebindEngine().homeDirectory.standardizedFileURL,
                       FileManager.default.homeDirectoryForCurrentUser.standardizedFileURL)
    }
}
