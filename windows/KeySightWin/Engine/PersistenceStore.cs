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

    public PersistedState Load()
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            if (!File.Exists(StatePath))
            {
                var fresh = new PersistedState();
                ImportFromShortcutCoachIfPresent(fresh);
                UpdateDailyStreak(fresh);
                return fresh;
            }
            var loaded = JsonSerializer.Deserialize<PersistedState>(File.ReadAllText(StatePath), JsonOpts) ?? new PersistedState();
            UpdateDailyStreak(loaded);
            return loaded;
        }
        catch
        {
            var fallback = new PersistedState();
            UpdateDailyStreak(fallback);
            return fallback;
        }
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

    public void Save(PersistedState state)
    {
        try
        {
            string json = JsonSerializer.Serialize(state, JsonOpts);
            SaveRawJson(json);
        }
        catch { }
    }

    public void SaveRawJson(string json)
    {
        lock (_saveLock)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                string tmp = StatePath + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, StatePath, overwrite: true);
            }
            catch { }
        }
    }

    public string SerializeState(PersistedState state) => JsonSerializer.Serialize(state, JsonOpts);

    public static void Log(string msg)
    {
        lock (LogLock)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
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
