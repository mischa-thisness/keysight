using System.IO;
using System.Net;
using System.Text.Json.Nodes;
using KeySightWin.Services;
using Xunit;

namespace KeySightWin.Tests;

public class AgentAuthTests
{
    private const string Local = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Theory]
    [InlineData(true, Local, "", "", true)]               // loopback + local token
    [InlineData(true, "remote-secret", "", "remote-secret", true)] // loopback + configured remote token
    [InlineData(false, "remote-secret", "", "remote-secret", true)] // remote + remote token
    [InlineData(false, Local, "", "remote-secret", false)]   // the local token never works off-loopback
    [InlineData(true, "", "", "remote-secret", false)]       // no token at all
    [InlineData(true, null, "", "", false)]
    [InlineData(true, "wrong", "", "remote-secret", false)]
    [InlineData(true, "env-only", "env-only", "remote-secret", true)] // KEYSIGHT_MCP_TOKEN set: the only accepted token
    [InlineData(true, Local, "env-only", "remote-secret", false)]
    [InlineData(true, "remote-secret", "env-only", "remote-secret", false)]
    [InlineData(true, "  " + Local + " ", "", "", true)]   // surrounding whitespace is ignored
    public void IsAuthorized_Matrix(bool loopback, string? presented, string env, string remote, bool expected)
    {
        Assert.Equal(expected, KeySightAgentServer.IsAuthorized(loopback, presented, env, remote, loopback ? Local : ""));
    }

    [Fact]
    public void IsAuthorized_EmptyConfiguredTokensNeverMatchEmptyPresented()
    {
        Assert.False(KeySightAgentServer.IsAuthorized(true, "", "", "", ""));
        Assert.False(KeySightAgentServer.IsAuthorized(false, "x", "", "", ""));
    }

    [Theory]
    [InlineData("127.0.0.1:18430", true)]
    [InlineData("localhost:18430", true)]
    [InlineData("LocalHost:18430", true)]
    [InlineData("[::1]:18430", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("127.0.0.1:1", false)]
    [InlineData("rebind.attacker.example:18430", false)]
    [InlineData("127.0.0.1:18430.attacker.example", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsAllowedLocalHost(string? host, bool expected)
    {
        Assert.Equal(expected, KeySightAgentServer.IsAllowedLocalHost(host, 18430));
    }

    [Theory]
    [InlineData("application/json", true)]
    [InlineData("Application/JSON; charset=utf-8", true)]
    [InlineData("text/plain", false)]
    [InlineData("application/x-www-form-urlencoded", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsJsonContentType(string? value, bool expected)
    {
        Assert.Equal(expected, KeySightAgentServer.IsJsonContentType(value));
    }

    [Fact]
    public void AuthorizeRequest_UsesThePerInstallTokenOnLoopbackOnly()
    {
        using var cfg = new TempConfigDir();
        string tok = KeySightSharedConfig.LoadOrCreateLocalToken();
        Assert.True(KeySightAgentServer.AuthorizeRequest(IPAddress.Loopback, tok));
        Assert.True(KeySightAgentServer.AuthorizeRequest(IPAddress.IPv6Loopback, tok));
        Assert.False(KeySightAgentServer.AuthorizeRequest(IPAddress.Parse("192.0.2.10"), tok));
        Assert.False(KeySightAgentServer.AuthorizeRequest(IPAddress.Loopback, "wrong"));
        Assert.False(KeySightAgentServer.AuthorizeRequest(IPAddress.Loopback, null));
        Assert.False(KeySightAgentServer.AuthorizeRequest(null, tok));
    }

    [Fact]
    public void AuthorizeRequest_AcceptsConfiguredRemoteToken()
    {
        using var cfg = new TempConfigDir();
        var c = KeySightSharedConfig.LoadConfig();
        c["agent_remote_token"] = "remote-secret-for-tests";
        KeySightSharedConfig.SaveConfig(c);
        Assert.True(KeySightAgentServer.AuthorizeRequest(IPAddress.Parse("192.0.2.10"), "remote-secret-for-tests"));
        Assert.True(KeySightAgentServer.AuthorizeRequest(IPAddress.Loopback, "remote-secret-for-tests"));
    }

    [Fact]
    public void AuthorizeRequest_EnvTokenShadowsEverythingElse()
    {
        using var cfg = new TempConfigDir();
        string tok = KeySightSharedConfig.LoadOrCreateLocalToken();
        Environment.SetEnvironmentVariable("KEYSIGHT_MCP_TOKEN", "unit-test-bearer-42");
        Assert.True(KeySightAgentServer.AuthorizeRequest(IPAddress.Loopback, "unit-test-bearer-42"));
        Assert.False(KeySightAgentServer.AuthorizeRequest(IPAddress.Loopback, tok));
    }
}

public class SharedConfigTests
{
    [Fact]
    public void ConfigDir_FollowsKeysightConfigDir()
    {
        using var cfg = new TempConfigDir();
        Assert.Equal(Path.GetFullPath(cfg.Path), KeySightSharedConfig.ConfigDir);
        Assert.StartsWith(cfg.Path, KeySightSharedConfig.ConfigPath);
    }

    [Fact]
    public void LoadConfig_MissingFileGivesDefaults()
    {
        using var cfg = new TempConfigDir();
        var c = KeySightSharedConfig.LoadConfig();
        Assert.True(KeySightSharedConfig.IsMcpEnabled(c));
        Assert.False(KeySightSharedConfig.IsHardwareFlashAllowed(c));
        Assert.False(KeySightSharedConfig.IsRemoteAllowed(c));
        Assert.Equal(KeySightSharedConfig.DefaultPort, KeySightSharedConfig.ResolvePort(c));
    }

    [Fact]
    public void IsRemoteAllowed_NeedsOptInAndA32CharacterToken()
    {
        using var cfg = new TempConfigDir();
        var c = new JsonObject { ["agent_allow_remote"] = true, ["agent_remote_token"] = "short-remote-token" };
        Assert.False(KeySightSharedConfig.IsRemoteAllowed(c));
        c["agent_remote_token"] = new string('r', KeySightSharedConfig.RemoteTokenMinLength);
        Assert.True(KeySightSharedConfig.IsRemoteAllowed(c));
        c["agent_allow_remote"] = "true";
        Assert.False(KeySightSharedConfig.IsRemoteAllowed(c));
    }

    [Fact]
    public void SaveConfig_RoundTripsAndKeepsUnknownKeys()
    {
        using var cfg = new TempConfigDir();
        var c = KeySightSharedConfig.LoadConfig();
        c["theme"] = "midnight";
        c["some_future_key"] = 7;
        KeySightSharedConfig.SaveConfig(c);
        var again = KeySightSharedConfig.LoadConfig();
        Assert.Equal("midnight", again["theme"]!.GetValue<string>());
        Assert.Equal(7, again["some_future_key"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("20000", null, 20000)]
    [InlineData("80", null, KeySightSharedConfig.DefaultPort)]    // below 1024 is ignored
    [InlineData("not-a-port", 21000, 21000)]
    [InlineData(null, 70000, KeySightSharedConfig.DefaultPort)]   // out of range in config is ignored
    [InlineData(null, 21000, 21000)]
    public void ResolvePort(string? env, int? configured, int expected)
    {
        using var cfg = new TempConfigDir();
        Environment.SetEnvironmentVariable("KEYSIGHT_MCP_PORT", env);
        var c = KeySightSharedConfig.LoadConfig();
        if (configured.HasValue) c["agent_mcp_port"] = configured.Value;
        Assert.Equal(expected, KeySightSharedConfig.ResolvePort(c));
    }

    [Fact]
    public void LocalToken_IsCreatedOnceWellFormedAndStable()
    {
        using var cfg = new TempConfigDir();
        string tok = KeySightSharedConfig.LoadOrCreateLocalToken();
        Assert.Equal(64, tok.Length);
        Assert.True(KeySightSharedConfig.IsWellFormedLocalToken(tok));
        Assert.True(File.Exists(KeySightSharedConfig.LocalTokenPath));
        Assert.Equal(tok, KeySightSharedConfig.LoadOrCreateLocalToken());
    }

    [Fact]
    public void LocalToken_CorruptFileIsReplaced()
    {
        using var cfg = new TempConfigDir();
        File.WriteAllText(KeySightSharedConfig.LocalTokenPath, "short");
        string tok = KeySightSharedConfig.LoadOrCreateLocalToken();
        Assert.True(KeySightSharedConfig.IsWellFormedLocalToken(tok));
        Assert.Equal(tok, File.ReadAllText(KeySightSharedConfig.LocalTokenPath).Trim());
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("abc", false)]
    [InlineData("0123456789abcdef0123456789abcdef", true)]
    [InlineData("0123456789abcdef0123456789abcde!", false)]
    public void IsWellFormedLocalToken(string? tok, bool expected)
    {
        Assert.Equal(expected, KeySightSharedConfig.IsWellFormedLocalToken(tok));
    }

    [Fact]
    public void ClientToken_IsNeverOfferedToNonLoopbackUrls()
    {
        using var cfg = new TempConfigDir();
        string tok = KeySightSharedConfig.LoadOrCreateLocalToken();
        Assert.Equal(tok, KeySightSharedConfig.ResolveClientToken(forLoopback: true));
        Assert.Equal("", KeySightSharedConfig.ResolveClientToken(forLoopback: false));
        Assert.True(KeySightSharedConfig.IsLoopbackUrl("http://127.0.0.1:18430"));
        Assert.True(KeySightSharedConfig.IsLoopbackUrl("http://[::1]:18430"));
        Assert.False(KeySightSharedConfig.IsLoopbackUrl("http://192.0.2.10:18430"));
        Assert.False(KeySightSharedConfig.IsLoopbackUrl("http://127.0.0.1.example.com"));
    }

    [Fact]
    public void RedactConfig_HidesRemoteToken()
    {
        using var cfg = new TempConfigDir();
        var c = KeySightSharedConfig.LoadConfig();
        c["agent_remote_token"] = "test-secret-token-value";
        var red = KeySightSharedConfig.RedactConfig(c);
        Assert.Equal("***REDACTED***", red["agent_remote_token"]!.GetValue<string>());
        Assert.Equal("test-secret-token-value", c["agent_remote_token"]!.GetValue<string>()); // original untouched
    }

    [Fact]
    public void AgentKeysAreNeverAgentWritable()
    {
        foreach (var kv in KeySightSharedConfig.DefaultConfig())
        {
            if (kv.Key.StartsWith("agent_", StringComparison.OrdinalIgnoreCase))
                Assert.False(KeySightSharedConfig.IsAgentWritableConfigKey(kv.Key), kv.Key);
        }
        Assert.True(KeySightSharedConfig.IsAgentWritableConfigKey("theme"));
        Assert.False(KeySightSharedConfig.IsAgentWritableConfigKey("AGENT_ALLOW_HARDWARE_FLASH"));
        Assert.False(KeySightSharedConfig.IsAgentWritableConfigKey("not_a_real_key"));
        Assert.False(KeySightSharedConfig.IsAgentWritableConfigKey(null));
    }

    [Fact]
    public void CustomShortcuts_RoundTrip()
    {
        using var cfg = new TempConfigDir();
        var item = new KeySightWin.Models.ShortcutItem
        {
            Id = "custom.unit", AppId = "layer.custom", AppName = "Custom", Title = "Unit Test",
            Tokens = new List<string> { "Ctrl", "Alt", "9" }, IsCustom = true
        };
        KeySightSharedConfig.SaveCustomShortcuts(new[] { item });
        var loaded = KeySightSharedConfig.LoadCustomShortcuts();
        var back = Assert.Single(loaded);
        Assert.Equal("custom.unit", back.Id);
        Assert.Equal(new[] { "Ctrl", "Alt", "9" }, back.Tokens);
    }

    [Fact]
    public void CustomShortcuts_UnreadableFileGivesEmptyList()
    {
        using var cfg = new TempConfigDir();
        File.WriteAllText(KeySightSharedConfig.CustomShortcutsPath, "{ not json");
        Assert.Empty(KeySightSharedConfig.LoadCustomShortcuts());
        Assert.False(KeySightSharedConfig.CustomShortcutsFileIsReadable());
        // Single-item UI writes leave a file they cannot parse alone instead of replacing it.
        var item = new KeySightWin.Models.ShortcutItem { Id = "custom.x", Title = "X", Tokens = new List<string> { "Ctrl", "X" }, IsCustom = true };
        Assert.False(KeySightSharedConfig.UpsertSharedCustomShortcut(item, new[] { item }));
        Assert.False(KeySightSharedConfig.DeleteSharedCustomShortcut("custom.x", Array.Empty<KeySightWin.Models.ShortcutItem>()));
        Assert.Equal("{ not json", File.ReadAllText(KeySightSharedConfig.CustomShortcutsPath));
    }

    private static KeySightWin.Models.ShortcutItem Custom(string id) => new()
    {
        Id = id, AppId = "layer.custom", AppName = "Custom", Title = id,
        Tokens = new List<string> { "Ctrl", "Alt", "9" }, IsCustom = true
    };

    [Fact]
    public void CustomShortcuts_UiEditsReachTheSharedFileAndDeletionsStick()
    {
        using var cfg = new TempConfigDir();
        // No file yet: the first UI add writes the app's whole list.
        Assert.True(KeySightSharedConfig.UpsertSharedCustomShortcut(Custom("custom.b"), new[] { Custom("custom.a"), Custom("custom.b") }));
        Assert.Equal(new[] { "custom.a", "custom.b" }, KeySightSharedConfig.LoadCustomShortcuts().Select(c => c.Id));

        // Another writer adds an entry; a UI edit of a different entry keeps it.
        var other = Custom("custom.agent");
        KeySightSharedConfig.SaveCustomShortcuts(KeySightSharedConfig.LoadCustomShortcuts().Append(other));
        var edited = Custom("custom.a");
        edited.Title = "Edited";
        Assert.True(KeySightSharedConfig.UpsertSharedCustomShortcut(edited, new[] { edited }));
        var loaded = KeySightSharedConfig.LoadCustomShortcuts();
        Assert.Equal(new[] { "custom.a", "custom.b", "custom.agent" }, loaded.Select(c => c.Id));
        Assert.Equal("Edited", loaded[0].Title);

        // A UI delete removes the entry and records a tombstone that later full saves keep.
        Assert.True(KeySightSharedConfig.DeleteSharedCustomShortcut("custom.B", loaded));
        Assert.DoesNotContain(KeySightSharedConfig.LoadCustomShortcuts(), c => c.Id == "custom.b");
        Assert.Contains("custom.b", KeySightSharedConfig.LoadCustomShortcutTombstones());
        KeySightSharedConfig.SaveCustomShortcuts(KeySightSharedConfig.LoadCustomShortcuts());
        Assert.Contains("custom.b", KeySightSharedConfig.LoadCustomShortcutTombstones());

        // Re-creating the id clears its tombstone.
        Assert.True(KeySightSharedConfig.UpsertSharedCustomShortcut(Custom("custom.b"), Array.Empty<KeySightWin.Models.ShortcutItem>()));
        Assert.DoesNotContain("custom.b", KeySightSharedConfig.LoadCustomShortcutTombstones());
    }
}
