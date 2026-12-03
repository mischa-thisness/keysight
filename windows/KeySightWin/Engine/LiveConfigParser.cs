using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using KeySightWin.Models;
using Microsoft.Win32;

namespace KeySightWin.Engine;

public sealed class LiveParseResult
{
    public List<string> SyncedSources { get; } = new();
    public Dictionary<string, List<string>> TokenOverrides { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> DescriptionOverrides { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> DisabledIds { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<ShortcutItem> ExtraShortcuts { get; } = new();
    public List<HotkeyAuditEntry> AuditEntries { get; } = new();
    public string PowerToysSummary { get; set; } = "";
    /// <summary>Positional ids of live keybindings.json items from before state schema 2, mapped to their stable ids.</summary>
    public Dictionary<string, string> LegacyLiveIds { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Appends another source's result, with the same precedence as parsing it after this one.</summary>
    internal void MergeFrom(LiveParseResult other)
    {
        SyncedSources.AddRange(other.SyncedSources);
        foreach (var kv in other.TokenOverrides) TokenOverrides[kv.Key] = kv.Value;
        foreach (var kv in other.DescriptionOverrides) DescriptionOverrides[kv.Key] = kv.Value;
        DisabledIds.UnionWith(other.DisabledIds);
        ExtraShortcuts.AddRange(other.ExtraShortcuts);
        AuditEntries.AddRange(other.AuditEntries);
        if (!string.IsNullOrEmpty(other.PowerToysSummary)) PowerToysSummary = other.PowerToysSummary;
        foreach (var kv in other.LegacyLiveIds) LegacyLiveIds[kv.Key] = kv.Value;
    }
}

/// <summary>
/// Live Windows 11 Shortcut Sync &amp; Conflict Auditor.
/// Parses real config files across PowerToys, Hex, Raycast, Windows Terminal, Antigravity/VS Code/CLI,
/// Chrome Extensions, Start Menu .lnk hotkeys, Lenovo Legion Toolkit, and Windows Registry,
/// AND runs non-destructive Win32 RegisterHotKey occupancy probes to detect real conflicts.
/// Each source's result is cached and keyed by the size and write time of the files it reads, so a re-parse after
/// one config change only re-reads that config. ParseAll is thread-safe and meant to run off the UI thread.
/// </summary>
public sealed class LiveConfigParser
{
    private readonly object _lock = new();
    private readonly Dictionary<string, (string Sig, LiveParseResult Part)> _sourceCache = new(StringComparer.Ordinal);
    private (string Sig, Dictionary<string, string> Names)? _extensionNames;
    private readonly Dictionary<string, (long Ticks, long Length, List<string> Tokens)> _lnkCache = new(StringComparer.OrdinalIgnoreCase);
    private RaycastLogState? _raycastLog;

    public LiveParseResult ParseAll(bool includeWin32Probes = true)
    {
        lock (_lock)
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var res = new LiveParseResult();

            Cached(res, "spacewin", new[] { Path.Combine(home, ".config", "spacewin", "config.toml") }, ParseSpaceWin);
            Cached(res, "desklux", new[]
            {
                Path.Combine(home, ".config", "desk-brightness", "config.json"),
                Path.Combine(home, ".config", "pixel-bridge", "config.json"),
                Path.Combine(home, ".config", "desk-presence", "config.json")
            }, ParseDeskLuxAndPixel);
            Cached(res, "powertoys", PowerToysConfigFiles(Path.Combine(local, "Microsoft", "PowerToys")), ParsePowerToys);
            Cached(res, "hex", new[] { Path.Combine(roaming, "hex", "settings.json") }, ParseHex);
            ParseRaycast(res);
            Cached(res, "terminal", WindowsTerminalSettingsFiles(local), ParseWindowsTerminal);
            Cached(res, "ide", new[]
            {
                Path.Combine(roaming, "Antigravity", "User", "keybindings.json"),
                Path.Combine(roaming, "Code", "User", "keybindings.json"),
                Path.Combine(home, ".gemini", "antigravity-cli", "keybindings.json")
            }, ParseVsCodeAndAntigravity);
            string chromeUser = Path.Combine(local, "Google", "Chrome", "User Data", "Default");
            var ext = ChromeExtensionNames(Path.Combine(chromeUser, "Extensions"));
            Cached(res, "chrome", new[] { Path.Combine(chromeUser, "Preferences") },
                r => ParseChromeExtensions(r, ext.Names), extraSig: ext.Sig);
            ParseStartMenuHotkeys(res);
            ParseWindowsRegistry(res);
            if (includeWin32Probes) RunWin32HotkeyOccupancyAudit(res);
            DetectLogicalConflicts(res);

            return res;
        }
    }

    private void Cached(LiveParseResult res, string key, IEnumerable<string> inputs, Action<LiveParseResult> parse, string extraSig = "")
    {
        string sig = string.Join("|", inputs.Select(FileSignature)) + "|" + extraSig;
        if (_sourceCache.TryGetValue(key, out var hit) && hit.Sig == sig)
        {
            res.MergeFrom(hit.Part);
            return;
        }
        var part = new LiveParseResult();
        parse(part);
        _sourceCache[key] = (sig, part);
        res.MergeFrom(part);
    }

    /// <summary>Cheap identity of a file: size and last write time ("-" when missing).</summary>
    internal static string FileSignature(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            return fi.Exists ? $"{fi.Length}:{fi.LastWriteTimeUtc.Ticks}" : "-";
        }
        catch { return "-"; }
    }

    private static List<string> WindowsTerminalSettingsFiles(string local)
    {
        var files = new List<string>();
        string pkgs = Path.Combine(local, "Packages");
        try
        {
            if (Directory.Exists(pkgs))
            {
                foreach (var dir in Directory.GetDirectories(pkgs, "Microsoft.WindowsTerminal*").OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                    files.Add(Path.Combine(dir, "LocalState", "settings.json"));
            }
        }
        catch { }
        return files;
    }

    private static readonly Dictionary<string, (string Id, string DefaultChord)> SpaceWinCmdMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["focus left"] = ("sw.focus_left", "alt+h"),
        ["focus down"] = ("sw.focus_down", "alt+j"),
        ["focus up"] = ("sw.focus_up", "alt+k"),
        ["focus right"] = ("sw.focus_right", "alt+l"),
        ["move left"] = ("sw.move_left", "alt+shift+h"),
        ["move down"] = ("sw.move_down", "alt+shift+j"),
        ["move up"] = ("sw.move_up", "alt+shift+k"),
        ["move right"] = ("sw.move_right", "alt+shift+l"),
        ["float"] = ("sw.float", "alt+shift+space"),
        ["float-remember"] = ("sw.float_remember", "alt+ctrl+space"),
        ["fullscreen"] = ("sw.fullscreen", "alt+shift+f"),
        ["flip-axis"] = ("sw.flip_axis", "alt+/"),
        ["resize shrink"] = ("sw.resize_shrink", "alt+-"),
        ["resize grow"] = ("sw.resize_grow", "alt+="),
        ["balance"] = ("sw.balance", "alt+shift+b"),
        ["retile"] = ("sw.retile", "alt+shift+r"),
        ["toggle-pause"] = ("sw.toggle_pause", "alt+shift+p"),
        ["layout toggle"] = ("sw.layout_toggle", "alt+shift+m"),
    };

    private static void ParseSpaceWin(LiveParseResult res)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string cfgPath = Path.Combine(home, ".config", "spacewin", "config.toml");
        if (!File.Exists(cfgPath)) return;

        try
        {
            string raw = File.ReadAllText(cfgPath);
            res.SyncedSources.Add("SpaceWin config.toml");

            string layout = "dwindle";
            int resizeStep = 50;
            bool hotkeysEnabled = true;
            bool defaultsEnabled = true;
            int userRules = 0;
            string section = "";
            var customBindings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var rawLine in raw.Split('\n'))
            {
                string line = rawLine.Trim();
                int hashIdx = line.IndexOf('#');
                if (hashIdx >= 0) line = line[..hashIdx].Trim();
                if (string.IsNullOrEmpty(line)) continue;

                if (line.StartsWith("[[rules]]", StringComparison.Ordinal))
                {
                    userRules++;
                    section = "rules";
                    continue;
                }
                if (line.StartsWith("[", StringComparison.Ordinal) && line.EndsWith("]", StringComparison.Ordinal))
                {
                    section = line[1..^1].Trim().ToLowerInvariant();
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line[..eq].Trim().Trim('"');
                string v = line[(eq + 1)..].Trim().Trim('"');

                if (section == "settings")
                {
                    if (k.Equals("layout", StringComparison.OrdinalIgnoreCase)) layout = v;
                    else if (k.Equals("resize_step", StringComparison.OrdinalIgnoreCase) && int.TryParse(v, out int step)) resizeStep = step;
                }
                else if (section == "hotkeys")
                {
                    if (k.Equals("enabled", StringComparison.OrdinalIgnoreCase)) hotkeysEnabled = !v.Equals("false", StringComparison.OrdinalIgnoreCase);
                    else if (k.Equals("defaults", StringComparison.OrdinalIgnoreCase)) defaultsEnabled = !v.Equals("false", StringComparison.OrdinalIgnoreCase);
                }
                else if (section == "hotkeys.bindings")
                {
                    customBindings[k.ToLowerInvariant()] = v;
                }
            }

            res.DescriptionOverrides["sw.layout_toggle"] = $"Switches monitor tiling mode between Dwindle spiral and Columns (live config: layout={layout}, {userRules} custom rule(s)).";
            res.DescriptionOverrides["sw.resize_shrink"] = $"Shrinks the focused tile by {resizeStep} DIPs (live SpaceWin resize_step).";
            res.DescriptionOverrides["sw.resize_grow"] = $"Expands the focused tile by {resizeStep} DIPs (live SpaceWin resize_step).";

            if (!hotkeysEnabled)
            {
                foreach (var kv in SpaceWinCmdMap.Values) res.DisabledIds.Add(kv.Id);
                return;
            }
            if (!defaultsEnabled)
            {
                foreach (var kv in SpaceWinCmdMap.Values) res.DisabledIds.Add(kv.Id);
            }

            // Apply custom overrides / unbinds from [hotkeys.bindings]
            var byDefaultChord = SpaceWinCmdMap.ToDictionary(kv => kv.Value.DefaultChord, kv => kv.Value.Id, StringComparer.OrdinalIgnoreCase);
            foreach (var (chordStr, cmd) in customBindings)
            {
                if (string.IsNullOrWhiteSpace(cmd) || cmd.Equals("none", StringComparison.OrdinalIgnoreCase))
                {
                    if (byDefaultChord.TryGetValue(chordStr, out var disabledId))
                        res.DisabledIds.Add(disabledId);
                    continue;
                }
                var toks = KeyCodeMap.ParseStringChordToTokens(chordStr);
                if (toks.Count == 0) continue;
                if (SpaceWinCmdMap.TryGetValue(cmd, out var known))
                {
                    res.DisabledIds.Remove(known.Id);
                    res.TokenOverrides[known.Id] = toks;
                }
                else
                {
                    res.ExtraShortcuts.Add(new ShortcutItem
                    {
                        Id = $"sw.custom.{cmd.ToLowerInvariant().Replace(" ", "_")}",
                        AppId = "layer.spacewin",
                        AppName = "SpaceWin",
                        Category = "Custom Bindings",
                        Title = $"SpaceWin: {cmd}",
                        Description = $"Custom binding in SpaceWin config.toml (`{chordStr}` = `{cmd}`).",
                        Tokens = toks,
                        DefaultTokens = new List<string>(toks),
                        Source = ShortcutSource.SpaceWin,
                        IsGlobal = true,
                        Keywords = new() { "spacewin", "spaceman", cmd.ToLowerInvariant() }
                    });
                }
            }
        }
        catch { }
    }

    private static void ParseDeskLuxAndPixel(LiveParseResult res)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        string dlCfg = Path.Combine(home, ".config", "desk-brightness", "config.json");
        if (File.Exists(dlCfg))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(dlCfg));
                res.SyncedSources.Add("DeskLux config.json");
                int targetNits = doc.RootElement.TryGetProperty("targetNits", out var tn) && tn.ValueKind == JsonValueKind.Number ? tn.GetInt32() : 150;
                var presetSummary = new List<string>();
                if (doc.RootElement.TryGetProperty("presets", out var pr) && pr.ValueKind == JsonValueKind.Object)
                {
                    foreach (var p in pr.EnumerateObject())
                        presetSummary.Add($"{p.Name}={p.Value.GetInt32()}");
                }
                string pStr = presetSummary.Count > 0 ? $" · Presets: {string.Join(", ", presetSummary)} nits" : "";
                res.DescriptionOverrides["dl.toggle_flyout"] = $"Opens/closes DeskLuxWin 3-display luminance sync (live target: {targetNits} nits{pStr}).";
            }
            catch { }
        }

        if (File.Exists(Path.Combine(home, ".config", "pixel-bridge", "config.json")))
            res.SyncedSources.Add("PixelWin config.json");
        if (File.Exists(Path.Combine(home, ".config", "desk-presence", "config.json")))
            res.SyncedSources.Add("DeskPresence BLE");
    }

    private static readonly (string Dir, string Key, string Prop, string Id, string Title, string Desc, bool Essential)[] PowerToysModuleSpecs =
    {
        ("FancyZones", "FancyZones", "fancyzones_editor_hotkey", "pt.fancyzones_editor", "FancyZones Layout Editor", "Opens PowerToys FancyZones zone layout editor.", true),
        ("FancyZones", "FancyZones", "fancyzones_nextTab_hotkey", "pt.fancyzones_next_tab", "FancyZones Next Window in Zone", "Cycles to the next stacked window in the current FancyZones zone.", false),
        ("FancyZones", "FancyZones", "fancyzones_prevTab_hotkey", "pt.fancyzones_prev_tab", "FancyZones Previous Window in Zone", "Cycles to the previous stacked window in the current FancyZones zone.", false),
        ("FancyZones", "FancyZones", "fancyzones_monitorRotation_hotkey", "pt.fancyzones_rotate", "FancyZones Monitor Rotation", "Rotates layout across monitors in FancyZones.", false),
        ("Peek", "Peek", "ActivationShortcut", "pt.peek", "PowerToys Peek (Quick Look)", "Instant Quick-Look file preview inside File Explorer.", true),
        ("LightSwitch", "LightSwitch", "toggle-theme-hotkey", "pt.lightswitch", "Toggle Windows Light / Dark Theme", "PowerToys LightSwitch instant theme toggle.", true),
        ("AlwaysOnTop", "AlwaysOnTop", "hotkey", "pt.always_on_top", "Pin Window Always On Top", "Pins the focused window above all other windows (PowerToys AlwaysOnTop).", false),
        ("ColorPicker", "ColorPicker", "ActivationShortcut", "pt.color_picker", "PowerToys Color Picker", "Samples HEX/RGB color under cursor.", false),
        ("TextExtractor", "TextExtractor", "ActivationShortcut", "pt.text_extractor", "PowerToys OCR Text Extractor", "Copies text from any screen region using OCR.", false),
        ("AdvancedPaste", "AdvancedPaste", "advanced-paste-ui-hotkey", "pt.advanced_paste", "PowerToys Advanced Paste", "Paste clipboard as plain text, markdown, or JSON.", false),
        ("Shortcut Guide", "Shortcut Guide", "open_shortcutguide", "pt.shortcut_guide", "PowerToys Shortcut Guide", "Built-in Windows key overlay (disabled in favor of KeySightWin).", false),
        ("Workspaces", "Workspaces", "hotkey", "pt.workspaces", "PowerToys Workspaces Launcher", "Launches saved multi-app window arrangements.", false),
    };

    /// <summary>Every PowerToys file ParsePowerToys reads (watched individually by ConfigFileWatcher).</summary>
    public static IReadOnlyList<string> PowerToysConfigFiles(string ptRoot)
    {
        var files = new List<string> { Path.Combine(ptRoot, "settings.json") };
        foreach (var dir in PowerToysModuleSpecs.Select(s => s.Dir).Distinct(StringComparer.OrdinalIgnoreCase))
            files.Add(Path.Combine(ptRoot, dir, "settings.json"));
        files.Add(Path.Combine(ptRoot, "Keyboard Manager", "default.json"));
        return files;
    }

    private static void ParsePowerToys(LiveParseResult res)
    {
        string ptRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "PowerToys");
        string mainCfg = Path.Combine(ptRoot, "settings.json");
        if (!File.Exists(mainCfg)) return;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(mainCfg));
            if (!doc.RootElement.TryGetProperty("enabled", out var enabledObj)) return;

            var enabledMap = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in enabledObj.EnumerateObject())
                enabledMap[prop.Name] = prop.Value.ValueKind == JsonValueKind.True;

            var enabledList = enabledMap.Where(kv => kv.Value).Select(kv => kv.Key).OrderBy(x => x).ToList();
            res.PowerToysSummary = $"{enabledList.Count} active ({string.Join(", ", enabledList.Take(4))})";
            res.SyncedSources.Add("PowerToys");

            // Check module hotkeys
            foreach (var spec in PowerToysModuleSpecs)
            {
                bool isEnabled = enabledMap.TryGetValue(spec.Key, out bool en) && en;
                string modFile = Path.Combine(ptRoot, spec.Dir, "settings.json");
                if (!File.Exists(modFile)) continue;

                try
                {
                    using var mdoc = JsonDocument.Parse(File.ReadAllText(modFile));
                    if (!mdoc.RootElement.TryGetProperty("properties", out var props)) continue;
                    if (!props.TryGetProperty(spec.Prop, out var rawVal)) continue;

                    // Check sub-feature toggle inside module settings (e.g. fancyzones_monitorRotation = false!)
                    if (spec.Id == "pt.fancyzones_rotate"
                        && props.TryGetProperty("fancyzones_monitorRotation", out var rotProp))
                    {
                        bool rotOn = rotProp.ValueKind == JsonValueKind.Object && rotProp.TryGetProperty("value", out var rv)
                            ? rv.ValueKind == JsonValueKind.True
                            : rotProp.ValueKind == JsonValueKind.True;
                        if (!rotOn) isEnabled = false;
                    }

                    JsonElement hk = rawVal.ValueKind == JsonValueKind.Object && rawVal.TryGetProperty("value", out var inner)
                        ? inner : rawVal;

                    var tokens = ParsePowerToysHotkey(hk);
                    if (tokens.Count == 0) continue;

                    res.TokenOverrides[spec.Id] = tokens;
                    if (!isEnabled)
                    {
                        res.DisabledIds.Add(spec.Id);
                        res.DescriptionOverrides[spec.Id] = $"{spec.Desc} [Currently DISABLED in PowerToys]";
                    }

                    res.ExtraShortcuts.Add(new ShortcutItem
                    {
                        Id = spec.Id,
                        AppId = "layer.powertoys",
                        AppName = "PowerToys",
                        Category = isEnabled ? $"{spec.Key} (Enabled)" : $"{spec.Key} (Disabled)",
                        Title = spec.Title,
                        Description = isEnabled ? spec.Desc : $"{spec.Desc} [Currently DISABLED in PowerToys]",
                        Tokens = tokens,
                        DefaultTokens = new List<string>(tokens),
                        Source = ShortcutSource.PowerToys,
                        Essential = spec.Essential && isEnabled,
                        IsGlobal = true,
                        IsDisabledOnSystem = !isEnabled,
                        Keywords = new() { "powertoys", spec.Key.ToLowerInvariant(), spec.Title.ToLowerInvariant() }
                    });
                }
                catch { }
            }

            // Detect dormant Keyboard Manager remaps
            string kbmPath = Path.Combine(ptRoot, "Keyboard Manager", "default.json");
            if (File.Exists(kbmPath))
            {
                bool kbmEnabled = enabledMap.TryGetValue("Keyboard Manager", out bool ke) && ke;
                using var kdoc = JsonDocument.Parse(File.ReadAllText(kbmPath));
                if (kdoc.RootElement.TryGetProperty("remapKeys", out var rk)
                    && rk.TryGetProperty("inProcess", out var arr)
                    && arr.GetArrayLength() > 0)
                {
                    var pairs = new List<string>();
                    foreach (var el in arr.EnumerateArray())
                    {
                        int orig = int.TryParse(el.GetProperty("originalKeys").GetString(), out int o) ? o : 0;
                        int dest = int.TryParse(el.GetProperty("newRemapKeys").GetString(), out int d) ? d : 0;
                        pairs.Add($"{KeyCodeMap.LabelForVk(orig)}→{KeyCodeMap.LabelForVk(dest)}");
                    }
                    res.AuditEntries.Add(new HotkeyAuditEntry(
                        string.Join(", ", pairs),
                        "PowerToys Keyboard Manager",
                        kbmEnabled ? "ACTIVE REMAP" : "DORMANT (Module OFF)",
                        "Global Driver/Hook",
                        kbmEnabled ? "Active key remap in Keyboard Manager." : "Saved LWin↔LAlt remap exists in default.json; will activate if Keyboard Manager is turned on.",
                        false));
                }
            }
        }
        catch { }
    }

    private static List<string> ParsePowerToysHotkey(JsonElement hk)
    {
        if (hk.ValueKind != JsonValueKind.Object) return new();
        int code = hk.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : 0;
        if (code == 0) return new();

        var tokens = new List<string>();
        if (hk.TryGetProperty("ctrl", out var ct) && ct.ValueKind == JsonValueKind.True) tokens.Add("Ctrl");
        if (hk.TryGetProperty("alt", out var al) && al.ValueKind == JsonValueKind.True) tokens.Add("Alt");
        if (hk.TryGetProperty("shift", out var sh) && sh.ValueKind == JsonValueKind.True) tokens.Add("Shift");
        if (hk.TryGetProperty("win", out var wn) && wn.ValueKind == JsonValueKind.True) tokens.Add("Win");
        tokens.Add(KeyCodeMap.LabelForVk(code));
        return tokens;
    }

    private static void ParseHex(LiveParseResult res)
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "hex", "settings.json");
        if (!File.Exists(path)) return;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            res.SyncedSources.Add("Hex settings.json");

            if (root.TryGetProperty("dictation_hotkey", out var dictHk))
            {
                var toks = ParseHexHotkey(dictHk);
                if (toks.Count > 0) res.TokenOverrides["hex.dictate"] = toks;
            }
            if (root.TryGetProperty("paste_last_hotkey", out var pasteHk))
            {
                var toks = ParseHexHotkey(pasteHk);
                if (toks.Count > 0) res.TokenOverrides["hex.paste_last"] = toks;
            }
            if (root.TryGetProperty("second_dictation_hotkey", out var secHk))
            {
                var toks = ParseHexHotkey(secHk);
                if (toks.Count > 0) res.TokenOverrides["hex.dictate_f19"] = toks;
                bool secEnabled = root.TryGetProperty("labs", out var labs)
                    && labs.TryGetProperty("second_dictation_shortcut", out var se) && se.ValueKind == JsonValueKind.True;
                if (!secEnabled)
                {
                    res.DisabledIds.Add("hex.dictate_f19");
                    res.AuditEntries.Add(new HotkeyAuditEntry("F19", "Hex (2nd Dictation)", "OFF IN LABS", "Global Hook",
                        "Configured in hex/settings.json, but labs.second_dictation_shortcut is false.", false));
                }
            }
            if (root.TryGetProperty("capture", out var cap))
            {
                if (cap.TryGetProperty("hotkey", out var capHk))
                {
                    var toks = ParseHexHotkey(capHk);
                    if (toks.Count > 0) res.TokenOverrides["hex.annotate"] = toks;
                }
                bool capEnabled = cap.TryGetProperty("enabled", out var ce) && ce.ValueKind == JsonValueKind.True;
                if (!capEnabled)
                {
                    res.DisabledIds.Add("hex.annotate");
                    res.AuditEntries.Add(new HotkeyAuditEntry("Alt + Shift + S", "Hex Annotate Capture", "OFF IN HEX", "Global Hook",
                        "Configured in hex/settings.json, but capture.enabled is false.", false));
                }
            }
        }
        catch { }
    }

    private static List<string> ParseHexHotkey(JsonElement hk)
    {
        var outToks = new List<string>();
        if (!hk.TryGetProperty("keys", out var arr) || arr.ValueKind != JsonValueKind.Array) return outToks;
        foreach (var k in arr.EnumerateArray())
        {
            if (k.TryGetProperty("modifier", out var modProp))
            {
                string m = (modProp.GetString() ?? "").ToLowerInvariant();
                string side = k.TryGetProperty("side", out var sp) ? (sp.GetString() ?? "any").ToLowerInvariant() : "any";
                string label = m switch
                {
                    "option" or "alt" => side == "right" ? "Right Alt" : side == "left" ? "Left Alt" : "Alt",
                    "control" or "ctrl" => side == "right" ? "Right Ctrl" : side == "left" ? "Left Ctrl" : "Ctrl",
                    "shift" => "Shift",
                    "command" or "super" or "win" => "Win",
                    _ => m
                };
                outToks.Add(label);
            }
            else if (k.TryGetProperty("label", out var lblProp))
            {
                string lbl = lblProp.GetString() ?? "";
                if (!string.IsNullOrEmpty(lbl)) outToks.Add(KeyCodeMap.NormalizeKeyLabel(lbl));
            }
        }
        return outToks;
    }

    /// <summary>Incremental scan state for the newest Raycast log (only the appended tail is read).</summary>
    private sealed class RaycastLogState
    {
        public string Path = "";
        public long Offset;
        public string Tail = "";
        public bool HasDoubleTap;
        public bool HasLeftWin;
        public string? FirstTotalWithHotkeys;
    }

    private const int RaycastTailOverlap = 64;

    private void ParseRaycast(LiveParseResult res)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string scriptsDir = Path.Combine(home, ".config", "raycast", "scripts");
        string logsDir = Path.Combine(local, "Raycast", "Logs");

        if (Directory.Exists(logsDir))
        {
            var latestLog = Directory.GetFiles(logsDir, "Raycast-Production-*.log")
                .OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (latestLog != null)
            {
                try
                {
                    var st = ScanRaycastLog(latestLog);
                    if (st.HasDoubleTap && st.HasLeftWin)
                    {
                        res.TokenOverrides["ray.open"] = new() { "Double-Tap", "Win" };
                        res.SyncedSources.Add("Raycast Logs");
                    }
                    if (st.FirstTotalWithHotkeys == "0")
                    {
                        res.AuditEntries.Add(new HotkeyAuditEntry("Hyper + Window Mgmt", "Raycast Command Hotkeys", "PARITY GAP (0 bound)", "Global",
                            "Raycast Windows has 0 command hotkeys registered (tip: bind Hyper + Window Management hotkeys for cross-OS parity).", true));
                    }
                }
                catch { }
            }
        }

        // Script commands: re-read only when a *.ps1 is added, removed or changed.
        string scriptsSig;
        try
        {
            var di = new DirectoryInfo(scriptsDir);
            scriptsSig = di.Exists
                ? string.Join("|", di.EnumerateFiles("*.ps1")
                    .Select(f => $"{f.Name}:{f.Length}:{f.LastWriteTimeUtc.Ticks}")
                    .OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                : "-";
        }
        catch { scriptsSig = "-"; }
        Cached(res, "raycast-scripts", Array.Empty<string>(), part => ParseRaycastScripts(part, scriptsDir), extraSig: scriptsSig);
    }

    /// <summary>
    /// Reads only what was appended to the Raycast log since the last scan (the whole file after a rotation or
    /// truncation) and keeps the same facts the full-file scan used to derive.
    /// </summary>
    private RaycastLogState ScanRaycastLog(string path)
    {
        var st = _raycastLog;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (st == null || !string.Equals(st.Path, path, StringComparison.OrdinalIgnoreCase) || fs.Length < st.Offset)
            st = new RaycastLogState { Path = path };
        if (fs.Length > st.Offset)
        {
            fs.Seek(st.Offset, SeekOrigin.Begin);
            using var sr = new StreamReader(fs);
            string appended = sr.ReadToEnd();
            st.Offset = fs.Length;
            string txt = st.Tail + appended;
            if (txt.Contains("DoubleTapHotkey", StringComparison.OrdinalIgnoreCase)) st.HasDoubleTap = true;
            if (txt.Contains("LeftWin", StringComparison.OrdinalIgnoreCase)) st.HasLeftWin = true;
            if (st.FirstTotalWithHotkeys == null)
            {
                var m = Regex.Match(txt, @"totalWithHotkeys:\s*(\d+)");
                // A number that touches the end of what was read may still be growing; take it on the next scan.
                if (m.Success && m.Index + m.Length < txt.Length) st.FirstTotalWithHotkeys = m.Groups[1].Value;
            }
            st.Tail = txt.Length > RaycastTailOverlap ? txt[^RaycastTailOverlap..] : txt;
        }
        _raycastLog = st;
        return st;
    }

    private static void ParseRaycastScripts(LiveParseResult res, string scriptsDir)
    {
        if (Directory.Exists(scriptsDir))
        {
            res.SyncedSources.Add("Raycast Scripts");
            foreach (var fp in Directory.GetFiles(scriptsDir, "*.ps1"))
            {
                try
                {
                    string head = string.Join("\n", File.ReadLines(fp).Take(12));
                    var tm = Regex.Match(head, @"@raycast\.title\s+(.+)");
                    var pm = Regex.Match(head, @"@raycast\.packageName\s+(.+)");
                    string title = tm.Success ? tm.Groups[1].Value.Trim() : Path.GetFileNameWithoutExtension(fp);
                    string pkg = pm.Success ? pm.Groups[1].Value.Trim() : "Script Command";
                    res.ExtraShortcuts.Add(new ShortcutItem
                    {
                        Id = $"ray.script.{Path.GetFileNameWithoutExtension(fp).ToLowerInvariant()}",
                        AppId = "layer.raycast",
                        AppName = "Raycast",
                        Category = $"Script Commands ({pkg})",
                        Title = title,
                        Description = $"Raycast PowerShell Script Command ({Path.GetFileName(fp)}). Open Raycast (Double-Tap Win) and type \"{title}\".",
                        Tokens = new() { "Double-Tap", "Win", "then", title.Split(' ')[0] },
                        Source = ShortcutSource.Raycast,
                        IsGlobal = true,
                        Keywords = new() { "raycast", "script", pkg.ToLowerInvariant(), title.ToLowerInvariant() }
                    });
                }
                catch { }
            }
        }
    }

    private static void ParseWindowsTerminal(LiveParseResult res)
    {
        string pkgs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        if (!Directory.Exists(pkgs)) return;

        foreach (var dir in Directory.GetDirectories(pkgs, "Microsoft.WindowsTerminal*"))
        {
            string cfg = Path.Combine(dir, "LocalState", "settings.json");
            if (!File.Exists(cfg)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(cfg), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                res.SyncedSources.Add("Windows Terminal");
                foreach (var propName in new[] { "keybindings", "actions" })
                {
                    if (!doc.RootElement.TryGetProperty(propName, out var arr) || arr.ValueKind != JsonValueKind.Array) continue;
                    foreach (var entry in arr.EnumerateArray())
                    {
                        string keys = entry.TryGetProperty("keys", out var kp) ? (kp.ValueKind == JsonValueKind.String ? kp.GetString() ?? "" : "") : "";
                        string id = entry.TryGetProperty("id", out var ip) ? ip.GetString() ?? "" : "";
                        string cmd = entry.TryGetProperty("command", out var cp) ? (cp.ValueKind == JsonValueKind.String ? cp.GetString() ?? "" : cp.ToString()) : id;
                        if (string.IsNullOrWhiteSpace(keys) || string.IsNullOrWhiteSpace(cmd)) continue;
                        var toks = KeyCodeMap.ParseStringChordToTokens(keys);
                        if (toks.Count == 0) continue;
                        string cleanTitle = cmd.Replace("Terminal.", "");
                        // The writer finds the entry again by its action id, or (legacy entries without one) by its command.
                        string rebindTarget = !string.IsNullOrEmpty(id) ? "id:" + id
                            : entry.TryGetProperty("command", out var rawCmd) ? "command:" + rawCmd.GetRawText() : "";
                        string title = entry.TryGetProperty("command", out var cmdEl) && cmdEl.ValueKind == JsonValueKind.Object
                            ? DescribeWindowsTerminalCommand(cmdEl)
                            : cleanTitle;
                        res.ExtraShortcuts.Add(new ShortcutItem
                        {
                            Id = $"wt.live.{cleanTitle.ToLowerInvariant()}",
                            AppId = "WindowsTerminal",
                            AppName = "Windows Terminal",
                            Category = "Live User Keybindings",
                            Title = title,
                            RebindTarget = string.IsNullOrEmpty(rebindTarget) ? null : rebindTarget,
                            Description = $"Live custom binding from Windows Terminal settings.json (`{cmd}` = `{keys}`).",
                            Tokens = toks,
                            DefaultTokens = new List<string>(toks),
                            Source = ShortcutSource.LiveConfig,
                            Essential = true,
                            Keywords = new() { "terminal", "wt", cleanTitle.ToLowerInvariant(), keys.ToLowerInvariant() }
                        });
                    }
                }
            }
            catch { }
        }
    }

    /// <summary>"splitPane (split: auto)" for <c>{"action":"splitPane","split":"auto"}</c>.</summary>
    internal static string DescribeWindowsTerminalCommand(JsonElement cmd)
    {
        string action = cmd.TryGetProperty("action", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() ?? "" : "";
        var args = new List<string>();
        foreach (var p in cmd.EnumerateObject())
        {
            if (p.NameEquals("action")) continue;
            string v = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? "" : p.Value.GetRawText();
            args.Add($"{p.Name}: {v}");
        }
        if (action.Length == 0) return cmd.GetRawText();
        return args.Count == 0 ? action : $"{action} ({string.Join(", ", args)})";
    }

    private static void ParseVsCodeAndAntigravity(LiveParseResult res)
    {
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var targets = new (string Path, string AppId, string AppName, string Label)[]
        {
            (Path.Combine(roaming, "Antigravity", "User", "keybindings.json"), "Antigravity", "Antigravity", "Antigravity keybindings.json"),
            (Path.Combine(roaming, "Code", "User", "keybindings.json"), "Code", "VS Code", "VS Code keybindings.json"),
        };

        foreach (var t in targets)
        {
            if (!File.Exists(t.Path)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(t.Path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                if (doc.RootElement.ValueKind != JsonValueKind.Array) continue;
                res.SyncedSources.Add(t.Label);
                var bindings = LiveKeybindingIds.Bindings(doc.RootElement);
                var ids = LiveKeybindingIds.Ids(LiveKeybindingIds.AppSlug(t.AppId), bindings);
                int legacyIdx = 0; // releases before state schema 2 numbered the entries that produced an item
                for (int i = 0; i < bindings.Count; i++)
                {
                    string key = bindings[i].Key;
                    string cmd = bindings[i].Command;
                    var toks = KeyCodeMap.ParseKeySequenceToTokens(key);
                    if (toks.Count == 0) continue;
                    res.LegacyLiveIds[$"ide.live.{t.AppId.ToLowerInvariant()}.{legacyIdx++}"] = ids[i];
                    res.ExtraShortcuts.Add(new ShortcutItem
                    {
                        Id = ids[i],
                        AppId = t.AppId,
                        AppName = t.AppName,
                        Category = "Live User Keybindings",
                        Title = cmd,
                        Description = $"Custom keybinding from {t.Label}.",
                        Tokens = toks,
                        Source = ShortcutSource.LiveConfig,
                        Keywords = new() { cmd.ToLowerInvariant(), key.ToLowerInvariant(), t.AppName.ToLowerInvariant() }
                    });
                }
            }
            catch { }
        }

        string cliKb = Path.Combine(home, ".gemini", "antigravity-cli", "keybindings.json");
        if (File.Exists(cliKb))
        {
            var cliCommandMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["cli.cycle_mode"] = "cli.cycle_mode",
                ["prompt.submit_alternate"] = "cli.submit_alternate",
                ["prompt.cancel"] = "cli.cancel",
                ["view.toggle_trajectory"] = "cli.toggle_trajectory",
                ["view.review_artifact"] = "cli.review_artifact",
                ["subagent.jump_to_waiting"] = "cli.jump_subagent",
                ["subagent.approve_fast"] = "cli.approve_subagent",
                ["swarm.board"] = "cli.swarm_board",
                ["edit.open_editor"] = "cli.open_editor",
                ["edit.paste"] = "cli.paste"
            };
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(cliKb));
                res.SyncedSources.Add("Antigravity CLI keybindings.json");
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.Array && prop.Value.GetArrayLength() > 0)
                    {
                        string chord = prop.Value[0].GetString() ?? "";
                        var toks = KeyCodeMap.ParseKeySequenceToTokens(chord);
                        if (toks.Count > 0 && cliCommandMap.TryGetValue(prop.Name, out var targetId))
                            res.TokenOverrides[targetId] = toks;
                    }
                }
            }
            catch { }
        }
    }

    /// <summary>
    /// Extension id -> display name from the newest version folder of each installed extension. Cached until an
    /// extension folder is added, removed or gains a new version folder (their write times are the signature).
    /// </summary>
    private (string Sig, Dictionary<string, string> Names) ChromeExtensionNames(string extDir)
    {
        string[] dirs;
        try { dirs = Directory.Exists(extDir) ? Directory.GetDirectories(extDir) : Array.Empty<string>(); }
        catch { dirs = Array.Empty<string>(); }
        Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
        string sig = string.Join("|", dirs.Select(d =>
        {
            try { return $"{Path.GetFileName(d)}:{Directory.GetLastWriteTimeUtc(d).Ticks}"; }
            catch { return Path.GetFileName(d); }
        }));
        if (_extensionNames is { } cachedNames && cachedNames.Sig == sig) return cachedNames;

        var extNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in dirs)
        {
            string eid = Path.GetFileName(dir);
            string? man = null;
            try
            {
                man = Directory.GetDirectories(dir)
                    .OrderByDescending(v => Path.GetFileName(v), Comparer<string>.Create(CompareExtensionVersions))
                    .Select(v => Path.Combine(v, "manifest.json"))
                    .FirstOrDefault(File.Exists);
            }
            catch { }
            if (man == null) continue;
            try
            {
                using var mdoc = JsonDocument.Parse(File.ReadAllText(man));
                string name = mdoc.RootElement.TryGetProperty("name", out var np) ? np.GetString() ?? eid : eid;
                if (name.StartsWith("__MSG_", StringComparison.Ordinal) && name.EndsWith("__", StringComparison.Ordinal) && name.Length > 8)
                {
                    string msgKey = name[6..^2];
                    foreach (var loc in new[] { "en", "en_US" })
                    {
                        string locPath = Path.Combine(Path.GetDirectoryName(man)!, "_locales", loc, "messages.json");
                        if (!File.Exists(locPath)) continue;
                        using var ldoc = JsonDocument.Parse(File.ReadAllText(locPath));
                        foreach (var lp in ldoc.RootElement.EnumerateObject())
                        {
                            if (string.Equals(lp.Name, msgKey, StringComparison.OrdinalIgnoreCase) && lp.Value.TryGetProperty("message", out var mp))
                            {
                                name = mp.GetString() ?? name;
                                break;
                            }
                        }
                        break;
                    }
                }
                extNames[eid] = name;
            }
            catch { }
        }
        _extensionNames = (sig, extNames);
        return (sig, extNames);
    }

    /// <summary>Chrome version folders ("1.10.0_0") compared part by part as numbers, so 1.10 is newer than
    /// 1.9. Non-numeric parts compare as text.</summary>
    internal static int CompareExtensionVersions(string? a, string? b)
    {
        var pa = (a ?? "").Split('.', '_');
        var pb = (b ?? "").Split('.', '_');
        for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            string x = i < pa.Length ? pa[i] : "0";
            string y = i < pb.Length ? pb[i] : "0";
            int c = long.TryParse(x, out long nx) && long.TryParse(y, out long ny)
                ? nx.CompareTo(ny)
                : string.CompareOrdinal(x, y);
            if (c != 0) return c;
        }
        return 0;
    }

    private static void ParseChromeExtensions(LiveParseResult res, Dictionary<string, string> extNames)
    {
        string chromeUser = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Google", "Chrome", "User Data", "Default");
        string prefsPath = Path.Combine(chromeUser, "Preferences");
        if (!File.Exists(prefsPath)) return;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(prefsPath));
            if (!doc.RootElement.TryGetProperty("extensions", out var extObj)
                || !extObj.TryGetProperty("commands", out var cmdsObj)) return;

            res.SyncedSources.Add("Chrome Extensions");
            foreach (var prop in cmdsObj.EnumerateObject())
            {
                if (!prop.Name.StartsWith("windows:", StringComparison.OrdinalIgnoreCase)) continue;
                string chordStr = prop.Name["windows:".Length..];
                string eid = prop.Value.TryGetProperty("extension", out var ep) ? ep.GetString() ?? "" : "";
                string cname = prop.Value.TryGetProperty("command_name", out var cp) ? cp.GetString() ?? "" : "";
                bool isGlobal = prop.Value.TryGetProperty("global", out var gp) && gp.ValueKind == JsonValueKind.True;

                // Only surface installed local extensions (skip orphaned synced-from-other-PC IDs except in audit)
                bool installedLocally = extNames.TryGetValue(eid, out var extName);
                string displayExt = installedLocally ? extName! : $"Synced Ext ({eid[..Math.Min(8, eid.Length)]})";
                var toks = KeyCodeMap.ParseStringChordToTokens(chordStr);
                if (toks.Count == 0) continue;

                res.ExtraShortcuts.Add(new ShortcutItem
                {
                    Id = $"chr.ext.{eid[..Math.Min(8, eid.Length)]}.{cname}",
                    AppId = "chrome",
                    AppName = "Google Chrome",
                    Category = "Chrome Extensions (Live)",
                    Title = $"{displayExt}: {cname.Replace("_execute_action", "Open Popup")}",
                    Description = installedLocally
                        ? $"Live Chrome extension shortcut for {displayExt} ({cname})."
                        : "Chrome synced command binding (extension not currently installed locally).",
                    Tokens = toks,
                    Source = ShortcutSource.LiveConfig,
                    IsGlobal = isGlobal,
                    IsDisabledOnSystem = !installedLocally,
                    Keywords = new() { "chrome", "extension", displayExt.ToLowerInvariant(), cname.ToLowerInvariant() }
                });
            }

            // Claude extension Ctrl+E check
            if (extNames.ContainsKey("fcoeoabgfenejglbffodgkkbkcdhcgfn"))
            {
                res.AuditEntries.Add(new HotkeyAuditEntry("Ctrl + E", "Claude Chrome Extension vs Chrome Omnibox", "APP SHADOW", "Google Chrome",
                    "Claude extension default Ctrl+E (Toggle Side Panel) shadows Chrome's built-in Ctrl+E (Search in Address Bar).", true));
            }
        }
        catch { }
    }

    private void ParseStartMenuHotkeys(LiveParseResult res)
    {
        var roots = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Start Menu\Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows\Start Menu\Programs"),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        };

        var enumOpts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        int found = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in roots)
        {
            if (!Directory.Exists(r)) continue;
            List<FileInfo> lnks;
            try { lnks = new DirectoryInfo(r).EnumerateFiles("*.lnk", enumOpts).ToList(); }
            catch { continue; }

            foreach (var fi in lnks)
            {
                string lnk = fi.FullName;
                seen.Add(lnk);
                // Only open shortcuts whose size or write time changed since the last scan.
                long ticks, len;
                try { ticks = fi.LastWriteTimeUtc.Ticks; len = fi.Length; }
                catch { continue; }
                List<string> tokens;
                if (_lnkCache.TryGetValue(lnk, out var hit) && hit.Ticks == ticks && hit.Length == len)
                {
                    tokens = hit.Tokens;
                }
                else
                {
                    tokens = ReadLnkHotkey(lnk);
                    _lnkCache[lnk] = (ticks, len, tokens);
                }
                if (tokens.Count == 0) continue;
                tokens = new List<string>(tokens);
                found++;
                string name = Path.GetFileNameWithoutExtension(lnk);
                bool isDisplayOff = name.Contains("Turn Off Display", StringComparison.OrdinalIgnoreCase);
                string id = isDisplayOff ? "sys.display_off" : $"lnk.{name.ToLowerInvariant().Replace(" ", "_")}";
                if (isDisplayOff)
                {
                    res.TokenOverrides[id] = tokens;
                }
                else
                {
                    res.ExtraShortcuts.Add(new ShortcutItem
                    {
                        Id = id,
                        AppId = "layer.windows",
                        AppName = "Windows 11",
                        Category = "Start Menu .lnk Hotkeys (Live)",
                        Title = $"Launch {name}",
                        Description = $"Global Windows shortcut defined in {Path.GetFileName(lnk)}.",
                        Tokens = tokens,
                        Source = ShortcutSource.LiveConfig,
                        IsGlobal = true,
                        Keywords = new() { "lnk", "shortcut", name.ToLowerInvariant() }
                    });
                }
            }
        }
        foreach (var stale in _lnkCache.Keys.Where(k => !seen.Contains(k)).ToList()) _lnkCache.Remove(stale);
        if (found > 0) res.SyncedSources.Add($"Start Menu .lnk ({found})");
    }

    /// <summary>
    /// Reads the HotKey uint16 field directly from the Shell Link (.lnk) binary header (offset 0x40),
    /// requiring zero COM interop or WScript dependencies.
    /// </summary>
    public static List<string> ReadLnkHotkey(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            if (fs.Length < 0x44) return new();
            var hdr = new byte[0x44];
            if (fs.Read(hdr, 0, hdr.Length) < 0x44) return new();
            if (hdr[0] != 0x4C || hdr[1] != 0x00 || hdr[2] != 0x00 || hdr[3] != 0x00) return new();
            byte vk = hdr[0x40];
            byte mods = hdr[0x41];
            if (vk == 0) return new();
            var tokens = new List<string>();
            if ((mods & 0x02) != 0) tokens.Add("Ctrl");
            if ((mods & 0x04) != 0) tokens.Add("Alt");
            if ((mods & 0x01) != 0) tokens.Add("Shift");
            tokens.Add(KeyCodeMap.LabelForVk(vk));
            return tokens;
        }
        catch { return new(); }
    }

    private static void ParseWindowsRegistry(LiveParseResult res)
    {
        try
        {
            res.SyncedSources.Add("Windows Registry");
            using var sticky = Registry.CurrentUser.OpenSubKey(@"Control Panel\Accessibility\StickyKeys");
            string flagsStr = sticky?.GetValue("Flags")?.ToString() ?? "0";
            if (int.TryParse(flagsStr, out int flags) && (flags & 0x04) != 0)
            {
                res.AuditEntries.Add(new HotkeyAuditEntry("Shift × 5", "Windows StickyKeys Hotkey", "ACTIVE TRAP", "Windows OS",
                    $"StickyKeys Flags={flags} has HotKeyActive enabled (5× Shift triggers popup).", true));
            }
            using var gdv = Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore");
            int gdvr = Convert.ToInt32(gdv?.GetValue("GameDVR_Enabled") ?? 1);
            if (gdvr == 0)
            {
                res.AuditEntries.Add(new HotkeyAuditEntry("Win + G", "Xbox Game Bar", "CLAIMED (GameDVR=0)", "Windows OS",
                    "GameDVR_Enabled=0 in registry, yet Win+G remains registered globally by Game Bar.", false));
            }
        }
        catch { }
    }

    private static void RunWin32HotkeyOccupancyAudit(LiveParseResult res)
    {
        const uint MOD_ALT = 0x0001, MOD_CONTROL = 0x0002, MOD_SHIFT = 0x0004, MOD_WIN = 0x0008, MOD_NOREPEAT = 0x4000;
        var probes = new (string Label, string Owner, uint Mods, uint Vk)[]
        {
            ("Ctrl + Alt + B", "BeamWin (Sonos Beam Flyout)", MOD_CONTROL | MOD_ALT, 0x42),
            ("Ctrl + Alt + D", "DeskLuxWin (3-Display Nits Flyout)", MOD_CONTROL | MOD_ALT, 0x44),
            ("Ctrl + Alt + -", "DeskLuxWin (Step Displays Dimmer)", MOD_CONTROL | MOD_ALT, 0xBD),
            ("Ctrl + Alt + =", "DeskLuxWin (Step Displays Brighter)", MOD_CONTROL | MOD_ALT, 0xBB),
            ("Ctrl + Alt + P", "PixelWin (Android / Pixel Flyout)", MOD_CONTROL | MOD_ALT, 0x50),
            ("Ctrl + Alt + W", "WarpKMWin (Dual-Host KVM Flyout)", MOD_CONTROL | MOD_ALT, 0x57),
            ("Ctrl + Alt + 0", "Turn Off Display (.lnk)", MOD_CONTROL | MOD_ALT, 0x30),
            ("Alt + H", "SpaceWin (Focus Tile Left)", MOD_ALT, 0x48),
            ("Alt + Shift + Space", "SpaceWin (Toggle Float Window)", MOD_ALT | MOD_SHIFT, 0x20),
            ("Alt + Ctrl + Space", "SpaceWin (Float & Remember App)", MOD_ALT | MOD_CONTROL, 0x20),
            ("Alt + /", "SpaceWin (Flip Split Axis)", MOD_ALT, 0xBF),
            ("Alt + Shift + M", "SpaceWin (Dwindle ↔ Columns)", MOD_ALT | MOD_SHIFT, 0x4D),
            ("Ctrl + Shift + Space", "1Password Quick Access", MOD_CONTROL | MOD_SHIFT, 0x20),
            ("Win + Shift + `", "PowerToys FancyZones Editor", MOD_WIN | MOD_SHIFT, 0xC0),
            ("Win + PgUp", "PowerToys FancyZones Prev Tab", MOD_WIN, 0x21),
            ("Win + PgDn", "PowerToys FancyZones Next Tab", MOD_WIN, 0x22),
            ("Win + Shift + S", "Windows Snipping Tool", MOD_WIN | MOD_SHIFT, 0x53),
            ("Win + V", "Windows Clipboard History", MOD_WIN, 0x56),
            ("Win + Space", "Windows Input Language Switch", MOD_WIN, 0x20),
            ("Win + C", "Windows Copilot", MOD_WIN, 0x43),
            ("Ctrl + Alt + Shift + Win + Space", "Hyper + Space (System/Launcher)", MOD_CONTROL | MOD_ALT | MOD_SHIFT | MOD_WIN, 0x20),
            ("Ctrl + Alt + Win + /", "KeySightWin Context HUD", MOD_CONTROL | MOD_ALT | MOD_WIN, 0xBF),
            ("Ctrl + Alt + Win + L", "KeySightWin Live Trainer", MOD_CONTROL | MOD_ALT | MOD_WIN, 0x4C),
            ("Ctrl + Alt + Win + X", "KeySightWin Spatial X-Ray", MOD_CONTROL | MOD_ALT | MOD_WIN, 0x58),
            ("Ctrl + Alt + Win + H", "KeySightWin Practice Strip", MOD_CONTROL | MOD_ALT | MOD_WIN, 0x48),
            ("Ctrl + Alt + Win + G", "KeySightWin Keychron Studio", MOD_CONTROL | MOD_ALT | MOD_WIN, 0x47),
        };

        foreach (var p in probes)
        {
            bool free = RegisterHotKey(IntPtr.Zero, 0x7799, p.Mods | MOD_NOREPEAT, p.Vk);
            if (free) UnregisterHotKey(IntPtr.Zero, 0x7799);
            bool isKeySight = p.Owner.StartsWith("KeySightWin", StringComparison.Ordinal);
            bool? own = isKeySight && OwnHotkeyRegistrations.TryGet(p.Label, out bool ok) ? ok : null;
            var (status, notes, conflict) = DescribeOccupancy(isKeySight, free, own);
            res.AuditEntries.Add(new HotkeyAuditEntry(p.Label, p.Owner, status, "Global Win32", notes, conflict));
        }
    }

    /// <summary>
    /// Status for one occupancy probe. For KeySight's own chords the label comes from the tray's actual
    /// RegisterHotKey result (<paramref name="ownRegistered"/>, null when this process has no tray), never
    /// from the probe table alone, so a chord another app holds is reported as a conflict.
    /// </summary>
    internal static (string Status, string Notes, bool IsConflict) DescribeOccupancy(bool isKeySight, bool free, bool? ownRegistered)
    {
        if (!isKeySight || ownRegistered == null)
        {
            if (free) return ("FREE", "Available via RegisterHotKey.", false);
            return ("CLAIMED (Active)", isKeySight
                ? "Claimed in this Windows session; KeySightWin's own registration result is unknown in this process."
                : "Actively claimed in Windows session (ERROR_HOTKEY_ALREADY_REGISTERED).", false);
        }
        if (ownRegistered.Value)
        {
            return free
                ? ("FREE (KeySightWin released it)", "KeySightWin registered this chord but no longer holds it.", true)
                : ("REGISTERED (KeySightWin)", "Held by KeySightWin's tray hotkey.", false);
        }
        return free
            ? ("FREE (KeySightWin registration failed)", "KeySightWin could not register this chord at startup; it is free now, so restart KeySight to claim it.", true)
            : ("CONFLICT (claimed by another app)", "KeySightWin's RegisterHotKey failed: another app owns this chord, so KeySight's hotkey never fires.", true);
    }

    private static void DetectLogicalConflicts(LiveParseResult res)
    {
        res.AuditEntries.AddRange(DetectLogicalConflicts(res.ExtraShortcuts));
    }

    /// <summary>
    /// Detects cross-layer chord collisions across ALL active global shortcuts (curated + live + overrides + Keychron).
    /// </summary>
    public static List<HotkeyAuditEntry> DetectLogicalConflicts(IEnumerable<ShortcutItem> items)
    {
        var entries = new List<HotkeyAuditEntry>();
        var byChord = new Dictionary<string, List<ShortcutItem>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items.Where(x => x.IsGlobal && !x.IsDisabledOnSystem))
        {
            var chords = item.PlayableChords;
            if (chords.Count > 2) continue; // Skip wide digit-range shortcuts (e.g. Win 1–9)
            foreach (var chord in chords)
            {
                if (chord.Modifiers == KeyModifiers.None) continue;
                if (!byChord.TryGetValue(chord.NormalizedKey, out var list))
                {
                    list = new List<ShortcutItem>();
                    byChord[chord.NormalizedKey] = list;
                }
                if (list.All(existing => !string.Equals(existing.Id, item.Id, StringComparison.OrdinalIgnoreCase)))
                    list.Add(item);
            }
        }
        foreach (var kv in byChord.Where(x => x.Value.Count > 1))
        {
            var distinctLayers = kv.Value.Select(i => i.AppId).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var names = string.Join(" vs ", kv.Value.Select(i => $"{i.AppName}: {i.Title}"));
            entries.Add(new HotkeyAuditEntry(kv.Value[0].KeyString, names, distinctLayers > 1 ? "CONFLICT" : "DUPLICATE", "Global",
                $"Multiple active global shortcuts claim the exact same chord ({kv.Value[0].KeyString}).", true));
        }
        return entries;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
