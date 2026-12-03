using System.Collections.Concurrent;

namespace KeySightWin.Engine;

/// <summary>
/// The real RegisterHotKey results for KeySight's own global hotkeys, recorded by the tray host and read by
/// the Win32 occupancy audit. Chord labels are matched ignoring spaces and case ("Ctrl+Alt+Win+/" equals
/// "Ctrl + Alt + Win + /").
/// </summary>
public static class OwnHotkeyRegistrations
{
    private static readonly ConcurrentDictionary<string, bool> Results = new(StringComparer.OrdinalIgnoreCase);

    public static void Record(string chord, bool registered) => Results[Normalize(chord)] = registered;

    public static bool TryGet(string chord, out bool registered) => Results.TryGetValue(Normalize(chord), out registered);

    internal static void Clear() => Results.Clear();

    private static string Normalize(string chord) => string.Concat(chord.Where(c => !char.IsWhiteSpace(c)));
}
