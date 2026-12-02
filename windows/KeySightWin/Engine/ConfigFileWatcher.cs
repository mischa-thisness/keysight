using System.IO;
using System.IO.Enumeration;
using System.Text.Json;

namespace KeySightWin.Engine;

/// <summary>
/// Debounced watcher for the exact config files LiveConfigParser reads (PowerToys, Hex, SpaceWin, DeskLux,
/// PixelBridge, Raycast scripts, Windows Terminal, Antigravity, VS Code, Antigravity CLI, Legion Toolkit and
/// Chrome extension commands).
/// <list type="bullet">
/// <item>One non-recursive FileSystemWatcher per containing folder; events for other files in that folder are dropped.</item>
/// <item>Each source has its own debounce and is only reported when its signature (size + write time, or a content
/// fingerprint for Chrome Preferences, which Chrome rewrites for every pref change) actually changed.</item>
/// <item>Folders that do not exist yet (tools installed after launch, new Windows Terminal packages) are retried on a
/// slow cadence; the same pass reports changes a watcher missed (for example after a buffer overflow).</item>
/// </list>
/// </summary>
public sealed class ConfigFileWatcher : IDisposable
{
    private const int RetryIntervalMs = 5 * 60 * 1000;

    private sealed class Target
    {
        public Target(string label, int debounceMs, Func<string, string?>? fingerprint = null)
        {
            Label = label;
            DebounceMs = debounceMs;
            Fingerprint = fingerprint;
        }

        public string Label { get; }
        public int DebounceMs { get; }
        public Func<string, string?>? Fingerprint { get; }
        public List<string> Files { get; } = new();
        /// <summary>Folders whose matching entries matter (non-recursive), e.g. Raycast scripts/*.ps1.</summary>
        public List<(string Dir, string Pattern)> Folders { get; } = new();
        public System.Threading.Timer? Debounce { get; set; }
        public string LastSignature { get; set; } = "";
    }

    private readonly Action<string> _onChanged;
    private readonly object _gate = new();
    private readonly Dictionary<string, Target> _targets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string Stat, string Value)> _fingerprintCache = new(StringComparer.OrdinalIgnoreCase);
    private System.Threading.Timer? _retryTimer;
    private bool _started;
    private bool _disposed;

    public ConfigFileWatcher(Action<string> onChanged)
    {
        _onChanged = onChanged;
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _started) return;
            _started = true;
            foreach (var t in BuildTargets())
            {
                _targets[t.Label] = t;
                t.LastSignature = Signature(t);
            }
            RefreshWatchersLocked();
            _retryTimer = new System.Threading.Timer(_ => PeriodicCheck(), null, RetryIntervalMs, RetryIntervalMs);
        }
    }

    private static List<Target> BuildTargets()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        Target FileTarget(string label, int debounceMs, params string[] files)
        {
            var t = new Target(label, debounceMs);
            t.Files.AddRange(files);
            return t;
        }

        var targets = new List<Target>
        {
            FileTarget("PowerToys", 600, LiveConfigParser.PowerToysConfigFiles(Path.Combine(local, "Microsoft", "PowerToys")).ToArray()),
            FileTarget("Hex", 600, Path.Combine(roaming, "hex", "settings.json")),
            FileTarget("SpaceWin", 600, Path.Combine(home, ".config", "spacewin", "config.toml")),
            FileTarget("DeskLux", 600, Path.Combine(home, ".config", "desk-brightness", "config.json")),
            FileTarget("PixelBridge", 600, Path.Combine(home, ".config", "pixel-bridge", "config.json")),
            FileTarget("Antigravity", 600, Path.Combine(roaming, "Antigravity", "User", "keybindings.json")),
            FileTarget("VS Code", 600, Path.Combine(roaming, "Code", "User", "keybindings.json")),
            FileTarget("Antigravity CLI", 600, Path.Combine(home, ".gemini", "antigravity-cli", "keybindings.json")),
            FileTarget("Legion Toolkit", 600, Path.Combine(local, "LenovoLegionToolkit", "settings.json")),
        };

        var raycast = new Target("Raycast Scripts", 600);
        raycast.Folders.Add((Path.Combine(home, ".config", "raycast", "scripts"), "*.ps1"));
        targets.Add(raycast);

        var chrome = new Target("Chrome Extensions", 1200, ChromeCommandsFingerprint);
        chrome.Files.Add(Path.Combine(local, "Google", "Chrome", "User Data", "Default", "Preferences"));
        targets.Add(chrome);

        var terminal = new Target("Windows Terminal", 600);
        string pkgs = Path.Combine(local, "Packages");
        try
        {
            if (Directory.Exists(pkgs))
            {
                foreach (var dir in Directory.GetDirectories(pkgs, "Microsoft.WindowsTerminal*"))
                    terminal.Files.Add(Path.Combine(dir, "LocalState", "settings.json"));
            }
        }
        catch { }
        targets.Add(terminal);

        return targets;
    }

    /// <summary>Only <c>extensions.commands</c> in Chrome's Preferences matters to KeySight.</summary>
    internal static string? ChromeCommandsFingerprint(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(fs);
            if (doc.RootElement.TryGetProperty("extensions", out var ext)
                && ext.ValueKind == JsonValueKind.Object
                && ext.TryGetProperty("commands", out var cmds))
                return cmds.GetRawText();
            return "none";
        }
        catch { return null; }
    }

    internal static string StatSignature(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            return fi.Exists ? $"{fi.Length}:{fi.LastWriteTimeUtc.Ticks}" : "-";
        }
        catch { return "-"; }
    }

    private static string FolderSignature(string dir, string pattern)
    {
        try
        {
            var di = new DirectoryInfo(dir);
            if (!di.Exists) return "-";
            return string.Join("|", di.EnumerateFiles(pattern)
                .Select(f => $"{f.Name}:{f.Length}:{f.LastWriteTimeUtc.Ticks}")
                .OrderBy(s => s, StringComparer.OrdinalIgnoreCase));
        }
        catch { return "-"; }
    }

    private string Signature(Target t)
    {
        var parts = new List<string>();
        foreach (var f in t.Files)
        {
            string stat = StatSignature(f);
            if (t.Fingerprint != null && stat != "-")
            {
                if (_fingerprintCache.TryGetValue(f, out var cached) && cached.Stat == stat)
                {
                    parts.Add(cached.Value);
                }
                else
                {
                    string value = t.Fingerprint(f) ?? $"unreadable:{stat}";
                    _fingerprintCache[f] = (stat, value);
                    parts.Add(value);
                }
            }
            else
            {
                _fingerprintCache.Remove(f);
                parts.Add(stat);
            }
        }
        foreach (var (dir, pattern) in t.Folders) parts.Add(FolderSignature(dir, pattern));
        return string.Join("\n", parts);
    }

    /// <summary>Creates a watcher for every folder that now exists and holds a watched file or folder target.</summary>
    private void RefreshWatchersLocked()
    {
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in _targets.Values)
        {
            foreach (var f in t.Files)
            {
                string? dir = Path.GetDirectoryName(f);
                if (!string.IsNullOrEmpty(dir)) wanted.Add(dir);
            }
            foreach (var (dir, _) in t.Folders) wanted.Add(dir);
        }

        foreach (var dir in _watchers.Keys.Where(d => !wanted.Contains(d)).ToList())
        {
            try { _watchers[dir].EnableRaisingEvents = false; _watchers[dir].Dispose(); } catch { }
            _watchers.Remove(dir);
        }

        foreach (var dir in wanted)
        {
            if (_watchers.ContainsKey(dir) || !Directory.Exists(dir)) continue;
            try
            {
                var fsw = new FileSystemWatcher(dir)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName
                };
                string watchedDir = dir;
                fsw.Changed += (_, e) => OnFsEvent(watchedDir, e.FullPath);
                fsw.Created += (_, e) => OnFsEvent(watchedDir, e.FullPath);
                fsw.Deleted += (_, e) => OnFsEvent(watchedDir, e.FullPath);
                fsw.Renamed += (_, e) =>
                {
                    OnFsEvent(watchedDir, e.OldFullPath);
                    OnFsEvent(watchedDir, e.FullPath);
                };
                // Buffer overflow or the folder went away: re-check every source in this folder.
                fsw.Error += (_, _) => OnFolderError(watchedDir);
                fsw.EnableRaisingEvents = true;
                _watchers[dir] = fsw;
            }
            catch { }
        }
    }

    private void OnFsEvent(string dir, string fullPath)
    {
        lock (_gate)
        {
            if (_disposed) return;
            string name = Path.GetFileName(fullPath);
            foreach (var t in _targets.Values)
            {
                bool hit = t.Files.Any(f => string.Equals(f, fullPath, StringComparison.OrdinalIgnoreCase))
                    || t.Folders.Any(x => string.Equals(x.Dir, dir, StringComparison.OrdinalIgnoreCase)
                                          && FileSystemName.MatchesSimpleExpression(x.Pattern, name));
                if (hit) ScheduleLocked(t);
            }
        }
    }

    private void OnFolderError(string dir)
    {
        lock (_gate)
        {
            if (_disposed) return;
            foreach (var t in _targets.Values)
            {
                if (t.Files.Any(f => string.Equals(Path.GetDirectoryName(f), dir, StringComparison.OrdinalIgnoreCase))
                    || t.Folders.Any(x => string.Equals(x.Dir, dir, StringComparison.OrdinalIgnoreCase)))
                    ScheduleLocked(t);
            }
            if (_watchers.TryGetValue(dir, out var fsw) && !Directory.Exists(dir))
            {
                try { fsw.EnableRaisingEvents = false; fsw.Dispose(); } catch { }
                _watchers.Remove(dir);
            }
        }
    }

    private void ScheduleLocked(Target t)
    {
        t.Debounce ??= new System.Threading.Timer(_ => FireIfChanged(t.Label), null, Timeout.Infinite, Timeout.Infinite);
        t.Debounce.Change(t.DebounceMs, Timeout.Infinite);
    }

    private void FireIfChanged(string label)
    {
        lock (_gate)
        {
            if (_disposed || !_targets.TryGetValue(label, out var t)) return;
            string sig = Signature(t);
            if (sig == t.LastSignature) return;
            t.LastSignature = sig;
        }
        _onChanged(label);
    }

    private void PeriodicCheck()
    {
        var changed = new List<string>();
        lock (_gate)
        {
            if (_disposed) return;
            // Pick up Windows Terminal packages installed since the last pass.
            foreach (var fresh in BuildTargets())
            {
                if (!_targets.TryGetValue(fresh.Label, out var t)) continue;
                foreach (var f in fresh.Files)
                    if (!t.Files.Contains(f, StringComparer.OrdinalIgnoreCase)) t.Files.Add(f);
            }
            RefreshWatchersLocked();
            foreach (var t in _targets.Values)
            {
                string sig = Signature(t);
                if (sig == t.LastSignature) continue;
                t.LastSignature = sig;
                changed.Add(t.Label);
            }
        }
        foreach (var label in changed) _onChanged(label);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _retryTimer?.Dispose();
            _retryTimer = null;
            foreach (var t in _targets.Values)
            {
                t.Debounce?.Dispose();
                t.Debounce = null;
            }
            foreach (var w in _watchers.Values)
            {
                try { w.EnableRaisingEvents = false; w.Dispose(); } catch { }
            }
            _watchers.Clear();
        }
    }
}
