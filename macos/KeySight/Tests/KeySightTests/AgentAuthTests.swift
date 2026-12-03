import Foundation
import XCTest
@testable import KeySight

final class AgentAuthTests: IsolatedConfigTestCase {
    private let local = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"

    func testIsAuthorizedMatrix() {
        typealias S = KeySightAgentServer
        XCTAssertTrue(S.isAuthorized(isLoopback: true, bearerToken: local, envToken: "", remoteToken: "", localToken: local))
        XCTAssertTrue(S.isAuthorized(isLoopback: true, bearerToken: "remote-secret", envToken: "", remoteToken: "remote-secret", localToken: local))
        XCTAssertTrue(S.isAuthorized(isLoopback: false, bearerToken: "remote-secret", envToken: "", remoteToken: "remote-secret", localToken: ""))
        XCTAssertFalse(S.isAuthorized(isLoopback: false, bearerToken: local, envToken: "", remoteToken: "remote-secret", localToken: ""))
        XCTAssertFalse(S.isAuthorized(isLoopback: true, bearerToken: "", envToken: "", remoteToken: "remote-secret", localToken: local))
        XCTAssertFalse(S.isAuthorized(isLoopback: true, bearerToken: nil, envToken: "", remoteToken: "", localToken: local))
        XCTAssertFalse(S.isAuthorized(isLoopback: true, bearerToken: "wrong", envToken: "", remoteToken: "remote-secret", localToken: local))
        XCTAssertTrue(S.isAuthorized(isLoopback: true, bearerToken: "env-only", envToken: "env-only", remoteToken: "remote-secret", localToken: local))
        XCTAssertFalse(S.isAuthorized(isLoopback: true, bearerToken: local, envToken: "env-only", remoteToken: "remote-secret", localToken: local))
        XCTAssertFalse(S.isAuthorized(isLoopback: true, bearerToken: "", envToken: "", remoteToken: "", localToken: ""))
        XCTAssertTrue(S.isAuthorized(isLoopback: true, bearerToken: "  \(local) ", envToken: "", remoteToken: "", localToken: local))
    }

    func testConstantTimeEquals() {
        XCTAssertTrue(KeySightAgentServer.constantTimeEquals("abc", "abc"))
        XCTAssertFalse(KeySightAgentServer.constantTimeEquals("abc", "abd"))
        XCTAssertFalse(KeySightAgentServer.constantTimeEquals("abc", "abcd"))
        XCTAssertFalse(KeySightAgentServer.constantTimeEquals("", ""))
    }

    func testAllowedLocalHost() {
        typealias S = KeySightAgentServer
        for ok in ["127.0.0.1:18430", "localhost:18430", "LocalHost:18430", "[::1]:18430"] {
            XCTAssertTrue(S.isAllowedLocalHost(ok, port: 18430), ok)
        }
        for bad in ["127.0.0.1", "127.0.0.1:1", "rebind.attacker.example:18430", "127.0.0.1:18430.attacker.example", ""] {
            XCTAssertFalse(S.isAllowedLocalHost(bad, port: 18430), bad)
        }
        XCTAssertFalse(S.isAllowedLocalHost(nil, port: 18430))
    }

    func testJSONContentType() {
        XCTAssertTrue(KeySightAgentServer.isJSONContentType("application/json"))
        XCTAssertTrue(KeySightAgentServer.isJSONContentType("Application/JSON; charset=utf-8"))
        XCTAssertFalse(KeySightAgentServer.isJSONContentType("text/plain"))
        XCTAssertFalse(KeySightAgentServer.isJSONContentType(nil))
    }

    func testAuthorizeRequestUsesLocalTokenOnLoopbackOnly() {
        let tok = KeySightSharedConfig.loadOrCreateLocalToken()
        XCTAssertTrue(KeySightAgentServer.authorizeRequest(remoteIP: "127.0.0.1", bearerToken: tok))
        XCTAssertTrue(KeySightAgentServer.authorizeRequest(remoteIP: "::1", bearerToken: tok))
        XCTAssertFalse(KeySightAgentServer.authorizeRequest(remoteIP: "192.0.2.10", bearerToken: tok))
        XCTAssertFalse(KeySightAgentServer.authorizeRequest(remoteIP: "127.0.0.1", bearerToken: "wrong"))
        XCTAssertFalse(KeySightAgentServer.authorizeRequest(remoteIP: "127.0.0.1", bearerToken: nil))
    }

    func testAuthorizeRequestAcceptsConfiguredRemoteToken() {
        var cfg = KeySightSharedConfig.loadConfig()
        cfg["agent_remote_token"] = "remote-secret-for-tests"
        KeySightSharedConfig.saveConfig(cfg)
        XCTAssertTrue(KeySightAgentServer.authorizeRequest(remoteIP: "192.0.2.10", bearerToken: "remote-secret-for-tests"))
    }

    func testEnvTokenShadowsLocalToken() {
        let tok = KeySightSharedConfig.loadOrCreateLocalToken()
        setenv("KEYSIGHT_MCP_TOKEN", "unit-test-bearer-42", 1)
        XCTAssertTrue(KeySightAgentServer.authorizeRequest(remoteIP: "127.0.0.1", bearerToken: "unit-test-bearer-42"))
        XCTAssertFalse(KeySightAgentServer.authorizeRequest(remoteIP: "127.0.0.1", bearerToken: tok))
    }
}

final class SharedConfigTests: IsolatedConfigTestCase {
    func testConfigDirFollowsEnvironment() {
        XCTAssertEqual(KeySightSharedConfig.configDir.standardizedFileURL.path, configFolder.url.standardizedFileURL.path)
    }

    func testDefaultsWhenMissing() {
        let cfg = KeySightSharedConfig.loadConfig()
        XCTAssertTrue(KeySightSharedConfig.isMcpEnabled(cfg: cfg))
        XCTAssertFalse(KeySightSharedConfig.isHardwareFlashAllowed(cfg: cfg))
        XCTAssertFalse(KeySightSharedConfig.isRemoteAllowed(cfg: cfg))
        XCTAssertEqual(KeySightSharedConfig.resolvePort(cfg: cfg), KeySightSharedConfig.defaultPort)
    }

    func testSaveRoundTripKeepsUnknownKeys() {
        var cfg = KeySightSharedConfig.loadConfig()
        cfg["theme"] = "midnight"
        cfg["some_future_key"] = 7
        KeySightSharedConfig.saveConfig(cfg)
        let again = KeySightSharedConfig.loadConfig()
        XCTAssertEqual(again["theme"] as? String, "midnight")
        XCTAssertEqual(again["some_future_key"] as? Int, 7)
    }

    func testUnparseableConfigFailsClosedAndIsNeverOverwritten() {
        // A hand-edited config.json with a syntax error (trailing comma) that also turns the API off.
        let broken = "{\n  \"agent_mcp_enabled\": false,\n  \"agent_allow_hardware_flash\": true,\n  \"theme\": \"mine\",\n}\n"
        configFolder.write("config.json", broken)
        let cfg = KeySightSharedConfig.loadConfig()
        XCTAssertFalse(KeySightSharedConfig.isMcpEnabled(cfg: cfg))
        XCTAssertFalse(KeySightSharedConfig.isHardwareFlashAllowed(cfg: cfg))
        XCTAssertFalse(KeySightSharedConfig.isRemoteAllowed(cfg: cfg))
        XCTAssertNotNil(KeySightSharedConfig.configError(cfg))
        XCTAssertEqual(KeySightAgentServer.agentDisabledPayload(cfg: cfg)["reason"] as? String, "config_unreadable")
        XCTAssertFalse(KeySightSharedConfig.saveConfig(cfg))
        XCTAssertEqual(configFolder.read("config.json"), broken)

        configFolder.write("config.json", "[1, 2]")
        XCTAssertFalse(KeySightSharedConfig.isMcpEnabled(cfg: KeySightSharedConfig.loadConfig()))
    }

    func testFixedConfigIsUsedAgainAndErrorKeyIsNeverWritten() {
        configFolder.write("config.json", "{ not json")
        XCTAssertFalse(KeySightSharedConfig.isMcpEnabled(cfg: KeySightSharedConfig.loadConfig()))
        configFolder.write("config.json", "{\"theme\": \"mine\", \"config_error\": \"planted\"}")
        let cfg = KeySightSharedConfig.loadConfig()
        XCTAssertTrue(KeySightSharedConfig.isMcpEnabled(cfg: cfg))
        XCTAssertNil(KeySightSharedConfig.configError(cfg))
        XCTAssertTrue(KeySightSharedConfig.saveConfig(cfg))
        XCTAssertFalse(configFolder.read("config.json")?.contains("config_error") ?? true)
    }

    func testLocalTokenIsCreatedOnceOwnerOnlyAndStable() throws {
        let tok = KeySightSharedConfig.loadOrCreateLocalToken()
        XCTAssertEqual(tok.count, 64)
        XCTAssertTrue(KeySightSharedConfig.isWellFormedLocalToken(tok))
        let attrs = try FileManager.default.attributesOfItem(atPath: KeySightSharedConfig.localTokenURL.path)
        XCTAssertEqual((attrs[.posixPermissions] as? NSNumber)?.intValue, 0o600)
        XCTAssertEqual(KeySightSharedConfig.loadOrCreateLocalToken(), tok)
    }

    func testCorruptTokenIsReplaced() {
        configFolder.write("agent_token", "short")
        let tok = KeySightSharedConfig.loadOrCreateLocalToken()
        XCTAssertTrue(KeySightSharedConfig.isWellFormedLocalToken(tok))
    }

    func testRedactConfig() {
        var cfg = KeySightSharedConfig.loadConfig()
        cfg["agent_remote_token"] = "test-secret-token-value"
        let red = KeySightSharedConfig.redactConfig(cfg)
        XCTAssertEqual(red["agent_remote_token"] as? String, "***REDACTED***")
    }

    func testAgentKeysAreNeverAgentWritable() {
        for key in KeySightSharedConfig.defaultConfig().keys where key.hasPrefix("agent_") {
            XCTAssertFalse(KeySightSharedConfig.isAgentWritableConfigKey(key), key)
        }
        XCTAssertTrue(KeySightSharedConfig.isAgentWritableConfigKey("theme"))
        XCTAssertFalse(KeySightSharedConfig.isAgentWritableConfigKey("AGENT_ALLOW_HARDWARE_FLASH"))
        XCTAssertFalse(KeySightSharedConfig.isAgentWritableConfigKey("not_a_real_key"))
    }
}
