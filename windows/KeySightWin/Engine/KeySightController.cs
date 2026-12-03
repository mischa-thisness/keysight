using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using KeySightWin.Catalog;
using KeySightWin.Models;
using KeySightWin.Services;

namespace KeySightWin.Engine;

/// <summary>
/// Central brain of KeySightWin — exact 1:1 parity with macOS KeySightController.swift.
/// Uses Win32 SetWinEventHook(EVENT_SYSTEM_FOREGROUND) for zero-polling foreground tracking,
/// merges curated + live configs + live UI Automation menus + live Keychron Q12 HE EEPROM,
/// orchestrates HUD/Peek/Trainer/X-Ray/Strip/Toast/Ribbon overlays, SM-2 spaced repetition,
/// Mouse-to-Shortcut coaching, Keystroke Echo, and Named Pipe CLI commands.
/// </summary>
public sealed class KeySightController : IDisposable
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

    private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

    private readonly Dispatcher _dispatcher;
    private readonly WinEventDelegate _fgDelegate;
    private IntPtr _fgHook = IntPtr.Zero;
    private readonly int _selfPid = Environment.ProcessId;
    private readonly Random _rng = new();

    public PersistenceStore Persistence { get; }
    public LiveConfigParser LiveParser { get; } = new();
    public UiAutomationScraper UiaScraper { get; } = new();
    public XRayInspector XRay { get; } = new();
    public EventMonitorEngine EventEngine { get; } = new();
    public KeychronHidEngine KeychronEngine { get; } = new();
    public ShortcutRebindEngine RebindEngine { get; } = new();
    private ConfigFileWatcher? _configWatcher;
    /// <summary>Last live config parse; RebuildCatalog() merges it without touching the disk.</summary>
    private LiveParseResult _lastLive = new();

    // Active Foreground App State (last non-KeySight window)
    // Neutral until the first real app is captured (KeySight itself may be foreground at launch).
    public string ActiveAppProcess { get; private set; } = "";
    public string ActiveAppName { get; private set; } = "No active app";
    public IntPtr ActiveWindowHwnd { get; private set; } = IntPtr.Zero;
    public int ActiveAppPid { get; private set; }
    public List<RunningAppInfo> RunningApps { get; private set; } = new();

    // Live Merged Data
    public List<ShortcutItem> CuratedAndConfigShortcuts { get; private set; } = new();
    public List<ShortcutItem> LiveMenuShortcuts { get; private set; } = new();
    public List<ShortcutItem> KeychronFirmwareShortcuts { get; private set; } = new();
    public KeychronFirmwareSnapshot? KeychronSnapshot { get; private set; }
    public List<string> SyncedConfigSources { get; private set; } = new();
    public List<HotkeyAuditEntry> AuditEntries { get; private set; } = new();
    public string PowerToysSummary { get; private set; } = "";
    public string LastLiveSyncEvent { get; private set; } = "Initial sync";

    // Overlay & UI State
    public bool IsHudVisible { get; set; }
    public bool IsHudPeekMode { get; set; }
    public HudScope HudScope { get; set; } = HudScope.ActivePlus;
    public string? SelectedAppFilterId { get; set; }
    public string SelectedCategory { get; set; } = "All";
    public string SearchQuery { get; set; } = "";

    // Ambient Overlays
    public CoachToast? ActiveToast { get; private set; }
    public KeyModifiers HeldModifiers { get; private set; } = KeyModifiers.None;
    public bool IsXRayActive { get; private set; }
    public List<XRayBadge> XRayBadges { get; private set; } = new();
    public bool IsPinnedStripVisible { get; private set; }

    // Trainer State
    public bool IsTrainerOpen { get; set; }
    public TrainerTab ActiveTrainerTab { get; set; } = TrainerTab.LiveArena;
    public string TrainerScopeAppId { get; set; } = "__ACTIVE__";
    public GuidedTour? ActiveTour { get; set; }
    public int TourIndex { get; set; }
    public ShortcutItem? CurrentDrillItem { get; private set; }
    public List<ShortcutItem> DrillChoices { get; private set; } = new();
    public string? QuizPickedId { get; private set; }
    public int ArenaHintLevel { get; set; }
    public List<string> ArenaLastWrongTokens { get; private set; } = new();
    public string? ArenaCorrectBanner { get; private set; }
    public int ArenaSessionRight { get; private set; }
    public int ArenaSessionTotal { get; private set; }
    public int ArenaSessionStreak { get; private set; }
    public KeyModifiers TrainerLivePressedMods { get; private set; }
    private DateTime _cardPresentedAt = DateTime.UtcNow;

    public PersistedState State { get; private set; }

    // UI Callbacks (wired by OverlayWindowManager)
    public event Action? StateChanged;
    public event Action<KeyModifiers>? TrainerModifiersChanged;
    public event Action<double>? HudOpacityChanged;
    public event Action<bool /* activateForSearch */>? ShowHudRequested;
    public event Action? HideHudRequested;
    public event Action? ShowTrainerRequested;
    public event Action? HideTrainerRequested;
    public event Action? ShowXRayRequested;
    public event Action? HideXRayRequested;
    public event Action<bool>? PinnedStripVisibilityChanged;
    public event Action<bool>? PinnedStripClickThroughChanged;
    public event Action<ShortcutItem?>? ShowKeychronStudioRequested;
    public event Action? ShowSettingsRequested;
    public event Action<ShortcutItem?>? ShowEditorRequested;
    public event Action<CoachToast?>? ToastChanged;
    public event Action<KeyModifiers>? RibbonChanged;
    public event Action? TrayNeedsUpdate;

    private readonly DispatcherTimer _toastTimer;
    private DispatcherTimer? _saveDebounceTimer;
    private Dictionary<(KeyModifiers Mods, int Vk), ShortcutItem> _liveChordIndex = new();
    private long _lastEchoToastTicks;

    /// <param name="persistence">State store to use; the default is %LOCALAPPDATA%\KeySightWin\state.json. The
    /// self-test passes one in a throwaway folder.</param>
    /// <param name="parseLiveConfigs">False builds the catalog from the curated catalog and saved state only, without
    /// reading this machine's app configs (the self-test, so its result does not depend on what is installed).</param>
    /// <param name="captureForeground">False leaves the active app neutral instead of adopting the window in front.</param>
    public KeySightController(Dispatcher dispatcher, bool startLiveHooks = true, bool includeInitialWin32Probes = true,
        PersistenceStore? persistence = null, bool parseLiveConfigs = true, bool captureForeground = true)
    {
        _dispatcher = dispatcher;
        Persistence = persistence ?? new PersistenceStore();
        _fgDelegate = OnForegroundChanged;
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.0) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ActiveToast = null;
            ToastChanged?.Invoke(null);
        };

        State = Persistence.Load();
        IsPinnedStripVisible = State.Settings.PinnedStripVisible;
        if (Enum.TryParse<HudScope>(State.Settings.DefaultScope, out var saved))
            HudScope = saved;

        // Once, synchronously, so the catalog is complete at launch; every later parse runs off the UI thread.
        ApplyLiveResult(parseLiveConfigs ? LiveParser.ParseAll(includeInitialWin32Probes) : new LiveParseResult());
        RefreshRunningApps();
        if (captureForeground) CaptureCurrentForegroundApp();
        SyncSettingsToEventEngine();

        KeychronEngine.SnapshotUpdated += OnKeychronSnapshotUpdated;

        if (startLiveHooks)
        {
            WireEventEngine();
            _fgHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero,
                _fgDelegate, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            EventEngine.Start();
            KeychronEngine.StartOneShotSync();
            _configWatcher = new ConfigFileWatcher(src =>
            {
                // Config files never change what UI Automation scrapes from app menus, so the UIA cache stays.
                _ = ReloadLiveConfigAsync(includeWin32Probes: false, reason: src);
            });
            _configWatcher.Start();
        }
    }

    private readonly HoldPeekOrdering _peekOrdering = new();

    private void WireEventEngine()
    {
        // All three are raised on input threads and only BeginInvoke here; _peekOrdering (UI thread) puts them
        // back in order when Start and End/Pin reach the dispatcher swapped.
        EventEngine.HoldPeekStarted += (trigger, seq) => _dispatcher.BeginInvoke(() =>
        {
            var action = _peekOrdering.OnStarted(seq);
            if (action == HoldPeekAction.Ignore) return;
            ShowPeekHud(trigger);
            if (action == HoldPeekAction.ShowPinned) PinPeekHud();
        });
        EventEngine.HoldPeekEnded += seq => _dispatcher.BeginInvoke(() =>
        {
            if (_peekOrdering.OnEnded(seq) && IsHudPeekMode) HideHud();
        });
        EventEngine.PinPeekRequested += seq => _dispatcher.BeginInvoke(() =>
        {
            if (_peekOrdering.OnPinned(seq)) PinPeekHud();
        });
        EventEngine.HeldModifiersChanged += mods => _dispatcher.BeginInvoke(() =>
        {
            HeldModifiers = mods;
            if (mods == KeyModifiers.None || IsHudVisible || IsTrainerOpen)
                RibbonChanged?.Invoke(KeyModifiers.None);
            else
                RibbonChanged?.Invoke(mods);
        });
        EventEngine.LiveKeyChordPressed += (mods, vk) => _dispatcher.BeginInvoke(() => HandleRealWorldKeyChord(mods, vk));
        EventEngine.MouseClickedPoint += (x, y) => HandleMouseClickForCoachBackground(x, y);
        EventEngine.LiveModifierStateChanged += mods => _dispatcher.BeginInvoke(() =>
        {
            TrainerLivePressedMods = mods;
            TrainerModifiersChanged?.Invoke(mods);
        });
        EventEngine.TrainerKeyCaptured += (mods, vk) =>
        {
            // Swallow only while a drill card is waiting for an answer and the trainer window is foreground.
            // With an empty deck or the success banner showing, keys reach the trainer window normally.
            if (!IsTrainerOpen || ActiveTrainerTab != TrainerTab.LiveArena) return false;
            if (CurrentDrillItem == null || ArenaCorrectBanner != null) return false;
            if (!EventEngine.IsCaptureWindowForeground()) return false;
            _dispatcher.BeginInvoke(() => HandleTrainerPhysicalKey(mods, vk));
            return true; // Safely swallow key so dangerous chords never fire!
        };
    }

    public void SyncSettingsToEventEngine()
    {
        EventEngine.HoldLeftCtrlEnabled = State.Settings.HoldLeftCtrlPeekEnabled;
        EventEngine.HoldLeftCtrlDelaySec = State.Settings.HoldLeftCtrlDelay;
        EventEngine.HoldLeftAltEnabled = State.Settings.HoldLeftAltPeekEnabled;
        EventEngine.HoldLeftAltDelaySec = State.Settings.HoldLeftAltDelay;
        EventEngine.LiveModifierRibbonEnabled = State.Settings.LiveModifierRibbonEnabled;
        EventEngine.MouseCoachEnabled = State.Settings.MouseToShortcutCoachEnabled;
    }

    private void OnForegroundChanged(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero) return;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if ((int)pid == _selfPid || pid == 0) return;
        if (IsXRayActive) HideXRay();
        CaptureWindowInfo(hwnd, (int)pid);
    }

    public void CaptureCurrentForegroundApp()
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if ((int)pid == _selfPid || pid == 0) return;
        CaptureWindowInfo(hwnd, (int)pid);
    }

    private void CaptureWindowInfo(IntPtr hwnd, int pid)
    {
        if (hwnd == ActiveWindowHwnd && pid == ActiveAppPid) return;
        try
        {
            using var proc = Process.GetProcessById(pid);
            string procName = proc.ProcessName;
            var prof = CuratedCatalog.ProfileForProcess(procName);
            string dispName = prof?.DisplayName ?? procName;

            ActiveAppProcess = procName;
            ActiveAppName = dispName;
            ActiveAppPid = pid;
            ActiveWindowHwnd = hwnd;

            // Keep typing 100% stutter-free: never trigger a 420-node UIA walk on background window switches
            // (which wakes Chromium/Electron Accessibility in Chrome & Antigravity). Scrape UIA strictly on-demand
            // when HUD / Peek / X-Ray is opened!
            LiveMenuShortcuts = new();
            RebuildLiveChordIndex();

            if (IsHudVisible || IsTrainerOpen || IsPinnedStripVisible || IsXRayActive)
                NotifyChanged();
        }
        catch { }
    }

    public void RefreshRunningApps()
    {
        RunningApps = ScanRunningAppsSnapshot();
    }

    public void RefreshRunningAppsAsync()
    {
        _ = Task.Run(ScanRunningAppsSnapshot).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully)
            {
                _dispatcher.BeginInvoke(() =>
                {
                    RunningApps = t.Result;
                    if (IsHudVisible) NotifyChanged();
                });
            }
        });
    }

    private List<RunningAppInfo> ScanRunningAppsSnapshot()
    {
        var list = new List<RunningAppInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == _selfPid || p.MainWindowHandle == IntPtr.Zero || string.IsNullOrWhiteSpace(p.MainWindowTitle))
                        continue;
                    if (!seen.Add(p.ProcessName)) continue;
                    var prof = CuratedCatalog.ProfileForProcess(p.ProcessName);
                    list.Add(new RunningAppInfo(p.ProcessName, prof?.ShortName ?? p.ProcessName, p.Id, p.MainWindowHandle));
                }
                catch { }
                finally { p.Dispose(); }
            }
        }
        catch { }
        return list.OrderBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public void InspectRunningApp(RunningAppInfo app)
    {
        ActiveAppProcess = app.ProcessName;
        var prof = CuratedCatalog.ProfileForProcess(app.ProcessName);
        ActiveAppName = prof?.DisplayName ?? app.DisplayName;
        ActiveAppPid = app.Pid;
        ActiveWindowHwnd = app.MainWindowHandle;
        SelectedCategory = "All";
        RebuildLiveChordIndex();
        RefreshLiveMenusForActiveApp(force: true);
        NotifyChanged();
    }

    /// <summary>
    /// Re-parses the live config sources on a worker thread (cached per source, so unchanged files are not re-read;
    /// RegisterHotKey occupancy probes only when asked) and applies the result on the UI thread.
    /// The returned task completes after the catalog has been rebuilt.
    /// </summary>
    public async Task ReloadLiveConfigAsync(bool includeWin32Probes, string? reason = null)
    {
        var parser = LiveParser;
        var live = await Task.Run(() => parser.ParseAll(includeWin32Probes)).ConfigureAwait(false);
        await _dispatcher.InvokeAsync(() =>
        {
            ApplyLiveResult(live);
            if (reason != null) LastLiveSyncEvent = $"Live synced {reason}";
            NotifyChanged();
        });
    }

    /// <summary>Adopts a parse result and rebuilds the merged catalog from it (UI thread).</summary>
    public void ApplyLiveResult(LiveParseResult live)
    {
        _lastLive = live;
        if (State.PendingLiveIdMigration)
        {
            // Once after upgrading a version 1 state.json: move entries off the old positional live ids.
            LiveKeybindingIds.RemapLegacyIds(State, live.LegacyLiveIds);
            State.PendingLiveIdMigration = false;
            SaveState();
        }
        RebuildCatalog();
    }

    /// <summary>
    /// Rebuilds the merged catalog (curated + last live parse + overrides + firmware + custom) without re-reading any
    /// config file. Use ReloadLiveConfigAsync to pick up config changes.
    /// </summary>
    public void RebuildCatalog()
    {
        var live = _lastLive;
        var sources = new List<string>(live.SyncedSources);
        if (KeychronSnapshot != null && !sources.Contains("Keychron Q12 HE EEPROM"))
            sources.Add("Keychron Q12 HE EEPROM");
        SyncedConfigSources = sources;
        PowerToysSummary = live.PowerToysSummary;

        var merged = new List<ShortcutItem>();
        var existingIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in CuratedCatalog.AllShortcuts)
        {
            var item = raw.Clone();
            if (live.TokenOverrides.TryGetValue(item.Id, out var tokOv)) item.Tokens = new List<string>(tokOv);
            if (live.DescriptionOverrides.TryGetValue(item.Id, out var descOv)) item.Description = descOv;
            if (live.DisabledIds.Contains(item.Id)) item.IsDisabledOnSystem = true;
            if (State.Overrides.TryGetValue(item.Id, out var userOv) && userOv.Count > 0)
            {
                item.Tokens = new List<string>(userOv);
                item.IsOverridden = true;
            }
            existingIds.Add(item.Id);
            merged.Add(item);
        }

        foreach (var rawExtra in live.ExtraShortcuts)
        {
            if (existingIds.Contains(rawExtra.Id)) continue;
            var extra = rawExtra.Clone();
            if (State.Overrides.TryGetValue(extra.Id, out var userOv) && userOv.Count > 0)
            {
                extra.Tokens = new List<string>(userOv);
                extra.IsOverridden = true;
            }
            existingIds.Add(extra.Id);
            merged.Add(extra);
        }

        merged.AddRange(KeychronFirmwareShortcuts);
        merged.AddRange(State.CustomShortcuts);
        CuratedAndConfigShortcuts = merged;

        // Combine Win32/config audit entries with full cross-layer conflict detection across ALL active global shortcuts
        var audits = new List<HotkeyAuditEntry>(live.AuditEntries.Where(a => a.Status is not ("CONFLICT" or "DUPLICATE")));
        audits.AddRange(LiveConfigParser.DetectLogicalConflicts(merged));
        AuditEntries = audits;

        RebuildLiveChordIndex();
    }

    private void RebuildLiveChordIndex()
    {
        var idx = new Dictionary<(KeyModifiers Mods, int Vk), ShortcutItem>();
        // US-ANSI fallback, used only when the active keyboard layout cannot be read.
        var shiftedToBase = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["?"] = 0xBF, ["+"] = 0xBB, ["_"] = 0xBD, ["~"] = 0xC0,
            ["!"] = 0x31, ["@"] = 0x32, ["#"] = 0x33, ["|"] = 0xDC
        };
        IntPtr hkl = KeyboardLayoutMap.ForegroundLayout();
        var pool = MergeDistinct(ShortcutsForActiveApp(), GlobalLayerShortcuts());
        foreach (var item in pool)
        {
            if (item.IsDisabledOnSystem) continue;
            foreach (var chord in item.PlayableChords)
            {
                // Punctuation keys (? / + [ ...) are mapped through the active layout, so the index holds the
                // key the user really presses for that character rather than its US-ANSI position.
                if (KeyboardLayoutMap.TryResolveCharacter(chord.Key, hkl, out int layoutVk, out int shiftState))
                {
                    if ((shiftState & (KeyboardLayoutMap.CtrlBit | KeyboardLayoutMap.AltBit)) != 0)
                        continue; // This layout types the character with AltGr: pressing it is text, never a shortcut.
                    var layoutMods = chord.Modifiers;
                    if ((shiftState & KeyboardLayoutMap.ShiftBit) != 0)
                    {
                        // '+' also matches without Shift (Ctrl+= zooms in), as KeyChord.Matches allows.
                        if (chord.Key == "+" && EventMonitorEngine.IsShortcutCandidate(layoutMods, layoutVk))
                            idx.TryAdd((layoutMods, layoutVk), item);
                        layoutMods |= KeyModifiers.Shift;
                    }
                    if (EventMonitorEngine.IsShortcutCandidate(layoutMods, layoutVk))
                        idx.TryAdd((layoutMods, layoutVk), item);
                    continue;
                }

                if (chord.VirtualKey.HasValue && EventMonitorEngine.IsShortcutCandidate(chord.Modifiers, chord.VirtualKey.Value))
                    idx.TryAdd((chord.Modifiers, chord.VirtualKey.Value), item);

                if (hkl == IntPtr.Zero && shiftedToBase.TryGetValue(chord.Key, out int baseVk) && !chord.Modifiers.HasFlag(KeyModifiers.Shift))
                {
                    var shiftedMods = chord.Modifiers | KeyModifiers.Shift;
                    if (EventMonitorEngine.IsShortcutCandidate(shiftedMods, baseVk))
                        idx.TryAdd((shiftedMods, baseVk), item);
                }
            }
        }
        _liveChordIndex = idx;
    }

    public ShortcutItem? LookupLiveChord(KeyModifiers mods, int vk) =>
        _liveChordIndex.TryGetValue((mods, vk), out var item) ? item : null;

    private void OnKeychronSnapshotUpdated(KeychronFirmwareSnapshot? snap, bool changed)
    {
        _dispatcher.BeginInvoke(() =>
        {
            KeychronSnapshot = snap;
            if (snap != null)
            {
                KeychronFirmwareShortcuts = KeychronHidEngine.BuildFirmwareShortcuts(snap);
                RebuildCatalog();
                if (changed)
                {
                    LastLiveSyncEvent = "Keychron Q12 HE firmware updated";
                    ShowToast(new CoachToast(CoachToastKind.Info, $"{snap.ProductName} Firmware Synced",
                        $"Live VIA v{snap.ViaProtocolVersion} ({snap.LayerCount} layers) reflected in KeySightWin.",
                        new() { "Q12 HE", $"VIA v{snap.ViaProtocolVersion}" }, snap.ProductName, "Live EEPROM"), 3.2);
                }
            }
            else
            {
                KeychronFirmwareShortcuts = new();
                RebuildCatalog();
            }
            NotifyChanged();
            TrayNeedsUpdate?.Invoke();
        });
    }

    public void RefreshLiveMenusForActiveApp(bool force = false)
    {
        IntPtr hwnd = ActiveWindowHwnd;
        string appId = CanonicalActiveAppId;
        string appName = ActiveAppName;
        if (hwnd == IntPtr.Zero) { LiveMenuShortcuts = new(); return; }

        _ = Task.Run(() =>
        {
            var scraped = UiaScraper.ScrapeWindowControls(hwnd, appId, appName, force);
            _dispatcher.BeginInvoke(() =>
            {
                if (ActiveWindowHwnd == hwnd)
                {
                    LiveMenuShortcuts = scraped;
                    RebuildLiveChordIndex();
                    NotifyChanged();
                }
            });
        });
    }

    public string CanonicalActiveAppId =>
        CuratedCatalog.ProfileForProcess(ActiveAppProcess)?.Id ?? ActiveAppProcess;

    public List<ShortcutItem> ShortcutsForActiveApp()
    {
        string targetId = CanonicalActiveAppId;
        var baseList = CuratedAndConfigShortcuts
            .Where(s => string.Equals(s.AppId, targetId, StringComparison.OrdinalIgnoreCase))
            .Select(s => s.Clone())
            .ToList();

        var remaining = new List<ShortcutItem>(LiveMenuShortcuts);
        for (int i = 0; i < baseList.Count; i++)
        {
            string sig = baseList[i].KeyString.ToLowerInvariant();
            int matchIdx = remaining.FindIndex(r =>
                r.KeyString.Equals(sig, StringComparison.OrdinalIgnoreCase)
                || r.Title.Equals(baseList[i].Title, StringComparison.OrdinalIgnoreCase));
            if (matchIdx >= 0)
            {
                var matched = remaining[matchIdx];
                remaining.RemoveAt(matchIdx);
                if (baseList[i].MenuPath == null && matched.MenuPath != null)
                {
                    baseList[i].MenuPath = matched.MenuPath;
                    baseList[i].UiaAutomationId = matched.UiaAutomationId;
                }
            }
        }

        if (string.Equals(targetId, "WindowsTerminal", StringComparison.OrdinalIgnoreCase))
            baseList.AddRange(CuratedAndConfigShortcuts.Where(s => s.AppId == "antigravity-cli"));

        baseList.AddRange(remaining);
        return baseList;
    }

    public List<ShortcutItem> GlobalLayerShortcuts() =>
        CuratedAndConfigShortcuts.Where(s => s.IsGlobal).ToList();

    public List<ShortcutItem> AllKnownShortcuts()
    {
        var map = new Dictionary<string, ShortcutItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in CuratedAndConfigShortcuts) map[item.Id] = item;
        foreach (var item in LiveMenuShortcuts) map.TryAdd(item.Id, item);
        return map.Values.ToList();
    }

    public List<ShortcutItem> FilteredHudShortcuts()
    {
        string q = SearchQuery.Trim().ToLowerInvariant();
        List<ShortcutItem> pool;

        if (!string.IsNullOrEmpty(q) && HudScope is not (HudScope.LiveMenus or HudScope.Practicing or HudScope.Missed or HudScope.AuditConflicts))
        {
            pool = ShortcutsForActiveApp();
            pool.AddRange(CuratedAndConfigShortcuts.Where(s => !s.AppId.Equals(CanonicalActiveAppId, StringComparison.OrdinalIgnoreCase)));
        }
        else
        {
            pool = HudScope switch
            {
                HudScope.ActiveApp => ShortcutsForActiveApp(),
                HudScope.ActivePlus => MergeDistinct(ShortcutsForActiveApp(), GlobalLayerShortcuts()),
                HudScope.GlobalOnly => GlobalLayerShortcuts(),
                HudScope.LiveMenus => new List<ShortcutItem>(LiveMenuShortcuts),
                HudScope.AllApps => string.IsNullOrEmpty(SelectedAppFilterId)
                    ? MergeDistinct(ShortcutsForActiveApp(), CuratedAndConfigShortcuts)
                    : CuratedAndConfigShortcuts.Where(s => s.AppId.Equals(SelectedAppFilterId, StringComparison.OrdinalIgnoreCase)).ToList(),
                HudScope.Practicing => AllKnownShortcuts().Where(s => State.PinnedIds.Contains(s.Id)).ToList(),
                HudScope.Missed => AllKnownShortcuts()
                    .Where(s => State.Cards.TryGetValue(s.Id, out var c) && c.MouseMisses > 0)
                    .OrderByDescending(s => State.Cards[s.Id].MouseMisses)
                    .ToList(),
                HudScope.AuditConflicts => BuildAuditShortcuts(),
                _ => ShortcutsForActiveApp()
            };
        }

        // Deduplicate preserving order
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        pool = pool.Where(s => seen.Add(s.Id)).ToList();

        if (State.Settings.HideMasteredInHud && string.IsNullOrEmpty(q) && HudScope is not (HudScope.Missed or HudScope.AuditConflicts))
        {
            var mSet = new HashSet<string>(State.MasteredIds, StringComparer.OrdinalIgnoreCase);
            pool = pool.Where(s => !mSet.Contains(s.Id)).ToList();
        }
        if (IsHudPeekMode && State.Settings.OnlyEssentialsInPeek && string.IsNullOrEmpty(q))
            pool = pool.Where(s => s.Essential).ToList();

        if (!string.Equals(SelectedCategory, "All", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(q))
            pool = pool.Where(s => s.Category.Equals(SelectedCategory, StringComparison.OrdinalIgnoreCase)
                                || s.AppName.Equals(SelectedCategory, StringComparison.OrdinalIgnoreCase)).ToList();

        if (!string.IsNullOrEmpty(q))
        {
            var terms = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return pool
                .Select(item => (Item: item, Score: MatchScore(item, q, terms)))
                .Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score)
                .ThenByDescending(x => x.Item.AppId.Equals(CanonicalActiveAppId, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(x => x.Item.Essential)
                .Select(x => x.Item)
                .ToList();
        }

        return pool;
    }

    public List<ShortcutItem> BuildAuditShortcuts()
    {
        return AuditEntries.Select((a, idx) =>
        {
            var parsed = KeyCodeMap.ParseStringChordToTokens(a.Chord);
            return new ShortcutItem
            {
                Id = $"audit.{idx}",
                AppId = "layer.audit",
                AppName = a.Owner,
                Category = a.IsConflict ? "Conflicts & Gaps" : (a.Status.StartsWith("FREE") ? "Available Hotkeys" : "Active Global Claims"),
                Title = $"{a.Owner} [{a.Status}]",
                Description = $"{a.Scope} — {a.Notes}",
                Tokens = parsed.Count > 0 ? parsed : new() { a.Chord },
                Source = a.IsConflict ? ShortcutSource.Raycast : ShortcutSource.LiveConfig,
                Essential = a.IsConflict,
                IsDisabledOnSystem = a.Status.Contains("OFF", StringComparison.OrdinalIgnoreCase),
                ConflictNote = a.IsConflict ? a.Status : null,
                Keywords = new() { "audit", a.Owner.ToLowerInvariant(), a.Status.ToLowerInvariant(), a.Chord.ToLowerInvariant() }
            };
        }).ToList();
    }

    private static List<ShortcutItem> MergeDistinct(IEnumerable<ShortcutItem> a, IEnumerable<ShortcutItem> b)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var outList = new List<ShortcutItem>();
        foreach (var x in a) if (seen.Add(x.Id)) outList.Add(x);
        foreach (var x in b) if (seen.Add(x.Id)) outList.Add(x);
        return outList;
    }

    private int MatchScore(ShortcutItem item, string query, string[] terms)
    {
        string titleL = item.Title.ToLowerInvariant();
        string descL = item.Description.ToLowerInvariant();
        string appL = item.AppName.ToLowerInvariant();
        string catL = item.Category.ToLowerInvariant();
        string keysL = item.KeyString.ToLowerInvariant();
        string kwL = string.Join(" ", item.Keywords).ToLowerInvariant();
        string hay = $"{titleL} {descL} {appL} {catL} {keysL} {kwL}";

        foreach (var t in terms)
            if (!hay.Contains(t)) return 0;

        int score = 10;
        if (titleL == query) score += 120;
        else if (titleL.StartsWith(query)) score += 80;
        else if (titleL.Contains(query)) score += 50;
        if (appL.Contains(query)) score += 35;
        if (kwL.Contains(query)) score += 30;
        if (keysL.Contains(query)) score += 25;
        if (descL.Contains(query)) score += 15;
        if (item.AppId.Equals(CanonicalActiveAppId, StringComparison.OrdinalIgnoreCase)) score += 20;
        if (item.Essential) score += 8;
        return score;
    }

    public List<ShortcutItem> ShortcutsMatchingHeldModifiers(KeyModifiers mods)
    {
        if (mods == KeyModifiers.None) return new();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var outList = new List<ShortcutItem>();
        foreach (var item in ShortcutsForActiveApp().Concat(GlobalLayerShortcuts()))
        {
            if (seen.Add(item.Id) && item.MatchesHeldModifiers(mods))
                outList.Add(item);
        }
        return outList;
    }

    // MARK: - Overlay Commands

    public void ToggleHud(bool forceOpen = false, HudScope? scope = null, string? initialQuery = null)
    {
        if (scope.HasValue) { HudScope = scope.Value; SelectedCategory = "All"; }
        if (initialQuery != null) SearchQuery = initialQuery;

        if (IsHudVisible && !IsHudPeekMode && !forceOpen)
        {
            HideHud();
        }
        else
        {
            CaptureCurrentForegroundApp();
            IsHudPeekMode = false;
            IsHudVisible = true;
            RefreshRunningAppsAsync();
            RefreshLiveMenusForActiveApp(force: false);
            NotifyChanged();
            ShowHudRequested?.Invoke(true);
        }
    }

    public void ShowPeekHud(HoldPeekTrigger trigger)
    {
        CaptureCurrentForegroundApp();
        IsHudPeekMode = true;
        SearchQuery = "";
        SelectedCategory = "All";
        HudScope = trigger == HoldPeekTrigger.LeftControl
            ? (State.Settings.ShowGlobalLayersInPeek ? HudScope.ActivePlus : HudScope.ActiveApp)
            : HudScope.GlobalOnly;
        IsHudVisible = true;
        RefreshLiveMenusForActiveApp(force: false);
        NotifyChanged();
        ShowHudRequested?.Invoke(false);
    }

    public void HideHud()
    {
        IsHudVisible = false;
        IsHudPeekMode = false;
        HideHudRequested?.Invoke();
        NotifyChanged();
    }

    public void PinPeekHud()
    {
        IsHudPeekMode = false;
        NotifyChanged();
        ShowHudRequested?.Invoke(true);
    }

    public void OpenTrainer(TrainerTab tab = TrainerTab.LiveArena, GuidedTour? tour = null)
    {
        HideHud();
        if (tour != null)
        {
            ActiveTour = tour;
            TourIndex = 0;
            ActiveTrainerTab = TrainerTab.LiveArena;
        }
        else
        {
            ActiveTour = null;
            ActiveTrainerTab = tab;
        }
        IsTrainerOpen = true;
        // Capture is armed by the trainer window's Activated handler once it is really foreground. Arming it
        // here, before Show()/Activate(), would swallow keys typed in other apps if activation is refused.
        SyncTrainerCapture();
        PickNextDrillCard();
        ShowTrainerRequested?.Invoke();
        NotifyChanged();
    }

    public void SetTrainerTab(TrainerTab tab)
    {
        if (tab != TrainerTab.LiveArena) ActiveTour = null;
        bool tabChanged = ActiveTrainerTab != tab;
        ActiveTrainerTab = tab;
        SyncTrainerCapture();
        if (tabChanged && tab is TrainerTab.LiveArena or TrainerTab.SpeedQuiz) PickNextDrillCard();
        NotifyChanged();
    }

    /// Arms Live Arena key capture only while the trainer is open on the Live Arena tab and its window is foreground.
    public void SyncTrainerCapture()
    {
        EventEngine.IsTrainerCapturing = IsTrainerOpen && ActiveTrainerTab == TrainerTab.LiveArena
            && EventEngine.IsCaptureWindowForeground();
    }

    public void CloseTrainer()
    {
        IsTrainerOpen = false;
        EventEngine.IsTrainerCapturing = false;
        TrainerLivePressedMods = KeyModifiers.None;
        HideTrainerRequested?.Invoke();
        NotifyChanged();
    }

    public void ToggleXRay()
    {
        if (IsXRayActive) { HideXRay(); return; }
        CaptureCurrentForegroundApp();
        IntPtr hwnd = ActiveWindowHwnd;
        var pool = MergeDistinct(ShortcutsForActiveApp(), GlobalLayerShortcuts());
        _ = Task.Run(() =>
        {
            var badges = XRay.InspectWindow(hwnd, pool);
            _dispatcher.BeginInvoke(() =>
            {
                XRayBadges = badges;
                IsXRayActive = true;
                ShowXRayRequested?.Invoke();
                NotifyChanged();
            });
        });
    }

    public void HideXRay()
    {
        IsXRayActive = false;
        XRayBadges = new();
        HideXRayRequested?.Invoke();
        NotifyChanged();
    }

    public void TogglePinnedStrip()
    {
        IsPinnedStripVisible = !IsPinnedStripVisible;
        State.Settings.PinnedStripVisible = IsPinnedStripVisible;
        SaveState();
        PinnedStripVisibilityChanged?.Invoke(IsPinnedStripVisible);
        NotifyChanged();
    }

    public void OpenKeychronStudio(ShortcutItem? preselect = null)
    {
        HideHud();
        ShowKeychronStudioRequested?.Invoke(preselect);
    }

    public void OpenSettings() => ShowSettingsRequested?.Invoke();
    public void OpenEditor(ShortcutItem? existing) => ShowEditorRequested?.Invoke(existing);

    public void ExecuteShortcut(ShortcutItem item)
    {
        if (ActiveWindowHwnd == IntPtr.Zero) return;
        IntPtr hwnd = ActiveWindowHwnd;
        HideHud();
        _ = Task.Run(() => UiaScraper.ExecuteControl(hwnd, item));
    }

    // MARK: - Pin / Master / Edit / Custom Mutations

    public bool IsPinned(string id) => State.PinnedIds.Contains(id);
    public bool IsMastered(string id) => State.MasteredIds.Contains(id);

    public void TogglePin(string id)
    {
        if (!State.PinnedIds.Remove(id)) State.PinnedIds.Add(id);
        SaveState();
        NotifyChanged();
    }

    public void ToggleMastered(string id)
    {
        if (!State.MasteredIds.Remove(id)) State.MasteredIds.Add(id);
        SaveState();
        NotifyChanged();
    }

    public (bool Ok, string Message) SaveRebind(ShortcutItem item, List<string> tokens, bool applyToSystem)
    {
        if (tokens.Count == 0) return (false, "No keys specified.");
        (bool Ok, string Message) res = (true, "Updated in KeySightWin overlay.");
        if (applyToSystem)
            res = RebindEngine.ApplyRealRebind(item, tokens);

        if (res.Ok)
        {
            if (item.IsCustom)
            {
                var found = State.CustomShortcuts.FirstOrDefault(c => c.Id == item.Id);
                if (found != null)
                {
                    found.Tokens = new List<string>(tokens);
                    KeySightSharedConfig.UpsertSharedCustomShortcut(found, State.CustomShortcuts);
                }
            }
            else
            {
                State.Overrides[item.Id] = new List<string>(tokens);
            }
            RebuildCatalog();
            SaveState();
            LastLiveSyncEvent = $"Rebound {item.Title}";
            ShowToast(new CoachToast(CoachToastKind.Info, $"Shortcut Rebound: {item.Title}",
                res.Message, tokens, item.AppName, applyToSystem ? "Applied Live" : "Overlay"), 3.4);
            NotifyChanged();
        }
        return res;
    }

    public void UpdateCustomShortcut(string id, string appId, string appName, string category, string title, string description, List<string> tokens, bool isGlobal)
    {
        var found = State.CustomShortcuts.FirstOrDefault(c => c.Id == id);
        if (found == null) return;
        found.AppId = appId;
        found.AppName = appName;
        found.Category = string.IsNullOrWhiteSpace(category) ? "Custom" : category;
        found.Title = title;
        found.Description = string.IsNullOrWhiteSpace(description) ? "Custom user shortcut." : description;
        found.Tokens = new List<string>(tokens);
        found.IsGlobal = isGlobal;
        KeySightSharedConfig.UpsertSharedCustomShortcut(found, State.CustomShortcuts);
        RebuildCatalog();
        SaveState();
        NotifyChanged();
    }

    public void ResetOverride(string id)
    {
        var existing = CuratedAndConfigShortcuts.FirstOrDefault(s => s.Id == id);
        if (existing != null) RebindEngine.ResetRealRebind(existing);
        State.Overrides.Remove(id);
        RebuildCatalog();
        SaveState();
        NotifyChanged();
    }

    public void AddCustomShortcut(string appId, string appName, string category, string title, string description, List<string> tokens, bool isGlobal)
    {
        var item = new ShortcutItem
        {
            Id = $"custom.{Guid.NewGuid().ToString("N")[..8]}",
            AppId = appId,
            AppName = appName,
            Category = string.IsNullOrWhiteSpace(category) ? "Custom" : category,
            Title = title,
            Description = string.IsNullOrWhiteSpace(description) ? "Custom user shortcut." : description,
            Tokens = new List<string>(tokens),
            DefaultTokens = new List<string>(tokens),
            Source = ShortcutSource.Custom,
            IsGlobal = isGlobal,
            IsCustom = true,
            Keywords = new() { title.ToLowerInvariant(), appName.ToLowerInvariant(), "custom" }
        };
        State.CustomShortcuts.Add(item);
        KeySightSharedConfig.UpsertSharedCustomShortcut(item, State.CustomShortcuts);
        RebuildCatalog();
        SaveState();
        NotifyChanged();
    }

    public void DeleteCustomShortcut(string id)
    {
        State.CustomShortcuts.RemoveAll(c => c.Id == id);
        // custom_shortcuts.json is what keysight_reload and the next launch read; keep it in step with the UI.
        KeySightSharedConfig.DeleteSharedCustomShortcut(id, State.CustomShortcuts);
        State.PinnedIds.Remove(id);
        State.MasteredIds.Remove(id);
        State.Cards.Remove(id);
        RebuildCatalog();
        SaveState();
        NotifyChanged();
    }

    public void UpdateSettings(Action<KeySightSettings> mutate)
    {
        double prevOpacity = State.Settings.HudOpacity;
        mutate(State.Settings);
        SyncSettingsToEventEngine();
        if (State.Settings.PinnedStripVisible != IsPinnedStripVisible)
        {
            IsPinnedStripVisible = State.Settings.PinnedStripVisible;
            PinnedStripVisibilityChanged?.Invoke(IsPinnedStripVisible);
        }
        PinnedStripClickThroughChanged?.Invoke(State.Settings.PinnedStripClickThrough);
        if (Math.Abs(State.Settings.HudOpacity - prevOpacity) > 0.001)
            HudOpacityChanged?.Invoke(State.Settings.HudOpacity);
        ScheduleSaveState();
        NotifyChanged();
    }

    // MARK: - Interactive Trainer & SM-2 Spaced Repetition

    public List<ShortcutItem> TrainerPool()
    {
        if (ActiveTour != null)
        {
            var map = AllKnownShortcuts().ToDictionary(s => s.Id, s => s, StringComparer.OrdinalIgnoreCase);
            return ActiveTour.ShortcutIds.Where(map.ContainsKey).Select(id => map[id]).ToList();
        }

        List<ShortcutItem> baseList = TrainerScopeAppId switch
        {
            "__ACTIVE__" => MergeDistinct(ShortcutsForActiveApp(), GlobalLayerShortcuts()),
            "__ALL__" => new List<ShortcutItem>(CuratedAndConfigShortcuts),
            "__MISSED__" => AllKnownShortcuts().Where(s => State.Cards.TryGetValue(s.Id, out var c) && c.MouseMisses > 0).ToList(),
            "__PINNED__" => AllKnownShortcuts().Where(s => State.PinnedIds.Contains(s.Id)).ToList(),
            _ => CuratedAndConfigShortcuts.Where(s => s.AppId.Equals(TrainerScopeAppId, StringComparison.OrdinalIgnoreCase)).ToList()
        };

        if (baseList.Count == 0) baseList = MergeDistinct(ShortcutsForActiveApp(), GlobalLayerShortcuts());
        if (ActiveTrainerTab == TrainerTab.LiveArena)
        {
            var playable = baseList.Where(s => s.PlayableChords.Count > 0).ToList();
            if (playable.Count > 0) return playable;
        }
        return baseList;
    }

    public void PickNextDrillCard()
    {
        ArenaHintLevel = 0;
        ArenaLastWrongTokens = new();
        ArenaCorrectBanner = null;
        QuizPickedId = null;
        _cardPresentedAt = DateTime.UtcNow;

        var pool = TrainerPool();
        if (pool.Count == 0) { CurrentDrillItem = null; DrillChoices = new(); NotifyChanged(); return; }

        ShortcutItem chosen;
        if (ActiveTour != null)
        {
            chosen = pool[TourIndex % pool.Count];
        }
        else
        {
            var mSet = new HashSet<string>(State.MasteredIds, StringComparer.OrdinalIgnoreCase);
            var pSet = new HashSet<string>(State.PinnedIds, StringComparer.OrdinalIgnoreCase);
            var ranked = pool.Where(s => s.Id != CurrentDrillItem?.Id)
                .OrderByDescending(s =>
                {
                    var c = State.Cards.TryGetValue(s.Id, out var st) ? st : new SM2CardState();
                    return c.MouseMisses * 40 + (c.IsDue ? 20 : 0) + (pSet.Contains(s.Id) ? 18 : 0) + (!mSet.Contains(s.Id) ? 12 : 0) + (s.Essential ? 6 : 0);
                })
                .Take(6)
                .ToList();
            chosen = ranked.Count > 0 ? ranked[_rng.Next(ranked.Count)] : pool[_rng.Next(pool.Count)];
        }

        CurrentDrillItem = chosen;
        var distractors = new List<ShortcutItem>();
        foreach (var cand in pool.OrderBy(_ => _rng.Next()))
        {
            if (cand.Id == chosen.Id || cand.KeyString == chosen.KeyString) continue;
            if (distractors.Any(d => d.KeyString == cand.KeyString)) continue;
            distractors.Add(cand);
            if (distractors.Count == 3) break;
        }
        DrillChoices = new List<ShortcutItem>(distractors) { chosen }.OrderBy(_ => _rng.Next()).ToList();
        NotifyChanged();
    }

    private void AdvanceTourIfCompleted()
    {
        if (ActiveTour == null) return;
        TourIndex++;
        int count = Math.Max(1, TrainerPool().Count);
        if (TourIndex >= count)
        {
            var doneTour = ActiveTour;
            ActiveTour = null;
            TourIndex = 0;
            ShowToast(new CoachToast(CoachToastKind.MasteryUnlocked, $"Tour Completed: {doneTour.Title}!",
                $"Practiced all {count} shortcuts.", new() { "★", "DONE" }, "KeySightWin", "Tour ✓"), 4.0);
        }
    }

    public void HandleTrainerPhysicalKey(KeyModifiers mods, int vk)
    {
        if (!IsTrainerOpen || ActiveTrainerTab != TrainerTab.LiveArena || CurrentDrillItem == null) return;
        if (ArenaCorrectBanner != null) return;

        // Plain Esc -> reveal progressive hint (unless target itself is Esc!)
        if (mods == KeyModifiers.None && vk == 0x1B && CurrentDrillItem.PlayableChords.All(c => c.VirtualKey != 0x1B || c.Modifiers != KeyModifiers.None))
        {
            if (ArenaHintLevel < 2)
            {
                ArenaHintLevel++;
                NotifyChanged();
            }
            else
            {
                // Skip: in a Guided Tour the card is chosen by TourIndex, so move past it first.
                AdvanceTourIfCompleted();
                PickNextDrillCard();
            }
            return;
        }

        string keyLbl = KeyCodeMap.LabelForVk(vk);
        var pressedChord = new KeyChord(mods, keyLbl, vk);
        bool matched = CurrentDrillItem.PlayableChords.Any(c => c.Matches(mods, vk));

        double reactionMs = (DateTime.UtcNow - _cardPresentedAt).TotalMilliseconds;
        if (!State.Cards.TryGetValue(CurrentDrillItem.Id, out var card))
        {
            card = new SM2CardState();
            State.Cards[CurrentDrillItem.Id] = card;
        }

        if (matched)
        {
            int quality = ArenaHintLevel == 0 ? (reactionMs < 2500 ? 5 : 4) : (ArenaHintLevel == 1 ? 3 : 2);
            card.RecordDrill(quality, reactionMs);
            NoteActivityDay();
            ArenaSessionRight++;
            ArenaSessionTotal++;
            ArenaSessionStreak++;
            ArenaLastWrongTokens = new();
            ArenaCorrectBanner = $"Nailed it in {reactionMs / 1000.0:F1}s! (Streak {ArenaSessionStreak})";
            if (CheckAutoMaster(CurrentDrillItem, card))
            {
                ShowToast(new CoachToast(CoachToastKind.MasteryUnlocked, $"Mastered: {CurrentDrillItem.Title}",
                    "3× clean recall streak achieved!", CurrentDrillItem.Tokens, CurrentDrillItem.AppName, "Mastered ✓"), 3.2);
            }
            ScheduleSaveState();
            NotifyChanged();

            var capturedId = CurrentDrillItem.Id;
            _ = Task.Delay(760).ContinueWith(_ => _dispatcher.BeginInvoke(() =>
            {
                if (IsTrainerOpen && CurrentDrillItem?.Id == capturedId)
                {
                    AdvanceTourIfCompleted();
                    PickNextDrillCard();
                }
            }));
        }
        else
        {
            card.RecordDrill(1, reactionMs);
            NoteActivityDay();
            ArenaSessionTotal++;
            ArenaSessionStreak = 0;
            ArenaLastWrongTokens = pressedChord.Tokens;
            ScheduleSaveState();
            NotifyChanged();
        }
    }

    public void SubmitQuizChoice(ShortcutItem choice)
    {
        if (CurrentDrillItem == null || QuizPickedId != null) return;
        QuizPickedId = choice.Id;
        bool ok = choice.Id == CurrentDrillItem.Id;
        if (!State.Cards.TryGetValue(CurrentDrillItem.Id, out var card))
        {
            card = new SM2CardState();
            State.Cards[CurrentDrillItem.Id] = card;
        }
        card.RecordDrill(ok ? 4 : 1, (DateTime.UtcNow - _cardPresentedAt).TotalMilliseconds);
        NoteActivityDay();
        ArenaSessionTotal++;
        if (ok) { ArenaSessionRight++; ArenaSessionStreak++; }
        else ArenaSessionStreak = 0;
        if (ok && CheckAutoMaster(CurrentDrillItem, card))
        {
            ShowToast(new CoachToast(CoachToastKind.MasteryUnlocked, $"Mastered: {CurrentDrillItem.Title}",
                "3× clean recall streak achieved!", CurrentDrillItem.Tokens, CurrentDrillItem.AppName, "Mastered ✓"), 3.2);
        }
        ScheduleSaveState();
        NotifyChanged();
    }

    public void MarkArenaSelfConfirm(bool knewIt)
    {
        if (CurrentDrillItem == null) return;
        if (!State.Cards.TryGetValue(CurrentDrillItem.Id, out var card))
        {
            card = new SM2CardState();
            State.Cards[CurrentDrillItem.Id] = card;
        }
        card.RecordDrill(knewIt ? 4 : 1);
        NoteActivityDay();
        ArenaSessionTotal++;
        if (knewIt)
        {
            ArenaSessionRight++;
            ArenaSessionStreak++;
            if (CheckAutoMaster(CurrentDrillItem, card))
            {
                ShowToast(new CoachToast(CoachToastKind.MasteryUnlocked, $"Mastered: {CurrentDrillItem.Title}",
                    "3× clean recall streak achieved!", CurrentDrillItem.Tokens, CurrentDrillItem.AppName, "Mastered ✓"), 3.2);
            }
            AdvanceTourIfCompleted();
        }
        else
        {
            ArenaSessionStreak = 0;
        }
        ScheduleSaveState();
        PickNextDrillCard();
    }

    // MARK: - Real-World Passive Usage Tracker & Mouse-to-Shortcut Coach

    private void HandleRealWorldKeyChord(KeyModifiers mods, int vk)
    {
        if (IsHudVisible || IsTrainerOpen) return;
        if (!EventMonitorEngine.IsShortcutCandidate(mods, vk)) return;

        // O(1) pre-indexed lookup (zero cloning, zero ParseChords, skips all disabled shortcuts!)
        if (!_liveChordIndex.TryGetValue((mods, vk), out var match) || match.IsDisabledOnSystem)
        {
            if (State.Settings.KeystrokeEchoEnabled && !State.Settings.KeystrokeEchoOnlyKnownShortcuts)
            {
                long now = Environment.TickCount64;
                if (now - _lastEchoToastTicks >= 600)
                {
                    _lastEchoToastTicks = now;
                    var toks = new List<string>(mods.ToTokens()) { KeyCodeMap.LabelForVk(vk) };
                    ShowToast(new CoachToast(CoachToastKind.KeystrokeEcho, string.Join(" + ", toks),
                        $"Unmapped chord pressed in {ActiveAppName}", toks, ActiveAppName, "Key Echo"), 1.8);
                }
            }
            return;
        }

        if (!State.Cards.TryGetValue(match.Id, out var card))
        {
            card = new SM2CardState();
            State.Cards[match.Id] = card;
        }
        card.RecordRealWorldUse();
        NoteActivityDay();
        State.TotalShortcutsUsedLive++;
        bool wasAlreadyMastered = IsMastered(match.Id);
        bool graduated = CheckAutoMaster(match, card, fromLiveUse: true);
        ScheduleSaveState();

        if (graduated)
        {
            _lastEchoToastTicks = Environment.TickCount64;
            ShowToast(new CoachToast(CoachToastKind.MasteryUnlocked, $"Mastered: {match.Title}",
                $"Used {card.RealWorldUses}× live in {match.AppName}!", match.Tokens, match.AppName, "Mastered ★"), 3.2);
        }
        else if (State.Settings.KeystrokeEchoEnabled && !wasAlreadyMastered)
        {
            long now = Environment.TickCount64;
            if (now - _lastEchoToastTicks >= 600)
            {
                _lastEchoToastTicks = now;
                ShowToast(new CoachToast(CoachToastKind.KeystrokeEcho, match.Title,
                    match.Description, match.Tokens, match.AppName, $"{card.RealWorldUses}×"), 2.0);
            }
        }
    }

    private void HandleMouseClickForCoachBackground(int x, int y)
    {
        if (IsHudVisible || IsTrainerOpen) return;
        var hit = UiaScraper.InspectElementAtPoint(x, y);
        if (hit == null) return;
        var (name, accel, ct) = hit.Value;
        if (ct is not ("Button" or "MenuItem" or "SplitButton" or "TabItem")) return;

        _dispatcher.BeginInvoke(() =>
        {
            if (IsHudVisible || IsTrainerOpen) return;
            var pool = MergeDistinct(ShortcutsForActiveApp(), GlobalLayerShortcuts());
            ShortcutItem? match = null;

            if (!string.IsNullOrEmpty(accel))
            {
                string norm = string.Join(" ", KeyCodeMap.ParseStringChordToTokens(accel));
                match = pool.FirstOrDefault(s => s.KeyString.Equals(norm, StringComparison.OrdinalIgnoreCase));
            }
            if (match == null && name.Length >= 3)
            {
                string low = name.ToLowerInvariant();
                match = pool.FirstOrDefault(s =>
                    s.Title.Equals(name, StringComparison.OrdinalIgnoreCase)
                    || (s.MenuPath is { Count: > 0 } && s.MenuPath[^1].Equals(name, StringComparison.OrdinalIgnoreCase))
                    || (low.Length >= 5 && s.Title.ToLowerInvariant().Contains(low)));
            }
            if (match == null || match.Tokens.Count == 0) return;

            if (!State.Cards.TryGetValue(match.Id, out var card))
            {
                card = new SM2CardState();
                State.Cards[match.Id] = card;
            }
            card.RecordMouseMiss();
            State.TotalMouseMissesCaught++;
            ScheduleSaveState();
            ShowToast(new CoachToast(CoachToastKind.MouseCoach, $"Shortcut Tip: {match.Title}",
                $"You clicked \"{name}\" — try pressing this chord next time!", match.Tokens, match.AppName, $"Miss #{card.MouseMisses}"), 3.6);
            if (IsHudVisible || IsTrainerOpen) NotifyChanged();
        });
    }

    /// Live use masters after the user's auto_master_after_uses setting; drills master after a 3x clean recall
    /// streak. Kept apart (as on macOS) because live use also bumps Streak, which would otherwise master every
    /// shortcut after 3 presses whatever the setting says.
    private bool CheckAutoMaster(ShortcutItem item, SM2CardState card, bool fromLiveUse = false)
    {
        if (State.MasteredIds.Contains(item.Id)) return false;
        if (ShouldAutoMaster(card, State.Settings.AutoMasterAfterUses, fromLiveUse))
        {
            State.MasteredIds.Add(item.Id);
            return true;
        }
        return false;
    }

    internal static bool ShouldAutoMaster(SM2CardState card, int autoMasterAfterUses, bool fromLiveUse)
        => fromLiveUse ? card.RealWorldUses >= autoMasterAfterUses : card.Streak >= 3;

    public void ShowToast(CoachToast toast, double durationSec = 3.0)
    {
        ActiveToast = toast;
        ToastChanged?.Invoke(toast);
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(durationSec);
        _toastTimer.Start();
    }

    /// Drills and real-world uses are what count as an active day (see PersistedState.RecordActivityDay);
    /// every caller saves state right after.
    private void NoteActivityDay() => State.RecordActivityDay(DateTime.Now);

    public void ScheduleSaveState()
    {
        if (_saveDebounceTimer == null)
        {
            _saveDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            _saveDebounceTimer.Tick += (_, _) =>
            {
                _saveDebounceTimer.Stop();
                PersistenceStore.ApplyUsageRetention(State, DateTime.UtcNow);
                string json = Persistence.SerializeState(State);
                // Numbered now, on the UI thread: if a newer SaveState() reaches disk first, this write is skipped.
                long version = Persistence.ReserveStateVersion();
                _ = Task.Run(() => Persistence.SaveRawJson(json, version));
            };
        }
        _saveDebounceTimer.Stop();
        _saveDebounceTimer.Start();
    }

    public void SaveState()
    {
        _saveDebounceTimer?.Stop();
        PersistenceStore.ApplyUsageRetention(State, DateTime.UtcNow);
        Persistence.Save(State);
    }
    private void NotifyChanged() => StateChanged?.Invoke();

    // MARK: - Named Pipe CLI Command Handler

    public Task<string> HandleIpcCommandAsync(string raw)
    {
        var tcs = new TaskCompletionSource<string>();
        _dispatcher.BeginInvoke(() =>
        {
            try
            {
                var parts = raw.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                string verb = parts.Length > 0 ? parts[0].ToLowerInvariant() : "toggle";
                string arg = parts.Length > 1 ? parts[1].Trim() : "";

                switch (verb)
                {
                    case "toggle": ToggleHud(); tcs.SetResult("{\"ok\":true,\"action\":\"toggle\"}"); break;
                    case "show": ToggleHud(forceOpen: true); tcs.SetResult("{\"ok\":true,\"action\":\"show\"}"); break;
                    case "hide": HideHud(); tcs.SetResult("{\"ok\":true,\"action\":\"hide\"}"); break;
                    case "search": ToggleHud(forceOpen: true, scope: HudScope.AllApps, initialQuery: arg); tcs.SetResult($"{{\"ok\":true,\"query\":{JsonSerializer.Serialize(arg)}}}"); break;
                    case "train": OpenTrainer(TrainerTab.LiveArena); tcs.SetResult("{\"ok\":true,\"action\":\"train\"}"); break;
                    case "quiz": OpenTrainer(TrainerTab.SpeedQuiz); tcs.SetResult("{\"ok\":true,\"action\":\"quiz\"}"); break;
                    case "tours": OpenTrainer(TrainerTab.GuidedTours); tcs.SetResult("{\"ok\":true,\"action\":\"tours\"}"); break;
                    case "xray": ToggleXRay(); tcs.SetResult("{\"ok\":true,\"action\":\"xray\"}"); break;
                    case "strip": TogglePinnedStrip(); tcs.SetResult($"{{\"ok\":true,\"strip_visible\":{IsPinnedStripVisible.ToString().ToLowerInvariant()}}}"); break;
                    case "keychron": OpenKeychronStudio(); tcs.SetResult("{\"ok\":true,\"action\":\"keychron\"}"); break;
                    case "settings": OpenSettings(); tcs.SetResult("{\"ok\":true,\"action\":\"settings\"}"); break;
                    case "refresh":
                        RefreshRunningApps();
                        _ = KeychronEngine.RefreshAsync(notifyIfUnchanged: true);
                        RefreshLiveMenusForActiveApp(force: true);
                        ReloadLiveConfigAsync(includeWin32Probes: true, reason: "manual refresh").ContinueWith(_ =>
                            _dispatcher.BeginInvoke(() =>
                                tcs.TrySetResult($"{{\"ok\":true,\"shortcuts\":{CuratedAndConfigShortcuts.Count}}}")),
                            TaskScheduler.Default);
                        break;
                    case "audit":
                    case "conflicts":
                        ReloadLiveConfigAsync(includeWin32Probes: true).ContinueWith(_ =>
                            _dispatcher.BeginInvoke(() =>
                                tcs.TrySetResult(JsonSerializer.Serialize(new
                                {
                                    ok = true,
                                    synced_sources = SyncedConfigSources,
                                    total_shortcuts = CuratedAndConfigShortcuts.Count,
                                    keychron_connected = KeychronSnapshot != null,
                                    conflicts = AuditEntries.Count(a => a.IsConflict),
                                    entries = AuditEntries
                                }, new JsonSerializerOptions { WriteIndented = true }))),
                            TaskScheduler.Default);
                        break;
                    case "status":
                        tcs.SetResult(JsonSerializer.Serialize(new
                        {
                            running = true,
                            pid = _selfPid,
                            active_app = ActiveAppName,
                            shortcuts_loaded = CuratedAndConfigShortcuts.Count,
                            live_ui_controls = LiveMenuShortcuts.Count,
                            synced_sources = SyncedConfigSources,
                            keychron_connected = KeychronSnapshot != null,
                            keychron_product = KeychronSnapshot?.ProductName,
                            via_version = KeychronSnapshot?.ViaProtocolVersion,
                            hooks_running = EventEngine.IsRunning,
                            mastered = State.MasteredIds.Count,
                            live_uses = State.TotalShortcutsUsedLive,
                            mouse_misses = State.TotalMouseMissesCaught,
                            conflicts = AuditEntries.Count(a => a.IsConflict),
                            state_path = PersistenceStore.StatePath
                        }, new JsonSerializerOptions { WriteIndented = true }));
                        break;
                    default:
                        tcs.SetResult($"{{\"ok\":false,\"error\":\"Unknown command: {verb}\"}}");
                        break;
                }
            }
            catch (Exception ex)
            {
                tcs.SetResult($"{{\"ok\":false,\"error\":{JsonSerializer.Serialize(ex.Message)}}}");
            }
        });
        return tcs.Task;
    }

    public void Dispose()
    {
        _toastTimer.Stop();
        _saveDebounceTimer?.Stop();
        if (_fgHook != IntPtr.Zero) { UnhookWinEvent(_fgHook); _fgHook = IntPtr.Zero; }
        _configWatcher?.Dispose();
        KeychronEngine.SnapshotUpdated -= OnKeychronSnapshotUpdated;
        KeychronEngine.Dispose();
        EventEngine.Dispose();
        SaveState();
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
}
