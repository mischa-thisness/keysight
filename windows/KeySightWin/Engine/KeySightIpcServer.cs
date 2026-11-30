using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace KeySightWin.Engine;

/// <summary>
/// Named Pipe IPC server (\\.\pipe\KeySightWin_IPC_v1) with ACL permitting non-elevated CLI
/// (`keysight toggle|show|hide|search|train|quiz|tours|xray|strip|keychron|settings|refresh|audit|status`)
/// to command elevated KeySightWin cleanly.
/// </summary>
public sealed class KeySightIpcServer : IDisposable
{
    public const string PipeName = "KeySightWin_IPC_v1";
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Func<string, Task<string>> _handler;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loopTask;

    public KeySightIpcServer(Func<string, Task<string>> handler)
    {
        _handler = handler;
        _loopTask = Task.Run(ListenLoopAsync);
    }

    private static NamedPipeServerStream CreateSecuredPipe()
    {
        var ps = new PipeSecurity();
        ps.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));
        ps.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize,
            AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(
            PipeName,
            PipeDirection.InOut,
            4,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            0,
            0,
            ps);
    }

    private async Task ListenLoopAsync()
    {
        var reqBuf = new byte[2048];
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await using var pipe = CreateSecuredPipe();
                await pipe.WaitForConnectionAsync(_cts.Token);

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
                await Task.Delay(120);
            }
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
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            client.Connect(1500);
            byte[] req = Utf8NoBom.GetBytes(cmd + "\n");
            client.Write(req, 0, req.Length);

            using var ms = new MemoryStream();
            var buf = new byte[4096];
            int n;
            while ((n = client.Read(buf, 0, buf.Length)) > 0)
                ms.Write(buf, 0, n);
            Console.Write(Utf8NoBom.GetString(ms.ToArray()));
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

    public void Dispose()
    {
        _cts.Cancel();
        try
        {
            using var wake = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut);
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
