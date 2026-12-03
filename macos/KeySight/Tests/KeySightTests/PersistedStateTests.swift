import Foundation
import XCTest
@testable import KeySight

/// state.json decoding across layouts, with stores pointed at temp folders only.
final class PersistedStateTests: XCTestCase {
    private var folder: TempFolder!

    override func setUp() {
        super.setUp()
        folder = TempFolder("keysight-state")
    }

    override func tearDown() {
        folder.cleanup()
        super.tearDown()
    }

    /// A state.json from before `schemaVersion` existed: missing fields, an unknown field, partial cards.
    private let olderFixture = """
    {
      "pinnedIDs": ["sys.lock_screen", "custom.one"],
      "masteredIDs": ["agy.toggle_side_panel"],
      "overrides": { "sm.switch_workspace": ["⌥", "1"] },
      "cards": { "sys.lock_screen": { "repetitions": 3, "easeFactor": 2.2, "totalCorrect": 7 } },
      "settings": { "hudOpacity": 0.8, "someFutureSetting": true },
      "fieldFromAnotherRelease": 42
    }
    """

    func testOlderLayoutDecodesAsVersionOne() throws {
        let st = try PersistenceStore.decodeState(Data(olderFixture.utf8))
        XCTAssertEqual(st.schemaVersion, 1)
        XCTAssertEqual(st.pinnedIDs, ["sys.lock_screen", "custom.one"])
        XCTAssertEqual(st.masteredIDs, ["agy.toggle_side_panel"])
        XCTAssertEqual(st.overrides["sm.switch_workspace"], ["⌥", "1"])
        XCTAssertEqual(st.cards["sys.lock_screen"]?.repetitions, 3)
        XCTAssertEqual(st.cards["sys.lock_screen"]?.totalCorrect, 7)
        XCTAssertEqual(st.settings.hudOpacity, 0.8, accuracy: 1e-9)
        XCTAssertEqual(st.settings.autoMasterAfterUses, KeySightSettings().autoMasterAfterUses)
        XCTAssertEqual(st.dailyStreakDays, 1)
    }

    func testDailyStreakAdvancesOnActivityOncePerDay() {
        var cal = Calendar(identifier: .gregorian)
        cal.timeZone = TimeZone(identifier: "UTC")!
        func day(_ d: Int, _ h: Int) -> Date {
            cal.date(from: DateComponents(year: 2026, month: 3, day: d, hour: h))!
        }
        var st = PersistedState()
        st.dailyStreakDays = 4
        st.lastActiveDay = "2026-03-09"
        XCTAssertTrue(st.recordActivityDay(now: day(10, 0), calendar: cal))
        XCTAssertEqual(st.dailyStreakDays, 5)
        XCTAssertEqual(st.lastActiveDay, "2026-03-10")
        XCTAssertFalse(st.recordActivityDay(now: day(10, 23), calendar: cal))
        XCTAssertEqual(st.dailyStreakDays, 5)
        st.recordActivityDay(now: day(12, 9), calendar: cal)
        XCTAssertEqual(st.dailyStreakDays, 1)
    }

    func testLoadDoesNotCountAsAnActiveDay() throws {
        folder.write("state.json", #"{ "dailyStreakDays": 6, "lastActiveDay": "2001-01-01" }"#)
        let st = PersistenceStore(dataDirectory: folder.url).load()
        XCTAssertEqual(st.dailyStreakDays, 6)
        XCTAssertEqual(st.lastActiveDay, "2001-01-01")
    }

    func testEmptyObjectDecodesToDefaults() throws {
        let st = try PersistenceStore.decodeState(Data("{}".utf8))
        XCTAssertEqual(st.pinnedIDs, PersistedState().pinnedIDs)
        XCTAssertTrue(st.cards.isEmpty)
    }

    func testNonObjectThrows() {
        for bad in ["null", "[1,2]", "{ truncated"] {
            XCTAssertThrowsError(try PersistenceStore.decodeState(Data(bad.utf8)), bad)
        }
    }

    func testMigrateStampsCurrentVersion() {
        var st = PersistedState()
        st.schemaVersion = 0
        PersistenceStore.migrate(&st)
        XCTAssertEqual(st.schemaVersion, PersistedState.currentSchemaVersion)
    }

    func testStoreLoadsOlderFileAndRoundTrips() throws {
        folder.write("state.json", olderFixture)
        let store = PersistenceStore(dataDirectory: folder.url)
        let (st, notice) = store.loadWithNotice()
        XCTAssertNil(notice)
        XCTAssertEqual(st.masteredIDs.count, 1)
        var changed = st
        changed.masteredIDs.append("new.mastered")
        store.save(changed)
        let again = PersistenceStore(dataDirectory: folder.url).load()
        XCTAssertEqual(again.masteredIDs.count, 2)
        XCTAssertEqual(again.schemaVersion, PersistedState.currentSchemaVersion)
    }

    func testUnreadableFileIsKeptAsideAndNeverOverwritten() throws {
        let bad = "{ \"pinnedIDs\": [\"keep.me\"], \"cards\": { truncated"
        folder.write("state.json", bad)
        let store = PersistenceStore(dataDirectory: folder.url)
        let (fresh, notice) = store.loadWithNotice()
        store.save(fresh)
        XCTAssertNotNil(notice)
        let kept = try FileManager.default.contentsOfDirectory(atPath: folder.url.path)
            .filter { $0.hasPrefix("state.corrupt-") && $0.hasSuffix(".json") }
        XCTAssertEqual(kept.count, 1)
        XCTAssertEqual(folder.read(kept[0]), bad)
    }

    func testNewerLayoutIsCopiedFirst() throws {
        folder.write("state.json", "{ \"schemaVersion\": 99, \"masteredIDs\": [\"a.b\"] }")
        let store = PersistenceStore(dataDirectory: folder.url)
        let (st, notice) = store.loadWithNotice()
        XCTAssertEqual(st.masteredIDs, ["a.b"])
        XCTAssertNotNil(notice)
        let copies = try FileManager.default.contentsOfDirectory(atPath: folder.url.path).filter { $0.hasPrefix("state.from-v99-") }
        XCTAssertEqual(copies.count, 1)
    }

    // MARK: Usage retention

    func testUsageRetentionClearsStalePassiveDataAndKeepsDrillProgress() {
        let now = Date(timeIntervalSince1970: 1_780_000_000)
        let day: TimeInterval = 86_400
        var state = PersistedState()
        state.masteredIDs = ["old.use"]
        var oldUse = SM2CardState(); oldUse.realWorldUses = 9; oldUse.lastUsedDate = now - 91 * day; oldUse.totalCorrect = 4
        var recent = SM2CardState(); recent.realWorldUses = 3; recent.lastUsedDate = now - 10 * day
        var oldMiss = SM2CardState(); oldMiss.mouseMisses = 2; oldMiss.lastMissDate = now - 120 * day; oldMiss.totalWrong = 1
        var legacyMiss = SM2CardState(); legacyMiss.mouseMisses = 5
        var hashed = SM2CardState(); hashed.mouseMisses = 1; hashed.lastMissDate = now - day
        state.cards = [
            "old.use": oldUse, "recent.use": recent, "old.miss": oldMiss, "legacy.miss": legacyMiss,
            "missed.com.example.app.save as...": legacyMiss,
            PersistenceStore.missedCardID(appID: "com.example.app", title: "Export"): hashed
        ]

        XCTAssertEqual(PersistenceStore.applyUsageRetention(&state, now: now), 4)
        XCTAssertEqual(state.cards["old.use"]?.realWorldUses, 0)
        XCTAssertNil(state.cards["old.use"]?.lastUsedDate)
        XCTAssertEqual(state.cards["old.use"]?.totalCorrect, 4)
        XCTAssertEqual(state.masteredIDs, ["old.use"])
        XCTAssertEqual(state.cards["recent.use"]?.realWorldUses, 3)
        XCTAssertEqual(state.cards["old.miss"]?.mouseMisses, 0)
        XCTAssertEqual(state.cards["legacy.miss"]?.lastMissDate, now)
        XCTAssertNil(state.cards["missed.com.example.app.save as..."])
        XCTAssertNotNil(state.cards[PersistenceStore.missedCardID(appID: "com.example.app", title: "Export")])
        XCTAssertEqual(PersistenceStore.applyUsageRetention(&state, now: now), 0)
    }

    func testMissedCardIDsCarryNoClickedTitle() {
        let id = PersistenceStore.missedCardID(appID: "com.example.app", title: "Open Secret Project")
        XCTAssertTrue(id.hasPrefix("missed.com.example.app.sha256-"))
        XCTAssertFalse(id.lowercased().contains("secret"))
        XCTAssertTrue(PersistenceStore.isHashedMissedID(id))
        XCTAssertEqual(id, PersistenceStore.missedCardID(appID: "com.example.app", title: "open secret project"))
        XCTAssertFalse(PersistenceStore.isHashedMissedID("missed.com.example.app.open secret project"))
    }
}
