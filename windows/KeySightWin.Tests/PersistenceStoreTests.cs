using System.IO;
using KeySightWin.Engine;
using KeySightWin.Models;
using Xunit;

namespace KeySightWin.Tests;

/// <summary>state.json decoding across layouts. Every store here points at a temp file, never the real one.</summary>
public sealed class PersistenceStoreTests : IDisposable
{
    private readonly string _dir = TempDir.Create("keysight-state");

    public void Dispose() => TempDir.Delete(_dir);

    private string StateFile(string sub = "")
    {
        string d = Path.Combine(_dir, sub);
        Directory.CreateDirectory(d);
        return Path.Combine(d, "state.json");
    }

    private const string Version1Fixture = """
        {
          "PinnedIds": ["sys.display_off", "custom.one"],
          "MasteredIds": ["agy.toggle_side_panel"],
          "Overrides": { "pt.fancyzones_editor": ["Win", "Shift", "Z"] },
          "CustomShortcuts": [
            { "Id": "custom.one", "AppId": "layer.custom", "AppName": "Custom", "Title": "One", "Tokens": ["Ctrl", "1"], "Source": "RemovedSourceName" }
          ],
          "Cards": { "sys.display_off": { "Repetitions": 3, "EaseFactor": 2.2, "TotalCorrect": 7 } },
          "Settings": { "HudOpacity": 0.8, "SomeFutureSetting": true },
          "FieldFromAnotherRelease": 42
        }
        """;

    [Fact]
    public void LoadDoesNotCountAsAnActiveDay()
    {
        string path = StateFile();
        File.WriteAllText(path, """{ "DailyStreakDays": 6, "LastActiveDay": "2001-01-01" }""");
        var st = new PersistenceStore(path).Load();
        Assert.Equal(6, st.DailyStreakDays);
        Assert.Equal("2001-01-01", st.LastActiveDay);
    }

    [Fact]
    public void UnversionedLayoutLoadsWithDataIntact()
    {
        string path = StateFile();
        File.WriteAllText(path, Version1Fixture);
        var store = new PersistenceStore(path);
        var st = store.Load();

        Assert.Null(store.LoadNotice);
        Assert.False(store.SaveBlocked);
        Assert.Equal(PersistedState.CurrentSchemaVersion, st.SchemaVersion);
        Assert.Equal(new[] { "sys.display_off", "custom.one" }, st.PinnedIds);
        Assert.Single(st.MasteredIds);
        Assert.Equal(new[] { "Win", "Shift", "Z" }, st.Overrides["pt.fancyzones_editor"]);
        var custom = Assert.Single(st.CustomShortcuts);
        Assert.Equal(ShortcutSource.Custom, custom.Source);
        Assert.Equal(2, custom.Tokens.Count);
        Assert.Equal(3, st.Cards["sys.display_off"].Repetitions);
        Assert.Equal(7, st.Cards["sys.display_off"].TotalCorrect);
        Assert.Equal(0.8, st.Settings.HudOpacity, 9);
        Assert.Equal(nameof(HudScope.ActivePlus), st.Settings.DefaultScope);
    }

    [Fact]
    public void SaveThenLoadRoundTrips()
    {
        string path = StateFile();
        File.WriteAllText(path, Version1Fixture);
        var store = new PersistenceStore(path);
        var st = store.Load();
        st.MasteredIds.Add("new.mastered");
        store.Save(st);

        Assert.Contains($"\"SchemaVersion\": {PersistedState.CurrentSchemaVersion}", File.ReadAllText(path));
        var again = new PersistenceStore(path).Load();
        Assert.Equal(2, again.MasteredIds.Count);
        Assert.Equal(2, again.PinnedIds.Count);
        Assert.Single(again.Cards);
    }

    [Fact]
    public void MissingFileGivesDefaults()
    {
        var st = new PersistenceStore(StateFile()).Load();
        Assert.NotEmpty(st.PinnedIds);
        Assert.Empty(st.Cards);
    }

    [Theory]
    [InlineData("{ \"PinnedIds\": [\"keep.me\"], \"Cards\": { truncated")]
    [InlineData("null")]
    [InlineData("[1, 2, 3]")]
    public void UnreadableFileIsKeptAsideAndNeverOverwritten(string bad)
    {
        string path = StateFile("bad");
        File.WriteAllText(path, bad);
        var store = new PersistenceStore(path);
        var fresh = store.Load();
        store.Save(fresh);

        Assert.NotNull(store.LoadNotice);
        var kept = Directory.GetFiles(Path.GetDirectoryName(path)!, "state.corrupt-*.json");
        Assert.Equal(bad, File.ReadAllText(Assert.Single(kept)));
        Assert.Empty(fresh.Cards);
    }

    [Fact]
    public void NewerLayoutIsCopiedBeforeThisBuildRewritesIt()
    {
        string path = StateFile("newer");
        File.WriteAllText(path, "{ \"SchemaVersion\": 99, \"MasteredIds\": [\"a.b\"], \"Cards\": null }");
        var store = new PersistenceStore(path);
        var st = store.Load();

        Assert.Single(st.MasteredIds);
        Assert.NotNull(st.Cards);
        Assert.NotNull(store.LoadNotice);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!, "state.from-v99-*.json"));
    }

    [Fact]
    public void NullCollectionsAreNormalized()
    {
        string path = StateFile("nulls");
        File.WriteAllText(path, "{ \"PinnedIds\": null, \"Overrides\": { \"x\": null }, \"Cards\": { \"y\": null }, \"CustomShortcuts\": [ null, { \"Id\": \"\" } ], \"Settings\": null }");
        var st = new PersistenceStore(path).Load();
        Assert.NotNull(st.PinnedIds);
        Assert.Empty(st.Overrides);
        Assert.Empty(st.Cards);
        Assert.Empty(st.CustomShortcuts);
        Assert.NotNull(st.Settings);
    }

    [Fact]
    public void Migrate_StampsCurrentVersion()
    {
        var st = new PersistedState { SchemaVersion = 0 };
        PersistenceStore.Migrate(st);
        Assert.Equal(PersistedState.CurrentSchemaVersion, st.SchemaVersion);
    }

    [Fact]
    public void BuiltInFixtureSelfCheckPasses()
    {
        Assert.True(PersistenceStore.RunFixtureSelfCheck(out var detail), detail);
    }

    [Fact]
    public void UsageRetention_ClearsStalePassiveDataAndKeepsDrillProgress()
    {
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var state = new PersistedState();
        state.MasteredIds.Add("old.use");
        state.Cards["old.use"] = new SM2CardState { RealWorldUses = 9, LastUsedUtc = now.AddDays(-91), TotalCorrect = 4, Repetitions = 2 };
        state.Cards["recent.use"] = new SM2CardState { RealWorldUses = 3, LastUsedUtc = now.AddDays(-10) };
        state.Cards["old.miss"] = new SM2CardState { MouseMisses = 2, LastMissUtc = now.AddDays(-120), TotalWrong = 1 };
        state.Cards["legacy.miss"] = new SM2CardState { MouseMisses = 5 };
        state.Cards["missed.com.example.app.sha256-0123456789abcdef"] = new SM2CardState { MouseMisses = 1, LastMissUtc = now.AddDays(-100) };

        int changed = PersistenceStore.ApplyUsageRetention(state, now);

        Assert.Equal(4, changed);
        var oldUse = state.Cards["old.use"];
        Assert.Equal(0, oldUse.RealWorldUses);
        Assert.Null(oldUse.LastUsedUtc);
        Assert.Equal(4, oldUse.TotalCorrect);
        Assert.Equal(2, oldUse.Repetitions);
        Assert.Contains("old.use", state.MasteredIds);
        Assert.Equal(3, state.Cards["recent.use"].RealWorldUses);
        Assert.Equal(0, state.Cards["old.miss"].MouseMisses);
        Assert.Equal(1, state.Cards["old.miss"].TotalWrong);
        Assert.Equal(5, state.Cards["legacy.miss"].MouseMisses);
        Assert.Equal(now, state.Cards["legacy.miss"].LastMissUtc);
        Assert.False(state.Cards.ContainsKey("missed.com.example.app.sha256-0123456789abcdef"));

        Assert.Equal(0, PersistenceStore.ApplyUsageRetention(state, now));
    }

    [Fact]
    public void UsageRetention_RunsWhenStateIsLoaded()
    {
        string path = StateFile("retention");
        string stale = DateTime.UtcNow.AddDays(-(PersistenceStore.UsageRetentionDays + 5)).ToString("o");
        File.WriteAllText(path, "{\"SchemaVersion\":1,\"Cards\":{\"a\":{\"RealWorldUses\":7,\"LastUsedUtc\":\"" + stale + "\"}}}");
        var loaded = new PersistenceStore(path).Load();
        Assert.Equal(0, loaded.Cards["a"].RealWorldUses);
        Assert.Null(loaded.Cards["a"].LastUsedUtc);
    }

    [Fact]
    public void OlderSnapshotNeverOverwritesANewerSave()
    {
        string path = StateFile("order");
        var store = new PersistenceStore(path);
        var state = new PersistedState();
        state.PinnedIds.Add("old.pin");
        string staleJson = store.SerializeState(state);
        long staleVersion = store.ReserveStateVersion();   // debounced save serialized first...
        state.PinnedIds.Add("new.pin");
        store.Save(state);                                  // ...a synchronous save lands first
        Assert.False(store.SaveRawJson(staleJson, staleVersion));
        Assert.Contains("new.pin", new PersistenceStore(path).Load().PinnedIds);
        Assert.True(store.SaveRawJson(store.SerializeState(state), store.ReserveStateVersion()));
    }
}
