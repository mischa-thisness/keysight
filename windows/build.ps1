#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Build and publish KeySightWin (.NET 8 WPF single-file) into windows/KeySightWin/publish.
    Supports live hot-redeploy via publish_stage when -RestartTray is passed.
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

if ($RestartTray) {
    Write-Host "==> Stopping \KeySightWin-Tray ..."
    schtasks /End /TN "\KeySightWin-Tray" 2>$null | Out-Null
    Get-Process KeySightWin -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 400
}

New-Item -ItemType Directory -Force -Path $publishDir | Out-Null
Copy-Item -Path (Join-Path $stageDir '*') -Destination $publishDir -Recurse -Force
Remove-Item -Recurse -Force $stageDir -ErrorAction SilentlyContinue

Write-Host "==> Published: $(Join-Path $publishDir 'KeySightWin.exe')"

if ($RestartTray) {
    Write-Host "==> Restarting \KeySightWin-Tray ..."
    schtasks /Run /TN "\KeySightWin-Tray" | Out-Null
    Start-Sleep -Milliseconds 900
    Get-Process KeySightWin -ErrorAction SilentlyContinue | Select-Object Name, Id, Path
}
