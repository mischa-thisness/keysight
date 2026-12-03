using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;

namespace KeySightWin.Models;

[Flags]
public enum KeyModifiers
{
    None = 0,
    Control = 1 << 0,
    Alt = 1 << 1,
    Shift = 1 << 2,
    Win = 1 << 3,
    Hyper3 = Control | Alt | Win,
    Hyper4 = Control | Alt | Shift | Win
}

public static class KeyModifiersExtensions
{
    public static List<string> ToTokens(this KeyModifiers mods)
    {
        var list = new List<string>(4);
        if (mods.HasFlag(KeyModifiers.Control)) list.Add("Ctrl");
        if (mods.HasFlag(KeyModifiers.Alt)) list.Add("Alt");
        if (mods.HasFlag(KeyModifiers.Shift)) list.Add("Shift");
        if (mods.HasFlag(KeyModifiers.Win)) list.Add("Win");
        return list;
    }

    public static int Count(this KeyModifiers mods)
    {
        int c = 0;
        if (mods.HasFlag(KeyModifiers.Control)) c++;
        if (mods.HasFlag(KeyModifiers.Alt)) c++;
        if (mods.HasFlag(KeyModifiers.Shift)) c++;
        if (mods.HasFlag(KeyModifiers.Win)) c++;
        return c;
    }
}

public sealed record KeyChord(KeyModifiers Modifiers, string Key, int? VirtualKey = null)
{
    private static readonly Dictionary<string, int> ShiftedSymbolBaseVk = new(StringComparer.Ordinal)
    {
        ["?"] = 0xBF, // /
        ["+"] = 0xBB, // =
        ["_"] = 0xBD, // -
        ["~"] = 0xC0, // `
        ["!"] = 0x31, // 1
        ["@"] = 0x32, // 2
        ["#"] = 0x33, // 3
        ["|"] = 0xDC  // \
    };

    public List<string> Tokens
    {
        get
        {
            var t = Modifiers.ToTokens();
            if (!string.IsNullOrEmpty(Key)) t.Add(Key);
            return t;
        }
    }

    public string DisplayString => string.Join(" + ", Tokens);

    public string NormalizedKey => $"{(int)Modifiers}:{Key.ToUpperInvariant()}";

    /// <summary>
    /// Matches a live physical keypress (modifiers + VK) against this chord,
    /// including shifted-symbol equivalents such as ? (Shift+/), + (Shift+=), _ (Shift+-), ~ (Shift+`).
    /// </summary>
    public bool Matches(KeyModifiers pressedMods, int pressedVk)
    {
        int expectedVk = VirtualKey ?? KeyCodeMap.VkForLabel(Key) ?? -1;
        if (expectedVk > 0 && pressedMods == Modifiers && pressedVk == expectedVk)
            return true;

        if (ShiftedSymbolBaseVk.TryGetValue(Key, out int baseVk) && pressedVk == baseVk)
        {
            // Match either with Shift added (e.g. Shift+/ for ?) or without Shift for '+' (Ctrl+= zooms in)
            if ((pressedMods == (Modifiers | KeyModifiers.Shift)) || (Key == "+" && pressedMods == Modifiers))
                return true;
        }
        return false;
    }
}

[JsonConverter(typeof(TolerantShortcutSourceConverter))]
public enum ShortcutSource
{
    Curated,
    LiveMenu,
    PowerToys,
    Raycast,
    Hex,
    BeamWin,
    WarpKM,
    SpaceWin,
    DeskLux,
    PixelWin,
    Legion,
    WindowsSystem,
    LiveConfig,
    Keychron,
    UserOverride,
    Custom
}

/// <summary>
/// Writes ShortcutSource as its name (as before) and reads names case-insensitively. A name this build
/// does not know (a source renamed or removed in another release) becomes Custom, so one stale value
/// cannot make the whole state file unreadable.
/// </summary>
public sealed class TolerantShortcutSourceConverter : JsonConverter<ShortcutSource>
{
    public override ShortcutSource Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
            return Parse(reader.GetString());
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int n))
            return Enum.IsDefined(typeof(ShortcutSource), n) ? (ShortcutSource)n : ShortcutSource.Custom;
        reader.Skip();
        return ShortcutSource.Custom;
    }

    public override void Write(Utf8JsonWriter writer, ShortcutSource value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());

    public override ShortcutSource ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Parse(reader.GetString());

    public override void WriteAsPropertyName(Utf8JsonWriter writer, ShortcutSource value, JsonSerializerOptions options) =>
        writer.WritePropertyName(value.ToString());

    private static ShortcutSource Parse(string? raw) =>
        !string.IsNullOrWhiteSpace(raw) && !char.IsDigit(raw.Trim()[0]) && raw.Trim()[0] != '-'
        && Enum.TryParse(raw.Trim(), ignoreCase: true, out ShortcutSource parsed) && Enum.IsDefined(parsed)
            ? parsed
            : ShortcutSource.Custom;
}

public static class ShortcutSourceExtensions
{
    public static string BadgeLabel(this ShortcutSource src) => src switch
    {
        ShortcutSource.Curated => "App",
        ShortcutSource.LiveMenu => "Menu",
        ShortcutSource.PowerToys => "PowerToys",
        ShortcutSource.Raycast => "Raycast",
        ShortcutSource.Hex => "Hex",
        ShortcutSource.BeamWin => "Beam",
        ShortcutSource.WarpKM => "WarpKM",
        ShortcutSource.SpaceWin => "SpaceWin",
        ShortcutSource.DeskLux => "DeskLux",
        ShortcutSource.PixelWin => "PixelWin",
        ShortcutSource.Legion => "Legion",
        ShortcutSource.WindowsSystem => "Win11",
        ShortcutSource.LiveConfig => "Synced",
        ShortcutSource.Keychron => "Q12 HE",
        ShortcutSource.UserOverride => "Rebound",
        ShortcutSource.Custom => "Custom",
        _ => "App"
    };

    public static string AccentHex(this ShortcutSource src) => src switch
    {
        ShortcutSource.Curated => "#73AEFF",
        ShortcutSource.LiveMenu => "#5CD9AD",
        ShortcutSource.PowerToys => "#B87AFF",
        ShortcutSource.Raycast => "#FF6363",
        ShortcutSource.Hex => "#FF70A8",
        ShortcutSource.BeamWin => "#FFB84D",
        ShortcutSource.WarpKM => "#58F2C8",
        ShortcutSource.SpaceWin => "#38D9F5",
        ShortcutSource.DeskLux => "#FFD166",
        ShortcutSource.PixelWin => "#64D2FF",
        ShortcutSource.Legion => "#4CC2FF",
        ShortcutSource.WindowsSystem => "#8FC7FA",
        ShortcutSource.LiveConfig => "#52E6C7",
        ShortcutSource.Keychron => "#C59BFF",
        ShortcutSource.UserOverride => "#FAD152",
        ShortcutSource.Custom => "#F294EB",
        _ => "#73AEFF"
    };
}

public sealed class AppProfile
{
    public string Id { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string ShortName { get; init; } = "";
    public string Glyph { get; init; } = "⌨";
    public bool IsGlobalLayer { get; init; }
    public List<string> ProcessNames { get; init; } = new();
    public string AccentHex { get; init; } = "#6BA8FF";
    public string Summary { get; init; } = "";

    public bool MatchesProcess(string procName)
    {
        if (string.IsNullOrWhiteSpace(procName)) return false;
        string clean = procName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? procName[..^4] : procName;
        return ProcessNames.Any(p => string.Equals(p, clean, StringComparison.OrdinalIgnoreCase))
            || string.Equals(Id, clean, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class ShortcutItem
{
    private List<string> _tokens = new();
    private string[]? _cachedTokenSnapshot;
    private List<KeyChord>? _cachedChords;

    public string Id { get; set; } = "";
    public string AppId { get; set; } = "";
    public string AppName { get; set; } = "";
    public string Category { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public List<string> Tokens
    {
        get => _tokens;
        set
        {
            _tokens = value ?? new();
            _cachedChords = null;
            _cachedTokenSnapshot = null;
        }
    }
    public List<string> DefaultTokens { get; set; } = new();
    public ShortcutSource Source { get; set; } = ShortcutSource.Curated;
    public bool Essential { get; set; }
    public bool IsGlobal { get; set; }
    public List<string>? MenuPath { get; set; }
    public string? UiaAutomationId { get; set; }
    /// <summary>
    /// Where a rebind writer finds this item's entry in the owning app's config file (for Windows Terminal:
    /// <c>id:&lt;action id&gt;</c> or <c>command:&lt;command JSON&gt;</c>). Set by the live config parser; not persisted.
    /// </summary>
    [JsonIgnore]
    public string? RebindTarget { get; set; }
    public List<string> Keywords { get; set; } = new();
    public bool IsDisabledOnSystem { get; set; }
    public bool IsOverridden { get; set; }
    public bool IsCustom { get; set; }
    public string? ConflictNote { get; set; }

    [JsonIgnore]
    public List<KeyChord> PlayableChords
    {
        get
        {
            if (_cachedChords != null && _cachedTokenSnapshot != null && _cachedTokenSnapshot.Length == _tokens.Count)
            {
                bool same = true;
                for (int i = 0; i < _tokens.Count; i++)
                {
                    if (!string.Equals(_cachedTokenSnapshot[i], _tokens[i], StringComparison.Ordinal))
                    {
                        same = false;
                        break;
                    }
                }
                if (same) return _cachedChords;
            }
            _cachedTokenSnapshot = _tokens.ToArray();
            _cachedChords = KeyCodeMap.ParseChords(_tokens);
            return _cachedChords;
        }
    }

    [JsonIgnore]
    public string KeyString => string.Join(" ", _tokens);

    public bool MatchesHeldModifiers(KeyModifiers held)
    {
        if (held == KeyModifiers.None) return false;
        foreach (var chord in PlayableChords)
        {
            if (chord.Modifiers == held) return true;
        }
        return false;
    }

    public ShortcutItem Clone() => new()
    {
        Id = Id,
        AppId = AppId,
        AppName = AppName,
        Category = Category,
        Title = Title,
        Description = Description,
        Tokens = new List<string>(Tokens),
        DefaultTokens = DefaultTokens.Count > 0 ? new List<string>(DefaultTokens) : new List<string>(Tokens),
        Source = Source,
        Essential = Essential,
        IsGlobal = IsGlobal,
        MenuPath = MenuPath != null ? new List<string>(MenuPath) : null,
        UiaAutomationId = UiaAutomationId,
        RebindTarget = RebindTarget,
        Keywords = new List<string>(Keywords),
        IsDisabledOnSystem = IsDisabledOnSystem,
        IsOverridden = IsOverridden,
        IsCustom = IsCustom,
        ConflictNote = ConflictNote
    };
}

public sealed class SM2CardState
{
    public int Repetitions { get; set; }
    public double IntervalDays { get; set; }
    public double EaseFactor { get; set; } = 2.5;
    public DateTime NextReviewUtc { get; set; } = DateTime.MinValue;
    public int Streak { get; set; }
    public int TotalCorrect { get; set; }
    public int TotalWrong { get; set; }
    public int RealWorldUses { get; set; }
    public int MouseMisses { get; set; }
    public DateTime? LastUsedUtc { get; set; }
    /// <summary>When the mouse coach last counted a miss; passive usage data expires after
    /// <see cref="KeySightWin.Engine.PersistenceStore.UsageRetentionDays"/> days.</summary>
    public DateTime? LastMissUtc { get; set; }
    public double? AverageReactionMs { get; set; }

    public void RecordDrill(int quality, double? reactionMs = null)
    {
        int q = Math.Clamp(quality, 0, 5);
        if (q >= 3)
        {
            TotalCorrect++;
            Streak++;
            IntervalDays = Repetitions switch
            {
                0 => 1,
                1 => 4,
                _ => Math.Max(1, Math.Round(IntervalDays * EaseFactor))
            };
            Repetitions++;
        }
        else
        {
            TotalWrong++;
            Streak = 0;
            Repetitions = 0;
            IntervalDays = 0.25;
        }

        double delta = 0.1 - (5 - q) * (0.08 + (5 - q) * 0.02);
        EaseFactor = Math.Max(1.3, EaseFactor + delta);
        NextReviewUtc = DateTime.UtcNow.AddDays(IntervalDays);

        if (reactionMs.HasValue)
        {
            AverageReactionMs = AverageReactionMs.HasValue
                ? AverageReactionMs.Value * 0.7 + reactionMs.Value * 0.3
                : reactionMs.Value;
        }
    }

    public void RecordRealWorldUse()
    {
        RealWorldUses++;
        Streak++;
        LastUsedUtc = DateTime.UtcNow;
    }

    public void RecordMouseMiss()
    {
        MouseMisses++;
        Streak = 0;
        NextReviewUtc = DateTime.UtcNow;
        LastMissUtc = DateTime.UtcNow;
    }

    [JsonIgnore]
    public bool IsDue => NextReviewUtc <= DateTime.UtcNow;

    [JsonIgnore]
    public double MasteryScore
    {
        get
        {
            double weighted = RealWorldUses * 0.22 + TotalCorrect * 0.20 + Streak * 0.12 - MouseMisses * 0.15;
            return Math.Clamp(weighted, 0.0, 1.0);
        }
    }
}

public enum HudScope
{
    ActiveApp,
    ActivePlus,
    GlobalOnly,
    LiveMenus,
    AllApps,
    Practicing,
    Missed,
    AuditConflicts
}

public static class HudScopeExtensions
{
    public static string Label(this HudScope scope) => scope switch
    {
        HudScope.ActiveApp => "Current App",
        HudScope.ActivePlus => "App + Global",
        HudScope.GlobalOnly => "Global Layers",
        HudScope.LiveMenus => "Live UI/Menus",
        HudScope.AllApps => "All Apps",
        HudScope.Practicing => "Practicing ★",
        HudScope.Missed => "Mouse Misses",
        HudScope.AuditConflicts => "Audit & Conflicts",
        _ => "App + Global"
    };
}

public enum TrainerTab
{
    LiveArena,
    SpeedQuiz,
    GuidedTours,
    Analytics
}

public enum CoachToastKind
{
    MouseCoach,
    KeystrokeEcho,
    MasteryUnlocked,
    Info
}

public sealed record CoachToast(
    CoachToastKind Kind,
    string Title,
    string Subtitle,
    List<string> Tokens,
    string AppName,
    string? Badge = null);

public sealed record XRayBadge(
    string Id,
    ShortcutItem Shortcut,
    Rect ScreenRect,
    string ControlTitle);

public sealed record GuidedTour(
    string Id,
    string Title,
    string Subtitle,
    string Glyph,
    string AccentHex,
    List<string> ShortcutIds);

public sealed record RunningAppInfo(
    string ProcessName,
    string DisplayName,
    int Pid,
    IntPtr MainWindowHandle);

public sealed record HotkeyAuditEntry(
    string Chord,
    string Owner,
    string Status,
    string Scope,
    string Notes,
    bool IsConflict);

public sealed class KeySightSettings
{
    public bool HoldLeftCtrlPeekEnabled { get; set; } = true;
    public double HoldLeftCtrlDelay { get; set; } = 0.55;
    public bool HoldLeftAltPeekEnabled { get; set; } = true;
    public double HoldLeftAltDelay { get; set; } = 0.65;
    public bool LiveModifierRibbonEnabled { get; set; } = true;
    public bool MouseToShortcutCoachEnabled { get; set; } = true;
    public bool KeystrokeEchoEnabled { get; set; } = true;
    public bool KeystrokeEchoOnlyKnownShortcuts { get; set; } = true;
    public bool PinnedStripVisible { get; set; } = false;
    public bool PinnedStripClickThrough { get; set; } = false;
    public bool ShowGlobalLayersInPeek { get; set; } = true;
    public bool HideMasteredInHud { get; set; } = false;
    public bool OnlyEssentialsInPeek { get; set; } = false;
    public double HudOpacity { get; set; } = 0.94;
    public int AutoMasterAfterUses { get; set; } = 5;
    public bool LaunchAtLogin { get; set; } = false;
    public string DefaultScope { get; set; } = nameof(HudScope.ActivePlus);
}

public sealed class PersistedState : IJsonOnDeserializing
{
    /// <summary>Version of the state.json layout this build writes. Raise it together with a step in
    /// <c>PersistenceStore.Migrate</c> whenever a field changes meaning.</summary>
    /// Version 2: live keybindings.json items have content-derived ids (see <c>LiveKeybindingIds</c>).
    public const int CurrentSchemaVersion = 2;

    /// <summary>Files written before this field existed have the version 1 layout.</summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>A file without SchemaVersion predates versioning: it has the version 1 layout, whatever
    /// <see cref="CurrentSchemaVersion"/> is by now, so <c>PersistenceStore.Migrate</c> still upgrades it.
    /// A SchemaVersion present in the file replaces this value.</summary>
    void IJsonOnDeserializing.OnDeserializing() => SchemaVersion = 1;

    public List<string> PinnedIds { get; set; } = new()
    {
        "agy.prev_next_conversation",
        "agy.search_conversations",
        "agy.toggle_side_panel",
        "pt.fancyzones_editor",
        "win.virtual_desktop_switch",
        "beam.toggle_flyout",
        "wkm.toggle_flyout",
        "sys.display_off"
    };
    public List<string> MasteredIds { get; set; } = new();
    public Dictionary<string, List<string>> Overrides { get; set; } = new();
    public List<ShortcutItem> CustomShortcuts { get; set; } = new();
    public Dictionary<string, SM2CardState> Cards { get; set; } = new();
    public KeySightSettings Settings { get; set; } = new();
    public int TotalShortcutsUsedLive { get; set; }
    public int TotalMouseMissesCaught { get; set; }
    public int DailyStreakDays { get; set; } = 1;
    public string LastActiveDay { get; set; } = "";

    /// <summary>Counts the local day of <paramref name="localNow"/> as active. Called whenever a drill or a
    /// real-world use is recorded (never at load, so launching alone is not activity), which also rolls the
    /// streak over at midnight in an instance that runs for days. True when the streak or day changed.</summary>
    public bool RecordActivityDay(DateTime localNow)
    {
        string today = localNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        if (LastActiveDay == today) return false;
        string yesterday = localNow.AddDays(-1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        DailyStreakDays = LastActiveDay == yesterday ? Math.Max(1, DailyStreakDays) + 1 : 1;
        LastActiveDay = today;
        return true;
    }

    /// <summary>Set when a version 1 file is upgraded: overrides, cards and pins of live keybindings.json items
    /// still use positional ids and are moved to the stable ids after the next live config parse.</summary>
    public bool PendingLiveIdMigration { get; set; }
}
