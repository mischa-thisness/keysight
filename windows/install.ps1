#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Install KeySightWin outside the repository, put the keysight CLI on your PATH and register
    the \KeySightWin-Tray logon task.
.DESCRIPTION
    Copies the published app (run .\windows\build.ps1 first) into an install folder and registers
    the \KeySightWin-Tray scheduled task from windows\KeySightWin-Tray.xml.

    Default, no administrator rights needed:
        Installs to %LOCALAPPDATA%\Programs\KeySight. The task runs KeySight with normal rights.

    -Elevated, run from an elevated PowerShell ("Run as administrator"):
        Installs to %ProgramFiles%\KeySight, which only Administrators and SYSTEM can write, and
        registers the task with RunLevel HighestAvailable so shortcuts also work inside
        administrator windows. The elevated task is never pointed at the repository or at a
        folder under your user profile. It still runs with your user environment, and .NET reads
        per-user variables such as DOTNET_ROOT and the CORECLR_* profiler settings, so a program
        already running as you can still get code into the elevated process. Use -Elevated only
        if you accept that; the default install does not run elevated.

    Re-run the script to upgrade. It replaces an existing \KeySightWin-Tray task, including an
    older hand-made one that started KeySightWin.exe from the repository's publish folder.
    windows\uninstall.ps1 removes everything this script adds.
.PARAMETER Elevated
    Install under Program Files and run the logon task elevated. Needs an elevated PowerShell.
.PARAMETER PublishDir
    Folder that holds the published KeySightWin.exe. Default: windows\KeySightWin\publish.
.PARAMETER NoAutostart
    Copy the files and update PATH, but do not register the logon task.
.PARAMETER NoPath
    Do not add the install folder to your user PATH.
.PARAMETER NoStart
    Do not start KeySight after installing.
.PARAMETER UserId
    Account the logon task runs for. Default: the current user.
.EXAMPLE
    .\windows\build.ps1
    .\windows\install.ps1
.EXAMPLE
    # From an elevated PowerShell:
    .\windows\install.ps1 -Elevated
#>
[CmdletBinding()]
param(
    [switch]$Elevated,
    [string]$PublishDir = (Join-Path $PSScriptRoot 'KeySightWin\publish'),
    [switch]$NoAutostart,
    [switch]$NoPath,
    [switch]$NoStart,
    [string]$UserId = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3.0
. (Join-Path $PSScriptRoot 'install-helpers.ps1')

$templatePath = Join-Path $PSScriptRoot 'KeySightWin-Tray.xml'
$icacls = Join-Path ([Environment]::GetFolderPath('System')) 'icacls.exe'
$isAdmin = Test-IsAdministrator

$srcExe = Join-Path $PublishDir 'KeySightWin.exe'
if (-not (Test-Path -LiteralPath $srcExe -PathType Leaf)) {
    throw "KeySightWin.exe not found in $PublishDir. Run .\windows\build.ps1 first."
}

if ($Elevated) {
    if (-not $isAdmin) {
        throw 'The elevated install needs administrator rights. Open PowerShell with "Run as administrator" and run .\windows\install.ps1 -Elevated again, or leave out -Elevated for a per-user install.'
    }
    Write-Warning 'The elevated task runs with your user environment. .NET reads per-user variables such as DOTNET_ROOT and CORECLR_* profiler settings, so any program running as you can still get code into the elevated KeySight. Install without -Elevated unless you need shortcuts in administrator windows.'
    $dest = Get-KeySightMachineDir
    $otherDest = Get-KeySightUserDir
    $runLevel = 'HighestAvailable'
}
else {
    $dest = Get-KeySightUserDir
    $otherDest = Get-KeySightMachineDir
    $runLevel = 'LeastPrivilege'
}
$destExe = Join-Path $dest 'KeySightWin.exe'

$existing = Get-KeySightTask
if ($existing) {
    $oldExe = Get-KeySightTaskExe $existing
    if (-not $NoAutostart -and $existing.Principal.RunLevel -eq 'Highest' -and -not $isAdmin) {
        throw "An elevated \$KeySightTaskName task already exists and only an administrator can replace it. Run .\windows\install.ps1 -Elevated from an elevated PowerShell, or remove the old task first with .\windows\uninstall.ps1 (elevated)."
    }
    if ($oldExe -and -not (Test-SameDir $oldExe $destExe)) {
        Write-Host "==> Replacing the existing \$KeySightTaskName task, which started $oldExe"
    }
}

Write-Host "==> Stopping running KeySightWin ..."
$stopDirs = @($dest)
if ($existing -and (Get-KeySightTaskExe $existing)) { $stopDirs += Split-Path -Parent (Get-KeySightTaskExe $existing) }
Stop-KeySightFrom $stopDirs

Write-Host "==> Installing to $dest ..."
New-Item -ItemType Directory -Force -Path $dest | Out-Null
if ($Elevated) {
    # Only Administrators (S-1-5-32-544) and SYSTEM (S-1-5-18) may write; Users (S-1-5-32-545) may read
    # and run. Inherited entries are removed so nothing from the parent can widen this.
    & $icacls $dest /inheritance:r /grant:r '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' /Q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "icacls could not restrict $dest (exit code $LASTEXITCODE)." }
}

Copy-Item -Path (Join-Path $PublishDir '*') -Destination $dest -Recurse -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'bin\keysight.cmd'), (Join-Path $PSScriptRoot 'bin\keysight.ps1') -Destination $dest -Force

if ($Elevated) {
    # Files left over from an earlier install get the folder's ACL and owner as well.
    & $icacls (Join-Path $dest '*') /reset /T /C /Q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "icacls could not reset permissions under $dest (exit code $LASTEXITCODE)." }
    & $icacls $dest /setowner '*S-1-5-32-544' /T /C /Q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "icacls could not set the owner of $dest (exit code $LASTEXITCODE)." }
}

if (-not $NoPath) {
    if (Remove-UserPathEntry $otherDest) { Write-Host "==> Removed $otherDest from your PATH" }
    if (Add-UserPathEntry $dest) { Write-Host "==> Added $dest to your PATH (open a new terminal to use 'keysight')" }
}

if (-not $NoAutostart) {
    Write-Host "==> Registering \$KeySightTaskName ($runLevel) ..."
    [xml]$doc = Get-Content -LiteralPath $templatePath -Raw -Encoding UTF8
    foreach ($c in @($doc.SelectNodes('//comment()'))) { [void]$c.ParentNode.RemoveChild($c) }
    # Task Scheduler receives the XML as a UTF-16 string, so drop the UTF-8 declaration.
    if ($doc.FirstChild -is [System.Xml.XmlDeclaration]) { [void]$doc.RemoveChild($doc.FirstChild) }
    $taskXml = $doc.OuterXml
    $taskXml = $taskXml.Replace('__USER_ID__', [System.Security.SecurityElement]::Escape($UserId))
    $taskXml = $taskXml.Replace('__RUN_LEVEL__', $runLevel)
    $taskXml = $taskXml.Replace('__EXE__', [System.Security.SecurityElement]::Escape($destExe))
    $taskXml = $taskXml.Replace('__WORKDIR__', [System.Security.SecurityElement]::Escape($dest))
    Register-ScheduledTask -TaskName $KeySightTaskName -TaskPath $KeySightTaskFolder -Xml $taskXml -Force | Out-Null

    $check = Get-KeySightTask
    if (-not $check -or -not (Test-SameDir (Get-KeySightTaskExe $check) $destExe)) {
        throw "\$KeySightTaskName was not registered with $destExe."
    }
    # The task replaces a Startup (Run) entry added from Settings, so KeySight does not start twice.
    if (Remove-KeySightRunEntry) { Write-Host "==> Removed the KeySight Startup (Run) entry; the task starts KeySight now" }
}
elseif ($existing -and -not (Test-SameDir (Get-KeySightTaskExe $existing) $destExe)) {
    Write-Warning "\$KeySightTaskName still starts $(Get-KeySightTaskExe $existing). Run .\windows\uninstall.ps1 or re-run without -NoAutostart to replace it."
}

if (Test-Path -LiteralPath (Join-Path $otherDest 'KeySightWin.exe')) {
    Write-Warning "An older KeySight install is still in $otherDest. Remove it with .\windows\uninstall.ps1 before re-installing if you no longer need it."
}

if (-not $NoStart) {
    if (-not $NoAutostart) {
        Start-ScheduledTask -TaskName $KeySightTaskName -TaskPath $KeySightTaskFolder
    }
    else {
        Start-Process -FilePath $destExe -ArgumentList '--tray' -WorkingDirectory $dest
    }
}

Write-Host "==> Installed: $destExe"
if (-not $NoAutostart) { Write-Host "    KeySight starts at logon via \$KeySightTaskName ($runLevel). Turn this off in Settings > Appearance & Startup." }
