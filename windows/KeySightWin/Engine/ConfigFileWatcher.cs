using System.IO;

namespace KeySightWin.Engine;

/// <summary>
/// Debounced FileSystemWatcher across PowerToys, Hex, Windows Terminal, Antigravity,
/// VS Code, Chrome Preferences, and Raycast scripts. Zero polling overhead!
/// </summary>
public sealed class ConfigFileWatcher : IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly Action<string> _onChanged;
    private readonly object _gate = new();
    private readonly System.Threading.Timer _debounce;
    private string _pendingSource = "";
    private bool _disposed;

    public ConfigFileWatcher(Action<string> onChanged)
    {
        _onChanged = onChanged;
        _debounce = new System.Threading.Timer(_ =>
        {
            string src;
            lock (_gate)
            {
                if (_disposed) return;
                src = _pendingSource;
            }
            _onChanged(src);
        }, null, Timeout.Infinite, Timeout.Infinite);
    }

    public void Start()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        WatchDir(Path.Combine(local, "Microsoft", "PowerToys"), "*.json", true, "PowerToys");
        WatchDir(Path.Combine(roaming, "hex"), "settings.json", false, "Hex");
        WatchDir(Path.Combine(home, ".config", "spacewin"), "config.toml", false, "SpaceWin");
        WatchDir(Path.Combine(home, ".config", "desk-brightness"), "config.json", false, "DeskLux");
        WatchDir(Path.Combine(home, ".config", "pixel-bridge"), "config.json", false, "PixelBridge");
        WatchDir(Path.Combine(home, ".config", "raycast", "scripts"), "*.*", false, "Raycast Scripts");
        WatchDir(Path.Combine(roaming, "Antigravity", "User"), "keybindings.json", false, "Antigravity");
        WatchDir(Path.Combine(roaming, "Code", "User"), "keybindings.json", false, "VS Code");
        WatchDir(Path.Combine(home, ".gemini", "antigravity-cli"), "keybindings.json", false, "Antigravity CLI");
        WatchDir(Path.Combine(local, "LenovoLegionToolkit"), "settings.json", false, "Legion Toolkit");
        WatchDir(Path.Combine(local, "Google", "Chrome", "User Data", "Default"), "Preferences", false, "Chrome Extensions");

        // Windows Terminal package dir
        string pkgs = Path.Combine(local, "Packages");
        if (Directory.Exists(pkgs))
        {
            foreach (var dir in Directory.GetDirectories(pkgs, "Microsoft.WindowsTerminal*"))
            {
                WatchDir(Path.Combine(dir, "LocalState"), "settings.json", false, "Windows Terminal");
            }
        }
    }

    private void WatchDir(string dir, string filter, bool subdirs, string label)
    {
        if (!Directory.Exists(dir)) return;
        try
        {
            var fsw = new FileSystemWatcher(dir, filter)
            {
                IncludeSubdirectories = subdirs,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size
            };
            FileSystemEventHandler handler = (_, _) => Trigger(label);
            fsw.Changed += handler;
            fsw.Created += handler;
            fsw.Renamed += (_, _) => Trigger(label);
            fsw.EnableRaisingEvents = true;
            _watchers.Add(fsw);
        }
        catch { }
    }

    private void Trigger(string label)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _pendingSource = label;
            _debounce.Change(600, Timeout.Infinite);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _debounce.Change(Timeout.Infinite, Timeout.Infinite);
            _debounce.Dispose();
        }
        foreach (var w in _watchers)
        {
            try { w.EnableRaisingEvents = false; w.Dispose(); } catch { }
        }
        _watchers.Clear();
    }
}
