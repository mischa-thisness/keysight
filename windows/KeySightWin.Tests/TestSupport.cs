using System.IO;
using KeySightWin.Engine;
using Xunit;

// Several tests set process-wide environment variables (KEYSIGHT_CONFIG_DIR and friends).
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace KeySightWin.Tests;

/// <summary>
/// Points KEYSIGHT_CONFIG_DIR at a fresh temp folder for one test and restores the environment afterwards,
/// so no test reads or writes the real ~/.config/keysight. An elevated KeySight ignores KEYSIGHT_CONFIG_DIR
/// by design, so these tests refuse to run elevated rather than touch the real folder.
/// </summary>
public sealed class TempConfigDir : IDisposable
{
    private static readonly string[] IsolatedVars =
        { "KEYSIGHT_CONFIG_DIR", "KEYSIGHT_MCP_TOKEN", "KEYSIGHT_MCP_PORT", "KEYSIGHT_MCP_URL" };

    private readonly Dictionary<string, string?> _saved = new();

    public string Path { get; }

    public TempConfigDir()
    {
        if (SafeFile.ProcessIsElevated)
            throw new InvalidOperationException("Run the KeySightWin tests from a non-elevated prompt: an elevated process ignores KEYSIGHT_CONFIG_DIR and would use the real config folder.");
        foreach (var v in IsolatedVars)
        {
            _saved[v] = Environment.GetEnvironmentVariable(v);
            Environment.SetEnvironmentVariable(v, null);
        }
        Path = TempDir.Create("keysight-cfg");
        Environment.SetEnvironmentVariable("KEYSIGHT_CONFIG_DIR", Path);
    }

    public void Dispose()
    {
        foreach (var kv in _saved) Environment.SetEnvironmentVariable(kv.Key, kv.Value);
        TempDir.Delete(Path);
    }
}

public static class TempDir
{
    public static string Create(string prefix)
    {
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"{prefix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static void Delete(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch { }
    }
}

public static class RepoFiles
{
    /// <summary>Finds a file by its repository-relative path, walking up from the test output folder.</summary>
    public static string Find(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            string candidate = System.IO.Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException($"{relative} not found above {AppContext.BaseDirectory}");
    }
}
