using System.Runtime.InteropServices;
using KeySightWin.Models;

namespace KeySightWin.Engine;

/// <summary>
/// Keyboard-layout helpers for the passive usage tracker. AltGr is reported by Windows as Left Ctrl + Right Alt,
/// so on layouts such as German, French or Polish, characters like @ { } [ ] \ € look like Ctrl+Alt chords.
/// These helpers tell real shortcuts apart from AltGr character typing and map catalog characters to the keys
/// the active layout actually uses for them, instead of US-ANSI positions.
/// </summary>
public static class KeyboardLayoutMap
{
    /// <summary>VkKeyScanEx shift-state bits.</summary>
    public const int ShiftBit = 1, CtrlBit = 2, AltBit = 4;

    /// <summary>
    /// Pure pre-check: a chord can only be AltGr typing if Ctrl and Alt are both held, Win is not,
    /// and the physical Right Alt key is down.
    /// </summary>
    public static bool IsPossibleAltGrChord(KeyModifiers mods, bool rightAltDown) =>
        rightAltDown
        && mods.HasFlag(KeyModifiers.Control)
        && mods.HasFlag(KeyModifiers.Alt)
        && !mods.HasFlag(KeyModifiers.Win);

    /// <summary>
    /// True when Ctrl+Alt (AltGr) plus this key types a printable character on the given layout.
    /// Uses ToUnicodeEx with flag 0x4 so the system's dead-key state is left untouched.
    /// </summary>
    public static unsafe bool ProducesAltGrCharacter(int vk, uint scanCode, bool shift, IntPtr hkl)
    {
        if (hkl == IntPtr.Zero) return false;
        byte* state = stackalloc byte[256];
        for (int i = 0; i < 256; i++) state[i] = 0;
        state[0x11] = 0x80; // VK_CONTROL
        state[0xA2] = 0x80; // VK_LCONTROL
        state[0x12] = 0x80; // VK_MENU
        state[0xA5] = 0x80; // VK_RMENU
        if (shift) { state[0x10] = 0x80; state[0xA0] = 0x80; }
        char* buf = stackalloc char[8];
        int n = ToUnicodeEx((uint)vk, scanCode, state, buf, 8, 0x4, hkl);
        if (n < 0) return true; // dead key (for example AltGr+key accents): still typing
        for (int i = 0; i < n; i++)
            if (!char.IsControl(buf[i])) return true;
        return false;
    }

    /// <summary>The keyboard layout of the foreground window's thread (falls back to this thread's layout).</summary>
    public static IntPtr ForegroundLayout()
    {
        IntPtr fg = GetForegroundWindow();
        uint tid = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, IntPtr.Zero);
        IntPtr hkl = GetKeyboardLayout(tid);
        return hkl != IntPtr.Zero ? hkl : GetKeyboardLayout(0);
    }

    /// <summary>
    /// Resolves a one-character punctuation key (for example "?", "/", "+", "[") to the virtual key and shift
    /// state that type it on the given layout. Returns false for letters and digits (Windows already maps VK_A..Z
    /// to the labelled key and apps match digits by VK_0..9), multi-character keys (F5, Tab, Left) and
    /// characters the layout cannot type.
    /// </summary>
    public static bool TryResolveCharacter(string key, IntPtr hkl, out int vk, out int shiftState)
    {
        vk = 0;
        shiftState = 0;
        if (hkl == IntPtr.Zero || string.IsNullOrEmpty(key) || key.Length != 1) return false;
        char ch = key[0];
        if (char.IsLetterOrDigit(ch) || char.IsWhiteSpace(ch) || char.IsControl(ch)) return false;
        short r = VkKeyScanExW(ch, hkl);
        if (r == -1) return false;
        vk = r & 0xFF;
        shiftState = (r >> 8) & 0xFF;
        return vk != 0;
    }

    [DllImport("user32.dll")]
    private static extern unsafe int ToUnicodeEx(uint wVirtKey, uint wScanCode, byte* lpKeyState, char* pwszBuff, int cchBuff, uint wFlags, IntPtr dwhkl);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern short VkKeyScanExW(char ch, IntPtr dwhkl);

    [DllImport("user32.dll")]
    private static extern IntPtr GetKeyboardLayout(uint idThread);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr lpdwProcessId);
}
