using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Windows.Threading;
using KeySightWin.Catalog;
using KeySightWin.Engine;
using KeySightWin.Models;
using KeySightWin.UI;

namespace KeySightWin.Services;

/// <summary>
/// Shared cross-OS configuration and portable state files in ~/.config/keysight/
/// (overridable via KEYSIGHT_CONFIG_DIR for isolated testing, except in an elevated process).
/// </summary>
public static class KeySightSharedConfig
{
    public const int DefaultPort = 18430;
    private static readonly object FileLock = new();
    private static readonly JsonSerializerOptions PrettyOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };

    private static volatile string? _configDirOverride;

    /// <summary>Points <see cref="ConfigDir"/> at a throwaway folder for the rest of this process. Only the built-in
    /// --self-test calls it, so the self-test never reads or writes the user's ~/.config/keysight.</summary>
    internal static void RedirectConfigDir(string dir) => _configDirOverride = Path.GetFullPath(dir);

    public static string ConfigDir
    {
        get
        {
            if (_configDirOverride is string redirected) return redirected;
            // Any program running as the user can set this variable, so an elevated KeySight ignores it
            // rather than let it choose where administrator writes go.
            var envDir = SafeFile.ProcessIsElevated ? null : Environment.GetEnvironmentVariable("KEYSIGHT_CONFIG_DIR");
            if (!string.IsNullOrWhiteSpace(envDir))
                return Path.GetFullPath(envDir.Trim());
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "keysight");
        }
    }

    public static string ConfigPath => Path.Combine(ConfigDir, "config.json");
    public static string CustomShortcutsPath => Path.Combine(ConfigDir, "custom_shortcuts.json");
    public static string TrainerStatsPath => Path.Combine(ConfigDir, "trainer_stats.json");
    public static string KeychronProfilesPath => Path.Combine(ConfigDir, "keychron_profiles.json");
    public static string KeychronBackupsDir => Path.Combine(ConfigDir, "keychron-backups");

    /// <summary>Per-install local API token file (current-user-only ACL). Shared with the Python and macOS servers.</summary>
    public const string LocalTokenFileName = "agent_token";
    public const int LocalTokenMinLength = 32;
    public static string LocalTokenPath => Path.Combine(ConfigDir, LocalTokenFileName);

    /// <summary>Every config.json key with its default (spec/config.schema.json, shared with the Python and macOS servers).</summary>
    public static JsonObject DefaultConfig() => KeySightSpec.DefaultConfig();

    /// <summary>
    /// Key LoadConfig adds (never written to disk) when config.json exists but cannot be used; its value says why.
    /// </summary>
    public const string ConfigErrorKey = "config_error";

    /// <summary>Guardrails that fail closed, instead of falling back to their defaults, when config.json cannot be parsed.</summary>
    private static readonly string[] FailClosedKeys = { "agent_mcp_enabled", "agent_allow_hardware_flash", "agent_allow_remote" };

    /// <summary>Where a newly seen config.json error is reported (the app log; tests replace it).</summary>
    internal static Action<string> ConfigErrorLog = msg => PersistenceStore.Log(msg);
    private static string? _lastConfigError;

    /// <summary>
    /// (contents, null) for a usable config.json, (null, null) when there is none, and (null, reason) when it
    /// exists but cannot be read or does not hold a JSON object. Call under FileLock.
    /// </summary>
    private static (JsonObject? Config, string? Error) ReadConfigFile()
    {
        string text;
        try
        {
            if (!File.Exists(ConfigPath)) return (null, null);
            text = File.ReadAllText(ConfigPath);
        }
        catch (FileNotFoundException) { return (null, null); }
        catch (DirectoryNotFoundException) { return (null, null); }
        catch (Exception ex) { return (null, $"config.json cannot be read: {ex.Message}"); }
        try
        {
            if (JsonNode.Parse(text) is not JsonObject obj) return (null, "config.json must contain a JSON object");
            _ = obj.Count; // materialise the properties now, so a duplicate key fails here and not later
            return (obj, null);
        }
        catch (Exception ex) { return (null, $"config.json is not valid JSON: {ex.Message}"); }
    }

    /// <summary>
    /// Defaults merged with config.json. If config.json exists but cannot be used, the agent_* guardrails fail
    /// closed (API off, no flashing, no remote access) and <see cref="ConfigErrorKey"/> says why.
    /// </summary>
    public static JsonObject LoadConfig()
    {
        var merged = DefaultConfig();
        JsonObject? existing;
        string? error;
        lock (FileLock)
        {
            (existing, error) = ReadConfigFile();
            if (error != null)
            {
                foreach (var key in FailClosedKeys) merged[key] = false;
                merged[ConfigErrorKey] = error;
                if (!string.Equals(error, _lastConfigError, StringComparison.Ordinal))
                {
                    _lastConfigError = error;
                    try { ConfigErrorLog($"[config] {error}. The agent API stays off and config.json will not be overwritten until it is fixed."); } catch { }
                }
                return merged;
            }
            _lastConfigError = null;
        }
        if (existing != null)
        {
            foreach (var kv in existing)
                if (kv.Key != ConfigErrorKey) merged[kv.Key] = kv.Value?.DeepClone();
        }
        return merged;
    }

    /// <summary>
    /// Writes config.json. Returns false, and leaves the file alone, when the write fails or when config.json
    /// exists but cannot be parsed, so the user's hand-written settings are never replaced.
    /// </summary>
    public static bool SaveConfig(JsonObject cfg)
    {
        lock (FileLock)
        {
            try
            {
                if (ReadConfigFile().Error != null) return false;
                var copy = (JsonObject)cfg.DeepClone();
                copy.Remove(ConfigErrorKey);
                SafeFile.WriteAllTextAtomic(ConfigPath, copy.ToJsonString(PrettyOpts) + Environment.NewLine, new UTF8Encoding(false));
                return true;
            }
            catch { return false; }
        }
    }

    /// <summary>The reason config.json cannot be used, or null when it is fine (or absent).</summary>
    public static string? ConfigError(JsonObject cfg) =>
        cfg[ConfigErrorKey] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    public static int ResolvePort(JsonObject? cfg = null)
    {
        var envPort = Environment.GetEnvironmentVariable("KEYSIGHT_MCP_PORT");
        if (!string.IsNullOrWhiteSpace(envPort) && int.TryParse(envPort.Trim(), out int ep) && ep is >= 1024 and <= 65535)
            return ep;
        cfg ??= LoadConfig();
        if (cfg["agent_mcp_port"] != null && int.TryParse(cfg["agent_mcp_port"]!.ToString(), out int cp) && cp is >= 1024 and <= 65535)
            return cp;
        return DefaultPort;
    }

    public static string ResolveEffectiveToken(JsonObject? cfg = null)
    {
        var envTok = Environment.GetEnvironmentVariable("KEYSIGHT_MCP_TOKEN");
        if (!string.IsNullOrWhiteSpace(envTok)) return envTok.Trim();
        cfg ??= LoadConfig();
        return cfg["agent_remote_token"]?.GetValue<string>()?.Trim() ?? "";
    }

    /// <summary>The user-configured agent_remote_token only (no environment override); "" when unset.</summary>
    public static string ConfiguredRemoteToken(JsonObject? cfg = null)
    {
        cfg ??= LoadConfig();
        try { return cfg["agent_remote_token"]?.GetValue<string>()?.Trim() ?? ""; }
        catch { return ""; }
    }

    public static bool IsWellFormedLocalToken(string? tok)
    {
        if (tok == null || tok.Length < LocalTokenMinLength) return false;
        foreach (char c in tok)
            if (!char.IsAsciiLetterOrDigit(c)) return false;
        return true;
    }

    /// <summary>
    /// Returns the per-install random token every loopback request must present, creating it on first use
    /// (32 random bytes, hex) in a file only the current user (plus SYSTEM/Administrators) can read.
    /// Returns "" only when the file can be neither read nor created.
    /// </summary>
    public static string LoadOrCreateLocalToken()
    {
        lock (FileLock)
        {
            string path = LocalTokenPath;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        string tok = File.ReadAllText(path).Trim();
                        if (IsWellFormedLocalToken(tok)) return tok;
                        if (attempt < 2) { Thread.Sleep(50); continue; } // possibly mid-write by another process
                        File.Delete(path); // empty or corrupt: regenerate
                    }
                    Directory.CreateDirectory(ConfigDir);
                    SafeFile.EnsureNotRedirected(path);
                    string fresh =Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
                    using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        var bytes = Encoding.ASCII.GetBytes(fresh + "\n");
                        fs.Write(bytes, 0, bytes.Length);
                    }
                    RestrictFileToCurrentUser(path);
                    return fresh;
                }
                catch (IOException) { Thread.Sleep(50); } // created or locked by another KeySight process: retry
                catch { return ""; }
            }
            return "";
        }
    }

    /// <summary>Replaces inherited permissions on the token file with current user + SYSTEM + Administrators only.</summary>
    public static void RestrictFileToCurrentUser(string path)
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            if (id.User == null || !File.Exists(path)) return;
            var sec = new FileSecurity();
            sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            sec.AddAccessRule(new FileSystemAccessRule(id.User, FileSystemRights.FullControl, AccessControlType.Allow));
            sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
            sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
            new FileInfo(path).SetAccessControl(sec);
        }
        catch { }
    }

    /// <summary>
    /// Token a local client (stdio proxy, --mcp-config) should send: KEYSIGHT_MCP_TOKEN, else agent_remote_token,
    /// else the per-install token. The per-install token is only ever offered to loopback URLs.
    /// </summary>
    public static string ResolveClientToken(JsonObject? cfg = null, bool forLoopback = true)
    {
        string explicitTok = ResolveEffectiveToken(cfg);
        if (!string.IsNullOrEmpty(explicitTok)) return explicitTok;
        return forLoopback ? LoadOrCreateLocalToken() : "";
    }

    public static bool IsLoopbackUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
        string h = u.Host.Trim('[', ']').ToLowerInvariant();
        return h is "127.0.0.1" or "localhost" or "::1";
    }

    /// <summary>
    /// The only config keys keysight_config(action="set") may change: the keys of spec/config.schema.json not
    /// marked readOnly. The agent_* keys that guard the agent API itself (kill switch, port, remote access,
    /// tokens, hardware-flash opt-in) are readOnly: only the user can change them, by editing config.json by hand.
    /// </summary>
    private static IReadOnlySet<string> AgentWritableConfigKeys => KeySightSpec.AgentWritableConfigKeys;

    public static bool IsAgentWritableConfigKey(string? key) =>
        !string.IsNullOrEmpty(key)
        && !key.StartsWith("agent_", StringComparison.OrdinalIgnoreCase)
        && AgentWritableConfigKeys.Contains(key);

    public static bool IsMcpEnabled(JsonObject? cfg = null)
    {
        cfg ??= LoadConfig();
        // Fail closed: anything but a literal true (e.g. the string "false") turns the agent API off.
        return StrictBool(cfg["agent_mcp_enabled"]) == true;
    }

    public static bool IsHardwareFlashAllowed(JsonObject? cfg = null)
    {
        cfg ??= LoadConfig();
        return StrictBool(cfg["agent_allow_hardware_flash"]) == true;
    }

    /// <summary>Minimum length of a token that may authorize a non-loopback caller (agent_remote_token or KEYSIGHT_MCP_TOKEN).</summary>
    public const int RemoteTokenMinLength = 32;

    /// <summary>
    /// True when config.json opts in to remote access with a strong enough token. KeySightWin itself always
    /// listens on 127.0.0.1 only; this decides whether mcp/keysight_mcp.py --http may bind another interface.
    /// </summary>
    public static bool IsRemoteAllowed(JsonObject? cfg = null)
    {
        cfg ??= LoadConfig();
        try { return StrictBool(cfg["agent_allow_remote"]) == true && ResolveEffectiveToken(cfg).Length >= RemoteTokenMinLength; }
        catch { return false; }
    }

    /// <summary>
    /// The value of a JSON boolean, or null for anything else (the string "false", a number, null, a missing key).
    /// Guardrails are on only for a literal true, so a mistyped value never switches anything on.
    /// </summary>
    public static bool? StrictBool(JsonNode? node) =>
        node is JsonValue v ? v.GetValueKind() switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        } : null;

    /// <summary>
    /// Checks a keysight_config(action="set") value against spec/config.schema.json and returns the value to store,
    /// or null when it does not fit. Booleans must be JSON booleans and strings JSON strings (enum values match
    /// case-insensitively and are stored in their spec spelling); numbers must be finite JSON numbers (integers
    /// whole numbers) and are clamped to the schema's minimum/maximum.
    /// </summary>
    public static JsonNode? ValidatedConfigValue(string key, JsonNode? value)
    {
        if (KeySightSpec.ConfigProperty(key) is not JsonObject prop || value is not JsonValue v) return null;
        string type = prop["type"]?.GetValue<string>() ?? "";
        var kind = v.GetValueKind();
        switch (type)
        {
            case "boolean":
                return kind is JsonValueKind.True or JsonValueKind.False ? JsonValue.Create(kind == JsonValueKind.True) : null;
            case "string":
            {
                if (kind != JsonValueKind.String) return null;
                string s = v.GetValue<string>();
                if (prop["enum"] is not JsonArray options) return JsonValue.Create(s);
                foreach (var o in options)
                    if (o is JsonValue ov && ov.TryGetValue<string>(out var opt) && opt.Equals(s.Trim(), StringComparison.OrdinalIgnoreCase))
                        return JsonValue.Create(opt);
                return null;
            }
            case "number":
            case "integer":
            {
                if (kind != JsonValueKind.Number) return null;
                if (!double.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) || !double.IsFinite(d))
                    return null;
                if (type == "integer" && (Math.Floor(d) != d || Math.Abs(d) > 1e15)) return null;
                if (prop["minimum"] is JsonValue mn && double.TryParse(mn.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double lo))
                    d = Math.Max(lo, d);
                if (prop["maximum"] is JsonValue mx && double.TryParse(mx.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double hi))
                    d = Math.Min(hi, d);
                return type == "integer" ? JsonValue.Create((long)d) : JsonValue.Create(d);
            }
            default:
                return v.DeepClone();
        }
    }

    public static JsonObject RedactConfig(JsonObject cfg)
    {
        var copy = (JsonObject)cfg.DeepClone();
        // Any non-empty value is treated as a secret, whatever its JSON type.
        var tokNode = copy["agent_remote_token"];
        bool hasToken = tokNode is JsonValue tv && !(tv.TryGetValue<string>(out var tokStr) && tokStr.Length == 0);
        if (hasToken)
            copy["agent_remote_token"] = "***REDACTED***";
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("KEYSIGHT_MCP_TOKEN")))
            copy["env_token_override"] = "***REDACTED***";
        copy["config_dir"] = ConfigDir;
        copy["config_path"] = ConfigPath;
        return copy;
    }

    /// <summary>Most deleted ids custom_shortcuts.json remembers in <c>deleted_ids</c> (the oldest are dropped first).</summary>
    public const int MaxCustomShortcutTombstones = 500;

    /// <summary>
    /// The entries and <c>deleted_ids</c> of custom_shortcuts.json. Entries is null when the file is missing or
    /// does not hold a shortcut list. Call with FileLock held.
    /// </summary>
    private static (JsonArray? Entries, List<string> Deleted) ReadCustomShortcutsFileLocked()
    {
        var deleted = new List<string>();
        try
        {
            if (!File.Exists(CustomShortcutsPath)) return (null, deleted);
            var parsed = JsonNode.Parse(File.ReadAllText(CustomShortcutsPath));
            if (parsed is JsonArray a) return (a, deleted);
            if (parsed is JsonObject o && o["shortcuts"] is JsonArray arr)
            {
                if (o["deleted_ids"] is JsonArray da)
                    foreach (var n in da)
                        if (n is JsonValue v && v.TryGetValue<string>(out var id) && !string.IsNullOrWhiteSpace(id)) deleted.Add(id);
                return (arr, deleted);
            }
        }
        catch { }
        return (null, deleted);
    }

    /// <summary>True when custom_shortcuts.json exists and holds a shortcut list (possibly an empty one).</summary>
    public static bool CustomShortcutsFileIsReadable()
    {
        lock (FileLock) return ReadCustomShortcutsFileLocked().Entries != null;
    }

    /// <summary>Lower-cased ids deleted from custom_shortcuts.json. A stale copy (state.json, another app) must not bring these back.</summary>
    public static HashSet<string> LoadCustomShortcutTombstones()
    {
        lock (FileLock)
            return new HashSet<string>(ReadCustomShortcutsFileLocked().Deleted.Select(d => d.ToLowerInvariant()), StringComparer.Ordinal);
    }

    public static List<ShortcutItem> LoadCustomShortcuts()
    {
        lock (FileLock)
        {
            try
            {
                var arr = ReadCustomShortcutsFileLocked().Entries;
                if (arr == null) return new();
                var list = new List<ShortcutItem>();
                foreach (var n in arr)
                {
                    if (n is not JsonObject o) continue;
                    var tokens = new List<string>();
                    if (o["tokens"] is JsonArray ta)
                    {
                        foreach (var tn in ta)
                        {
                            var s = tn?.GetValue<string>();
                            if (!string.IsNullOrWhiteSpace(s)) tokens.Add(s);
                        }
                    }
                    else if (o["keys"] != null)
                    {
                        tokens = KeyCodeMap.ParseStringChordToTokens(o["keys"]!.ToString());
                    }
                    var id = o["id"]?.GetValue<string>() ?? $"custom.{Guid.NewGuid().ToString("N")[..8]}";
                    var appId = o["app_id"]?.GetValue<string>() ?? o["AppId"]?.GetValue<string>() ?? "layer.custom";
                    var appName = o["app_name"]?.GetValue<string>() ?? o["AppName"]?.GetValue<string>() ?? appId;
                    var cat = o["category"]?.GetValue<string>() ?? o["Category"]?.GetValue<string>() ?? "Custom";
                    var title = o["title"]?.GetValue<string>() ?? o["Title"]?.GetValue<string>() ?? "Untitled Shortcut";
                    var desc = o["description"]?.GetValue<string>() ?? o["Description"]?.GetValue<string>() ?? "Custom user shortcut.";
                    bool isGlobal = false;
                    try { isGlobal = o["is_global"]?.GetValue<bool>() ?? o["IsGlobal"]?.GetValue<bool>() ?? false; } catch { }
                    var kws = new List<string>();
                    if (o["keywords"] is JsonArray ka)
                        foreach (var kn in ka) if (kn?.GetValue<string>() is string ks && !string.IsNullOrWhiteSpace(ks)) kws.Add(ks);

                    list.Add(new ShortcutItem
                    {
                        Id = id,
                        AppId = appId,
                        AppName = appName,
                        Category = cat,
                        Title = title,
                        Description = desc,
                        Tokens = tokens,
                        DefaultTokens = new List<string>(tokens),
                        Source = ShortcutSource.Custom,
                        IsGlobal = isGlobal,
                        IsCustom = true,
                        Keywords = kws.Count > 0 ? kws : new() { title.ToLowerInvariant(), appName.ToLowerInvariant(), "custom" }
                    });
                }
                return list;
            }
            catch { return new(); }
        }
    }

    private static JsonObject CustomShortcutEntry(ShortcutItem it, string iso)
    {
        var toks = new JsonArray();
        foreach (var t in it.Tokens) toks.Add(t);
        var kws = new JsonArray();
        foreach (var k in it.Keywords) kws.Add(k);
        return new JsonObject
        {
            ["id"] = it.Id,
            ["app_id"] = it.AppId,
            ["app_name"] = it.AppName,
            ["category"] = it.Category,
            ["title"] = it.Title,
            ["description"] = it.Description,
            ["tokens"] = toks,
            ["key_string"] = it.KeyString,
            ["is_global"] = it.IsGlobal,
            ["keywords"] = kws,
            ["updated_utc"] = iso
        };
    }

    private static string? EntryId(JsonNode? n) =>
        n is JsonObject o && o["id"] is JsonValue v && v.TryGetValue<string>(out var id) ? id : null;

    /// <summary>
    /// Writes custom_shortcuts.json. <paramref name="deleted"/> becomes <c>deleted_ids</c>, minus any id that is
    /// live again. Returns false when the write fails. Call with FileLock held.
    /// </summary>
    private static bool WriteCustomShortcutsLocked(IEnumerable<JsonNode> entries, IEnumerable<string> deleted, string iso)
    {
        try
        {
            var arr = new JsonArray();
            var live = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in entries)
            {
                if (EntryId(e) is string id) live.Add(id.ToLowerInvariant());
                arr.Add(e.Parent == null ? e : e.DeepClone());
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var tombstones = deleted.Select(d => d.ToLowerInvariant()).Where(d => !live.Contains(d) && seen.Add(d)).ToList();
            if (tombstones.Count > MaxCustomShortcutTombstones) tombstones = tombstones.Skip(tombstones.Count - MaxCustomShortcutTombstones).ToList();
            var tomb = new JsonArray();
            foreach (var t in tombstones) tomb.Add(t);
            var root = new JsonObject
            {
                ["schema_version"] = 1,
                ["updated_utc"] = iso,
                ["shortcuts"] = arr,
                ["deleted_ids"] = tomb
            };
            SafeFile.WriteAllTextAtomic(CustomShortcutsPath, root.ToJsonString(PrettyOpts) + Environment.NewLine, new UTF8Encoding(false));
            return true;
        }
        catch { return false; }
    }

    /// <summary>Replaces the whole list. Existing <c>deleted_ids</c> are kept and <paramref name="deletedIds"/> are added to them.</summary>
    public static bool SaveCustomShortcuts(IEnumerable<ShortcutItem> items, IEnumerable<string>? deletedIds = null)
    {
        string iso = DateTime.UtcNow.ToString("O");
        lock (FileLock)
        {
            var old = ReadCustomShortcutsFileLocked();
            return WriteCustomShortcutsLocked(items.Select(it => (JsonNode)CustomShortcutEntry(it, iso)).ToList(),
                old.Deleted.Concat(deletedIds ?? Enumerable.Empty<string>()), iso);
        }
    }

    /// <summary>
    /// Adds or replaces one entry (by id, case-insensitive) and leaves the other entries on disk as they are.
    /// Without a file, <paramref name="allItems"/> (the app's whole list) is written; a file that cannot be parsed is left alone.
    /// </summary>
    public static bool UpsertSharedCustomShortcut(ShortcutItem item, IEnumerable<ShortcutItem> allItems)
    {
        string iso = DateTime.UtcNow.ToString("O");
        lock (FileLock)
        {
            var old = ReadCustomShortcutsFileLocked();
            if (old.Entries == null)
            {
                if (File.Exists(CustomShortcutsPath)) return false;
                return WriteCustomShortcutsLocked(allItems.Select(it => (JsonNode)CustomShortcutEntry(it, iso)).ToList(), Array.Empty<string>(), iso);
            }
            var entries = old.Entries.Where(n => n != null).Select(n => n!).ToList();
            int idx = entries.FindIndex(n => string.Equals(EntryId(n), item.Id, StringComparison.OrdinalIgnoreCase));
            var entry = CustomShortcutEntry(item, iso);
            if (idx >= 0) entries[idx] = entry; else entries.Add(entry);
            return WriteCustomShortcutsLocked(entries, old.Deleted, iso);
        }
    }

    /// <summary>
    /// Removes one entry and records its id in <c>deleted_ids</c>, so no stale copy re-adds it. Without a file,
    /// <paramref name="allItems"/> (the app's whole list, already without the id) is written; a file that cannot be parsed is left alone.
    /// </summary>
    public static bool DeleteSharedCustomShortcut(string id, IEnumerable<ShortcutItem> allItems)
    {
        string iso = DateTime.UtcNow.ToString("O");
        lock (FileLock)
        {
            var old = ReadCustomShortcutsFileLocked();
            if (old.Entries == null)
            {
                if (File.Exists(CustomShortcutsPath)) return false;
                return WriteCustomShortcutsLocked(allItems.Select(it => (JsonNode)CustomShortcutEntry(it, iso)).ToList(), new[] { id }, iso);
            }
            var entries = old.Entries.Where(n => n != null && !string.Equals(EntryId(n), id, StringComparison.OrdinalIgnoreCase)).Select(n => n!).ToList();
            return WriteCustomShortcutsLocked(entries, old.Deleted.Append(id), iso);
        }
    }

    public static JsonObject LoadTrainerStats()
    {
        lock (FileLock)
        {
            try
            {
                if (File.Exists(TrainerStatsPath) && JsonNode.Parse(File.ReadAllText(TrainerStatsPath)) is JsonObject o)
                    return o;
            }
            catch { }
        }
        return new JsonObject
        {
            ["cards"] = new JsonObject(),
            ["mastered_ids"] = new JsonArray(),
            ["pinned_ids"] = new JsonArray(),
            ["total_shortcuts_used_live"] = 0,
            ["total_mouse_misses_caught"] = 0,
            ["daily_streak_days"] = 1,
            ["last_active_day"] = "",
            ["session_right"] = 0,
            ["session_total"] = 0,
            ["session_streak"] = 0,
            ["updated_utc"] = DateTime.UtcNow.ToString("O")
        };
    }

    public static bool SaveTrainerStatsFromState(PersistedState st, int sessionRight, int sessionTotal, int sessionStreak)
    {
        var cardsObj = new JsonObject();
        foreach (var kv in st.Cards)
        {
            cardsObj[kv.Key] = new JsonObject
            {
                ["repetitions"] = kv.Value.Repetitions,
                ["interval_days"] = kv.Value.IntervalDays,
                ["ease_factor"] = Math.Round(kv.Value.EaseFactor, 3),
                ["next_review_utc"] = kv.Value.NextReviewUtc == DateTime.MinValue ? null : kv.Value.NextReviewUtc.ToString("O"),
                ["streak"] = kv.Value.Streak,
                ["total_correct"] = kv.Value.TotalCorrect,
                ["total_wrong"] = kv.Value.TotalWrong,
                ["real_world_uses"] = kv.Value.RealWorldUses,
                ["mouse_misses"] = kv.Value.MouseMisses,
                ["mastery_score"] = Math.Round(kv.Value.MasteryScore, 3)
            };
        }
        var masteredArr = new JsonArray();
        foreach (var id in st.MasteredIds) masteredArr.Add(id);
        var pinnedArr = new JsonArray();
        foreach (var id in st.PinnedIds) pinnedArr.Add(id);

        var root = new JsonObject
        {
            ["cards"] = cardsObj,
            ["mastered_ids"] = masteredArr,
            ["pinned_ids"] = pinnedArr,
            ["total_shortcuts_used_live"] = st.TotalShortcutsUsedLive,
            ["total_mouse_misses_caught"] = st.TotalMouseMissesCaught,
            ["daily_streak_days"] = st.DailyStreakDays,
            ["last_active_day"] = st.LastActiveDay,
            ["session_right"] = sessionRight,
            ["session_total"] = sessionTotal,
            ["session_streak"] = sessionStreak,
            ["updated_utc"] = DateTime.UtcNow.ToString("O")
        };
        return SaveJsonObject(TrainerStatsPath, root);
    }

    public static JsonObject LoadKeychronProfiles()
    {
        lock (FileLock)
        {
            try
            {
                if (File.Exists(KeychronProfilesPath) && JsonNode.Parse(File.ReadAllText(KeychronProfilesPath)) is JsonObject o)
                    return o;
            }
            catch { }
        }
        var layers = new JsonArray();
        for (int i = 0; i < QmkKeycodeCodec.LayerNames.Length; i++)
        {
            layers.Add(new JsonObject
            {
                ["index"] = i,
                ["name"] = QmkKeycodeCodec.LayerNames[i],
                ["bindings"] = new JsonObject(),
                ["encoder_cw"] = "0x00A9",
                ["encoder_ccw"] = "0x00AA"
            });
        }
        return new JsonObject
        {
            ["product_name"] = "Keychron Q12 HE",
            ["vendor_id"] = 0x3434,
            ["product_id"] = 0x0BC0,
            ["via_protocol_version"] = 12,
            ["layer_count"] = 8,
            ["layers"] = layers,
            ["macros"] = new JsonArray(),
            ["updated_utc"] = DateTime.UtcNow.ToString("O")
        };
    }

    /// <summary>Atomic JSON write (unique temp file, then rename). Returns false when the write failed.</summary>
    public static bool SaveJsonObject(string path, JsonObject obj)
    {
        lock (FileLock)
        {
            try
            {
                SafeFile.WriteAllTextAtomic(path, obj.ToJsonString(PrettyOpts) + Environment.NewLine, new UTF8Encoding(false));
                return true;
            }
            catch { return false; }
        }
    }
}

/// <summary>
/// Embedded Streamable HTTP MCP (/mcp), REST API v1 (/api/v1/*), OpenAPI 3.1 (/openapi.json),
/// Agent Manifest (/.well-known/agent.json), and Live SSE (/api/v1/events) server for KeySightWin (:18430).
/// Also powers native zero-Python stdio MCP (`KeySightWin.exe --mcp`) and `--mcp-config`.
/// </summary>
public sealed class KeySightAgentServer : IDisposable
{
    public static readonly string ServerVersion = KeySightSpec.ServerVersion;
    private static IReadOnlySet<string> SupportedProtocols => KeySightSpec.ProtocolVersions;

    private static readonly JsonSerializerOptions CompactJson = new()
    {
        WriteIndented = false,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };
    private static readonly JsonSerializerOptions PrettyJson = new()
    {
        WriteIndented = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };

    private readonly KeySightController? _ctrl;
    private readonly Dispatcher? _dispatcher;
    private readonly string _sessionId = "keysightwin-" + Guid.NewGuid().ToString("N")[..12];
    private readonly ConcurrentDictionary<long, (NetworkStream Stream, SemaphoreSlim WriteLock)> _sseClients = new();
    private long _sseSeq;
    private long _lastSseBroadcastTick;
    private int _sseTrailingPending;
    private string? _lastSseStatusJson;

    /// <summary>How long the on-screen flash confirmation waits before it denies on its own.</summary>
    public static readonly TimeSpan FlashConfirmTimeout = TimeSpan.FromSeconds(30);
    private static readonly SemaphoreSlim FlashConfirmGate = new(1, 1);

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    public int Port { get; private set; }

    /// <summary>Why the server is not listening after Start() (the port was taken, for example), or null while it runs.</summary>
    public string? StartError { get; private set; }
    public bool IsListening => _listener != null;

    // Standalone state (used only when --mcp runs without the GUI app)
    private List<ShortcutItem>? _standaloneCatalog;
    /// <summary>Kept across standalone re-audits so unchanged config sources come from its per-source cache.</summary>
    private readonly LiveConfigParser _standaloneParser = new();
    private List<HotkeyAuditEntry>? _standaloneAudits;
    private List<string> _standaloneSources = new();

    public KeySightAgentServer(KeySightController? ctrl, Dispatcher? dispatcher, int? preferredPort = null)
    {
        _ctrl = ctrl;
        _dispatcher = dispatcher;
        Port = preferredPort ?? KeySightSharedConfig.ResolvePort();

        if (_ctrl != null)
        {
            SyncSharedConfigOnStartup();
            _ctrl.StateChanged += OnControllerStateChanged;
        }
    }

    private void SyncSharedConfigOnStartup()
    {
        if (_ctrl == null) return;
        try
        {
            // Bring state.json and custom_shortcuts.json into agreement at launch: ids deleted elsewhere
            // (deleted_ids) leave state.json, entries only in the file are added, and the merged list is written
            // back so entries only state.json had (from builds that did not write the file on UI edits) are kept.
            // While the app runs, every UI and agent change writes the file, and keysight_reload takes it as it is.
            var sharedCustom = KeySightSharedConfig.LoadCustomShortcuts();
            var tombstones = KeySightSharedConfig.LoadCustomShortcutTombstones();
            // A file that exists but cannot be parsed is left for the user to fix, never overwritten here.
            bool fileReadable = KeySightSharedConfig.CustomShortcutsFileIsReadable();
            bool fileMissing = !File.Exists(KeySightSharedConfig.CustomShortcutsPath);
            bool changed = _ctrl.State.CustomShortcuts.RemoveAll(c => tombstones.Contains(c.Id.ToLowerInvariant())) > 0;
            var existingIds = new HashSet<string>(_ctrl.State.CustomShortcuts.Select(c => c.Id), StringComparer.OrdinalIgnoreCase);
            foreach (var sc in sharedCustom)
            {
                if (existingIds.Add(sc.Id))
                {
                    _ctrl.State.CustomShortcuts.Add(sc);
                    changed = true;
                }
            }
            if (changed)
            {
                _ctrl.RebuildCatalog();
                _ctrl.SaveState();
            }
            var stateIds = new HashSet<string>(_ctrl.State.CustomShortcuts.Select(c => c.Id.ToLowerInvariant()), StringComparer.Ordinal);
            var fileIds = new HashSet<string>(sharedCustom.Select(c => c.Id.ToLowerInvariant()), StringComparer.Ordinal);
            if (!stateIds.SetEquals(fileIds) && (fileReadable || fileMissing))
            {
                // For ids the file already has, its entry is written back, not the state.json copy: the file
                // may hold an edit another server made while this app was closed.
                var fileById = new Dictionary<string, ShortcutItem>(StringComparer.OrdinalIgnoreCase);
                foreach (var sc in sharedCustom) fileById.TryAdd(sc.Id, sc);
                KeySightSharedConfig.SaveCustomShortcuts(_ctrl.State.CustomShortcuts.Select(c => fileById.TryGetValue(c.Id, out var f) ? f : c).ToList());
            }
        }
        catch { }
    }

    private void OnControllerStateChanged()
    {
        long now = Environment.TickCount64;
        long since = now - Interlocked.Read(ref _lastSseBroadcastTick);
        if (since < 250)
        {
            // Inside the throttle window: schedule one trailing push so the last change of a burst still
            // reaches listeners instead of being dropped.
            if (Interlocked.Exchange(ref _sseTrailingPending, 1) == 0)
            {
                _ = Task.Delay(TimeSpan.FromMilliseconds(Math.Max(1, 250 - since))).ContinueWith(_ =>
                {
                    Interlocked.Exchange(ref _sseTrailingPending, 0);
                    if (_cts == null || _cts.IsCancellationRequested) return;
                    try
                    {
                        if (_dispatcher != null) _dispatcher.BeginInvoke(new Action(OnControllerStateChanged));
                        else OnControllerStateChanged();
                    }
                    catch { }
                }, TaskScheduler.Default);
            }
            return;
        }
        Interlocked.Exchange(ref _lastSseBroadcastTick, now);
        if (_sseClients.IsEmpty) return;
        // Push only when the activity-free status actually changed, so app switches and shortcut
        // presses are not streamed to listeners.
        string json = BuildSseStatusJson();
        if (string.Equals(json, Interlocked.Exchange(ref _lastSseStatusJson, json), StringComparison.Ordinal)) return;
        BroadcastSseEvent("status", json);
    }

    public void Start()
    {
        if (_listener != null) return;
        _cts = new CancellationTokenSource();
        var cfg = KeySightSharedConfig.LoadConfig();
        Port = KeySightSharedConfig.ResolvePort(cfg);
        // Always loopback: the desktop app never listens on other interfaces, because its plain-HTTP
        // bearer token would cross the network in clear text. Remote agents use an SSH tunnel to
        // 127.0.0.1 (see SECURITY.md), or mcp/keysight_mcp.py --http with TLS.
        var bindAddr = IPAddress.Loopback;
        if (KeySightSharedConfig.StrictBool(cfg["agent_allow_remote"]) == true)
            PersistenceStore.Log("[mcp] agent_allow_remote is set, but KeySightWin only listens on 127.0.0.1; use an SSH tunnel for remote agents (see SECURITY.md).");

        try
        {
            // Exclusive: no other socket may co-bind this port while KeySight holds it. If the port is taken,
            // fail closed instead of moving to another port that clients and the stdio proxy do not expect.
            _listener = new TcpListener(bindAddr, Port) { ExclusiveAddressUse = true };
            _listener.Start(32);
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            StartError = null;
        }
        catch (Exception ex)
        {
            try { _listener?.Stop(); } catch { }
            _listener = null;
            StartError = $"127.0.0.1:{Port} is not available ({(ex as SocketException)?.SocketErrorCode.ToString() ?? ex.Message}). " +
                         "Another program may be using it; close it or set agent_mcp_port in config.json, then restart KeySight.";
            PersistenceStore.Log($"[mcp] KeySightAgentServer not started: {StartError}");
            return;
        }

        // Make sure the per-install token exists (and is private to this user) before the first request.
        if (!string.IsNullOrEmpty(KeySightSharedConfig.LoadOrCreateLocalToken()))
            KeySightSharedConfig.RestrictFileToCurrentUser(KeySightSharedConfig.LocalTokenPath);

        PersistenceStore.Log($"[mcp] KeySightAgentServer listening on http://127.0.0.1:{Port}/mcp");
        _ = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    public void Dispose()
    {
        if (_ctrl != null) _ctrl.StateChanged -= OnControllerStateChanged;
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        _listener = null;
        // The write locks are not disposed: broadcast tasks may still be waiting on them, and an undisposed
        // SemaphoreSlim holds no unmanaged resources unless its wait handle is used.
        foreach (var kv in _sseClients)
        {
            try { kv.Value.Stream.Close(); } catch { }
        }
        _sseClients.Clear();
        try { _cts?.Dispose(); } catch { }
    }

    // -----------------------------------------------------------------------
    // Security & Auth Guardrails
    // -----------------------------------------------------------------------

    private static bool ConstantTimeEquals(string a, string b)
    {
        var ab = Encoding.UTF8.GetBytes(a);
        var bb = Encoding.UTF8.GetBytes(b);
        if (ab.Length != bb.Length || ab.Length == 0) return false;
        int diff = 0;
        for (int i = 0; i < ab.Length; i++) diff |= ab[i] ^ bb[i];
        return diff == 0;
    }

    /// <summary>
    /// Pure authorization decision. A Bearer token is required on every request, loopback included.
    /// KEYSIGHT_MCP_TOKEN (when set) is the only accepted token; otherwise loopback callers may present
    /// the per-install token or agent_remote_token, and non-loopback callers must present agent_remote_token.
    /// </summary>
    public static bool IsAuthorized(bool isLoopback, string? bearerToken, string envToken, string remoteToken, string localToken)
    {
        string presented = bearerToken?.Trim() ?? "";
        if (presented.Length == 0) return false;
        if (!string.IsNullOrEmpty(envToken)) return ConstantTimeEquals(presented, envToken);

        bool ok = false;
        if (!string.IsNullOrEmpty(remoteToken)) ok |= ConstantTimeEquals(presented, remoteToken);
        if (isLoopback && !string.IsNullOrEmpty(localToken)) ok |= ConstantTimeEquals(presented, localToken);
        return ok;
    }

    /// <summary>
    /// DNS-rebinding guard: true only for the exact loopback authorities a local client uses to reach this
    /// listener. A page that reached the port through DNS rebinding sends its own hostname instead.
    /// </summary>
    public static bool IsAllowedLocalHost(string? hostHeader, int port)
    {
        string h = (hostHeader ?? "").Trim().ToLowerInvariant();
        return h == $"127.0.0.1:{port}" || h == $"localhost:{port}" || h == $"[::1]:{port}";
    }

    public static bool IsJsonContentType(string? value)
    {
        string v = value ?? "";
        int semi = v.IndexOf(';');
        if (semi >= 0) v = v[..semi];
        return v.Trim().Equals("application/json", StringComparison.OrdinalIgnoreCase);
    }

    public static bool AuthorizeRequest(IPAddress? remoteIp, string? bearerToken)
    {
        bool isLoopback = remoteIp != null && IPAddress.IsLoopback(remoteIp);
        var cfg = KeySightSharedConfig.LoadConfig();
        var envToken = Environment.GetEnvironmentVariable("KEYSIGHT_MCP_TOKEN")?.Trim() ?? "";
        string localToken = isLoopback && string.IsNullOrEmpty(envToken) ? KeySightSharedConfig.LoadOrCreateLocalToken() : "";
        return IsAuthorized(isLoopback, bearerToken, envToken, KeySightSharedConfig.ConfiguredRemoteToken(cfg), localToken);
    }

    // -----------------------------------------------------------------------
    // Server handshake: a client proves it reached KeySight before it sends its token
    // -----------------------------------------------------------------------

    /// <summary>
    /// GET /api/v1/handshake?nonce=&lt;hex&gt; needs no token. It answers HMAC-SHA256 proofs, one per token this
    /// listener accepts from the caller, so a client (the stdio proxy) can check that the listener already knows
    /// the token it is about to send. A program squatting on the port cannot produce a matching proof.
    /// </summary>
    public const string HandshakeRoute = "api/v1/handshake";

    public static bool IsValidHandshakeNonce(string? nonce)
    {
        if (nonce == null || nonce.Length < 32 || nonce.Length > 128) return false;
        foreach (char c in nonce)
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
        return true;
    }

    /// <summary>hex(HMAC-SHA256(key: token, message: "keysight-handshake-v1:&lt;port&gt;:&lt;nonce&gt;")), the same in all three servers.</summary>
    public static string HandshakeProof(string token, int port, string nonce) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(token),
            Encoding.UTF8.GetBytes($"keysight-handshake-v1:{port}:{nonce}"))).ToLowerInvariant();

    /// <summary>Every token this listener accepts from a caller (the same rules as AuthorizeRequest).</summary>
    public static List<string> AcceptedTokens(bool isLoopback)
    {
        var envToken = Environment.GetEnvironmentVariable("KEYSIGHT_MCP_TOKEN")?.Trim() ?? "";
        if (envToken.Length > 0) return new List<string> { envToken };
        var list = new List<string>();
        string remote = KeySightSharedConfig.ConfiguredRemoteToken(KeySightSharedConfig.LoadConfig());
        if (remote.Length > 0) list.Add(remote);
        if (isLoopback)
        {
            string local = KeySightSharedConfig.LoadOrCreateLocalToken();
            if (local.Length > 0) list.Add(local);
        }
        return list;
    }

    public static (int Status, byte[] Body) BuildHandshakeResponse(string method, string queryString, bool isLoopback, int port)
    {
        if (method is not ("GET" or "HEAD"))
            return (405, Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"method_not_allowed\"}"));
        ParseQuery(queryString).TryGetValue("nonce", out var nonce);
        if (!IsValidHandshakeNonce(nonce))
            return (400, Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"invalid_nonce\",\"hint\":\"Send ?nonce=<32-128 lowercase hex characters>.\"}"));
        var proofs = new JsonArray();
        foreach (var tok in AcceptedTokens(isLoopback)) proofs.Add(HandshakeProof(tok, port, nonce!));
        var body = new JsonObject { ["ok"] = true, ["server"] = "keysight", ["version"] = ServerVersion, ["proofs"] = proofs };
        return (200, Encoding.UTF8.GetBytes(body.ToJsonString(CompactJson)));
    }

    /// <summary>
    /// Client side: asks the listener at baseUrl for a handshake proof and checks it against the token the client
    /// would send. True only when the listener demonstrably holds that token. False (nothing listening, a timeout,
    /// an older KeySight without the route, or a foreign program) means the token must not be sent there.
    /// </summary>
    public static bool VerifyLiveServer(string baseUrl, string token, TimeSpan connectTimeout, TimeSpan readTimeout)
    {
        if (string.IsNullOrEmpty(token) || !Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri)) return false;
        string nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        string expected = HandshakeProof(token, uri.Port, nonce);
        try
        {
            using var handler = new SocketsHttpHandler { ConnectTimeout = connectTimeout, UseProxy = false, AllowAutoRedirect = false };
            using var http = new HttpClient(handler) { Timeout = connectTimeout + readTimeout };
            using var resp = http.GetAsync($"{baseUrl}/{HandshakeRoute}?nonce={nonce}").GetAwaiter().GetResult();
            if ((int)resp.StatusCode != 200) return false;
            var obj = JsonNode.Parse(resp.Content.ReadAsStringAsync().GetAwaiter().GetResult()) as JsonObject;
            if (obj?["proofs"] is not JsonArray proofs) return false;
            bool ok = false;
            foreach (var p in proofs)
                if (p is JsonValue v && v.TryGetValue<string>(out var s) && ConstantTimeEquals(s, expected)) ok = true;
            return ok;
        }
        catch
        {
            return false;
        }
    }

    // -----------------------------------------------------------------------
    // HTTP Listener & SSE Server
    // -----------------------------------------------------------------------

    /// <summary>At most this many connections are served at once (SSE streams included); the rest get an immediate 503.</summary>
    public const int MaxConnections = 32;
    /// <summary>At most this many of them may be SSE streams; the cap is checked before anything is written.</summary>
    public const int MaxSseClients = 16;
    /// <summary>Headers and body of a request must arrive within this time, however slowly they trickle in.</summary>
    public static readonly TimeSpan RequestDeadline = TimeSpan.FromSeconds(10);

    private readonly SemaphoreSlim _connectionSlots = new(MaxConnections, MaxConnections);
    private int _sseCount;

    private static readonly byte[] TooManyConnectionsResponse = Encoding.ASCII.GetBytes(
        "HTTP/1.1 503 Service Unavailable\r\nContent-Type: application/json; charset=utf-8\r\nCache-Control: no-store\r\n" +
        "Retry-After: 1\r\nContent-Length: 43\r\nConnection: close\r\n\r\n{\"ok\":false,\"error\":\"too_many_connections\"}");

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener != null)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch { break; }
            if (!_connectionSlots.Wait(0))
            {
                _ = Task.Run(() => RejectBusyAsync(client));
                continue;
            }
            _ = Task.Run(async () =>
            {
                try { await HandleClientAsync(client, ct).ConfigureAwait(false); }
                finally { _connectionSlots.Release(); }
            });
        }
    }

    private static async Task RejectBusyAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                await client.GetStream().WriteAsync(TooManyConnectionsResponse, cts.Token).ConfigureAwait(false);
            }
            catch { }
        }
    }

    private static int FindHeaderEnd(byte[] buf, int count)
    {
        for (int i = 0; i <= count - 4; i++)
            if (buf[i] == '\r' && buf[i + 1] == '\n' && buf[i + 2] == '\r' && buf[i + 3] == '\n')
                return i;
        return -1;
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 10000;
                client.SendTimeout = 15000;
                using var stream = client.GetStream();

                const int maxRequestBytes = 524288;
                using var reqMs = new MemoryStream();
                var chunk = new byte[8192];
                int headerEnd = -1;
                int contentLength = 0;
                // ReceiveTimeout does not apply to async reads: bound the whole request explicitly.
                using var readDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                readDeadline.CancelAfter(RequestDeadline);

                while (reqMs.Length < maxRequestBytes)
                {
                    int read = await stream.ReadAsync(chunk, readDeadline.Token).ConfigureAwait(false);
                    if (read <= 0) break;
                    reqMs.Write(chunk, 0, read);
                    var arr = reqMs.GetBuffer();
                    int total = (int)reqMs.Length;
                    if (headerEnd < 0)
                    {
                        headerEnd = FindHeaderEnd(arr, total);
                        if (headerEnd >= 0)
                        {
                            var hdrStr = Encoding.ASCII.GetString(arr, 0, headerEnd);
                            foreach (var hln in hdrStr.Split("\r\n").Skip(1))
                            {
                                if (hln.StartsWith("content-length:", StringComparison.OrdinalIgnoreCase) &&
                                    int.TryParse(hln["content-length:".Length..].Trim(), out int cl))
                                {
                                    contentLength = Math.Clamp(cl, 0, maxRequestBytes);
                                    break;
                                }
                            }
                        }
                    }
                    if (headerEnd >= 0 && total >= headerEnd + 4 + contentLength)
                        break;
                }

                if (headerEnd < 0) return;
                var fullBuf = reqMs.ToArray();
                var headerText = Encoding.UTF8.GetString(fullBuf, 0, headerEnd);
                int bodyOff = headerEnd + 4;
                int bodyLen = Math.Min(contentLength, Math.Max(0, fullBuf.Length - bodyOff));
                var reqBody = bodyLen > 0 ? fullBuf[bodyOff..(bodyOff + bodyLen)] : Array.Empty<byte>();

                var lines = headerText.Split("\r\n");
                if (lines.Length == 0) return;
                var firstParts = lines[0].Split(' ');
                if (firstParts.Length < 2) return;

                string method = firstParts[0].ToUpperInvariant();
                string rawPath = firstParts[1];
                int qIdx = rawPath.IndexOf('?');
                string routeKey = (qIdx >= 0 ? rawPath[..qIdx] : rawPath).TrimStart('/');
                string queryString = qIdx >= 0 ? rawPath[(qIdx + 1)..] : "";

                bool hasOrigin = false;
                string? bearerToken = null;
                var reqHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var ln in lines.Skip(1))
                {
                    if (string.IsNullOrEmpty(ln)) break;
                    int colon = ln.IndexOf(':');
                    if (colon > 0)
                    {
                        string hk = ln[..colon].Trim();
                        string hv = ln[(colon + 1)..].Trim();
                        reqHeaders[hk] = hv;
                    }
                    if (ln.StartsWith("origin:", StringComparison.OrdinalIgnoreCase))
                        hasOrigin = true;
                    else if (ln.StartsWith("authorization:", StringComparison.OrdinalIgnoreCase))
                    {
                        var av = ln["authorization:".Length..].Trim();
                        if (av.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                            bearerToken = av["Bearer ".Length..].Trim();
                    }
                }

                // 1. CSRF / DNS-Rebinding Guard: reject any request with browser Origin: header
                if (hasOrigin)
                {
                    await WriteHttpResponseAsync(stream, 403, "application/json",
                        Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"browser_origin_forbidden\"}"),
                        null, method == "HEAD", ct).ConfigureAwait(false);
                    return;
                }

                // 2. DNS-Rebinding Guard: a loopback caller must address this listener by a loopback name
                var remoteIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address;
                bool loopbackPeer = remoteIp != null && IPAddress.IsLoopback(remoteIp);
                reqHeaders.TryGetValue("Host", out var hostHeader);
                if (loopbackPeer && !IsAllowedLocalHost(hostHeader, Port))
                {
                    await WriteHttpResponseAsync(stream, 403, "application/json",
                        Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"host_header_forbidden\"}"),
                        null, method == "HEAD", ct).ConfigureAwait(false);
                    return;
                }

                // 3. Server handshake (no token: it only proves this listener holds the client's token)
                if (string.Equals(routeKey, HandshakeRoute, StringComparison.OrdinalIgnoreCase))
                {
                    var (hsStatus, hsBody) = BuildHandshakeResponse(method, queryString, loopbackPeer, Port);
                    await WriteHttpResponseAsync(stream, hsStatus, "application/json", hsBody, null, method == "HEAD", ct).ConfigureAwait(false);
                    return;
                }

                // 3b. Bearer Token Guard: required on every other route, loopback included
                if (!AuthorizeRequest(remoteIp, bearerToken))
                {
                    string denyBody = loopbackPeer
                        ? "{\"ok\":false,\"error\":\"unauthorized_bearer_token\",\"hint\":\"Send 'Authorization: Bearer <token>'. Run KeySightWin.exe --mcp-config to get a client snippet with the local token.\"}"
                        : "{\"ok\":false,\"error\":\"unauthorized_or_loopback_required\"}";
                    await WriteHttpResponseAsync(stream, 403, "application/json",
                        Encoding.UTF8.GetBytes(denyBody),
                        null, method == "HEAD", ct).ConfigureAwait(false);
                    return;
                }

                // 4. POST bodies must be declared as JSON
                reqHeaders.TryGetValue("Content-Type", out var contentTypeHeader);
                if (method == "POST" && !IsJsonContentType(contentTypeHeader))
                {
                    await WriteHttpResponseAsync(stream, 415, "application/json",
                        Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"unsupported_media_type\",\"hint\":\"Use Content-Type: application/json.\"}"),
                        null, false, ct).ConfigureAwait(false);
                    return;
                }

                // 5. Live SSE stream: GET /api/v1/events
                if (string.Equals(routeKey, "api/v1/events", StringComparison.OrdinalIgnoreCase) && method == "GET")
                {
                    var sseCfg = KeySightSharedConfig.LoadConfig();
                    if (!KeySightSharedConfig.IsMcpEnabled(sseCfg))
                    {
                        await WriteHttpResponseAsync(stream, 503, "application/json",
                            JsonSerializer.SerializeToUtf8Bytes(AgentDisabledResult(sseCfg), CompactJson),
                            null, false, ct).ConfigureAwait(false);
                        return;
                    }
                    await HandleSseClientAsync(stream, ct).ConfigureAwait(false);
                    return;
                }

                int status;
                string contentType;
                byte[] bodyBytes;
                Dictionary<string, string>? extra;
                try
                {
                    (status, contentType, bodyBytes, extra) =
                        await HandleHttpAsync(method, routeKey, queryString, reqBody, reqHeaders).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Any route that throws still gets an answer instead of a silently closed connection.
                    PersistenceStore.Log($"[mcp] {method} /{routeKey} failed: {ex.GetType().Name}: {ex.Message}");
                    (status, contentType, bodyBytes, extra) = (500, "application/json",
                        JsonSerializer.SerializeToUtf8Bytes(new { ok = false, error = "internal_error", detail = ex.Message }, CompactJson), null);
                }
                await WriteHttpResponseAsync(stream, status, contentType, bodyBytes, extra, method == "HEAD", ct).ConfigureAwait(false);
            }
            catch { }
        }
    }

    private static async Task WriteHttpResponseAsync(
        NetworkStream stream,
        int status,
        string contentType,
        byte[] body,
        Dictionary<string, string>? extraHeaders,
        bool isHead,
        CancellationToken ct)
    {
        string reason = status switch
        {
            200 => "OK",
            202 => "Accepted",
            204 => "No Content",
            400 => "Bad Request",
            403 => "Forbidden",
            404 => "Not Found",
            405 => "Method Not Allowed",
            415 => "Unsupported Media Type",
            503 => "Service Unavailable",
            _ => "OK"
        };
        var sb = new StringBuilder();
        sb.Append($"HTTP/1.1 {status} {reason}\r\n");
        if (!string.IsNullOrEmpty(contentType))
            sb.Append($"Content-Type: {contentType}; charset=utf-8\r\n");
        sb.Append("Cache-Control: no-store\r\n");
        sb.Append("X-Content-Type-Options: nosniff\r\n");
        sb.Append($"Content-Length: {body.Length}\r\n");
        if (extraHeaders != null)
            foreach (var kv in extraHeaders)
                sb.Append($"{kv.Key}: {kv.Value}\r\n");
        sb.Append("Connection: close\r\n\r\n");

        var hdrBytes = Encoding.ASCII.GetBytes(sb.ToString());
        await stream.WriteAsync(hdrBytes, ct).ConfigureAwait(false);
        if (!isHead && body.Length > 0)
            await stream.WriteAsync(body, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    public void BroadcastSseEvent(string eventName, string jsonData)
    {
        if (_sseClients.IsEmpty) return;
        var payload = Encoding.UTF8.GetBytes($"event: {eventName}\ndata: {jsonData.Replace("\r", "").Replace("\n", " ")}\n\n");
        foreach (var kv in _sseClients)
        {
            long id = kv.Key;
            var (stream, wlock) = kv.Value;
            _ = Task.Run(async () =>
            {
                if (!await wlock.WaitAsync(1500).ConfigureAwait(false)) return;
                try
                {
                    await stream.WriteAsync(payload).ConfigureAwait(false);
                    await stream.FlushAsync().ConfigureAwait(false);
                }
                catch
                {
                    _sseClients.TryRemove(id, out _);
                    try { stream.Close(); } catch { }
                }
                finally { wlock.Release(); }
            });
        }
    }

    private async Task HandleSseClientAsync(NetworkStream stream, CancellationToken ct)
    {
        // Reserve a stream slot atomically, before anything is written.
        if (Interlocked.Increment(ref _sseCount) > MaxSseClients)
        {
            Interlocked.Decrement(ref _sseCount);
            var full = Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"too_many_sse_clients\"}");
            await WriteHttpResponseAsync(stream, 503, "application/json", full, null, false, ct).ConfigureAwait(false);
            return;
        }
        try
        {
            await StreamSseAsync(stream, ct).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _sseCount);
        }
    }

    private async Task StreamSseAsync(NetworkStream stream, CancellationToken ct)
    {
        var hdr = Encoding.ASCII.GetBytes(
            "HTTP/1.1 200 OK\r\n" +
            "Content-Type: text/event-stream; charset=utf-8\r\n" +
            "Cache-Control: no-cache, no-transform\r\n" +
            "X-Content-Type-Options: nosniff\r\n" +
            "Connection: keep-alive\r\n" +
            "X-Accel-Buffering: no\r\n\r\n");
        await stream.WriteAsync(hdr, ct).ConfigureAwait(false);

        var initJson = BuildSseStatusJson();
        var initBytes = Encoding.UTF8.GetBytes($"event: status\ndata: {initJson.Replace("\r", "").Replace("\n", " ")}\n\n");
        await stream.WriteAsync(initBytes, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);

        long id = Interlocked.Increment(ref _sseSeq);
        var wlock = new SemaphoreSlim(1, 1);
        _sseClients[id] = (stream, wlock);
        var ping = Encoding.ASCII.GetBytes(": ping\n\n");
        try
        {
            while (!ct.IsCancellationRequested && _sseClients.ContainsKey(id))
            {
                await Task.Delay(20000, ct).ConfigureAwait(false);
                if (!await wlock.WaitAsync(2000, ct).ConfigureAwait(false)) break;
                try
                {
                    await stream.WriteAsync(ping, ct).ConfigureAwait(false);
                    await stream.FlushAsync(ct).ConfigureAwait(false);
                }
                finally { wlock.Release(); }
            }
        }
        catch { }
        finally
        {
            // wlock is deliberately not disposed: a broadcast task that took a snapshot of this client may
            // still WaitAsync/Release it, which would throw ObjectDisposedException after Dispose.
            _sseClients.TryRemove(id, out _);
        }
    }

    /// <summary>
    /// The status sent over SSE: the default status without the active app, so a listener cannot follow
    /// which app the user is in. Live usage counters and the HUD search text are never in the status.
    /// </summary>
    public string BuildSseStatusJson()
    {
        var node = JsonSerializer.SerializeToNode(BuildStatusPayload(includeSources: true), CompactJson)!.AsObject();
        node.Remove("active_app");
        return node.ToJsonString(CompactJson);
    }

    // -----------------------------------------------------------------------
    // HTTP Router
    // -----------------------------------------------------------------------

    public async Task<(int StatusCode, string ContentType, byte[] Body, Dictionary<string, string>? ExtraHeaders)> HandleHttpAsync(
        string method,
        string routeKey,
        string queryString,
        byte[] body,
        Dictionary<string, string> headers)
    {
        var cfg = KeySightSharedConfig.LoadConfig();
        string route = routeKey.Trim('/');

        if (route == ".well-known/agent.json")
        {
            if (method is not ("GET" or "HEAD")) return JsonResp(405, new { ok = false, error = "method_not_allowed" });
            return JsonResp(200, BuildAgentManifest(cfg));
        }

        if (route == "openapi.json")
        {
            if (method is not ("GET" or "HEAD")) return JsonResp(405, new { ok = false, error = "method_not_allowed" });
            return JsonResp(200, BuildOpenApiSchema());
        }

        if (!KeySightSharedConfig.IsMcpEnabled(cfg))
            return JsonResp(503, AgentDisabledResult(cfg));

        if (route == "mcp")
        {
            var extra = new Dictionary<string, string> { ["Mcp-Session-Id"] = _sessionId };
            if (method == "DELETE") return (204, "", Array.Empty<byte>(), extra);
            if (method == "GET")
            {
                return (200, "application/json", JsonSerializer.SerializeToUtf8Bytes(new
                {
                    name = "keysight",
                    version = ServerVersion,
                    platform = "windows",
                    transport = "streamable-http",
                    endpoint = $"http://127.0.0.1:{Port}/mcp",
                    events_sse = $"http://127.0.0.1:{Port}/api/v1/events",
                    openapi = $"http://127.0.0.1:{Port}/openapi.json",
                    manifest = $"http://127.0.0.1:{Port}/.well-known/agent.json"
                }, CompactJson), extra);
            }
            if (method != "POST")
                return (405, "application/json", Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"method_not_allowed\"}"), extra);

            return await HandleMcpRpcHttpAsync(body, extra).ConfigureAwait(false);
        }

        if (method is "GET" or "HEAD")
        {
            var qp = ParseQuery(queryString);
            switch (route)
            {
                case "api/v1/status":
                    return JsonResp(200, BuildStatusPayload(includeSources: true));
                case "api/v1/config":
                    return JsonResp(200, new { ok = true, config = KeySightSharedConfig.RedactConfig(cfg) });
                case "api/v1/apps":
                {
                    var args = new JsonObject();
                    if (qp.TryGetValue("running_only", out var ro)) args["running_only"] = ro.Equals("true", StringComparison.OrdinalIgnoreCase);
                    var (_, res) = await ExecuteToolAsync("keysight_list_apps", args).ConfigureAwait(false);
                    return JsonResp(200, res);
                }
                case "api/v1/conflicts":
                {
                    var args = new JsonObject();
                    if (qp.TryGetValue("app", out var a)) args["app"] = a;
                    if (qp.TryGetValue("conflicts_only", out var co)) args["conflicts_only"] = co.Equals("true", StringComparison.OrdinalIgnoreCase);
                    // Plain GET reads the live catalog (kept current by the config watcher); the RegisterHotKey
                    // occupancy probes only run for an explicit keysight_audit_conflicts tool call.
                    var (_, res) = await ExecuteAuditConflictsAsync(args, refreshWithProbes: false).ConfigureAwait(false);
                    return JsonResp(200, res);
                }
                case "api/v1/shortcuts":
                {
                    var args = new JsonObject();
                    if (qp.TryGetValue("q", out var q)) args["query"] = q;
                    if (qp.TryGetValue("query", out var q2)) args["query"] = q2;
                    if (qp.TryGetValue("app", out var a)) args["app"] = a;
                    if (qp.TryGetValue("category", out var c)) args["category"] = c;
                    if (qp.TryGetValue("keys", out var k)) args["keys"] = k;
                    if (qp.TryGetValue("limit", out var lim) && int.TryParse(lim, out int lv)) args["limit"] = lv;
                    var (_, res) = await ExecuteToolAsync("keysight_search_shortcuts", args).ConfigureAwait(false);
                    return JsonResp(200, res);
                }
            }
        }

        if (method == "POST" && route.StartsWith("api/v1/tool/", StringComparison.Ordinal))
        {
            string toolName = route["api/v1/tool/".Length..];
            JsonObject args;
            try
            {
                args = body.Length > 0 ? (JsonNode.Parse(body)?.AsObject() ?? new JsonObject()) : new JsonObject();
            }
            catch (Exception ex)
            {
                return JsonResp(400, new { ok = false, error = "invalid_json", detail = ex.Message });
            }
            // Same answers as mcp/keysight_mcp.py: a bad argument is 400 invalid_arguments, anything else
            // (a disk error in export_profile, say) is 500 internal_error, never a dropped connection.
            try
            {
                var (ok, res) = await ExecuteToolAsync(toolName, args).ConfigureAwait(false);
                return JsonResp(ok ? 200 : 400, res);
            }
            catch (Exception ex) when (IsArgumentError(ex))
            {
                return JsonResp(400, new { ok = false, error = "invalid_arguments", tool = toolName, detail = ex.Message });
            }
            catch (Exception ex)
            {
                return JsonResp(500, new { ok = false, error = "internal_error", detail = ex.Message });
            }
        }

        return JsonResp(404, new { ok = false, error = "not_found", path = "/" + route });
    }

    /// <summary>Exceptions that mean the caller sent an argument of the wrong type or shape.</summary>
    internal static bool IsArgumentError(Exception ex) =>
        ex is InvalidOperationException or FormatException or ArgumentException or OverflowException or JsonException;

    private async Task<(int, string, byte[], Dictionary<string, string>?)> HandleMcpRpcHttpAsync(byte[] body, Dictionary<string, string> extra)
    {
        if (body.Length == 0)
            return (400, "application/json", JsonRpcErrorBytes(null, -32700, "Empty JSON-RPC payload"), extra);

        JsonNode? parsed;
        try { parsed = JsonNode.Parse(body); }
        catch (Exception ex)
        {
            return (400, "application/json", JsonRpcErrorBytes(null, -32700, $"Parse error: {ex.Message}"), extra);
        }

        if (parsed is not JsonObject req)
            return (400, "application/json", JsonRpcErrorBytes(null, -32600, "Invalid JSON-RPC request object"), extra);

        var resp = await ProcessJsonRpcAsync(req).ConfigureAwait(false);
        if (resp == null) return (202, "", Array.Empty<byte>(), extra);
        return (200, "application/json", Encoding.UTF8.GetBytes(resp.ToJsonString(CompactJson)), extra);
    }

    public async Task<JsonObject?> ProcessJsonRpcAsync(JsonObject req)
    {
        var method = GetString(req, "method") ?? "";
        bool hasId = req.ContainsKey("id");
        JsonNode? idNode = hasId ? req["id"]?.DeepClone() : null;
        var paramObj = req["params"] as JsonObject ?? new JsonObject();

        if (!hasId || method.StartsWith("notifications/", StringComparison.Ordinal))
            return null;

        try
        {
            switch (method)
            {
                case "initialize":
                {
                    var reqVer = paramObj["protocolVersion"]?.GetValue<string>() ?? KeySightSpec.FallbackProtocolVersion;
                    var negotiated = SupportedProtocols.Contains(reqVer) ? reqVer : KeySightSpec.FallbackProtocolVersion;
                    var result = new JsonObject
                    {
                        ["protocolVersion"] = negotiated,
                        ["capabilities"] = new JsonObject
                        {
                            ["tools"] = new JsonObject { ["listChanged"] = false },
                            ["resources"] = new JsonObject { ["subscribe"] = false, ["listChanged"] = false },
                            ["prompts"] = new JsonObject { ["listChanged"] = false }
                        },
                        ["serverInfo"] = new JsonObject
                        {
                            ["name"] = KeySightSpec.ServerName,
                            ["title"] = KeySightSpec.ServerTitle,
                            ["version"] = ServerVersion
                        },
                        ["instructions"] = KeySightSpec.Instructions
                    };
                    return JsonRpcResult(idNode, result);
                }

                case "ping":
                    return JsonRpcResult(idNode, new JsonObject());

                case "tools/list":
                    return JsonRpcResult(idNode, new JsonObject { ["tools"] = BuildToolsList() });

                case "tools/call":
                {
                    var toolName = paramObj["name"]?.GetValue<string>() ?? "";
                    if (paramObj["arguments"] is not (null or JsonObject))
                        return JsonRpcError(idNode, -32602, "Invalid params: tools/call arguments must be a JSON object");
                    var args = paramObj["arguments"] as JsonObject ?? new JsonObject();
                    var (ok, payload) = await ExecuteToolAsync(toolName, args).ConfigureAwait(false);
                    var payloadNode = JsonSerializer.SerializeToNode(payload, CompactJson);
                    var textJson = payloadNode?.ToJsonString(PrettyJson) ?? "{}";
                    return JsonRpcResult(idNode, new JsonObject
                    {
                        ["content"] = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = textJson } },
                        ["structuredContent"] = payloadNode,
                        ["isError"] = !ok
                    });
                }

                case "resources/list":
                    return JsonRpcResult(idNode, new JsonObject { ["resources"] = BuildResourcesList() });

                case "resources/read":
                {
                    var uri = paramObj["uri"]?.GetValue<string>() ?? "";
                    var content = await ReadResourceAsync(uri).ConfigureAwait(false);
                    if (content == null)
                        return JsonRpcError(idNode, -32602, $"Unknown resource URI: {uri}");
                    return JsonRpcResult(idNode, new JsonObject
                    {
                        ["contents"] = new JsonArray
                        {
                            new JsonObject { ["uri"] = uri, ["mimeType"] = "application/json", ["text"] = content }
                        }
                    });
                }

                case "prompts/list":
                    return JsonRpcResult(idNode, new JsonObject { ["prompts"] = BuildPromptsList() });

                case "prompts/get":
                {
                    var pname = paramObj["name"]?.GetValue<string>() ?? "";
                    if (paramObj["arguments"] is not (null or JsonObject))
                        return JsonRpcError(idNode, -32602, "Invalid params: prompts/get arguments must be a JSON object");
                    var pargs = paramObj["arguments"] as JsonObject ?? new JsonObject();
                    var promptRes = GetPrompt(pname, pargs);
                    if (promptRes == null)
                        return JsonRpcError(idNode, -32602, $"Unknown prompt: {pname}");
                    return JsonRpcResult(idNode, promptRes);
                }

                default:
                    return JsonRpcError(idNode, -32601, $"Method not found: {method}");
            }
        }
        catch (Exception ex)
        {
            return JsonRpcError(idNode, -32603, ex.Message);
        }
    }

    // -----------------------------------------------------------------------
    // UI Thread Marshalling Helper
    // -----------------------------------------------------------------------

    private Task<T> RunOnUiAsync<T>(Func<T> fn)
    {
        if (_dispatcher == null) return Task.FromResult(fn());
        if (_dispatcher.CheckAccess()) return Task.FromResult(fn());
        return _dispatcher.InvokeAsync(fn).Task;
    }

    private void EnsureStandaloneCatalog()
    {
        if (_standaloneCatalog != null) return;
        var live = _standaloneParser.ParseAll(includeWin32Probes: false);
        _standaloneSources = new List<string>(live.SyncedSources);
        var merged = new List<ShortcutItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in CuratedCatalog.AllShortcuts)
        {
            var it = raw.Clone();
            if (live.TokenOverrides.TryGetValue(it.Id, out var ov)) it.Tokens = new List<string>(ov);
            if (live.DescriptionOverrides.TryGetValue(it.Id, out var dov)) it.Description = dov;
            if (live.DisabledIds.Contains(it.Id)) it.IsDisabledOnSystem = true;
            seen.Add(it.Id);
            merged.Add(it);
        }
        foreach (var ex in live.ExtraShortcuts)
            if (seen.Add(ex.Id)) merged.Add(ex.Clone());

        foreach (var c in KeySightSharedConfig.LoadCustomShortcuts())
            if (seen.Add(c.Id)) merged.Add(c);

        _standaloneCatalog = merged;
        var audits = new List<HotkeyAuditEntry>(live.AuditEntries.Where(a => a.Status is not ("CONFLICT" or "DUPLICATE")));
        audits.AddRange(LiveConfigParser.DetectLogicalConflicts(merged));
        _standaloneAudits = audits;
    }

    private List<ShortcutItem> GetAllShortcutsSnapshot()
    {
        if (_ctrl != null)
            return RunOnUiAsync(() => _ctrl.AllKnownShortcuts()).GetAwaiter().GetResult();
        EnsureStandaloneCatalog();
        return _standaloneCatalog!;
    }

    // -----------------------------------------------------------------------
    // 10 MCP Tools Execution
    // -----------------------------------------------------------------------

    public async Task<(bool Ok, object Payload)> ExecuteToolAsync(string name, JsonObject args)
    {
        switch (name)
        {
            case "keysight_status":
                return (true, BuildStatusPayload(GetBool(args, "include_sources", true)));

            case "keysight_search_shortcuts":
                return ExecuteSearchShortcuts(args);

            case "keysight_list_apps":
                return await ExecuteListAppsAsync(args).ConfigureAwait(false);

            case "keysight_audit_conflicts":
                return await ExecuteAuditConflictsAsync(args).ConfigureAwait(false);

            case "keysight_overlay":
                return await ExecuteOverlayAsync(args).ConfigureAwait(false);

            case "keysight_custom_shortcuts":
                return await ExecuteCustomShortcutsAsync(args).ConfigureAwait(false);

            case "keysight_trainer":
                return await ExecuteTrainerAsync(args).ConfigureAwait(false);

            case "keysight_keychron":
                return await ExecuteKeychronAsync(args).ConfigureAwait(false);

            case "keysight_config":
                return await ExecuteConfigAsync(args).ConfigureAwait(false);

            case "keysight_reload":
                return await ExecuteReloadAsync(args).ConfigureAwait(false);

            default:
                return (false, new
                {
                    ok = false,
                    error = "unknown_tool",
                    tool = name,
                    hint = "Call tools/list to inspect supported KeySight MCP tools."
                });
        }
    }

    private object BuildStatusPayload(bool includeSources)
    {
        var cfg = KeySightSharedConfig.LoadConfig();
        if (_ctrl != null)
        {
            return RunOnUiAsync(() =>
            {
                int dueCount = _ctrl.CuratedAndConfigShortcuts.Count(s =>
                    !_ctrl.State.Cards.TryGetValue(s.Id, out var c) || c.IsDue);
                return (object)new
                {
                    ok = true,
                    platform = "windows",
                    version = ServerVersion,
                    mode = "embedded_live",
                    running = true,
                    pid = Environment.ProcessId,
                    active_app = new
                    {
                        name = _ctrl.ActiveAppName,
                        process = _ctrl.ActiveAppProcess,
                        canonical_id = _ctrl.CanonicalActiveAppId
                    },
                    overlay = new
                    {
                        hud_visible = _ctrl.IsHudVisible,
                        peek_mode = _ctrl.IsHudPeekMode,
                        scope = _ctrl.HudScope.ToString(),
                        selected_app_filter = _ctrl.SelectedAppFilterId,
                        xray_active = _ctrl.IsXRayActive,
                        pinned_strip_visible = _ctrl.IsPinnedStripVisible,
                        trainer_open = _ctrl.IsTrainerOpen
                    },
                    catalog = new
                    {
                        total_shortcuts = _ctrl.CuratedAndConfigShortcuts.Count,
                        apps_count = CuratedCatalog.AllProfiles.Count,
                        custom_shortcuts = _ctrl.State.CustomShortcuts.Count,
                        live_menu_items = _ctrl.LiveMenuShortcuts.Count,
                        keychron_shortcuts = _ctrl.KeychronFirmwareShortcuts.Count
                    },
                    live_parsers = includeSources ? _ctrl.SyncedConfigSources : null,
                    conflicts_count = _ctrl.AuditEntries.Count(a => a.IsConflict),
                    audit_entries_count = _ctrl.AuditEntries.Count,
                    hooks_running = _ctrl.EventEngine.IsRunning,
                    trainer = new
                    {
                        mastered = _ctrl.State.MasteredIds.Count,
                        pinned = _ctrl.State.PinnedIds.Count,
                        tracked_cards = _ctrl.State.Cards.Count,
                        due_cards = dueCount,
                        daily_streak_days = _ctrl.State.DailyStreakDays
                    },
                    keychron = new
                    {
                        connected = _ctrl.KeychronSnapshot != null,
                        product = _ctrl.KeychronSnapshot?.ProductName ?? "Keychron Q12 HE",
                        via_version = _ctrl.KeychronSnapshot?.ViaProtocolVersion ?? 0,
                        layers = _ctrl.KeychronSnapshot?.LayerCount ?? 8,
                        hardware_flash_enabled = KeySightSharedConfig.IsHardwareFlashAllowed(cfg)
                    },
                    mcp = new
                    {
                        enabled = KeySightSharedConfig.IsMcpEnabled(cfg),
                        port = Port,
                        endpoint = $"http://127.0.0.1:{Port}/mcp",
                        sse_endpoint = $"http://127.0.0.1:{Port}/api/v1/events",
                        openapi_endpoint = $"http://127.0.0.1:{Port}/openapi.json",
                        auth_required = true,
                        auth_configured = true
                    },
                    config_dir = KeySightSharedConfig.ConfigDir
                };
            }).GetAwaiter().GetResult();
        }

        EnsureStandaloneCatalog();
        var tr = KeySightSharedConfig.LoadTrainerStats();
        return new
        {
            ok = true,
            platform = "windows",
            version = ServerVersion,
            mode = "standalone_stdio",
            running = false,
            catalog = new
            {
                total_shortcuts = _standaloneCatalog!.Count,
                apps_count = CuratedCatalog.AllProfiles.Count,
                custom_shortcuts = KeySightSharedConfig.LoadCustomShortcuts().Count,
                live_menu_items = 0,
                keychron_shortcuts = 0
            },
            live_parsers = includeSources ? _standaloneSources : null,
            conflicts_count = _standaloneAudits!.Count(a => a.IsConflict),
            trainer = new
            {
                mastered = (tr["mastered_ids"] as JsonArray)?.Count ?? 0,
                pinned = (tr["pinned_ids"] as JsonArray)?.Count ?? 0,
                tracked_cards = (tr["cards"] as JsonObject)?.Count ?? 0,
                daily_streak_days = tr["daily_streak_days"]?.GetValue<int>() ?? 1
            },
            mcp = new
            {
                enabled = KeySightSharedConfig.IsMcpEnabled(cfg),
                port = Port,
                endpoint = $"http://127.0.0.1:{Port}/mcp",
                auth_required = true,
                auth_configured = true
            },
            config_dir = KeySightSharedConfig.ConfigDir,
            hint = "Start KeySightWin.exe --tray for live HUD overlay, active-window UIA scraping, and Keychron USB HID."
        };
    }

    private (bool, object) ExecuteSearchShortcuts(JsonObject args)
    {
        string query = (GetString(args, "query") ?? "").Trim();
        string app = (GetString(args, "app") ?? "").Trim();
        string category = (GetString(args, "category") ?? "").Trim();
        string keys = (GetString(args, "keys") ?? "").Trim();
        bool globalOnly = GetBool(args, "global_only", false);
        bool essentialOnly = GetBool(args, "essential_only", false);
        bool includeDisabled = GetBool(args, "include_disabled", true);
        int limit = Math.Clamp(GetInt(args, "limit") ?? 25, 1, 200);

        var pool = GetAllShortcutsSnapshot();
        string activeAppId = _ctrl != null ? RunOnUiAsync(() => _ctrl.CanonicalActiveAppId).GetAwaiter().GetResult() : "";

        IEnumerable<ShortcutItem> filtered = pool;
        if (globalOnly) filtered = filtered.Where(s => s.IsGlobal);
        if (essentialOnly) filtered = filtered.Where(s => s.Essential);
        if (!includeDisabled) filtered = filtered.Where(s => !s.IsDisabledOnSystem);
        if (!string.IsNullOrEmpty(app))
        {
            filtered = filtered.Where(s =>
                s.AppId.Contains(app, StringComparison.OrdinalIgnoreCase) ||
                s.AppName.Contains(app, StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrEmpty(category))
        {
            filtered = filtered.Where(s => s.Category.Contains(category, StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrEmpty(keys))
        {
            var normSearchToks = KeyCodeMap.ParseStringChordToTokens(keys);
            string normSearch = string.Join(" ", normSearchToks).ToLowerInvariant();
            string rawLow = keys.ToLowerInvariant();
            filtered = filtered.Where(s =>
                s.KeyString.Contains(rawLow, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(normSearch) && s.KeyString.Contains(normSearch, StringComparison.OrdinalIgnoreCase)) ||
                string.Join("+", s.Tokens).Contains(rawLow, StringComparison.OrdinalIgnoreCase));
        }

        List<ShortcutItem> matched;
        if (!string.IsNullOrEmpty(query))
        {
            string qLow = query.ToLowerInvariant();
            var terms = qLow.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            matched = filtered
                .Select(it => (Item: it, Score: ScoreShortcut(it, qLow, terms, activeAppId)))
                .Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score)
                .ThenByDescending(x => x.Item.Essential)
                .Select(x => x.Item)
                .ToList();
        }
        else
        {
            matched = filtered
                .OrderByDescending(s => s.AppId.Equals(activeAppId, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(s => s.Essential)
                .ThenBy(s => s.AppName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(s => s.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        var items = matched.Take(limit).Select(SerializeShortcut).ToList();
        return (true, new
        {
            ok = true,
            total_matches = matched.Count,
            returned = items.Count,
            query,
            app,
            shortcuts = items
        });
    }

    private static int ScoreShortcut(ShortcutItem it, string qLow, string[] terms, string activeAppId)
    {
        string hay = $"{it.Title} {it.Description} {it.AppName} {it.AppId} {it.Category} {it.KeyString} {string.Join(" ", it.Keywords)}".ToLowerInvariant();
        foreach (var t in terms)
            if (!hay.Contains(t)) return 0;

        int score = 10;
        string tl = it.Title.ToLowerInvariant();
        if (tl == qLow) score += 120;
        else if (tl.StartsWith(qLow)) score += 80;
        else if (tl.Contains(qLow)) score += 50;
        if (it.AppName.Contains(qLow, StringComparison.OrdinalIgnoreCase)) score += 35;
        if (it.KeyString.Contains(qLow, StringComparison.OrdinalIgnoreCase)) score += 30;
        if (it.Description.Contains(qLow, StringComparison.OrdinalIgnoreCase)) score += 15;
        if (!string.IsNullOrEmpty(activeAppId) && it.AppId.Equals(activeAppId, StringComparison.OrdinalIgnoreCase)) score += 20;
        if (it.Essential) score += 8;
        return score;
    }

    // -----------------------------------------------------------------------
    // Untrusted text: everything not from KeySight's own curated catalog was written by someone else (other
    // apps' menus and configs, extensions, scripts, or whoever saved a custom shortcut). It reaches agents as
    // data: tagged with its provenance, stripped of control and invisible formatting characters, and
    // length-limited. The same rules apply in the Python and Swift servers.
    // -----------------------------------------------------------------------

    public const string ProvenanceCurated = "curated";
    public const string ProvenanceUser = "user";
    public const string ProvenanceThirdParty = "third_party_untrusted";
    public const int UntrustedTitleMax = 160;
    public const int UntrustedTextMax = 400;
    public const int UntrustedNameMax = 80;

    private static readonly Lazy<HashSet<string>> CuratedIds = new(() =>
        new HashSet<string>(CuratedCatalog.AllShortcuts.Select(s => s.Id), StringComparer.OrdinalIgnoreCase));

    public static string Provenance(ShortcutItem s) =>
        s.Source is ShortcutSource.Custom or ShortcutSource.UserOverride || s.IsCustom ? ProvenanceUser
        : CuratedIds.Value.Contains(s.Id) ? ProvenanceCurated
        : ProvenanceThirdParty;

    /// <summary>Each curated shortcut's own description: live parsers may replace it with text built from other apps' config files.</summary>
    private static readonly Lazy<Dictionary<string, string>> CuratedDescriptions = new(() =>
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in CuratedCatalog.AllShortcuts) d.TryAdd(s.Id, s.Description ?? "");
        return d;
    });

    /// <summary>True when the description is the curated catalog's own text (not a live-config override).</summary>
    private static bool HasCuratedDescription(ShortcutItem s) =>
        CuratedDescriptions.Value.TryGetValue(s.Id, out var curated) && string.Equals(curated, s.Description ?? "", StringComparison.Ordinal);

    /// <summary>
    /// Control, format (zero-width, bidi, tag) and line/paragraph-separator characters become spaces, runs of
    /// whitespace collapse to one space, and the result is cut to maxLen code points (ending in an ellipsis).
    /// </summary>
    public static string UntrustedText(string? value, int maxLen)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var runes = new List<Rune>(value.Length);
        bool pendingSpace = false;
        foreach (var rune in value.EnumerateRunes())
        {
            var cat = Rune.GetUnicodeCategory(rune);
            bool blank = Rune.IsWhiteSpace(rune) || cat is UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
            if (blank) { pendingSpace = runes.Count > 0; continue; }
            if (pendingSpace) { runes.Add(new Rune(' ')); pendingSpace = false; }
            runes.Add(rune);
        }
        if (runes.Count <= maxLen) return string.Concat(runes);
        return string.Concat(runes.Take(Math.Max(0, maxLen - 1))).TrimEnd() + "…";
    }

    internal static object SerializeShortcut(ShortcutItem s)
    {
        string provenance = Provenance(s);
        bool foreign = provenance != ProvenanceCurated;
        // A curated shortcut can still carry a description that a live parser built from another app's config file.
        bool foreignDescription = foreign || !HasCuratedDescription(s);
        return new
        {
            id = s.Id,
            app_id = s.AppId,
            app_name = foreign ? UntrustedText(s.AppName, UntrustedNameMax) : s.AppName,
            category = foreign ? UntrustedText(s.Category, UntrustedNameMax) : s.Category,
            title = foreign ? UntrustedText(s.Title, UntrustedTitleMax) : s.Title,
            description = foreignDescription ? UntrustedText(s.Description, UntrustedTextMax) : s.Description,
            tokens = s.Tokens,
            key_string = s.KeyString,
            source = s.Source.ToString(),
            provenance,
            essential = s.Essential,
            is_global = s.IsGlobal,
            is_custom = s.IsCustom,
            is_overridden = s.IsOverridden,
            is_disabled = s.IsDisabledOnSystem,
            conflict_note = s.ConflictNote == null ? null : UntrustedText(s.ConflictNote, UntrustedTextMax)
        };
    }

    private async Task<(bool, object)> ExecuteListAppsAsync(JsonObject args)
    {
        bool includeGlobal = GetBool(args, "include_global_layers", true);
        bool runningOnly = GetBool(args, "running_only", false);

        var all = GetAllShortcutsSnapshot();
        var runningSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_ctrl != null)
        {
            await RunOnUiAsync(() =>
            {
                _ctrl.RefreshRunningApps();
                foreach (var r in _ctrl.RunningApps)
                {
                    runningSet.Add(r.ProcessName);
                    var p = CuratedCatalog.ProfileForProcess(r.ProcessName);
                    if (p != null) runningSet.Add(p.Id);
                }
                return true;
            }).ConfigureAwait(false);
        }

        var grouped = all.GroupBy(s => s.AppId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var apps = new List<object>();
        var coveredIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var prof in CuratedCatalog.AllProfiles)
        {
            if (!includeGlobal && prof.IsGlobalLayer) continue;
            bool isRunning = prof.IsGlobalLayer || runningSet.Contains(prof.Id) || prof.ProcessNames.Any(runningSet.Contains);
            if (runningOnly && !isRunning) continue;
            coveredIds.Add(prof.Id);
            grouped.TryGetValue(prof.Id, out var scList);
            apps.Add(new
            {
                id = prof.Id,
                display_name = prof.DisplayName,
                short_name = prof.ShortName,
                is_global_layer = prof.IsGlobalLayer,
                running = isRunning,
                shortcut_count = scList?.Count ?? 0,
                essential_count = scList?.Count(x => x.Essential) ?? 0,
                summary = prof.Summary
            });
        }

        // Include any custom app IDs not in CuratedCatalog.AllProfiles
        foreach (var kv in grouped)
        {
            if (coveredIds.Contains(kv.Key)) continue;
            if (runningOnly) continue;
            var first = kv.Value[0];
            string appName = UntrustedText(first.AppName, UntrustedNameMax); // custom or live-synced: not curated text
            apps.Add(new
            {
                id = kv.Key,
                display_name = appName,
                short_name = appName,
                is_global_layer = kv.Value.All(x => x.IsGlobal),
                running = false,
                shortcut_count = kv.Value.Count,
                essential_count = kv.Value.Count(x => x.Essential),
                summary = "User custom or live-synced application profile."
            });
        }

        return (true, new { ok = true, count = apps.Count, apps });
    }

    /// <summary>
    /// Minimum time between two RegisterHotKey occupancy probe runs started through the agent API. The probes
    /// briefly register global hotkeys, so a caller looping keysight_audit_conflicts or keysight_reload must
    /// not be able to hold them or stall the app.
    /// </summary>
    internal static readonly TimeSpan ProbeRefreshInterval = TimeSpan.FromSeconds(30);
    private long _lastProbeRefreshTick = -1_000_000_000L;

    /// <summary>True (and records the time) when the probes may run now; false within ProbeRefreshInterval of the last run.</summary>
    internal bool ClaimProbeRefresh()
    {
        long now = Environment.TickCount64;
        long last = Interlocked.Read(ref _lastProbeRefreshTick);
        if (now - last < (long)ProbeRefreshInterval.TotalMilliseconds) return false;
        return Interlocked.CompareExchange(ref _lastProbeRefreshTick, now, last) == last;
    }

    /// <summary>
    /// The conflict audit. A plain read (GET /api/v1/conflicts, keysight://conflicts) never re-parses or probes:
    /// it reports the live catalog. The keysight_audit_conflicts tool refreshes first, with probes rate-limited.
    /// </summary>
    private async Task<(bool, object)> ExecuteAuditConflictsAsync(JsonObject args, bool refreshWithProbes = true)
    {
        string appFilter = (GetString(args, "app") ?? "").Trim();
        bool conflictsOnly = GetBool(args, "conflicts_only", false);
        bool includeErgonomic = GetBool(args, "include_ergonomic_suggestions", true);

        List<HotkeyAuditEntry> entries;
        List<ShortcutItem> all;
        if (_ctrl != null)
        {
            // Parsing and probes run on a worker thread; the UI thread only merges the result. The RegisterHotKey
            // probes run at most once per ProbeRefreshInterval; otherwise the live catalog (kept current by the
            // config watcher) answers.
            if (refreshWithProbes && ClaimProbeRefresh()) await _ctrl.ReloadLiveConfigAsync(includeWin32Probes: true).ConfigureAwait(false);
            (entries, all) = await RunOnUiAsync(() =>
            {
                return (new List<HotkeyAuditEntry>(_ctrl.AuditEntries), _ctrl.AllKnownShortcuts());
            }).ConfigureAwait(false);
        }
        else
        {
            if (refreshWithProbes) _standaloneCatalog = null; // a plain read uses the last parse
            EnsureStandaloneCatalog();
            entries = new List<HotkeyAuditEntry>(_standaloneAudits!);
            all = _standaloneCatalog!;
        }

        // Also detect per-app duplicate chords (not only global collisions!)
        var perAppDuplicates = new List<HotkeyAuditEntry>();
        foreach (var appGrp in all.Where(s => !s.IsGlobal && !s.IsDisabledOnSystem).GroupBy(s => s.AppId, StringComparer.OrdinalIgnoreCase))
        {
            var byChord = new Dictionary<string, List<ShortcutItem>>(StringComparer.OrdinalIgnoreCase);
            foreach (var it in appGrp)
            {
                var chords = it.PlayableChords;
                if (chords.Count > 2) continue;
                foreach (var ch in chords)
                {
                    if (ch.Modifiers == KeyModifiers.None) continue;
                    if (!byChord.TryGetValue(ch.NormalizedKey, out var lst))
                    {
                        lst = new List<ShortcutItem>();
                        byChord[ch.NormalizedKey] = lst;
                    }
                    if (lst.All(x => !x.Id.Equals(it.Id, StringComparison.OrdinalIgnoreCase)))
                        lst.Add(it);
                }
            }
            foreach (var kv in byChord.Where(x => x.Value.Count > 1))
            {
                var names = string.Join(" vs ", kv.Value.Select(i => i.Title));
                perAppDuplicates.Add(new HotkeyAuditEntry(
                    kv.Value[0].KeyString,
                    $"{kv.Value[0].AppName}: {names}",
                    "APP SHADOW",
                    kv.Value[0].AppName,
                    $"Multiple active shortcuts inside {kv.Value[0].AppName} share chord ({kv.Value[0].KeyString}).",
                    true));
            }
        }

        var combined = entries.Concat(perAppDuplicates).ToList();
        if (!string.IsNullOrEmpty(appFilter))
            combined = combined.Where(e => e.Owner.Contains(appFilter, StringComparison.OrdinalIgnoreCase) || e.Scope.Contains(appFilter, StringComparison.OrdinalIgnoreCase)).ToList();
        if (conflictsOnly)
            combined = combined.Where(e => e.IsConflict).ToList();

        var ergonomicSuggestions = new List<object>();
        if (includeErgonomic)
        {
            if (all.Count(s => s.IsCustom) == 0)
                ergonomicSuggestions.Add(new { area = "custom_shortcuts", suggestion = "No custom user shortcuts defined yet. Use keysight_custom_shortcuts(action='upsert') to index personal macros or launcher chords." });
            if (combined.Any(e => e.Status == "ACTIVE TRAP"))
                ergonomicSuggestions.Add(new { area = "accessibility_trap", suggestion = "Disable StickyKeys 5× Shift hotkey trap in Windows Accessibility settings to prevent modal popups during heavy Shift usage." });
            if (combined.Count(e => e.IsConflict) == 0)
                ergonomicSuggestions.Add(new { area = "conflict_hygiene", suggestion = "Zero global chord collisions detected across active layers." });
        }

        return (true, new
        {
            ok = true,
            total_entries = combined.Count,
            conflicts_count = combined.Count(e => e.IsConflict),
            entries = combined.Select(e => new
            {
                chord = e.Chord,
                owner = UntrustedText(e.Owner, UntrustedTextMax),
                status = e.Status,
                scope = UntrustedText(e.Scope, UntrustedTitleMax),
                notes = UntrustedText(e.Notes, UntrustedTextMax),
                is_conflict = e.IsConflict
            }).ToList(),
            ergonomic_suggestions = ergonomicSuggestions
        });
    }

    private async Task<(bool, object)> ExecuteOverlayAsync(JsonObject args)
    {
        string action = (GetString(args, "action") ?? "toggle").ToLowerInvariant();
        string? app = GetString(args, "app");
        string? query = GetString(args, "query");
        string? scopeStr = GetString(args, "scope");

        HudScope? parsedScope = scopeStr?.ToLowerInvariant() switch
        {
            "active_app" or "activeapp" => HudScope.ActiveApp,
            "active_plus" or "activeplus" => HudScope.ActivePlus,
            "global_only" or "globalonly" => HudScope.GlobalOnly,
            "live_menus" or "livemenus" => HudScope.LiveMenus,
            "all_apps" or "allapps" => HudScope.AllApps,
            "practicing" => HudScope.Practicing,
            "missed" => HudScope.Missed,
            "audit_conflicts" or "auditconflicts" => HudScope.AuditConflicts,
            _ => null
        };

        if (_ctrl == null)
        {
            return (false, new
            {
                ok = false,
                error = "gui_app_not_running",
                action,
                hint = "Start KeySightWin.exe --tray to control the live desktop HUD overlay."
            });
        }

        var result = await RunOnUiAsync(() =>
        {
            if (!string.IsNullOrWhiteSpace(app))
            {
                var prof = CuratedCatalog.AllProfiles.FirstOrDefault(p =>
                    p.Id.Equals(app, StringComparison.OrdinalIgnoreCase) ||
                    p.DisplayName.Contains(app, StringComparison.OrdinalIgnoreCase) ||
                    p.ShortName.Equals(app, StringComparison.OrdinalIgnoreCase));
                _ctrl.SelectedAppFilterId = prof?.Id ?? app;
                parsedScope ??= HudScope.AllApps;
            }
            else if (action == "filter" && !string.IsNullOrWhiteSpace(query))
            {
                parsedScope ??= HudScope.AllApps;
            }

            switch (action)
            {
                case "show":
                    _ctrl.ToggleHud(forceOpen: true, scope: parsedScope, initialQuery: query);
                    break;
                case "hide":
                    _ctrl.HideHud();
                    break;
                case "toggle":
                    _ctrl.ToggleHud(forceOpen: false, scope: parsedScope, initialQuery: query);
                    break;
                case "filter":
                    _ctrl.ToggleHud(forceOpen: true, scope: parsedScope ?? HudScope.AllApps, initialQuery: query ?? "");
                    break;
                case "xray":
                    _ctrl.ToggleXRay();
                    break;
                case "strip":
                    _ctrl.TogglePinnedStrip();
                    break;
                default:
                    return (false, (object)new { ok = false, error = "invalid_action", action, supported = new[] { "show", "hide", "toggle", "filter", "xray", "strip" } });
            }

            return (true, (object)new
            {
                ok = true,
                action,
                hud_visible = _ctrl.IsHudVisible,
                scope = _ctrl.HudScope.ToString(),
                selected_app_filter = _ctrl.SelectedAppFilterId,
                // Echo only the query this call set: the HUD's own search box holds what the user typed.
                search_query = query ?? "",
                xray_active = _ctrl.IsXRayActive,
                pinned_strip_visible = _ctrl.IsPinnedStripVisible
            });
        }).ConfigureAwait(false);

        if (result.Item1) BroadcastSseEvent("overlay", JsonSerializer.Serialize(result.Item2, CompactJson));
        return result;
    }

    private async Task<(bool, object)> ExecuteCustomShortcutsAsync(JsonObject args)
    {
        string action = (GetString(args, "action") ?? "list").ToLowerInvariant();

        List<ShortcutItem> GetList()
        {
            if (_ctrl != null) return RunOnUiAsync(() => _ctrl.State.CustomShortcuts.Select(c => c.Clone()).ToList()).GetAwaiter().GetResult();
            return KeySightSharedConfig.LoadCustomShortcuts();
        }

        // Writes custom_shortcuts.json first; the app's list changes only when that write succeeded.
        async Task<bool> PersistListAsync(List<ShortcutItem> updated, IEnumerable<string>? deletedIds = null)
        {
            // Deleted ids go into deleted_ids, so the next launch does not re-add them from a stale state.json.
            if (!KeySightSharedConfig.SaveCustomShortcuts(updated, deletedIds)) return false;
            if (_ctrl != null)
            {
                await RunOnUiAsync(() =>
                {
                    _ctrl.State.CustomShortcuts = updated;
                    _ctrl.RebuildCatalog();
                    _ctrl.SaveState();
                    return true;
                }).ConfigureAwait(false);
            }
            else
            {
                _standaloneCatalog = null;
            }
            return true;
        }

        var writeFailed = new { ok = false, error = "custom_shortcuts_write_failed", hint = "~/.config/keysight/custom_shortcuts.json could not be written (locked, read-only or disk full); nothing was changed." };

        switch (action)
        {
            case "list":
            case "export":
            {
                var list = GetList();
                return (true, new
                {
                    ok = true,
                    action,
                    path = KeySightSharedConfig.CustomShortcutsPath,
                    count = list.Count,
                    shortcuts = list.Select(SerializeShortcut).ToList()
                });
            }

            case "upsert":
            {
                string title = (GetString(args, "title") ?? "").Trim();
                if (string.IsNullOrEmpty(title))
                    return (false, new { ok = false, error = "missing_title", hint = "Provide 'title' and 'tokens' (e.g. [\"Ctrl\",\"Alt\",\"K\"] or \"Ctrl+Alt+K\")." });

                var tokens = ParseTokensArg(args["tokens"] ?? args["keys"]);
                if (tokens.Count == 0)
                    return (false, new { ok = false, error = "missing_tokens", hint = "Provide 'tokens' array or chord string (e.g. [\"Ctrl\",\"Alt\",\"K\"]). " });

                string id = (GetString(args, "id") ?? "").Trim();
                if (string.IsNullOrEmpty(id))
                    id = $"custom.{Guid.NewGuid().ToString("N")[..8]}";
                string appId = (GetString(args, "app_id") ?? "layer.custom").Trim();
                string appName = (GetString(args, "app_name") ?? appId).Trim();
                string category = (GetString(args, "category") ?? "Custom").Trim();
                string desc = (GetString(args, "description") ?? "Custom user shortcut.").Trim();
                bool isGlobal = GetBool(args, "is_global", appId.StartsWith("layer.", StringComparison.OrdinalIgnoreCase));
                var kws = ParseStringArray(args["keywords"]);
                if (kws.Count == 0) kws = new() { title.ToLowerInvariant(), appName.ToLowerInvariant(), "custom" };

                var list = GetList();
                var item = new ShortcutItem
                {
                    Id = id,
                    AppId = appId,
                    AppName = appName,
                    Category = category,
                    Title = title,
                    Description = desc,
                    Tokens = tokens,
                    DefaultTokens = new List<string>(tokens),
                    Source = ShortcutSource.Custom,
                    IsGlobal = isGlobal,
                    IsCustom = true,
                    Keywords = kws
                };
                int idx = list.FindIndex(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                bool created = idx < 0;
                if (created) list.Add(item);
                else list[idx] = item;

                if (!await PersistListAsync(list).ConfigureAwait(false)) return (false, writeFailed);
                BroadcastSseEvent("custom_shortcuts", JsonSerializer.Serialize(new { action = "upsert", id, count = list.Count }, CompactJson));
                return (true, new { ok = true, created, shortcut = SerializeShortcut(item), total_custom = list.Count });
            }

            case "delete":
            {
                string id = (GetString(args, "id") ?? "").Trim();
                if (string.IsNullOrEmpty(id))
                    return (false, new { ok = false, error = "missing_id", hint = "Provide custom shortcut 'id' to delete." });
                var list = GetList();
                var removedIds = list.Where(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase)).Select(x => x.Id).ToList();
                if (removedIds.Count == 0)
                    return (false, new { ok = false, error = "not_found", id });
                list.RemoveAll(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                if (!await PersistListAsync(list, removedIds).ConfigureAwait(false)) return (false, writeFailed);
                BroadcastSseEvent("custom_shortcuts", JsonSerializer.Serialize(new { action = "delete", id, count = list.Count }, CompactJson));
                return (true, new { ok = true, deleted = id, remaining_custom = list.Count });
            }

            case "import":
            {
                if (args["shortcuts"] is not JsonArray arr)
                    return (false, new { ok = false, error = "missing_shortcuts_array", hint = "Provide 'shortcuts' array to import." });
                bool merge = GetBool(args, "merge", true);
                // A replacing import (merge: false) deletes the old entries; record them so they stay deleted.
                var replacedIds = merge ? new List<string>() : GetList().Select(x => x.Id).ToList();
                var list = merge ? GetList() : new List<ShortcutItem>();
                int imported = 0;
                foreach (var n in arr)
                {
                    if (n is not JsonObject o) continue;
                    string title = (o["title"]?.GetValue<string>() ?? "").Trim();
                    var toks = ParseTokensArg(o["tokens"] ?? o["keys"]);
                    if (string.IsNullOrEmpty(title) || toks.Count == 0) continue;
                    string id = (o["id"]?.GetValue<string>() ?? $"custom.{Guid.NewGuid().ToString("N")[..8]}").Trim();
                    string appId = (o["app_id"]?.GetValue<string>() ?? "layer.custom").Trim();
                    string appName = (o["app_name"]?.GetValue<string>() ?? appId).Trim();
                    var item = new ShortcutItem
                    {
                        Id = id,
                        AppId = appId,
                        AppName = appName,
                        Category = o["category"]?.GetValue<string>() ?? "Custom",
                        Title = title,
                        Description = o["description"]?.GetValue<string>() ?? "Imported custom shortcut.",
                        Tokens = toks,
                        DefaultTokens = new List<string>(toks),
                        Source = ShortcutSource.Custom,
                        IsGlobal = o["is_global"]?.GetValue<bool>() ?? false,
                        IsCustom = true,
                        Keywords = ParseStringArray(o["keywords"])
                    };
                    int idx = list.FindIndex(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                    if (idx < 0) list.Add(item); else list[idx] = item;
                    imported++;
                }
                if (!await PersistListAsync(list, replacedIds).ConfigureAwait(false)) return (false, writeFailed);
                return (true, new { ok = true, imported, total_custom = list.Count, merge });
            }

            default:
                return (false, new { ok = false, error = "invalid_action", action, supported = new[] { "list", "upsert", "delete", "import", "export" } });
        }
    }

    private async Task<(bool, object)> ExecuteTrainerAsync(JsonObject args)
    {
        string action = (GetString(args, "action") ?? "stats").ToLowerInvariant();
        string? appFilter = GetString(args, "app")?.Trim();

        // Operate on live PersistedState when GUI is running, or trainer_stats.json in standalone mode
        var all = GetAllShortcutsSnapshot();
        var pool = string.IsNullOrWhiteSpace(appFilter)
            ? all.Where(s => !s.IsDisabledOnSystem && s.Tokens.Count > 0).ToList()
            : all.Where(s => !s.IsDisabledOnSystem && (s.AppId.Contains(appFilter, StringComparison.OrdinalIgnoreCase) || s.AppName.Contains(appFilter, StringComparison.OrdinalIgnoreCase))).ToList();
        if (pool.Count == 0)
        {
            // Never fall back to the whole deck for an app that matches nothing: a typo would make
            // reset_deck wipe every card while reporting a scoped reset.
            if (!string.IsNullOrWhiteSpace(appFilter))
                return (false, new { ok = false, error = "app_not_found", app = appFilter, hint = "No shortcut matches this app id or name. Call keysight_list_apps for the exact names." });
            pool = all.Where(s => !s.IsDisabledOnSystem).ToList();
        }

        if (_ctrl != null)
        {
            return await RunOnUiAsync(() => ExecuteTrainerOnState(_ctrl.State, pool, action, appFilter, args, saveAndSync: () =>
            {
                // state.json is the app's own store; trainer_stats.json is the copy agents and the CLI read.
                _ctrl.SaveState();
                return KeySightSharedConfig.SaveTrainerStatsFromState(_ctrl.State, _ctrl.ArenaSessionRight, _ctrl.ArenaSessionTotal, _ctrl.ArenaSessionStreak);
            })).ConfigureAwait(false);
        }

        // Standalone state backed by ~/.config/keysight/trainer_stats.json
        var st = LoadStandalonePersistedState();
        return ExecuteTrainerOnState(st, pool, action, appFilter, args, saveAndSync: () =>
            KeySightSharedConfig.SaveTrainerStatsFromState(st, 0, 0, 0));
    }

    private static readonly object TrainerStatsWriteFailed = new
    {
        ok = false,
        error = "trainer_stats_write_failed",
        hint = "~/.config/keysight/trainer_stats.json could not be written (locked, read-only or disk full); the result was not saved there."
    };

    private static PersistedState LoadStandalonePersistedState()
    {
        var raw = KeySightSharedConfig.LoadTrainerStats();
        var st = new PersistedState();
        st.MasteredIds.Clear();
        st.PinnedIds.Clear();
        if (raw["mastered_ids"] is JsonArray ma)
            foreach (var n in ma) if (n?.GetValue<string>() is string s) st.MasteredIds.Add(s);
        if (raw["pinned_ids"] is JsonArray pa)
            foreach (var n in pa) if (n?.GetValue<string>() is string s) st.PinnedIds.Add(s);
        if (raw["cards"] is JsonObject co)
        {
            foreach (var kv in co)
            {
                if (kv.Value is not JsonObject c) continue;
                var card = new SM2CardState
                {
                    Repetitions = c["repetitions"]?.GetValue<int>() ?? 0,
                    IntervalDays = c["interval_days"]?.GetValue<double>() ?? 0,
                    EaseFactor = c["ease_factor"]?.GetValue<double>() ?? 2.5,
                    Streak = c["streak"]?.GetValue<int>() ?? 0,
                    TotalCorrect = c["total_correct"]?.GetValue<int>() ?? 0,
                    TotalWrong = c["total_wrong"]?.GetValue<int>() ?? 0,
                    RealWorldUses = c["real_world_uses"]?.GetValue<int>() ?? 0,
                    MouseMisses = c["mouse_misses"]?.GetValue<int>() ?? 0
                };
                if (c["next_review_utc"]?.GetValue<string>() is string nr && DateTime.TryParse(nr, null, DateTimeStyles.RoundtripKind, out var dt))
                    card.NextReviewUtc = dt;
                st.Cards[kv.Key] = card;
            }
        }
        try { st.DailyStreakDays = raw["daily_streak_days"]?.GetValue<int>() ?? 1; } catch { }
        try { st.LastActiveDay = raw["last_active_day"]?.GetValue<string>() ?? ""; } catch { }
        return st;
    }

    private static (bool, object) ExecuteTrainerOnState(
        PersistedState st,
        List<ShortcutItem> pool,
        string action,
        string? appFilter,
        JsonObject args,
        Func<bool> saveAndSync)
    {
        switch (action)
        {
            case "stats":
            {
                int totalCorrect = st.Cards.Values.Sum(c => c.TotalCorrect);
                int totalWrong = st.Cards.Values.Sum(c => c.TotalWrong);
                double accuracy = (totalCorrect + totalWrong) > 0 ? Math.Round(100.0 * totalCorrect / (totalCorrect + totalWrong), 1) : 100.0;
                int dueCards = pool.Count(s => !st.Cards.TryGetValue(s.Id, out var c) || c.IsDue);
                var weakSpots = st.Cards
                    .OrderByDescending(kv => kv.Value.MouseMisses * 10 + kv.Value.TotalWrong * 3 - kv.Value.Streak)
                    .Take(5)
                    .Select(kv => new
                    {
                        shortcut_id = kv.Key,
                        mouse_misses = kv.Value.MouseMisses,
                        total_wrong = kv.Value.TotalWrong,
                        ease_factor = Math.Round(kv.Value.EaseFactor, 2),
                        mastery_score = Math.Round(kv.Value.MasteryScore, 2)
                    }).ToList();

                return (true, new
                {
                    ok = true,
                    action = "stats",
                    deck_size = pool.Count,
                    tracked_cards = st.Cards.Count,
                    due_cards = dueCards,
                    mastered_count = st.MasteredIds.Count,
                    pinned_count = st.PinnedIds.Count,
                    total_correct = totalCorrect,
                    total_wrong = totalWrong,
                    accuracy_pct = accuracy,
                    live_uses = st.TotalShortcutsUsedLive,
                    mouse_misses = st.TotalMouseMissesCaught,
                    daily_streak_days = st.DailyStreakDays,
                    weak_spots = weakSpots
                });
            }

            case "next_card":
            {
                if (pool.Count == 0)
                    return (false, new { ok = false, error = "empty_deck" });
                var mSet = new HashSet<string>(st.MasteredIds, StringComparer.OrdinalIgnoreCase);
                var pSet = new HashSet<string>(st.PinnedIds, StringComparer.OrdinalIgnoreCase);
                var ranked = pool.OrderByDescending(s =>
                {
                    var c = st.Cards.TryGetValue(s.Id, out var card) ? card : new SM2CardState();
                    return c.MouseMisses * 40 + (c.IsDue ? 20 : 0) + (pSet.Contains(s.Id) ? 18 : 0) + (!mSet.Contains(s.Id) ? 12 : 0) + (s.Essential ? 6 : 0);
                }).ToList();
                var chosen = ranked[0];
                var distractors = pool.Where(x => x.Id != chosen.Id && x.KeyString != chosen.KeyString).Take(3).ToList();
                var choices = distractors.Concat(new[] { chosen }).OrderBy(x => x.Id, StringComparer.Ordinal).Select(x => new
                {
                    shortcut_id = x.Id,
                    key_string = x.KeyString,
                    tokens = x.Tokens
                }).ToList();
                st.Cards.TryGetValue(chosen.Id, out var curCard);
                return (true, new
                {
                    ok = true,
                    action = "next_card",
                    card = new
                    {
                        shortcut_id = chosen.Id,
                        app_id = chosen.AppId,
                        app_name = UntrustedText(chosen.AppName, UntrustedNameMax),
                        category = UntrustedText(chosen.Category, UntrustedNameMax),
                        title = UntrustedText(chosen.Title, UntrustedTitleMax),
                        description = UntrustedText(chosen.Description, UntrustedTextMax),
                        provenance = Provenance(chosen),
                        essential = chosen.Essential,
                        repetitions = curCard?.Repetitions ?? 0,
                        streak = curCard?.Streak ?? 0,
                        ease_factor = Math.Round(curCard?.EaseFactor ?? 2.5, 2)
                    },
                    choices
                });
            }

            case "submit_answer":
            {
                string id = (GetString(args, "shortcut_id") ?? "").Trim();
                if (string.IsNullOrEmpty(id))
                    return (false, new { ok = false, error = "missing_shortcut_id", hint = "Call keysight_trainer(action='next_card') first and pass its shortcut_id." });
                var target = pool.FirstOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                if (target == null)
                    return (false, new { ok = false, error = "shortcut_not_found", shortcut_id = id });

                bool? explicitCorrect = GetNullableBool(args, "correct");
                int? explicitQuality = GetInt(args, "quality");
                double? reactionMs = GetDouble(args, "reaction_ms");

                bool isCorrect;
                if (explicitCorrect.HasValue)
                {
                    isCorrect = explicitCorrect.Value;
                }
                else if (args["answer"] != null)
                {
                    var ansToks = ParseTokensArg(args["answer"]);
                    string normAns = string.Join(" ", ansToks).ToLowerInvariant();
                    string normTarget = target.KeyString.ToLowerInvariant();
                    isCorrect = normAns == normTarget ||
                                string.Join("+", ansToks).Equals(string.Join("+", target.Tokens), StringComparison.OrdinalIgnoreCase);
                }
                else if (explicitQuality.HasValue)
                {
                    isCorrect = explicitQuality.Value >= 3;
                }
                else
                {
                    return (false, new { ok = false, error = "missing_answer", hint = "Provide 'answer' (tokens or chord string), 'correct' (bool), or 'quality' (0..5)." });
                }

                int quality = explicitQuality ?? (isCorrect ? (reactionMs is < 2500 ? 5 : 4) : 1);
                if (!st.Cards.TryGetValue(target.Id, out var card))
                {
                    card = new SM2CardState();
                    st.Cards[target.Id] = card;
                }
                card.RecordDrill(quality, reactionMs);
                st.RecordActivityDay(DateTime.Now);
                bool newlyMastered = false;
                if (isCorrect && card.Streak >= 3 && !st.MasteredIds.Contains(target.Id))
                {
                    st.MasteredIds.Add(target.Id);
                    newlyMastered = true;
                }
                if (!saveAndSync()) return (false, TrainerStatsWriteFailed);
                return (true, new
                {
                    ok = true,
                    action = "submit_answer",
                    shortcut_id = target.Id,
                    correct = isCorrect,
                    quality,
                    expected_tokens = target.Tokens,
                    expected_key_string = target.KeyString,
                    newly_mastered = newlyMastered,
                    card = new
                    {
                        repetitions = card.Repetitions,
                        interval_days = card.IntervalDays,
                        ease_factor = Math.Round(card.EaseFactor, 2),
                        streak = card.Streak,
                        next_review_utc = card.NextReviewUtc.ToString("O"),
                        mastery_score = Math.Round(card.MasteryScore, 2)
                    }
                });
            }

            case "reset_deck":
            {
                if (string.IsNullOrWhiteSpace(appFilter) && KeySightSharedConfig.StrictBool(args["confirm"]) != true)
                    return (false, new { ok = false, error = "confirmation_required", hint = "reset_deck without 'app' clears the whole deck. Pass confirm=true to do that, or 'app' to reset one app." });
                if (!string.IsNullOrWhiteSpace(appFilter))
                {
                    var targetIds = new HashSet<string>(pool.Select(s => s.Id), StringComparer.OrdinalIgnoreCase);
                    foreach (var tid in targetIds) st.Cards.Remove(tid);
                    st.MasteredIds.RemoveAll(targetIds.Contains);
                }
                else
                {
                    st.Cards.Clear();
                    st.MasteredIds.Clear();
                }
                if (!saveAndSync()) return (false, TrainerStatsWriteFailed);
                return (true, new { ok = true, action = "reset_deck", scope = string.IsNullOrWhiteSpace(appFilter) ? "all" : appFilter, remaining_cards = st.Cards.Count, mastered_count = st.MasteredIds.Count });
            }

            default:
                return (false, new { ok = false, error = "invalid_action", action, supported = new[] { "stats", "next_card", "submit_answer", "reset_deck" } });
        }
    }

    private async Task<(bool, object)> ExecuteKeychronAsync(JsonObject args)
    {
        string action = (GetString(args, "action") ?? "status").ToLowerInvariant();
        var cfg = KeySightSharedConfig.LoadConfig();
        bool flashAllowed = KeySightSharedConfig.IsHardwareFlashAllowed(cfg);
        var liveSnap = _ctrl != null ? await RunOnUiAsync(() => _ctrl.KeychronSnapshot).ConfigureAwait(false) : null;
        var profile = KeySightSharedConfig.LoadKeychronProfiles();

        switch (action)
        {
            case "status":
                return (true, new
                {
                    ok = true,
                    connected = liveSnap != null,
                    product_name = liveSnap?.ProductName ?? profile["product_name"]?.GetValue<string>() ?? "Keychron Q12 HE",
                    vendor_id = $"0x{(liveSnap?.VendorId ?? 0x3434):X4}",
                    product_id = $"0x{(liveSnap?.ProductId ?? 0x0BC0):X4}",
                    via_protocol_version = liveSnap?.ViaProtocolVersion ?? 12,
                    layer_count = liveSnap?.LayerCount ?? (profile["layer_count"]?.GetValue<int>() ?? 8),
                    macro_count = liveSnap?.MacroCount ?? 16,
                    hardware_flash_enabled = flashAllowed,
                    profiles_path = KeySightSharedConfig.KeychronProfilesPath
                });

            case "list_layers":
            {
                var layersOut = new List<object>();
                int count = liveSnap?.LayerCount ?? 8;
                var savedLayers = profile["layers"] as JsonArray;
                for (int l = 0; l < count; l++)
                {
                    string lname = l < QmkKeycodeCodec.LayerNames.Length ? QmkKeycodeCodec.LayerNames[l] : $"Layer {l}";
                    var remapped = new List<object>();
                    if (liveSnap != null)
                    {
                        foreach (var phys in QmkKeycodeCodec.Q12HeLayout)
                        {
                            ushort code = liveSnap.Keycode(l, phys.Row, phys.Col);
                            ushort fac = phys.FactoryCodeForLayer(l);
                            if (code != fac && code is not (0x0000 or 0x0001))
                            {
                                var dec = QmkKeycodeCodec.Decode(code);
                                remapped.Add(new { key = phys.Id, legend = phys.PhysicalLegend, row = phys.Row, col = phys.Col, code = $"0x{code:X4}", label = dec.ShortLabel, name = dec.FullName });
                            }
                        }
                    }
                    else if (savedLayers != null && l < savedLayers.Count && savedLayers[l] is JsonObject slo && slo["bindings"] is JsonObject bObj)
                    {
                        foreach (var kv in bObj)
                        {
                            string rawCode = kv.Value?.ToString() ?? "0x0000";
                            ushort parsed = ParseHexKeycode(rawCode) ?? 0;
                            var dec = QmkKeycodeCodec.Decode(parsed);
                            remapped.Add(new { key = kv.Key, code = $"0x{parsed:X4}", label = dec.ShortLabel, name = dec.FullName });
                        }
                    }

                    ushort cwCode = liveSnap != null && l < liveSnap.EncodersCw.Count ? liveSnap.EncodersCw[l] : (ushort)0x00A9;
                    ushort ccwCode = liveSnap != null && l < liveSnap.EncodersCcw.Count ? liveSnap.EncodersCcw[l] : (ushort)0x00AA;
                    layersOut.Add(new
                    {
                        layer = l,
                        name = lname,
                        source = liveSnap != null ? "live_eeprom" : "saved_profile",
                        custom_bindings_count = remapped.Count,
                        custom_bindings = remapped,
                        encoder_cw = new { code = $"0x{cwCode:X4}", label = QmkKeycodeCodec.Decode(cwCode).ShortLabel },
                        encoder_ccw = new { code = $"0x{ccwCode:X4}", label = QmkKeycodeCodec.Decode(ccwCode).ShortLabel }
                    });
                }
                return (true, new { ok = true, connected = liveSnap != null, layers = layersOut });
            }

            case "set_layer_binding":
            {
                // Default layer: this host's base layer (L2 Win Base here, L0 Mac Base on macOS), as spec/ says.
                int layer = Math.Clamp(GetInt(args, "layer") ?? 2, 0, 7);
                // encoder_direction is "cw", "ccw" or absent; anything else (a typo, a number) is refused
                // before anything is written instead of silently binding the ccw slot.
                string? encDir = GetString(args, "encoder_direction")?.Trim().ToLowerInvariant();
                if (args["encoder_direction"] != null && encDir is not ("" or "cw" or "ccw"))
                    return (false, new { ok = false, error = "invalid_encoder_direction", hint = "encoder_direction must be 'cw' or 'ccw'; omit it to bind a key (row/col or key)." });
                if (encDir == "") encDir = null;
                string? rawKeycode = GetString(args, "keycode") ?? args["keycode"]?.ToString();
                if (string.IsNullOrWhiteSpace(rawKeycode))
                    return (false, new { ok = false, error = "missing_keycode", hint = "Provide hex QMK keycode (e.g. '0x0D38') or chord string (e.g. 'Ctrl+Alt+Win+/')." });

                ushort? codeOpt = ParseHexKeycode(rawKeycode);
                if (!codeOpt.HasValue)
                {
                    var toks = KeyCodeMap.ParseStringChordToTokens(rawKeycode);
                    var chords = KeyCodeMap.ParseChords(toks);
                    if (chords.Count > 0) codeOpt = QmkKeycodeCodec.Encode(chords[0]);
                }
                if (!codeOpt.HasValue)
                    return (false, new { ok = false, error = "invalid_keycode", raw = rawKeycode });

                ushort code = codeOpt.Value;
                if (!QmkKeycodeCodec.IsAgentSafeKeycode(code))
                {
                    return (false, new
                    {
                        ok = false,
                        error = "keycode_not_allowed",
                        keycode = $"0x{code:X4}",
                        hint = "Agents may bind basic HID keys (incl. media and modifiers), modifier chords, mod-tap/layer-tap, layer switching and macros M0-M15 only. Bootloader, EEPROM, lighting, wireless and vendor keycodes must be set by the user in Keychron Studio."
                    });
                }
                var decoded = QmkKeycodeCodec.Decode(code);
                bool flashEeprom = GetBool(args, "flash_eeprom", false);

                if (flashEeprom && !flashAllowed)
                {
                    return (false, new
                    {
                        ok = false,
                        error = "hardware_flash_disabled",
                        hint = "USB EEPROM writes are off. Only the user can turn them on, by editing agent_allow_hardware_flash in ~/.config/keysight/config.json (this API cannot change it); each flash is then confirmed on screen. Omit flash_eeprom to save to keychron_profiles.json."
                    });
                }

                // Resolve row/col if not encoder
                int row = GetInt(args, "row") ?? -1;
                int col = GetInt(args, "col") ?? -1;
                string? keyRef = GetString(args, "key")?.Trim();
                if (string.IsNullOrEmpty(encDir))
                {
                    if ((row < 0 || col < 0) && !string.IsNullOrEmpty(keyRef))
                    {
                        var phys = QmkKeycodeCodec.Q12HeLayout.FirstOrDefault(k =>
                            k.Id.Equals(keyRef, StringComparison.OrdinalIgnoreCase) ||
                            k.PhysicalLegend.Equals(keyRef, StringComparison.OrdinalIgnoreCase));
                        if (phys != null) { row = phys.Row; col = phys.Col; }
                    }
                    if (row is < 0 or >= QmkKeycodeCodec.MatrixRows || col is < 0 or >= QmkKeycodeCodec.MatrixCols)
                        return (false, new { ok = false, error = "invalid_key_position", hint = "Provide valid row (0..5) & col (0..18), or key ('r0c1' / 'F13'), or encoder_direction ('cw'|'ccw')." });
                }

                // Every EEPROM write needs the user's on-screen approval (default deny, auto-deny on timeout).
                // Asked before anything is saved, so a declined request changes nothing.
                if (flashEeprom && _ctrl != null)
                {
                    string flashTarget = !string.IsNullOrEmpty(encDir)
                        ? $"Layer {layer}, rotary encoder {(encDir == "cw" ? "clockwise" : "counter-clockwise")}"
                        : $"Layer {layer}, key r{row}c{col}";
                    var (approved, denyReason) = await ConfirmHardwareFlashAsync(flashTarget, code, decoded.FullName).ConfigureAwait(false);
                    if (!approved)
                    {
                        return (false, new
                        {
                            ok = false,
                            error = denyReason,
                            hint = "The user did not approve this EEPROM write on screen, so nothing was saved or flashed. Omit flash_eeprom to save to keychron_profiles.json only."
                        });
                    }
                }

                // Always persist cleanly in ~/.config/keysight/keychron_profiles.json
                var layersArr = profile["layers"] as JsonArray ?? new JsonArray();
                while (layersArr.Count <= layer)
                {
                    int idx = layersArr.Count;
                    layersArr.Add(new JsonObject
                    {
                        ["index"] = idx,
                        ["name"] = idx < QmkKeycodeCodec.LayerNames.Length ? QmkKeycodeCodec.LayerNames[idx] : $"Layer {idx}",
                        ["bindings"] = new JsonObject(),
                        ["encoder_cw"] = "0x00A9",
                        ["encoder_ccw"] = "0x00AA"
                    });
                }
                profile["layers"] = layersArr;
                var layerObj = layersArr[layer]!.AsObject();
                string slotLabel;
                if (!string.IsNullOrEmpty(encDir))
                {
                    bool cw = encDir == "cw";
                    layerObj[cw ? "encoder_cw" : "encoder_ccw"] = $"0x{code:X4}";
                    slotLabel = $"encoder_{encDir}";
                }
                else
                {
                    var bindings = layerObj["bindings"] as JsonObject ?? new JsonObject();
                    slotLabel = $"r{row}c{col}";
                    bindings[slotLabel] = $"0x{code:X4}";
                    layerObj["bindings"] = bindings;
                }
                profile["updated_utc"] = DateTime.UtcNow.ToString("O");
                if (!KeySightSharedConfig.SaveJsonObject(KeySightSharedConfig.KeychronProfilesPath, profile))
                    return (false, new { ok = false, error = "profile_write_failed", hint = "keychron_profiles.json could not be written; nothing was saved or flashed." });

                bool flashed = false;
                string flashMsg = "Saved to keychron_profiles.json (EEPROM flashing needs flash_eeprom=true, the user-set agent_allow_hardware_flash opt-in and an on-screen confirmation).";
                if (flashEeprom && _ctrl != null)
                {
                    if (!string.IsNullOrEmpty(encDir))
                    {
                        var (okF, msgF, _) = await _ctrl.KeychronEngine.WriteEncoderAsync(layer, encDir == "cw", code).ConfigureAwait(false);
                        flashed = okF;
                        flashMsg = msgF;
                    }
                    else
                    {
                        var (okF, msgF, _) = await _ctrl.KeychronEngine.WriteKeycodeAsync(layer, row, col, code).ConfigureAwait(false);
                        flashed = okF;
                        flashMsg = msgF;
                    }
                }

                return (true, new
                {
                    ok = true,
                    layer,
                    slot = slotLabel,
                    keycode = $"0x{code:X4}",
                    decoded_label = decoded.ShortLabel,
                    decoded_name = decoded.FullName,
                    saved_profile = KeySightSharedConfig.KeychronProfilesPath,
                    flashed_eeprom = flashed,
                    flash_pending = false, // the write is awaited to completion here
                    message = flashMsg
                });
            }

            case "export_profile":
            {
                Directory.CreateDirectory(KeySightSharedConfig.KeychronBackupsDir);
                // Local time, like Studio backups in the same folder, so the folder lists by when files were made.
                string fileName = "keychron_profile_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture) + ".json";
                string exportPath = Path.Combine(KeySightSharedConfig.KeychronBackupsDir, fileName);
                // Macro text (often typed secrets) never leaves through the agent API: the export keeps the
                // layers, encoders and macro count only. Full backups stay in Keychron Studio.
                var exportObj = WithoutMacroText(liveSnap != null ? liveSnap : profile);
                SafeFile.WriteAllTextAtomic(exportPath, exportObj.ToJsonString(PrettyJson) + Environment.NewLine, new UTF8Encoding(false));
                return (true, new
                {
                    ok = true,
                    source = liveSnap != null ? "live_eeprom" : "saved_profile",
                    export_path = exportPath,
                    macros_omitted = true,
                    profile = exportObj
                });
            }

            default:
                return (false, new { ok = false, error = "invalid_action", action, supported = new[] { "status", "list_layers", "set_layer_binding", "export_profile" } });
        }
    }

    /// <summary>A JSON copy of a firmware snapshot or saved profile with every "macros" property removed.</summary>
    internal static JsonObject WithoutMacroText(object profile)
    {
        var node = profile is JsonObject jo ? (JsonObject)jo.DeepClone() : JsonSerializer.SerializeToNode(profile, PrettyJson)!.AsObject();
        foreach (var key in node.Select(kv => kv.Key).Where(k => k.Equals("macros", StringComparison.OrdinalIgnoreCase)).ToList())
            node.Remove(key);
        return node;
    }

    /// <summary>
    /// Shows the modal flash confirmation on the UI thread. Only an explicit click on "Allow" approves;
    /// a second request while one prompt is open is refused instead of stacking dialogs.
    /// </summary>
    private async Task<(bool Approved, string DenyReason)> ConfirmHardwareFlashAsync(string target, ushort code, string keycodeName)
    {
        if (_dispatcher == null) return (false, "hardware_flash_confirmation_unavailable");
        if (!await FlashConfirmGate.WaitAsync(0).ConfigureAwait(false))
            return (false, "hardware_flash_confirmation_pending");
        try
        {
            bool approved = await _dispatcher.InvokeAsync(() =>
                AgentFlashConfirmDialog.Show(target, $"0x{code:X4}", keycodeName, FlashConfirmTimeout)).Task.ConfigureAwait(false);
            return approved ? (true, "") : (false, "hardware_flash_declined");
        }
        catch
        {
            return (false, "hardware_flash_confirmation_unavailable");
        }
        finally
        {
            FlashConfirmGate.Release();
        }
    }

    private async Task<(bool, object)> ExecuteConfigAsync(JsonObject args)
    {
        string action = (GetString(args, "action") ?? "get").ToLowerInvariant();
        var cfg = KeySightSharedConfig.LoadConfig();

        if (action == "get")
        {
            await OverlayLiveSettingsAsync(cfg).ConfigureAwait(false);
            return (true, new { ok = true, config = KeySightSharedConfig.RedactConfig(cfg) });
        }

        if (action == "set")
        {
            if (KeySightSharedConfig.ConfigError(cfg) is string cfgError)
                return (false, ConfigUnreadableResult(cfgError));
            var valuesObj = args["values"] as JsonObject ?? args;

            var applied = new Dictionary<string, object?>();
            var rejected = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var kv in valuesObj)
            {
                if (kv.Key.Equals("action", StringComparison.OrdinalIgnoreCase) || kv.Key.Equals("values", StringComparison.OrdinalIgnoreCase))
                    continue;
                // agent_* guardrails (and unknown keys) are never writable through the agent API
                if (!KeySightSharedConfig.IsAgentWritableConfigKey(kv.Key))
                {
                    rejected.Add(kv.Key.ToLowerInvariant());
                    continue;
                }
                string key = kv.Key.ToLowerInvariant();
                // Wrong JSON type for the key (per spec/config.schema.json): rejected, never stored.
                var stored = KeySightSharedConfig.ValidatedConfigValue(key, kv.Value);
                if (stored == null)
                {
                    rejected.Add(key);
                    continue;
                }
                cfg[key] = stored;
                applied[key] = stored.DeepClone();
            }

            if (applied.Count > 0 && !KeySightSharedConfig.SaveConfig(cfg))
            {
                var nowError = KeySightSharedConfig.ConfigError(KeySightSharedConfig.LoadConfig());
                return (false, nowError != null
                    ? ConfigUnreadableResult(nowError)
                    : new { ok = false, error = "config_write_failed", hint = "config.json could not be written; nothing was changed." });
            }

            // `applied` lists every key saved to config.json. Those this app does not use live (theme, hotkeys,
            // macOS-only peek keys) are also listed in `ignored`, so an agent knows nothing visible changed.
            var ignored = applied.Keys.Where(k => !LiveConfigKeys.Contains(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();

            if (_ctrl != null && applied.Count > 0)
            {
                // Only the keys in this request touch the settings. The user's other preferences live in
                // state.json and must not be reset to whatever config.json (usually the defaults) holds.
                var changes = new JsonObject();
                foreach (var kv in applied) changes[kv.Key] = (kv.Value as JsonNode)?.DeepClone();
                await RunOnUiAsync(() =>
                {
                    _ctrl.UpdateSettings(s => ApplyConfigValues(changes, s));
                    return true;
                }).ConfigureAwait(false);
            }

            if (applied.Count > 0)
                BroadcastSseEvent("config", JsonSerializer.Serialize(new { applied }, CompactJson));
            await OverlayLiveSettingsAsync(cfg).ConfigureAwait(false);
            var hints = new List<string>();
            if (ignored.Count > 0)
                hints.Add("Ignored: saved to config.json, but this app does not use these keys live (theme, hotkeys and keys for the other platform), so nothing visible changes.");
            if (rejected.Count > 0)
                hints.Add("Rejected: agent_* safety keys and unknown keys (only the user can change those, by editing ~/.config/keysight/config.json), and values whose type does not match spec/config.schema.json.");
            if (hints.Count > 0)
            {
                return (true, new
                {
                    ok = true,
                    applied,
                    ignored,
                    rejected,
                    hint = string.Join(" ", hints),
                    config = KeySightSharedConfig.RedactConfig(cfg)
                });
            }
            return (true, new { ok = true, applied, ignored, rejected, config = KeySightSharedConfig.RedactConfig(cfg) });
        }

        return (false, new { ok = false, error = "invalid_action", action, supported = new[] { "get", "set" } });
    }

    /// <summary>config.json keys this app applies to its live settings (or, for keychron_backup_macros, reads
    /// from config.json each time it is needed). Every other writable key is stored but also reported as ignored.</summary>
    internal static readonly HashSet<string> LiveConfigKeys = new(StringComparer.Ordinal)
    {
        "overlay_opacity", "default_scope",
        "hold_left_ctrl_peek_enabled", "hold_left_ctrl_delay", "hold_left_alt_peek_enabled", "hold_left_alt_delay",
        "live_modifier_ribbon_enabled", "mouse_to_shortcut_coach_enabled",
        "keystroke_echo_enabled", "keystroke_echo_only_known_shortcuts",
        "hide_mastered_in_hud", "only_essentials_in_peek", "auto_master_after_uses",
        "keychron_backup_macros",
    };

    /// <summary>Applies validated config values to the settings. Only the keys present in <paramref name="values"/> change.</summary>
    internal static void ApplyConfigValues(JsonObject values, KeySightSettings s)
    {
        static double? Number(JsonNode? n) =>
            n is JsonValue v && v.TryGetValue<double>(out double d) ? d
            : n is JsonValue vi && vi.TryGetValue<int>(out int i) ? i
            : n is JsonValue vl && vl.TryGetValue<long>(out long l) ? l
            : null;
        static bool? Flag(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out bool b) ? b : null;

        if (Number(values["overlay_opacity"]) is double op) s.HudOpacity = Math.Clamp(op, 0.4, 1.0);
        if (values["default_scope"] is JsonValue dv && dv.TryGetValue<string>(out var ds) && Enum.TryParse<HudScope>(ds, true, out var sc))
            s.DefaultScope = sc.ToString();
        if (Flag(values["hold_left_ctrl_peek_enabled"]) is bool b1) s.HoldLeftCtrlPeekEnabled = b1;
        if (Number(values["hold_left_ctrl_delay"]) is double d1) s.HoldLeftCtrlDelay = Math.Round(Math.Clamp(d1, 0.30, 1.20), 2);
        if (Flag(values["hold_left_alt_peek_enabled"]) is bool b2) s.HoldLeftAltPeekEnabled = b2;
        if (Number(values["hold_left_alt_delay"]) is double d2) s.HoldLeftAltDelay = Math.Round(Math.Clamp(d2, 0.30, 1.20), 2);
        if (Flag(values["live_modifier_ribbon_enabled"]) is bool b3) s.LiveModifierRibbonEnabled = b3;
        if (Flag(values["mouse_to_shortcut_coach_enabled"]) is bool b4) s.MouseToShortcutCoachEnabled = b4;
        if (Flag(values["keystroke_echo_enabled"]) is bool b5) s.KeystrokeEchoEnabled = b5;
        if (Flag(values["keystroke_echo_only_known_shortcuts"]) is bool b6) s.KeystrokeEchoOnlyKnownShortcuts = b6;
        if (Flag(values["hide_mastered_in_hud"]) is bool b7) s.HideMasteredInHud = b7;
        if (Flag(values["only_essentials_in_peek"]) is bool b8) s.OnlyEssentialsInPeek = b8;
        if (Number(values["auto_master_after_uses"]) is double am) s.AutoMasterAfterUses = (int)Math.Clamp(am, 1, 50);
    }

    /// <summary>Replaces the config.json copies of UI-managed preferences with the live values from state.json.</summary>
    private async Task OverlayLiveSettingsAsync(JsonObject cfg)
    {
        if (_ctrl == null) return;
        await RunOnUiAsync(() =>
        {
            var s = _ctrl.State.Settings;
            cfg["overlay_opacity"] = Math.Round(s.HudOpacity, 2);
            cfg["default_scope"] = s.DefaultScope;
            cfg["hold_left_ctrl_peek_enabled"] = s.HoldLeftCtrlPeekEnabled;
            cfg["hold_left_ctrl_delay"] = s.HoldLeftCtrlDelay;
            cfg["hold_left_alt_peek_enabled"] = s.HoldLeftAltPeekEnabled;
            cfg["hold_left_alt_delay"] = s.HoldLeftAltDelay;
            cfg["live_modifier_ribbon_enabled"] = s.LiveModifierRibbonEnabled;
            cfg["mouse_to_shortcut_coach_enabled"] = s.MouseToShortcutCoachEnabled;
            cfg["keystroke_echo_enabled"] = s.KeystrokeEchoEnabled;
            cfg["keystroke_echo_only_known_shortcuts"] = s.KeystrokeEchoOnlyKnownShortcuts;
            cfg["hide_mastered_in_hud"] = s.HideMasteredInHud;
            cfg["only_essentials_in_peek"] = s.OnlyEssentialsInPeek;
            cfg["auto_master_after_uses"] = s.AutoMasterAfterUses;
            return true;
        }).ConfigureAwait(false);
    }

    private static object ConfigUnreadableResult(string detail) => new
    {
        ok = false,
        error = "config_unreadable",
        detail,
        hint = "config.json exists but cannot be parsed. KeySight will not overwrite it; the user must fix or remove ~/.config/keysight/config.json by hand."
    };

    /// <summary>The 503 body for a disabled agent API; says when the cause is an unparseable config.json.</summary>
    internal static object AgentDisabledResult(JsonObject cfg)
    {
        if (KeySightSharedConfig.ConfigError(cfg) is string err)
        {
            return new
            {
                ok = false,
                error = "agent_mcp_disabled",
                reason = "config_unreadable",
                detail = err,
                hint = "config.json cannot be parsed, so the agent API is off until the user fixes it."
            };
        }
        return new
        {
            ok = false,
            error = "agent_mcp_disabled",
            hint = "Set agent_mcp_enabled=true in ~/.config/keysight/config.json to re-enable AI agent & MCP access."
        };
    }

    private async Task<(bool, object)> ExecuteReloadAsync(JsonObject args)
    {
        bool includeKeychron = GetBool(args, "include_keychron", true);
        bool includeLiveMenus = GetBool(args, "include_live_menus", true);

        if (_ctrl != null)
        {
            await _ctrl.ReloadLiveConfigAsync(includeWin32Probes: ClaimProbeRefresh()).ConfigureAwait(false); // off the UI thread
            var res = await RunOnUiAsync(() =>
            {
                // custom_shortcuts.json is kept current by every UI and agent change, so it is taken as it is
                // (an empty list included). Without a readable file, the in-app list stays.
                if (KeySightSharedConfig.CustomShortcutsFileIsReadable())
                {
                    _ctrl.State.CustomShortcuts = KeySightSharedConfig.LoadCustomShortcuts();
                    _ctrl.SaveState();
                }
                _ctrl.RebuildCatalog();
                _ctrl.RefreshRunningApps();
                if (includeLiveMenus) _ctrl.RefreshLiveMenusForActiveApp(force: true);
                return new
                {
                    ok = true,
                    reloaded = true,
                    total_shortcuts = _ctrl.CuratedAndConfigShortcuts.Count,
                    custom_shortcuts = _ctrl.State.CustomShortcuts.Count,
                    synced_sources = _ctrl.SyncedConfigSources,
                    conflicts_count = _ctrl.AuditEntries.Count(a => a.IsConflict)
                };
            }).ConfigureAwait(false);

            if (includeKeychron) _ = _ctrl.KeychronEngine.RefreshAsync(notifyIfUnchanged: false);
            BroadcastSseEvent("reload", JsonSerializer.Serialize(res, CompactJson));
            return (true, res);
        }

        _standaloneCatalog = null;
        EnsureStandaloneCatalog();
        return (true, new
        {
            ok = true,
            reloaded = true,
            mode = "standalone",
            total_shortcuts = _standaloneCatalog!.Count,
            custom_shortcuts = KeySightSharedConfig.LoadCustomShortcuts().Count,
            synced_sources = _standaloneSources,
            conflicts_count = _standaloneAudits!.Count(a => a.IsConflict)
        });
    }

    // -----------------------------------------------------------------------
    // MCP Tools / Resources / Prompts / OpenAPI / Manifest Specs
    // -----------------------------------------------------------------------

    // Tools, resources and prompts come from spec/ (KeySightSpec); only their behaviour lives here.
    public static JsonArray BuildToolsList() => KeySightSpec.ToolsList();

    internal static JsonArray BuildResourcesList() => KeySightSpec.ResourcesList();

    private async Task<string?> ReadResourceAsync(string uri)
    {
        switch (uri)
        {
            case "keysight://status":
                return JsonSerializer.Serialize(BuildStatusPayload(includeSources: true), PrettyJson);
            case "keysight://shortcuts":
                var (_, sres) = ExecuteSearchShortcuts(new JsonObject { ["limit"] = 200 });
                return JsonSerializer.Serialize(sres, PrettyJson);
            case "keysight://conflicts":
                var (_, cres) = await ExecuteAuditConflictsAsync(new JsonObject(), refreshWithProbes: false).ConfigureAwait(false);
                return JsonSerializer.Serialize(cres, PrettyJson);
            case "keysight://config":
                var (_, cfres) = await ExecuteConfigAsync(new JsonObject { ["action"] = "get" }).ConfigureAwait(false);
                return JsonSerializer.Serialize(cfres, PrettyJson);
            default:
                return null;
        }
    }

    internal static JsonArray BuildPromptsList() => KeySightSpec.PromptsList();

    private static JsonObject? GetPrompt(string name, JsonObject args)
    {
        string text = name switch
        {
            "audit-my-shortcuts" =>
                "1. Call keysight_status to inspect active apps and synced config parsers.\n" +
                "2. Call keysight_audit_conflicts(include_ergonomic_suggestions=true) to find global/per-app collisions and shadowed chords.\n" +
                "3. Summarize every conflict clearly and propose clean, zero-conflict rebinds or custom shortcuts via keysight_custom_shortcuts.",
            "learn-app-shortcuts" =>
                $"1. Call keysight_list_apps and keysight_trainer(action='stats') to check mastery progress{(GetString(args, "app") is string a && !string.IsNullOrEmpty(a) ? $" for {a}" : "")}.\n" +
                "2. Call keysight_trainer(action='next_card') to draw the highest-priority due shortcut.\n" +
                "3. Quiz the user without spoiling the chord, then grade their answer with keysight_trainer(action='submit_answer').",
            "design-ergonomic-keymap" =>
                $"1. Call keysight_keychron(action='status') and keysight_keychron(action='list_layers') to inspect existing QMK/VIA bindings.\n" +
                $"2. Call keysight_audit_conflicts to ensure candidate macros/chords for workflow '{GetString(args, "workflow") ?? "developer"}' do not collide.\n" +
                "3. Propose ergonomic layer/encoder bindings and save them cleanly with keysight_keychron(action='set_layer_binding').",
            _ => ""
        };
        if (string.IsNullOrEmpty(text)) return null;
        return new JsonObject
        {
            ["description"] = $"KeySight AI workflow: {name}",
            ["messages"] = new JsonArray
            {
                new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = new JsonObject { ["type"] = "text", ["text"] = text }
                }
            }
        };
    }

    private object BuildAgentManifest(JsonObject cfg) => new
    {
        schema_version = "1.0",
        name = "keysight",
        title = "KeySight — Cross-OS Native Shortcut Overlay, Auditor, Trainer & Keychron QMK/VIA Studio",
        version = ServerVersion,
        platform = "windows",
        mcp = new
        {
            enabled = KeySightSharedConfig.IsMcpEnabled(cfg),
            transport = "streamable-http",
            url = $"http://127.0.0.1:{Port}/mcp",
            protocols = SupportedProtocols.OrderBy(x => x).ToArray()
        },
        rest = new
        {
            openapi = $"http://127.0.0.1:{Port}/openapi.json",
            status = $"http://127.0.0.1:{Port}/api/v1/status",
            events_sse = $"http://127.0.0.1:{Port}/api/v1/events",
            tool_invoke_template = $"http://127.0.0.1:{Port}/api/v1/tool/{{tool_name}}"
        },
        // Fixed design guarantees, then live state: the listener is always IPAddress.Loopback (see Start),
        // and hardware_flash_enabled reflects the user's agent_allow_hardware_flash setting right now.
        security = new
        {
            loopback_only_default = true,
            listening_loopback_only = true,
            remote_access_enabled = false,
            hardware_flash_enabled = KeySightSharedConfig.IsHardwareFlashAllowed(cfg),
            browser_origin_csrf_rejected = true,
            host_header_validated = true,
            bearer_auth_supported = true,
            bearer_auth_required = true,
            secret_redaction = true,
            hardware_flash_opt_in = true,
            agent_guardrail_keys_read_only = true,
            hardware_flash_user_confirmation = true,
            hardware_keycode_allowlist = true
        }
    };

    private object BuildOpenApiSchema()
    {
        var toolPaths = new Dictionary<string, object>
        {
            ["/mcp"] = new { post = new { summary = "Streamable HTTP MCP JSON-RPC 2.0 endpoint" }, get = new { summary = "MCP transport metadata" } },
            ["/api/v1/status"] = new { get = new { summary = "Unified live KeySight status snapshot" } },
            ["/api/v1/shortcuts"] = new { get = new { summary = "Search shortcuts across apps, categories, and key chords" } },
            ["/api/v1/apps"] = new { get = new { summary = "List indexed application profiles and counts" } },
            ["/api/v1/conflicts"] = new { get = new { summary = "Cross-layer shortcut conflict audit of the live catalog (Win32 occupancy probes run via the keysight_audit_conflicts tool)" } },
            ["/api/v1/config"] = new { get = new { summary = "Read sanitized ~/.config/keysight/config.json" } },
            ["/api/v1/events"] = new { get = new { summary = "Real-time Server-Sent Events (SSE) state stream" } },
            ["/api/v1/handshake"] = new { get = new { summary = "Server proof (no token): HMAC-SHA256 proofs over ?nonce= for each accepted token" } },
            ["/api/v1/tool/{tool_name}"] = new { post = new { summary = "Invoke any of the 10 KeySight MCP tools via REST JSON" } }
        };
        return new
        {
            openapi = "3.1.0",
            info = new
            {
                title = "KeySight Local Agent & MCP API",
                version = ServerVersion,
                description = "Loopback-only REST, SSE, and Streamable HTTP MCP API for KeySight shortcut overlay, auditor, SM-2 trainer, and Keychron QMK/VIA studio. Every route requires Authorization: Bearer <token>."
            },
            servers = new[] { new { url = $"http://127.0.0.1:{Port}" } },
            components = new { securitySchemes = new { bearerAuth = new { type = "http", scheme = "bearer" } } },
            security = new[] { new Dictionary<string, string[]> { ["bearerAuth"] = Array.Empty<string>() } },
            paths = toolPaths
        };
    }

    // -----------------------------------------------------------------------
    // Native Zero-Python Stdio MCP (`KeySightWin.exe --mcp`) & Config Printer
    // -----------------------------------------------------------------------

    public static string FormatClientConfig(string client = "http")
    {
        int port = KeySightSharedConfig.ResolvePort();
        string url = $"http://127.0.0.1:{port}/mcp";
        string exePath = Environment.ProcessPath ?? "KeySightWin.exe";
        string c = (client ?? "http").Trim().ToLowerInvariant();
        if (c is "stdio" or "claude")
        {
            // The stdio server reads the local token itself; nothing secret goes into the client config.
            return JsonSerializer.Serialize(
                new { mcpServers = new Dictionary<string, object> { ["keysight"] = new { command = exePath, args = new[] { "--mcp" } } } },
                PrettyJson);
        }

        // HTTP clients must send the token on every request. The printed snippet contains it: treat it like a password.
        var entry = new Dictionary<string, object>();
        if (c == "vscode") entry["type"] = "http";
        entry["url"] = url;
        string token = KeySightSharedConfig.ResolveClientToken();
        if (!string.IsNullOrEmpty(token))
            entry["headers"] = new Dictionary<string, string> { ["Authorization"] = $"Bearer {token}" };
        object obj = c == "vscode"
            ? new { servers = new Dictionary<string, object> { ["keysight"] = entry } }
            : new { mcpServers = new Dictionary<string, object> { ["keysight"] = entry } };
        return JsonSerializer.Serialize(obj, PrettyJson);
    }

    private enum LiveForwardOutcome { NotDelivered, Answered, Failed }

    /// <summary>Connecting to the live app is quick or it is not running.</summary>
    private static readonly TimeSpan LiveConnectTimeout = TimeSpan.FromMilliseconds(350);

    /// <summary>How long the handshake answer may take (it never touches the UI thread).</summary>
    private static readonly TimeSpan LiveHandshakeTimeout = TimeSpan.FromSeconds(2);

    /// <summary>How long a forwarded call may take (a flash waits for an on-screen confirmation).
    /// KEYSIGHT_MCP_LIVE_TIMEOUT (seconds) overrides the 60 s default.</summary>
    private static TimeSpan ResolveLiveCallTimeout()
    {
        string? raw = Environment.GetEnvironmentVariable("KEYSIGHT_MCP_LIVE_TIMEOUT");
        if (!string.IsNullOrWhiteSpace(raw)
            && double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double secs)
            && !double.IsNaN(secs))
            return TimeSpan.FromSeconds(Math.Clamp(secs, 1.0, 3600.0));
        return TimeSpan.FromSeconds(60);
    }

    /// <summary>
    /// Forwards one JSON-RPC line to the running app. NotDelivered is returned only when the request was
    /// certainly not executed there (no TCP connection, or the listener rejected it before running it);
    /// only then may the caller use the standalone engine. Failed means the request was sent but no usable
    /// answer came back: it may have run, so it must not be repeated locally.
    /// </summary>
    private static (LiveForwardOutcome Outcome, int Status, string Text) ForwardToLiveApp(
        string baseUrl, string token, string line, TimeSpan connectTimeout, TimeSpan callTimeout)
    {
        // One handler per call, so "a connection was opened" always refers to this request.
        int connected = 0;
        using var handler = new SocketsHttpHandler
        {
            ConnectTimeout = connectTimeout,
            UseProxy = false,
            AllowAutoRedirect = false,
            ConnectCallback = async (ctx, ct) =>
            {
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(ctx.DnsEndPoint, ct).ConfigureAwait(false);
                    Interlocked.Exchange(ref connected, 1);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        };
        using var http = new HttpClient(handler) { Timeout = callTimeout };
        try
        {
            using var reqMsg = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/mcp")
            {
                Content = new StringContent(line, Encoding.UTF8, "application/json")
            };
            if (!string.IsNullOrEmpty(token))
                reqMsg.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
            using var respMsg = http.SendAsync(reqMsg).GetAwaiter().GetResult();
            int status = (int)respMsg.StatusCode;
            var respBody = respMsg.Content.ReadAsStringAsync().GetAwaiter().GetResult().Trim();
            if (respMsg.IsSuccessStatusCode || status is 400 or 503)
                return (LiveForwardOutcome.Answered, status, status == 202 ? "" : respBody);
            if (status < 500)
            {
                // 401/403/404 and the like: whatever listens there rejected the request before running it
                // (another user's instance, a different config dir, or not KeySight at all).
                return (LiveForwardOutcome.NotDelivered, status, "");
            }
            return (LiveForwardOutcome.Failed, status,
                $"The KeySight app answered HTTP {status}. The request may have run there; it was not retried.");
        }
        catch (Exception ex)
        {
            if (Volatile.Read(ref connected) == 0)
                return (LiveForwardOutcome.NotDelivered, 0, "");
            bool timedOut = ex is OperationCanceledException;
            return (LiveForwardOutcome.Failed, 0, timedOut
                ? $"The KeySight app did not answer within {callTimeout.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture)} s. The request may still complete there; it was not retried."
                : $"The connection to the KeySight app failed after the request was sent ({ex.GetBaseException().Message}). The request may have run there; it was not retried.");
        }
    }

    /// <summary>JSON-RPC error line for a forwarded call that failed after it was sent (null for notifications).</summary>
    private static string? LiveErrorResponse(string line, string message)
    {
        JsonNode? id = null;
        try
        {
            if (JsonNode.Parse(line) is JsonObject obj)
            {
                if (!obj.ContainsKey("id")) return null;
                id = obj["id"]?.DeepClone();
            }
        }
        catch { }
        return Encoding.UTF8.GetString(JsonRpcErrorBytes(id, -32000, message));
    }

    /// <summary>
    /// What the stdio proxy writes for an answer from the live app: the body itself when it is a JSON-RPC message,
    /// otherwise (for example the 503 "agent_mcp_disabled" JSON, or anything a foreign program returned) a proper
    /// JSON-RPC error for the request's id. Null when nothing should be written (a notification).
    /// </summary>
    public static string? NormalizeLiveAnswer(string requestLine, int status, string body)
    {
        JsonNode? parsed = null;
        try { parsed = string.IsNullOrWhiteSpace(body) ? null : JsonNode.Parse(body); } catch { }
        if (parsed is JsonObject o && o["jsonrpc"] is JsonValue jv && jv.TryGetValue<string>(out var ver) && ver == "2.0")
            return body;
        if (parsed is JsonArray) return body;
        JsonNode? id = null;
        try
        {
            if (JsonNode.Parse(requestLine) is JsonObject req)
            {
                if (!req.ContainsKey("id")) return null;
                id = req["id"]?.DeepClone();
            }
        }
        catch { }
        if (string.IsNullOrWhiteSpace(body) && status is >= 200 and < 300) return null;
        string detail = parsed is JsonObject po
            ? (po["hint"] ?? po["error"])?.ToString() ?? $"HTTP {status}"
            : $"HTTP {status} with a body that is not JSON-RPC";
        return Encoding.UTF8.GetString(JsonRpcErrorBytes(id, -32000, $"The KeySight app did not return a JSON-RPC answer: {detail}"));
    }

    public static int RunStdioMcp()
    {
        int port = KeySightSharedConfig.ResolvePort();
        string baseUrl = (Environment.GetEnvironmentVariable("KEYSIGHT_MCP_URL") ?? $"http://127.0.0.1:{port}").TrimEnd('/');
        bool loopbackUrl = KeySightSharedConfig.IsLoopbackUrl(baseUrl);
        // Tokens never cross the network in clear text: a plain-http URL must be loopback.
        bool liveAllowed = loopbackUrl || baseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        if (!liveAllowed)
            Console.Error.WriteLine($"KeySight: not forwarding to {baseUrl}: a non-loopback KEYSIGHT_MCP_URL must use https://. Serving requests locally.");
        // The per-install token is only ever sent to a loopback URL.
        string token = KeySightSharedConfig.ResolveClientToken(forLoopback: loopbackUrl);
        TimeSpan callTimeout = ResolveLiveCallTimeout();
        using var standalone = new KeySightAgentServer(ctrl: null, dispatcher: null, preferredPort: port);
        DateTime nextLiveProbeUtc = liveAllowed ? DateTime.MinValue : DateTime.MaxValue;

        string? line;
        while ((line = Console.ReadLine()) != null)
        {
            line = line.Trim();
            if (string.IsNullOrEmpty(line)) continue;

            // Fast path: proxy to the running KeySightWin embedded HTTP MCP server. The standalone engine
            // below serves the request only when it was certainly not executed there (5 s offline backoff).
            if (DateTime.UtcNow >= nextLiveProbeUtc)
            {
                // The token goes only to a loopback listener that first proves it already holds it, so a program
                // squatting on the port never receives it (nor gets to answer with forged results). A remote URL is
                // https://, where certificate validation authenticates the server.
                var (outcome, status, text) = !string.IsNullOrEmpty(token)
                        && (!loopbackUrl || VerifyLiveServer(baseUrl, token, LiveConnectTimeout, LiveHandshakeTimeout))
                    ? ForwardToLiveApp(baseUrl, token, line, LiveConnectTimeout, callTimeout)
                    : (LiveForwardOutcome.NotDelivered, 0, "");
                if (outcome == LiveForwardOutcome.Answered)
                {
                    string? answer = NormalizeLiveAnswer(line, status, text);
                    if (!string.IsNullOrEmpty(answer))
                    {
                        Console.WriteLine(answer);
                        Console.Out.Flush();
                    }
                    continue;
                }
                if (outcome == LiveForwardOutcome.Failed)
                {
                    // The live app received the request: never run it a second time locally.
                    string? err = LiveErrorResponse(line, text);
                    if (err != null)
                    {
                        Console.WriteLine(err);
                        Console.Out.Flush();
                    }
                    continue;
                }
                nextLiveProbeUtc = DateTime.UtcNow.AddSeconds(5);
            }

            // Full real offline/standalone fallback
            try
            {
                var node = JsonNode.Parse(line) as JsonObject;
                if (node == null)
                {
                    Console.WriteLine(Encoding.UTF8.GetString(JsonRpcErrorBytes(null, -32600, "Invalid JSON-RPC request")));
                    Console.Out.Flush();
                    continue;
                }
                var resp = standalone.ProcessJsonRpcAsync(node).GetAwaiter().GetResult();
                if (resp != null)
                {
                    Console.WriteLine(resp.ToJsonString(CompactJson));
                    Console.Out.Flush();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(Encoding.UTF8.GetString(JsonRpcErrorBytes(null, -32700, ex.Message)));
                Console.Out.Flush();
            }
        }
        return 0;
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    private static (int, string, byte[], Dictionary<string, string>?) JsonResp(int status, object payload) =>
        (status, "application/json", JsonSerializer.SerializeToUtf8Bytes(payload, CompactJson), null);

    private static JsonObject JsonRpcResult(JsonNode? id, JsonNode result) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id?.DeepClone(),
        ["result"] = result
    };

    private static JsonObject JsonRpcError(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id?.DeepClone(),
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message }
    };

    private static byte[] JsonRpcErrorBytes(JsonNode? id, int code, string message) =>
        Encoding.UTF8.GetBytes(JsonRpcError(id, code, message).ToJsonString(CompactJson));

    /// <summary>application/x-www-form-urlencoded query: '+' is a space (as in Python's parse_qs), then %XX decoding.</summary>
    internal static Dictionary<string, string> ParseQuery(string qs)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(qs)) return map;
        static string Decode(string raw) => Uri.UnescapeDataString(raw.Replace('+', ' '));
        foreach (var part in qs.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq > 0)
                map[Decode(part[..eq])] = Decode(part[(eq + 1)..]);
        }
        return map;
    }

    private static string? GetString(JsonObject obj, string key) =>
        obj[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static bool GetBool(JsonObject obj, string key, bool def)
    {
        if (obj[key] is JsonValue v && v.TryGetValue<bool>(out var b)) return b;
        if (obj[key] != null && bool.TryParse(obj[key]!.ToString(), out var pb)) return pb;
        return def;
    }

    private static bool? GetNullableBool(JsonObject obj, string key)
    {
        if (obj[key] == null) return null;
        if (obj[key] is JsonValue v && v.TryGetValue<bool>(out var b)) return b;
        if (bool.TryParse(obj[key]!.ToString(), out var pb)) return pb;
        return null;
    }

    private static int? GetInt(JsonObject obj, string key)
    {
        if (obj[key] == null) return null;
        if (obj[key] is JsonValue v && v.TryGetValue<int>(out var i)) return i;
        if (int.TryParse(obj[key]!.ToString(), out var pi)) return pi;
        return null;
    }

    private static double? GetDouble(JsonObject obj, string key)
    {
        if (obj[key] == null) return null;
        if (obj[key] is JsonValue v && v.TryGetValue<double>(out var d)) return d;
        if (double.TryParse(obj[key]!.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var pd)) return pd;
        return null;
    }

    private static List<string> ParseTokensArg(JsonNode? node)
    {
        if (node is JsonArray arr)
            return arr.Select(x => x?.GetValue<string>()?.Trim() ?? "").Where(s => !string.IsNullOrEmpty(s)).ToList();
        if (node != null)
            return KeyCodeMap.ParseStringChordToTokens(node.ToString());
        return new();
    }

    private static List<string> ParseStringArray(JsonNode? node)
    {
        if (node is JsonArray arr)
            return arr.Select(x => x?.GetValue<string>()?.Trim() ?? "").Where(s => !string.IsNullOrEmpty(s)).ToList();
        return new();
    }

    private static ushort? ParseHexKeycode(string raw)
    {
        string s = raw.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            ushort.TryParse(s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort hv))
            return hv;
        if (ushort.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort dv))
            return dv;
        return null;
    }
}
