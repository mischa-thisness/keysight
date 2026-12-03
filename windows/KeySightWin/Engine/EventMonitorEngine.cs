using System.Diagnostics;
using System.Runtime.InteropServices;
using KeySightWin.Models;

namespace KeySightWin.Engine;

public enum HoldPeekTrigger
{
    LeftControl,
    LeftAlt
}

public enum HoldPeekAction
{
    Ignore,
    Show,
    ShowPinned
}

/// <summary>
/// UI-thread bookkeeping for hold-peek events. Start comes from the timer thread and End/Pin from the hook
/// thread, so their dispatcher callbacks can arrive swapped; the sequence numbers let the UI drop a Start whose
/// End already ran (instead of opening a peek HUD that nothing will close) and apply a Pin that beat its Start.
/// </summary>
public sealed class HoldPeekOrdering
{
    private int _shown;
    private int _ended;
    private int _pinned;

    public HoldPeekAction OnStarted(int seq)
    {
        if (seq <= _ended) return HoldPeekAction.Ignore;
        if (seq < _shown) return HoldPeekAction.Ignore;
        _shown = seq;
        return seq <= _pinned ? HoldPeekAction.ShowPinned : HoldPeekAction.Show;
    }

    /// True when the peek on screen should close (the End is for it, or for a later peek).
    public bool OnEnded(int seq)
    {
        if (seq > _ended) _ended = seq;
        return _shown != 0 && seq >= _shown;
    }

    /// True when the peek on screen is the one being pinned. A Pin that arrives before its Start is
    /// remembered, and OnStarted then answers ShowPinned.
    public bool OnPinned(int seq)
    {
        if (seq > _pinned) _pinned = seq;
        return _shown != 0 && seq == _shown;
    }
}

/// <summary>
/// Zero-lag, zero-stuck-modifier Windows 11 input monitor:
/// Dedicated STA thread running WH_KEYBOARD_LL + WH_MOUSE_LL with:
/// - Unsafe zero-allocation struct dereference (*(KBDLLHOOKSTRUCT*)lParam)
/// - Hardware-truth modifier reads via Win32 GetAsyncKeyState (immune to swallowed/injected key-ups from Hex, WarpKM, Lock Screen, UAC)
/// - Sub-microsecond fast path for regular lowercase AND uppercase (Shift+char) typing: zero allocations, zero timer touches, zero dispatches
/// - Strictly Left Ctrl (0.55s) -> Instant Context Peek (Tap Space to Pin)
/// - Strictly Left Alt  (0.65s) -> Instant SpaceWin &amp; Global Layers Peek (Right Alt untouched for Hex!)
/// - Reusable Timer instances (Change() instead of alloc/dispose) + hardware re-check before firing
/// - Key auto-repeat suppression matching macOS EventMonitorEngine.swift
/// </summary>
public sealed class EventMonitorEngine : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const uint WM_QUIT = 0x0012;
    private const uint WM_TIMER = 0x0113;
    private const uint HookWatchdogIntervalMs = 5000;
    private const int HookSilenceGraceMs = 3000;
    private const int HookReinstallMinIntervalMs = 30000;
    private const uint LLKHF_INJECTED = 0x00000010;

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    private readonly object _lock = new();
    private readonly HookProc _kbdProc;
    private readonly HookProc _mouseProc;
    private Thread? _hookThread;
    private uint _hookThreadId;
    private volatile IntPtr _kbdHook = IntPtr.Zero;
    private volatile IntPtr _mouseHook = IntPtr.Zero;
    private volatile bool _running;
    private int _lastHookEventTick;      // Environment.TickCount of the latest hook callback
    private long _lastReinstallTicks = long.MinValue / 2;
    private int _hookReinstallCount;

    // Settings mirrored for lock-free hook checks
    public volatile bool HoldLeftCtrlEnabled = true;
    public double HoldLeftCtrlDelaySec = 0.55;
    public volatile bool HoldLeftAltEnabled = true;
    public double HoldLeftAltDelaySec = 0.65;
    public volatile bool LiveModifierRibbonEnabled = true;
    public volatile bool MouseCoachEnabled = true;
    public volatile bool IsTrainerCapturing;
    private long _captureHwnd;

    /// HWND of the Trainer Studio window. Trainer capture swallows keys only while this window is foreground.
    public IntPtr CaptureWindowHandle
    {
        get => (IntPtr)Interlocked.Read(ref _captureHwnd);
        set => Interlocked.Exchange(ref _captureHwnd, (long)value);
    }

    /// True when the trainer window (or a popup it owns) is the current foreground window.
    public bool IsCaptureWindowForeground()
    {
        IntPtr target = CaptureWindowHandle;
        if (target == IntPtr.Zero) return false;
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        return fg == target || GetAncestor(fg, GA_ROOTOWNER) == target;
    }

    // Events (invoked on threadpool/dispatcher by controller)
    // Hold-peek events carry the peek's sequence number and are raised straight from the hook/timer thread, so a
    // subscriber that only BeginInvokes keeps their order checkable: see HoldPeekOrdering.
    public event Action<HoldPeekTrigger, int>? HoldPeekStarted;
    public event Action<int>? HoldPeekEnded;
    public event Action<int>? PinPeekRequested;
    public event Action<KeyModifiers>? HeldModifiersChanged;
    public event Action<KeyModifiers, int>? LiveKeyChordPressed;
    public event Action<int, int>? MouseClickedPoint;
    public event Func<KeyModifiers, int, bool>? TrainerKeyCaptured;
    public event Action<KeyModifiers>? LiveModifierStateChanged;
    /// Ultra-fast lock-free check (runs directly inside WH_MOUSE_LL): returns true if a left click
    /// at physical screen coordinates (x, y) is inside the Peek HUD (e.g. clicking the "Pin" button).
    public Func<int, int, bool>? ShouldIgnoreMouseDownAtPoint;

    // Reusable timers (never re-allocated per keystroke!)
    private readonly System.Threading.Timer _holdTimer;
    private readonly System.Threading.Timer _ribbonTimer;
    private int _holdState; // 0=idle, 1=pendingCtrl, 2=activeCtrl, 3=pendingAlt, 4=activeAlt, 5=chordIgnored
    private int _peekSeq;       // last sequence number handed out
    private int _activePeekSeq; // sequence number of the peek that is (or was last) active
    private volatile bool _holdTimerArmed;
    private volatile bool _ribbonTimerArmed;
    private volatile int _pendingRibbonMods;
    private volatile int _lastReportedRibbonMods;
    private long _lastMouseCoachTicks;
    private volatile bool _suppressNextLeftAltMenu;
    private int _lastNonModDownVk;
    private long _lastNonModDownTicks;
    private bool _lastTrainerKeySwallowed;

    /// True only while the hook thread runs AND both low-level hooks are actually installed. A failed
    /// SetWindowsHookExW, or a hook Windows removed and the watchdog could not reinstall, reads as not running.
    public bool IsRunning => _running && _kbdHook != IntPtr.Zero && _mouseHook != IntPtr.Zero;

    /// Number of times the watchdog reinstalled the hooks (diagnostics).
    public int HookReinstallCount => Volatile.Read(ref _hookReinstallCount);

    public EventMonitorEngine()
    {
        _kbdProc = KeyboardHookCallback;
        _mouseProc = MouseHookCallback;
        _holdTimer = new System.Threading.Timer(OnHoldTimerElapsed, null, Timeout.Infinite, Timeout.Infinite);
        _ribbonTimer = new System.Threading.Timer(OnRibbonTimerElapsed, null, Timeout.Infinite, Timeout.Infinite);
    }

    public void Start()
    {
        lock (_lock)
        {
            if (_running) return;
            _running = true;
        }

        _hookThread = new Thread(HookThreadMain)
        {
            Name = "KeySightWin-InputHook",
            IsBackground = true,
            Priority = ThreadPriority.AboveNormal
        };
        _hookThread.SetApartmentState(ApartmentState.STA);
        _hookThread.Start();
    }

    public void Stop()
    {
        uint tid;
        Thread? t;
        lock (_lock)
        {
            if (!_running) return;
            tid = _hookThreadId;
            t = _hookThread;
        }
        DisarmHoldTimer();
        DisarmRibbonTimer();
        if (tid != 0) PostThreadMessageW(tid, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        try { t?.Join(500); } catch { }
        lock (_lock)
        {
            _running = false;
            _hookThreadId = 0;
            _hookThread = null;
        }
    }

    private void HookThreadMain()
    {
        uint tid = GetCurrentThreadId();
        lock (_lock) _hookThreadId = tid;

        IntPtr hMod = IntPtr.Zero;
        try
        {
            using var p = Process.GetCurrentProcess();
            hMod = p.MainModule != null ? GetModuleHandleW(p.MainModule.ModuleName) : IntPtr.Zero;
        }
        catch { }

        _hMod = hMod;
        InstallHooks("installed");

        // Thread timer (no window): WM_TIMER arrives in this loop and drives the hook watchdog.
        UIntPtr watchdog = SetTimer(IntPtr.Zero, UIntPtr.Zero, HookWatchdogIntervalMs, IntPtr.Zero);

        while (GetMessageW(out MSG msg, IntPtr.Zero, 0, 0) > 0)
        {
            if (msg.message == WM_TIMER && msg.hwnd == IntPtr.Zero)
            {
                CheckHookLiveness();
                continue;
            }
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }

        if (watchdog != UIntPtr.Zero) KillTimer(IntPtr.Zero, watchdog);
        RemoveHooks();
        lock (_lock) { _running = false; _hookThreadId = 0; }
    }

    private IntPtr _hMod;

    /// Installs whichever low-level hook is missing. Runs on the hook thread only.
    private void InstallHooks(string reason)
    {
        if (_kbdHook == IntPtr.Zero) _kbdHook = SetWindowsHookExW(WH_KEYBOARD_LL, _kbdProc, _hMod, 0);
        int kbdErr = _kbdHook == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
        if (_mouseHook == IntPtr.Zero) _mouseHook = SetWindowsHookExW(WH_MOUSE_LL, _mouseProc, _hMod, 0);
        int mouseErr = _mouseHook == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
        Volatile.Write(ref _lastHookEventTick, Environment.TickCount);
        string errors = kbdErr != 0 || mouseErr != 0 ? $" (errors kbd={kbdErr} mouse={mouseErr})" : "";
        PersistenceStore.Log($"[hooks] {reason} kbd=0x{_kbdHook.ToInt64():X} mouse=0x{_mouseHook.ToInt64():X}{errors}");
    }

    private void RemoveHooks()
    {
        if (_kbdHook != IntPtr.Zero) { UnhookWindowsHookEx(_kbdHook); _kbdHook = IntPtr.Zero; }
        if (_mouseHook != IntPtr.Zero) { UnhookWindowsHookEx(_mouseHook); _mouseHook = IntPtr.Zero; }
    }

    /// Watchdog, every few seconds on the hook thread. Windows removes a low-level hook without notice when
    /// its callback exceeds LowLevelHooksTimeout, so compare the system's last-input time with the last time
    /// a hook callback ran: input the hooks never saw means they are gone, and they are reinstalled.
    private void CheckHookLiveness()
    {
        long now = Environment.TickCount64;
        if (_kbdHook == IntPtr.Zero || _mouseHook == IntPtr.Zero)
        {
            // A previous SetWindowsHookExW failed: retry, at most once per interval.
            if (now - _lastReinstallTicks < HookReinstallMinIntervalMs) return;
            _lastReinstallTicks = now;
            InstallHooks("retry");
            return;
        }

        var lii = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref lii)) return;
        if (!HooksLookSilent(lii.dwTime, (uint)Volatile.Read(ref _lastHookEventTick), HookSilenceGraceMs)) return;
        // Input to an elevated foreground window also skips a non-elevated hook, so rate-limit reinstalls.
        if (now - _lastReinstallTicks < HookReinstallMinIntervalMs) return;
        _lastReinstallTicks = now;
        Interlocked.Increment(ref _hookReinstallCount);
        RemoveHooks();
        InstallHooks("reinstalled after missed input");
    }

    /// True when the system recorded input more than <paramref name="graceMs"/> after the last hook callback.
    /// Both values are GetTickCount-style millisecond counters; the comparison is wraparound-safe.
    public static bool HooksLookSilent(uint lastInputTick, uint lastHookTick, int graceMs)
        => unchecked((int)(lastInputTick - lastHookTick)) > graceMs;

    /// <summary>
    /// Reads live physical hardware modifier state directly from Win32 (cannot drift or get stuck).
    /// </summary>
    public static KeyModifiers ReadHardwareModifiers()
    {
        var m = KeyModifiers.None;
        if (IsPhysDown(KeyCodeMap.VkLControl) || IsPhysDown(KeyCodeMap.VkRControl)) m |= KeyModifiers.Control;
        if (IsPhysDown(KeyCodeMap.VkLMenu) || IsPhysDown(KeyCodeMap.VkRMenu)) m |= KeyModifiers.Alt;
        if (IsPhysDown(KeyCodeMap.VkLShift) || IsPhysDown(KeyCodeMap.VkRShift)) m |= KeyModifiers.Shift;
        if (IsPhysDown(KeyCodeMap.VkLWin) || IsPhysDown(KeyCodeMap.VkRWin)) m |= KeyModifiers.Win;
        return m;
    }

    private static bool IsPhysDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    /// <summary>
    /// Returns true if a non-modifier VK with the given hardware modifiers is a legitimate shortcut candidate
    /// rather than regular lowercase or uppercase (Shift + letter/digit/punctuation/space) typing.
    /// </summary>
    public static bool IsShortcutCandidate(KeyModifiers mods, int vk)
    {
        // Any Ctrl, Alt, or Win chord is always a shortcut candidate.
        if ((mods & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Win)) != 0)
            return true;

        // Function keys F1..F24 (with or without Shift)
        if (vk is >= 0x70 and <= 0x87)
            return true;

        // Shift-only: strictly allow non-printable control/navigation keys (never Shift+letter/digit/punctuation/Space!)
        if (mods == KeyModifiers.Shift)
            return vk is 0x09 /* Tab */ or 0x0D /* Enter */ or 0x1B /* Esc */ or 0x2D /* Ins */ or 0x2E /* Del */;

        return false;
    }

    private unsafe IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0) return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
        _lastHookEventTick = Environment.TickCount;

        KBDLLHOOKSTRUCT info = *(KBDLLHOOKSTRUCT*)lParam;
        if ((info.flags & LLKHF_INJECTED) != 0)
            return CallNextHookEx(_kbdHook, nCode, wParam, lParam);

        // Trainer capture only applies while the trainer window really is the foreground window. If it never
        // got focus (foreground lock refused the activation) or lost it without a Deactivated event, stop
        // capturing here so keys typed into other apps are never swallowed.
        if (IsTrainerCapturing && !IsCaptureWindowForeground())
            IsTrainerCapturing = false;

        int vk = (int)info.vkCode;
        int msg = wParam.ToInt32();
        bool isDown = msg is WM_KEYDOWN or WM_SYSKEYDOWN;
        bool isUp = msg is WM_KEYUP or WM_SYSKEYUP;

        if (!KeyCodeMap.IsModifierVk(vk))
        {
            if (isUp)
            {
                if (_lastNonModDownVk == vk) _lastNonModDownVk = 0;
                return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
            }

            if (!isDown)
                return CallNextHookEx(_kbdHook, nCode, wParam, lParam);

            long nowTicks = Environment.TickCount64;
            bool isRepeat = _lastNonModDownVk == vk && (nowTicks - _lastNonModDownTicks) < 1200;
            _lastNonModDownVk = vk;
            _lastNonModDownTicks = nowTicks;

            // FAST PATH for regular typing: if Trainer is not capturing, no Hold-Peek / Ribbon is active,
            // and neither Ctrl/Alt/Win nor an F-key/special-Shift combo is active -> return immediately (0 allocs!).
            if (!IsTrainerCapturing)
            {
                int hs = Volatile.Read(ref _holdState);
                if (hs is 2 or 4)
                {
                    if (vk == 0x20) // Space -> Pin HUD open!
                    {
                        DisarmHoldTimer();
                        if (hs == 4) _suppressNextLeftAltMenu = true;
                        Volatile.Write(ref _holdState, 0);
                        PinPeekRequested?.Invoke(Volatile.Read(ref _activePeekSeq));
                        return (IntPtr)1;
                    }
                    CancelHoldPeek(markChordIgnored: true);
                }
                else if (hs is 1 or 3)
                {
                    CancelHoldPeek(markChordIgnored: true);
                }

                if (_ribbonTimerArmed || _lastReportedRibbonMods != 0)
                    ClearModifierRibbon();

                // Read true hardware modifiers (immune to Hex/WarpKM/LockScreen swallowed key-ups!)
                var mods = ReadHardwareModifiers();
                if (!IsShortcutCandidate(mods, vk))
                    return CallNextHookEx(_kbdHook, nCode, wParam, lParam);

                // AltGr arrives as Left Ctrl + Right Alt. When it types a character on the active layout
                // (@ { } [ ] \ € on many European layouts) it is text, not a shortcut: never count or echo it.
                if (KeyboardLayoutMap.IsPossibleAltGrChord(mods, IsPhysDown(KeyCodeMap.VkRMenu))
                    && KeyboardLayoutMap.ProducesAltGrCharacter(vk, info.scanCode, (mods & KeyModifiers.Shift) != 0,
                        KeyboardLayoutMap.ForegroundLayout()))
                    return CallNextHookEx(_kbdHook, nCode, wParam, lParam);

                if (!isRepeat)
                {
                    var capturedMods = mods;
                    int capturedVk = vk;
                    ThreadPool.QueueUserWorkItem(_ => LiveKeyChordPressed?.Invoke(capturedMods, capturedVk));
                }

                return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
            }

            // Trainer Arena capturing path
            if (TrainerKeyCaptured != null)
            {
                // Autorepeat follows the first press: swallowed only if that press was (empty deck, success
                // banner or lost focus let both through to the trainer window).
                if (isRepeat)
                    return _lastTrainerKeySwallowed ? (IntPtr)1 : CallNextHookEx(_kbdHook, nCode, wParam, lParam);
                var mods = ReadHardwareModifiers();
                bool swallowed = TrainerKeyCaptured.Invoke(mods, vk);
                _lastTrainerKeySwallowed = swallowed;
                if (swallowed) return (IntPtr)1;
            }

            return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
        }

        // --- Modifier key transition (VK_L/R CONTROL, ALT, SHIFT, WIN) ---
        bool lCtrl = vk == KeyCodeMap.VkLControl ? isDown : IsPhysDown(KeyCodeMap.VkLControl);
        bool rCtrl = vk == KeyCodeMap.VkRControl ? isDown : IsPhysDown(KeyCodeMap.VkRControl);
        bool lAlt = vk == KeyCodeMap.VkLMenu ? isDown : IsPhysDown(KeyCodeMap.VkLMenu);
        bool rAlt = vk == KeyCodeMap.VkRMenu ? isDown : IsPhysDown(KeyCodeMap.VkRMenu);
        bool lShift = vk == KeyCodeMap.VkLShift ? isDown : IsPhysDown(KeyCodeMap.VkLShift);
        bool rShift = vk == KeyCodeMap.VkRShift ? isDown : IsPhysDown(KeyCodeMap.VkRShift);
        bool lWin = vk == KeyCodeMap.VkLWin ? isDown : IsPhysDown(KeyCodeMap.VkLWin);
        bool rWin = vk == KeyCodeMap.VkRWin ? isDown : IsPhysDown(KeyCodeMap.VkRWin);

        var modState = KeyModifiers.None;
        if (lCtrl || rCtrl) modState |= KeyModifiers.Control;
        if (lAlt || rAlt) modState |= KeyModifiers.Alt;
        if (lShift || rShift) modState |= KeyModifiers.Shift;
        if (lWin || rWin) modState |= KeyModifiers.Win;

        if (IsTrainerCapturing)
        {
            var captured = modState;
            ThreadPool.QueueUserWorkItem(_ => LiveModifierStateChanged?.Invoke(captured));
        }

        bool rightAltOnly = rAlt && !lAlt && !lCtrl && !rCtrl && !lShift && !rShift && !lWin && !rWin;

        // 1. Strict Left Control Hold Peek (0.55s)
        if (vk == KeyCodeMap.VkLControl)
        {
            if (isDown && modState == KeyModifiers.Control && !rCtrl)
            {
                if (HoldLeftCtrlEnabled && !IsTrainerCapturing && Volatile.Read(ref _holdState) == 0)
                    BeginPendingHold(HoldPeekTrigger.LeftControl, HoldLeftCtrlDelaySec);
            }
            else if (isUp)
            {
                FinishHoldIfMatching(HoldPeekTrigger.LeftControl);
            }
        }
        // 2. Strict Left Alt Hold Peek (0.65s) — zero collision with Right Alt Hex Dictation!
        else if (vk == KeyCodeMap.VkLMenu)
        {
            if (isDown && modState == KeyModifiers.Alt && !rAlt)
            {
                if (HoldLeftAltEnabled && !IsTrainerCapturing && Volatile.Read(ref _holdState) == 0)
                    BeginPendingHold(HoldPeekTrigger.LeftAlt, HoldLeftAltDelaySec);
            }
            else if (isUp)
            {
                FinishHoldIfMatching(HoldPeekTrigger.LeftAlt);
                if (_suppressNextLeftAltMenu)
                {
                    _suppressNextLeftAltMenu = false;
                    SendMenuMaskKey();
                }
            }
        }
        else if (isDown && Volatile.Read(ref _holdState) is 1 or 2 or 3 or 4)
        {
            // Any other modifier pressed aborts single-key hold peek
            CancelHoldPeek(markChordIgnored: true);
        }

        // 3. Live Modifier-Hold Chord Ribbon (ONLY when 2+ real hardware modifiers held >= 280ms)
        UpdateModifierRibbon(modState, rightAltOnly);

        return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
    }

    private unsafe IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            _lastHookEventTick = Environment.TickCount;
            int msg = wParam.ToInt32();
            // Zero-allocation fast-path: skip WM_MOUSEMOVE immediately (critical for 8000 Hz mice!)
            if (msg is WM_LBUTTONDOWN or WM_RBUTTONDOWN)
            {
                int hs = Volatile.Read(ref _holdState);
                if (hs != 0)
                {
                    if (msg == WM_LBUTTONDOWN && hs is 2 or 4 && ShouldIgnoreMouseDownAtPoint != null)
                    {
                        MSLLHOOKSTRUCT ms = *(MSLLHOOKSTRUCT*)lParam;
                        if (ShouldIgnoreMouseDownAtPoint(ms.pt.X, ms.pt.Y))
                        {
                            // Allow clicking "Pin" or interacting inside the Peek HUD without dismissing it
                            return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
                        }
                    }
                    CancelHoldPeek(markChordIgnored: true);
                }
                if (_ribbonTimerArmed || _lastReportedRibbonMods != 0) ClearModifierRibbon();
            }
            else if (msg == WM_LBUTTONUP && MouseCoachEnabled && !IsTrainerCapturing)
            {
                long now = Environment.TickCount64;
                if (now - Interlocked.Read(ref _lastMouseCoachTicks) >= 1200)
                {
                    Interlocked.Exchange(ref _lastMouseCoachTicks, now);
                    MSLLHOOKSTRUCT ms = *(MSLLHOOKSTRUCT*)lParam;
                    int x = ms.pt.X, y = ms.pt.Y;
                    ThreadPool.QueueUserWorkItem(_ => MouseClickedPoint?.Invoke(x, y));
                }
            }
        }
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private void BeginPendingHold(HoldPeekTrigger trigger, double delaySec)
    {
        int pendingCode = trigger == HoldPeekTrigger.LeftControl ? 1 : 3;
        Volatile.Write(ref _holdState, pendingCode);
        int delayMs = Math.Clamp((int)(delaySec * 1000), 200, 2000);
        _holdTimerArmed = true;
        _holdTimer.Change(delayMs, Timeout.Infinite);
    }

    private void OnHoldTimerElapsed(object? _)
    {
        _holdTimerArmed = false;
        int hs = Volatile.Read(ref _holdState);
        if (hs == 1)
        {
            // Hardware truth guard: confirm Left Ctrl is STILL physically held and no other modifier is down!
            if (IsPhysDown(KeyCodeMap.VkLControl) && ReadHardwareModifiers() == KeyModifiers.Control && !IsPhysDown(KeyCodeMap.VkRControl))
            {
                int seq = NextPeekSeq();
                if (Interlocked.CompareExchange(ref _holdState, 2, 1) == 1)
                    HoldPeekStarted?.Invoke(HoldPeekTrigger.LeftControl, seq);
            }
            else Interlocked.CompareExchange(ref _holdState, 0, 1);
        }
        else if (hs == 3)
        {
            if (IsPhysDown(KeyCodeMap.VkLMenu) && ReadHardwareModifiers() == KeyModifiers.Alt && !IsPhysDown(KeyCodeMap.VkRMenu))
            {
                int seq = NextPeekSeq();
                if (Interlocked.CompareExchange(ref _holdState, 4, 3) == 3)
                {
                    _suppressNextLeftAltMenu = true;
                    HoldPeekStarted?.Invoke(HoldPeekTrigger.LeftAlt, seq);
                }
            }
            else Interlocked.CompareExchange(ref _holdState, 0, 3);
        }
    }

    private void FinishHoldIfMatching(HoldPeekTrigger trigger)
    {
        int pendingCode = trigger == HoldPeekTrigger.LeftControl ? 1 : 3;
        int activeCode = trigger == HoldPeekTrigger.LeftControl ? 2 : 4;
        int prev = Interlocked.CompareExchange(ref _holdState, 0, pendingCode);
        if (prev == pendingCode)
        {
            DisarmHoldTimer();
            return;
        }
        prev = Interlocked.CompareExchange(ref _holdState, 0, activeCode);
        if (prev == activeCode)
        {
            DisarmHoldTimer();
            HoldPeekEnded?.Invoke(Volatile.Read(ref _activePeekSeq));
            return;
        }
        Interlocked.CompareExchange(ref _holdState, 0, 5);
    }

    private void CancelHoldPeek(bool markChordIgnored)
    {
        DisarmHoldTimer();
        int prev = Interlocked.Exchange(ref _holdState, markChordIgnored ? 5 : 0);
        if (prev is 2 or 4)
            HoldPeekEnded?.Invoke(Volatile.Read(ref _activePeekSeq));
    }

    /// Hands out the sequence number for a peek about to become active. Written before the state CAS that
    /// activates it, so whoever later ends or pins that peek reads the same number.
    private int NextPeekSeq()
    {
        int seq = Interlocked.Increment(ref _peekSeq);
        Volatile.Write(ref _activePeekSeq, seq);
        return seq;
    }

    private void DisarmHoldTimer()
    {
        if (_holdTimerArmed)
        {
            _holdTimerArmed = false;
            _holdTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    private void UpdateModifierRibbon(KeyModifiers mods, bool rightAltOnly)
    {
        if (!LiveModifierRibbonEnabled || IsTrainerCapturing || rightAltOnly || mods.Count() < 2)
        {
            if (_ribbonTimerArmed || _lastReportedRibbonMods != 0 || _pendingRibbonMods != 0)
                ClearModifierRibbon();
            return;
        }

        int m = (int)mods;
        // Ignore Windows modifier key-repeat floods so the 280ms timer actually fires!
        if (_pendingRibbonMods == m && (_ribbonTimerArmed || _lastReportedRibbonMods == m))
            return;

        _pendingRibbonMods = m;
        _ribbonTimerArmed = true;
        _ribbonTimer.Change(280, Timeout.Infinite);
    }

    private void OnRibbonTimerElapsed(object? _)
    {
        _ribbonTimerArmed = false;
        // Hardware truth guard: confirm 2+ real physical modifiers are STILL held!
        var liveMods = ReadHardwareModifiers();
        if (liveMods.Count() < 2 || IsTrainerCapturing || !LiveModifierRibbonEnabled)
        {
            _pendingRibbonMods = 0;
            if (_lastReportedRibbonMods != 0)
            {
                _lastReportedRibbonMods = 0;
                HeldModifiersChanged?.Invoke(KeyModifiers.None);
            }
            return;
        }

        int m = (int)liveMods;
        if (_lastReportedRibbonMods != m)
        {
            _lastReportedRibbonMods = m;
            HeldModifiersChanged?.Invoke(liveMods);
        }
    }

    private void ClearModifierRibbon()
    {
        DisarmRibbonTimer();
        _pendingRibbonMods = 0;
        if (_lastReportedRibbonMods != 0)
        {
            _lastReportedRibbonMods = 0;
            ThreadPool.QueueUserWorkItem(_ => HeldModifiersChanged?.Invoke(KeyModifiers.None));
        }
    }

    private void DisarmRibbonTimer()
    {
        if (_ribbonTimerArmed)
        {
            _ribbonTimerArmed = false;
            _ribbonTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    private static void SendMenuMaskKey()
    {
        try
        {
            var inputs = new INPUT[2];
            inputs[0] = new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wVk = 0xE8, dwFlags = 0 } } };
            inputs[1] = new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wVk = 0xE8, dwFlags = 2 } } };
            SendInput(2, inputs, Marshal.SizeOf<INPUT>());
        }
        catch { }
    }

    public void Dispose()
    {
        Stop();
        _holdTimer.Dispose();
        _ribbonTimer.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd; public uint message; public IntPtr wParam; public IntPtr lParam; public uint time; public POINT pt;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode; public uint scanCode; public uint flags; public uint time; public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt; public uint mouseData; public uint flags; public uint time; public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public InputUnion u; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion { [FieldOffset(0)] public KEYBDINPUT ki; [FieldOffset(0)] public MOUSEINPUT mi; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookExW(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessageW(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessageW(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    [DllImport("user32.dll")]
    private static extern UIntPtr SetTimer(IntPtr hWnd, UIntPtr nIDEvent, uint uElapse, IntPtr lpTimerFunc);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool KillTimer(IntPtr hWnd, UIntPtr uIDEvent);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private const uint GA_ROOTOWNER = 3;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
}
