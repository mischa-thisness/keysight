# KeySightWin — Native Windows 11 Shortcut Overlay, Auditor, Trainer & MCP Server

**KeySightWin** is a 100% native .NET 10 WPF + Win32 Windows 11 companion to macOS `KeySight.app` (`us.thisness.keysight`), engineered for full feature, catalog, Keychron Q12 HE VIA v12 HID, and **embedded AI-native MCP / REST / OpenAPI 3.1 / SSE** parity.

## Zero-Conflict Triggers

| Trigger | Action | Notes |
| --- | --- | --- |
| **Hold Left `Ctrl` (0.55s)** | Instant Context Overlay Peek | Strictly `VK_LCONTROL`. Tap `Space` to pin open; release to dismiss. Zero collision with Raycast (`Double-Tap Win`) or Hex (`Right Alt`). |
| **Hold Left `Alt` (0.65s)** | Global Layers Peek | Strictly `VK_LMENU` — `Right Alt` (`VK_RMENU`) is untouched. Suppresses Alt menu-bar focus on release. |
| **`Ctrl + Alt + Win + /`** | Toggle Pinned Interactive HUD | Instant fuzzy search across all apps, live UI Automation menus, global layers & conflict audit (`⌃⌥⌘/` parity). |
| **`Ctrl + Alt + Win + L`** | Interactive Live Trainer Studio | Safe `WH_KEYBOARD_LL` keypress capture, 4-Choice Quiz (`1`–`4`/`Enter`), 9 Guided Tours & SM-2 Weak-Spot Dashboard (`⌃⌥⌘L` parity). |
| **`Ctrl + Alt + Win + X`** | Spatial X-Ray On-UI Badges | Floats glowing keycaps over visible buttons & controls in the focused window via Windows UI Automation (`⌃⌥⌘X` parity). |
| **`Ctrl + Alt + Win + H`** | Always-On Pinned Practice Strip | Whisper-thin floating bar of pinned shortcuts with `WS_EX_TRANSPARENT` click-through mode (`⌃⌥⌘H` parity). |
| **`Ctrl + Alt + Win + G`** | Keychron Q12 HE Firmware Studio | Direct native Win32 Raw HID (`0xFF60/0x61`, VIA v12) 8-layer keymap, knob, raw hex flash, macros M0–M15 & cross-OS JSON backup/restore (`⌃⌥⌘G` parity). |

## Live Synced Sources & Audit Engine

KeySightWin merges **271 curated shortcuts across 29 app & system profiles** plus live data from:
- **Windows UI Automation (`UIAutomationClient`)**: Live menu/ribbon/toolbar scraping + 1-click `InvokePattern` execution + Mouse-to-Shortcut Coach (`AutomationElement.FromPoint`)
- **Shared Cross-OS Config (`~/.config/keysight/`)**: `config.json`, `custom_shortcuts.json`, `keychron_profiles.json`. The tray app also writes `trainer_stats.json` there when an agent records trainer results through `keysight_trainer` (and `KeySightWin.exe --mcp` reads it when the tray app is closed), but keeps its own trainer deck in `state.json` and does not load that file at start-up
- **PowerToys**: All modules (`FancyZones`, `Peek`, `LightSwitch`, `Keyboard Manager`, etc.) with live enabled/disabled tracking
- **Hex (`%APPDATA%\hex\settings.json`)**: Right Alt dictation, Paste Last, Annotate, F19
- **Raycast**: Logs (`Double-Tap Win`), PowerShell Script Commands, and extensions
- **Windows Terminal, Antigravity / VS Code / CLI (`keybindings.json`)**
- **Google Chrome**: Local extension manifests + `Preferences` (`extensions.commands`)
- **Start Menu / Desktop `.lnk` binary HotKey headers**
- **Keychron Q12 HE USB Raw HID EEPROM** (`VID 0x3434`, `PID 0x0BC0`, VIA v12 — one-shot sync, zero idle USB polling)
- **Live Win32 `RegisterHotKey` Occupancy & Cross-Layer Conflict Audit** (`Audit & Conflicts` HUD scope + `keysight audit`)

Rebinding a Windows Terminal, VS Code / Antigravity or Antigravity CLI shortcut from the editor edits that app's settings file in place: KeySight reads it as JSONC (comments and trailing commas are fine), changes only the binding's `keys` value or adds one entry, and leaves every comment, blank line and the rest of the formatting as it was. A file that cannot be parsed is never written. Before every write (these files, Hex and PowerToys `settings.json`, SpaceWin `config.toml` and the Start Menu `.lnk`), KeySight copies the file to `<name>.keysight.<timestamp>.bak` in the same folder and keeps the newest five; the new contents go to a temporary file that then replaces the original, so an interrupted write never leaves a truncated file. Keys are written with each app's own names (`up`, `backspace`, `escape` / `esc`, `pageup` / `pgup`, `numpad1` / `numpad_1`); a key the target app has no name for is refused instead of written. A VS Code / Antigravity key sequence such as `ctrl+k ctrl+s` is read as one two-step shortcut (shown as `Ctrl K then Ctrl S`), never as the separate chords Ctrl+K and Ctrl+S, so it does not clash with Ctrl+S (Save) in the conflict audit or count as Save in usage tracking; rebinding it writes the whole sequence.

## Embedded AI Agent / MCP Server (`:18430` + Native `--mcp` Stdio)

When `KeySightWin.exe` is running, it automatically serves:
- **Streamable HTTP MCP:** `POST http://127.0.0.1:18430/mcp`
- **Native Zero-Python Stdio MCP:** `KeySightWin.exe --mcp` (proxies live `:18430/mcp` with full standalone config/catalog fallback)
- **MCP Client Config Printer:** `KeySightWin.exe --mcp-config [http|stdio|claude|cursor|antigravity|codex|vscode]` (HTTP snippets include the `Authorization: Bearer <token>` header every route requires; the per-install token is stored in `%USERPROFILE%\.config\keysight\agent_token` with a current-user-only ACL)
- **REST API v1 + OpenAPI 3.1 + Agent Manifest + SSE:** `/api/v1/status`, `/api/v1/shortcuts`, `/api/v1/apps`, `/api/v1/conflicts`, `/api/v1/config`, `/api/v1/events`, `/api/v1/tool/<name>`, `/openapi.json`, `/.well-known/agent.json`.

See [../../mcp/README.md](../../mcp/README.md) for full tool schemas and security guardrails.

## CLI Companion (`keysight`)

```powershell
keysight toggle            # Toggle Context HUD Overlay
keysight search "sleep"    # Open HUD pre-filtered to sleep/display commands
keysight train             # Open Interactive Live Keypress Trainer Arena
keysight quiz              # Open 4-Choice Speed Quiz
keysight tours             # Open Guided App Tours
keysight xray              # Toggle Spatial X-Ray On-UI Badges
keysight strip             # Toggle Pinned Practice Strip
keysight keychron          # Open Keychron Q12 HE Live Firmware Studio
keysight audit             # Print live Windows shortcut conflict & occupancy JSON
keysight conflicts         # Alias for 'audit'
keysight status            # Inspect live tray, elevation, Q12 HE & mastery status
KeySightWin.exe --mcp      # Run native zero-Python stdio MCP server
KeySightWin.exe --mcp-config http
```

## Saved State

Pins, mastery, trainer cards, overrides, UI-created custom shortcuts and settings live in `%LOCALAPPDATA%\KeySightWin\state.json`, which carries a `SchemaVersion` field. Fields missing from an older file take their defaults, and unknown fields are ignored. If the file cannot be read, KeySight never overwrites it: it is renamed to `state.corrupt-<timestamp>.json` in the same folder, the app starts with defaults, and a notice is shown and logged. A file written by a newer version is copied to `state.from-v<N>-<timestamp>.json` before this version saves over it. Items read from VS Code / Antigravity `keybindings.json` have ids derived from the entry's command and `when` clause (the key is added only when that pair occurs twice), the same on macOS, Windows and the MCP server (`spec/live_keybinding_ids.json`), so editing other lines of the file keeps overrides, pins and trainer history on the right command. Schema version 2 introduced these ids; on the first launch after upgrading, entries stored under the old position-based ids are moved to the new ids by matching them against the current `keybindings.json`.

## Build & Self-Test

```powershell
cd windows\KeySightWin
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
# A GUI-subsystem exe: wait for it and check the exit code (0 = every check passed).
$p = Start-Process .\publish\KeySightWin.exe -ArgumentList '--self-test' -Wait -PassThru
Get-Content "$env:TEMP\keysightwin-selftest.json"
$p.ExitCode
```

`--self-test` is isolated: state, log, status file and the shared config dir are redirected to a throwaway folder
under `%TEMP%` (deleted afterwards), and it reads neither your app configs nor the window in front nor an attached
Keychron, so its result is the same on every machine. `--diagnose` runs the machine-dependent checks (live chord
index with your configs and foreground app, chord lookup speed, Keychron snapshot) against a copy of `state.json`,
writes `%TEMP%\keysightwin-diagnose.json`, reports checks it cannot run as `skip`, and never writes your files.

## Install & Launch at Logon

```powershell
.\windows\build.ps1
.\windows\install.ps1             # per-user: %LOCALAPPDATA%\Programs\KeySight, normal rights
.\windows\install.ps1 -Elevated   # from an elevated PowerShell: %ProgramFiles%\KeySight, elevated task
.\windows\uninstall.ps1           # removes task, install folder and PATH entry; keeps your settings
```

`install.ps1` registers the `\KeySightWin-Tray` logon task from `windows\KeySightWin-Tray.xml` and adds the install folder (with `keysight.cmd`) to your user `PATH`. Elevation is opt-in: it lets KeySight see keystrokes in administrator windows, and the elevated task only ever starts the copy under Program Files, which only administrators can change.

**Settings → Appearance & Startup → Launch KeySight at Windows Logon** is off by default and shows the real state, read when Settings opens: on when `\KeySightWin-Tray` is enabled or a per-user Startup entry (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\KeySight`) exists. With the task installed, the toggle enables or disables it (an elevated task can only be changed from an elevated KeySight). Without the task, turning it on adds the Startup entry, which starts KeySight with normal rights; the app never creates an elevated task itself. Failures are shown and logged instead of being ignored.
