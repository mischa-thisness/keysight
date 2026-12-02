# Shared helpers for windows\install.ps1 and windows\uninstall.ps1 (dot-sourced, not run directly).

$script:KeySightTaskName = 'KeySightWin-Tray'
$script:KeySightTaskFolder = '\'

function Test-IsAdministrator {
    $id = [System.Security.Principal.WindowsIdentity]::GetCurrent()
    try {
        return (New-Object System.Security.Principal.WindowsPrincipal($id)).IsInRole(
            [System.Security.Principal.WindowsBuiltInRole]::Administrator)
    }
    finally { $id.Dispose() }
}

# Install folders. Known-folder lookups are used instead of $env:ProgramFiles / $env:LOCALAPPDATA,
# which any program running as the user can override in HKCU\Environment.
function Get-KeySightMachineDir {
    Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'KeySight'
}

function Get-KeySightUserDir {
    Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\KeySight'
}

function Get-KeySightTask {
    Get-ScheduledTask -TaskName $script:KeySightTaskName -TaskPath $script:KeySightTaskFolder -ErrorAction SilentlyContinue
}

function Get-KeySightTaskExe($task) {
    if (-not $task) { return $null }
    $action = @($task.Actions) | Select-Object -First 1
    if (-not $action -or -not $action.Execute) { return $null }
    return [Environment]::ExpandEnvironmentVariables($action.Execute.Trim('"'))
}

# Stops KeySightWin.exe processes that run from one of the given folders.
function Stop-KeySightFrom([string[]]$dirs) {
    $task = Get-KeySightTask
    if ($task) { Stop-ScheduledTask -TaskName $script:KeySightTaskName -TaskPath $script:KeySightTaskFolder -ErrorAction SilentlyContinue }
    $prefixes = $dirs | ForEach-Object { $_.TrimEnd('\') + '\' }
    Get-Process KeySightWin -ErrorAction SilentlyContinue | Where-Object {
        $p = $_.Path
        $p -and ($prefixes | Where-Object { $p.StartsWith($_, [StringComparison]::OrdinalIgnoreCase) })
    } | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 400
}

function Get-UserPathEntries {
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment')
    if (-not $key) { return @() }
    try {
        $raw = [string]$key.GetValue('Path', '', [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
        return @($raw -split ';' | Where-Object { $_ })
    }
    finally { $key.Dispose() }
}

function Set-UserPathEntries([string[]]$entries) {
    $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey('Environment')
    try {
        # ExpandString keeps entries such as %USERPROFILE%\bin working.
        $key.SetValue('Path', ($entries -join ';'), [Microsoft.Win32.RegistryValueKind]::ExpandString)
    }
    finally { $key.Dispose() }
    # Setting a user variable through .NET broadcasts WM_SETTINGCHANGE, so new terminals see the new PATH.
    [Environment]::SetEnvironmentVariable('KEYSIGHT_INSTALL_PATH_REFRESH', $null, 'User')
}

function Test-SameDir([string]$a, [string]$b) {
    [Environment]::ExpandEnvironmentVariables($a).TrimEnd('\') -ieq [Environment]::ExpandEnvironmentVariables($b).TrimEnd('\')
}

function Add-UserPathEntry([string]$dir) {
    $entries = @(Get-UserPathEntries)
    if ($entries | Where-Object { Test-SameDir $_ $dir }) { return $false }
    Set-UserPathEntries (@($entries) + $dir)
    return $true
}

function Remove-UserPathEntry([string]$dir) {
    $entries = @(Get-UserPathEntries)
    $kept = @($entries | Where-Object { -not (Test-SameDir $_ $dir) })
    if ($kept.Count -eq $entries.Count) { return $false }
    Set-UserPathEntries $kept
    return $true
}

# Per-user Startup entry that the Settings toggle adds when no \KeySightWin-Tray task exists.
function Remove-KeySightRunEntry {
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software\Microsoft\Windows\CurrentVersion\Run', $true)
    if (-not $key) { return $false }
    try {
        if ($null -eq $key.GetValue('KeySight')) { return $false }
        $key.DeleteValue('KeySight', $false)
        return $true
    }
    finally { $key.Dispose() }
}
