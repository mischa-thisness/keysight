# Required parameters:
# @raycast.schemaVersion 1
# @raycast.title KeySightWin Shortcut HUD
# @raycast.mode silent
# @raycast.icon ⌨️
# @raycast.packageName KeySightWin

$candidates = @(
    (Join-Path $env:LOCALAPPDATA "KeySightWin\KeySightWin.exe"),
    (Join-Path $PSScriptRoot "..\KeySightWin\publish\KeySightWin.exe"),
    (Join-Path $PSScriptRoot "..\KeySightWin\bin\Release\net8.0-windows10.0.19041.0\KeySightWin.exe")
)
$exe = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if ($exe) {
    & $exe toggle
} else {
    $cli = Join-Path $PSScriptRoot "..\bin\keysight.ps1"
    if (Test-Path $cli) {
        & $cli toggle
    } else {
        Write-Error "KeySightWin.exe not found. Build or install KeySightWin first."
        exit 1
    }
}
