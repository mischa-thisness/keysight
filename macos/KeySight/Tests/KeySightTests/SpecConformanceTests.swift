import Foundation
import XCTest
@testable import KeySight

/// KeySight.app against the shared spec/*.json (the files mcp/keysight_mcp.py and KeySightWin use too).
/// The compiled-in copy (KeySightSpec.generated.swift) must match the repository files; the full JSON-RPC
/// corpus in tests/conformance runs against the live app in CI.
final class SpecConformanceTests: XCTestCase {
    private func specFile(_ name: String) throws -> [String: Any] {
        let url = try XCTUnwrap(RepoFiles.find("spec/\(name)"), "spec/\(name) not found")
        let obj = try JSONSerialization.jsonObject(with: Data(contentsOf: url))
        return try XCTUnwrap(obj as? [String: Any])
    }

    private func assertJSONEqual(_ expected: Any?, _ actual: Any?, _ what: String, file: StaticString = #filePath, line: UInt = #line) {
        let lhs = expected.map { NSArray(array: [$0]) }
        let rhs = actual.map { NSArray(array: [$0]) }
        XCTAssertEqual(lhs, rhs, "\(what) differs from spec", file: file, line: line)
    }

    private var configProperties: [String: [String: Any]] {
        get throws { try XCTUnwrap(specFile("config.schema.json")["properties"] as? [String: [String: Any]]) }
    }

    func testCompiledSpecMatchesRepositoryFiles() throws {
        assertJSONEqual(try specFile("mcp-tools.json")["tools"], KeySightAgentServer.toolsSpec, "tools/list")
        assertJSONEqual(try specFile("resources.json")["resources"], KeySightAgentServer.resourcesSpec, "resources/list")
        assertJSONEqual(try specFile("prompts.json")["prompts"], KeySightAgentServer.promptsSpec, "prompts/list")
        let server = try specFile("server.json")
        XCTAssertEqual(server["version"] as? String, KeySightAgentServer.serverVersion)
        XCTAssertEqual(Set((server["protocolVersions"] as? [String]) ?? []), KeySightAgentServer.supportedProtocols)
        XCTAssertTrue(KeySightAgentServer.supportedProtocols.contains(KeySightSpec.fallbackProtocolVersion))
    }

    func testDefaultConfigHasEverySpecKeyWithItsDefault() throws {
        var expected: [String: Any] = [:]
        for (key, prop) in try configProperties { expected[key] = prop["default"] }
        assertJSONEqual(expected, KeySightSharedConfig.defaultConfig(), "defaultConfig()")
        XCTAssertEqual(KeySightSharedConfig.defaultConfig()["agent_mcp_port"] as? Int, Int(KeySightSharedConfig.defaultPort))
        XCTAssertEqual(KeySightSharedConfig.defaultConfig()["default_scope"] as? String, HUDScope.activePlus.configName)
    }

    func testExampleConfigListsEveryDefault() throws {
        let url = try XCTUnwrap(RepoFiles.find("config/config.example.json"))
        let example = try JSONSerialization.jsonObject(with: Data(contentsOf: url))
        assertJSONEqual(KeySightSharedConfig.defaultConfig(), example, "config/config.example.json")
    }

    func testWritableKeysAreExactlyTheNonReadOnlySpecKeys() throws {
        for (key, prop) in try configProperties {
            let readOnly = (prop["readOnly"] as? Bool) ?? false
            XCTAssertEqual(key.hasPrefix("agent_") || key == "keystroke_echo_only_known_shortcuts", readOnly, key)
            XCTAssertEqual(!readOnly, KeySightSharedConfig.isAgentWritableConfigKey(key), key)
        }
        XCTAssertFalse(KeySightSharedConfig.isAgentWritableConfigKey("not_a_real_key"))
    }

    func testScopeConfigNamesMatchTheSchemaEnum() throws {
        let names = try XCTUnwrap(try configProperties["default_scope"]?["enum"] as? [String])
        XCTAssertEqual(Set(names), Set(HUDScope.allCases.map(\.configName)))
        for scope in HUDScope.allCases {
            XCTAssertEqual(HUDScope(configName: scope.configName), scope)
            XCTAssertEqual(HUDScope(configName: scope.rawValue), scope, "older settings stored the UI label")
            XCTAssertEqual(HUDScope(configName: scope.configName.lowercased()), scope)
        }
        XCTAssertNil(HUDScope(configName: "NoSuchScope"))
    }
}
