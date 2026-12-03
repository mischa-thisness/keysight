using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace KeySightWin.Engine;

/// <summary>
/// Named Pipe IPC server (\\.\pipe\KeySightWin_IPC_v1) that lets the CLI
/// (`keysight toggle|show|hide|search|train|quiz|tours|xray|strip|keychron|settings|refresh|audit|status`),
/// elevated or not, command KeySightWin. Only the signed-in user's own SID may connect (network logons are
/// denied), the pipe is owned by that SID so clients can verify the server, the first instance is created with
/// FILE_FLAG_FIRST_PIPE_INSTANCE so a pre-created (squatted) pipe is detected, and the next instance is always
/// listening before the current one is disposed, so the name is never left unowned.
/// </summary>
public sealed class KeySightIpcServer : IDisposable
{
    public const string PipeName = "KeySightWin_IPC_v1";
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Func<string, Task<string>> _handler;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loopTask;

    public KeySightIpcServer(Func<string, Task<string>> handler) : this(handler, PipeName) { }

    /// <summary>Tests pass a unique pipe name so they never touch a running KeySightWin.</summary>
    internal KeySightIpcServer(Func<string, Task<string>> handler, string pipeName)
    {
        _handler = handler;
        _pipeName = pipeName;
        _loopTask = Task.Run(ListenLoopAsync);
    }

    /// <summary>
    /// Pipe security: the current user's SID only (FullControl so this process can add instances, elevated or
    /// not), an explicit deny for NETWORK logons, and that SID as owner so clients can check who serves the pipe.
    /// </summary>
    internal static PipeSecurity BuildPipeSecurity()
    {
        SecurityIdentifier user = WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("No user SID for the current process.");
        var ps = new PipeSecurity();
        ps.SetOwner(user);
        ps.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Deny));
        ps.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        return ps;
    }

    private NamedPipeServerStream CreateSecuredPipe(bool firstInstance)
    {
        var options = PipeOptions.Asynchronous;
        if (firstInstance) options |= PipeOptions.FirstPipeInstance;
        return NamedPipeServerStreamAcl.Create(
            _pipeName,
            PipeDirection.InOut,
            4,
            PipeTransmissionMode.Byte,
            options,
            0,
            0,
            BuildPipeSecurity());
    }

    private async Task ListenLoopAsync()
    {
        var reqBuf = new byte[2048];
        NamedPipeServerStream? listening = null;
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                if (listening == null)
                {
                    try
                    {
                        // No instance of ours is alive, so this must be the first instance of the name. If another
                        // process already created it, refuse to join and retry later instead of serving behind it.
                        listening = CreateSecuredPipe(firstInstance: true);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        PersistenceStore.Log($"[ipc] pipe name is already in use by another process; not serving ({ex.Message})");
                        try { await Task.Delay(5000, _cts.Token); } catch (OperationCanceledException) { break; }
                        continue;
                    }
                }

                NamedPipeServerStream? pipe = null;
                try
                {
                    await listening.WaitForConnectionAsync(_cts.Token);
                    pipe = listening;
                    listening = null;
                    // Put the next instance up before serving (and disposing) this one, so the name never lapses.
                    try { listening = CreateSecuredPipe(firstInstance: false); }
                    catch (Exception ex) { PersistenceStore.Log($"[ipc] could not create the next instance: {ex.Message}"); }

                    using var readCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                    readCts.CancelAfter(3000);

                    int n = await pipe.ReadAsync(reqBuf, 0, reqBuf.Length, readCts.Token);
                    if (n > 0)
                    {
                        string cmd = Utf8NoBom.GetString(reqBuf, 0, n).Trim();
                        if (!string.IsNullOrEmpty(cmd))
                        {
                            string reply = await _handler(cmd);
                            byte[] outBytes = Utf8NoBom.GetBytes(reply + "\n");
                            await pipe.WriteAsync(outBytes, 0, outBytes.Length, _cts.Token);
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    if (_cts.IsCancellationRequested) break;
                }
                catch (Exception ex)
                {
                    PersistenceStore.Log($"[ipc] error: {ex.Message}");
                    if (pipe == null && listening != null)
                    {
                        // WaitForConnectionAsync failed (for example a client connected and closed at once): that
                        // instance is unusable, so drop it and create a fresh one instead of retrying it forever.
                        try { await listening.DisposeAsync(); } catch { }
                        listening = null;
                    }
                    try { await Task.Delay(120, _cts.Token); } catch (OperationCanceledException) { break; }
                }
                finally
                {
                    if (pipe != null) await pipe.DisposeAsync();
                }
            }
        }
        finally
        {
            if (listening != null) await listening.DisposeAsync();
        }
    }

    private static readonly HashSet<string> CliCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "toggle", "show", "hide", "search", "train", "quiz", "tours",
        "xray", "strip", "keychron", "settings", "refresh", "audit", "conflicts", "status", "help", "-h", "--help"
    };

    public static bool IsCliInvocation(string[] args)
    {
        if (args.Length == 0) return false;
        string a = args[0].TrimStart('-');
        return CliCommands.Contains(args[0]) || CliCommands.Contains(a);
    }

    public static void TryAttachParentConsole()
    {
        try { AttachConsole(ATTACH_PARENT_PROCESS); } catch { }
    }

    public static int RunCli(string[] args)
    {
        if (!Console.IsOutputRedirected) AttachConsole(ATTACH_PARENT_PROCESS);
        else { try { Console.OutputEncoding = Utf8NoBom; } catch { } }
        string first = args[0].TrimStart('-').ToLowerInvariant();
        if (first is "help" or "h")
        {
            Console.WriteLine("""
            KeySightWin CLI — Native Windows Shortcut Overlay, Auditor, Trainer & MCP Server

            Usage:
              keysight toggle              Toggle Context HUD Overlay (Ctrl+Alt+Win+/)
              keysight show                Show Context HUD Overlay
              keysight hide                Hide Context HUD Overlay
              keysight search <query>      Open HUD pre-filtered to a feature/app/key
              keysight train               Open Interactive Live Keypress Trainer (Ctrl+Alt+Win+L)
              keysight quiz                Open 4-Choice Speed Quiz
              keysight tours               Open Guided App Tours
              keysight xray                Toggle Spatial X-Ray On-UI Badges (Ctrl+Alt+Win+X)
              keysight strip               Toggle Always-On Pinned Practice Strip (Ctrl+Alt+Win+H)
              keysight keychron            Open Keychron Q12 HE Firmware Studio (Ctrl+Alt+Win+G)
              keysight settings            Open KeySightWin Settings
              keysight refresh             Rescan live UI menus & local config files
              keysight audit               Print live Windows shortcut conflict & occupancy audit JSON
              keysight conflicts           Alias for 'audit'
              keysight status              Check running status, elevation, tray & Q12 HE HID state
              KeySightWin.exe --mcp        Run native zero-Python stdio MCP server
              KeySightWin.exe --mcp-config [http|stdio|claude|cursor|antigravity|codex|vscode]
            """);
            return 0;
        }

        string cmd = string.Join(" ", args);
        if (cmd.StartsWith("--")) cmd = cmd[2..];

        try
        {
            Console.Write(SendCommand(PipeName, cmd, 1500));
            return 0;
        }
        catch (Exception ex)
        {
            if (first == "status")
            {
                bool exists = File.Exists(PersistenceStore.StatePath);
                Console.WriteLine($"{{\"running\":false,\"state_path\":\"{PersistenceStore.StatePath.Replace("\\", "\\\\")}\",\"state_exists\":{exists.ToString().ToLowerInvariant()}}}");
                return 0;
            }
            Console.Error.WriteLine($"{{\"error\":\"KeySightWin is not running ({ex.Message}). Launch via Start Menu or schtasks /run /tn \\\"\\\\KeySightWin-Tray\\\".\"}}");
            return 1;
        }
    }

    /// <summary>
    /// Sends one command and returns the reply. The client only talks to a pipe owned by the current user
    /// (PipeOptions.CurrentUserOnly checks the owner SID the server sets) and lets the server identify, but
    /// never impersonate, it.
    /// </summary>
    internal static string SendCommand(string pipeName, string cmd, int timeoutMs)
    {
        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification);
        client.Connect(timeoutMs);
        byte[] req = Utf8NoBom.GetBytes(cmd + "\n");
        client.Write(req, 0, req.Length);

        using var ms = new MemoryStream();
        var buf = new byte[4096];
        int n;
        while ((n = client.Read(buf, 0, buf.Length)) > 0)
            ms.Write(buf, 0, n);
        return Utf8NoBom.GetString(ms.ToArray());
    }

    public void Dispose()
    {
        _cts.Cancel();
        try
        {
            using var wake = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut);
            wake.Connect(100);
        }
        catch { }
        try { _loopTask.Wait(300); } catch { }
        _cts.Dispose();
    }

    private const int ATTACH_PARENT_PROCESS = -1;
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);
}
