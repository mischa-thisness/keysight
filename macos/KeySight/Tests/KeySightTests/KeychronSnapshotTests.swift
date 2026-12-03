import Foundation
import XCTest
@testable import KeySight

/// A scripted VIA keyboard in memory: keymap, knob codes and macro buffer, answering the same requests the
/// IOKit session sends. `failWhen` lets a test drop chosen requests to simulate HID timeouts.
final class FakeViaKeyboard: KeychronHIDTransport {
    static let layers = 8
    let productName = "Keychron Q12 HE"
    let vendorID = 0x3434
    let productID = 0x0BC0

    var keymap = [UInt8](repeating: 0, count: FakeViaKeyboard.layers * QMKKeycodeCodec.matrixRows * QMKKeycodeCodec.matrixCols * 2)
    var cw = [UInt16](repeating: 0x00A9, count: FakeViaKeyboard.layers)
    var ccw = [UInt16](repeating: 0x00AA, count: FakeViaKeyboard.layers)
    var macroBuffer = [UInt8](repeating: 0, count: 512)
    var failWhen: ([UInt8]) -> Bool = { _ in false }

    init() {
        for i in 0..<(keymap.count / 2) {
            let kc = UInt16(0x0004 + (i % 0x60)) // a KC_A.. pattern, never zero
            keymap[i * 2] = UInt8(kc >> 8)
            keymap[i * 2 + 1] = UInt8(kc & 0xFF)
        }
        for (i, b) in Array("hello".utf8).enumerated() { macroBuffer[i] = b }
    }

    func xfer(_ p: [UInt8]) -> [UInt8]? {
        if failWhen(p) { return nil }
        var rep = [UInt8](repeating: 0, count: 32)
        for (i, b) in p.prefix(32).enumerated() { rep[i] = b }
        let off = p.count >= 3 ? (Int(p[1]) << 8) | Int(p[2]) : 0
        let len = p.count >= 4 ? Int(p[3]) : 0
        switch p[0] {
        case 0x01: rep[1] = 0; rep[2] = 12
        case 0x11: rep[1] = UInt8(Self.layers)
        case 0x0C: rep[1] = 16
        case 0x0D: rep[1] = UInt8(macroBuffer.count >> 8); rep[2] = UInt8(macroBuffer.count & 0xFF)
        case 0x12: for i in 0..<len { rep[4 + i] = keymap[off + i] }
        case 0x13: for i in 0..<len { keymap[off + i] = p[4 + i] }
        case 0x0E: for i in 0..<len { rep[4 + i] = macroBuffer[off + i] }
        case 0x0F: for i in 0..<len { macroBuffer[off + i] = p[4 + i] }
        case 0x14:
            let v = p[3] == 1 ? cw[Int(p[1])] : ccw[Int(p[1])]
            rep[4] = UInt8(v >> 8); rep[5] = UInt8(v & 0xFF)
        case 0x15:
            let v = (UInt16(p[4]) << 8) | UInt16(p[5])
            if p[3] == 1 { cw[Int(p[1])] = v } else { ccw[Int(p[1])] = v }
        default: return nil
        }
        return rep
    }

    func close() {}
}

/// Snapshot reads must fail rather than zero-fill, and restores must be validated and rolled back on failure.
final class KeychronSnapshotTests: XCTestCase {
    private func read(_ kb: FakeViaKeyboard = FakeViaKeyboard()) -> KeychronFirmwareSnapshot? {
        KeychronHIDEngine.readSnapshot(from: kb)
    }

    private func sameFirmware(_ a: KeychronFirmwareSnapshot?, _ b: KeychronFirmwareSnapshot?) -> Bool {
        guard let a = a, let b = b else { return false }
        return a.layers == b.layers && a.encodersCW == b.encodersCW && a.encodersCCW == b.encodersCCW && a.macros == b.macros
    }

    func testReadsEveryLayerKnobAndMacro() throws {
        let snap = try XCTUnwrap(read())
        XCTAssertEqual(snap.layers.count, FakeViaKeyboard.layers)
        XCTAssertTrue(snap.layers.allSatisfy { $0.count == QMKKeycodeCodec.matrixRows && $0.allSatisfy { $0.count == QMKKeycodeCodec.matrixCols } })
        XCTAssertFalse(snap.layers.joined().joined().contains(0))
        XCTAssertEqual(snap.encodersCW[7], 0x00A9)
        XCTAssertEqual(snap.macros.first, "hello")
        XCTAssertNil(KeychronHIDEngine.restoreProblem(snap, device: snap))
    }

    func testRetriesATransientChunkFailureOnce() {
        let kb = FakeViaKeyboard()
        var failedOnce = false
        kb.failWhen = { p in
            if p[0] == 0x12 && p[2] == 56 && !failedOnce { failedOnce = true; return true }
            return false
        }
        let snap = read(kb)
        XCTAssertTrue(failedOnce)
        XCTAssertTrue(sameFirmware(snap, read()))
    }

    func testFailsInsteadOfZeroFillingAChunkThatKeepsFailing() {
        for cmd: UInt8 in [0x12, 0x14, 0x0E] {
            let kb = FakeViaKeyboard()
            kb.failWhen = { p in p[0] == cmd && (cmd == 0x14 ? p[1] == 3 : p[2] == 28) }
            XCTAssertNil(read(kb), "command 0x\(String(cmd, radix: 16))")
        }
    }

    func testRefusesJaggedForeignOrOversizedBackups() throws {
        let device = try XCTUnwrap(read())

        var jagged = device
        jagged.layers[2][4].removeFirst()
        XCTAssertTrue(KeychronHIDEngine.restoreProblem(jagged, device: device)?.contains("Layer 2, row 4") == true)

        var shortLayer = device
        shortLayer.layers[0].remove(at: 5)
        XCTAssertTrue(KeychronHIDEngine.restoreProblem(shortLayer, device: device)?.contains("rows") == true)

        var tooMany = device
        tooMany.layers.append(tooMany.layers[0])
        XCTAssertTrue(KeychronHIDEngine.restoreProblem(tooMany, device: device)?.contains("9 layers") == true)

        var foreign = device
        foreign.productID = 0x0A01
        XCTAssertTrue(KeychronHIDEngine.restoreProblem(foreign, device: device)?.contains("different keyboard") == true)

        var bigMacros = device
        bigMacros.macros[1] = String(repeating: "x", count: 600)
        XCTAssertTrue(KeychronHIDEngine.restoreProblem(bigMacros, device: device)?.contains("macro buffer") == true)

        var knobs = device
        knobs.encodersCCW.removeFirst()
        XCTAssertTrue(KeychronHIDEngine.restoreProblem(knobs, device: device)?.contains("knob") == true)

        var fewerLayers = device
        fewerLayers.layers.removeLast(4)
        fewerLayers.encodersCW.removeLast(4)
        fewerLayers.encodersCCW.removeLast(4)
        XCTAssertNil(KeychronHIDEngine.restoreProblem(fewerLayers, device: device))
    }

    func testRestoreWritesTheTarget() throws {
        let kb = FakeViaKeyboard()
        let current = try XCTUnwrap(read(kb))
        var target = current
        target.layers[1][2][3] = 0x0029
        target.encodersCW[0] = 0x00AE

        XCTAssertEqual(KeychronHIDEngine.restoreWithRollback(target: target, current: current, open: { kb }), .restored)
        XCTAssertTrue(sameFirmware(read(kb), target))
    }

    func testRestorePutsTheOldFirmwareBackWhenAWriteFailsMidStream() throws {
        let kb = FakeViaKeyboard()
        let current = try XCTUnwrap(read(kb))
        var target = current
        target.layers = target.layers.map { $0.map { $0.map { _ in UInt16(0x0001) } } }

        var matrixWrites = 0
        kb.failWhen = { p in
            guard p[0] == 0x13 else { return false }
            matrixWrites += 1
            return matrixWrites == 10 // the 10th keymap chunk times out once
        }
        let outcome = KeychronHIDEngine.restoreWithRollback(target: target, current: current, open: { kb })
        guard case .failedRolledBack(let step) = outcome else { return XCTFail("unexpected \(outcome)") }
        XCTAssertTrue(step.contains("keymap"))
        kb.failWhen = { _ in false }
        XCTAssertTrue(sameFirmware(read(kb), current))
    }

    func testRestoreSaysSoWhenTheRollbackFailsToo() throws {
        let kb = FakeViaKeyboard()
        kb.failWhen = { p in p[0] == 0x15 }
        let current = try XCTUnwrap(read())
        let outcome = KeychronHIDEngine.restoreWithRollback(target: current, current: current, open: { kb })
        guard case .failedRollbackFailed(let step) = outcome else { return XCTFail("unexpected \(outcome)") }
        XCTAssertTrue(step.contains("knob"))
        XCTAssertEqual(KeychronHIDEngine.restoreWithRollback(target: current, current: current, open: { nil }), .notConnected)
    }
}

/// Backups go to the shared config folder with a timestamp-first name and are listed newest first.
final class KeychronBackupListTests: IsolatedConfigTestCase {
    func testBackupsAreSavedInTheSharedFolderAndListedNewestFirst() throws {
        let legacy = TempFolder("keysight-legacy-backups")
        defer { legacy.cleanup() }
        let shared = configFolder.url.appendingPathComponent("keychron-backups", isDirectory: true)
        configFolder.write("keychron-backups/q12he_2020-03-01_10-00-00_manual.json", "{}")
        configFolder.write("keychron-backups/keychron_profile_2020-04-01_09-00-00.json", "{}")
        configFolder.write("keychron-backups/notes.json", "{}") // not a backup
        legacy.write("q12he_pre_restore_2019-12-31_23-59-59.json", "{}") // old naming
        legacy.write("q12he_auto_initial_2020-03-02_08-00-00.json", "{}")

        let engine = KeychronHIDEngine()
        XCTAssertEqual(engine.backupsDirectory.standardizedFileURL.path, shared.standardizedFileURL.path)
        let snap = try XCTUnwrap(KeychronHIDEngine.readSnapshot(from: FakeViaKeyboard()))
        let saved = try XCTUnwrap(engine.saveBackup(snap, label: "pre_write"))
        XCTAssertEqual(saved.deletingLastPathComponent().standardizedFileURL.path, shared.standardizedFileURL.path)
        XCTAssertNotNil(saved.lastPathComponent.range(of: #"^q12he_\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}_pre_write\.json$"#, options: .regularExpression))

        let names = KeychronHIDEngine.sortedBackups(in: [shared, legacy.url, shared]).map { $0.lastPathComponent }
        XCTAssertEqual(names, [
            saved.lastPathComponent,
            "keychron_profile_2020-04-01_09-00-00.json",
            "q12he_auto_initial_2020-03-02_08-00-00.json",
            "q12he_2020-03-01_10-00-00_manual.json",
            "q12he_pre_restore_2019-12-31_23-59-59.json",
        ])
    }

    func testSortKeyFallsBackToTheModificationTime() throws {
        XCTAssertEqual(KeychronHIDEngine.backupSortKey(fileName: "q12he_manual_2026-01-02_03-04-05.json", modified: .distantPast), "2026-01-02_03-04-05")
        var parts = DateComponents()
        parts.year = 2026; parts.month = 5; parts.day = 6; parts.hour = 7; parts.minute = 8; parts.second = 9
        let date = try XCTUnwrap(Calendar(identifier: .gregorian).date(from: parts))
        XCTAssertEqual(KeychronHIDEngine.backupSortKey(fileName: "q12he_copy.json", modified: date), "2026-05-06_07-08-09")
    }
}
