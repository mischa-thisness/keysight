using System.IO;
using System.Text.Json.Nodes;
using KeySightWin.Services;
using Xunit;

namespace KeySightWin.Tests;

/// <summary>
/// KeySightWin against the shared spec/*.json (the files mcp/keysight_mcp.py and KeySight.app use too).
/// The full JSON-RPC corpus in tests/conformance runs against the published exe in CI.
/// </summary>
public class SpecConformanceTests
{
    private static JsonObject SpecFile(string name) =>
        JsonNode.Parse(File.ReadAllText(RepoFiles.Find(Path.Combine("spec", name))))!.AsObject();

    private static JsonObject ConfigProperties => SpecFile("config.schema.json")["properties"]!.AsObject();

    private static void AssertJsonEqual(JsonNode? expected, JsonNode? actual, string what) =>
        Assert.True(JsonNode.DeepEquals(expected, actual), $"{what} differs from spec:\nexpected {expected?.ToJsonString()}\nactual   {actual?.ToJsonString()}");

    [Fact]
    public void EmbeddedSpecMatchesRepositoryFiles()
    {
        AssertJsonEqual(SpecFile("mcp-tools.json")["tools"], KeySightAgentServer.BuildToolsList(), "tools/list");
        AssertJsonEqual(SpecFile("resources.json")["resources"], KeySightAgentServer.BuildResourcesList(), "resources/list");
        AssertJsonEqual(SpecFile("prompts.json")["prompts"], KeySightAgentServer.BuildPromptsList(), "prompts/list");
        var server = SpecFile("server.json");
        Assert.Equal(server["version"]!.GetValue<string>(), KeySightAgentServer.ServerVersion);
        Assert.Equal(
            server["protocolVersions"]!.AsArray().Select(n => n!.GetValue<string>()).OrderBy(x => x, StringComparer.Ordinal),
            KeySightSpec.ProtocolVersions.OrderBy(x => x, StringComparer.Ordinal));
    }

    [Fact]
    public void DefaultConfigHasEverySpecKeyWithItsDefault()
    {
        var expected = new JsonObject();
        foreach (var kv in ConfigProperties) expected[kv.Key] = kv.Value!["default"]!.DeepClone();
        AssertJsonEqual(expected, KeySightSharedConfig.DefaultConfig(), "DefaultConfig()");
        Assert.Equal(KeySightSharedConfig.DefaultPort, KeySightSharedConfig.DefaultConfig()["agent_mcp_port"]!.GetValue<int>());
    }

    [Fact]
    public void ExampleConfigListsEveryDefault()
    {
        var example = JsonNode.Parse(File.ReadAllText(RepoFiles.Find(Path.Combine("config", "config.example.json"))));
        AssertJsonEqual(KeySightSharedConfig.DefaultConfig(), example, "config/config.example.json");
    }

    /// <summary>Non-agent_ keys that are still user-only because an agent could use them to weaken privacy.</summary>
    private static readonly HashSet<string> UserOnlyPrivacyKeys = new(StringComparer.Ordinal) { "keystroke_echo_only_known_shortcuts" };

    [Fact]
    public void WritableKeysAreExactlyTheNonReadOnlySpecKeys()
    {
        foreach (var kv in ConfigProperties)
        {
            bool readOnly = kv.Value!["readOnly"]?.GetValue<bool>() ?? false;
            Assert.Equal(kv.Key.StartsWith("agent_", StringComparison.Ordinal) || UserOnlyPrivacyKeys.Contains(kv.Key), readOnly);
            Assert.Equal(!readOnly, KeySightSharedConfig.IsAgentWritableConfigKey(kv.Key));
        }
        Assert.False(KeySightSharedConfig.IsAgentWritableConfigKey("not_a_real_key"));
    }

    [Fact]
    public async Task InitializeUsesSpecServerInfoAndFallback()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        var server = SpecFile("server.json");
        var req = JsonNode.Parse("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"1999-01-01\"}}")!.AsObject();
        var resp = await srv.ProcessJsonRpcAsync(req);
        Assert.Equal(server["fallbackProtocolVersion"]!.GetValue<string>(), resp!["result"]!["protocolVersion"]!.GetValue<string>());
        Assert.Equal(server["name"]!.GetValue<string>(), resp["result"]!["serverInfo"]!["name"]!.GetValue<string>());
        Assert.Equal(server["instructions"]!.GetValue<string>(), resp["result"]!["instructions"]!.GetValue<string>());
    }

    [Fact]
    public async Task ConfigSetAcceptsEveryWritableKeyAndRejectsEveryReadOnlyKey()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        var values = new JsonObject();
        foreach (var kv in ConfigProperties) values[kv.Key] = kv.Value!["default"]!.DeepClone();
        var req = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 7,
            ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = "keysight_config", ["arguments"] = new JsonObject { ["action"] = "set", ["values"] = values } }
        };
        var result = (await srv.ProcessJsonRpcAsync(req))!["result"]!["structuredContent"]!;
        var applied = result["applied"]!.AsObject();
        var rejected = result["rejected"]!.AsArray().Select(n => n!.GetValue<string>()).ToHashSet();
        foreach (var kv in ConfigProperties)
        {
            bool readOnly = kv.Value!["readOnly"]?.GetValue<bool>() ?? false;
            Assert.True(readOnly ? rejected.Contains(kv.Key) && !applied.ContainsKey(kv.Key) : applied.ContainsKey(kv.Key), kv.Key);
        }
    }
}
