# Required parameters:
# @raycast.schemaVersion 1
# @raycast.title KeySightWin Shortcut HUD
# @raycast.mode silent
# @raycast.icon ⌨️
# @raycast.packageName KeySightWin

# Installed copies (windows/install.ps1, per-user or -Elevated) first, then repository builds.
# %LOCALAPPDATA%\KeySightWin is the app's data folder, not an install location.
$candidates = @(
    (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) "Programs\KeySight\KeySightWin.exe"),
    (Join-Path ([Environment]::GetFolderPath('ProgramFiles')) "KeySight\KeySightWin.exe"),
    (Join-Path $PSScriptRoot "..\KeySightWin\publish\KeySightWin.exe"),
    (Join-Path $PSScriptRoot "..\KeySightWin\bin\Release\net10.0-windows\KeySightWin.exe")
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
