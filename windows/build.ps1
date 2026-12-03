#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Build and publish KeySightWin (.NET 10 WPF single-file) into windows/KeySightWin/publish.
    Supports live hot-redeploy via publish_stage when -RestartTray is passed.
    This is a development build inside the repository. To install it (and to run it at logon,
    optionally elevated) use windows/install.ps1, which copies it out of the repository first.
#>
param(
    [switch]$RestartTray
)

$ErrorActionPreference = 'Stop'
$projectDir = Join-Path $PSScriptRoot 'KeySightWin'
$publishDir = Join-Path $projectDir 'publish'
$stageDir   = Join-Path $projectDir 'publish_stage'

Write-Host "==> Publishing KeySightWin to $stageDir ..."
& dotnet publish (Join-Path $projectDir 'KeySightWin.csproj') `
    -c Release -r win-x64 --self-contained false `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -o $stageDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

. (Join-Path $PSScriptRoot 'install-helpers.ps1')
$publishedExe = Join-Path $publishDir 'KeySightWin.exe'

# A running KeySightWin.exe cannot be overwritten. Without -RestartTray, stop here with a clear message instead of
# failing half-way through the copy (the new build stays in publish_stage until the next run).
if (-not $RestartTray) {
    $runningFromPublish = Get-Process KeySightWin -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -and (Test-SameDir $_.Path $publishedExe) }
    if ($runningFromPublish) {
        throw "KeySightWin is running from $publishDir (pid $(@($runningFromPublish.Id) -join ', ')). Quit it from the tray menu, or re-run with -RestartTray to stop and restart it."
    }
}

$task = $null
if ($RestartTray) {
    $task = Get-KeySightTask
    $taskExe = Get-KeySightTaskExe $task
    if ($taskExe -and -not (Test-SameDir $taskExe (Join-Path $publishDir 'KeySightWin.exe'))) {
        Write-Warning "\KeySightWin-Tray starts $taskExe, not this build. Run .\windows\install.ps1 (add -Elevated if it was installed elevated) to update the installed copy."
    }
    elseif ($task -and $task.Principal.RunLevel -eq 'Highest') {
        Write-Warning "\KeySightWin-Tray runs elevated from the repository's publish folder, which any program running as you can modify. Re-install with .\windows\install.ps1 -Elevated from an elevated PowerShell."
    }
    # The ScheduledTasks cmdlets instead of schtasks.exe: a native command writing to stderr under
    # $ErrorActionPreference = 'Stop' aborts Windows PowerShell 5.1 when the task does not exist.
    if ($task) {
        Write-Host "==> Stopping \KeySightWin-Tray ..."
        $task | Stop-ScheduledTask -ErrorAction SilentlyContinue
    }
    Get-Process KeySightWin -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 400
}

New-Item -ItemType Directory -Force -Path $publishDir | Out-Null
try {
    Copy-Item -Path (Join-Path $stageDir '*') -Destination $publishDir -Recurse -Force
}
catch {
    throw "Could not copy the new build into $publishDir ($($_.Exception.Message)). Is KeySightWin.exe still running from there? It is kept in $stageDir."
}
Remove-Item -Recurse -Force $stageDir -ErrorAction SilentlyContinue

Write-Host "==> Published: $(Join-Path $publishDir 'KeySightWin.exe')"

if ($RestartTray) {
    if ($task) {
        Write-Host "==> Restarting \KeySightWin-Tray ..."
        $task | Start-ScheduledTask -ErrorAction SilentlyContinue
    }
    else {
        # No logon task (windows/install.ps1 registers one): start this build in the tray instead.
        Write-Host "==> No \KeySightWin-Tray task; starting $publishedExe --tray ..."
        Start-Process -FilePath $publishedExe -ArgumentList '--tray'
    }
    Start-Sleep -Milliseconds 900
    Get-Process KeySightWin -ErrorAction SilentlyContinue | Select-Object Name, Id, Path
}
