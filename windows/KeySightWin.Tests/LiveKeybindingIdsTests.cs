using System.IO;
using System.Text.Json;
using KeySightWin.Engine;
using KeySightWin.Models;
using Xunit;

namespace KeySightWin.Tests;

/// <summary>Live keybindings.json ids against spec/live_keybinding_ids.json (also read by the Python and Swift
/// tests), and the one-time move of state off the old positional ids.</summary>
public class LiveKeybindingIdsTests
{
    private static readonly JsonDocument Golden = JsonDocument.Parse(File.ReadAllText(RepoFiles.Find(Path.Combine("spec", "live_keybinding_ids.json"))));

    [Fact]
    public void HashMatchesTheSharedCases()
    {
        foreach (var c in Golden.RootElement.GetProperty("hash_cases").EnumerateArray())
            Assert.Equal(c.GetProperty("fnv1a64").GetString(), LiveKeybindingIds.Fnv1a64Hex(c.GetProperty("text").GetString()!));
    }

    [Fact]
    public void IdsMatchTheSharedCases()
    {
        foreach (var f in Golden.RootElement.GetProperty("files").EnumerateArray())
        {
            var bindings = LiveKeybindingIds.Bindings(f.GetProperty("entries"));
            var ids = LiveKeybindingIds.Ids(f.GetProperty("app_slug").GetString()!, bindings);
            var got = bindings.Select((b, i) => $"{b.Index}={ids[i]}").ToList();
            var want = f.GetProperty("expected").EnumerateArray()
                .Select(e => $"{e.GetProperty("index").GetInt32()}={e.GetProperty("id").GetString()}").ToList();
            Assert.Equal(want, got);
        }
    }

    [Fact]
    public void AppSlugsMatchTheSpec()
    {
        var slugs = Golden.RootElement.GetProperty("app_slugs");
        Assert.Equal(slugs.GetProperty("VS Code").GetString(), LiveKeybindingIds.AppSlug("Code"));
        Assert.Equal(slugs.GetProperty("Antigravity").GetString(), LiveKeybindingIds.AppSlug("Antigravity"));
    }

    private static Dictionary<string, string> IdsByCommand(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var bindings = LiveKeybindingIds.Bindings(doc.RootElement);
        var ids = LiveKeybindingIds.Ids("vscode", bindings);
        return bindings.Select((b, i) => (b.Command, Id: ids[i])).ToDictionary(x => x.Command, x => x.Id);
    }

    [Fact]
    public void EditingOtherLinesOrTheKeyKeepsIds()
    {
        const string before = """
            [ { "key": "ctrl+shift+p", "command": "workbench.action.showCommands" },
              { "key": "ctrl+alt+k", "command": "my.command", "when": "editorFocus" } ]
            """;
        const string after = """
            [ { "key": "ctrl+j", "command": "workbench.action.togglePanel" },
              { "key": "ctrl+shift+p", "command": "workbench.action.showCommands" },
              { "key": "ctrl+alt+j", "command": "my.command", "when": "editorFocus" } ]
            """;
        var a = IdsByCommand(before);
        var b = IdsByCommand(after);
        Assert.Equal(a["workbench.action.showCommands"], b["workbench.action.showCommands"]);
        Assert.Equal(a["my.command"], b["my.command"]);
    }

    [Fact]
    public void RemapMovesPositionalStateOnce()
    {
        var state = new PersistedState
        {
            PinnedIds = new() { "ide.live.code.0", "ide.live.vscode.aaaaaaaaaaaaaaaa", "sys.display_off" },
            MasteredIds = new() { "ide.live.code.1" },
            Overrides = new() { ["ide.live.code.1"] = new() { "Ctrl", "J" } },
            Cards = new() { ["ide.live.code.0"] = new SM2CardState { TotalCorrect = 4 }, ["ide.live.code.9"] = new SM2CardState() },
        };
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ide.live.code.0"] = "ide.live.vscode.aaaaaaaaaaaaaaaa",
            ["ide.live.code.1"] = "ide.live.vscode.bbbbbbbbbbbbbbbb",
        };

        LiveKeybindingIds.RemapLegacyIds(state, map);

        Assert.Equal(new[] { "ide.live.vscode.aaaaaaaaaaaaaaaa", "sys.display_off" }, state.PinnedIds);
        Assert.Equal(new[] { "ide.live.vscode.bbbbbbbbbbbbbbbb" }, state.MasteredIds);
        Assert.Equal(new List<string> { "Ctrl", "J" }, state.Overrides["ide.live.vscode.bbbbbbbbbbbbbbbb"]);
        Assert.Equal(4, state.Cards["ide.live.vscode.aaaaaaaaaaaaaaaa"].TotalCorrect);
        Assert.False(state.Cards.ContainsKey("ide.live.code.0"));
        Assert.True(state.Cards.ContainsKey("ide.live.code.9")); // nothing at that position now: left alone
    }

    [Fact]
    public void Version1StateIsMarkedForTheMigration()
    {
        var st = new PersistedState { SchemaVersion = 1 };
        PersistenceStore.Migrate(st);
        Assert.True(st.PendingLiveIdMigration);
        Assert.Equal(PersistedState.CurrentSchemaVersion, st.SchemaVersion);

        var fresh = new PersistedState();
        PersistenceStore.Migrate(fresh);
        Assert.False(fresh.PendingLiveIdMigration);
    }
}
