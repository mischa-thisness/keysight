using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text.Json;
using System.Windows;
using KeySightWin.Catalog;
using KeySightWin.Engine;
using KeySightWin.Models;
using KeySightWin.Services;
using KeySightWin.UI;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace KeySightWin;

public partial class App : System.Windows.Application
{
    private const string MutexName = @"Local\KeySightWin_SingleInstance_v1";
    private const string WakeEventName = @"Local\KeySightWin_ShowHud_v1";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _wakeEvent;
    private RegisteredWaitHandle? _wakeRegistration;
    private KeySightController? _ctrl;
    private OverlayWindowManager? _wm;
    private TrayIconHost? _tray;
    private KeySightIpcServer? _ipc;
    private KeySightAgentServer? _agentServer;
    private System.Drawing.Font? _trayMenuFont;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        InstallUnhandledExceptionLogging();

        if (e.Args.Length > 0 && string.Equals(e.Args[0], "--mcp", StringComparison.OrdinalIgnoreCase))
        {
            if (Console.IsOutputRedirected)
            {
                try { Console.OutputEncoding = new System.Text.UTF8Encoding(false); } catch { }
            }
            int code = Task.Run(KeySightAgentServer.RunStdioMcp).GetAwaiter().GetResult();
            Environment.Exit(code);
            return;
        }

        if (e.Args.Length > 0 && string.Equals(e.Args[0], "--mcp-config", StringComparison.OrdinalIgnoreCase))
        {
            if (!Console.IsOutputRedirected) KeySightIpcServer.TryAttachParentConsole();
            else { try { Console.OutputEncoding = new System.Text.UTF8Encoding(false); } catch { } }
            string client = e.Args.Length > 1 ? e.Args[1] : "http";
            Console.WriteLine(KeySightAgentServer.FormatClientConfig(client));
            if (client.Trim().ToLowerInvariant() is not ("stdio" or "claude"))
                Console.Error.WriteLine("NOTE: this snippet contains your local KeySight API token. Treat it like a password.");
            Environment.Exit(0);
            return;
        }

        if (KeySightIpcServer.IsCliInvocation(e.Args))
        {
            int code = KeySightIpcServer.RunCli(e.Args);
            Environment.Exit(code);
            return;
        }

        int icoIdx = Array.FindIndex(e.Args, a => string.Equals(a, "--export-icon", StringComparison.OrdinalIgnoreCase));
        if (icoIdx >= 0 && icoIdx + 1 < e.Args.Length)
        {
            TrayIconRenderer.SaveAppIconFile(e.Args[icoIdx + 1]);
            Shutdown(0);
            return;
        }

        int prevIdx = Array.FindIndex(e.Args, a => string.Equals(a, "--export-preview", StringComparison.OrdinalIgnoreCase));
        if (prevIdx >= 0 && prevIdx + 1 < e.Args.Length)
        {
            TrayIconRenderer.SavePreviewContactSheet(e.Args[prevIdx + 1]);
            Shutdown(0);
            return;
        }

        if (e.Args.Any(a => a.Equals("--self-test", StringComparison.OrdinalIgnoreCase)
                         || a.Equals("--smoke-test", StringComparison.OrdinalIgnoreCase)))
        {
            int rc = RunSelfTest();
            Shutdown(rc);
            return;
        }

        if (e.Args.Any(a => a.Equals("--diagnose", StringComparison.OrdinalIgnoreCase)))
        {
            int rc = RunDiagnose();
            Shutdown(rc);
            return;
        }

        bool createdNew;
        try
        {
            _singleInstanceMutex = new Mutex(true, MutexName, out createdNew);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            // The mutex exists but this process may not open it: an elevated instance (the \KeySightWin-Tray
            // task) created it with a High label. That instance is running, so hand over instead of crashing.
            PersistenceStore.Log($"[startup] single-instance mutex is held by an instance this process cannot open ({ex.GetType().Name})");
            _singleInstanceMutex = null;
            createdNew = false;
        }
        if (!createdNew)
        {
            SignalRunningInstance();
            Shutdown(0);
            return;
        }

        _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);
        _wakeRegistration = ThreadPool.RegisterWaitForSingleObject(
            _wakeEvent,
            (_, _) => Dispatcher.BeginInvoke(() => _ctrl?.ToggleHud(forceOpen: true)),
            null, Timeout.Infinite, executeOnlyOnce: false);

        // Defer Win32 hotkey audit probes until AFTER TrayIconHost registers KeySightWin's own 5 hotkeys!
        _ctrl = new KeySightController(Dispatcher, startLiveHooks: true, includeInitialWin32Probes: false);
        _wm = new OverlayWindowManager(_ctrl);
        if (_ctrl.Persistence.LoadNotice is string stateNotice)
        {
            // The saved state was unreadable (kept aside) or came from a newer version: say so once.
            Dispatcher.BeginInvoke(() => _ctrl?.ShowToast(
                new CoachToast(CoachToastKind.Info, "Saved progress needs attention", stateNotice, new List<string>(), "KeySight", "State"), 15.0));
        }
        _ipc = new KeySightIpcServer(_ctrl.HandleIpcCommandAsync);
        _agentServer = new KeySightAgentServer(_ctrl, Dispatcher);
        _agentServer.Start();
        if (_agentServer.StartError is string agentError)
        {
            // The configured port was taken: the agent API stays off rather than moving to another port.
            Dispatcher.BeginInvoke(() => _ctrl?.ShowToast(
                new CoachToast(CoachToastKind.Info, "Agent API is off", agentError, new List<string>(), "KeySight", "MCP"), 15.0));
        }

        IntPtr initHicon = TrayIconRenderer.CreateTrayHicon();
        var contextMenu = CreateDynamicTrayMenu();
        _tray = new TrayIconHost(initHicon, "KeySight — Shortcut Overlay & Trainer (Ctrl+Alt+Win+/)", contextMenu);
        _tray.LeftClicked += () => _ctrl.ToggleHud();
        _tray.ThemeOrDpiChanged += () => Dispatcher.BeginInvoke(RefreshTrayVisuals);
        _tray.HotkeyPressed += id =>
        {
            switch (id)
            {
                case TrayIconHost.HkToggleHud: _ctrl.ToggleHud(); break;
                case TrayIconHost.HkOpenTrainer: _ctrl.OpenTrainer(TrainerTab.LiveArena); break;
                case TrayIconHost.HkToggleXRay: _ctrl.ToggleXRay(); break;
                case TrayIconHost.HkToggleStrip: _ctrl.TogglePinnedStrip(); break;
                case TrayIconHost.HkKeychronStudio: _ctrl.OpenKeychronStudio(); break;
            }
        };

        // Full audit including RegisterHotKey probes, off the UI thread (the constructor already parsed without them).
        _ = _ctrl.ReloadLiveConfigAsync(includeWin32Probes: true);
        _ctrl.TrayNeedsUpdate += RefreshTrayVisuals;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        RefreshTrayVisuals();

        WriteStartupDiagnostics();
        PersistenceStore.Log($"[boot] KeySightWin started pid={Environment.ProcessId} elevated={IsElevated()} shortcuts={_ctrl.CuratedAndConfigShortcuts.Count}");

        bool startHidden = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase)
                                        || a.Equals("--background", StringComparison.OrdinalIgnoreCase)
                                        || a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        if (!startHidden)
            _ctrl.ToggleHud(forceOpen: true);
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color)
            Dispatcher.BeginInvoke(RefreshTrayVisuals);
    }

    private void RefreshTrayVisuals()
    {
        if (_tray == null || _ctrl == null) return;
        int conflicts = _ctrl.AuditEntries.Count(a => a.IsConflict);
        string conflictPart = conflicts > 0 ? $" · {conflicts} conflicts" : "";
        string tip = _ctrl.KeychronSnapshot != null
            ? $"KeySight — {_ctrl.CuratedAndConfigShortcuts.Count} keys · Q12 HE Live{conflictPart}"
            : $"KeySight — {_ctrl.CuratedAndConfigShortcuts.Count} keys{conflictPart} (Ctrl+Alt+Win+/)";
        _tray.UpdateIconAndTooltip(TrayIconRenderer.CreateTrayHicon(), tip);
    }

    /// <summary>Asks the instance that already runs to show the HUD: the wake event first, then the named
    /// pipe's "show" command, which also reaches an elevated instance whose event this process cannot open.</summary>
    private static void SignalRunningInstance()
    {
        try
        {
            using var existing = EventWaitHandle.OpenExisting(WakeEventName);
            existing.Set();
            return;
        }
        catch { }
        try
        {
            KeySightIpcServer.SendCommand(KeySightIpcServer.PipeName, "show", 1500);
        }
        catch (Exception ex)
        {
            PersistenceStore.Log($"[startup] could not signal the running instance: {ex.Message}");
        }
    }

    /// <summary>Unhandled exceptions are written to the KeySight log before the default handling (which still
    /// ends the process), so a crash leaves a trace instead of only a .NET dialog.</summary>
    private void InstallUnhandledExceptionLogging()
    {
        DispatcherUnhandledException += (_, args) => PersistenceStore.Log($"[crash] UI thread: {args.Exception}");
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            PersistenceStore.Log($"[crash] {(args.IsTerminating ? "terminating" : "non-terminating")}: {args.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, args) => PersistenceStore.Log($"[crash] unobserved task: {args.Exception}");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged; } catch { }
        try { _wakeRegistration?.Unregister(null); } catch { }
        try { _wakeEvent?.Dispose(); } catch { }
        try { _agentServer?.Dispose(); } catch { }
        try { _ipc?.Dispose(); } catch { }
        try { _tray?.Dispose(); } catch { }
        try { _trayMenuFont?.Dispose(); } catch { }
        try { _wm?.Dispose(); } catch { }
        try { _ctrl?.Dispose(); } catch { }
        try { _singleInstanceMutex?.ReleaseMutex(); _singleInstanceMutex?.Dispose(); } catch { }
        base.OnExit(e);
    }

    /// <summary>
    /// Dark Windows 11 Fluent tray menu dynamically rebuilt on every open —
    /// exact 1:1 parity with macOS KeySight MenuBarManager.swift!
    /// </summary>
    private WinForms.ContextMenuStrip CreateDynamicTrayMenu()
    {
        _trayMenuFont = new System.Drawing.Font("Segoe UI Variable Text", 9.5f);
        var menu = new WinForms.ContextMenuStrip
        {
            Renderer = new DarkFluentMenuRenderer(),
            ShowImageMargin = true,
            ShowCheckMargin = true,
            Font = _trayMenuFont,
            Padding = new WinForms.Padding(2, 4, 2, 4)
        };
        menu.Opening += (_, _) => PopulateTrayMenu(menu);
        PopulateTrayMenu(menu);
        return menu;
    }

    private void PopulateTrayMenu(WinForms.ContextMenuStrip menu)
    {
        foreach (var old in menu.Items.Cast<WinForms.ToolStripItem>().ToList())
        {
            menu.Items.Remove(old);
            old.Dispose();
        }
        if (_ctrl == null) return;

        var s = _ctrl.State.Settings;
        var hdr = new WinForms.ToolStripMenuItem($"KeySight · Active: {_ctrl.ActiveAppName}") { Enabled = false };
        menu.Items.Add(hdr);

        string statusText;
        if (!_ctrl.EventEngine.IsRunning)
        {
            statusText = "⚠ Input Hooks Paused — Restart Elevated via \\KeySightWin-Tray";
        }
        else
        {
            var activeFeatures = new List<string> { $"Live UI Menus ({_ctrl.LiveMenuShortcuts.Count})" };
            if (s.HoldLeftCtrlPeekEnabled) activeFeatures.Add("Hold-Ctrl Peek");
            if (s.MouseToShortcutCoachEnabled) activeFeatures.Add("Mouse Coach");
            statusText = "✓ " + string.Join(" · ", activeFeatures);
        }
        menu.Items.Add(new WinForms.ToolStripMenuItem(statusText) { Enabled = false });
        menu.Items.Add(new WinForms.ToolStripSeparator());

        AddAction(menu, "Show Shortcut Overlay HUD    Ctrl+Alt+Win+/", () => _ctrl.ToggleHud());
        AddAction(menu, "Open Live Keypress Trainer    Ctrl+Alt+Win+L", () => _ctrl.OpenTrainer(TrainerTab.LiveArena));
        AddAction(menu, "Guided App Tours…", () => _ctrl.OpenTrainer(TrainerTab.GuidedTours));
        AddAction(menu, "Spatial X-Ray On-UI Badges    Ctrl+Alt+Win+X", () => _ctrl.ToggleXRay());
        AddToggle(menu, "Always-On Pinned Practice Strip    Ctrl+Alt+Win+H", _ctrl.IsPinnedStripVisible, () => _ctrl.TogglePinnedStrip());

        string kcLabel = _ctrl.KeychronSnapshot != null
            ? "Keychron Q12 HE Firmware Studio    Ctrl+Alt+Win+G  ● Live"
            : "Keychron Q12 HE Firmware Studio    Ctrl+Alt+Win+G";
        AddAction(menu, kcLabel, () => _ctrl.OpenKeychronStudio());

        int conflicts = _ctrl.AuditEntries.Count(a => a.IsConflict);
        string auditLabel = conflicts > 0
            ? $"Shortcut Audit & Conflicts View ({conflicts})"
            : "Shortcut Audit & Conflicts View";
        AddAction(menu, auditLabel, () => _ctrl.ToggleHud(forceOpen: true, scope: HudScope.AuditConflicts));

        menu.Items.Add(new WinForms.ToolStripSeparator());

        AddToggle(menu, "Hold Left Ctrl Instant Peek", s.HoldLeftCtrlPeekEnabled, () => _ctrl.UpdateSettings(x => x.HoldLeftCtrlPeekEnabled = !x.HoldLeftCtrlPeekEnabled));
        AddToggle(menu, "Hold Left Alt SpaceWin & Global Peek", s.HoldLeftAltPeekEnabled, () => _ctrl.UpdateSettings(x => x.HoldLeftAltPeekEnabled = !x.HoldLeftAltPeekEnabled));
        AddToggle(menu, "Mouse-to-Shortcut Coach", s.MouseToShortcutCoachEnabled, () => _ctrl.UpdateSettings(x => x.MouseToShortcutCoachEnabled = !x.MouseToShortcutCoachEnabled));
        AddToggle(menu, "Live Keystroke Echo Pill", s.KeystrokeEchoEnabled, () => _ctrl.UpdateSettings(x => x.KeystrokeEchoEnabled = !x.KeystrokeEchoEnabled));
        AddToggle(menu, "Modifier-Hold Chord Ribbon", s.LiveModifierRibbonEnabled, () => _ctrl.UpdateSettings(x => x.LiveModifierRibbonEnabled = !x.LiveModifierRibbonEnabled));

        menu.Items.Add(new WinForms.ToolStripSeparator());

        AddAction(menu, "Rescan Live Menus & Local Configs", () =>
        {
            _ = _ctrl.ReloadLiveConfigAsync(includeWin32Probes: true, reason: "manual rescan");
            _ctrl.RefreshRunningApps();
            _ = _ctrl.KeychronEngine.RefreshAsync(notifyIfUnchanged: true);
            _ctrl.RefreshLiveMenusForActiveApp(force: true);
        });
        AddAction(menu, "Settings…", () => _ctrl.OpenSettings());

        menu.Items.Add(new WinForms.ToolStripSeparator());
        AddAction(menu, "Quit KeySight", () => Shutdown());
    }

    private static void AddAction(WinForms.ContextMenuStrip menu, string text, Action act)
    {
        var item = new WinForms.ToolStripMenuItem(text) { Padding = new WinForms.Padding(2, 3, 8, 3) };
        item.Click += (_, _) => act();
        menu.Items.Add(item);
    }

    private static void AddToggle(WinForms.ContextMenuStrip menu, string text, bool isOn, Action act)
    {
        var item = new WinForms.ToolStripMenuItem(text) { Checked = isOn, Padding = new WinForms.Padding(2, 3, 8, 3) };
        item.Click += (_, _) => act();
        menu.Items.Add(item);
    }

    private void WriteStartupDiagnostics()
    {
        try
        {
            Directory.CreateDirectory(PersistenceStore.DataDir);
            var diag = _tray?.GetDiagnostics();
            var payload = new
            {
                pid = Environment.ProcessId,
                elevated = IsElevated(),
                started_utc = DateTime.UtcNow.ToString("O"),
                winsta = diag?.WinSta,
                desktop = diag?.Desktop,
                shell_tray_hwnd = diag?.ShellTrayHwnd,
                nim_add_ok = diag?.NimAddOk ?? false,
                nim_add_win32_error = diag?.NimAddWin32Error ?? -1,
                hotkeys = diag?.HotkeysRegistered,
                shortcuts_loaded = _ctrl?.CuratedAndConfigShortcuts.Count ?? 0,
                synced_sources = _ctrl?.SyncedConfigSources,
                audit_entries = _ctrl?.AuditEntries.Count ?? 0
            };
            SafeFile.WriteAllTextAtomic(PersistenceStore.StatusPath,
                JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    /// <summary>
    /// Machine-independent checks, safe to run anywhere: every file this run reads or writes lives under a throwaway
    /// folder (state, log, status and the shared config dir are redirected there and it is deleted afterwards). It does
    /// not read this machine's app configs, the window in front or an attached keyboard; those checks are in
    /// --diagnose. KeySightWin is a GUI exe, so wait for it: Start-Process -Wait -PassThru, then check ExitCode.
    /// The report goes to %TEMP%\keysightwin-selftest.json.
    /// </summary>
    private int RunSelfTest()
    {
        string outPath = Path.Combine(Path.GetTempPath(), "keysightwin-selftest.json");
        string root = Path.Combine(Path.GetTempPath(), "keysightwin-selftest-" + Guid.NewGuid().ToString("N"));
        try
        {
            string dataDir = Path.Combine(root, "data");
            string configDir = Path.Combine(root, "config");
            Directory.CreateDirectory(dataDir);
            Directory.CreateDirectory(configDir);
            PersistenceStore.RedirectDataDir(dataDir);
            KeySightSharedConfig.RedirectConfigDir(configDir);

            using var ctrl = new KeySightController(Dispatcher, startLiveHooks: false, includeInitialWin32Probes: false,
                persistence: new PersistenceStore(Path.Combine(dataDir, "state.json")),
                parseLiveConfigs: false, captureForeground: false);

            using var wm = new OverlayWindowManager(ctrl);
            var editor = new ShortcutEditorWindow(ctrl, ctrl.CuratedAndConfigShortcuts.FirstOrDefault());
            editor.Close();
            var settings = new SettingsWindow(ctrl) { AllowClose = true };
            settings.Close();
            using var trayBmp = TrayIconRenderer.RenderTrayBitmap(32);
            using var appBmp = TrayIconRenderer.RenderAppIconBitmap(64);

            // 1. Slash chord & range parser checks
            var slashChords = KeyCodeMap.ParseChords(new[] { "Ctrl", "Alt", "Win", "/" });
            var altSlash = KeyCodeMap.ParseChords(new[] { "Alt", "/" });
            var bareSlash = KeyCodeMap.ParseChords(new[] { "/" });
            var multiSlash = KeyCodeMap.ParseChords(new[] { "M", "or", "/", "or", "F" });
            var rangeChords = KeyCodeMap.ParseChords(new[] { "Ctrl", "1–9" });
            bool slashAndRangeOk = slashChords.Count == 1 && slashChords[0].VirtualKey == 0xBF
                                && altSlash.Count == 1 && altSlash[0].VirtualKey == 0xBF
                                && bareSlash.Count == 1 && bareSlash[0].VirtualKey == 0xBF
                                && multiSlash.Count == 3 && multiSlash.Any(c => c.VirtualKey == 0xBF)
                                && rangeChords.Count == 9;
            bool mediaNextOk = KeyCodeMap.VkForLabel("Media Next") == 0xB0;

            // 2. QMK codec roundtrip, OSM, shifted symbol & layer factory codes
            var sampleChord = new KeyChord(KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Win, "/", 0xBF);
            ushort? encoded = QmkKeycodeCodec.Encode(sampleChord);
            var decoded = encoded.HasValue ? QmkKeycodeCodec.Decode(encoded.Value) : null;
            var osmDec = QmkKeycodeCodec.Decode(0x52A1);
            var shiftedQ = QmkKeycodeCodec.Encode(new KeyChord(KeyModifiers.Control, "?", 0xBF));
            var winKey = QmkKeycodeCodec.Q12HeLayout.First(k => k.Id == "r5c5");
            bool qmkOk = encoded.HasValue && decoded != null
                      && osmDec.Category == "Layer" && osmDec.FullName.Contains("One-Shot")
                      && shiftedQ.HasValue && (shiftedQ.Value & 0x0200) != 0
                      && winKey.FactoryCodeForLayer(0) == 0x00E2 && winKey.FactoryCodeForLayer(2) == 0x00E3;

            // 3. Cross-OS macOS camelCase Q12 backup deserialization check
            const string macBackupJson = """
            {"productName":"Keychron Q12 HE","vendorId":13364,"productId":3008,"viaProtocolVersion":12,"layerCount":1,"macroCount":1,"macroBufferSize":64,"layers":[[[41]]],"encodersCw":[169],"encodersCcw":[170],"macros":["hello"]}
            """;
            var macSnap = KeychronHidEngine.DeserializeBackup(macBackupJson);
            bool crossOsBackupOk = macSnap != null && macSnap.Keycode(0, 0, 0) == 41 && macSnap.Macros.Count == 1 && macSnap.Macros[0] == "hello";

            // 4. Logical conflict detection check
            var synthConflicts = LiveConfigParser.DetectLogicalConflicts(new[]
            {
                new ShortcutItem { Id = "test.a", AppId = "a", AppName = "AppA", Title = "Action A", Tokens = new() { "Ctrl", "Alt", "K" }, IsGlobal = true },
                new ShortcutItem { Id = "test.b", AppId = "b", AppName = "AppB", Title = "Action B", Tokens = new() { "Ctrl", "Alt", "K" }, IsGlobal = true }
            });
            bool conflictDetectionOk = synthConflicts.Count == 1 && synthConflicts[0].IsConflict;

            // 5. Catalog integrity: unique IDs & 100% Guided Tour ID validity
            var allCuratedIds = CuratedCatalog.AllShortcuts.Select(s => s.Id).ToList();
            var idSet = new HashSet<string>(allCuratedIds, StringComparer.OrdinalIgnoreCase);
            bool uniqueIdsOk = idSet.Count == allCuratedIds.Count;
            bool toursValidOk = CuratedCatalog.GuidedTours.All(t => t.ShortcutIds.All(idSet.Contains));

            // 6. Typing-lag regression check (pure logic; the live chord index check is in --diagnose)
            bool plainLetterRejected = !EventMonitorEngine.IsShortcutCandidate(KeyModifiers.None, 0x48)
                                    && !EventMonitorEngine.IsShortcutCandidate(KeyModifiers.Shift, 0x41)
                                    && !EventMonitorEngine.IsShortcutCandidate(KeyModifiers.Shift, 0x48)
                                    && !EventMonitorEngine.IsShortcutCandidate(KeyModifiers.Shift, 0x20);

            // 7. Agent API auth: a Bearer token is required on every request, loopback included (pure logic, no I/O)
            const string tLocal = "local-install-token-for-selftest-0001";
            const string tRemote = "remote-token-for-selftest-0002";
            const string tEnv = "env-token-for-selftest-0003";
            bool agentAuthOk = !KeySightAgentServer.IsAuthorized(true, null, "", "", tLocal)
                            && !KeySightAgentServer.IsAuthorized(true, "", "", tRemote, tLocal)
                            && !KeySightAgentServer.IsAuthorized(true, "wrong", "", tRemote, tLocal)
                            && KeySightAgentServer.IsAuthorized(true, tLocal, "", "", tLocal)
                            && KeySightAgentServer.IsAuthorized(true, tRemote, "", tRemote, tLocal)
                            && !KeySightAgentServer.IsAuthorized(false, tLocal, "", tRemote, tLocal)
                            && KeySightAgentServer.IsAuthorized(false, tRemote, "", tRemote, tLocal)
                            && !KeySightAgentServer.IsAuthorized(false, null, "", "", "")
                            && KeySightAgentServer.IsAuthorized(true, tEnv, tEnv, tRemote, tLocal)
                            && !KeySightAgentServer.IsAuthorized(true, tLocal, tEnv, tRemote, tLocal)
                            && !KeySightAgentServer.IsAuthorized(true, tLocal, "", "", "")
                            && KeySightSharedConfig.IsWellFormedLocalToken(new string('a', 64))
                            && !KeySightSharedConfig.IsWellFormedLocalToken("short")
                            && KeySightSharedConfig.IsLoopbackUrl("http://127.0.0.1:18430")
                            && KeySightSharedConfig.IsLoopbackUrl("http://[::1]:18430")
                            && !KeySightSharedConfig.IsLoopbackUrl("http://192.0.2.10:18430")
                            && !KeySightSharedConfig.IsLoopbackUrl("http://127.0.0.1.example.com:18430");

            // 8. Agent API DNS-rebinding guard: Host must be this listener's loopback authority; POST must be JSON
            bool agentHostGuardOk = KeySightAgentServer.IsAllowedLocalHost("127.0.0.1:18430", 18430)
                                 && KeySightAgentServer.IsAllowedLocalHost("LocalHost:18430", 18430)
                                 && KeySightAgentServer.IsAllowedLocalHost("[::1]:18430", 18430)
                                 && !KeySightAgentServer.IsAllowedLocalHost(null, 18430)
                                 && !KeySightAgentServer.IsAllowedLocalHost("", 18430)
                                 && !KeySightAgentServer.IsAllowedLocalHost("127.0.0.1", 18430)
                                 && !KeySightAgentServer.IsAllowedLocalHost("127.0.0.1:1", 18430)
                                 && !KeySightAgentServer.IsAllowedLocalHost("rebind.attacker.example:18430", 18430)
                                 && !KeySightAgentServer.IsAllowedLocalHost("127.0.0.1:18430.attacker.example", 18430)
                                 && KeySightAgentServer.IsJsonContentType("application/json; charset=utf-8")
                                 && !KeySightAgentServer.IsJsonContentType("text/plain")
                                 && !KeySightAgentServer.IsJsonContentType(null);

            // 9. Agent guardrail keys are never writable through keysight_config(action="set") (pure logic, no I/O)
            bool agentGuardrailKeysOk = KeySightSharedConfig.DefaultConfig()
                                            .Where(kv => kv.Key.StartsWith("agent_", StringComparison.OrdinalIgnoreCase))
                                            .All(kv => !KeySightSharedConfig.IsAgentWritableConfigKey(kv.Key))
                                     && !KeySightSharedConfig.IsAgentWritableConfigKey("agent_allow_hardware_flash")
                                     && !KeySightSharedConfig.IsAgentWritableConfigKey("AGENT_ALLOW_HARDWARE_FLASH")
                                     && !KeySightSharedConfig.IsAgentWritableConfigKey("agent_mcp_enabled")
                                     && !KeySightSharedConfig.IsAgentWritableConfigKey("agent_mcp_port")
                                     && !KeySightSharedConfig.IsAgentWritableConfigKey("agent_allow_remote")
                                     && !KeySightSharedConfig.IsAgentWritableConfigKey("agent_remote_token")
                                     && !KeySightSharedConfig.IsAgentWritableConfigKey("not_a_real_key")
                                     && KeySightSharedConfig.IsAgentWritableConfigKey("theme")
                                     && KeySightSharedConfig.IsAgentWritableConfigKey("overlay_opacity");

            // 10. Agent keycode allowlist: firmware/bootloader/EEPROM/vendor keycodes are never agent-bindable
            ushort[] agentBlockedCodes = { 0x7C00, 0x7C01, 0x7C03, 0x7000, 0x7820, 0x7E0E, 0x52E0, 0x5300, 0xFFFF, 0x00E8, 0x01FF, 0x7710, 0x771F };
            ushort[] agentAllowedCodes = { 0x0000, 0x0001, 0x0004, 0x00A8, 0x00E7, 0x0D38, 0x2F29, 0x4129, 0x5021, 0x5223, 0x5264, 0x52A2, 0x7700, 0x770F };
            bool agentKeycodeAllowlistOk = agentBlockedCodes.All(k => !QmkKeycodeCodec.IsAgentSafeKeycode(k))
                                        && agentAllowedCodes.All(QmkKeycodeCodec.IsAgentSafeKeycode);

            // 11. state.json: old layouts load intact, unreadable files are kept aside (temp-folder fixtures only)
            bool persistenceOk = PersistenceStore.RunFixtureSelfCheck(out string persistenceDetail);

            // 12. Hardened writes: random temp names, links refused when enforced (temp-folder fixtures only)
            bool safeFileOk = SafeFile.RunFixtureSelfCheck(out string safeFileDetail);

            // 13. Launch-at-logon reads Settings/Enabled from the task XML, not a trigger's Enabled
            bool logonParseOk = LogonLaunch.ParseTaskEnabled("<Task><Triggers><LogonTrigger><Enabled>true</Enabled></LogonTrigger></Triggers><Settings><Enabled>false</Enabled></Settings></Task>") == false
                             && LogonLaunch.ParseTaskEnabled("<Task><Triggers><LogonTrigger><Enabled>false</Enabled></LogonTrigger></Triggers><Settings><Priority>7</Priority></Settings></Task>")
                             && LogonLaunch.ParseTaskEnabled("<Task><Settings>\r\n  <Enabled>true</Enabled>\r\n</Settings></Task>")
                             && !new KeySightSettings().LaunchAtLogin;

            bool ok = slashAndRangeOk && mediaNextOk && qmkOk && crossOsBackupOk && persistenceOk && safeFileOk && logonParseOk
                   && conflictDetectionOk && uniqueIdsOk && toursValidOk
                   && plainLetterRejected && agentAuthOk && agentHostGuardOk && agentGuardrailKeysOk && agentKeycodeAllowlistOk;

            var report = new
            {
                ok,
                isolated_root = root,
                elevated = IsElevated(),
                curated_shortcuts = ctrl.CuratedAndConfigShortcuts.Count,
                profiles = CuratedCatalog.AllProfiles.Count,
                guided_tours = CuratedCatalog.GuidedTours.Count,
                slash_and_range_ok = slashAndRangeOk,
                persistence_ok = persistenceOk,
                persistence_detail = persistenceDetail,
                safe_file_ok = safeFileOk,
                safe_file_detail = safeFileDetail,
                logon_task_parse_ok = logonParseOk,
                media_next_vk_ok = mediaNextOk,
                qmk_ok = qmkOk,
                cross_os_backup_ok = crossOsBackupOk,
                conflict_detection_ok = conflictDetectionOk,
                agent_auth_ok = agentAuthOk,
                agent_host_guard_ok = agentHostGuardOk,
                agent_guardrail_keys_ok = agentGuardrailKeysOk,
                agent_keycode_allowlist_ok = agentKeycodeAllowlistOk,
                unique_curated_ids = uniqueIdsOk,
                all_tours_valid = toursValidOk,
                qmk_roundtrip_code = encoded.HasValue ? $"0x{encoded.Value:X4}" : null,
                qmk_roundtrip_label = decoded?.ShortLabel,
                tray_icon = $"{trayBmp.Width}x{trayBmp.Height} command.square.fill",
                app_icon = $"{appBmp.Width}x{appBmp.Height} macos-squircle",
                plain_and_shift_typing_rejected = plainLetterRejected
            };
            SafeFile.WriteAllText(outPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            return ok ? 0 : 1;
        }
        catch (Exception ex)
        {
            SafeFile.WriteAllText(outPath, JsonSerializer.Serialize(new { ok = false, error = ex.ToString() }, new JsonSerializerOptions { WriteIndented = true }));
            return 1;
        }
        finally
        {
            // The controller (declared in the try block) is disposed, and has saved its state, before this runs.
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// Checks that depend on this machine: the live app configs, the window in front, the keyboard layout and an
    /// attached Keychron. Reads the real configs and a copy of state.json but writes nothing of the user's (state,
    /// log and status go to a throwaway folder). A check that cannot run here is reported as "skip", never as a pass.
    /// Exit code 1 only when a check that ran failed. The report goes to %TEMP%\keysightwin-diagnose.json.
    /// </summary>
    private int RunDiagnose()
    {
        string outPath = Path.Combine(Path.GetTempPath(), "keysightwin-diagnose.json");
        string realStatePath = PersistenceStore.StatePath;
        string root = Path.Combine(Path.GetTempPath(), "keysightwin-diagnose-" + Guid.NewGuid().ToString("N"));
        try
        {
            string dataDir = Path.Combine(root, "data");
            Directory.CreateDirectory(dataDir);
            string statePath = Path.Combine(dataDir, "state.json");
            // A copy, so the user's overrides apply but nothing is ever written back to the real file.
            if (File.Exists(realStatePath)) File.Copy(realStatePath, statePath);
            PersistenceStore.RedirectDataDir(dataDir);

            using var ctrl = new KeySightController(Dispatcher, startLiveHooks: false, includeInitialWin32Probes: false,
                persistence: new PersistenceStore(statePath));

            var checks = new List<object>();
            int failed = 0;
            void Check(string name, string result, string detail)
            {
                if (result == "fail") failed++;
                checks.Add(new { name, result, detail });
            }

            // Hold-Alt SpaceWin chords must be in the O(1) live chord index (unless the user rebound or disabled Alt+H).
            var swItem = ctrl.CuratedAndConfigShortcuts.FirstOrDefault(s => s.Id == "sw.focus_left");
            bool swDefault = swItem != null && !swItem.IsDisabledOnSystem
                             && swItem.PlayableChords.Any(c => c.Modifiers == KeyModifiers.Alt && c.VirtualKey == 0x48);
            if (!swDefault)
                Check("spacewin_alt_h_indexed", "skip", "sw.focus_left is rebound or disabled on this machine");
            else
            {
                var hit = ctrl.LookupLiveChord(KeyModifiers.Alt, 0x48);
                Check("spacewin_alt_h_indexed", hit != null ? "pass" : "fail",
                    $"Alt+H resolves to {hit?.Id ?? "nothing"} with {ctrl.ActiveAppName} in front");
            }

            var sw = Stopwatch.StartNew();
            for (int i = 0; i < 10_000; i++) _ = ctrl.LookupLiveChord(KeyModifiers.Alt, 0x48);
            sw.Stop();
            Check("chord_lookup_10k", sw.Elapsed.TotalMilliseconds < 250 ? "pass" : "fail",
                $"{Math.Round(sw.Elapsed.TotalMilliseconds, 3)} ms");

            var q12Snap = ctrl.KeychronEngine.ReadFullSnapshotSync();
            if (q12Snap == null)
                Check("keychron_snapshot", "skip", "no Keychron Q12 HE attached (or it did not answer)");
            else
            {
                var q12Shortcuts = KeychronHidEngine.BuildFirmwareShortcuts(q12Snap);
                Check("keychron_snapshot", q12Snap.LayerCount > 0 ? "pass" : "fail",
                    $"{q12Snap.ProductName}, VIA v{q12Snap.ViaProtocolVersion}, {q12Snap.LayerCount} layers, {q12Shortcuts.Count} firmware shortcuts");
            }

            var report = new
            {
                ok = failed == 0,
                elevated = IsElevated(),
                active_app = ctrl.ActiveAppName,
                curated_and_live_shortcuts = ctrl.CuratedAndConfigShortcuts.Count,
                synced_sources = ctrl.SyncedConfigSources,
                audit_entries_count = ctrl.AuditEntries.Count,
                audit_conflicts = ctrl.AuditEntries.Count(a => a.IsConflict),
                hw_mods_at_rest = EventMonitorEngine.ReadHardwareModifiers().ToString(),
                checks
            };
            SafeFile.WriteAllText(outPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            return failed == 0 ? 0 : 1;
        }
        catch (Exception ex)
        {
            SafeFile.WriteAllText(outPath, JsonSerializer.Serialize(new { ok = false, error = ex.ToString() }, new JsonSerializerOptions { WriteIndented = true }));
            return 1;
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private static bool IsElevated()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }
}
