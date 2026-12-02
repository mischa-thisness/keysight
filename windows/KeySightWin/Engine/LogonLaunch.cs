using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace KeySightWin.Engine;

/// <summary>
/// "Launch at Logon" for Windows, read from and applied to the real mechanism:
/// the \KeySightWin-Tray scheduled task registered by windows\install.ps1 (possibly elevated), or,
/// when no task exists, a per-user Run entry (HKCU\...\Run\KeySight) that starts this exe with normal rights.
/// The app never creates an elevated task itself; that is install.ps1 -Elevated's job.
/// </summary>
public static class LogonLaunch
{
    public const string TaskName = @"\KeySightWin-Tray";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "KeySight";

    public enum TaskState { Missing, Enabled, Disabled, Unknown }

    public sealed record Status(TaskState Task, bool RunEntry, string? Error = null)
    {
        public bool Enabled => Task == TaskState.Enabled || RunEntry;

        public string Describe() => Task switch
        {
            TaskState.Enabled => "Starts via the \\KeySightWin-Tray scheduled task.",
            TaskState.Disabled => RunEntry ? "Starts via your Startup (Run) entry; the \\KeySightWin-Tray task is disabled." : "The \\KeySightWin-Tray task is disabled.",
            TaskState.Unknown => "Could not read the \\KeySightWin-Tray task.",
            _ => RunEntry ? "Starts via your Startup (Run) entry, with normal rights." : "Not set up. Turning this on adds a Startup (Run) entry; windows\\install.ps1 sets up the scheduled task."
        };
    }

    // Full path: with a bare name Windows would search the app folder first.
    private static string SchtasksPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "schtasks.exe");

    private static (int ExitCode, string Output) RunSchtasks(string arguments, int timeoutMs = 8000)
    {
        var psi = new ProcessStartInfo(SchtasksPath, arguments)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("schtasks.exe did not start.");
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeoutMs))
        {
            try { p.Kill(); } catch { }
            throw new TimeoutException("schtasks.exe did not finish in time.");
        }
        return (p.ExitCode, (stdout.Result + stderr.Result).Trim());
    }

    /// <summary>Reads the task's Enabled flag from its XML definition (the XML is not localized).</summary>
    public static TaskState QueryTask()
    {
        try
        {
            var (code, output) = RunSchtasks($"/query /tn \"{TaskName}\" /xml");
            if (code != 0) return TaskState.Missing;
            return ParseTaskEnabled(output) ? TaskState.Enabled : TaskState.Disabled;
        }
        catch
        {
            return TaskState.Unknown;
        }
    }

    /// <summary>Task XML: Settings/Enabled, which defaults to true when absent.</summary>
    public static bool ParseTaskEnabled(string taskXml)
    {
        var settings = Regex.Match(taskXml, @"<Settings>(.*?)</Settings>", RegexOptions.Singleline);
        if (!settings.Success) return true;
        var enabled = Regex.Match(settings.Groups[1].Value, @"<Enabled>\s*(true|false)\s*</Enabled>", RegexOptions.IgnoreCase);
        return !enabled.Success || enabled.Groups[1].Value.Equals("true", StringComparison.OrdinalIgnoreCase);
    }

    public static bool RunEntryPresent()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(RunValueName) is string s && !string.IsNullOrWhiteSpace(s);
        }
        catch { return false; }
    }

    public static Status Query() => new(QueryTask(), RunEntryPresent());

    /// <summary>
    /// Turns launch at logon on or off and returns the state read back afterwards, with an error
    /// message when the change did not take effect.
    /// </summary>
    public static Status SetEnabled(bool enable)
    {
        string? error = null;
        var task = QueryTask();
        try
        {
            if (task is TaskState.Enabled or TaskState.Disabled)
            {
                if ((task == TaskState.Enabled) != enable)
                {
                    var (code, output) = RunSchtasks($"/change /tn \"{TaskName}\" {(enable ? "/enable" : "/disable")}");
                    if (code != 0)
                        error = $"schtasks could not {(enable ? "enable" : "disable")} {TaskName} (exit code {code}). " +
                                (string.IsNullOrEmpty(output) ? "" : output + " ") +
                                "An elevated task can only be changed from an elevated KeySight or an elevated PowerShell (windows\\install.ps1 -Elevated / uninstall.ps1).";
                }
                // The task is the mechanism; drop a leftover Run entry so it cannot start a second copy.
                RemoveRunEntry();
            }
            else if (task == TaskState.Missing)
            {
                if (enable) SetRunEntry();
                else RemoveRunEntry();
            }
            else
            {
                error = $"Could not read {TaskName}, so nothing was changed.";
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        var after = Query();
        if (error == null && after.Enabled != enable)
            error = $"Launch at logon is still {(after.Enabled ? "on" : "off")}. {after.Describe()}";
        return after with { Error = error };
    }

    private static void SetRunEntry()
    {
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot tell where KeySightWin.exe is.");
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        key.SetValue(RunValueName, $"\"{exe}\" --tray", RegistryValueKind.String);
    }

    private static void RemoveRunEntry()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        key?.DeleteValue(RunValueName, throwOnMissingValue: false);
    }
}
