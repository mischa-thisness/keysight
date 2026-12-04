#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Remove what windows\install.ps1 added: the \KeySightWin-Tray logon task, the install folders
    and their PATH entries.
.DESCRIPTION
    Run it from an elevated PowerShell if KeySight was installed with -Elevated (the Program Files
    folder and the elevated task can only be removed by an administrator).

    Your settings and progress are kept: ~/.config/keysight (shared config, custom shortcuts,
    trainer stats, agent token) and %LOCALAPPDATA%\KeySightWin (app state and log). Delete those
    folders yourself if you want them gone.
.PARAMETER KeepTask
    Leave the \KeySightWin-Tray task registered.
#>
[CmdletBinding()]
param(
    [switch]$KeepTask
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3.0
. (Join-Path $PSScriptRoot 'install-helpers.ps1')

$isAdmin = Test-IsAdministrator
$machineDir = Get-KeySightMachineDir
$userDir = Get-KeySightUserDir
$task = Get-KeySightTask

$needsAdmin = (Test-Path -LiteralPath $machineDir) -or
    (-not $KeepTask -and $task -and $task.Principal.RunLevel -eq 'Highest')
if ($needsAdmin -and -not $isAdmin) {
    throw "KeySight was installed elevated. Open PowerShell with ""Run as administrator"" and run .\windows\uninstall.ps1 again."
}

$stopDirs = @($machineDir, $userDir)
$taskExe = Get-KeySightTaskExe $task
if ($taskExe) { $stopDirs += Split-Path -Parent $taskExe }
Write-Host "==> Stopping running KeySightWin ..."
Stop-KeySightFrom $stopDirs

if ($task -and -not $KeepTask) {
    Write-Host "==> Removing \$KeySightTaskName (it started $taskExe) ..."
    Unregister-ScheduledTask -TaskName $KeySightTaskName -TaskPath $KeySightTaskFolder -Confirm:$false
}
if (Remove-KeySightRunEntry) { Write-Host "==> Removed the KeySight Startup (Run) entry" }

foreach ($dir in @($machineDir, $userDir)) {
    if (Remove-UserPathEntry $dir) { Write-Host "==> Removed $dir from your PATH" }
    if (Test-Path -LiteralPath $dir) {
        Write-Host "==> Deleting $dir ..."
        Remove-Item -LiteralPath $dir -Recurse -Force
    }
}

Write-Host "==> KeySight removed. Settings and progress were kept in ~/.config/keysight and $(Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'KeySightWin')."
