namespace KeySightWin.Models;

/// <summary>
/// Bidirectional Win32 Virtual-Key (VK) &lt;-&gt; KeySight token / KeyChord codec.
/// Strictly distinguishes Left vs Right modifiers (VK_LCONTROL=0xA2, VK_LMENU=0xA4, VK_RMENU=0xA5 for Hex).
/// </summary>
public static class KeyCodeMap
{
    public const int VkLShift = 0xA0;
    public const int VkRShift = 0xA1;
    public const int VkLControl = 0xA2;
    public const int VkRControl = 0xA3;
    public const int VkLMenu = 0xA4;   // Left Alt
    public const int VkRMenu = 0xA5;   // Right Alt (Hex Dictation — NEVER touched by KeySight!)
    public const int VkLWin = 0x5B;
    public const int VkRWin = 0x5C;

    private static readonly Dictionary<int, string> VkToLabelMap = new()
    {
        [0x08] = "Backspace",
        [0x09] = "Tab",
        [0x0D] = "Enter",
        [0x13] = "Pause",
        [0x14] = "Caps",
        [0x1B] = "Esc",
        [0x20] = "Space",
        [0x21] = "PgUp",
        [0x22] = "PgDn",
        [0x23] = "End",
        [0x24] = "Home",
        [0x25] = "←",
        [0x26] = "↑",
        [0x27] = "→",
        [0x28] = "↓",
        [0x2C] = "PrtSc",
        [0x2D] = "Ins",
        [0x2E] = "Del",
        [0x60] = "KP0",
        [0x61] = "KP1",
        [0x62] = "KP2",
        [0x63] = "KP3",
        [0x64] = "KP4",
        [0x65] = "KP5",
        [0x66] = "KP6",
        [0x67] = "KP7",
        [0x68] = "KP8",
        [0x69] = "KP9",
        [0x6A] = "KP*",
        [0x6B] = "KP+",
        [0x6D] = "KP-",
        [0x6E] = "KP.",
        [0x6F] = "KP/",
        [0x90] = "Num",
        [0x91] = "ScrLk",
        [0xBA] = ";",
        [0xBB] = "=",
        [0xBC] = ",",
        [0xBD] = "-",
        [0xBE] = ".",
        [0xBF] = "/",
        [0xC0] = "`",
        [0xDB] = "[",
        [0xDC] = "\\",
        [0xDD] = "]",
        [0xDE] = "'",
        [0xAD] = "Mute",
        [0xAE] = "Vol-",
        [0xAF] = "Vol+",
        [0xB0] = "Next",
        [0xB1] = "Prev",
        [0xB2] = "Stop",
        [0xB3] = "Play"
    };

    private static readonly Dictionary<string, int> LabelToVkMap;

    private static readonly HashSet<string> ShiftedSymbolTokens = new(StringComparer.Ordinal)
    {
        "?", "+", "_", "~", "!", "@", "#", "|"
    };

    static KeyCodeMap()
    {
        for (int i = 0; i < 26; i++)
            VkToLabelMap[0x41 + i] = ((char)('A' + i)).ToString();
        for (int i = 0; i <= 9; i++)
            VkToLabelMap[0x30 + i] = ((char)('0' + i)).ToString();
        for (int i = 1; i <= 24; i++)
            VkToLabelMap[0x6F + i] = $"F{i}";

        LabelToVkMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in VkToLabelMap)
            LabelToVkMap[kv.Value] = kv.Key;

        // Aliases (NOTE: do NOT overwrite "NEXT" which belongs to 0xB0 Media Next!)
        LabelToVkMap["RETURN"] = 0x0D;
        LabelToVkMap["ESCAPE"] = 0x1B;
        LabelToVkMap["SPACEBAR"] = 0x20;
        LabelToVkMap["DELETE"] = 0x2E;
        LabelToVkMap["DEL"] = 0x2E;
        LabelToVkMap["⌫"] = 0x08;
        LabelToVkMap["⌦"] = 0x2E;
        LabelToVkMap["BS"] = 0x08;
        LabelToVkMap["BACK"] = 0x08;
        LabelToVkMap["LEFT"] = 0x25;
        LabelToVkMap["UP"] = 0x26;
        LabelToVkMap["RIGHT"] = 0x27;
        LabelToVkMap["DOWN"] = 0x28;
        LabelToVkMap["PAGEUP"] = 0x21;
        LabelToVkMap["PAGE UP"] = 0x21;
        LabelToVkMap["PAGEDOWN"] = 0x22;
        LabelToVkMap["PAGE DOWN"] = 0x22;
        LabelToVkMap["PRIOR"] = 0x21;
        LabelToVkMap["MEDIANEXT"] = 0xB0;
        LabelToVkMap["MEDIA NEXT"] = 0xB0;
        LabelToVkMap["MEDIAPREV"] = 0xB1;
        LabelToVkMap["MEDIA PREV"] = 0xB1;
        LabelToVkMap["MEDIA STOP"] = 0xB2;
        LabelToVkMap["MEDIA PLAY"] = 0xB3;
        LabelToVkMap["CAPSLOCK"] = 0x14;
        LabelToVkMap["NUMLOCK"] = 0x90;
        LabelToVkMap["SCROLLLOCK"] = 0x91;
        LabelToVkMap["INSERT"] = 0x2D;
        LabelToVkMap["PRINTSCREEN"] = 0x2C;
        LabelToVkMap["PLUS"] = 0xBB;
        LabelToVkMap["+"] = 0xBB;
        LabelToVkMap["MINUS"] = 0xBD;
        LabelToVkMap["_"] = 0xBD;
        LabelToVkMap["EQUAL"] = 0xBB;
        LabelToVkMap["SLASH"] = 0xBF;
        LabelToVkMap["BACKSLASH"] = 0xDC;
        LabelToVkMap["|"] = 0xDC;
        LabelToVkMap["COMMA"] = 0xBC;
        LabelToVkMap["PERIOD"] = 0xBE;
        LabelToVkMap["DOT"] = 0xBE;
        LabelToVkMap["SEMICOLON"] = 0xBA;
        LabelToVkMap["QUOTE"] = 0xDE;
        LabelToVkMap["BACKTICK"] = 0xC0;
        LabelToVkMap["GRAVE"] = 0xC0;
        LabelToVkMap["OEM_3"] = 0xC0;
        LabelToVkMap["TILDE"] = 0xC0;
        LabelToVkMap["~"] = 0xC0;
        LabelToVkMap["?"] = 0xBF;
        LabelToVkMap["!"] = 0x31;
        LabelToVkMap["@"] = 0x32;
        LabelToVkMap["#"] = 0x33;
    }

    public static bool IsModifierVk(int vk) =>
        vk is 0x10 or 0x11 or 0x12 or VkLShift or VkRShift or VkLControl or VkRControl or VkLMenu or VkRMenu or VkLWin or VkRWin;

    public static string LabelForVk(int vk)
    {
        if (VkToLabelMap.TryGetValue(vk, out var label)) return label;
        return $"VK_{vk:X2}";
    }

    public static int? VkForLabel(string label)
    {
        if (string.IsNullOrWhiteSpace(label)) return null;
        return LabelToVkMap.TryGetValue(label.Trim(), out int vk) ? vk : null;
    }

    public static bool IsModifierToken(string raw)
    {
        string l = raw.Trim().ToLowerInvariant();
        return l is "ctrl" or "control" or "⌃"
            or "alt" or "opt" or "option" or "⌥"
            or "shift" or "⇧"
            or "win" or "super" or "meta" or "cmd" or "command" or "⌘"
            or "hyper" or "✦";
    }

    /// <summary>
    /// Context-aware separator classifier shared by chord parsing and UI keycap rendering.
    /// Keeps "/" as a literal keycap in ["Ctrl", "Alt", "Win", "/"] or ["/"],
    /// and treats "/" as a dimmed separator in ["Alt", "↑", "/", "↓"].
    /// </summary>
    public static HashSet<int> GetSeparatorIndices(IReadOnlyList<string> tokens)
    {
        var result = new HashSet<int>();
        var seg = new List<string>();
        for (int i = 0; i < tokens.Count; i++)
        {
            string t = tokens[i].Trim();
            string l = t.ToLowerInvariant();
            if (l is "or" or "then" or "to" || t == "–")
            {
                result.Add(i);
                seg.Clear();
            }
            else if (t == "/")
            {
                bool hasNonModBefore = seg.Count > 0 && !IsPureModifierList(seg);
                bool hasNext = i + 1 < tokens.Count;
                if (hasNonModBefore && hasNext)
                {
                    result.Add(i);
                    seg.Clear();
                }
                else
                {
                    seg.Add(t);
                }
            }
            else if (!string.IsNullOrEmpty(t))
            {
                seg.Add(t);
            }
        }
        return result;
    }

    public static bool IsSeparatorToken(IReadOnlyList<string> tokens, int index) =>
        index >= 0 && index < tokens.Count && GetSeparatorIndices(tokens).Contains(index);

    private static List<string>? ExpandDigitRange(string startStr, string endStr)
    {
        if (startStr.Length != 1 || endStr.Length != 1) return null;
        if (!char.IsDigit(startStr[0]) || !char.IsDigit(endStr[0])) return null;
        int s = startStr[0] - '0';
        int e = endStr[0] - '0';
        if (s == 1 && e == 0)
            return new List<string> { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" };
        if (s > e) return null;
        var list = new List<string>(e - s + 1);
        for (int d = s; d <= e; d++) list.Add(d.ToString());
        return list;
    }

    /// <summary>
    /// Parse KeySight display tokens like ["Ctrl", "Alt", "Win", "/"], ["Ctrl", "Tab", "/", "Ctrl", "Shift", "Tab"],
    /// or ["Win", "1–9"] into one or more playable KeyChords.
    /// </summary>
    public static List<KeyChord> ParseChords(IReadOnlyList<string> tokens)
    {
        var result = new List<KeyChord>();
        if (tokens == null || tokens.Count == 0) return result;

        // Multi-step sequences ("then") or pointer/hardware gestures are not single-keypress chords.
        for (int i = 0; i < tokens.Count; i++)
        {
            string t = tokens[i].Trim();
            string l = t.ToLowerInvariant();
            if (l is "then" || t.Contains("Titlebar", StringComparison.OrdinalIgnoreCase)
                || t.Contains("Click", StringComparison.OrdinalIgnoreCase)
                || t.Contains("Drag", StringComparison.OrdinalIgnoreCase)
                || t.Contains("Double-tap", StringComparison.OrdinalIgnoreCase)
                || t.Contains("Knob", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith("Hold ", StringComparison.OrdinalIgnoreCase)
                || l == "hold")
            {
                return result;
            }
        }

        var seps = GetSeparatorIndices(tokens);
        var groups = new List<List<string>>();
        var current = new List<string>();
        for (int i = 0; i < tokens.Count; i++)
        {
            string tok = tokens[i].Trim();
            if (string.IsNullOrEmpty(tok)) continue;
            if (seps.Contains(i) && (tok == "/" || tok.Equals("or", StringComparison.OrdinalIgnoreCase)))
            {
                if (current.Count > 0) { groups.Add(current); current = new List<string>(); }
                continue;
            }
            current.Add(tok);
        }
        if (current.Count > 0) groups.Add(current);

        KeyModifiers inheritedMods = KeyModifiers.None;
        foreach (var g in groups)
        {
            KeyModifiers mods = KeyModifiers.None;
            var keys = new List<string>();
            bool hasUnplayable = false;

            // Support split digit range tokens inside a group: e.g. ["Ctrl", "1", "–", "9"]
            int dashIdx = g.IndexOf("–");
            if (dashIdx > 0 && dashIdx + 1 < g.Count)
            {
                var expandedSplit = ExpandDigitRange(g[dashIdx - 1], g[dashIdx + 1]);
                if (expandedSplit != null)
                {
                    for (int j = 0; j < dashIdx - 1; j++)
                    {
                        if (!TryApplyModifier(g[j], ref mods)) hasUnplayable = true;
                    }
                    if (!hasUnplayable)
                    {
                        if (mods != KeyModifiers.None) inheritedMods = mods;
                        else if (inheritedMods != KeyModifiers.None) mods = inheritedMods;
                        foreach (var d in expandedSplit)
                            result.Add(new KeyChord(mods, d, VkForLabel(d)));
                    }
                    continue;
                }
            }

            foreach (var tok in g)
            {
                if (TryApplyModifier(tok, ref mods)) continue;

                string low = tok.ToLowerInvariant();
                if (low is "hold" or "double-tap" or "knob" or "fn" or "click" or "drag" or "to" or "–")
                {
                    hasUnplayable = true;
                    break;
                }

                if (tok.Contains('–') || tok.Contains(".."))
                {
                    string[] parts = tok.Contains('–')
                        ? tok.Split('–', 2, StringSplitOptions.TrimEntries)
                        : tok.Split("..", 2, StringSplitOptions.TrimEntries);
                    if (parts.Length == 2)
                    {
                        var expanded = ExpandDigitRange(parts[0], parts[1]);
                        if (expanded != null)
                        {
                            keys.AddRange(expanded);
                            continue;
                        }
                    }
                    hasUnplayable = true;
                    break;
                }

                if (ShiftedSymbolTokens.Contains(tok))
                {
                    keys.Add(tok);
                }
                else if (VkForLabel(tok).HasValue)
                {
                    keys.Add(NormalizeKeyLabel(tok));
                }
                else if (tok.Length == 1 && char.IsLetterOrDigit(tok[0]))
                {
                    keys.Add(tok.ToUpperInvariant());
                }
                else
                {
                    hasUnplayable = true;
                    break;
                }
            }

            if (mods != KeyModifiers.None) inheritedMods = mods;
            else if (inheritedMods != KeyModifiers.None && g.Count == 1) mods = inheritedMods;

            if (!hasUnplayable && keys.Count > 0)
            {
                foreach (var k in keys)
                    result.Add(new KeyChord(mods, k, VkForLabel(k)));
            }
        }

        return result;
    }

    private static bool TryApplyModifier(string tok, ref KeyModifiers mods)
    {
        switch (tok.ToLowerInvariant())
        {
            case "ctrl": case "control": case "⌃": mods |= KeyModifiers.Control; return true;
            case "alt": case "opt": case "option": case "⌥": mods |= KeyModifiers.Alt; return true;
            case "shift": case "⇧": mods |= KeyModifiers.Shift; return true;
            case "win": case "super": case "meta": case "cmd": case "command": case "⌘": mods |= KeyModifiers.Win; return true;
            case "hyper": case "✦": mods |= KeyModifiers.Hyper4; return true;
            default: return false;
        }
    }

    private static bool IsPureModifierList(List<string> list)
    {
        foreach (var t in list)
        {
            if (!IsModifierToken(t)) return false;
        }
        return true;
    }

    public static string NormalizeKeyLabel(string tok)
    {
        if (ShiftedSymbolTokens.Contains(tok.Trim())) return tok.Trim();
        int? vk = VkForLabel(tok);
        return vk.HasValue ? LabelForVk(vk.Value) : tok;
    }

    /// <summary>
    /// A VS Code-style key sequence ("ctrl+k ctrl+s", "ctrl+k v") becomes each chord's tokens joined by "then",
    /// which chord matching, conflict detection and usage counting treat as a multi-step sequence rather than as
    /// separate single chords. Anything else is one chord (<see cref="ParseStringChordToTokens"/>); spaces around
    /// '+' ("Ctrl + K") still mean one chord.
    /// </summary>
    public static List<string> ParseKeySequenceToTokens(string expr)
    {
        if (string.IsNullOrWhiteSpace(expr)) return new List<string>();
        var steps = expr.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (steps.Length > 1)
        {
            var parsed = steps.Select(ParseStringChordToTokens).ToList();
            bool everyStepHasKey = parsed.All(toks => toks.Any(t => !IsModifierToken(t)));
            bool noDanglingPlus = steps.All(st => !st.StartsWith('+') && (!st.EndsWith('+') || st.EndsWith("++", StringComparison.Ordinal)));
            if (everyStepHasKey && noDanglingPlus)
            {
                var outTokens = new List<string>();
                for (int i = 0; i < parsed.Count; i++)
                {
                    if (i > 0) outTokens.Add("then");
                    outTokens.AddRange(parsed[i]);
                }
                return outTokens;
            }
        }
        return ParseStringChordToTokens(expr);
    }

    /// <summary>
    /// Splits chord text into raw tokens on whitespace and '+', keeping '+' as a key wherever it is one: "Ctrl++",
    /// "Ctrl + +" (the editor's own " + " join of ["Ctrl", "+"]), "Ctrl +" and "+" all end in a "+" token. Labels
    /// that end in '+' ("KP+", "Vol+") stay whole.
    /// </summary>
    public static List<string> SplitChordText(string expr)
    {
        var tokens = new List<string>();
        var cur = new System.Text.StringBuilder();
        bool expectKey = true;      // at the start, or right after a '+' separator: a '+' here is the key
        bool danglingPlus = false;  // the last thing seen was a '+' separator with nothing after it yet
        void Flush()
        {
            if (cur.Length == 0) return;
            tokens.Add(cur.ToString());
            cur.Clear();
            expectKey = false;
            danglingPlus = false;
        }
        for (int i = 0; i < expr.Length; i++)
        {
            char c = expr[i];
            if (char.IsWhiteSpace(c)) { Flush(); continue; }
            if (c != '+') { cur.Append(c); continue; }
            if (cur.Length > 0)
            {
                bool atTokenEnd = i + 1 >= expr.Length || char.IsWhiteSpace(expr[i + 1]) || expr[i + 1] == '+';
                if (atTokenEnd && VkForLabel(cur + "+").HasValue) { cur.Append('+'); Flush(); continue; }
                Flush();
            }
            else if (expectKey)
            {
                tokens.Add("+");
                expectKey = false;
                danglingPlus = false;
                continue;
            }
            expectKey = true;
            danglingPlus = true;
        }
        Flush();
        if (danglingPlus) tokens.Add("+");
        return tokens;
    }

    public static List<string> ParseStringChordToTokens(string expr)
    {
        if (string.IsNullOrWhiteSpace(expr)) return new List<string>();
        var outTokens = new List<string>();
        foreach (var raw in SplitChordText(expr))
        {
            string t = raw.Trim();
            string l = t.ToLowerInvariant();
            if (l is "ctrl" or "control") outTokens.Add("Ctrl");
            else if (l is "alt" or "option" or "opt") outTokens.Add("Alt");
            else if (l is "shift") outTokens.Add("Shift");
            else if (l is "win" or "super" or "meta" or "cmd" or "command") outTokens.Add("Win");
            else outTokens.Add(NormalizeKeyLabel(t));
        }
        return outTokens;
    }
}
