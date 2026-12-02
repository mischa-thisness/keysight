using KeySightWin.Models;

namespace KeySightWin.Engine;

public sealed record Q12PhysicalKey(
    int Row,
    int Col,
    double X,
    double Y,
    double Width,
    double Height,
    string PhysicalLegend,
    ushort FactoryMacCode,
    ushort FactoryWinCode = 0,
    bool IsEncoderClick = false)
{
    public string Id => $"r{Row}c{Col}";
    public ushort FactoryCodeForLayer(int layer) =>
        layer == 2 ? (FactoryWinCode != 0 ? FactoryWinCode : FactoryMacCode) : FactoryMacCode;
}

public sealed record QmkDecodedKey(
    ushort Code,
    string ShortLabel,
    string FullName,
    string Description,
    List<string> Tokens,
    string Category,
    bool IsCustomShortcutChord);

public sealed record QmkPreset(string Label, string Desc, ushort Code);

/// <summary>
/// Complete QMK / VIA v12 / Keychron Q12 HE (6x19 Southpaw ANSI + Rotary Knob) keycode codec.
/// 1:1 parity with macOS KeySight QMKKeycodeCodec.swift, enhanced with Windows layer awareness (L2/L3).
/// </summary>
public static class QmkKeycodeCodec
{
    public const int MatrixRows = 6;
    public const int MatrixCols = 19;

    public static readonly string[] LayerNames =
    {
        "L0: Mac Base",
        "L1: Mac Fn",
        "L2: Win Base",
        "L3: Win Fn",
        "L4: Custom 1",
        "L5: Custom 2",
        "L6: Custom 3",
        "L7: Custom 4"
    };

    public static readonly Dictionary<byte, (string Short, string Full)> HidCodeToLabel = new()
    {
        [0x00] = ("—", "None (No-Op)"),
        [0x01] = ("▽", "Transparent (Pass to lower layer)"),
        [0x04] = ("A", "A"), [0x05] = ("B", "B"), [0x06] = ("C", "C"), [0x07] = ("D", "D"),
        [0x08] = ("E", "E"), [0x09] = ("F", "F"), [0x0A] = ("G", "G"), [0x0B] = ("H", "H"),
        [0x0C] = ("I", "I"), [0x0D] = ("J", "J"), [0x0E] = ("K", "K"), [0x0F] = ("L", "L"),
        [0x10] = ("M", "M"), [0x11] = ("N", "N"), [0x12] = ("O", "O"), [0x13] = ("P", "P"),
        [0x14] = ("Q", "Q"), [0x15] = ("R", "R"), [0x16] = ("S", "S"), [0x17] = ("T", "T"),
        [0x18] = ("U", "U"), [0x19] = ("V", "V"), [0x1A] = ("W", "W"), [0x1B] = ("X", "X"),
        [0x1C] = ("Y", "Y"), [0x1D] = ("Z", "Z"),
        [0x1E] = ("1", "1"), [0x1F] = ("2", "2"), [0x20] = ("3", "3"), [0x21] = ("4", "4"), [0x22] = ("5", "5"),
        [0x23] = ("6", "6"), [0x24] = ("7", "7"), [0x25] = ("8", "8"), [0x26] = ("9", "9"), [0x27] = ("0", "0"),
        [0x28] = ("Enter", "Return / Enter"), [0x29] = ("Esc", "Escape"),
        [0x2A] = ("⌫", "Backspace"), [0x2B] = ("Tab", "Tab"), [0x2C] = ("Space", "Spacebar"),
        [0x2D] = ("-", "Minus (-)"), [0x2E] = ("=", "Equal (=)"),
        [0x2F] = ("[", "Left Bracket ([)"), [0x30] = ("]", "Right Bracket (])"), [0x31] = ("\\", "Backslash (\\)"),
        [0x33] = (";", "Semicolon (;)"), [0x34] = ("'", "Quote (')"), [0x35] = ("`", "Grave / Backtick (`)"),
        [0x36] = (",", "Comma (,)"), [0x37] = (".", "Period (.)"), [0x38] = ("/", "Slash (/)"),
        [0x39] = ("Caps", "Caps Lock"),
        [0x3A] = ("F1", "F1"), [0x3B] = ("F2", "F2"), [0x3C] = ("F3", "F3"), [0x3D] = ("F4", "F4"),
        [0x3E] = ("F5", "F5"), [0x3F] = ("F6", "F6"), [0x40] = ("F7", "F7"), [0x41] = ("F8", "F8"),
        [0x42] = ("F9", "F9"), [0x43] = ("F10", "F10"), [0x44] = ("F11", "F11"), [0x45] = ("F12", "F12"),
        [0x46] = ("PrtSc", "Print Screen"), [0x47] = ("ScrLk", "Scroll Lock"), [0x48] = ("Pause", "Pause"),
        [0x49] = ("Ins", "Insert"), [0x4A] = ("Home", "Home"), [0x4B] = ("PgUp", "Page Up"),
        [0x4C] = ("Del", "Forward Delete"), [0x4D] = ("End", "End"), [0x4E] = ("PgDn", "Page Down"),
        [0x4F] = ("→", "Right Arrow"), [0x50] = ("←", "Left Arrow"), [0x51] = ("↓", "Down Arrow"), [0x52] = ("↑", "Up Arrow"),
        [0x53] = ("Num", "Num Lock"), [0x54] = ("KP/", "Numpad /"), [0x55] = ("KP*", "Numpad *"),
        [0x56] = ("KP-", "Numpad -"), [0x57] = ("KP+", "Numpad +"), [0x58] = ("KPEnt", "Numpad Enter"),
        [0x59] = ("KP1", "Numpad 1"), [0x5A] = ("KP2", "Numpad 2"), [0x5B] = ("KP3", "Numpad 3"),
        [0x5C] = ("KP4", "Numpad 4"), [0x5D] = ("KP5", "Numpad 5"), [0x5E] = ("KP6", "Numpad 6"),
        [0x5F] = ("KP7", "Numpad 7"), [0x60] = ("KP8", "Numpad 8"), [0x61] = ("KP9", "Numpad 9"),
        [0x62] = ("KP0", "Numpad 0"), [0x63] = ("KP.", "Numpad ."),
        [0x68] = ("F13", "F13"), [0x69] = ("F14", "F14"), [0x6A] = ("F15", "F15"), [0x6B] = ("F16", "F16"),
        [0x6C] = ("F17", "F17"), [0x6D] = ("F18", "F18"), [0x6E] = ("F19", "F19"), [0x6F] = ("F20", "F20"),
        [0x70] = ("F21", "F21"), [0x71] = ("F22", "F22"), [0x72] = ("F23", "F23"), [0x73] = ("F24", "F24"),
        [0xA5] = ("Power", "System Power"), [0xA6] = ("Sleep", "System Sleep"), [0xA7] = ("Wake", "System Wake"),
        [0xA8] = ("Mute", "Audio Mute"), [0xA9] = ("Vol+", "Volume Up"), [0xAA] = ("Vol-", "Volume Down"),
        [0xAB] = ("Next", "Next Track"), [0xAC] = ("Prev", "Previous Track"), [0xAD] = ("Stop", "Media Stop"),
        [0xAE] = ("Play", "Play / Pause"), [0xAF] = ("Media", "Media Select"), [0xB0] = ("Eject", "Media Eject"),
        [0xB1] = ("Mail", "Launch Mail"), [0xB2] = ("Calc", "Launch Calculator"), [0xB3] = ("MyPC", "My Computer"),
        [0xB4] = ("Srch", "Browser Search"), [0xB5] = ("BHome", "Browser Home"), [0xB6] = ("Back", "Browser Back"),
        [0xB7] = ("Fwd", "Browser Forward"), [0xB8] = ("BStop", "Browser Stop"), [0xB9] = ("Refr", "Browser Refresh"),
        [0xBA] = ("Fav", "Browser Favorites"), [0xBB] = ("FFwd", "Media Fast Forward"), [0xBC] = ("Rew", "Media Rewind"),
        [0xBD] = ("Bri+", "Display Brightness Up"), [0xBE] = ("Bri-", "Display Brightness Down"),
        [0xBF] = ("CtlP", "Control Panel"), [0xC0] = ("Asst", "Voice Assistant"),
        [0xCD] = ("Ms↑", "Mouse Up"), [0xCE] = ("Ms↓", "Mouse Down"), [0xCF] = ("Ms←", "Mouse Left"), [0xD0] = ("Ms→", "Mouse Right"),
        [0xD1] = ("Btn1", "Mouse Left Click"), [0xD2] = ("Btn2", "Mouse Right Click"), [0xD3] = ("Btn3", "Mouse Middle Click"),
        [0xD9] = ("Wh↑", "Mouse Wheel Up"), [0xDA] = ("Wh↓", "Mouse Wheel Down"),
        [0xE0] = ("LCtrl", "Left Control"), [0xE1] = ("LShift", "Left Shift"),
        [0xE2] = ("LAlt", "Left Alt / Option"), [0xE3] = ("LWin", "Left Win / GUI"),
        [0xE4] = ("RCtrl", "Right Control"), [0xE5] = ("RShift", "Right Shift"),
        [0xE6] = ("RAlt", "Right Alt / Option"), [0xE7] = ("RWin", "Right Win / GUI")
    };

    private static readonly Dictionary<string, byte> ShiftedSymbolToHid = new(StringComparer.Ordinal)
    {
        ["?"] = 0x38, // /
        ["+"] = 0x2E, // =
        ["_"] = 0x2D, // -
        ["~"] = 0x35, // `
        ["!"] = 0x1E, // 1
        ["@"] = 0x1F, // 2
        ["#"] = 0x20, // 3
        ["|"] = 0x31  // \
    };

    private static readonly Dictionary<string, byte> KeyLabelToHidCode;

    public static readonly Dictionary<ushort, (string Short, string Full, string Desc, string Cat)> KeychronCustomNames = new()
    {
        [0x7820] = ("RGB", "RGB Toggle", "Toggles keyboard RGB backlight on or off.", "RGB"),
        [0x7821] = ("RGB+", "RGB Next Mode", "Cycles forward through Keychron RGB lighting effects.", "RGB"),
        [0x7822] = ("RGB-", "RGB Prev Mode", "Cycles backward through Keychron RGB lighting effects.", "RGB"),
        [0x7823] = ("Hue+", "RGB Hue Up", "Shifts RGB backlight hue forward.", "RGB"),
        [0x7824] = ("Hue-", "RGB Hue Down", "Shifts RGB backlight hue backward.", "RGB"),
        [0x7825] = ("Sat+", "RGB Saturation Up", "Increases RGB color saturation.", "RGB"),
        [0x7826] = ("Sat-", "RGB Saturation Down", "Decreases RGB color saturation.", "RGB"),
        [0x7827] = ("Val+", "RGB Brightness Up", "Increases keyboard backlight brightness.", "RGB"),
        [0x7828] = ("Val-", "RGB Brightness Down", "Decreases keyboard backlight brightness.", "RGB"),
        [0x7829] = ("Spd+", "RGB Speed Up", "Speeds up RGB lighting animation.", "RGB"),
        [0x782A] = ("Spd-", "RGB Speed Down", "Slows down RGB lighting animation.", "RGB"),
        [0x7E04] = ("MCtl", "Mission Control", "Opens macOS Mission Control (Keychron Mac F3).", "Keychron"),
        [0x7E05] = ("LPad", "Launchpad", "Opens macOS Launchpad (Keychron Mac F4).", "Keychron"),
        [0x7E08] = ("Task", "Win Task View", "Opens Windows Task View (Win+Tab).", "Keychron"),
        [0x7E09] = ("File", "Win File Explorer", "Opens Windows File Explorer (Win+E).", "Keychron"),
        [0x7E0A] = ("Siri", "Siri / Dictation", "Triggers macOS Siri / voice assistant.", "Keychron"),
        [0x7E0B] = ("Snap", "macOS Screenshot", "Triggers macOS screenshot tool.", "Keychron"),
        [0x7E0E] = ("BT1", "Bluetooth Host 1", "Switches wireless keyboard to Bluetooth Host 1 (hold 4s to pair).", "Keychron"),
        [0x7E0F] = ("BT2", "Bluetooth Host 2", "Switches wireless keyboard to Bluetooth Host 2 (hold 4s to pair).", "Keychron"),
        [0x7E10] = ("BT3", "Bluetooth Host 3", "Switches wireless keyboard to Bluetooth Host 3 (hold 4s to pair).", "Keychron"),
        [0x7E11] = ("2.4G", "2.4GHz Wireless", "Switches keyboard to 2.4GHz low-latency dongle mode.", "Keychron"),
        [0x7E12] = ("Batt", "Battery Indicator", "Lights number row LEDs to show wireless battery percentage.", "Keychron"),
        [0x7E16] = ("Prof", "HE Profile / Game", "Switches Keychron Hall Effect magnetic actuation profile.", "Keychron")
    };

    static QmkKeycodeCodec()
    {
        KeyLabelToHidCode = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in HidCodeToLabel)
            KeyLabelToHidCode[kv.Value.Short] = kv.Key;
        KeyLabelToHidCode["ENTER"] = 0x28;
        KeyLabelToHidCode["RETURN"] = 0x28;
        KeyLabelToHidCode["ESC"] = 0x29;
        KeyLabelToHidCode["ESCAPE"] = 0x29;
        KeyLabelToHidCode["BACKSPACE"] = 0x2A;
        KeyLabelToHidCode["TAB"] = 0x2B;
        KeyLabelToHidCode["SPACE"] = 0x2C;
        KeyLabelToHidCode["DELETE"] = 0x4C;
        KeyLabelToHidCode["DEL"] = 0x4C;
        KeyLabelToHidCode["→"] = 0x4F;
        KeyLabelToHidCode["←"] = 0x50;
        KeyLabelToHidCode["↓"] = 0x51;
        KeyLabelToHidCode["↑"] = 0x52;
        KeyLabelToHidCode["CAPSLOCK"] = 0x39;
        KeyLabelToHidCode["CAPS"] = 0x39;
    }

    private static (List<string> Mods, List<string> CompactMods, bool IsRight) DecodeModBits(byte modBits)
    {
        bool isRight = (modBits & 0x10) != 0;
        var mods = new List<string>(4);
        var compact = new List<string>(4);
        if ((modBits & 0x01) != 0) { mods.Add("Ctrl"); compact.Add("C"); }
        if ((modBits & 0x04) != 0) { mods.Add("Alt"); compact.Add("A"); }
        if ((modBits & 0x02) != 0) { mods.Add("Shift"); compact.Add("S"); }
        if ((modBits & 0x08) != 0) { mods.Add("Win"); compact.Add("W"); }
        return (mods, compact, isRight);
    }

    public static QmkDecodedKey Decode(ushort code)
    {
        if (code == 0x0000)
            return new QmkDecodedKey(code, "—", "Unassigned (KC_NO)", "Disabled key slot.", new(), "Transparent", false);
        if (code == 0x0001)
            return new QmkDecodedKey(code, "▽", "Transparent (KC_TRNS)", "Falls through to the active lower layer.", new(), "Transparent", false);

        if (code <= 0x00FF)
        {
            byte low = (byte)(code & 0xFF);
            if (HidCodeToLabel.TryGetValue(low, out var info))
            {
                bool isMedia = low is >= 0xA5 and <= 0xC0;
                return new QmkDecodedKey(code, info.Short, info.Full,
                    $"Hardware key {info.Full} (0x{code:X4}).",
                    new() { info.Short }, isMedia ? "Media" : "Basic", false);
            }
            return new QmkDecodedKey(code, $"0x{low:X2}", $"HID Key (0x{code:X4})",
                $"Basic HID keycode 0x{code:X4}.", new() { $"0x{code:X4}" }, "Basic", false);
        }

        if (code is >= 0x0100 and <= 0x1FFF)
        {
            byte modBits = (byte)((code >> 8) & 0x1F);
            byte basic = (byte)(code & 0xFF);
            string keyShort = HidCodeToLabel.TryGetValue(basic, out var binfo) ? binfo.Short : $"0x{basic:X2}";
            var (mods, compactMods, isRight) = DecodeModBits(modBits);
            var tokens = new List<string>(mods) { keyShort };
            string sideTag = isRight ? "R" : "";
            string sideWord = isRight ? "Right-" : "";
            string fullCompact = sideTag + string.Join("+", tokens);
            // Fit 36px keycap cleanly when chord has 2+ modifiers
            string shortLabel = fullCompact.Length <= 7
                ? fullCompact
                : $"{sideTag}{string.Join("", compactMods)}+{keyShort}";
            return new QmkDecodedKey(code, shortLabel, $"{sideWord}Hardware Chord {string.Join(" ", tokens)}",
                $"Single-tap QMK hardware shortcut sending {sideWord.ToLowerInvariant()}{string.Join("+", tokens)} directly from Keychron firmware.",
                tokens, "Shortcut Chord", true);
        }

        if (code is >= 0x2000 and <= 0x3FFF)
        {
            byte modBits = (byte)((code >> 8) & 0x1F);
            byte basic = (byte)(code & 0xFF);
            string keyShort = HidCodeToLabel.TryGetValue(basic, out var binfo) ? binfo.Short : "?";
            var (mods, compactMods, isRight) = DecodeModBits(modBits);
            string sideTag = isRight ? "R" : "";
            string sideWord = isRight ? "Right " : "";
            string modStr = mods.Count == 4 ? "Hyper" : string.Join("+", mods);
            string shortMod = mods.Count == 4 ? "Hyp" : (mods.Count > 1 ? sideTag + string.Join("", compactMods) : sideTag + modStr);
            return new QmkDecodedKey(code, $"{shortMod}/{keyShort}", $"Mod-Tap (Hold {sideWord}{modStr}, Tap {keyShort})",
                $"Tap for {keyShort}, or hold to act as {sideWord}{modStr} in firmware.",
                new List<string>(mods) { keyShort }, "Layer", true);
        }

        if (code is >= 0x4000 and <= 0x4FFF)
        {
            int layer = (code >> 8) & 0x0F;
            byte basic = (byte)(code & 0xFF);
            string keyShort = HidCodeToLabel.TryGetValue(basic, out var binfo) ? binfo.Short : "?";
            return new QmkDecodedKey(code, $"L{layer}/{keyShort}", $"Layer-Tap (Hold Layer {layer}, Tap {keyShort})",
                $"Tap for {keyShort}, or hold to momentarily activate Q12 HE Layer {layer}.",
                new() { $"L{layer}", keyShort }, "Layer", false);
        }

        if (code is >= 0x5000 and <= 0x51FF)
        {
            int layer = (code >> 5) & 0x0F;
            byte modBits = (byte)(code & 0x1F);
            var (mods, _, _) = DecodeModBits(modBits);
            string modStr = string.Join("+", mods);
            var toks = new List<string> { $"LM{layer}" };
            toks.AddRange(mods);
            return new QmkDecodedKey(code, $"LM{layer}", $"Layer-Mod (Layer {layer} + {modStr})",
                $"Activates Layer {layer} while holding {modStr} in firmware.",
                toks, "Layer", false);
        }

        if (code is >= 0x5200 and <= 0x52FF)
        {
            byte low5 = (byte)(code & 0x1F);
            ushort kind = (ushort)(code & 0xFFE0);
            if (kind == 0x52A0)
            {
                var (mods, compactMods, isRight) = DecodeModBits(low5);
                string sideWord = isRight ? "Right " : "";
                string modStr = mods.Count > 0 ? string.Join("+", mods) : $"0x{low5:X2}";
                string shortStr = compactMods.Count > 0 ? $"OS{string.Join("", compactMods)}" : $"OSM";
                return new QmkDecodedKey(code, shortStr, $"One-Shot {sideWord}Modifier ({modStr})",
                    $"Applies {sideWord}{modStr} to the very next keypress without holding.",
                    mods.Count > 0 ? mods : new() { $"0x{code:X4}" }, "Layer", false);
            }
            int layer = low5;
            var (sh, full, desc) = kind switch
            {
                0x5200 => ($"TO{layer}", $"Switch to Layer {layer}", $"Switches active Q12 HE layer to Layer {layer}."),
                0x5220 => ($"Fn{layer}", $"Momentary Layer {layer} (MO)", $"Hold to activate Q12 HE Layer {layer} while pressed."),
                0x5240 => ($"DF{layer}", $"Default Layer {layer}", $"Sets Layer {layer} as the base default layer."),
                0x5260 => ($"TG{layer}", $"Toggle Layer {layer}", $"Toggles Q12 HE Layer {layer} on or off."),
                0x5280 => ($"OSL{layer}", $"One-Shot Layer {layer}", $"Activates Layer {layer} for the next keypress."),
                0x52C0 => ($"TT{layer}", $"Tap-Toggle Layer {layer}", $"Hold for Layer {layer}, or double-tap to lock."),
                0x52E0 => ($"PDF{layer}", $"Persistent Default Layer {layer}", $"Persists Layer {layer} as the default base layer in EEPROM."),
                _ => ($"L{layer}", $"Layer Action {layer}", $"Firmware layer control (0x{code:X4}).")
            };
            return new QmkDecodedKey(code, sh, full, desc, new() { sh }, "Layer", false);
        }

        if (code is >= 0x7700 and <= 0x771F)
        {
            int idx = code - 0x7700;
            return new QmkDecodedKey(code, $"M{idx}", $"Hardware Macro M{idx}",
                $"Fires Keychron firmware Macro M{idx} stored in Q12 HE EEPROM.",
                new() { $"M{idx}" }, "Macro", true);
        }

        if (KeychronCustomNames.TryGetValue(code, out var kc))
            return new QmkDecodedKey(code, kc.Short, kc.Full, kc.Desc, new() { kc.Short }, kc.Cat, false);

        return new QmkDecodedKey(code, $"{code:X4}", $"QMK Custom (0x{code:X4})",
            $"Firmware keycode 0x{code:X4}.", new() { $"0x{code:X4}" }, "Keychron", false);
    }

    /// <summary>
    /// Allowlist of QMK keycodes the agent API may bind: basic HID (incl. media, mouse and modifiers),
    /// modifier-wrapped basic, mod-tap, layer-tap, layer-mod, layer switching and macros M0-M15.
    /// Everything else is rejected: persistent default layer, magic, lighting, the quantum range
    /// (bootloader, reboot, EEPROM clear) and the keyboard- and user-defined ranges.
    /// The Studio UI is not restricted by this list.
    /// </summary>
    public static bool IsAgentSafeKeycode(ushort code)
    {
        if (code <= 0x00E7) return true;
        if (code is >= 0x0100 and <= 0x4FFF) return (code & 0xFF) <= 0xE7;
        if (code is >= 0x5000 and <= 0x52DF) return true;
        return code is >= 0x7700 and <= 0x770F;
    }

    public static ushort? Encode(KeyChord chord)
    {
        ushort modBits = 0;
        if (chord.Modifiers.HasFlag(KeyModifiers.Control)) modBits |= 0x01;
        if (chord.Modifiers.HasFlag(KeyModifiers.Shift)) modBits |= 0x02;
        if (chord.Modifiers.HasFlag(KeyModifiers.Alt)) modBits |= 0x04;
        if (chord.Modifiers.HasFlag(KeyModifiers.Win)) modBits |= 0x08;

        if (ShiftedSymbolToHid.TryGetValue(chord.Key, out byte shiftedHid))
        {
            modBits |= 0x02; // Shifted punctuation requires Shift in HID
            return (ushort)((modBits << 8) | shiftedHid);
        }

        if (!KeyLabelToHidCode.TryGetValue(chord.Key, out byte hidBasic))
            return null;
        return (ushort)((modBits << 8) | hidBasic);
    }

    public static readonly List<QmkPreset> SpecialPresets = BuildSpecialPresets();

    private static List<QmkPreset> BuildSpecialPresets()
    {
        var list = new List<QmkPreset>
        {
            new("Transparent (▽)", "Pass through to lower layer", 0x0001),
            new("None / Disable", "Disable this key completely", 0x0000),
            new("Fn (Win L3)", "Hold to access Windows Fn Layer 3", 0x5223),
            new("Fn (Mac L1)", "Hold to access Mac Fn Layer 1", 0x5221),
            new("MO Layer 4", "Hold to access Custom Layer 4", 0x5224),
            new("TG Layer 4", "Toggle Custom Layer 4 on/off", 0x5264),
            new("Right Alt (Hex)", "Right Alt (triggers Hex Dictation)", 0x00E6),
            new("Caps → Hyper", "Hold for Ctrl+Alt+Shift+Win Hyper, Tap Esc", 0x2F29),
            new("Lock Win (Win+L)", "1-tap Windows Lock Screen", 0x080F),
            new("KeySight HUD", "1-tap Ctrl+Alt+Win+/ KeySight Overlay", 0x0D38),
            new("KeySight Train", "1-tap Ctrl+Alt+Win+L Live Trainer", 0x0D0F),
            new("KeySight X-Ray", "1-tap Ctrl+Alt+Win+X Spatial X-Ray", 0x0D1B),
            new("BeamWin Flyout", "1-tap Ctrl+Alt+B Sonos Beam Center", 0x0505),
            new("WarpKM Flyout", "1-tap Ctrl+Alt+W Dual-Host KVM", 0x051A),
            new("Display Off", "1-tap Ctrl+Alt+0 Turn Off Display", 0x0527),
            new("Win Task View", "Keychron Windows Task View (Win+Tab)", 0x7E08),
            new("Win Explorer", "Keychron Windows Explorer (Win+E)", 0x7E09),
            new("Mute Audio", "Audio Mute / Unmute", 0x00A8),
            new("Volume Up", "Audio Volume Up", 0x00A9),
            new("Volume Down", "Audio Volume Down", 0x00AA),
            new("Play / Pause", "Media Play / Pause", 0x00AE),
            new("Next Track", "Media Next Track", 0x00AB),
            new("Prev Track", "Media Previous Track", 0x00AC),
            new("F13", "Function Key F13", 0x0068),
            new("F14", "Function Key F14", 0x0069),
            new("F15", "Function Key F15", 0x006A),
            new("F19 (Hex Mic)", "Function Key F19 (Hex 2nd Dictation)", 0x006E),
            new("RGB Toggle", "Toggle Backlight On/Off", 0x7820),
            new("RGB Next Mode", "Next Lighting Effect", 0x7821),
            new("Battery Level", "Show Wireless Battery LEDs", 0x7E12)
        };
        for (int idx = 0; idx < 16; idx++)
            list.Add(new($"Macro M{idx}", $"Trigger Firmware Macro M{idx}", (ushort)(0x7700 + idx)));
        return list;
    }

    public static readonly List<Q12PhysicalKey> Q12HeLayout = new()
    {
        // ROW 0 (y = 0)
        new(0, 0, 0.0, 0.0, 1.0, 1.0, "Knob", 0x00A8, 0x00A8, true),
        new(0, 1, 1.0, 0.0, 1.0, 1.0, "F13", 0x0068, 0x0068),
        new(0, 2, 2.0, 0.0, 1.0, 1.0, "F14", 0x0069, 0x0069),
        new(0, 3, 3.0, 0.0, 1.0, 1.0, "F15", 0x006A, 0x006A),
        new(0, 4, 4.5, 0.0, 1.0, 1.0, "Esc", 0x0029, 0x0029),
        new(0, 5, 5.5, 0.0, 1.0, 1.0, "F1", 0x00BE, 0x003A),
        new(0, 6, 6.5, 0.0, 1.0, 1.0, "F2", 0x00BD, 0x003B),
        new(0, 7, 7.5, 0.0, 1.0, 1.0, "F3", 0x7E04, 0x003C),
        new(0, 8, 8.5, 0.0, 1.0, 1.0, "F4", 0x7E05, 0x003D),
        new(0, 9, 9.5, 0.0, 1.0, 1.0, "F5", 0x7828, 0x003E),
        new(0, 10, 10.5, 0.0, 1.0, 1.0, "F6", 0x7827, 0x003F),
        new(0, 11, 11.5, 0.0, 1.0, 1.0, "F7", 0x00AC, 0x0040),
        new(0, 12, 12.5, 0.0, 1.0, 1.0, "F8", 0x00AE, 0x0041),
        new(0, 13, 13.5, 0.0, 1.0, 1.0, "F9", 0x00AB, 0x0042),
        new(0, 14, 14.5, 0.0, 1.0, 1.0, "F10", 0x00A8, 0x0043),
        new(0, 15, 15.5, 0.0, 1.0, 1.0, "F11", 0x00AA, 0x0044),
        new(0, 16, 16.5, 0.0, 1.0, 1.0, "F12", 0x00A9, 0x0045),
        new(0, 17, 17.5, 0.0, 1.0, 1.0, "Del", 0x004C, 0x004C),
        new(0, 18, 18.5, 0.0, 1.0, 1.0, "RGB", 0x7821, 0x7821),

        // ROW 1 (y = 1.15)
        new(1, 0, 0.0, 1.15, 1.0, 1.0, "Num", 0x0053, 0x0053),
        new(1, 1, 1.0, 1.15, 1.0, 1.0, "/", 0x0054, 0x0054),
        new(1, 2, 2.0, 1.15, 1.0, 1.0, "*", 0x0055, 0x0055),
        new(1, 3, 3.0, 1.15, 1.0, 1.0, "-", 0x0056, 0x0056),
        new(1, 4, 4.5, 1.15, 1.0, 1.0, "`", 0x0035, 0x0035),
        new(1, 5, 5.5, 1.15, 1.0, 1.0, "1", 0x001E, 0x001E),
        new(1, 6, 6.5, 1.15, 1.0, 1.0, "2", 0x001F, 0x001F),
        new(1, 7, 7.5, 1.15, 1.0, 1.0, "3", 0x0020, 0x0020),
        new(1, 8, 8.5, 1.15, 1.0, 1.0, "4", 0x0021, 0x0021),
        new(1, 9, 9.5, 1.15, 1.0, 1.0, "5", 0x0022, 0x0022),
        new(1, 10, 10.5, 1.15, 1.0, 1.0, "6", 0x0023, 0x0023),
        new(1, 11, 11.5, 1.15, 1.0, 1.0, "7", 0x0024, 0x0024),
        new(1, 12, 12.5, 1.15, 1.0, 1.0, "8", 0x0025, 0x0025),
        new(1, 13, 13.5, 1.15, 1.0, 1.0, "9", 0x0026, 0x0026),
        new(1, 14, 14.5, 1.15, 1.0, 1.0, "0", 0x0027, 0x0027),
        new(1, 15, 15.5, 1.15, 1.0, 1.0, "-", 0x002D, 0x002D),
        new(1, 16, 16.5, 1.15, 1.0, 1.0, "=", 0x002E, 0x002E),
        new(1, 17, 17.5, 1.15, 2.0, 1.0, "⌫", 0x002A, 0x002A),
        new(1, 18, 19.5, 1.15, 1.0, 1.0, "PgUp", 0x004B, 0x004B),

        // ROW 2 (y = 2.15)
        new(2, 0, 0.0, 2.15, 1.0, 1.0, "7", 0x005F, 0x005F),
        new(2, 1, 1.0, 2.15, 1.0, 1.0, "8", 0x0060, 0x0060),
        new(2, 2, 2.0, 2.15, 1.0, 1.0, "9", 0x0061, 0x0061),
        new(2, 3, 3.0, 2.15, 1.0, 2.0, "+", 0x0057, 0x0057),
        new(2, 4, 4.5, 2.15, 1.5, 1.0, "Tab", 0x002B, 0x002B),
        new(2, 5, 6.0, 2.15, 1.0, 1.0, "Q", 0x0014, 0x0014),
        new(2, 6, 7.0, 2.15, 1.0, 1.0, "W", 0x001A, 0x001A),
        new(2, 7, 8.0, 2.15, 1.0, 1.0, "E", 0x0008, 0x0008),
        new(2, 8, 9.0, 2.15, 1.0, 1.0, "R", 0x0015, 0x0015),
        new(2, 9, 10.0, 2.15, 1.0, 1.0, "T", 0x0017, 0x0017),
        new(2, 10, 11.0, 2.15, 1.0, 1.0, "Y", 0x001C, 0x001C),
        new(2, 11, 12.0, 2.15, 1.0, 1.0, "U", 0x0018, 0x0018),
        new(2, 12, 13.0, 2.15, 1.0, 1.0, "I", 0x000C, 0x000C),
        new(2, 13, 14.0, 2.15, 1.0, 1.0, "O", 0x0012, 0x0012),
        new(2, 14, 15.0, 2.15, 1.0, 1.0, "P", 0x0013, 0x0013),
        new(2, 15, 16.0, 2.15, 1.0, 1.0, "[", 0x002F, 0x002F),
        new(2, 16, 17.0, 2.15, 1.0, 1.0, "]", 0x0030, 0x0030),
        new(2, 17, 18.0, 2.15, 1.5, 1.0, "\\", 0x0031, 0x0031),
        new(2, 18, 19.5, 2.15, 1.0, 1.0, "PgDn", 0x004E, 0x004E),

        // ROW 3 (y = 3.15)
        new(3, 0, 0.0, 3.15, 1.0, 1.0, "4", 0x005C, 0x005C),
        new(3, 1, 1.0, 3.15, 1.0, 1.0, "5", 0x005D, 0x005D),
        new(3, 2, 2.0, 3.15, 1.0, 1.0, "6", 0x005E, 0x005E),
        new(3, 4, 4.5, 3.15, 1.75, 1.0, "Caps", 0x0039, 0x0039),
        new(3, 5, 6.25, 3.15, 1.0, 1.0, "A", 0x0004, 0x0004),
        new(3, 6, 7.25, 3.15, 1.0, 1.0, "S", 0x0016, 0x0016),
        new(3, 7, 8.25, 3.15, 1.0, 1.0, "D", 0x0007, 0x0007),
        new(3, 8, 9.25, 3.15, 1.0, 1.0, "F", 0x0009, 0x0009),
        new(3, 9, 10.25, 3.15, 1.0, 1.0, "G", 0x000A, 0x000A),
        new(3, 10, 11.25, 3.15, 1.0, 1.0, "H", 0x000B, 0x000B),
        new(3, 11, 12.25, 3.15, 1.0, 1.0, "J", 0x000D, 0x000D),
        new(3, 12, 13.25, 3.15, 1.0, 1.0, "K", 0x000E, 0x000E),
        new(3, 13, 14.25, 3.15, 1.0, 1.0, "L", 0x000F, 0x000F),
        new(3, 14, 15.25, 3.15, 1.0, 1.0, ";", 0x0033, 0x0033),
        new(3, 15, 16.25, 3.15, 1.0, 1.0, "'", 0x0034, 0x0034),
        new(3, 16, 17.25, 3.15, 2.25, 1.0, "Enter", 0x0028, 0x0028),
        new(3, 17, 19.5, 3.15, 1.0, 1.0, "Home", 0x004A, 0x004A),

        // ROW 4 (y = 4.15)
        new(4, 0, 0.0, 4.15, 1.0, 1.0, "1", 0x0059, 0x0059),
        new(4, 1, 1.0, 4.15, 1.0, 1.0, "2", 0x005A, 0x005A),
        new(4, 2, 2.0, 4.15, 1.0, 1.0, "3", 0x005B, 0x005B),
        new(4, 3, 3.0, 4.15, 1.0, 2.0, "Ent", 0x0058, 0x0058),
        new(4, 4, 4.5, 4.15, 2.25, 1.0, "LShift", 0x00E1, 0x00E1),
        new(4, 6, 6.75, 4.15, 1.0, 1.0, "Z", 0x001D, 0x001D),
        new(4, 7, 7.75, 4.15, 1.0, 1.0, "X", 0x001B, 0x001B),
        new(4, 8, 8.75, 4.15, 1.0, 1.0, "C", 0x0006, 0x0006),
        new(4, 9, 9.75, 4.15, 1.0, 1.0, "V", 0x0019, 0x0019),
        new(4, 10, 10.75, 4.15, 1.0, 1.0, "B", 0x0005, 0x0005),
        new(4, 11, 11.75, 4.15, 1.0, 1.0, "N", 0x0011, 0x0011),
        new(4, 12, 12.75, 4.15, 1.0, 1.0, "M", 0x0010, 0x0010),
        new(4, 13, 13.75, 4.15, 1.0, 1.0, ",", 0x0036, 0x0036),
        new(4, 14, 14.75, 4.15, 1.0, 1.0, ".", 0x0037, 0x0037),
        new(4, 16, 15.75, 4.15, 1.0, 1.0, "/", 0x0038, 0x0038),
        new(4, 17, 16.75, 4.15, 1.75, 1.0, "RShift", 0x00E5, 0x00E5),
        new(4, 18, 18.5, 4.15, 1.0, 1.0, "↑", 0x0052, 0x0052),

        // ROW 5 (y = 5.15)
        new(5, 1, 0.0, 5.15, 2.0, 1.0, "0", 0x0062, 0x0062),
        new(5, 2, 2.0, 5.15, 1.0, 1.0, ".", 0x0063, 0x0063),
        new(5, 4, 4.5, 5.15, 1.25, 1.0, "LCtrl", 0x00E0, 0x00E0),
        new(5, 5, 5.75, 5.15, 1.25, 1.0, "LWin/Opt", 0x00E2, 0x00E3),
        new(5, 6, 7.0, 5.15, 1.25, 1.0, "LAlt/Cmd", 0x00E3, 0x00E2),
        new(5, 10, 8.25, 5.15, 6.25, 1.0, "Space", 0x002C, 0x002C),
        new(5, 13, 14.5, 5.15, 1.0, 1.0, "RAlt", 0x00E7, 0x00E6),
        new(5, 14, 15.5, 5.15, 1.0, 1.0, "Fn", 0x5221, 0x5223),
        new(5, 15, 16.5, 5.15, 1.0, 1.0, "RCtrl", 0x00E4, 0x00E4),
        new(5, 16, 17.5, 5.15, 1.0, 1.0, "←", 0x0050, 0x0050),
        new(5, 17, 18.5, 5.15, 1.0, 1.0, "↓", 0x0051, 0x0051),
        new(5, 18, 19.5, 5.15, 1.0, 1.0, "→", 0x004F, 0x004F)
    };
}
