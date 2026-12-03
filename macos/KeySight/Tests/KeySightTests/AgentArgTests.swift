import Foundation
import XCTest
@testable import KeySight

/// Tool argument parsing must never trap on hostile JSON numbers.
final class AgentArgTests: XCTestCase {
    private func args(_ json: String) -> [String: Any] {
        (try? JSONSerialization.jsonObject(with: Data(json.utf8))) as? [String: Any] ?? [:]
    }

    func testIntArgRejectsOutOfRangeNumbers() {
        typealias S = KeySightAgentServer
        XCTAssertNil(S.intArg(args(#"{"limit": 1e300}"#), "limit"))
        XCTAssertNil(S.intArg(args(#"{"limit": -1e300}"#), "limit"))
        XCTAssertNil(S.intArg(args(#"{"limit": 1e16}"#), "limit"))
        XCTAssertNil(S.intArg(args(#"{"limit": true}"#), "limit"))
        XCTAssertNil(S.intArg(args(#"{"limit": "ten"}"#), "limit"))
        XCTAssertNil(S.intArg(args(#"{}"#), "limit"))
    }

    func testIntArgAcceptsOrdinaryValues() {
        typealias S = KeySightAgentServer
        XCTAssertEqual(S.intArg(args(#"{"limit": 10}"#), "limit"), 10)
        XCTAssertEqual(S.intArg(args(#"{"limit": 2.6}"#), "limit"), 3)
        XCTAssertEqual(S.intArg(args(#"{"limit": -4}"#), "limit"), -4)
        XCTAssertEqual(S.intArg(args(#"{"limit": " 7 "}"#), "limit"), 7)
    }

    func testQueryPlusDecodesToSpaceLikePython() {
        let q = KeySightAgentServer.parseQuery("q=command+palette&limit=10&Keys=ctrl%2Bshift%2Bp&x=a%20b")
        XCTAssertEqual(q["q"], "command palette")
        XCTAssertEqual(q["limit"], "10")
        XCTAssertEqual(q["keys"], "ctrl+shift+p")
        XCTAssertEqual(q["x"], "a b")
    }
}
