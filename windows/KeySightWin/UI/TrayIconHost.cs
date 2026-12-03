using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using WinForms = System.Windows.Forms;

namespace KeySightWin.UI;

public sealed record TrayDiagSnapshot(
    string WinSta,
    string Desktop,
    string ShellTrayHwnd,
    bool NimAddOk,
    int NimAddWin32Error,
    Dictionary<string, bool> HotkeysRegistered);

/// <summary>
/// Direct Win32 Shell_NotifyIconW tray host + 5 global RegisterHotKey bindings:
///   Ctrl+Alt+Win+/ (HUD), Ctrl+Alt+Win+L (Trainer), Ctrl+Alt+Win+X (X-Ray),
///   Ctrl+Alt+Win+H (Practice Strip), Ctrl+Alt+Win+G (Keychron Q12 HE Studio).
/// Includes TaskbarCreated recovery and zero-leak HICON lifecycle.
/// </summary>
public sealed class TrayIconHost : IDisposable
{
    public const int HkToggleHud = 0x5101;      // Ctrl+Alt+Win+/
    public const int HkOpenTrainer = 0x5102;    // Ctrl+Alt+Win+L
    public const int HkToggleXRay = 0x5103;     // Ctrl+Alt+Win+X
    public const int HkToggleStrip = 0x5104;    // Ctrl+Alt+Win+H
    public const int HkKeychronStudio = 0x5105; // Ctrl+Alt+Win+G

    private const uint WM_APP = 0x8000;
    private const uint WM_TRAYICON = WM_APP + 51;
    private const uint WM_SETTINGCHANGE = 0x001A;
    private const uint WM_DPICHANGED = 0x02E0;
    private const uint WM_HOTKEY = 0x0312;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_RBUTTONUP = 0x0205;
    private const uint WM_CONTEXTMENU = 0x007B;

    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;
    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;
    private const uint ICON_UID = 1;

    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_WIN = 0x0008;
    private const uint MOD_NOREPEAT = 0x4000;

    private readonly HwndSource _hwndSource;
    private readonly uint _taskbarCreatedMsg;
    private WinForms.ContextMenuStrip? _contextMenu;
    private IntPtr _currentHicon;
    private string _tooltip;
    private bool _added;
    private bool _disposed;
    private readonly Dictionary<string, bool> _hkStatus = new();

    public bool LastAddOk { get; private set; }
    public int LastAddError { get; private set; }

    public event Action? LeftClicked;
    public event Action<int>? HotkeyPressed;
    public event Action? ThemeOrDpiChanged;

    public TrayIconHost(IntPtr initialHicon, string tooltip, WinForms.ContextMenuStrip contextMenu)
    {
        _currentHicon = initialHicon;
        _tooltip = TruncateTip(tooltip);
        _contextMenu = contextMenu;
        _taskbarCreatedMsg = RegisterWindowMessageW("TaskbarCreated");

        var parameters = new HwndSourceParameters("KeySightWinTrayHost")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = unchecked((int)0x80000000)
        };
        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);

        RegisterIcon();
        RegisterAllHotkeys();
    }

    private void RegisterAllHotkeys()
    {
        uint hyper3 = MOD_CONTROL | MOD_ALT | MOD_WIN | MOD_NOREPEAT;
        var defs = new (int Id, string Name, uint Vk)[]
        {
            (HkToggleHud, "Ctrl+Alt+Win+/", 0xBF),
            (HkOpenTrainer, "Ctrl+Alt+Win+L", 0x4C),
            (HkToggleXRay, "Ctrl+Alt+Win+X", 0x58),
            (HkToggleStrip, "Ctrl+Alt+Win+H", 0x48),
            (HkKeychronStudio, "Ctrl+Alt+Win+G", 0x47),
        };
        foreach (var (id, name, vk) in defs)
        {
            _hkStatus[name] = RegisterHotKey(_hwndSource.Handle, id, hyper3, vk);
            Engine.OwnHotkeyRegistrations.Record(name, _hkStatus[name]);
        }
    }

    public void UpdateIconAndTooltip(IntPtr newHicon, string tooltip)
    {
        if (_disposed)
        {
            if (newHicon != IntPtr.Zero) DestroyIcon(newHicon);
            return;
        }
        var oldHicon = _currentHicon;
        _currentHicon = newHicon;
        _tooltip = TruncateTip(tooltip);

        if (!_added) RegisterIcon();
        else
        {
            var data = BuildData(NIF_ICON | NIF_TIP);
            if (!Shell_NotifyIconW(NIM_MODIFY, ref data)) RegisterIcon();
        }
        if (oldHicon != IntPtr.Zero && oldHicon != _currentHicon) DestroyIcon(oldHicon);
    }

    public TrayDiagSnapshot GetDiagnostics()
    {
        var ws = GetProcessWindowStation();
        var dt = GetThreadDesktop(GetCurrentThreadId());
        var sbWs = new StringBuilder(256);
        var sbDt = new StringBuilder(256);
        GetUserObjectInformationW(ws, 2, sbWs, 512, out _);
        GetUserObjectInformationW(dt, 2, sbDt, 512, out _);
        IntPtr tray = FindWindowW("Shell_TrayWnd", null);

        return new TrayDiagSnapshot(sbWs.ToString(), sbDt.ToString(), $"0x{tray.ToInt64():X}",
            LastAddOk, LastAddError, new Dictionary<string, bool>(_hkStatus));
    }

    private void RegisterIcon()
    {
        var data = BuildData(NIF_MESSAGE | NIF_ICON | NIF_TIP);
        bool ok = Shell_NotifyIconW(NIM_ADD, ref data);
        LastAddOk = ok;
        LastAddError = ok ? 0 : Marshal.GetLastWin32Error();
        _added = ok;
    }

    private NOTIFYICONDATAW BuildData(uint flags) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = _hwndSource.Handle,
        uID = ICON_UID,
        uFlags = flags,
        uCallbackMessage = WM_TRAYICON,
        hIcon = _currentHicon,
        szTip = _tooltip,
        szInfo = "",
        szInfoTitle = "",
        guidItem = Guid.Empty
    };

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_taskbarCreatedMsg != 0 && (uint)msg == _taskbarCreatedMsg)
        {
            _added = false;
            RegisterIcon();
            handled = true;
            return IntPtr.Zero;
        }
        if ((uint)msg == WM_DPICHANGED)
        {
            ThemeOrDpiChanged?.Invoke();
            return IntPtr.Zero;
        }
        if ((uint)msg == WM_SETTINGCHANGE)
        {
            string? area = lParam != IntPtr.Zero ? Marshal.PtrToStringUni(lParam) : null;
            if (area == null || area.Equals("ImmersiveColorSet", StringComparison.OrdinalIgnoreCase))
                ThemeOrDpiChanged?.Invoke();
            return IntPtr.Zero;
        }
        if ((uint)msg == WM_HOTKEY)
        {
            HotkeyPressed?.Invoke(wParam.ToInt32());
            handled = true;
            return IntPtr.Zero;
        }
        if ((uint)msg == WM_TRAYICON)
        {
            uint mouseMsg = (uint)(lParam.ToInt64() & 0xFFFF);
            if (mouseMsg == WM_LBUTTONUP)
            {
                LeftClicked?.Invoke();
                handled = true;
            }
            else if (mouseMsg is WM_RBUTTONUP or WM_CONTEXTMENU)
            {
                if (_contextMenu != null)
                {
                    SetForegroundWindow(_hwndSource.Handle);
                    _contextMenu.Show(WinForms.Cursor.Position);
                }
                handled = true;
            }
        }
        return IntPtr.Zero;
    }

    private static string TruncateTip(string tip) => tip.Length > 127 ? tip[..127] : tip;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (int id in new[] { HkToggleHud, HkOpenTrainer, HkToggleXRay, HkToggleStrip, HkKeychronStudio })
            UnregisterHotKey(_hwndSource.Handle, id);
        if (_added)
        {
            var data = BuildData(0);
            Shell_NotifyIconW(NIM_DELETE, ref data);
            _added = false;
        }
        _contextMenu?.Dispose();
        _hwndSource.RemoveHook(WndProc);
        _hwndSource.Dispose();
        if (_currentHicon != IntPtr.Zero) { DestroyIcon(_currentHicon); _currentHicon = IntPtr.Zero; }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize; public IntPtr hWnd; public uint uID; public uint uFlags; public uint uCallbackMessage; public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState; public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags; public Guid guidItem; public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string lpString);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? lpClassName, string? lpWindowName);
    [DllImport("user32.dll")]
    private static extern IntPtr GetProcessWindowStation();
    [DllImport("user32.dll")]
    private static extern IntPtr GetThreadDesktop(uint dwThreadId);
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetUserObjectInformationW(IntPtr hObj, int nIndex, StringBuilder pvInfo, int nLength, out int lpnLengthNeeded);
}
