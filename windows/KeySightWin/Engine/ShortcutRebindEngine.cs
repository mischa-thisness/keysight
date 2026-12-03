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
            return new(RebindBackendKind.WindowsTerminalJson, item.RebindTarget ?? item.Title, $"Updates real Windows Terminal keybinding for {item.Title} in settings.json", true);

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
        if (backend.Kind == RebindBackendKind.VsCodeKeybindingsJson && IsKeySequence(newTokens))
        {
            // "Ctrl K then Ctrl S" is written whole ("ctrl+k ctrl+s"), never as just its first chord.
            string? seq = FormatSequenceFor(newTokens, ChordKeyStyle.VsCode);
            if (seq == null) return (false, "Each step of a key sequence must be one chord with a key the app can name (e.g. Ctrl + K then Ctrl + S).");
            return WriteVsCodeKey(_roots, backend.TargetKey, seq);
        }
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
            string orig = RebindFiles.ReadText(path, out bool bom);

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

            RebindFiles.Backup(path);
            RebindFiles.WriteText(path, string.Join(Environment.NewLine, lines), bom);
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
            var lines = RebindFiles.ReadText(path, out bool bom).Replace("\r\n", "\n").Split('\n').ToList();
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
            RebindFiles.Backup(path);
            RebindFiles.WriteText(path, string.Join(Environment.NewLine, lines), bom);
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
            string orig = RebindFiles.ReadText(path, out bool bom);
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

            RebindFiles.Backup(path);
            RebindFiles.WriteText(path, root.ToJsonString(PlainJson), bom);
            return (true, $"Updated Hex {jsonKey} → {chord.DisplayString} (backup saved).");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    private static (bool, string) WriteWindowsTerminal(RebindRoots roots, string target, KeyChord chord)
    {
        string pkgs = Path.Combine(roots.LocalAppData, "Packages");
        var cfg = Directory.Exists(pkgs)
            ? Directory.GetDirectories(pkgs, "Microsoft.WindowsTerminal*").Select(d => Path.Combine(d, "LocalState", "settings.json")).FirstOrDefault(File.Exists)
            : null;
        if (cfg == null) return (false, "Windows Terminal settings.json not found.");
        try
        {
            string text = RebindFiles.ReadText(cfg, out bool bom);
            if (!JsoncText.TryParse(text, out var root) || root!.Kind != JsoncKind.Object)
                return (false, "Windows Terminal settings.json could not be parsed, so it was left untouched.");
            string? wtChordOrNull = FormatChordFor(chord, ChordKeyStyle.WindowsTerminal);
            if (wtChordOrNull == null) return (false, $"Windows Terminal has no key name for {chord.Key}; pick another key.");
            string wtChord = wtChordOrNull;

            // Which entries belong to this item: by action id, by command (legacy entries without an id), or,
            // for items without a recorded target, by the title the parser derived from the id or command.
            string? wantId = null;
            JsonNode? wantCommand = null;
            string legacy = target;
            if (target.StartsWith("id:", StringComparison.Ordinal)) wantId = target[3..];
            else if (target.StartsWith("command:", StringComparison.Ordinal)) wantCommand = JsonNode.Parse(target["command:".Length..]);
            string fullId = legacy.StartsWith("Terminal.", StringComparison.Ordinal) ? legacy : $"Terminal.{legacy}";

            // Only entries that carry "keys" are bindings; a modern "actions" entry without keys only defines
            // the command, and its binding lives in "keybindings".
            bool Matches(JsoncNode entry)
            {
                if (entry.Member("keys") == null) return false;
                string? idVal = entry.GetString("id");
                if (wantId != null) return string.Equals(idVal, wantId, StringComparison.Ordinal);
                if (wantCommand != null)
                {
                    var c = entry.Get("command");
                    return c != null && JsonNode.DeepEquals(ToJsonNode(text, c), wantCommand);
                }
                string? cmdVal = entry.GetString("command");
                return string.Equals(idVal, fullId, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(idVal, legacy, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(cmdVal, legacy, StringComparison.OrdinalIgnoreCase);
            }

            // Edit one entry at a time and re-parse, since every edit shifts the positions after it.
            bool updated = false;
            var done = new HashSet<(string, int)>();
            while (true)
            {
                var hit = FindWtEntry(root!, Matches, done);
                if (hit == null) break;
                done.Add((hit.Value.Array, hit.Value.Index));
                text = JsoncText.SetMember(text, hit.Value.Entry, "keys", JsoncText.Quote(wtChord));
                root = JsoncText.Parse(text);
                updated = true;
            }
            if (!updated)
            {
                string arrName;
                string entryJson;
                if (wantCommand != null)
                {
                    // A legacy command entry that is gone: add it back with the new keys.
                    arrName = "actions";
                    entryJson = $"{{ \"command\": {wantCommand.ToJsonString(PlainCompactJson)}, \"keys\": {JsoncText.Quote(wtChord)} }}";
                }
                else
                {
                    arrName = "keybindings";
                    entryJson = $"{{ \"id\": {JsoncText.Quote(wantId ?? fullId)}, \"keys\": {JsoncText.Quote(wtChord)} }}";
                }
                var arr = root!.Get(arrName);
                if (arr != null && arr.Kind != JsoncKind.Array)
                    return (false, $"Windows Terminal settings.json has a \"{arrName}\" value that is not a list, so it was left untouched.");
                text = arr != null
                    ? JsoncText.AppendItem(text, arr, entryJson)
                    : JsoncText.AppendMember(text, root, arrName, "[ " + entryJson + " ]");
            }
            JsoncText.Parse(text); // never write something that no longer parses
            RebindFiles.Backup(cfg);
            RebindFiles.WriteText(cfg, text, bom);
            return (true, $"Updated Windows Terminal {wantId ?? (wantCommand != null ? "command" : fullId)} → {wtChord} (backup saved).");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    private static (string Array, int Index, JsoncNode Entry)? FindWtEntry(JsoncNode root, Func<JsoncNode, bool> matches, HashSet<(string, int)> done)
    {
        foreach (var arrName in new[] { "keybindings", "actions" })
        {
            if (root.Get(arrName) is not { Kind: JsoncKind.Array } arr) continue;
            for (int i = 0; i < arr.Items.Count; i++)
            {
                var entry = arr.Items[i];
                if (entry.Kind == JsoncKind.Object && !done.Contains((arrName, i)) && matches(entry))
                    return (arrName, i, entry);
            }
        }
        return null;
    }

    /// <summary>A JSONC value as a JsonNode (comments inside it are skipped), for structural comparison.</summary>
    private static JsonNode? ToJsonNode(string text, JsoncNode node) =>
        JsonNode.Parse(JsoncText.Raw(text, node), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

    /// <summary>Indented JSON that keeps '+', non-ASCII and similar characters readable instead of \uXXXX escapes.</summary>
    private static readonly JsonSerializerOptions PlainJson = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly JsonSerializerOptions PlainCompactJson = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static (bool, string) WritePowerToys(RebindRoots roots, string target, KeyChord chord)
    {
        var parts = target.Split('|');
        string path = Path.Combine(roots.LocalAppData,
            "Microsoft", "PowerToys", parts[0], "settings.json");
        if (!File.Exists(path)) return (false, $"PowerToys config not found: {path}");
        try
        {
            string orig = RebindFiles.ReadText(path, out bool bom);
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

            RebindFiles.Backup(path);
            RebindFiles.WriteText(path, root.ToJsonString(PlainJson), bom);
            return (true, $"Updated PowerToys {parts[0]} ({parts[1]}) → {chord.DisplayString}.");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    private static (bool, string) WriteAntigravityCli(RebindRoots roots, string command, KeyChord chord)
    {
        string path = Path.Combine(roots.UserProfile, ".gemini", "antigravity-cli", "keybindings.json");
        try
        {
            string? formatted = FormatChordFor(chord, ChordKeyStyle.VsCode);
            if (formatted == null) return (false, $"Antigravity CLI has no key name for {chord.Key}; pick another key.");
            string value = $"[{JsoncText.Quote(formatted)}]";
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                RebindFiles.WriteText(path, $"{{\n    {JsoncText.Quote(command)}: {value}\n}}\n");
                return (true, $"Saved {command} → {formatted} in antigravity-cli/keybindings.json.");
            }
            string text = RebindFiles.ReadText(path, out bool bom);
            if (JsoncText.IsBlank(text))
                text += (text.Length > 0 && !text.EndsWith('\n') ? "\n" : "") + "{}\n";
            if (!JsoncText.TryParse(text, out var root) || root!.Kind != JsoncKind.Object)
                return (false, "The Antigravity CLI keybindings.json could not be parsed, so it was left untouched.");
            text = JsoncText.SetMember(text, root, command, value);
            JsoncText.Parse(text);
            RebindFiles.Backup(path);
            RebindFiles.WriteText(path, text, bom);
            return (true, $"Saved {command} → {formatted} in antigravity-cli/keybindings.json (backup saved).");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    private static (bool, string) RemoveAntigravityCli(RebindRoots roots, string command)
    {
        string path = Path.Combine(roots.UserProfile, ".gemini", "antigravity-cli", "keybindings.json");
        if (!File.Exists(path)) return (true, "No CLI override to remove.");
        try
        {
            string text = RebindFiles.ReadText(path, out bool bom);
            if (JsoncText.IsBlank(text)) return (true, "No CLI override to remove.");
            if (!JsoncText.TryParse(text, out var root) || root!.Kind != JsoncKind.Object)
                return (false, "The Antigravity CLI keybindings.json could not be parsed, so it was left untouched.");
            bool changed = false;
            while (root!.Members.FindLastIndex(m => m.Name == command) is int idx && idx >= 0)
            {
                text = JsoncText.RemoveAt(text, root, idx);
                root = JsoncText.Parse(text);
                changed = true;
            }
            if (!changed) return (true, "No CLI override to remove.");
            RebindFiles.Backup(path);
            RebindFiles.WriteText(path, text, bom);
            return (true, $"Reset Antigravity CLI binding for {command}.");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    private static (bool, string) WriteVsCode(RebindRoots roots, string target, KeyChord chord)
    {
        string? formatted = FormatChordFor(chord, ChordKeyStyle.VsCode);
        if (formatted == null) return (false, $"{VsCodeFolder(target)} has no key name for {chord.Key}; pick another key.");
        return WriteVsCodeKey(roots, target, formatted);
    }

    private static string VsCodeFolder(string target) => target.Split('|')[0] == "Code" ? "Code" : "Antigravity";

    /// <summary>Binds the target's command to <paramref name="formatted"/> (VS Code key syntax) in keybindings.json.</summary>
    private static (bool, string) WriteVsCodeKey(RebindRoots roots, string target, string formatted)
    {
        var parts = target.Split('|');
        string folder = VsCodeFolder(target);
        string command = parts[1];
        string path = Path.Combine(roots.RoamingAppData, folder, "User", "keybindings.json");
        try
        {
            string entry = $"{{ \"key\": {JsoncText.Quote(formatted)}, \"command\": {JsoncText.Quote(command)} }}";
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                RebindFiles.WriteText(path, $"[\n    {entry}\n]\n");
                return (true, $"Updated {command} → {formatted} in {folder} keybindings.json.");
            }
            string text = RebindFiles.ReadText(path, out bool bom);
            // VS Code's own empty file is a comment and "[]"; a comment-only file counts as an empty list.
            if (JsoncText.IsBlank(text))
                text += (text.Length > 0 && !text.EndsWith('\n') ? "\n" : "") + "[]\n";
            if (!JsoncText.TryParse(text, out var arr) || arr!.Kind != JsoncKind.Array)
                return (false, $"{folder} keybindings.json could not be parsed, so it was left untouched. Fix the file or change this shortcut inside {folder}.");

            var existing = arr.Items.FirstOrDefault(n => n.Kind == JsoncKind.Object
                && string.Equals(n.GetString("command"), command, StringComparison.OrdinalIgnoreCase));
            text = existing != null
                ? JsoncText.SetMember(text, existing, "key", JsoncText.Quote(formatted))
                : JsoncText.AppendItem(text, arr, entry);
            JsoncText.Parse(text);
            RebindFiles.Backup(path);
            RebindFiles.WriteText(path, text, bom);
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
            string text = RebindFiles.ReadText(path, out bool bom);
            if (JsoncText.IsBlank(text)) return (true, $"No {folder} override to remove.");
            if (!JsoncText.TryParse(text, out var arr) || arr!.Kind != JsoncKind.Array)
                return (false, $"{folder} keybindings.json could not be parsed, so it was left untouched.");
            bool changed = false;
            while (arr!.Items.FindLastIndex(n => n.Kind == JsoncKind.Object
                       && string.Equals(n.GetString("command"), command, StringComparison.OrdinalIgnoreCase)) is int idx && idx >= 0)
            {
                text = JsoncText.RemoveAt(text, arr, idx);
                arr = JsoncText.Parse(text);
                changed = true;
            }
            if (!changed) return (true, $"No {folder} override for {command} to remove.");
            RebindFiles.Backup(path);
            RebindFiles.WriteText(path, text, bom);
            return (true, $"Removed {command} from {folder} keybindings.json (backup saved).");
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
            RebindFiles.Backup(path);
            byte mods = 0;
            if (chord.Modifiers.HasFlag(KeyModifiers.Shift)) mods |= 0x01;
            if (chord.Modifiers.HasFlag(KeyModifiers.Control)) mods |= 0x02;
            if (chord.Modifiers.HasFlag(KeyModifiers.Alt)) mods |= 0x04;
            data[0x40] = (byte)(chord.VirtualKey!.Value & 0xFF);
            data[0x41] = mods;
            RebindFiles.WriteBytes(path, data);
            return (true, $"Updated {lnkName} hotkey → {chord.DisplayString} (Explorer reloads automatically).");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    /// <summary>Config-file syntax a chord is written in.</summary>
    public enum ChordKeyStyle
    {
        /// <summary>VS Code / Antigravity and Antigravity CLI keybindings.json: <c>ctrl+alt+shift+win+up</c>.</summary>
        VsCode,
        /// <summary>Windows Terminal settings.json: <c>ctrl+alt+shift+win+pgup</c>.</summary>
        WindowsTerminal
    }

    public static bool IsKeySequence(IReadOnlyList<string> tokens) =>
        tokens.Any(t => t.Trim().Equals("then", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A "then" sequence (["Ctrl", "K", "then", "Ctrl", "S"]) in <paramref name="style"/>'s syntax, steps separated
    /// by a space ("ctrl+k ctrl+s"), or null when a step is not exactly one chord or has a key without a name there.
    /// </summary>
    public static string? FormatSequenceFor(IReadOnlyList<string> tokens, ChordKeyStyle style)
    {
        var steps = new List<List<string>> { new() };
        foreach (var t in tokens)
        {
            if (t.Trim().Equals("then", StringComparison.OrdinalIgnoreCase)) steps.Add(new());
            else steps[^1].Add(t);
        }
        var output = new List<string>();
        foreach (var step in steps)
        {
            var chords = KeyCodeMap.ParseChords(step);
            if (chords.Count != 1) return null;
            string? formatted = FormatChordFor(chords[0], style);
            if (formatted == null) return null;
            output.Add(formatted);
        }
        return string.Join(" ", output);
    }

    /// <summary>
    /// <paramref name="chord"/> in <paramref name="style"/>'s syntax, or null when that app has no name for the key
    /// (the caller then refuses the rebind instead of writing a binding the app ignores).
    /// </summary>
    public static string? FormatChordFor(KeyChord chord, ChordKeyStyle style)
    {
        if (chord.VirtualKey is not int vk) return null;
        string? key = ConfigKeyName(vk, style);
        if (key == null) return null;
        // A shifted symbol ("+", "_", "|") carries its unshifted key's VK; the app wants Shift plus that key.
        var mods = chord.Modifiers;
        if (chord.Key is "?" or "+" or "_" or "~" or "!" or "@" or "#" or "|") mods |= KeyModifiers.Shift;
        var p = new List<string>();
        if (mods.HasFlag(KeyModifiers.Control)) p.Add("ctrl");
        if (mods.HasFlag(KeyModifiers.Alt)) p.Add("alt");
        if (mods.HasFlag(KeyModifiers.Shift)) p.Add("shift");
        if (mods.HasFlag(KeyModifiers.Win)) p.Add("win");
        p.Add(key);
        return string.Join("+", p);
    }

    /// <summary>The key name VS Code or Windows Terminal uses for virtual key <paramref name="vk"/>, or null.</summary>
    internal static string? ConfigKeyName(int vk, ChordKeyStyle style)
    {
        bool vs = style == ChordKeyStyle.VsCode;
        return vk switch
        {
            >= 0x41 and <= 0x5A => ((char)('a' + vk - 0x41)).ToString(),
            >= 0x30 and <= 0x39 => ((char)('0' + vk - 0x30)).ToString(),
            // VS Code names F1-F19; Windows Terminal F1-F24.
            >= 0x70 and <= 0x87 => vk - 0x6F <= (vs ? 19 : 24) ? $"f{vk - 0x6F}" : null,
            >= 0x60 and <= 0x69 => vs ? $"numpad{vk - 0x60}" : $"numpad_{vk - 0x60}",
            0x08 => "backspace",
            0x09 => "tab",
            0x0D => "enter",
            0x13 => vs ? "pausebreak" : null,
            0x14 => vs ? "capslock" : null,
            0x1B => vs ? "escape" : "esc",
            0x20 => "space",
            0x21 => vs ? "pageup" : "pgup",
            0x22 => vs ? "pagedown" : "pgdn",
            0x23 => "end",
            0x24 => "home",
            0x25 => "left",
            0x26 => "up",
            0x27 => "right",
            0x28 => "down",
            0x2D => "insert",
            0x2E => "delete",
            0x6A => "numpad_multiply",
            0x6B => vs ? "numpad_add" : "numpad_plus",
            0x6D => vs ? "numpad_subtract" : "numpad_minus",
            0x6E => vs ? "numpad_decimal" : "numpad_period",
            0x6F => "numpad_divide",
            0xBA => ";",
            0xBB => "=",
            0xBC => ",",
            0xBD => "-",
            0xBE => ".",
            0xBF => "/",
            0xC0 => "`",
            0xDB => "[",
            0xDC => "\\",
            0xDD => "]",
            0xDE => "'",
            _ => null
        };
    }

    /// <summary>Lower-case <c>ctrl+alt+shift+win+key</c> with KeySight's own key label (SpaceWin config.toml).</summary>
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
