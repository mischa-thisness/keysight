using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using KeySightWin.Models;

namespace KeySightWin.Engine;

public enum RebindBackendKind
{
    SpaceWinToml,
    HexSettingsJson,
    WindowsTerminalJson,
    PowerToysModuleJson,
    AntigravityCliJson,
    VsCodeKeybindingsJson,
    StartMenuLnk,
    OverlayOnly
}

public sealed record RebindBackendInfo(
    RebindBackendKind Kind,
    string TargetKey,
    string SummaryLabel,
    bool IsRealSystemWrite);

/// <summary>
/// Folders the rebind writers resolve their target files under. The app uses the real user folders;
/// tests pass temporary folders so no real config file is ever touched.
/// </summary>
public sealed record RebindRoots(string UserProfile, string RoamingAppData, string LocalAppData)
{
    public static RebindRoots FromEnvironment() => new(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
}

/// <summary>
/// Two-Way Real Shortcut Rebinding Engine for Windows 11 (exact parity with ShortcutRebindEngine.swift).
/// Writes atomic backed-up edits to Hex, Windows Terminal, PowerToys, Antigravity CLI, VS Code,
/// and Start Menu .lnk hotkeys!
/// </summary>
public sealed class ShortcutRebindEngine
{
    private readonly RebindRoots _roots;

    /// <param name="roots">Where the target config files live; defaults to the current user's folders.</param>
    public ShortcutRebindEngine(RebindRoots? roots = null)
    {
        _roots = roots ?? RebindRoots.FromEnvironment();
    }

    private static readonly Dictionary<string, (string Cmd, string DefaultChord)> SpaceWinRebindMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["sw.focus_left"] = ("focus left", "alt+h"),
        ["sw.focus_down"] = ("focus down", "alt+j"),
        ["sw.focus_up"] = ("focus up", "alt+k"),
        ["sw.focus_right"] = ("focus right", "alt+l"),
        ["sw.move_left"] = ("move left", "alt+shift+h"),
        ["sw.move_down"] = ("move down", "alt+shift+j"),
        ["sw.move_up"] = ("move up", "alt+shift+k"),
        ["sw.move_right"] = ("move right", "alt+shift+l"),
        ["sw.float"] = ("float", "alt+shift+space"),
        ["sw.float_remember"] = ("float-remember", "alt+ctrl+space"),
        ["sw.fullscreen"] = ("fullscreen", "alt+shift+f"),
        ["sw.flip_axis"] = ("flip-axis", "alt+/"),
        ["sw.resize_shrink"] = ("resize shrink", "alt+-"),
        ["sw.resize_grow"] = ("resize grow", "alt+="),
        ["sw.balance"] = ("balance", "alt+shift+b"),
        ["sw.retile"] = ("retile", "alt+shift+r"),
        ["sw.toggle_pause"] = ("toggle-pause", "alt+shift+p"),
        ["sw.layout_toggle"] = ("layout toggle", "alt+shift+m"),
    };

    private static readonly Dictionary<string, string> CliIdToCommandMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cli.cycle_mode"] = "cli.cycle_mode",
        ["cli.submit_alternate"] = "prompt.submit_alternate",
        ["cli.cancel"] = "prompt.cancel",
        ["cli.toggle_trajectory"] = "view.toggle_trajectory",
        ["cli.review_artifact"] = "view.review_artifact",
        ["cli.jump_subagent"] = "subagent.jump_to_waiting",
        ["cli.approve_subagent"] = "subagent.approve_fast",
        ["cli.swarm_board"] = "swarm.board",
        ["cli.open_editor"] = "edit.open_editor",
        ["cli.paste"] = "edit.paste"
    };

    public RebindBackendInfo GetBackend(ShortcutItem item)
    {
        if (SpaceWinRebindMap.TryGetValue(item.Id, out var sw))
            return new(RebindBackendKind.SpaceWinToml, $"{sw.Cmd}|{sw.DefaultChord}", $"Writes real SpaceWin [hotkeys.bindings] entry ({sw.Cmd}) in ~/.config/spacewin/config.toml", true);

        var hexMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["hex.paste_last"] = "paste_last_hotkey",
            ["hex.annotate"] = "capture.hotkey",
            ["hex.dictate_f19"] = "second_dictation_hotkey"
        };
        if (hexMap.TryGetValue(item.Id, out var hexKey))
            return new(RebindBackendKind.HexSettingsJson, hexKey, $"Writes real Hex hotkey ({hexKey}) into %APPDATA%\\hex\\settings.json", true);

        if (item.AppId == "WindowsTerminal" && item.Id.StartsWith("wt.live.", StringComparison.OrdinalIgnoreCase))
            return new(RebindBackendKind.WindowsTerminalJson, item.Title, $"Updates real Windows Terminal keybinding for {item.Title} in settings.json", true);

        var ptMap = new Dictionary<string, (string Dir, string Prop)>(StringComparer.OrdinalIgnoreCase)
        {
            ["pt.fancyzones_editor"] = ("FancyZones", "fancyzones_editor_hotkey"),
            ["pt.peek"] = ("Peek", "ActivationShortcut"),
            ["pt.lightswitch"] = ("LightSwitch", "toggle-theme-hotkey"),
            ["pt.always_on_top"] = ("AlwaysOnTop", "hotkey"),
            ["pt.color_picker"] = ("ColorPicker", "ActivationShortcut"),
            ["pt.text_extractor"] = ("TextExtractor", "ActivationShortcut")
        };
        if (ptMap.TryGetValue(item.Id, out var pt))
            return new(RebindBackendKind.PowerToysModuleJson, $"{pt.Dir}|{pt.Prop}", $"Writes real PowerToys {pt.Dir} hotkey in settings.json", true);

        if (CliIdToCommandMap.TryGetValue(item.Id, out var cliCmd))
            return new(RebindBackendKind.AntigravityCliJson, cliCmd, $"Writes real Antigravity CLI override ({cliCmd}) in ~/.gemini/antigravity-cli/keybindings.json", true);

        if (item.AppId is "Antigravity" or "Code" && item.Id.StartsWith("ide.live.", StringComparison.OrdinalIgnoreCase))
            return new(RebindBackendKind.VsCodeKeybindingsJson, $"{item.AppId}|{item.Title}", $"Updates real {item.Title} in {item.AppName} keybindings.json", true);

        if (item.Id == "sys.display_off")
            return new(RebindBackendKind.StartMenuLnk, "Turn Off Display.lnk", "Updates real Windows .lnk hotkey in Start Menu\\Programs\\Turn Off Display.lnk", true);

        if (item.AppId == "layer.raycast")
            return new(RebindBackendKind.OverlayOnly, "", "Updates KeySight display; edit live inside Raycast Settings (Double-Tap Win → Settings → Extensions).", false);

        return new(RebindBackendKind.OverlayOnly, "", "Updates KeySightWin overlay override (or click 'Bind to Q12 HE' to flash hardware key!).", false);
    }

    public (bool Ok, string Message) ApplyRealRebind(ShortcutItem item, List<string> newTokens)
    {
        var chord = KeyCodeMap.ParseChords(newTokens).FirstOrDefault();
        var backend = GetBackend(item);
        if (!backend.IsRealSystemWrite) return (true, "Saved in KeySightWin overlay.");
        if (chord == null || !chord.VirtualKey.HasValue)
            return (false, "Chord must contain a valid single key (e.g. Ctrl + Alt + K).");

        return backend.Kind switch
        {
            RebindBackendKind.SpaceWinToml => WriteSpaceWinToml(_roots, backend.TargetKey, chord),
            RebindBackendKind.HexSettingsJson => WriteHexSetting(_roots, backend.TargetKey, chord),
            RebindBackendKind.WindowsTerminalJson => WriteWindowsTerminal(_roots, backend.TargetKey, chord),
            RebindBackendKind.PowerToysModuleJson => WritePowerToys(_roots, backend.TargetKey, chord),
            RebindBackendKind.AntigravityCliJson => WriteAntigravityCli(_roots, backend.TargetKey, chord),
            RebindBackendKind.VsCodeKeybindingsJson => WriteVsCode(_roots, backend.TargetKey, chord),
            RebindBackendKind.StartMenuLnk => WriteStartMenuLnk(_roots, backend.TargetKey, chord),
            _ => (true, "Saved in KeySightWin overlay.")
        };
    }

    public (bool Ok, string Message) ResetRealRebind(ShortcutItem item)
    {
        var backend = GetBackend(item);
        return backend.Kind switch
        {
            RebindBackendKind.SpaceWinToml => RemoveSpaceWinToml(_roots, backend.TargetKey),
            RebindBackendKind.AntigravityCliJson => RemoveAntigravityCli(_roots, backend.TargetKey),
            RebindBackendKind.VsCodeKeybindingsJson => RemoveVsCode(_roots, backend.TargetKey),
            _ => (true, "Reset KeySightWin override.")
        };
    }

    private static (bool, string) WriteSpaceWinToml(RebindRoots roots, string target, KeyChord chord)
    {
        var parts = target.Split('|');
        string cmd = parts[0];
        string defChord = parts.Length > 1 ? parts[1] : "";
        string path = Path.Combine(roots.UserProfile, ".config", "spacewin", "config.toml");
        if (!File.Exists(path)) return (false, $"SpaceWin config not found: {path}");
        try
        {
            string orig = File.ReadAllText(path);
            SafeFile.WriteAllText(path + ".keysight.bak", orig);

            string newChord = FormatPlusChord(chord);
            var lines = orig.Replace("\r\n", "\n").Split('\n').ToList();
            int secIdx = lines.FindIndex(l => l.Trim().Equals("[hotkeys.bindings]", StringComparison.OrdinalIgnoreCase));
            if (secIdx < 0)
            {
                lines.Add("");
                lines.Add("[hotkeys.bindings]");
                secIdx = lines.Count - 1;
            }
            int secEnd = lines.Count;
            for (int i = secIdx + 1; i < lines.Count; i++)
            {
                string t = lines[i].Trim();
                if (t.StartsWith("[", StringComparison.Ordinal) && t.EndsWith("]", StringComparison.Ordinal))
                {
                    secEnd = i;
                    break;
                }
            }

            // Remove any prior active binding lines for the same command or default chord
            for (int i = secEnd - 1; i > secIdx; i--)
            {
                string t = lines[i].Trim();
                if (t.StartsWith("#", StringComparison.Ordinal) || !t.Contains('=')) continue;
                int eq = t.IndexOf('=');
                string lk = t[..eq].Trim().Trim('"');
                string lv = t[(eq + 1)..].Trim().Trim('"');
                if (lv.Equals(cmd, StringComparison.OrdinalIgnoreCase)
                    || lk.Equals(newChord, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(defChord) && lk.Equals(defChord, StringComparison.OrdinalIgnoreCase)))
                {
                    lines.RemoveAt(i);
                    secEnd--;
                }
            }

            if (!string.IsNullOrEmpty(defChord) && !defChord.Equals(newChord, StringComparison.OrdinalIgnoreCase))
            {
                lines.Insert(secEnd, $"\"{defChord}\" = \"none\"");
                secEnd++;
            }
            lines.Insert(secEnd, $"\"{newChord}\" = \"{cmd}\"");

            SafeFile.WriteAllText(path, string.Join(Environment.NewLine, lines));
            return (true, $"Updated SpaceWin {cmd} → {newChord} in config.toml (backup saved; SpaceWin hot-reloads automatically).");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    private static (bool, string) RemoveSpaceWinToml(RebindRoots roots, string target)
    {
        var parts = target.Split('|');
        string cmd = parts[0];
        string defChord = parts.Length > 1 ? parts[1] : "";
        string path = Path.Combine(roots.UserProfile, ".config", "spacewin", "config.toml");
        if (!File.Exists(path)) return (true, "No SpaceWin config override to remove.");
        try
        {
            var lines = File.ReadAllText(path).Replace("\r\n", "\n").Split('\n').ToList();
            int secIdx = lines.FindIndex(l => l.Trim().Equals("[hotkeys.bindings]", StringComparison.OrdinalIgnoreCase));
            if (secIdx < 0) return (true, "No SpaceWin [hotkeys.bindings] override to remove.");
            int secEnd = lines.Count;
            for (int i = secIdx + 1; i < lines.Count; i++)
            {
                string t = lines[i].Trim();
                if (t.StartsWith("[", StringComparison.Ordinal) && t.EndsWith("]", StringComparison.Ordinal)) { secEnd = i; break; }
            }
            for (int i = secEnd - 1; i > secIdx; i--)
            {
                string t = lines[i].Trim();
                if (t.StartsWith("#", StringComparison.Ordinal) || !t.Contains('=')) continue;
                int eq = t.IndexOf('=');
                string lk = t[..eq].Trim().Trim('"');
                string lv = t[(eq + 1)..].Trim().Trim('"');
                if (lv.Equals(cmd, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(defChord) && lk.Equals(defChord, StringComparison.OrdinalIgnoreCase) && lv.Equals("none", StringComparison.OrdinalIgnoreCase)))
                {
                    lines.RemoveAt(i);
                }
            }
            SafeFile.WriteAllText(path, string.Join(Environment.NewLine, lines));
            return (true, $"Restored default SpaceWin binding for {cmd}.");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    private static (bool, string) WriteHexSetting(RebindRoots roots, string jsonKey, KeyChord chord)
    {
        string path = Path.Combine(roots.RoamingAppData, "hex", "settings.json");
        if (!File.Exists(path)) return (false, $"File not found: {path}");
        try
        {
            string orig = File.ReadAllText(path);
            SafeFile.WriteAllText(path + ".keysight.bak", orig);
            var root = JsonNode.Parse(orig)!.AsObject();

            var keys = new JsonArray();
            if (chord.Modifiers.HasFlag(KeyModifiers.Control)) keys.Add(new JsonObject { ["modifier"] = "control", ["side"] = "any" });
            if (chord.Modifiers.HasFlag(KeyModifiers.Alt)) keys.Add(new JsonObject { ["modifier"] = "option", ["side"] = "any" });
            if (chord.Modifiers.HasFlag(KeyModifiers.Shift)) keys.Add(new JsonObject { ["modifier"] = "shift", ["side"] = "any" });
            if (chord.Modifiers.HasFlag(KeyModifiers.Win)) keys.Add(new JsonObject { ["modifier"] = "command", ["side"] = "any" });
            keys.Add(new JsonObject { ["code"] = chord.VirtualKey!.Value, ["label"] = chord.Key });

            var obj = new JsonObject { ["keys"] = keys };
            if (jsonKey == "capture.hotkey")
            {
                var cap = root["capture"]?.AsObject() ?? new JsonObject();
                cap["hotkey"] = obj;
                root["capture"] = cap;
            }
            else root[jsonKey] = obj;

            SafeFile.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return (true, $"Updated Hex {jsonKey} → {chord.DisplayString} (backup saved).");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    private static (bool, string) WriteWindowsTerminal(RebindRoots roots, string actionId, KeyChord chord)
    {
        string pkgs = Path.Combine(roots.LocalAppData, "Packages");
        var cfg = Directory.Exists(pkgs)
            ? Directory.GetDirectories(pkgs, "Microsoft.WindowsTerminal*").Select(d => Path.Combine(d, "LocalState", "settings.json")).FirstOrDefault(File.Exists)
            : null;
        if (cfg == null) return (false, "Windows Terminal settings.json not found.");
        try
        {
            string orig = File.ReadAllText(cfg);
            SafeFile.WriteAllText(cfg + ".keysight.bak", orig);
            var root = JsonNode.Parse(orig, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsObject();
            string wtChord = FormatPlusChord(chord);
            string fullId = actionId.StartsWith("Terminal.", StringComparison.Ordinal) ? actionId : $"Terminal.{actionId}";
            bool updated = false;

            foreach (var arrName in new[] { "keybindings", "actions" })
            {
                if (root[arrName] is not JsonArray arr) continue;
                foreach (var n in arr)
                {
                    if (n is not JsonObject jo) continue;
                    string? idVal = jo["id"]?.GetValue<string>();
                    string? cmdVal = jo["command"] is JsonValue cv && cv.TryGetValue<string>(out var cs) ? cs : null;
                    if (string.Equals(idVal, fullId, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(idVal, actionId, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(cmdVal, actionId, StringComparison.OrdinalIgnoreCase))
                    {
                        jo["keys"] = wtChord;
                        updated = true;
                    }
                }
            }
            if (!updated)
            {
                var kb = root["keybindings"]?.AsArray() ?? new JsonArray();
                kb.Add(new JsonObject { ["id"] = fullId, ["keys"] = wtChord });
                root["keybindings"] = kb;
            }
            SafeFile.WriteAllText(cfg, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return (true, $"Updated Windows Terminal {fullId} → {wtChord}.");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    private static (bool, string) WritePowerToys(RebindRoots roots, string target, KeyChord chord)
    {
        var parts = target.Split('|');
        string path = Path.Combine(roots.LocalAppData,
            "Microsoft", "PowerToys", parts[0], "settings.json");
        if (!File.Exists(path)) return (false, $"PowerToys config not found: {path}");
        try
        {
            string orig = File.ReadAllText(path);
            SafeFile.WriteAllText(path + ".keysight.bak", orig);
            var root = JsonNode.Parse(orig)!.AsObject();
            var props = root["properties"]!.AsObject();
            var hkNode = new JsonObject
            {
                ["win"] = chord.Modifiers.HasFlag(KeyModifiers.Win),
                ["ctrl"] = chord.Modifiers.HasFlag(KeyModifiers.Control),
                ["alt"] = chord.Modifiers.HasFlag(KeyModifiers.Alt),
                ["shift"] = chord.Modifiers.HasFlag(KeyModifiers.Shift),
                ["code"] = chord.VirtualKey!.Value,
                ["key"] = ""
            };
            if (props[parts[1]] is JsonObject existing && existing.ContainsKey("value"))
                existing["value"] = hkNode;
            else
                props[parts[1]] = hkNode;

            SafeFile.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return (true, $"Updated PowerToys {parts[0]} ({parts[1]}) → {chord.DisplayString}.");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    private static (bool, string) WriteAntigravityCli(RebindRoots roots, string command, KeyChord chord)
    {
        string path = Path.Combine(roots.UserProfile, ".gemini", "antigravity-cli", "keybindings.json");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var root = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))!.AsObject() : new JsonObject();
            root[command] = new JsonArray(FormatPlusChord(chord));
            SafeFile.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return (true, $"Saved {command} → {FormatPlusChord(chord)} in antigravity-cli/keybindings.json.");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    private static (bool, string) RemoveAntigravityCli(RebindRoots roots, string command)
    {
        string path = Path.Combine(roots.UserProfile, ".gemini", "antigravity-cli", "keybindings.json");
        if (!File.Exists(path)) return (true, "No CLI override to remove.");
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            root.Remove(command);
            SafeFile.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return (true, $"Reset Antigravity CLI binding for {command}.");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    private static (bool, string) WriteVsCode(RebindRoots roots, string target, KeyChord chord)
    {
        var parts = target.Split('|');
        string folder = parts[0] == "Code" ? "Code" : "Antigravity";
        string command = parts[1];
        string path = Path.Combine(roots.RoamingAppData, folder, "User", "keybindings.json");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            JsonArray arr;
            if (File.Exists(path))
            {
                string orig = File.ReadAllText(path);
                SafeFile.WriteAllText(path + ".keysight.bak", orig);
                arr = JsonNode.Parse(orig, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsArray();
            }
            else
            {
                arr = new JsonArray();
            }
            string formatted = FormatPlusChord(chord);
            bool updated = false;
            foreach (var n in arr)
            {
                if (n is JsonObject jo && string.Equals(jo["command"]?.GetValue<string>(), command, StringComparison.OrdinalIgnoreCase))
                {
                    jo["key"] = formatted;
                    updated = true;
                    break;
                }
            }
            if (!updated)
                arr.Add(new JsonObject { ["key"] = formatted, ["command"] = command });
            SafeFile.WriteAllText(path, arr.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return (true, $"Updated {command} → {formatted} in {folder} keybindings.json (backup saved).");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    private static (bool, string) RemoveVsCode(RebindRoots roots, string target)
    {
        var parts = target.Split('|');
        string folder = parts[0] == "Code" ? "Code" : "Antigravity";
        string command = parts[1];
        string path = Path.Combine(roots.RoamingAppData, folder, "User", "keybindings.json");
        if (!File.Exists(path)) return (true, $"No {folder} override to remove.");
        try
        {
            var arr = JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!.AsArray();
            for (int i = arr.Count - 1; i >= 0; i--)
            {
                if (arr[i] is JsonObject jo && string.Equals(jo["command"]?.GetValue<string>(), command, StringComparison.OrdinalIgnoreCase))
                    arr.RemoveAt(i);
            }
            SafeFile.WriteAllText(path, arr.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return (true, $"Removed {command} from {folder} keybindings.json.");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    private static (bool, string) WriteStartMenuLnk(RebindRoots roots, string lnkName, KeyChord chord)
    {
        string path = Path.Combine(roots.RoamingAppData,
            @"Microsoft\Windows\Start Menu\Programs", lnkName);
        if (!File.Exists(path)) return (false, $"Shortcut not found: {path}");
        try
        {
            byte[] data = File.ReadAllBytes(path);
            if (data.Length < 0x44 || data[0] != 0x4C || data[1] != 0x00 || data[2] != 0x00 || data[3] != 0x00)
                return (false, $"{lnkName} does not have a valid Windows Shell Link (.lnk) header.");
            SafeFile.WriteAllBytes(path + ".keysight.bak", data);
            byte mods = 0;
            if (chord.Modifiers.HasFlag(KeyModifiers.Shift)) mods |= 0x01;
            if (chord.Modifiers.HasFlag(KeyModifiers.Control)) mods |= 0x02;
            if (chord.Modifiers.HasFlag(KeyModifiers.Alt)) mods |= 0x04;
            data[0x40] = (byte)(chord.VirtualKey!.Value & 0xFF);
            data[0x41] = mods;
            SafeFile.WriteAllBytes(path, data);
            return (true, $"Updated {lnkName} hotkey → {chord.DisplayString} (Explorer reloads automatically).");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    public static string FormatPlusChord(KeyChord chord)
    {
        var p = new List<string>();
        if (chord.Modifiers.HasFlag(KeyModifiers.Control)) p.Add("ctrl");
        if (chord.Modifiers.HasFlag(KeyModifiers.Alt)) p.Add("alt");
        if (chord.Modifiers.HasFlag(KeyModifiers.Shift)) p.Add("shift");
        if (chord.Modifiers.HasFlag(KeyModifiers.Win)) p.Add("win");
        p.Add(chord.Key.ToLowerInvariant());
        return string.Join("+", p);
    }

    public void OpenKeychronLauncher()
    {
        try { Process.Start(new ProcessStartInfo("https://launcher.keychron.com") { UseShellExecute = true }); }
        catch { }
    }

    public void OpenWindowsKeyboardSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:easeofaccess-keyboard") { UseShellExecute = true }); }
        catch { }
    }
}
