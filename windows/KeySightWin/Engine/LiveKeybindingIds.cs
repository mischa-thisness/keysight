using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using KeySightWin.Models;

namespace KeySightWin.Engine;

/// <summary>
/// Ids of live VS Code / Antigravity keybindings.json entries. The rule is shared with the macOS app and the Python
/// server and pinned by spec/live_keybinding_ids.json: the id names the entry's content (command and when clause,
/// plus the key only when that pair occurs more than once), so editing other lines of the file never moves
/// overrides, pins or trainer cards to a different command.
/// </summary>
public static class LiveKeybindingIds
{
    /// <summary>Positional ids written before state schema version 2 (<c>ide.live.code.3</c>).</summary>
    private static readonly Regex LegacyIdPattern = new(@"^ide\.live\.(?:antigravity|code|vscode)\.\d{1,6}$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>One entry that binds a key to a command; <see cref="Index"/> is its position in the array.</summary>
    public readonly record struct Binding(int Index, string Key, string Command, string When);

    /// <summary>"vscode" for VS Code ("Code"), "antigravity" for Antigravity.</summary>
    public static string AppSlug(string appId) =>
        appId.Equals("Code", StringComparison.OrdinalIgnoreCase) ? "vscode" : appId.ToLowerInvariant();

    public static bool IsLegacyId(string id) => LegacyIdPattern.IsMatch(id);

    /// <summary>64-bit FNV-1a of the UTF-8 bytes, as 16 lower-case hex digits.</summary>
    public static string Fnv1a64Hex(string text)
    {
        ulong h = 0xcbf29ce484222325UL;
        foreach (byte b in Encoding.UTF8.GetBytes(text))
        {
            h ^= b;
            h = unchecked(h * 0x100000001b3UL);
        }
        return h.ToString("x16", CultureInfo.InvariantCulture);
    }

    /// <summary>Entries of a keybindings.json array that bind a key to a command, in file order. Removals
    /// ("-command") and entries without a string key and command are left out.</summary>
    public static List<Binding> Bindings(JsonElement array)
    {
        var list = new List<Binding>();
        if (array.ValueKind != JsonValueKind.Array) return list;
        int idx = -1;
        foreach (var e in array.EnumerateArray())
        {
            idx++;
            if (e.ValueKind != JsonValueKind.Object) continue;
            if (!e.TryGetProperty("key", out var kp) || kp.ValueKind != JsonValueKind.String) continue;
            if (!e.TryGetProperty("command", out var cp) || cp.ValueKind != JsonValueKind.String) continue;
            string key = (kp.GetString() ?? "").Trim();
            string cmd = (cp.GetString() ?? "").Trim();
            if (key.Length == 0 || cmd.Length == 0 || cmd.StartsWith('-')) continue;
            string when = e.TryGetProperty("when", out var wp) && wp.ValueKind == JsonValueKind.String ? wp.GetString() ?? "" : "";
            list.Add(new Binding(idx, key, cmd, when));
        }
        return list;
    }

    /// <summary>One stable id per binding, in the same order.</summary>
    public static List<string> Ids(string appSlug, IReadOnlyList<Binding> bindings)
    {
        var bases = new List<string>(bindings.Count);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var b in bindings)
        {
            string bse = b.Command + "\n" + CollapseWhitespace(b.When);
            bases.Add(bse);
            counts[bse] = counts.GetValueOrDefault(bse) + 1;
        }
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var ids = new List<string>(bindings.Count);
        for (int i = 0; i < bindings.Count; i++)
        {
            string material = counts[bases[i]] == 1
                ? bases[i]
                : bases[i] + "\n" + CollapseWhitespace(bindings[i].Key.ToLowerInvariant());
            int n = seen.GetValueOrDefault(material) + 1;
            seen[material] = n;
            if (n > 1) material += "\n" + n.ToString(CultureInfo.InvariantCulture);
            ids.Add($"ide.live.{appSlug}.{Fnv1a64Hex(material)}");
        }
        return ids;
    }

    private static string CollapseWhitespace(string s) =>
        string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// Moves overrides, cards, pins and mastered ids stored under positional ids (state schema version 1) to the
    /// stable ids. <paramref name="legacyToNew"/> maps the positional ids of the keybindings.json files read now;
    /// positional ids it does not know are left as they are. An entry already stored under the new id is kept.
    /// Returns how many entries moved.
    /// </summary>
    public static int RemapLegacyIds(PersistedState state, IReadOnlyDictionary<string, string> legacyToNew)
    {
        int moved = 0;
        string? NewId(string id) =>
            IsLegacyId(id) && legacyToNew.TryGetValue(id, out var nw) ? nw : null;

        foreach (var old in state.Overrides.Keys.ToList())
        {
            if (NewId(old) is not { } nw) continue;
            var v = state.Overrides[old];
            state.Overrides.Remove(old);
            state.Overrides.TryAdd(nw, v);
            moved++;
        }
        foreach (var old in state.Cards.Keys.ToList())
        {
            if (NewId(old) is not { } nw) continue;
            var v = state.Cards[old];
            state.Cards.Remove(old);
            state.Cards.TryAdd(nw, v);
            moved++;
        }
        List<string> RemapList(List<string> ids)
        {
            var output = new List<string>(ids.Count);
            foreach (var id in ids)
            {
                string mapped = id;
                if (NewId(id) is { } nw) { mapped = nw; moved++; }
                if (!output.Contains(mapped, StringComparer.OrdinalIgnoreCase)) output.Add(mapped);
            }
            return output;
        }
        state.PinnedIds = RemapList(state.PinnedIds);
        state.MasteredIds = RemapList(state.MasteredIds);
        return moved;
    }
}
