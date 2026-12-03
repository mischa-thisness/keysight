using System.IO;
using System.Text.Json.Nodes;

namespace KeySightWin.Services;

/// <summary>
/// The shared KeySight spec (repository spec/*.json), embedded in the assembly at build time
/// (see KeySightWin.csproj). It is the single source for the MCP tools, resources and prompts, the server
/// version and protocol versions, and every config.json key with its default; mcp/keysight_mcp.py and
/// KeySight.app read the same files, and tests/conformance checks all three servers against them.
/// </summary>
public static class KeySightSpec
{
    private const string ResourcePrefix = "KeySight.spec.";

    private static JsonObject Load(string file)
    {
        using var stream = typeof(KeySightSpec).Assembly.GetManifestResourceStream(ResourcePrefix + file)
            ?? throw new InvalidOperationException($"Embedded spec file {file} is missing from the build.");
        return JsonNode.Parse(stream)?.AsObject()
            ?? throw new InvalidDataException($"Embedded spec file {file} is not a JSON object.");
    }

    private static readonly Lazy<JsonObject> Server = new(() => Load("server.json"));
    private static readonly Lazy<JsonArray> Tools = new(() => Load("mcp-tools.json")["tools"]!.AsArray());
    private static readonly Lazy<JsonArray> Resources = new(() => Load("resources.json")["resources"]!.AsArray());
    private static readonly Lazy<JsonArray> Prompts = new(() => Load("prompts.json")["prompts"]!.AsArray());
    private static readonly Lazy<JsonObject> ConfigProperties = new(() => Load("config.schema.json")["properties"]!.AsObject());

    private static readonly Lazy<HashSet<string>> Protocols = new(() =>
        new HashSet<string>(Server.Value["protocolVersions"]!.AsArray().Select(n => n!.GetValue<string>()), StringComparer.Ordinal));

    private static readonly Lazy<HashSet<string>> WritableKeys = new(() =>
        new HashSet<string>(
            ConfigProperties.Value
                .Where(kv => !(kv.Value?["readOnly"]?.GetValue<bool>() ?? false))
                .Select(kv => kv.Key),
            StringComparer.OrdinalIgnoreCase));

    public static string ServerName => Server.Value["name"]!.GetValue<string>();
    public static string ServerTitle => Server.Value["title"]!.GetValue<string>();
    public static string ServerVersion => Server.Value["version"]!.GetValue<string>();
    public static string Instructions => Server.Value["instructions"]!.GetValue<string>();
    public static string FallbackProtocolVersion => Server.Value["fallbackProtocolVersion"]!.GetValue<string>();
    public static IReadOnlySet<string> ProtocolVersions => Protocols.Value;

    /// <summary>tools/list entries (a fresh copy per call: responses may be modified or reparented).</summary>
    public static JsonArray ToolsList() => (JsonArray)Tools.Value.DeepClone();
    public static JsonArray ResourcesList() => (JsonArray)Resources.Value.DeepClone();
    public static JsonArray PromptsList() => (JsonArray)Prompts.Value.DeepClone();

    /// <summary>Every config.json key with its default value from spec/config.schema.json.</summary>
    public static JsonObject DefaultConfig()
    {
        var cfg = new JsonObject();
        foreach (var kv in ConfigProperties.Value)
            cfg[kv.Key] = kv.Value?["default"]?.DeepClone();
        return cfg;
    }

    /// <summary>The schema of one config.json key (type, enum, minimum, maximum, default), or null for an unknown key.</summary>
    public static JsonObject? ConfigProperty(string key) => ConfigProperties.Value[key] as JsonObject;

    /// <summary>Config keys keysight_config(action="set") may change: every key not marked readOnly (the agent_* guardrails).</summary>
    public static IReadOnlySet<string> AgentWritableConfigKeys => WritableKeys.Value;
}
