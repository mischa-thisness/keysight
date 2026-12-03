import AppKit
import Foundation

@MainActor
final class KeySightAppDelegate: NSObject, NSApplicationDelegate {
    private var controller: KeySightController!
    private var windowManager: OverlayWindowManager!
    private var menuBar: MenuBarManager!
    private var agentServer: KeySightAgentServer!
    private var distObserver: NSObjectProtocol?
    private var commandSocket: KeySightCommandSocket?
    private var terminateSignalSource: DispatchSourceSignal?

    func applicationDidFinishLaunching(_ notification: Notification) {
        // Single-instance check: if another KeySight is running, tell it to open the HUD and exit cleanly
        if let bundleID = Bundle.main.bundleIdentifier {
            let running = NSRunningApplication.runningApplications(withBundleIdentifier: bundleID)
            if running.count > 1 {
                DistributedNotificationCenter.default().postNotificationName(
                    NSNotification.Name("us.thisness.keysight.command"),
                    object: "keysight://toggle",
                    userInfo: nil,
                    deliverImmediately: true
                )
                NSApp.terminate(nil)
                return
            }
        }

        // Menu-bar agent app (no Dock icon clutter, floats cleanly over Full-Screen Spaces & Spaceman workspaces)
        NSApp.setActivationPolicy(.accessory)

        controller = KeySightController()
        // kill, launchctl stop and logout send SIGTERM, which by default ends the process without
        // applicationWillTerminate. Route it through NSApp.terminate so the last debounced state is saved.
        signal(SIGTERM, SIG_IGN)
        let term = DispatchSource.makeSignalSource(signal: SIGTERM, queue: .main)
        term.setEventHandler {
            MainActor.assumeIsolated { NSApp.terminate(nil) }
        }
        term.resume()
        terminateSignalSource = term
        windowManager = OverlayWindowManager(controller: controller)
        controller.attachWindowManager(windowManager)
        menuBar = MenuBarManager(controller: controller)
        controller.startMonitoring()

        agentServer = KeySightAgentServer(controller: controller)
        agentServer.start()

        // CLI commands arrive over a 0600 Unix socket that only this user's processes can use (see
        // KeySightCommandSocket), so they are never broadcast to other processes in the session.
        let socket = KeySightCommandSocket { [weak self] url in
            Task { @MainActor in
                self?.controller.handleURL(url, source: .cli)
            }
        }
        if socket.start() { commandSocket = socket }

        // Legacy DistributedNotification channel (older CLIs, second-launch handoff). Any process can post one,
        // so handleURL only lets it show or hide the HUD and refresh the status file.
        distObserver = DistributedNotificationCenter.default().addObserver(
            forName: NSNotification.Name("us.thisness.keysight.command"),
            object: nil,
            queue: .main
        ) { [weak self] note in
            guard let urlStr = note.object as? String, let url = URL(string: urlStr) else { return }
            Task { @MainActor in
                self?.controller.handleURL(url, source: .broadcast)
            }
        }

        // Handle optional launch argument like --show, --train, --xray, --audit
        let args = CommandLine.arguments
        if args.contains("--train") {
            controller.openTrainer(tab: .liveArena)
        } else if args.contains("--xray") {
            controller.toggleXRay()
        } else if args.contains("--keychron") {
            controller.openKeychronStudio()
        } else if args.contains("--audit") {
            controller.toggleHUD(forceOpen: true, scope: .auditConflicts)
        } else if args.contains("--show") || !args.contains("--background") {
            // Show welcoming HUD immediately on first interactive launch so user sees it work right away!
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.15) { [weak self] in
                self?.controller.toggleHUD(forceOpen: true)
            }
        }
    }

    func application(_ application: NSApplication, open urls: [URL]) {
        for url in urls {
            controller?.handleURL(url, source: .urlScheme)
        }
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        controller?.toggleHUD(forceOpen: true)
        return true
    }

    func applicationWillTerminate(_ notification: Notification) {
        commandSocket?.stop()
        agentServer?.stop()
        controller?.eventEngine.stop()
        controller?.saveState()
    }
}

/// Machine-independent checks, safe to run anywhere: state, the status file and the shared config dir live in a
/// throwaway folder that is deleted afterwards, and nothing reads this Mac's app configs, the frontmost app or
/// Accessibility. Those checks are in `--diagnose`.
@MainActor
func runSelfTest() -> Int32 {
    var passed = 0
    var failed = 0
    func check(_ name: String, _ cond: Bool, _ detail: String = "") {
        if cond {
            passed += 1
            print("  [PASS] \(name)\(detail.isEmpty ? "" : " — \(detail)")")
        } else {
            failed += 1
            print("  [FAIL] \(name)\(detail.isEmpty ? "" : " — \(detail)")")
        }
    }

    print("=== KeySight Built-In Self-Test ===")

    let selfTestRoot = FileManager.default.temporaryDirectory.appendingPathComponent("keysight-selftest-root-\(UUID().uuidString)")
    let selfTestData = selfTestRoot.appendingPathComponent("data", isDirectory: true)
    let selfTestConfig = selfTestRoot.appendingPathComponent("config", isDirectory: true)
    try? FileManager.default.createDirectory(at: selfTestData, withIntermediateDirectories: true)
    try? FileManager.default.createDirectory(at: selfTestConfig, withIntermediateDirectories: true)
    KeySightSharedConfig.configDirOverride = selfTestConfig
    defer { try? FileManager.default.removeItem(at: selfTestRoot) }
    print("  [INFO] Isolated root: \(selfTestRoot.path)")

    // 1. KeyCodeMap chord parsing, literal "/" keycaps, ranges & non-chords
    let altArrows = KeyCodeMap.parseChords(from: ["⌥", "↑", "/", "↓"])
    check("Parse ⌥ ↑ / ↓", altArrows.count == 2 && altArrows[0].matches(modifiers: [.option, .fn], keyCode: 126, characters: nil) && altArrows[1].matches(modifiers: [.option], keyCode: 125, characters: nil), "\(altArrows.count) chords")

    let lockChords = KeyCodeMap.parseChords(from: ["⌃", "⌘", "Q"])
    check("Parse & Match ⌃ ⌘ Q (Lock Screen)", lockChords.count == 1 && lockChords[0].matches(modifiers: [.control, .command], keyCode: 12, characters: "q"))

    let spacemanWS = KeyCodeMap.parseChords(from: ["⌥", "1", "–", "0"])
    check("Parse Spaceman ⌥ 1 – 0 range", spacemanWS.count == 10 && spacemanWS.contains { $0.matches(modifiers: [.option], keyCode: 19, characters: "2") }, "\(spacemanWS.count) workspace chords")

    let finderViews = KeyCodeMap.parseChords(from: ["⌘", "1", "–", "4"])
    check("Parse Finder ⌘ 1 – 4 range", finderViews.count == 4, "\(finderViews.count) chords")

    let hudSlash = KeyCodeMap.parseChords(from: ["⌃", "⌥", "⌘", "/"])
    check("Parse literal slash ⌃ ⌥ ⌘ /", hudSlash.count == 1 && hudSlash[0].key == "/" && hudSlash[0].modifiers == .hyper3 && !KeyCodeMap.isSeparatorToken(["⌃", "⌥", "⌘", "/"], at: 3))

    let optSlash = KeyCodeMap.parseChords(from: ["⌥", "/"])
    check("Parse literal slash ⌥ /", optSlash.count == 1 && optSlash[0].key == "/" && optSlash[0].modifiers == [.option])

    let bareSlash = KeyCodeMap.parseChords(from: ["/"])
    check("Parse standalone /", bareSlash.count == 1 && bareSlash[0].key == "/" && !KeyCodeMap.isSeparatorToken(["/"], at: 0))

    let ytMute = KeyCodeMap.parseChords(from: ["M", "or", "/", "or", "F"])
    check("Parse M or / or F", ytMute.count == 3 && ytMute[1].key == "/", "\(ytMute.map(\.key))")

    let gesture = KeyCodeMap.parseChords(from: ["Hold Titlebar", "then", "⌃", "←", "/", "→"])
    check("Reject multi-step gesture phrase", gesture.isEmpty)

    let hyperB = KeyCodeMap.parseChords(from: ["⌃", "⌥", "⌘", "B"])
    check("Parse Hammerspoon ⌃ ⌥ ⌘ B", hyperB.count == 1 && hyperB[0].matches(modifiers: .hyper3, keyCode: 11, characters: "b"))

    // 2. Live app configs, the frontmost app and Accessibility depend on this Mac: see --diagnose.

    // 3. Controller catalog uniqueness, search ranking & Guided Tours integrity (curated catalog, throwaway state)
    let ctrl = KeySightController(persistence: PersistenceStore(dataDirectory: selfTestData),
                                  parseLiveConfigs: false, observeSystem: false)
    let allCuratedIDs = CuratedCatalog.allShortcuts.map(\.id)
    check("No duplicate curated shortcut IDs", allCuratedIDs.count == Set(allCuratedIDs).count, "\(allCuratedIDs.count) unique curated shortcuts across \(CuratedCatalog.allProfiles.count) profiles")
    check("Exhaustive catalog populated", ctrl.curatedAndConfigShortcuts.count >= 250, "\(ctrl.curatedAndConfigShortcuts.count) shortcuts")

    ctrl.hudScope = .allApps
    ctrl.searchQuery = "switch conversation"
    let convHits = ctrl.filteredHUDShortcuts()
    check("Search 'switch conversation' finds Antigravity ⌥↑/↓ & ⌘K", convHits.contains { $0.id == "agy.prev_next_conversation" } && convHits.contains { $0.id == "agy.search_conversations" }, "top: \(convHits.first?.title ?? "none")")

    ctrl.searchQuery = "spaceman move window"
    let smHits = ctrl.filteredHUDShortcuts()
    check("Search 'spaceman move window' finds ⌥⇧1–0 & ⌥⇧H/J/K/L", smHits.contains { $0.id == "sm.move_window_workspace" } && smHits.contains { $0.id == "sm.move_tile_left" }, "top: \(smHits.first?.title ?? "none")")

    ctrl.searchQuery = "lock screen"
    let lockHits = ctrl.filteredHUDShortcuts()
    check("Search 'lock screen' finds ⌃⌘Q", lockHits.first?.id == "sys.lock_screen", "top: \(lockHits.first?.title ?? "none")")

    ctrl.searchQuery = "sleep"
    let sleepHits = ctrl.filteredHUDShortcuts()
    check("Search 'sleep' finds Display Sleep, Mac Sleep & Raycast", sleepHits.contains { $0.id == "sys.sleep_display" } && sleepHits.contains { $0.id == "sys.sleep_mac" } && sleepHits.contains { $0.id == "ray.system_sleep_lock" }, "\(sleepHits.count) matches")

    // 4. SM-2 Spaced Repetition math
    var card = SM2CardState()
    card.recordDrill(quality: 5, reactionMs: 950)
    card.recordDrill(quality: 4, reactionMs: 1100)
    check("SM-2 progression & streak", card.repetitions == 2 && card.streak == 2 && card.intervalDays >= 4, "interval=\(card.intervalDays)d ease=\(String(format: "%.2f", card.easeFactor))")
    card.recordMouseMiss()
    check("SM-2 mouse miss prioritizes card immediately", card.mouseMisses == 1 && card.streak == 0 && card.isDue)

    // 5. Guided Tours integrity (every tour shortcut ID exists in catalog!)
    let idSet = Set(ctrl.curatedAndConfigShortcuts.map(\.id))
    let missingTourIDs = CuratedCatalog.guidedTours.flatMap(\.shortcutIDs).filter { !idSet.contains($0) }
    check("All Guided Tour shortcut IDs valid", missingTourIDs.isEmpty, missingTourIDs.isEmpty ? "\(CuratedCatalog.guidedTours.count) tours verified" : "missing: \(missingTourIDs)")

    // 6. Cross-layer logical conflict detector
    let syntheticConflictA = ShortcutItem(id: "test.a", appID: "layer.testA", appName: "TestA", category: "Test", title: "Action A", description: "A", tokens: ["⌃", "⌥", "⌘", "Z"], isGlobal: true)
    let syntheticConflictB = ShortcutItem(id: "test.b", appID: "layer.testB", appName: "TestB", category: "Test", title: "Action B", description: "B", tokens: ["⌃", "⌥", "⌘", "Z"], isGlobal: true)
    let detected = LiveConfigParser.detectLogicalConflicts(allShortcuts: [syntheticConflictA, syntheticConflictB])
    check("Logical cross-layer conflict detection", detected.count == 1 && detected[0].isConflict, detected.first?.owner ?? "none")

    // 7. The live AX menu scrape needs Accessibility and a running Finder: see --diagnose.

    // 8. QMK / VIA Keycode Codec round-trip & edge cases
    let lockEncoded = QMKKeycodeCodec.encode(chord: KeyChord(modifiers: [.control, .command], key: "Q"))
    let lockDecoded = lockEncoded.map { QMKKeycodeCodec.decode($0) }
    check("QMK Codec round-trip ⌃⌘Q -> 0x0914", lockEncoded == 0x0914 && lockDecoded?.tokens == ["⌃", "⌘", "Q"])

    let ksEncoded = QMKKeycodeCodec.encode(chord: KeyChord(modifiers: .hyper3, key: "/"))
    let ksDecoded = ksEncoded.map { QMKKeycodeCodec.decode($0) }
    check("QMK Codec round-trip ⌃⌥⌘/ -> 0x0D38", ksEncoded == 0x0D38 && ksDecoded?.tokens == ["⌃", "⌥", "⌘", "/"])

    let fnEncoded = QMKKeycodeCodec.encode(chord: KeyChord(modifiers: [.fn, .control], key: "F"))
    check("QMK Codec rejects non-USB .fn modifier", fnEncoded == nil)

    let shiftedQ = QMKKeycodeCodec.encode(chord: KeyChord(modifiers: [.command], key: "?"))
    check("QMK Codec encodes shifted ? with Shift bit", shiftedQ == 0x0A38, String(format: "0x%04X", shiftedQ ?? 0))

    let osmDecoded = QMKKeycodeCodec.decode(0x52A2)
    check("QMK Codec decodes QK_ONE_SHOT_MOD (0x52A2)", osmDecoded.category == "Layer" && osmDecoded.shortLabel.hasPrefix("OS") && osmDecoded.fullName.contains("One-Shot"), osmDecoded.shortLabel)

    let l2FactoryOk = QMKKeycodeCodec.q12HELayout.first(where: { $0.row == 5 && $0.col == 5 })?.factoryCode(forLayer: 2) == 0x00E3
                   && QMKKeycodeCodec.q12HELayout.first(where: { $0.row == 5 && $0.col == 6 })?.factoryCode(forLayer: 2) == 0x00E2
    check("Q12PhysicalKey Layer 2 Windows factory codes", l2FactoryOk)

    // 9. Cross-platform Keychron backup JSON decoding (Windows PascalCase -> macOS)
    let winBackupJSON = """
    {"SyncedAtUtc":"2026-11-28T12:00:00Z","ProductName":"Keychron Q12 HE","VendorId":13364,"ProductId":3008,"ViaProtocolVersion":12,"LayerCount":1,"Layers":[[[41]]],"EncodersCw":[169],"EncodersCcw":[170],"MacroCount":16,"MacroBufferSize":1024,"Macros":["hello"]}
    """
    let decodedCross = KeychronFirmwareSnapshot.decodeCrossPlatform(from: Data(winBackupJSON.utf8))
    check("Cross-OS Windows PascalCase Q12 backup decode", decodedCross?.productName == "Keychron Q12 HE" && decodedCross?.keycode(layer: 0, row: 0, col: 0) == 41 && decodedCross?.encodersCW.first == 169 && decodedCross?.macros.first == "hello")

    // 10. ShortcutRebindEngine backend target resolution (read-only). The four ids are curated, so a missing one
    // is a failure rather than a silent pass.
    let rebindIDs = ["sm.flip_split", "hs.sonos_toggle", "chr.split_view", "vsc.palette"]
    let rebindItems = rebindIDs.compactMap { id in ctrl.curatedAndConfigShortcuts.first(where: { $0.id == id }) }
    let missingRebindIDs = rebindIDs.filter { id in !rebindItems.contains(where: { $0.id == id }) }
    check("ShortcutRebindEngine real backends resolved",
          missingRebindIDs.isEmpty && rebindItems.allSatisfy { ctrl.rebindEngine.backend(for: $0).isRealSystemWrite },
          missingRebindIDs.isEmpty ? "\(rebindItems.count) items" : "missing: \(missingRebindIDs)")

    // 11. Agent API auth: a Bearer token is required on every request, loopback included (pure logic, no I/O)
    let tLocal = "local-install-token-for-selftest-0001"
    let tRemote = "remote-token-for-selftest-0002"
    let tEnv = "env-token-for-selftest-0003"
    func authorized(_ loopback: Bool, _ bearer: String?, env: String = "", remote: String = "", local: String = "") -> Bool {
        KeySightAgentServer.isAuthorized(isLoopback: loopback, bearerToken: bearer, envToken: env, remoteToken: remote, localToken: local)
    }
    check("Agent auth rejects loopback requests without a token",
          !authorized(true, nil, local: tLocal) && !authorized(true, "", remote: tRemote, local: tLocal) && !authorized(true, tLocal))
    check("Agent auth rejects a wrong token", !authorized(true, "wrong", remote: tRemote, local: tLocal))
    check("Agent auth accepts the per-install token on loopback only",
          authorized(true, tLocal, local: tLocal) && !authorized(false, tLocal, remote: tRemote, local: tLocal))
    check("Agent auth accepts agent_remote_token on loopback and remote",
          authorized(true, tRemote, remote: tRemote, local: tLocal) && authorized(false, tRemote, remote: tRemote, local: tLocal))
    check("Agent auth: KEYSIGHT_MCP_TOKEN is the only accepted token when set",
          authorized(true, tEnv, env: tEnv, remote: tRemote, local: tLocal) && !authorized(true, tLocal, env: tEnv, remote: tRemote, local: tLocal))
    check("Agent token format validation",
          KeySightSharedConfig.isWellFormedLocalToken(String(repeating: "a", count: 64)) && !KeySightSharedConfig.isWellFormedLocalToken("short"))

    // 12. Agent API DNS-rebinding guard: Host must be this listener's loopback authority; POST must be JSON
    check("Agent Host guard accepts loopback authorities for the listening port",
          KeySightAgentServer.isAllowedLocalHost("127.0.0.1:18430", port: 18430)
          && KeySightAgentServer.isAllowedLocalHost("LocalHost:18430", port: 18430)
          && KeySightAgentServer.isAllowedLocalHost("[::1]:18430", port: 18430))
    check("Agent Host guard rejects missing, portless, wrong-port and foreign hosts",
          !KeySightAgentServer.isAllowedLocalHost(nil, port: 18430)
          && !KeySightAgentServer.isAllowedLocalHost("", port: 18430)
          && !KeySightAgentServer.isAllowedLocalHost("127.0.0.1", port: 18430)
          && !KeySightAgentServer.isAllowedLocalHost("127.0.0.1:1", port: 18430)
          && !KeySightAgentServer.isAllowedLocalHost("rebind.attacker.example:18430", port: 18430)
          && !KeySightAgentServer.isAllowedLocalHost("127.0.0.1:18430.attacker.example", port: 18430))
    check("Agent POST Content-Type check",
          KeySightAgentServer.isJSONContentType("application/json; charset=utf-8")
          && !KeySightAgentServer.isJSONContentType("text/plain") && !KeySightAgentServer.isJSONContentType(nil))

    // 13. Agent guardrail keys are never writable through keysight_config(action: "set") (pure logic, no I/O)
    let agentKeys = KeySightSharedConfig.defaultConfig().keys.filter { $0.hasPrefix("agent_") }
    check("No agent_* guardrail key is agent-writable",
          agentKeys.count >= 5 && agentKeys.allSatisfy { !KeySightSharedConfig.isAgentWritableConfigKey($0) }
          && !KeySightSharedConfig.isAgentWritableConfigKey("AGENT_ALLOW_HARDWARE_FLASH")
          && !KeySightSharedConfig.isAgentWritableConfigKey("not_a_real_key"),
          agentKeys.sorted().joined(separator: ", "))
    check("Display preferences stay agent-writable",
          KeySightSharedConfig.isAgentWritableConfigKey("theme") && KeySightSharedConfig.isAgentWritableConfigKey("overlay_opacity"))
    // keysight_config(set) changes only the keys it was given; the user's other preferences stay as they are.
    var cfgSettings = KeySightSettings()
    cfgSettings.mouseToShortcutCoachEnabled = false
    cfgSettings.keystrokeEchoEnabled = false
    cfgSettings.hudOpacity = 0.6
    KeySightAgentServer.applyConfigValues(["theme": "aurora", "hold_left_cmd_delay": 0.9, "only_essentials_in_peek": true], to: &cfgSettings)
    check("Config set applies only the supplied keys",
          !cfgSettings.mouseToShortcutCoachEnabled && !cfgSettings.keystrokeEchoEnabled && cfgSettings.hudOpacity == 0.6
          && cfgSettings.holdLeftCmdDelay == 0.9 && cfgSettings.onlyEssentialsInPeek
          && !KeySightAgentServer.liveConfigKeys.contains("theme") && KeySightAgentServer.liveConfigKeys.contains("hold_left_opt_delay"))

    // 14. Agent keycode allowlist: firmware/bootloader/EEPROM/vendor keycodes are never agent-bindable
    let agentBlockedCodes: [UInt16] = [0x7C00, 0x7C01, 0x7C03, 0x7000, 0x7820, 0x7E0E, 0x52E0, 0x5300, 0xFFFF, 0x00E8, 0x01FF, 0x7710, 0x771F]
    let agentAllowedCodes: [UInt16] = [0x0000, 0x0001, 0x0004, 0x00A8, 0x00E7, 0x0D38, 0x2F29, 0x4129, 0x5021, 0x5223, 0x5264, 0x52A2, 0x7700, 0x770F]
    check("Agent keycode allowlist rejects quantum/boot/EEPROM/vendor codes", agentBlockedCodes.allSatisfy { !QMKKeycodeCodec.isAgentSafeKeycode($0) })
    check("Agent keycode allowlist accepts basic/modifier/layer/macro codes", agentAllowedCodes.allSatisfy { QMKKeycodeCodec.isAgentSafeKeycode($0) })

    // 15. JSONC keybindings writers: tolerant parse, refuse-on-parse-failure, rotating backups (fixtures only)
    let jsoncFixture = """
    // Place your key bindings in this file
    [
      { "key": "cmd+k cmd+s", "command": "a.one" }, // inline note
      /* block
         comment */
      { "key": "ctrl+/", "command": "b.two", "when": "editorTextFocus && resource =~ /a,]/" },
    ]
    """
    func jsonArray(_ data: Data?) -> [[String: Any]] {
        guard let data = data, let arr = try? JSONSerialization.jsonObject(with: data) as? [[String: Any]] else { return [] }
        return arr
    }
    let jsoncParsed: [[String: Any]] = (JSONCText.parse(jsoncFixture) as? [[String: Any]]) ?? []
    let jsoncWhen: String = jsoncParsed.count == 2 ? ((jsoncParsed[1]["when"] as? String) ?? "") : ""
    let jsoncKey: String = jsoncParsed.count == 2 ? ((jsoncParsed[1]["key"] as? String) ?? "") : ""
    check("JSONC parser accepts line, inline and block comments plus trailing commas",
          jsoncParsed.count == 2 && jsoncWhen == "editorTextFocus && resource =~ /a,]/" && jsoncKey == "ctrl+/")

    let mergedArr = jsonArray(ShortcutRebindEngine.mergedVsCodeKeybindings(existing: jsoncFixture, command: "b.two", key: "cmd+shift+7"))
    let mergedFirstCommand: String = mergedArr.count == 2 ? ((mergedArr[0]["command"] as? String) ?? "") : ""
    let mergedFirstKey: String = mergedArr.count == 2 ? ((mergedArr[0]["key"] as? String) ?? "") : ""
    let mergedSecondKey: String = mergedArr.count == 2 ? ((mergedArr[1]["key"] as? String) ?? "") : ""
    check("VS Code rebind keeps every other binding",
          mergedFirstCommand == "a.one" && mergedFirstKey == "cmd+k cmd+s" && mergedSecondKey == "cmd+shift+7")

    let appendedArr = jsonArray(ShortcutRebindEngine.mergedVsCodeKeybindings(existing: jsoncFixture, command: "c.three", key: "cmd+9"))
    let removedArr = jsonArray(ShortcutRebindEngine.mergedVsCodeKeybindings(existing: jsoncFixture, command: "a.one", key: nil))
    check("VS Code rebind appends new commands and removes only the named one", appendedArr.count == 3 && removedArr.count == 1)

    let truncatedRefused: Bool = ShortcutRebindEngine.mergedVsCodeKeybindings(existing: "[ { \"key\": \"cmd+k\", \"command\": ", command: "x", key: "cmd+1") == nil
    let objectRefused: Bool = ShortcutRebindEngine.mergedVsCodeKeybindings(existing: "{ \"not\": \"an array\" }", command: "x", key: "cmd+1") == nil
    check("VS Code rebind refuses a file it cannot parse", truncatedRefused && objectRefused)

    let missingOK: Bool = ShortcutRebindEngine.mergedVsCodeKeybindings(existing: nil, command: "x", key: "cmd+1") != nil
    let emptyOK: Bool = ShortcutRebindEngine.mergedVsCodeKeybindings(existing: "  \n", command: "x", key: "cmd+1") != nil
    let commentOnlyOK: Bool = ShortcutRebindEngine.mergedVsCodeKeybindings(existing: "// nothing yet\n", command: "x", key: "cmd+1") != nil
    check("VS Code rebind treats missing, empty and comment-only files as an empty list", missingOK && emptyOK && commentOnlyOK)

    let cliData = ShortcutRebindEngine.mergedAntigravityCLIKeybindings(
        existing: "{ \"prompt.cancel\": [\"ctrl+c\"], \"other\": { \"kept\": true } }", command: "cli.cycle_mode", key: "ctrl+m")
    var cliMerged: [String: Any] = [:]
    if let cliData = cliData, let obj = try? JSONSerialization.jsonObject(with: cliData) as? [String: Any] {
        cliMerged = obj
    }
    let cliNewValue: [String] = (cliMerged["cli.cycle_mode"] as? [String]) ?? []
    let cliBrokenRefused: Bool = ShortcutRebindEngine.mergedAntigravityCLIKeybindings(existing: "{ broken", command: "x", key: "ctrl+m") == nil
    let cliArrayRefused: Bool = ShortcutRebindEngine.mergedAntigravityCLIKeybindings(existing: "[1, 2]", command: "x", key: "ctrl+m") == nil
    check("Antigravity CLI rebind keeps other entries and refuses unparseable files",
          cliMerged.count == 3 && cliNewValue == ["ctrl+m"] && cliBrokenRefused && cliArrayRefused)

    let backupDir = FileManager.default.temporaryDirectory.appendingPathComponent("keysight-selftest-\(UUID().uuidString)")
    try? FileManager.default.createDirectory(at: backupDir, withIntermediateDirectories: true)
    let backupTarget = backupDir.appendingPathComponent("keybindings.json")
    try? jsoncFixture.write(to: backupTarget, atomically: true, encoding: .utf8)
    var backupsOK = true
    for n in 0..<7 {
        if (try? ShortcutRebindEngine.backupConfigFile(backupTarget, keep: 5, now: Date(timeIntervalSince1970: 1_700_000_000 + Double(n)))) == nil {
            backupsOK = false
        }
    }
    let backupNames = ((try? FileManager.default.contentsOfDirectory(atPath: backupDir.path)) ?? []).filter { $0.hasSuffix(".bak") }
    check("Rebind backups are timestamped and only the newest five are kept", backupsOK && backupNames.count == 5, "\(backupNames.count) backups")
    try? FileManager.default.removeItem(at: backupDir)

    // 16. state.json: older layouts load intact, unreadable files are kept aside (temp-folder fixtures only)
    let stateDir = FileManager.default.temporaryDirectory.appendingPathComponent("keysight-state-selftest-\(UUID().uuidString)")
    let oldDir = stateDir.appendingPathComponent("old")
    let badDir = stateDir.appendingPathComponent("bad")
    let newerDir = stateDir.appendingPathComponent("newer")
    for dir in [oldDir, badDir, newerDir] {
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
    }
    let oldLayout = """
    {
      "pinnedIDs": ["sys.lock_screen", "custom.one"],
      "masteredIDs": ["agy.toggle_side_panel"],
      "customShortcuts": [
        { "id": "custom.one", "title": "One", "tokens": ["⌃", "1"], "source": "Removed Source Name" }
      ],
      "cards": { "sys.lock_screen": { "repetitions": 3, "easeFactor": 2.2, "totalCorrect": 7, "lastUsedDate": "2026-01-02T03:04:05Z" } },
      "settings": { "hudOpacity": 0.8 },
      "fieldFromAnotherRelease": 42
    }
    """
    try? oldLayout.write(to: oldDir.appendingPathComponent("state.json"), atomically: true, encoding: .utf8)
    let oldStore = PersistenceStore(dataDirectory: oldDir)
    let oldResult = oldStore.loadWithNotice()
    let oldState = oldResult.state
    let oldCard: SM2CardState = oldState.cards["sys.lock_screen"] ?? SM2CardState()
    let oldCustom: ShortcutItem? = oldState.customShortcuts.first
    let oldListsOK: Bool = oldState.pinnedIDs == ["sys.lock_screen", "custom.one"] && oldState.masteredIDs == ["agy.toggle_side_panel"]
    let oldCustomOK: Bool = oldState.customShortcuts.count == 1 && oldCustom?.source == ShortcutSource.custom && (oldCustom?.defaultTokens ?? []) == ["⌃", "1"]
    let oldCardOK: Bool = oldCard.repetitions == 3 && oldCard.totalCorrect == 7 && oldCard.lastUsedDate != nil && oldCard.streak == 0
    let oldSettingsOK: Bool = oldState.settings.hudOpacity == 0.8 && oldState.settings.holdLeftCmdDelay == KeySightSettings().holdLeftCmdDelay
    let undecoratedVersion: Int = (try? PersistenceStore.decodeState(Data(oldLayout.utf8)))?.schemaVersion ?? -1
    let oldVersionOK: Bool = oldResult.notice == nil && oldState.schemaVersion == PersistedState.currentSchemaVersion && undecoratedVersion == 1
    check("State: a file with missing fields loads with its data and the defaults",
          oldVersionOK && oldListsOK && oldCustomOK && oldCardOK && oldSettingsOK)
    oldStore.save(oldResult.state)
    let reloaded = PersistenceStore(dataDirectory: oldDir).loadWithNotice()
    let savedText = (try? String(contentsOf: oldDir.appendingPathComponent("state.json"), encoding: .utf8)) ?? ""
    let roundTripDataOK: Bool = reloaded.notice == nil && reloaded.state.cards.count == 1 && reloaded.state.pinnedIDs.count == 2
    check("State: round trip writes schemaVersion and keeps the data", roundTripDataOK && savedText.contains("\"schemaVersion\""))
    // A debounced snapshot numbered before a newer synchronous save must not land over it.
    let staleVersion = oldStore.reserveStateVersion()
    oldStore.save(oldResult.state)
    let staleWritten = oldStore.saveRawData(Data("{}".utf8), version: staleVersion)
    let afterStale = (try? String(contentsOf: oldDir.appendingPathComponent("state.json"), encoding: .utf8)) ?? ""
    check("State: an older snapshot never overwrites a newer save", !staleWritten && afterStale.contains("\"schemaVersion\""))

    let badText = "{ \"pinnedIDs\": [\"keep.me\"], \"cards\": { truncated"
    try? badText.write(to: badDir.appendingPathComponent("state.json"), atomically: true, encoding: .utf8)
    let badStore = PersistenceStore(dataDirectory: badDir)
    let badResult = badStore.loadWithNotice()
    badStore.save(badResult.state)
    let keptNames = ((try? FileManager.default.contentsOfDirectory(atPath: badDir.path)) ?? []).filter { $0.hasPrefix("state.corrupt-") }
    var keptText = ""
    if let keptName = keptNames.first {
        keptText = (try? String(contentsOf: badDir.appendingPathComponent(keptName), encoding: .utf8)) ?? ""
    }
    let keptOK: Bool = keptNames.count == 1 && keptText == badText
    check("State: an unreadable file is kept aside, reported, and survives the next save",
          badResult.notice != nil && keptOK && badResult.state.cards.isEmpty)

    try? "{ \"schemaVersion\": 99, \"masteredIDs\": [\"a.b\"] }".write(to: newerDir.appendingPathComponent("state.json"), atomically: true, encoding: .utf8)
    let newerResult = PersistenceStore(dataDirectory: newerDir).loadWithNotice()
    let newerCopies = ((try? FileManager.default.contentsOfDirectory(atPath: newerDir.path)) ?? []).filter { $0.hasPrefix("state.from-v99-") }
    let newerDataOK: Bool = newerResult.state.masteredIDs == ["a.b"] && newerResult.state.schemaVersion == PersistedState.currentSchemaVersion
    check("State: a file from a newer layout is copied before this build rewrites it",
          newerResult.notice != nil && newerCopies.count == 1 && newerDataOK)
    try? FileManager.default.removeItem(at: stateDir)

    print("=== Summary: \(passed) passed, \(failed) failed ===")
    return failed == 0 ? 0 : 1
}

/// Checks that depend on this Mac: its live app configs and the Accessibility menu scrape. Reads the real configs
/// and a copy of state.json but writes nothing of the user's (state and the status file go to a throwaway
/// folder). A check that cannot run here prints SKIP, never PASS; exit code 1 only when a check that ran failed.
@MainActor
func runDiagnose() -> Int32 {
    var failed = 0
    func report(_ result: String, _ name: String, _ detail: String) {
        if result == "FAIL" { failed += 1 }
        print("  [\(result)] \(name) — \(detail)")
    }

    print("=== KeySight Diagnose (this Mac) ===")
    let fm = FileManager.default
    let root = fm.temporaryDirectory.appendingPathComponent("keysight-diagnose-\(UUID().uuidString)")
    try? fm.createDirectory(at: root, withIntermediateDirectories: true)
    defer { try? fm.removeItem(at: root) }
    // A copy, so the user's overrides apply but nothing is ever written back to the real file.
    let realState = PersistenceStore().stateURL
    if fm.fileExists(atPath: realState.path) {
        try? fm.copyItem(at: realState, to: root.appendingPathComponent("state.json"))
    }

    let ctrl = KeySightController(persistence: PersistenceStore(dataDirectory: root), observeSystem: false)
    let sources = ctrl.syncedConfigSources
    print("  [INFO] Live config sources (\(sources.count)): \(sources.joined(separator: ", "))")
    print("  [INFO] Catalog: \(ctrl.curatedAndConfigShortcuts.count) shortcuts, \(ctrl.auditEntries.filter(\.isConflict).count) conflicts")

    if !AXIsProcessTrusted() {
        report("SKIP", "Live AXMenuScraper on Finder", "Accessibility is not granted to this binary")
    } else if let finder = NSRunningApplication.runningApplications(withBundleIdentifier: "com.apple.finder").first {
        let scraped = ctrl.axMenuScraper.scrapeMenus(pid: finder.processIdentifier, bundleID: "com.apple.finder", appName: "Finder", forceRefresh: true)
        report(scraped.count >= 20 ? "PASS" : "FAIL", "Live AXMenuScraper on Finder", "\(scraped.count) live Finder menu shortcuts scraped")
    } else {
        report("SKIP", "Live AXMenuScraper on Finder", "Finder is not running")
    }

    print("=== Diagnose: \(failed) failed ===")
    return failed == 0 ? 0 : 1
}

MainActor.assumeIsolated {
    if CommandLine.arguments.contains("--self-test") {
        exit(runSelfTest())
    }
    if CommandLine.arguments.contains("--diagnose") {
        exit(runDiagnose())
    }
    let app = NSApplication.shared
    let delegate = KeySightAppDelegate()
    app.delegate = delegate
    app.run()
}
