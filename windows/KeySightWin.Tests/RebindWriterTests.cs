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
        var bak = Assert.Single(RebindFiles.ListBackups(VsCodePath));
        Assert.Equal(original, File.ReadAllText(bak));
    }

    [Fact]
    public void VsCode_WritesAKeySequenceWhole()
    {
        Write(VsCodePath, "[]");
        var (ok, msg) = _engine.ApplyRealRebind(Item("ide.live.x", "Code", "my.command"), Tokens("Ctrl", "K", "then", "Ctrl", "S"));
        Assert.True(ok, msg);
        var entry = Assert.Single(ParseJsonc(File.ReadAllText(VsCodePath)).AsArray());
        Assert.Equal("ctrl+k ctrl+s", entry!["key"]!.GetValue<string>());

        Assert.True(_engine.ApplyRealRebind(Item("ide.live.x", "Code", "my.command"), Tokens("Ctrl", "K", "then", "V")).Ok);
        entry = Assert.Single(ParseJsonc(File.ReadAllText(VsCodePath)).AsArray());
        Assert.Equal("ctrl+k v", entry!["key"]!.GetValue<string>());
    }

    [Fact]
    public void VsCode_RefusesASequenceWithAnEmptyStep()
    {
        Write(VsCodePath, "[]");
        var (ok, _) = _engine.ApplyRealRebind(Item("ide.live.x", "Code", "my.command"), Tokens("Ctrl", "K", "then", "Ctrl"));
        Assert.False(ok);
        Assert.Equal("[]", File.ReadAllText(VsCodePath));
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
        Assert.Empty(RebindFiles.ListBackups(VsCodePath));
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

    [Fact]
    public void VsCode_EditKeepsCommentsAndFormattingByteForByte()
    {
        const string original = "// Place your key bindings in this file to override the defaults\r\n[\r\n    {\r\n        \"key\": \"ctrl+p\", // old\r\n        \"command\": \"workbench.action.quickOpen\"\r\n    },\r\n    /* keep */ { \"key\": \"ctrl+t\", \"command\": \"other\" }\r\n]\r\n";
        Write(VsCodePath, original);
        var (ok, msg) = _engine.ApplyRealRebind(Item("ide.live.q", "Code", "workbench.action.quickOpen"), Tokens("Ctrl", "Shift", "K"));
        Assert.True(ok, msg);
        Assert.Equal(original.Replace("\"ctrl+p\"", "\"ctrl+shift+k\""), File.ReadAllText(VsCodePath));
    }

    [Fact]
    public void VsCode_AppendKeepsCommentsAndIndentation()
    {
        const string original = "// header\n[\n    { \"key\": \"ctrl+t\", \"command\": \"other\" } // note\n]\n";
        Write(VsCodePath, original);
        Assert.True(_engine.ApplyRealRebind(Item("ide.live.x", "Code", "my.command"), Tokens("Ctrl", "Alt", "J")).Ok);
        Assert.Equal("// header\n[\n    { \"key\": \"ctrl+t\", \"command\": \"other\" }, // note\n    { \"key\": \"ctrl+alt+j\", \"command\": \"my.command\" }\n]\n",
            File.ReadAllText(VsCodePath));
    }

    [Fact]
    public void VsCode_CommentOnlyFileCountsAsEmpty()
    {
        Write(VsCodePath, "// Place your key bindings in this file\n");
        Assert.True(_engine.ApplyRealRebind(Item("ide.live.x", "Code", "my.command"), Tokens("Ctrl", "K")).Ok);
        string text = File.ReadAllText(VsCodePath);
        Assert.StartsWith("// Place your key bindings in this file\n", text);
        var entry = Assert.Single(ParseJsonc(text).AsArray());
        Assert.Equal("my.command", entry!["command"]!.GetValue<string>());
    }

    [Fact]
    public void VsCode_ResetKeepsComments()
    {
        Write(VsCodePath, "[\n    // mine\n    { \"key\": \"ctrl+k\", \"command\": \"mine\" },\n    { \"key\": \"ctrl+j\", \"command\": \"other\" } // other\n]\n");
        Assert.True(_engine.ResetRealRebind(Item("ide.live.x", "Code", "mine")).Ok);
        Assert.Equal("[\n    // mine\n    { \"key\": \"ctrl+j\", \"command\": \"other\" } // other\n]\n", File.ReadAllText(VsCodePath));
    }

    [Fact]
    public void VsCode_KeepsUtf8ByteOrderMark()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(VsCodePath)!);
        File.WriteAllText(VsCodePath, "[ { \"key\": \"ctrl+k\", \"command\": \"mine\" } ]", new System.Text.UTF8Encoding(true));
        Assert.True(_engine.ApplyRealRebind(Item("ide.live.x", "Code", "mine"), Tokens("Ctrl", "J")).Ok);
        var bytes = File.ReadAllBytes(VsCodePath);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
        Assert.Contains("ctrl+j", File.ReadAllText(VsCodePath));
    }

    [Fact]
    public void Backups_AreTimestampedAndOnlyTheNewestFiveAreKept()
    {
        Write(VsCodePath, "[]");
        for (int i = 0; i < 8; i++)
            Assert.True(_engine.ApplyRealRebind(Item("ide.live.x", "Code", "my.command"), Tokens("Ctrl", ((char)('A' + i)).ToString())).Ok);
        var baks = RebindFiles.ListBackups(VsCodePath);
        Assert.Equal(RebindFiles.BackupsKept, baks.Count);
        Assert.All(baks, b => Assert.Matches(@"keybindings\.json\.keysight\.\d{8}-\d{6}-\d{3}(-\d+)?\.bak$", b));
        // The newest backup holds the state just before the last edit (ctrl+g), not the original.
        Assert.Contains("ctrl+g", File.ReadAllText(baks[^1]));
        Assert.Contains("ctrl+h", File.ReadAllText(VsCodePath));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(VsCodePath)!, "*.tmp"));
    }

    [Fact]
    public void Backup_SameMillisecondDoesNotOverwrite()
    {
        string path = Write(Path.Combine(_root, "same", "f.json"), "1");
        var now = new DateTime(2026, 1, 2, 3, 4, 5, 6);
        string a = RebindFiles.Backup(path, now: now);
        File.WriteAllText(path, "2");
        string b = RebindFiles.Backup(path, now: now);
        Assert.NotEqual(a, b);
        Assert.Equal("1", File.ReadAllText(a));
        Assert.Equal("2", File.ReadAllText(b));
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
        Assert.Single(RebindFiles.ListBackups(SpaceWinPath));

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
        string text = File.ReadAllText(path);
        Assert.Contains("// comment", text);
        var root = ParseJsonc(text);
        var actions = root["actions"]!.AsArray();
        Assert.Equal("ctrl+alt+f", actions.First(a => a!["id"]!.GetValue<string>() == "Terminal.FindText")!["keys"]!.GetValue<string>());
        Assert.Equal("ctrl+v", actions.First(a => a!["id"]!.GetValue<string>() == "Terminal.PasteFromClipboard")!["keys"]!.GetValue<string>());
        Assert.NotNull(root["profiles"]);
    }

    private string WtPath => Path.Combine(_roots.LocalAppData, "Packages", "Microsoft.WindowsTerminal_test", "LocalState", "settings.json");

    private static ShortcutItem WtItem(string title, string target) =>
        new() { Id = "wt.live." + title.ToLowerInvariant(), AppId = "WindowsTerminal", AppName = "Windows Terminal", Title = title, RebindTarget = target };

    [Fact]
    public void WindowsTerminal_ObjectCommandIsUpdatedInPlaceWithCommentsKept()
    {
        const string original = """
            {
                // Windows Terminal ships this file with comments
                "actions": [
                    // split
                    { "command": { "action": "splitPane", "split": "auto", "splitMode": "duplicate" }, "keys": "alt+shift+d" },
                    { "command": "paste", "keys": "ctrl+v" }
                ]
            }
            """;
        Write(WtPath, original);
        var (ok, msg) = _engine.ApplyRealRebind(
            WtItem("splitPane (split: auto, splitMode: duplicate)", "command:{ \"action\": \"splitPane\", \"split\": \"auto\", \"splitMode\": \"duplicate\" }"),
            Tokens("Ctrl", "Alt", "D"));
        Assert.True(ok, msg);
        Assert.Equal(original.Replace("\"alt+shift+d\"", "\"ctrl+alt+d\""), File.ReadAllText(WtPath));
    }

    [Fact]
    public void WindowsTerminal_ModernIdUpdatesOnlyTheKeybindingEntry()
    {
        const string original = """
            {
                "actions": [ { "command": { "action": "copy", "singleLine": false }, "id": "User.copy.644BA8F2" } ],
                "keybindings": [ { "id": "User.copy.644BA8F2", "keys": "ctrl+c" } ]
            }
            """;
        Write(WtPath, original);
        Assert.True(_engine.ApplyRealRebind(WtItem("User.copy.644BA8F2", "id:User.copy.644BA8F2"), Tokens("Ctrl", "Shift", "C")).Ok);
        Assert.Equal(original.Replace("\"ctrl+c\"", "\"ctrl+shift+c\""), File.ReadAllText(WtPath));
    }

    [Fact]
    public void WindowsTerminal_MissingBindingIsAppendedToKeybindings()
    {
        Write(WtPath, "{\n    // c\n    \"keybindings\": []\n}\n");
        Assert.True(_engine.ApplyRealRebind(WtItem("User.find", "id:User.find"), Tokens("Ctrl", "Alt", "F")).Ok);
        Assert.Equal("{\n    // c\n    \"keybindings\": [\n        { \"id\": \"User.find\", \"keys\": \"ctrl+alt+f\" }\n    ]\n}\n", File.ReadAllText(WtPath));
    }

    [Fact]
    public void WindowsTerminal_UnparseableSettingsAreLeftUntouched()
    {
        Write(WtPath, "{ \"actions\": [ ");
        Assert.False(_engine.ApplyRealRebind(WtItem("User.find", "id:User.find"), Tokens("Ctrl", "Alt", "F")).Ok);
        Assert.Equal("{ \"actions\": [ ", File.ReadAllText(WtPath));
        Assert.Empty(RebindFiles.ListBackups(WtPath));
    }

    [Fact]
    public void WindowsTerminal_ParserTitlesObjectCommandsReadably()
    {
        using var doc = System.Text.Json.JsonDocument.Parse("""{ "action": "splitPane", "split": "auto", "size": 0.5 }""");
        Assert.Equal("splitPane (split: auto, size: 0.5)", LiveConfigParser.DescribeWindowsTerminalCommand(doc.RootElement));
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

    [Fact]
    public void Hex_DoesNotEscapePlusOrNonAscii()
    {
        string path = Write(Path.Combine(_roots.RoamingAppData, "hex", "settings.json"), """{ "note": "ctrl+k → é" }""");
        Assert.True(_engine.ApplyRealRebind(Item("hex.paste_last"), Tokens("Ctrl", "Shift", "V")).Ok);
        string text = File.ReadAllText(path);
        Assert.Contains("ctrl+k → é", text);
        Assert.DoesNotContain("\\u002B", text);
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
    public void AntigravityCli_KeepsCommentsOnWriteAndReset()
    {
        string path = Write(Path.Combine(_roots.UserProfile, ".gemini", "antigravity-cli", "keybindings.json"),
            "{\n    // mine\n    \"other.command\": [\"ctrl+o\"]\n}\n");
        Assert.True(_engine.ApplyRealRebind(Item("cli.cancel"), Tokens("Ctrl", "Q")).Ok);
        Assert.Equal("{\n    // mine\n    \"other.command\": [\"ctrl+o\"],\n    \"prompt.cancel\": [\"ctrl+q\"]\n}\n", File.ReadAllText(path));
        Assert.True(_engine.ResetRealRebind(Item("cli.cancel")).Ok);
        Assert.Equal("{\n    // mine\n    \"other.command\": [\"ctrl+o\"]\n}\n", File.ReadAllText(path));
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
        Assert.Equal(data, File.ReadAllBytes(Assert.Single(RebindFiles.ListBackups(LnkPath))));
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
        Assert.Empty(RebindFiles.ListBackups(VsCodePath));
    }

    [Theory]
    [InlineData(ShortcutRebindEngine.ChordKeyStyle.VsCode, new[] { "Ctrl", "Up" }, "ctrl+up")]
    [InlineData(ShortcutRebindEngine.ChordKeyStyle.VsCode, new[] { "Alt", "Backspace" }, "alt+backspace")]
    [InlineData(ShortcutRebindEngine.ChordKeyStyle.VsCode, new[] { "Ctrl", "Esc" }, "ctrl+escape")]
    [InlineData(ShortcutRebindEngine.ChordKeyStyle.VsCode, new[] { "Ctrl", "PgDn" }, "ctrl+pagedown")]
    [InlineData(ShortcutRebindEngine.ChordKeyStyle.VsCode, new[] { "Ctrl", "KP1" }, "ctrl+numpad1")]
    [InlineData(ShortcutRebindEngine.ChordKeyStyle.VsCode, new[] { "Ctrl", "+" }, "ctrl+shift+=")]
    [InlineData(ShortcutRebindEngine.ChordKeyStyle.VsCode, new[] { "Ctrl", "Shift", "[" }, "ctrl+shift+[")]
    [InlineData(ShortcutRebindEngine.ChordKeyStyle.WindowsTerminal, new[] { "Ctrl", "Left" }, "ctrl+left")]
    [InlineData(ShortcutRebindEngine.ChordKeyStyle.WindowsTerminal, new[] { "Ctrl", "Esc" }, "ctrl+esc")]
    [InlineData(ShortcutRebindEngine.ChordKeyStyle.WindowsTerminal, new[] { "Ctrl", "Shift", "PgUp" }, "ctrl+shift+pgup")]
    [InlineData(ShortcutRebindEngine.ChordKeyStyle.WindowsTerminal, new[] { "Ctrl", "KP1" }, "ctrl+numpad_1")]
    [InlineData(ShortcutRebindEngine.ChordKeyStyle.WindowsTerminal, new[] { "Ctrl", "F20" }, "ctrl+f20")]
    public void FormatChordFor_UsesTheTargetsKeyNames(ShortcutRebindEngine.ChordKeyStyle style, string[] tokens, string expected)
    {
        var chord = KeyCodeMap.ParseChords(tokens.ToList()).Single();
        Assert.Equal(expected, ShortcutRebindEngine.FormatChordFor(chord, style));
    }

    [Theory]
    [InlineData(ShortcutRebindEngine.ChordKeyStyle.VsCode, "F20")]
    [InlineData(ShortcutRebindEngine.ChordKeyStyle.WindowsTerminal, "Caps")]
    [InlineData(ShortcutRebindEngine.ChordKeyStyle.VsCode, "Mute")]
    public void FormatChordFor_RejectsKeysTheTargetCannotName(ShortcutRebindEngine.ChordKeyStyle style, string key)
    {
        var chord = KeyCodeMap.ParseChords(Tokens("Ctrl", key)).Single();
        Assert.Null(ShortcutRebindEngine.FormatChordFor(chord, style));
    }

    [Fact]
    public void VsCode_ArrowRebindWritesUpNotGlyph()
    {
        Write(VsCodePath, "[]");
        Assert.True(_engine.ApplyRealRebind(Item("ide.live.x", "Code", "my.command"), Tokens("Ctrl", "Alt", "Up")).Ok);
        Assert.Equal("ctrl+alt+up", Assert.Single(ParseJsonc(File.ReadAllText(VsCodePath)).AsArray())!["key"]!.GetValue<string>());
    }

    [Fact]
    public void VsCode_UnnameableKeyIsRefusedBeforeAnyWrite()
    {
        Write(VsCodePath, "[]");
        Assert.False(_engine.ApplyRealRebind(Item("ide.live.x", "Code", "my.command"), Tokens("Ctrl", "F20")).Ok);
        Assert.Equal("[]", File.ReadAllText(VsCodePath));
        Assert.Empty(RebindFiles.ListBackups(VsCodePath));
    }

    [Fact]
    public void WindowsTerminal_PageUpIsWrittenAsPgup()
    {
        Write(WtPath, "{ \"keybindings\": [ { \"id\": \"User.x\", \"keys\": \"ctrl+k\" } ] }");
        Assert.True(_engine.ApplyRealRebind(WtItem("User.x", "id:User.x"), Tokens("Ctrl", "Shift", "PgUp")).Ok);
        Assert.Contains("\"ctrl+shift+pgup\"", File.ReadAllText(WtPath));
    }

    [Fact]
    public void FormatPlusChord_IsLowercasePlusJoined()
    {
        var chord = KeyCodeMap.ParseChords(Tokens("Ctrl", "Alt", "Shift", "Win", "K")).Single();
        Assert.Equal("ctrl+alt+shift+win+k", ShortcutRebindEngine.FormatPlusChord(chord));
    }
}
