using System.IO;
using System.Text.Json.Nodes;
using KeySightWin.Engine;
using KeySightWin.Models;
using Xunit;

namespace KeySightWin.Tests;

/// <summary>
/// Every writer that edits another app's config, run against fixture files under temp roots
/// (never the real profile): edits land where expected, other content survives, and a file that
/// cannot be parsed is left untouched.
/// </summary>
public sealed class RebindWriterTests : IDisposable
{
    private readonly string _root = TempDir.Create("keysight-rebind");
    private readonly RebindRoots _roots;
    private readonly ShortcutRebindEngine _engine;

    public RebindWriterTests()
    {
        _roots = new RebindRoots(
            Path.Combine(_root, "profile"),
            Path.Combine(_root, "roaming"),
            Path.Combine(_root, "local"));
        Directory.CreateDirectory(_roots.UserProfile);
        Directory.CreateDirectory(_roots.RoamingAppData);
        Directory.CreateDirectory(_roots.LocalAppData);
        _engine = new ShortcutRebindEngine(_roots);
    }

    public void Dispose() => TempDir.Delete(_root);

    private static ShortcutItem Item(string id, string appId = "", string title = "") =>
        new() { Id = id, AppId = appId, AppName = appId, Title = title };

    private static List<string> Tokens(params string[] t) => t.ToList();

    private string Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static JsonNode ParseJsonc(string text) =>
        JsonNode.Parse(text, documentOptions: new System.Text.Json.JsonDocumentOptions
        {
            CommentHandling = System.Text.Json.JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        })!;

    // ---- VS Code / Antigravity keybindings.json (JSONC) ----

    private string VsCodePath => Path.Combine(_roots.RoamingAppData, "Code", "User", "keybindings.json");

    [Fact]
    public void VsCode_UpdatesJsoncFileAndKeepsOtherBindings()
    {
        const string original = """
            // Place your key bindings in this file
            [
              { "key": "ctrl+shift+t", "command": "workbench.action.terminal.new" }, // keep me
              /* block comment */
              { "key": "ctrl+p", "command": "workbench.action.quickOpen", },
            ]
            """;
        Write(VsCodePath, original);
        var (ok, msg) = _engine.ApplyRealRebind(Item("ide.live.quickopen", "Code", "workbench.action.quickOpen"), Tokens("Ctrl", "Alt", "K"));
        Assert.True(ok, msg);

        var arr = ParseJsonc(File.ReadAllText(VsCodePath)).AsArray();
        Assert.Equal(2, arr.Count);
        Assert.Contains(arr, n => n!["command"]!.GetValue<string>() == "workbench.action.terminal.new" && n["key"]!.GetValue<string>() == "ctrl+shift+t");
        Assert.Contains(arr, n => n!["command"]!.GetValue<string>() == "workbench.action.quickOpen" && n["key"]!.GetValue<string>() == "ctrl+alt+k");
        Assert.Equal(original, File.ReadAllText(VsCodePath + ".keysight.bak"));
    }

    [Fact]
    public void VsCode_AddsBindingForNewCommand()
    {
        Write(VsCodePath, "[]");
        var (ok, _) = _engine.ApplyRealRebind(Item("ide.live.x", "Code", "my.command"), Tokens("Ctrl", "Shift", "F5"));
        Assert.True(ok);
        var entry = Assert.Single(ParseJsonc(File.ReadAllText(VsCodePath)).AsArray());
        Assert.Equal("ctrl+shift+f5", entry!["key"]!.GetValue<string>());
        Assert.Equal("my.command", entry["command"]!.GetValue<string>());
    }

    [Fact]
    public void VsCode_CreatesFileWhenMissing()
    {
        var (ok, _) = _engine.ApplyRealRebind(Item("ide.live.x", "Antigravity", "my.command"), Tokens("Alt", "J"));
        Assert.True(ok);
        string path = Path.Combine(_roots.RoamingAppData, "Antigravity", "User", "keybindings.json");
        Assert.Single(ParseJsonc(File.ReadAllText(path)).AsArray());
    }

    [Theory]
    [InlineData("[ { \"key\": \"ctrl+p\", \"command\": \"a\" ")]   // truncated
    [InlineData("{ \"not\": \"an array\" }")]
    [InlineData("<<<<<<< merge conflict")]
    public void VsCode_UnparseableFileIsLeftUntouched(string broken)
    {
        Write(VsCodePath, broken);
        var (ok, _) = _engine.ApplyRealRebind(Item("ide.live.x", "Code", "my.command"), Tokens("Ctrl", "K"));
        Assert.False(ok);
        Assert.Equal(broken, File.ReadAllText(VsCodePath));
    }

    [Fact]
    public void VsCode_ResetRemovesOnlyThatCommand()
    {
        Write(VsCodePath, """[ { "key": "ctrl+k", "command": "mine" }, { "key": "ctrl+j", "command": "other" } ]""");
        var (ok, _) = _engine.ResetRealRebind(Item("ide.live.x", "Code", "mine"));
        Assert.True(ok);
        var left = Assert.Single(ParseJsonc(File.ReadAllText(VsCodePath)).AsArray());
        Assert.Equal("other", left!["command"]!.GetValue<string>());
    }

    [Fact]
    public void VsCode_ResetLeavesUnparseableFileUntouched()
    {
        Write(VsCodePath, "[ broken");
        var (ok, _) = _engine.ResetRealRebind(Item("ide.live.x", "Code", "mine"));
        Assert.False(ok);
        Assert.Equal("[ broken", File.ReadAllText(VsCodePath));
    }

    // ---- SpaceWin config.toml ----

    private string SpaceWinPath => Path.Combine(_roots.UserProfile, ".config", "spacewin", "config.toml");

    [Fact]
    public void SpaceWin_RewritesBindingAndDisablesDefault()
    {
        Write(SpaceWinPath, "[general]\ngap = 8\n\n[hotkeys.bindings]\n# comment stays\n\"alt+h\" = \"focus left\"\n\"alt+j\" = \"focus down\"\n\n[other]\nx = 1\n");
        var (ok, msg) = _engine.ApplyRealRebind(Item("sw.focus_left"), Tokens("Ctrl", "Alt", "H"));
        Assert.True(ok, msg);
        string text = File.ReadAllText(SpaceWinPath);
        Assert.Contains("\"ctrl+alt+h\" = \"focus left\"", text);
        Assert.Contains("\"alt+h\" = \"none\"", text);
        Assert.Contains("\"alt+j\" = \"focus down\"", text);
        Assert.Contains("# comment stays", text);
        Assert.Contains("[general]", text);
        Assert.Contains("[other]", text);
        // The new lines stay inside [hotkeys.bindings], before [other].
        Assert.True(text.IndexOf("\"ctrl+alt+h\"", StringComparison.Ordinal) < text.IndexOf("[other]", StringComparison.Ordinal));
        Assert.True(File.Exists(SpaceWinPath + ".keysight.bak"));

        var (rok, _) = _engine.ResetRealRebind(Item("sw.focus_left"));
        Assert.True(rok);
        string reset = File.ReadAllText(SpaceWinPath);
        Assert.DoesNotContain("focus left", reset);
        Assert.DoesNotContain("\"alt+h\" = \"none\"", reset);
        Assert.Contains("\"alt+j\" = \"focus down\"", reset);
    }

    [Fact]
    public void SpaceWin_MissingConfigIsNotCreated()
    {
        var (ok, _) = _engine.ApplyRealRebind(Item("sw.focus_left"), Tokens("Ctrl", "Alt", "H"));
        Assert.False(ok);
        Assert.False(File.Exists(SpaceWinPath));
    }

    // ---- Hex settings.json ----

    [Fact]
    public void Hex_WritesNestedCaptureHotkeyAndKeepsOtherSettings()
    {
        string path = Write(Path.Combine(_roots.RoamingAppData, "hex", "settings.json"), """{ "theme": "dark", "capture": { "enabled": true } }""");
        var (ok, msg) = _engine.ApplyRealRebind(Item("hex.annotate"), Tokens("Ctrl", "Shift", "A"));
        Assert.True(ok, msg);
        var root = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal("dark", root["theme"]!.GetValue<string>());
        Assert.True(root["capture"]!["enabled"]!.GetValue<bool>());
        var keys = root["capture"]!["hotkey"]!["keys"]!.AsArray();
        Assert.Equal(3, keys.Count);
        Assert.Equal("A", keys[2]!["label"]!.GetValue<string>());
    }

    [Fact]
    public void Hex_InvalidJsonIsLeftUntouched()
    {
        string path = Write(Path.Combine(_roots.RoamingAppData, "hex", "settings.json"), "{ broken");
        var (ok, _) = _engine.ApplyRealRebind(Item("hex.paste_last"), Tokens("Ctrl", "Shift", "V"));
        Assert.False(ok);
        Assert.Equal("{ broken", File.ReadAllText(path));
    }

    // ---- Windows Terminal settings.json (JSONC) ----

    [Fact]
    public void WindowsTerminal_UpdatesExistingActionInJsonc()
    {
        string path = Write(Path.Combine(_roots.LocalAppData, "Packages", "Microsoft.WindowsTerminal_test", "LocalState", "settings.json"), """
            {
              // comment
              "profiles": { "list": [] },
              "actions": [
                { "command": "find", "id": "Terminal.FindText", "keys": "ctrl+shift+f" },
                { "command": "paste", "id": "Terminal.PasteFromClipboard", "keys": "ctrl+v" },
              ]
            }
            """);
        var (ok, msg) = _engine.ApplyRealRebind(Item("wt.live.find", "WindowsTerminal", "FindText"), Tokens("Ctrl", "Alt", "F"));
        Assert.True(ok, msg);
        var root = JsonNode.Parse(File.ReadAllText(path))!;
        var actions = root["actions"]!.AsArray();
        Assert.Equal("ctrl+alt+f", actions.First(a => a!["id"]!.GetValue<string>() == "Terminal.FindText")!["keys"]!.GetValue<string>());
        Assert.Equal("ctrl+v", actions.First(a => a!["id"]!.GetValue<string>() == "Terminal.PasteFromClipboard")!["keys"]!.GetValue<string>());
        Assert.NotNull(root["profiles"]);
    }

    [Fact]
    public void WindowsTerminal_MissingSettingsFails()
    {
        var (ok, _) = _engine.ApplyRealRebind(Item("wt.live.find", "WindowsTerminal", "FindText"), Tokens("Ctrl", "Alt", "F"));
        Assert.False(ok);
    }

    // ---- PowerToys module settings.json ----

    [Fact]
    public void PowerToys_ReplacesHotkeyValue()
    {
        string path = Write(Path.Combine(_roots.LocalAppData, "Microsoft", "PowerToys", "AlwaysOnTop", "settings.json"),
            """{ "name": "AlwaysOnTop", "properties": { "hotkey": { "value": { "win": true, "ctrl": true, "code": 84 } }, "frame-enabled": { "value": true } } }""");
        var (ok, msg) = _engine.ApplyRealRebind(Item("pt.always_on_top"), Tokens("Win", "Alt", "T"));
        Assert.True(ok, msg);
        var props = JsonNode.Parse(File.ReadAllText(path))!["properties"]!;
        var hk = props["hotkey"]!["value"]!;
        Assert.True(hk["win"]!.GetValue<bool>());
        Assert.True(hk["alt"]!.GetValue<bool>());
        Assert.False(hk["ctrl"]!.GetValue<bool>());
        Assert.Equal(0x54, hk["code"]!.GetValue<int>());
        Assert.True(props["frame-enabled"]!["value"]!.GetValue<bool>());
    }

    // ---- Antigravity CLI keybindings.json ----

    [Fact]
    public void AntigravityCli_WriteAndReset()
    {
        string path = Write(Path.Combine(_roots.UserProfile, ".gemini", "antigravity-cli", "keybindings.json"), """{ "other.command": ["ctrl+o"] }""");
        var (ok, msg) = _engine.ApplyRealRebind(Item("cli.cancel"), Tokens("Ctrl", "Q"));
        Assert.True(ok, msg);
        var root = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal("ctrl+q", root["prompt.cancel"]![0]!.GetValue<string>());
        Assert.Equal("ctrl+o", root["other.command"]![0]!.GetValue<string>());

        Assert.True(_engine.ResetRealRebind(Item("cli.cancel")).Ok);
        root = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Null(root["prompt.cancel"]);
        Assert.NotNull(root["other.command"]);
    }

    [Fact]
    public void AntigravityCli_InvalidJsonIsLeftUntouched()
    {
        string path = Write(Path.Combine(_roots.UserProfile, ".gemini", "antigravity-cli", "keybindings.json"), "{ nope");
        Assert.False(_engine.ApplyRealRebind(Item("cli.cancel"), Tokens("Ctrl", "Q")).Ok);
        Assert.Equal("{ nope", File.ReadAllText(path));
    }

    // ---- Start Menu .lnk hotkey ----

    private string LnkPath => Path.Combine(_roots.RoamingAppData, "Microsoft", "Windows", "Start Menu", "Programs", "Turn Off Display.lnk");

    [Fact]
    public void Lnk_SetsHotkeyBytesOnly()
    {
        var data = new byte[0x60];
        data[0] = 0x4C;
        for (int i = 4; i < data.Length; i++) data[i] = (byte)i;
        Directory.CreateDirectory(Path.GetDirectoryName(LnkPath)!);
        File.WriteAllBytes(LnkPath, data);

        var (ok, msg) = _engine.ApplyRealRebind(Item("sys.display_off"), Tokens("Ctrl", "Alt", "D"));
        Assert.True(ok, msg);
        var after = File.ReadAllBytes(LnkPath);
        Assert.Equal(0x44, after[0x40]);           // VK_D
        Assert.Equal(0x02 | 0x04, after[0x41]);    // HOTKEYF_CONTROL | HOTKEYF_ALT
        for (int i = 0; i < data.Length; i++)
            if (i is not (0x40 or 0x41)) Assert.Equal(data[i], after[i]);
        Assert.Equal(data, File.ReadAllBytes(LnkPath + ".keysight.bak"));
    }

    [Fact]
    public void Lnk_InvalidHeaderIsLeftUntouched()
    {
        var junk = Enumerable.Repeat((byte)0x41, 0x60).ToArray();
        Directory.CreateDirectory(Path.GetDirectoryName(LnkPath)!);
        File.WriteAllBytes(LnkPath, junk);
        Assert.False(_engine.ApplyRealRebind(Item("sys.display_off"), Tokens("Ctrl", "Alt", "D")).Ok);
        Assert.Equal(junk, File.ReadAllBytes(LnkPath));
    }

    // ---- Overlay-only and invalid input ----

    [Fact]
    public void OverlayOnlyItemWritesNothing()
    {
        var (ok, _) = _engine.ApplyRealRebind(Item("some.curated.id", "SomeApp", "Something"), Tokens("Ctrl", "K"));
        Assert.True(ok);
        Assert.Empty(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void ChordWithoutKeyIsRejectedBeforeAnyWrite()
    {
        Write(VsCodePath, "[]");
        var (ok, _) = _engine.ApplyRealRebind(Item("ide.live.x", "Code", "my.command"), Tokens("Ctrl", "Alt"));
        Assert.False(ok);
        Assert.Equal("[]", File.ReadAllText(VsCodePath));
        Assert.False(File.Exists(VsCodePath + ".keysight.bak"));
    }

    [Fact]
    public void FormatPlusChord_IsLowercasePlusJoined()
    {
        var chord = KeyCodeMap.ParseChords(Tokens("Ctrl", "Alt", "Shift", "Win", "K")).Single();
        Assert.Equal("ctrl+alt+shift+win+k", ShortcutRebindEngine.FormatPlusChord(chord));
    }
}
