import Foundation

/// The shared KeySight spec (repository spec/*.json), compiled in through KeySightSpec.generated.swift
/// (regenerate with `python3 spec/generate.py`). It is the single source for the MCP tools, resources and
/// prompts, the server version and protocol versions, and every config.json key with its default;
/// mcp/keysight_mcp.py and KeySightWin read the same files, and tests/conformance checks all three servers.
public enum KeySightSpec {
    private static func parseObject(_ text: String, _ file: String) -> [String: Any] {
        guard let data = text.data(using: .utf8),
              let obj = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else {
            fatalError("spec/\(file) compiled into KeySightSpec.generated.swift is not a JSON object; run python3 spec/generate.py")
        }
        return obj
    }

    static let server: [String: Any] = parseObject(KeySightSpecJSON.server, "server.json")
    static let tools: [[String: Any]] = (parseObject(KeySightSpecJSON.tools, "mcp-tools.json")["tools"] as? [[String: Any]]) ?? []
    static let resources: [[String: Any]] = (parseObject(KeySightSpecJSON.resources, "resources.json")["resources"] as? [[String: Any]]) ?? []
    static let prompts: [[String: Any]] = (parseObject(KeySightSpecJSON.prompts, "prompts.json")["prompts"] as? [[String: Any]]) ?? []
    static let configProperties: [String: [String: Any]] =
        (parseObject(KeySightSpecJSON.configSchema, "config.schema.json")["properties"] as? [String: [String: Any]]) ?? [:]

    public static var serverName: String { server["name"] as? String ?? "keysight" }
    public static var serverTitle: String { server["title"] as? String ?? "KeySight" }
    public static var serverVersion: String { server["version"] as? String ?? "0.0.0" }
    public static var instructions: String { server["instructions"] as? String ?? "" }
    public static var fallbackProtocolVersion: String { server["fallbackProtocolVersion"] as? String ?? "2025-11-25" }
    public static let protocolVersions: Set<String> = Set((server["protocolVersions"] as? [String]) ?? [])

    /// Every config.json key with its default value from spec/config.schema.json.
    public static func defaultConfig() -> [String: Any] {
        var cfg: [String: Any] = [:]
        for (key, prop) in configProperties {
            if let value = prop["default"] { cfg[key] = value }
        }
        return cfg
    }

    /// Config keys keysight_config(action: "set") may change: every key not marked readOnly (the agent_* guardrails).
    public static let agentWritableConfigKeys: Set<String> =
        Set(configProperties.filter { !(($0.value["readOnly"] as? Bool) ?? false) }.map { $0.key })
}
