using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using KeySightWin.Services;
using Xunit;

namespace KeySightWin.Tests;

/// <summary>
/// HandleHttpAsync / ProcessJsonRpcAsync on a standalone server (no controller, no listener started).
/// Only routes that read the temp config are exercised here; nothing binds a port.
/// </summary>
public class AgentRoutingTests
{
    private static readonly Dictionary<string, string> NoHeaders = new(StringComparer.OrdinalIgnoreCase);

    private static async Task<(int Status, JsonNode? Body, Dictionary<string, string>? Extra)> Call(
        KeySightAgentServer srv, string method, string route, string? body = null)
    {
        var (status, _, bytes, extra) = await srv.HandleHttpAsync(method, route, "", body == null ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(body), NoHeaders);
        JsonNode? parsed = bytes.Length > 0 ? JsonNode.Parse(bytes) : null;
        return (status, parsed, extra);
    }

    [Fact]
    public async Task Manifest_And_OpenApi_AreGetOnly()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        Assert.Equal(200, (await Call(srv, "GET", ".well-known/agent.json")).Status);
        Assert.Equal(405, (await Call(srv, "POST", ".well-known/agent.json", "{}")).Status);
        var oa = await Call(srv, "GET", "openapi.json");
        Assert.Equal(200, oa.Status);
        Assert.Equal("3.1.0", oa.Body!["openapi"]!.GetValue<string>());
        Assert.Equal(405, (await Call(srv, "DELETE", "openapi.json")).Status);
    }

    [Fact]
    public async Task UnknownRoute_Is404()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        var r = await Call(srv, "GET", "api/v1/nope");
        Assert.Equal(404, r.Status);
        Assert.Equal("not_found", r.Body!["error"]!.GetValue<string>());
    }

    [Fact]
    public async Task Mcp_InitializeNegotiatesProtocolAndSetsSessionHeader()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        var r = await Call(srv, "POST", "mcp", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2026-01-26\"}}");
        Assert.Equal(200, r.Status);
        Assert.Equal("2026-01-26", r.Body!["result"]!["protocolVersion"]!.GetValue<string>());
        Assert.True(r.Extra!.ContainsKey("Mcp-Session-Id"));
    }

    [Fact]
    public async Task Mcp_ToolsListHasTenTools()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        var r = await Call(srv, "POST", "mcp", "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}");
        Assert.Equal(10, r.Body!["result"]!["tools"]!.AsArray().Count);
    }

    [Fact]
    public async Task Mcp_NotificationIs202()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        Assert.Equal(202, (await Call(srv, "POST", "mcp", "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}")).Status);
    }

    [Theory]
    [InlineData("[{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}]", -32600)]
    [InlineData("42", -32600)]
    [InlineData("{not json", -32700)]
    public async Task Mcp_MalformedBodiesAre400(string body, int code)
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        var r = await Call(srv, "POST", "mcp", body);
        Assert.Equal(400, r.Status);
        Assert.Equal(code, r.Body!["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task Mcp_EmptyBodyIs400()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        Assert.Equal(400, (await Call(srv, "POST", "mcp", "")).Status);
    }

    [Fact]
    public async Task Mcp_DeleteIs204_AndPutIs405()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        Assert.Equal(204, (await Call(srv, "DELETE", "mcp")).Status);
        Assert.Equal(405, (await Call(srv, "PUT", "mcp", "{}")).Status);
    }

    [Fact]
    public async Task KillSwitch_Returns503ButManifestStaysUp()
    {
        using var cfg = new TempConfigDir();
        var c = KeySightSharedConfig.LoadConfig();
        c["agent_mcp_enabled"] = false;
        KeySightSharedConfig.SaveConfig(c);
        using var srv = new KeySightAgentServer(null, null, 18999);
        Assert.Equal(503, (await Call(srv, "POST", "mcp", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}")).Status);
        Assert.Equal(503, (await Call(srv, "GET", "api/v1/config")).Status);
        Assert.Equal(200, (await Call(srv, "GET", ".well-known/agent.json")).Status);
    }

    [Fact]
    public async Task Manifest_SecurityBlockReportsLiveFlashSetting()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        var sec = (await Call(srv, "GET", ".well-known/agent.json")).Body!["security"]!;
        Assert.True(sec["listening_loopback_only"]!.GetValue<bool>());
        Assert.False(sec["remote_access_enabled"]!.GetValue<bool>());
        Assert.False(sec["hardware_flash_enabled"]!.GetValue<bool>());

        var c = KeySightSharedConfig.LoadConfig();
        c["agent_allow_hardware_flash"] = true;
        KeySightSharedConfig.SaveConfig(c);
        sec = (await Call(srv, "GET", ".well-known/agent.json")).Body!["security"]!;
        Assert.True(sec["hardware_flash_enabled"]!.GetValue<bool>());
    }

    [Fact]
    public async Task ConfigRoute_RedactsRemoteToken()
    {
        using var cfg = new TempConfigDir();
        var c = KeySightSharedConfig.LoadConfig();
        c["agent_remote_token"] = "test-secret-token-value";
        KeySightSharedConfig.SaveConfig(c);
        using var srv = new KeySightAgentServer(null, null, 18999);
        var r = await Call(srv, "GET", "api/v1/config");
        Assert.Equal(200, r.Status);
        Assert.Equal("***REDACTED***", r.Body!["config"]!["agent_remote_token"]!.GetValue<string>());
        Assert.DoesNotContain("test-secret-token-value", r.Body!.ToJsonString());
    }

    [Fact]
    public async Task RestTool_ArrayBodyIsInvalidJson()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        var r = await Call(srv, "POST", "api/v1/tool/keysight_config", "[]");
        Assert.Equal(400, r.Status);
        Assert.Equal("invalid_json", r.Body!["error"]!.GetValue<string>());
    }

    [Fact]
    public async Task JsonRpc_NonObjectArgumentsAreInvalidParams()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        foreach (var args in new JsonNode?[] { new JsonArray(), JsonValue.Create("x"), JsonValue.Create(3) })
        {
            var req = new JsonObject
            {
                ["jsonrpc"] = "2.0", ["id"] = 5, ["method"] = "tools/call",
                ["params"] = new JsonObject { ["name"] = "keysight_config", ["arguments"] = args }
            };
            var resp = await srv.ProcessJsonRpcAsync(req);
            Assert.Equal(-32602, resp!["error"]!["code"]!.GetValue<int>());
        }
    }

    [Fact]
    public async Task JsonRpc_NonStringMethodIsMethodNotFound()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        var resp = await srv.ProcessJsonRpcAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 6, ["method"] = 42 });
        Assert.Equal(-32601, resp!["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task UnparseableConfig_FailsClosedAndIsNeverOverwritten()
    {
        using var cfg = new TempConfigDir();
        var logged = new List<string>();
        var savedLog = KeySightSharedConfig.ConfigErrorLog;
        KeySightSharedConfig.ConfigErrorLog = logged.Add;
        try
        {
            // A hand-edited config.json with a syntax error (trailing comma) that also turns the API off.
            const string broken = "{\n  \"agent_mcp_enabled\": false,\n  \"agent_allow_hardware_flash\": true,\n  \"theme\": \"mine\",\n}\n";
            File.WriteAllText(KeySightSharedConfig.ConfigPath, broken);
            var c = KeySightSharedConfig.LoadConfig();
            Assert.False(KeySightSharedConfig.IsMcpEnabled(c));
            Assert.False(KeySightSharedConfig.IsHardwareFlashAllowed(c));
            Assert.False(KeySightSharedConfig.IsRemoteAllowed(c));
            Assert.NotNull(KeySightSharedConfig.ConfigError(c));
            Assert.NotEmpty(logged);

            using var srv = new KeySightAgentServer(null, null, 18999);
            var r = await Call(srv, "POST", "mcp", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}");
            Assert.Equal(503, r.Status);
            Assert.Equal("config_unreadable", r.Body!["reason"]!.GetValue<string>());

            var (ok, _) = await srv.ExecuteToolAsync("keysight_config", new JsonObject { ["action"] = "set", ["values"] = new JsonObject { ["theme"] = "aurora" } });
            Assert.False(ok);
            Assert.False(KeySightSharedConfig.SaveConfig(c));
            Assert.Equal(broken, File.ReadAllText(KeySightSharedConfig.ConfigPath));

            File.WriteAllText(KeySightSharedConfig.ConfigPath, "[1, 2]");
            Assert.False(KeySightSharedConfig.IsMcpEnabled(KeySightSharedConfig.LoadConfig()));

            File.WriteAllText(KeySightSharedConfig.ConfigPath, "{\"theme\": \"mine\", \"config_error\": \"planted\"}");
            var fixedCfg = KeySightSharedConfig.LoadConfig();
            Assert.True(KeySightSharedConfig.IsMcpEnabled(fixedCfg));
            Assert.Null(KeySightSharedConfig.ConfigError(fixedCfg));
            Assert.True(KeySightSharedConfig.SaveConfig(fixedCfg));
            Assert.DoesNotContain("config_error", File.ReadAllText(KeySightSharedConfig.ConfigPath));
        }
        finally
        {
            KeySightSharedConfig.ConfigErrorLog = savedLog;
        }
    }

    [Theory]
    [InlineData("\"false\"")]
    [InlineData("\"true\"")]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("null")]
    [InlineData("[]")]
    public async Task Guardrails_AreOnOnlyForLiteralTrue(string raw)
    {
        using var cfg = new TempConfigDir();
        File.WriteAllText(KeySightSharedConfig.ConfigPath,
            $"{{\"agent_mcp_enabled\": {raw}, \"agent_allow_hardware_flash\": {raw}, \"agent_allow_remote\": {raw}, \"agent_remote_token\": \"remote-secret-for-tests\"}}");
        var c = KeySightSharedConfig.LoadConfig();
        Assert.False(KeySightSharedConfig.IsMcpEnabled(c));
        Assert.False(KeySightSharedConfig.IsHardwareFlashAllowed(c));
        Assert.False(KeySightSharedConfig.IsRemoteAllowed(c));
        using var srv = new KeySightAgentServer(null, null, 18999);
        Assert.Equal(503, (await Call(srv, "POST", "mcp", "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}")).Status);
    }

    [Fact]
    public async Task ConfigTool_RejectsValuesOfTheWrongType()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        var bad = JsonNode.Parse("{\"overlay_opacity\":\"0.5\",\"auto_master_after_uses\":2.5,\"keystroke_echo_enabled\":\"false\",\"hide_mastered_in_hud\":1,\"theme\":7,\"default_scope\":\"Nowhere\",\"hold_left_ctrl_delay\":true,\"only_essentials_in_peek\":null}")!.AsObject();
        int count = bad.Count;
        var resp = await srv.ProcessJsonRpcAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = 9, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = "keysight_config", ["arguments"] = new JsonObject { ["action"] = "set", ["values"] = bad } }
        });
        var sc = resp!["result"]!["structuredContent"]!;
        Assert.Empty(sc["applied"]!.AsObject());
        Assert.Equal(count, sc["rejected"]!.AsArray().Count);
        Assert.False(File.Exists(KeySightSharedConfig.ConfigPath));
    }

    [Fact]
    public async Task ConfigTool_ClampsNumbersAndNormalisesEnums()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        var args = new JsonObject
        {
            ["action"] = "set",
            ["values"] = JsonNode.Parse("{\"overlay_opacity\":3,\"auto_master_after_uses\":500.0,\"default_scope\":\"allapps\",\"hold_left_ctrl_delay\":0.3}")
        };
        var (ok, _) = await srv.ExecuteToolAsync("keysight_config", args);
        Assert.True(ok);
        var after = KeySightSharedConfig.LoadConfig();
        Assert.Equal(1.0, after["overlay_opacity"]!.GetValue<double>());
        Assert.Equal(50, after["auto_master_after_uses"]!.GetValue<int>());
        Assert.Equal("AllApps", after["default_scope"]!.GetValue<string>());
        Assert.Equal(0.3, after["hold_left_ctrl_delay"]!.GetValue<double>());
    }

    [Fact]
    public void ConfigValues_ChangeOnlyTheSuppliedSettings()
    {
        var s = new KeySightWin.Models.KeySightSettings
        {
            MouseToShortcutCoachEnabled = false,
            KeystrokeEchoEnabled = false,
            HudOpacity = 0.6,
            AutoMasterAfterUses = 12,
        };
        var values = JsonNode.Parse("{\"theme\":\"aurora\",\"hold_left_alt_delay\":0.9,\"only_essentials_in_peek\":true,\"auto_master_after_uses\":7}")!.AsObject();
        KeySightAgentServer.ApplyConfigValues(values, s);
        Assert.False(s.MouseToShortcutCoachEnabled);
        Assert.False(s.KeystrokeEchoEnabled);
        Assert.Equal(0.6, s.HudOpacity);
        Assert.Equal(0.9, s.HoldLeftAltDelay);
        Assert.True(s.OnlyEssentialsInPeek);
        Assert.Equal(7, s.AutoMasterAfterUses);
        // Integers stored by ValidatedConfigValue are applied too, and delays stay inside the UI slider range.
        KeySightAgentServer.ApplyConfigValues(new JsonObject { ["auto_master_after_uses"] = 3, ["hold_left_ctrl_delay"] = 5 }, s);
        Assert.Equal(3, s.AutoMasterAfterUses);
        Assert.Equal(1.2, s.HoldLeftCtrlDelay);
    }

    [Fact]
    public async Task ConfigTool_ReportsKeysWithNoLiveEffectAsIgnored()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        var resp = await srv.ProcessJsonRpcAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = 11, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = "keysight_config", ["arguments"] = new JsonObject { ["action"] = "set", ["values"] = JsonNode.Parse("{\"theme\":\"aurora\",\"hold_left_cmd_delay\":0.7,\"keystroke_echo_enabled\":false}") } }
        });
        var sc = resp!["result"]!["structuredContent"]!;
        Assert.Equal(3, sc["applied"]!.AsObject().Count);
        var ignored = sc["ignored"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        Assert.Equal(new[] { "hold_left_cmd_delay", "theme" }, ignored);
    }

    [Fact]
    public void RedactConfig_HidesANonStringRemoteToken()
    {
        var red = KeySightSharedConfig.RedactConfig(new JsonObject { ["agent_remote_token"] = 123456789 });
        Assert.Equal("***REDACTED***", red["agent_remote_token"]!.GetValue<string>());
        var empty = KeySightSharedConfig.RedactConfig(new JsonObject { ["agent_remote_token"] = "" });
        Assert.Equal("", empty["agent_remote_token"]!.GetValue<string>());
    }

    [Fact]
    public async Task StatusAndSse_CarryNoActivityData()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        var r = await Call(srv, "GET", "api/v1/status");
        Assert.Equal(200, r.Status);
        Assert.Null(r.Body!["trainer"]!["live_uses"]);
        Assert.Null(r.Body!["trainer"]!["mouse_misses"]);
        var sse = JsonNode.Parse(srv.BuildSseStatusJson())!.AsObject();
        Assert.False(sse.ContainsKey("active_app"));
        Assert.DoesNotContain("search_query", sse.ToJsonString());
        var (ok, stats) = await srv.ExecuteToolAsync("keysight_trainer", new JsonObject { ["action"] = "stats" });
        Assert.True(ok);
        Assert.Contains("live_uses", System.Text.Json.JsonSerializer.Serialize(stats));
    }

    [Fact]
    public async Task FailedSharedFileWrites_AreReportedNotOk()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        // A directory where the file should go makes the final rename fail.
        Directory.CreateDirectory(KeySightSharedConfig.CustomShortcutsPath);
        var (ok, res) = await srv.ExecuteToolAsync("keysight_custom_shortcuts", new JsonObject { ["action"] = "upsert", ["title"] = "T", ["tokens"] = "Ctrl+T" });
        Assert.False(ok);
        Assert.Contains("custom_shortcuts_write_failed", System.Text.Json.JsonSerializer.Serialize(res));
        Directory.CreateDirectory(KeySightSharedConfig.TrainerStatsPath);
        var (ok2, res2) = await srv.ExecuteToolAsync("keysight_trainer", new JsonObject { ["action"] = "reset_deck", ["confirm"] = true });
        Assert.False(ok2);
        Assert.Contains("trainer_stats_write_failed", System.Text.Json.JsonSerializer.Serialize(res2));
        Assert.Empty(Directory.GetFiles(KeySightSharedConfig.ConfigDir, "*.tmp"));
    }

    [Fact]
    public async Task Trainer_UnknownAppAndUnconfirmedFullResetAreRefused()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        foreach (var action in new[] { "stats", "next_card", "submit_answer", "reset_deck" })
        {
            var (ok, res) = await srv.ExecuteToolAsync("keysight_trainer", new JsonObject { ["action"] = action, ["app"] = "No Such App 9", ["shortcut_id"] = "x", ["correct"] = true });
            Assert.False(ok, action);
            Assert.Contains("app_not_found", System.Text.Json.JsonSerializer.Serialize(res));
        }
        var (ok1, r1) = await srv.ExecuteToolAsync("keysight_trainer", new JsonObject { ["action"] = "reset_deck" });
        Assert.False(ok1);
        Assert.Contains("confirmation_required", System.Text.Json.JsonSerializer.Serialize(r1));
        var (ok2, _) = await srv.ExecuteToolAsync("keysight_trainer", new JsonObject { ["action"] = "reset_deck", ["confirm"] = "true" });
        Assert.False(ok2); // only a JSON true confirms
        var (ok3, r3) = await srv.ExecuteToolAsync("keysight_trainer", new JsonObject { ["action"] = "reset_deck", ["confirm"] = true });
        Assert.True(ok3);
        Assert.Contains("\"scope\":\"all\"", System.Text.Json.JsonSerializer.Serialize(r3));
    }

    [Fact]
    public void HotkeyProbes_AreRateLimited()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        Assert.True(srv.ClaimProbeRefresh());
        Assert.False(srv.ClaimProbeRefresh());
        Assert.False(srv.ClaimProbeRefresh());
    }

    [Fact]
    public async Task ConflictsGet_AnswersFromTheCurrentCatalog()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        var r = await Call(srv, "GET", "api/v1/conflicts");
        Assert.Equal(200, r.Status);
        Assert.True(r.Body!["ok"]!.GetValue<bool>());
        Assert.True(srv.ClaimProbeRefresh()); // the GET did not use up the probe budget
    }

    [Fact]
    public async Task ConfigTool_RejectsAgentKeys()
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        var args = new JsonObject
        {
            ["action"] = "set",
            ["values"] = new JsonObject { ["agent_allow_hardware_flash"] = true, ["agent_mcp_enabled"] = false, ["theme"] = "aurora" }
        };
        var (ok, _) = await srv.ExecuteToolAsync("keysight_config", args);
        Assert.True(ok);
        var after = KeySightSharedConfig.LoadConfig();
        Assert.False(KeySightSharedConfig.IsHardwareFlashAllowed(after));
        Assert.True(KeySightSharedConfig.IsMcpEnabled(after));
        Assert.Equal("aurora", after["theme"]!.GetValue<string>());
    }

    [Fact]
    public void ParseQuery_DecodesPlusAsSpace_LikePython()
    {
        var q = KeySightAgentServer.ParseQuery("q=command+palette&limit=10&Keys=ctrl%2Bshift%2Bp&x=a%20b");
        Assert.Equal("command palette", q["q"]);
        Assert.Equal("10", q["limit"]);
        Assert.Equal("ctrl+shift+p", q["keys"]);
        Assert.Equal("a b", q["x"]);
    }

    [Fact]
    public void RestToolErrors_AreClassifiedLikePython()
    {
        // Wrong-typed JSON (GetValue<string> on a number) and bad numbers are the caller's fault: 400.
        var notAString = Assert.ThrowsAny<Exception>(() => JsonNode.Parse("{\"title\":5}")!["title"]!.GetValue<string>());
        Assert.True(KeySightAgentServer.IsArgumentError(notAString));
        Assert.True(KeySightAgentServer.IsArgumentError(new FormatException()));
        Assert.True(KeySightAgentServer.IsArgumentError(new OverflowException()));
        // Disk and permission errors are the server's: 500.
        Assert.False(KeySightAgentServer.IsArgumentError(new System.IO.IOException("disk full")));
        Assert.False(KeySightAgentServer.IsArgumentError(new UnauthorizedAccessException()));
    }

    [Theory]
    [InlineData("\"up\"")]
    [InlineData("1")]
    [InlineData("true")]
    public async Task Keychron_InvalidEncoderDirection_IsRefusedBeforeWriting(string dirJson)
    {
        using var cfg = new TempConfigDir();
        using var srv = new KeySightAgentServer(null, null, 18999);
        var args = JsonNode.Parse($"{{\"action\":\"set_layer_binding\",\"layer\":0,\"keycode\":\"0x0004\",\"encoder_direction\":{dirJson}}}")!.AsObject();
        var (ok, payload) = await srv.ExecuteToolAsync("keysight_keychron", args);
        Assert.False(ok);
        Assert.Equal("invalid_encoder_direction", JsonSerializer.SerializeToNode(payload)!["error"]!.GetValue<string>());
        Assert.False(File.Exists(KeySightSharedConfig.KeychronProfilesPath));
    }
}
