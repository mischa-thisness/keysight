param([Parameter(ValueFromRemainingArguments = $true)][string[]]$ArgsList)

if (-not $ArgsList -or $ArgsList.Count -eq 0) { $ArgsList = @("toggle") }
$first = $ArgsList[0].TrimStart('-').ToLowerInvariant()

if ($first -in @("help", "h")) {
@"
KeySightWin CLI — Native Windows 11 Shortcut Overlay, Auditor & Trainer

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
  keysight refresh             Rescan live UI menus, configs & Q12 HE EEPROM
  keysight audit               Print live Windows shortcut conflict & occupancy JSON
  keysight conflicts           Alias for 'audit'
  keysight status              Inspect running tray, elevation, Q12 HE & mastery status
"@ | Write-Output
    exit 0
}

$cmd = ($ArgsList -join " ").TrimStart('-')
$utf8 = [System.Text.UTF8Encoding]::new($false)

try {
    # Identification only: the server may identify this client but never impersonate it.
    $client = [System.IO.Pipes.NamedPipeClientStream]::new(".", "KeySightWin_IPC_v1", [System.IO.Pipes.PipeDirection]::InOut,
        [System.IO.Pipes.PipeOptions]::None, [System.Security.Principal.TokenImpersonationLevel]::Identification)
    $client.Connect(1500)

    # Talk only to a pipe owned by the current user (KeySightWin sets itself as owner), never to a pipe that
    # another account created under the same name. Works on Windows PowerShell 5.1 and PowerShell 7.
    if ($client.PSObject.Methods['GetAccessControl']) { $pipeSec = $client.GetAccessControl() }
    else { $pipeSec = [System.IO.Pipes.PipesAclExtensions]::GetAccessControl($client) }
    $owner = $pipeSec.GetOwner([System.Security.Principal.SecurityIdentifier])
    $me = [System.Security.Principal.WindowsIdentity]::GetCurrent().User
    if (-not $owner -or -not $owner.Equals($me)) {
        $client.Dispose()
        throw "the KeySightWin_IPC_v1 pipe is not owned by the current user"
    }

    $req = $utf8.GetBytes($cmd + "`n")
    $client.Write($req, 0, $req.Length)
    $client.Flush()

    $ms = [System.IO.MemoryStream]::new()
    $buf = New-Object byte[] 4096
    while (($n = $client.Read($buf, 0, $buf.Length)) -gt 0) {
        $ms.Write($buf, 0, $n)
    }
    $client.Dispose()
    Write-Output ($utf8.GetString($ms.ToArray()).TrimEnd())
    exit 0
}
catch {
    $msg = ($_.Exception.Message -replace '"', '\"')
    Write-Error "{`"error`":`"KeySightWin is not running ($msg). Launch via Start Menu or schtasks /run /tn \\KeySightWin-Tray.`"}"
    exit 1
}
