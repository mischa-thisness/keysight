using System.Globalization;
using System.IO;
using System.Text;

namespace KeySightWin.Engine;

/// <summary>
/// File handling for the rebind writers, which edit other apps' config files: read text while remembering
/// a UTF-8 byte-order mark, keep timestamped backups (the newest few, never overwritten by the next edit),
/// and replace the file atomically (temp file beside it, then a rename), so a crash or a full disk never
/// leaves a truncated settings file behind.
/// </summary>
public static class RebindFiles
{
    public const int BackupsKept = 5;

    /// <summary>Reads <paramref name="path"/> as UTF-8 text; <paramref name="bom"/> tells whether it started with a BOM.</summary>
    public static string ReadText(string path, out bool bom)
    {
        byte[] bytes = File.ReadAllBytes(path);
        bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        return new UTF8Encoding(false).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
    }

    /// <summary>
    /// Copies <paramref name="path"/> to <c>&lt;name&gt;.keysight.&lt;yyyyMMdd-HHmmss-fff&gt;.bak</c> beside it and deletes
    /// all but the newest <paramref name="keep"/> such copies. Returns the backup path.
    /// </summary>
    public static string Backup(string path, int keep = BackupsKept, DateTime? now = null)
    {
        string full = Path.GetFullPath(path);
        string dir = Path.GetDirectoryName(full)!;
        string prefix = Path.GetFileName(full) + ".keysight.";
        const string suffix = ".bak";
        DateTime stamp = now ?? DateTime.Now;
        string dest = Path.Combine(dir, prefix + stamp.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + suffix);
        // Two edits within the same millisecond: keep both rather than overwrite the earlier copy.
        for (int n = 1; File.Exists(dest); n++)
            dest = Path.Combine(dir, prefix + stamp.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "-" + n + suffix);
        SafeFile.EnsureNotRedirected(dest);
        File.Copy(full, dest, overwrite: false);

        var backups = Directory.GetFiles(dir, prefix + "*" + suffix)
            .Select(Path.GetFileName)
            .Where(n => n!.Length > prefix.Length + suffix.Length)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
        for (int k = 0; k < backups.Count - keep; k++)
        {
            try { File.Delete(Path.Combine(dir, backups[k]!)); } catch { }
        }
        return dest;
    }

    /// <summary>All KeySight backups of <paramref name="path"/>, oldest first.</summary>
    public static IReadOnlyList<string> ListBackups(string path)
    {
        string full = Path.GetFullPath(path);
        string dir = Path.GetDirectoryName(full)!;
        string prefix = Path.GetFileName(full) + ".keysight.";
        if (!Directory.Exists(dir)) return Array.Empty<string>();
        return Directory.GetFiles(dir, prefix + "*.bak").OrderBy(p => p, StringComparer.Ordinal).ToList();
    }

    /// <summary>Atomically replaces <paramref name="path"/> with <paramref name="contents"/> (UTF-8, with a BOM if asked).</summary>
    public static void WriteText(string path, string contents, bool bom = false) =>
        // Encoding.GetBytes never emits the preamble, so a kept BOM is written as the U+FEFF character.
        SafeFile.WriteAllTextAtomic(ResolveForWrite(path), bom ? "﻿" + contents : contents, new UTF8Encoding(false));

    /// <summary>Atomically replaces <paramref name="path"/> with <paramref name="bytes"/>.</summary>
    public static void WriteBytes(string path, byte[] bytes)
    {
        string target = ResolveForWrite(path);
        string dir = Path.GetDirectoryName(target)!;
        string tmp = Path.Combine(dir, $".{Path.GetFileName(target)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }
            File.Move(tmp, target, overwrite: true);
        }
        catch
        {
            try { File.Delete(tmp); } catch { }
            throw;
        }
    }

    /// <summary>
    /// The file to replace. A symlinked dotfile is written at its target so the link survives the rename;
    /// an elevated KeySight refuses links altogether (see <see cref="SafeFile.EnsureNotRedirected"/>).
    /// </summary>
    private static string ResolveForWrite(string path)
    {
        SafeFile.EnsureNotRedirected(path);
        var info = new FileInfo(Path.GetFullPath(path));
        if (info.Exists && info.LinkTarget != null && info.ResolveLinkTarget(returnFinalTarget: true) is FileInfo target)
            return target.FullName;
        return info.FullName;
    }
}
