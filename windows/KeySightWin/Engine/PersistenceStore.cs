using System.IO;
using System.Text.Json;
using KeySightWin.Models;

namespace KeySightWin.Engine;

public sealed class PersistenceStore
{
    public static readonly string DataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "KeySightWin");

    public static readonly string StatePath = Path.Combine(DataDir, "state.json");
    public static readonly string StatusPath = Path.Combine(DataDir, "keysightwin-status.json");
    public static readonly string LogPath = Path.Combine(DataDir, "keysightwin.log");

    public static readonly string ShortcutCoachStatePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".gemini", "antigravity", "plugin_data", "shortcut-coach", "state.json");

    private static readonly object LogLock = new();
    private const long MaxLogBytes = 512 * 1024;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _statePath;
    private readonly bool _isDefaultStore;
    private volatile bool _saveBlocked;

    /// <param name="statePath">Alternative state file (fixtures and tests). The default is <see cref="StatePath"/>.</param>
    public PersistenceStore(string? statePath = null)
    {
        _statePath = statePath ?? StatePath;
        _isDefaultStore = statePath == null;
    }

    /// <summary>Set by <see cref="Load"/> when the saved state could not be used as-is: what happened and
    /// where the original file was kept. Null after a normal load.</summary>
    public string? LoadNotice { get; private set; }

    /// <summary>True when the unreadable state file could not be moved aside. Nothing is written over it
    /// for the rest of this session.</summary>
    public bool SaveBlocked => _saveBlocked;

    public PersistedState Load()
    {
        LoadNotice = null;
        _saveBlocked = false;
        try { Directory.CreateDirectory(Path.GetDirectoryName(_statePath) ?? DataDir); } catch { }

        if (!File.Exists(_statePath))
        {
            var fresh = new PersistedState();
            if (_isDefaultStore) ImportFromShortcutCoachIfPresent(fresh);
            UpdateDailyStreak(fresh);
            return fresh;
        }

        string text;
        try
        {
            text = File.ReadAllText(_statePath);
        }
        catch (Exception ex)
        {
            // The file exists but cannot be read right now (locked, access denied). It may be intact,
            // so it is neither moved nor overwritten.
            _saveBlocked = true;
            LoadNotice = $"Your saved KeySight progress could not be read ({ex.Message}). Starting with defaults; nothing will be saved this session so the file stays untouched: {_statePath}";
            LogStore("PersistenceStore: " + LoadNotice);
            return FreshFallback();
        }

        string reason;
        try
        {
            var loaded = JsonSerializer.Deserialize<PersistedState>(text, JsonOpts);
            if (loaded != null)
            {
                Normalize(loaded);
                if (loaded.SchemaVersion > PersistedState.CurrentSchemaVersion)
                    KeepCopyOfNewerState(loaded.SchemaVersion);
                Migrate(loaded);
                ApplyUsageRetention(loaded, DateTime.UtcNow);
                UpdateDailyStreak(loaded);
                return loaded;
            }
            reason = "it does not contain a state object";
        }
        catch (Exception ex)
        {
            reason = ex.Message;
        }

        // Unreadable content: keep the original under another name instead of overwriting it on the next save.
        string? kept = MoveAside(_statePath, "corrupt");
        if (kept != null)
        {
            LoadNotice = $"Your saved KeySight progress could not be read and was kept as {Path.GetFileName(kept)} in {Path.GetDirectoryName(kept)}. Starting with defaults.";
        }
        else
        {
            _saveBlocked = true;
            LoadNotice = $"Your saved KeySight progress could not be read and could not be moved aside. Starting with defaults; nothing will be saved this session so the file stays untouched: {_statePath}";
        }
        LogStore($"PersistenceStore: state file unreadable ({reason}). {LoadNotice}");
        return FreshFallback();
    }

    /// <summary>Fixture stores stay out of the real log file.</summary>
    private void LogStore(string msg)
    {
        if (_isDefaultStore) Log(msg);
    }

    private static PersistedState FreshFallback()
    {
        var fallback = new PersistedState();
        UpdateDailyStreak(fallback);
        return fallback;
    }

    /// <summary>Upgrades a decoded state to <see cref="PersistedState.CurrentSchemaVersion"/>, one version at a time.</summary>
    internal static void Migrate(PersistedState state)
    {
        // Version 1 is the first versioned layout; a missing or invalid version means version 1.
        if (state.SchemaVersion < 1) state.SchemaVersion = 1;
        if (state.SchemaVersion == 1)
        {
            // Live keybindings.json items had positional ids; the controller moves their entries to the stable ids
            // once it has parsed the files (LiveKeybindingIds.RemapLegacyIds).
            state.PendingLiveIdMigration = true;
            state.SchemaVersion = 2;
        }
        // Future layouts: if (state.SchemaVersion == 2) { ...convert...; state.SchemaVersion = 3; }
        state.SchemaVersion = PersistedState.CurrentSchemaVersion;
    }

    /// <summary>Passive usage data (live-use and mouse-miss counters and their timestamps) is kept this many days.</summary>
    public const int UsageRetentionDays = 90;

    /// <summary>
    /// Expires passive usage tracking: live-use counts last used more than <paramref name="days"/> ago and
    /// mouse-miss counts last seen that long ago are cleared, and mouse-coach "missed.*" cards with nothing left
    /// are removed. Drill progress (SM-2 schedule, totals, reaction times), mastery and pins are kept.
    /// A miss count from an older version without a timestamp starts its clock now. Returns the cards changed.
    /// </summary>
    internal static int ApplyUsageRetention(PersistedState state, DateTime nowUtc, int days = UsageRetentionDays)
    {
        if (days <= 0 || state.Cards == null) return 0;
        DateTime cutoff = nowUtc.AddDays(-days);
        int changed = 0;
        foreach (var (id, card) in state.Cards.ToList())
        {
            if (card == null) continue;
            bool touched = false;
            if (card.LastUsedUtc is DateTime used && used < cutoff)
            {
                card.RealWorldUses = 0;
                card.LastUsedUtc = null;
                touched = true;
            }
            if (card.MouseMisses > 0 && card.LastMissUtc == null)
            {
                card.LastMissUtc = nowUtc;
                touched = true;
            }
            else if (card.MouseMisses > 0 && card.LastMissUtc < cutoff)
            {
                card.MouseMisses = 0;
                card.LastMissUtc = null;
                touched = true;
            }
            if (id.StartsWith("missed.", StringComparison.Ordinal) && card.RealWorldUses == 0 && card.MouseMisses == 0
                && card.TotalCorrect == 0 && card.TotalWrong == 0)
            {
                state.Cards.Remove(id);
                touched = true;
            }
            if (touched) changed++;
        }
        return changed;
    }

    /// <summary>Replaces explicit JSON nulls with the defaults the rest of the app relies on.</summary>
    internal static void Normalize(PersistedState state)
    {
        state.PinnedIds ??= new();
        state.MasteredIds ??= new();
        state.Overrides ??= new();
        state.CustomShortcuts ??= new();
        state.Cards ??= new();
        state.Settings ??= new();
        state.LastActiveDay ??= "";
        state.Settings.DefaultScope ??= nameof(HudScope.ActivePlus);
        state.PinnedIds.RemoveAll(id => id == null);
        state.MasteredIds.RemoveAll(id => id == null);
        state.CustomShortcuts.RemoveAll(c => c == null || string.IsNullOrWhiteSpace(c.Id));
        foreach (var c in state.CustomShortcuts)
        {
            c.DefaultTokens ??= new();
            c.Keywords ??= new();
        }
        foreach (var key in state.Cards.Where(kv => kv.Value == null).Select(kv => kv.Key).ToList())
            state.Cards.Remove(key);
        foreach (var key in state.Overrides.Where(kv => kv.Value == null).Select(kv => kv.Key).ToList())
            state.Overrides.Remove(key);
    }

    /// <summary>A newer KeySight wrote this file. This build saves only the fields it knows, so the
    /// original is copied first.</summary>
    private void KeepCopyOfNewerState(int foundVersion)
    {
        try
        {
            string dir = Path.GetDirectoryName(_statePath) ?? DataDir;
            string copy = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(_statePath)}.from-v{foundVersion}-{DateTime.Now:yyyyMMdd-HHmmss}{Path.GetExtension(_statePath)}");
            SafeFile.EnsureNotRedirected(copy);
            File.Copy(_statePath, copy, overwrite: true);
            LoadNotice = $"Your saved KeySight progress was written by a newer version (layout {foundVersion}). A copy was kept as {Path.GetFileName(copy)} in {dir}.";
            LogStore("PersistenceStore: " + LoadNotice);
        }
        catch (Exception ex)
        {
            LogStore($"PersistenceStore: could not copy newer-version state file: {ex.Message}");
        }
    }

    /// <summary>Renames <paramref name="path"/> to <c>name.label-timestamp.ext</c> beside it (copy as a fallback).
    /// Returns the new path, or null when the file could not be preserved under another name.</summary>
    private static string? MoveAside(string path, string label)
    {
        string dir = Path.GetDirectoryName(path) ?? DataDir;
        string target = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(path)}.{label}-{DateTime.Now:yyyyMMdd-HHmmss}{Path.GetExtension(path)}");
        try
        {
            File.Move(path, target, overwrite: true);
            return target;
        }
        catch { }
        try
        {
            SafeFile.EnsureNotRedirected(target);
            File.Copy(path, target, overwrite: true);
            return target;
        }
        catch { }
        return null;
    }

    private static void UpdateDailyStreak(PersistedState state)
    {
        string today = DateTime.Now.ToString("yyyy-MM-dd");
        if (string.IsNullOrEmpty(state.LastActiveDay))
        {
            state.LastActiveDay = today;
            state.DailyStreakDays = Math.Max(1, state.DailyStreakDays);
        }
        else if (state.LastActiveDay != today)
        {
            string yesterday = DateTime.Now.AddDays(-1).ToString("yyyy-MM-dd");
            state.DailyStreakDays = state.LastActiveDay == yesterday ? state.DailyStreakDays + 1 : 1;
            state.LastActiveDay = today;
        }
    }

    private static void ImportFromShortcutCoachIfPresent(PersistedState state)
    {
        if (!File.Exists(ShortcutCoachStatePath)) return;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(ShortcutCoachStatePath));
            if (!doc.RootElement.TryGetProperty("mastered", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return;
            var idMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["app.search_conversations"] = "agy.search_conversations",
                ["app.toggle_side_panel"] = "agy.toggle_side_panel",
                ["app.toggle_overview"] = "agy.toggle_overview",
                ["app.focus_or_quote"] = "agy.focus_or_quote",
                ["app.prev_next_conversation"] = "agy.prev_next_conversation"
            };
            foreach (var el in arr.EnumerateArray())
            {
                string? rawId = el.GetString();
                if (string.IsNullOrWhiteSpace(rawId)) continue;
                string mapped = idMap.TryGetValue(rawId, out var m) ? m : rawId;
                if (!state.MasteredIds.Contains(mapped))
                    state.MasteredIds.Add(mapped);
            }
        }
        catch { }
    }

    private readonly object _saveLock = new();
    // Save ordering: each snapshot takes the next number when it is serialized, and a write is skipped when a
    // newer snapshot has already reached disk, so a debounced background save never lands over a newer one.
    private long _nextStateVersion;
    private long _lastWrittenStateVersion; // guarded by _saveLock

    public void Save(PersistedState state)
    {
        try
        {
            string json = JsonSerializer.Serialize(state, JsonOpts);
            SaveRawJson(json, ReserveStateVersion());
        }
        catch { }
    }

    /// <summary>The order number for a snapshot serialized now. Take it on the thread that serialized the
    /// state, before handing the JSON to another thread.</summary>
    public long ReserveStateVersion() => Interlocked.Increment(ref _nextStateVersion);

    /// <summary>Writes serialized state. With a <paramref name="version"/> (from <see cref="ReserveStateVersion"/>),
    /// the write is skipped when a newer snapshot was already written. Returns true when the JSON reached disk.</summary>
    public bool SaveRawJson(string json, long? version = null)
    {
        if (_saveBlocked) return false;
        lock (_saveLock)
        {
            if (version is long v)
            {
                if (v <= _lastWrittenStateVersion) return false;
                _lastWrittenStateVersion = v;
            }
            try
            {
                SafeFile.WriteAllTextAtomic(_statePath, json);
                return true;
            }
            catch { return false; }
        }
    }

    public string SerializeState(PersistedState state) => JsonSerializer.Serialize(state, JsonOpts);

    /// <summary>
    /// Fixture check used by --self-test. Works only inside a throwaway temp folder: an old-layout file
    /// must load with its data intact, and an unreadable file must be kept under another name and survive
    /// the next save.
    /// </summary>
    public static bool RunFixtureSelfCheck(out string detail)
    {
        string dir = Path.Combine(Path.GetTempPath(), "keysightwin-state-selfcheck-" + Guid.NewGuid().ToString("N"));
        var problems = new List<string>();
        try
        {
            Directory.CreateDirectory(dir);

            // 1. Layout from before SchemaVersion existed: missing fields, an unknown source name, an extra field.
            string v1Path = Path.Combine(dir, "state.json");
            File.WriteAllText(v1Path, """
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
                """);
            if (JsonSerializer.Deserialize<PersistedState>(File.ReadAllText(v1Path), JsonOpts)?.SchemaVersion != 1)
                problems.Add("missing SchemaVersion not read as version 1");
            var store = new PersistenceStore(v1Path);
            var old = store.Load();
            if (store.LoadNotice != null) problems.Add("old layout raised a notice");
            if (old.SchemaVersion != PersistedState.CurrentSchemaVersion) problems.Add("schema version not stamped");
            if (!old.PendingLiveIdMigration) problems.Add("version 1 file not marked for the live id migration");
            if (old.PinnedIds.Count != 2 || old.MasteredIds.Count != 1 || !old.Overrides.ContainsKey("pt.fancyzones_editor")) problems.Add("pins/mastered/overrides lost");
            if (old.CustomShortcuts.Count != 1 || old.CustomShortcuts[0].Source != ShortcutSource.Custom || old.CustomShortcuts[0].Tokens.Count != 2) problems.Add("custom shortcut lost");
            if (!old.Cards.TryGetValue("sys.display_off", out var card) || card.Repetitions != 3 || card.TotalCorrect != 7) problems.Add("card lost");
            if (Math.Abs(old.Settings.HudOpacity - 0.8) > 1e-9 || old.Settings.DefaultScope != nameof(HudScope.ActivePlus)) problems.Add("settings defaults wrong");
            store.Save(old);
            var again = new PersistenceStore(v1Path).Load();
            if (again.PinnedIds.Count != 2 || again.Cards.Count != 1 || !File.ReadAllText(v1Path).Contains($"\"SchemaVersion\": {PersistedState.CurrentSchemaVersion}")) problems.Add("round trip failed");

            // 2. Unreadable file: kept under another name, never overwritten.
            string badPath = Path.Combine(dir, "bad", "state.json");
            Directory.CreateDirectory(Path.GetDirectoryName(badPath)!);
            const string badText = "{ \"PinnedIds\": [\"keep.me\"], \"Cards\": { truncated";
            File.WriteAllText(badPath, badText);
            var badStore = new PersistenceStore(badPath);
            var fresh = badStore.Load();
            badStore.Save(fresh);
            var kept = Directory.GetFiles(Path.GetDirectoryName(badPath)!, "state.corrupt-*.json");
            if (badStore.LoadNotice == null) problems.Add("no notice for unreadable file");
            if (kept.Length != 1 || File.ReadAllText(kept[0]) != badText) problems.Add("unreadable file not preserved");
            if (fresh.PinnedIds.Count == 0 || fresh.Cards.Count != 0) problems.Add("fallback state not default");

            // 3. JSON null where an object is expected counts as unreadable too.
            string nullPath = Path.Combine(dir, "null", "state.json");
            Directory.CreateDirectory(Path.GetDirectoryName(nullPath)!);
            File.WriteAllText(nullPath, "null");
            var nullStore = new PersistenceStore(nullPath);
            nullStore.Load();
            if (nullStore.LoadNotice == null || Directory.GetFiles(Path.GetDirectoryName(nullPath)!, "state.corrupt-*.json").Length != 1) problems.Add("null state not preserved");

            // 4. File from a newer layout: a copy is kept before this build rewrites it.
            string newPath = Path.Combine(dir, "newer", "state.json");
            Directory.CreateDirectory(Path.GetDirectoryName(newPath)!);
            File.WriteAllText(newPath, "{ \"SchemaVersion\": 99, \"MasteredIds\": [\"a.b\"], \"Cards\": null }");
            var newStore = new PersistenceStore(newPath);
            var newer = newStore.Load();
            if (newer.MasteredIds.Count != 1 || newer.Cards == null || newStore.LoadNotice == null
                || Directory.GetFiles(Path.GetDirectoryName(newPath)!, "state.from-v99-*.json").Length != 1) problems.Add("newer layout not copied");
        }
        catch (Exception ex)
        {
            problems.Add(ex.GetType().Name + ": " + ex.Message);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
        detail = problems.Count == 0 ? "ok" : string.Join("; ", problems);
        return problems.Count == 0;
    }

    public static void Log(string msg)
    {
        lock (LogLock)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                SafeFile.EnsureNotRedirected(LogPath);
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > MaxLogBytes)
                {
                    string rotated = LogPath + ".1";
                    File.Move(LogPath, rotated, overwrite: true);
                }
                string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {msg}{Environment.NewLine}";
                File.AppendAllText(LogPath, line);
            }
            catch { }
        }
    }
}
