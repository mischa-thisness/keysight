import XCTest
@testable import KeySight

/// keysight:// commands: unknown hosts are ignored and broadcasts may only show or hide the HUD.
@MainActor
final class URLCommandPolicyTests: XCTestCase {
    typealias C = KeySightController

    func testUnknownHostsAreIgnoredFromEverySource() {
        for source in [C.URLCommandSource.cli, .urlScheme, .broadcast] {
            XCTAssertFalse(C.isURLCommandAllowed(host: "", source: source))
            XCTAssertFalse(C.isURLCommandAllowed(host: "evil", source: source))
        }
    }

    func testBroadcastsCanOnlyShowOrHideTheHUD() {
        XCTAssertTrue(C.isURLCommandAllowed(host: "toggle", source: .broadcast))
        XCTAssertTrue(C.isURLCommandAllowed(host: "status", source: .broadcast))
        for host in ["search", "train", "refresh", "keychron", "audit", "settings"] {
            XCTAssertFalse(C.isURLCommandAllowed(host: host, source: .broadcast), host)
            XCTAssertTrue(C.isURLCommandAllowed(host: host, source: .cli), host)
        }
    }

    func testLinksMustConfirmWindowOpeningCommands() {
        for host in ["train", "keychron", "settings", "refresh"] {
            XCTAssertTrue(C.linkConfirmHosts.contains(host), host)
        }
        XCTAssertFalse(C.linkConfirmHosts.contains("toggle"))
    }

    func testCommandSocketAddressRejectsOverlongPaths() {
        XCTAssertNotNil(KeySightCommandSocket.makeAddress("/tmp/ks.sock"))
        XCTAssertNil(KeySightCommandSocket.makeAddress("/" + String(repeating: "a", count: 200)))
        XCTAssertNil(KeySightCommandSocket.makeAddress(""))
    }
}
