using System.IO;
using System.Security.Principal;
using System.Text;

namespace KeySightWin.Engine;

/// <summary>
/// File writes for KeySight's own files that are safe when the process runs elevated.
/// KeySight's state and config folders are writable by every program running as the user, so an
/// elevated KeySight must not follow a symlink or junction planted there (that would turn a write into
/// an administrator write anywhere on disk), and temp files get unpredictable names.
/// </summary>
public static class SafeFile
{
    private static readonly Lazy<bool> Elevated = new(() =>
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    });

    /// <summary>True when this process has an elevated (administrator) token.</summary>
    public static bool ProcessIsElevated => Elevated.Value;

    /// <summary>
    /// Throws <see cref="IOException"/> when <paramref name="path"/>, or a folder above it up to the
    /// user profile, is a symlink, junction or other reparse point. Only enforced while elevated,
    /// unless <paramref name="enforce"/> says otherwise, so a non-elevated KeySight keeps working with
    /// symlinked dotfiles.
    /// </summary>
    public static void EnsureNotRedirected(string path, bool? enforce = null)
    {
        if (!(enforce ?? ProcessIsElevated)) return;
        string full = Path.GetFullPath(path);
        string profile = Path.TrimEndingDirectorySeparator(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

        string? current = full;
        while (!string.IsNullOrEmpty(current))
        {
            if (!string.IsNullOrEmpty(profile) && string.Equals(Path.TrimEndingDirectorySeparator(current), profile, StringComparison.OrdinalIgnoreCase))
                break;
            if (IsReparsePoint(current))
                throw new IOException($"Refusing to write through a symbolic link or junction: {current}");
            string? parent = Path.GetDirectoryName(current);
            if (parent == null || parent == current) break;
            current = parent;
        }
    }

    private static bool IsReparsePoint(string path)
    {
        try
        {
            // GetAttributes does not follow links, so a dangling link is reported too.
            return File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    /// <summary>
    /// Writes <paramref name="contents"/> to a new, randomly named temp file beside <paramref name="path"/>
    /// (created with <see cref="FileMode.CreateNew"/>, so it can never be a pre-planted file or link) and
    /// then renames it over <paramref name="path"/>. Default encoding: UTF-8 without BOM.
    /// </summary>
    public static void WriteAllTextAtomic(string path, string contents, Encoding? encoding = null, bool? enforce = null)
    {
        string full = Path.GetFullPath(path);
        string dir = Path.GetDirectoryName(full) ?? throw new IOException($"No folder in path: {path}");
        Directory.CreateDirectory(dir);
        EnsureNotRedirected(full, enforce);

        string tmp = Path.Combine(dir, $".{Path.GetFileName(full)}.{Guid.NewGuid():N}.tmp");
        try
        {
            byte[] bytes = (encoding ?? new UTF8Encoding(false)).GetBytes(contents);
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }
            // Renaming replaces the directory entry; a link at the destination is replaced, not followed.
            File.Move(tmp, full, overwrite: true);
        }
        catch
        {
            try { File.Delete(tmp); } catch { }
            throw;
        }
    }

    /// <summary><see cref="File.WriteAllText(string, string)"/> that refuses links while elevated (in-place write).</summary>
    public static void WriteAllText(string path, string contents)
    {
        EnsureNotRedirected(path);
        File.WriteAllText(path, contents);
    }

    /// <summary><see cref="File.WriteAllBytes(string, byte[])"/> that refuses links while elevated (in-place write).</summary>
    public static void WriteAllBytes(string path, byte[] bytes)
    {
        EnsureNotRedirected(path);
        File.WriteAllBytes(path, bytes);
    }

    /// <summary>
    /// Fixture check used by --self-test, inside a throwaway temp folder: atomic writes replace the
    /// target and leave no temp files, and an enforced write through a link is refused.
    /// </summary>
    public static bool RunFixtureSelfCheck(out string detail)
    {
        string dir = Path.Combine(Path.GetTempPath(), "keysightwin-safefile-selfcheck-" + Guid.NewGuid().ToString("N"));
        var problems = new List<string>();
        try
        {
            Directory.CreateDirectory(dir);
            string target = Path.Combine(dir, "config.json");
            WriteAllTextAtomic(target, "{\"a\":1}", enforce: true);
            WriteAllTextAtomic(target, "{\"a\":2}", enforce: true);
            if (File.ReadAllText(target) != "{\"a\":2}") problems.Add("atomic write content wrong");
            if (Directory.GetFiles(dir, "*.tmp").Length != 0) problems.Add("temp file left behind");

            // Symlinks need Developer Mode or elevation; skip that part when the OS refuses to create one.
            string victim = Path.Combine(dir, "victim.txt");
            File.WriteAllText(victim, "original");
            string link = Path.Combine(dir, "linked.json");
            bool linkMade;
            try { File.CreateSymbolicLink(link, victim); linkMade = true; }
            catch { linkMade = false; }
            if (linkMade)
            {
                bool refused = false;
                try { EnsureNotRedirected(link, enforce: true); }
                catch (IOException) { refused = true; }
                if (!refused) problems.Add("link not refused");
                try { EnsureNotRedirected(link, enforce: false); }
                catch { problems.Add("link refused while not enforced"); }
                if (File.ReadAllText(victim) != "original") problems.Add("link target modified");
            }
        }
        catch (Exception ex)
        {
            problems.Add(ex.GetType().Name + ": " + ex.Message);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
        detail = problems.Count == 0 ? "ok" : string.Join("; ", problems);
        return problems.Count == 0;
    }
}
