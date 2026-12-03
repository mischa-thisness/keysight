<!-- sovereign-studio:hero:start -->
<p align="center">
  <img src="docs/assets/hero-banner.png" alt="KeySight — SHORTCUT INTELLIGENCE & HID" width="100%" />
</p>
<!-- sovereign-studio:hero:end -->

# KeySight — Cross-OS Native Shortcut Overlay, Auditor, Trainer & Keychron Studio (v1.2.0)

[![Release](https://img.shields.io/github/v/release/mischa-thisness/keysight?style=flat-square)](https://github.com/mischa-thisness/keysight/releases)
[![CI](https://github.com/mischa-thisness/keysight/actions/workflows/ci.yml/badge.svg)](https://github.com/mischa-thisness/keysight/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg?style=flat-square)](LICENSE)
[![Platforms](https://img.shields.io/badge/Platforms-macOS%20%7C%20Windows%2011%20%7C%20Linux%20MCP-222222?style=flat-square)](#quick-start)
[![MCP](https://img.shields.io/badge/MCP-Streamable%20HTTP%20%26%20Stdio-6E56CF?style=flat-square)](#ai-agent--mcp-integration)
[![Zero Cloud](https://img.shields.io/badge/Cloud-Zero%20Cloud%20Local-16A34A?style=flat-square)](#security-model)

Zero-cloud, ultra-responsive cross-platform keyboard shortcut HUD overlay, live menu & UI Automation scraper, cross-layer conflict auditor, SM-2 muscle-memory trainer, spatial X-Ray overlay, **Keychron Q12 HE USB Raw HID (VIA v12) studio**, and **native embedded MCP / REST / OpenAPI 3.1 / SSE AI-agent server** across **macOS** and **Windows 11**.

[Highlights](#highlights) · [AI Agent & MCP](#ai-agent--mcp-integration) · [Zero-Conflict Triggers](#zero-conflict-triggers) · [Quick Start](#quick-start) · [Configuration](#configuration-configkeysight) · [Security Model](#security-model) · [Repository Layout](#repository-layout) · [Documentation](#documentation)

Licensed under the [MIT License](LICENSE).

---

<!-- sovereign-studio:showcase:start -->
## Visual Showcase

<p align="center">
  <img src="docs/assets/showcase-desktop.png" alt="KeySight Visual Showcase" width="100%" />
</p>
<!-- sovereign-studio:showcase:end -->

---

## Highlights

- **AI-Native / Full Read & Write MCP Controllability (Zero Dependencies):**
  - **Embedded Streamable HTTP MCP (`http://127.0.0.1:18430/mcp`):** Built directly into both macOS `KeySight.app` (Swift) and Windows `KeySightWin.exe` (C#) — connect Antigravity, Cursor, Claude Code, Codex, VS Code, Windsurf, or OpenAI Agents with zero Python/Node runtime required.
  - **Universal Stdio & Headless HTTP MCP:** Pure Python 3.9+ stdlib server (`mcp/keysight_mcp.py`, macOS/Windows/Linux, zero pip dependencies, supporting live proxy + a standalone fallback when the desktop app is closed (a 29-shortcut core catalog plus your VS Code / Antigravity keybindings, custom shortcuts, config and trainer stats) + `--http` mode + isolated `--self-test`) PLUS native zero-Python `KeySightWin.exe --mcp` on Windows.
  - **10 Intent-Shaped Read & Write Tools + 4 Live Resources + 3 Prompts:** Full agent control over live HUD overlays, cross-app shortcut search, conflict & occupancy auditing, custom shortcut CRUD/import/export, interactive SM-2 spaced-repetition drills, Keychron Q12 HE QMK/VIA layer profiles, config updates, and instant live config reloads.
  - **Local REST API v1 + OpenAPI 3.1 + Live SSE Events:** `/api/v1/*`, `/openapi.json`, `/.well-known/agent.json`, and `/api/v1/events` real-time SSE stream, plus repo-root [llms.txt](llms.txt), [AGENTS.md](AGENTS.md), and portable [skills/keysight/SKILL.md](skills/keysight/SKILL.md).
  - **Built-In Safety Guardrails:** Loopback-only (`127.0.0.1:18430`) default, browser `Origin:` CSRF rejection and `Host:` DNS-rebinding guard (`403`), `Cache-Control: no-store`, a per-install Bearer token required on every route (constant-time compare), master kill switch (`agent_mcp_enabled`), automatic secret redaction, and an opt-in, user-confirmed hardware EEPROM flash guard (`agent_allow_hardware_flash` plus an on-screen prompt per flash and a keycode allowlist).

- **Live Context HUD & Zero-Stutter Scraping (macOS `KeySight.app` + Windows `KeySightWin`):**
  - **Instant Modifier-Hold Peek & Pinned Search HUD:** Hold Left `⌘` / Left `Ctrl` (`0.55s`) for active-app peek (tap `Space` to pin open), Hold Left `⌥` / Left `Alt` (`0.65s`) for global/tiling layers, or toggle full fuzzy search across every indexed app (`⌃⌥⌘/` / `Ctrl+Alt+Win+/`).
  - **Live OS Menu & UI Automation Scraping:** Reads live `AXMenuBar` items on macOS (with 1-click `AXPress` execution) and Windows UI Automation ribbons/menus on Windows 11 (with `InvokePattern` execution), merged dynamically with 34 macOS profiles (308 curated shortcuts, 8 Guided Tours) and 29 Windows profiles (271 curated shortcuts, 9 Guided Tours).
  - **Live Config Sync & Cross-Layer Conflict Auditor:** Automatically parses VS Code / Antigravity / Antigravity CLI `keybindings.json`, Chrome extensions, PowerToys, Raycast, Hex, Windows Terminal, SpaceWin / Spaceman `config.toml`, Ghostty, tmux, Hammerspoon `init.lua`, `NSUserKeyEquivalents`, macOS `SymbolicHotKeys`, and Windows `.lnk` binary HotKey headers — plus live Win32 `RegisterHotKey` occupancy probes and global/per-app collision detection.

- **Interactive Muscle-Memory Trainer & Ambient Coaching:**
  - **SM-2 Spaced Repetition Studio:** Safe keypress-capturing Live Trainer Arena (swallows dangerous chords while practicing), 4-Choice Speed Quiz (`1`–`4` & `Enter`), Guided App Tours, and Weak-Spot analytics.
  - **Ambient Overlays:** Spatial X-Ray glowing keycap badges floated directly over active window controls, Mouse-to-Shortcut Coach (detects menu clicks that have faster hotkeys), Keystroke Echo pill, Live Modifier-Hold Chord Ribbon, and click-through Always-On Pinned Practice Strip.

- **Keychron Q12 HE USB Raw HID (VIA v12) Firmware Studio:**
  - Direct native USB Raw HID read/write (IOKit on macOS, Win32 SetupAPI/HidD on Windows; `VID 0x3434 / PID 0x0BC0`, Usage Page `0xFF60 / 0x0061`) with 8-layer visual matrix, rotary encoder CW/CCW programming, raw hex flashing, hardware macros `M0–M15`, an automatic firmware backup before the first write of each session (again after 15 minutes) and before every restore, restore checks against the connected keyboard with rollback on a failed write, readback verification of key and knob writes, and cross-OS interchangeable backup JSON (macOS camelCase ↔ Windows PascalCase).

---

## AI Agent & MCP Integration

Whenever `KeySight.app`, `KeySightWin.exe`, or `python3 mcp/keysight_mcp.py --http` is running, your shortcut catalog, conflict auditor, HUD overlay, SM-2 trainer, and Keychron QMK/VIA studio are immediately accessible over **Streamable HTTP MCP**, **stdio MCP**, or **REST + SSE**.

### 1-Step MCP Connection

**Option A — Embedded Streamable HTTP MCP (Recommended · Zero Dependencies):**
Works with Antigravity, Cursor, Claude Code, Codex, Windsurf, and OpenAI Agents:
```json
{
  "mcpServers": {
    "keysight": {
      "url": "http://127.0.0.1:18430/mcp",
      "headers": { "Authorization": "Bearer <your-local-token>" }
    }
  }
}
```
Every HTTP route requires the per-install token from `~/.config/keysight/agent_token` (created on first run). Print a ready-to-paste snippet that already contains it with `python3 mcp/keysight_mcp.py --print-config http`, `KeySightWin.exe --mcp-config http`, or `keysight mcp-config http` (use `vscode` instead of `http` for `.vscode/mcp.json`). The stdio servers in Option B need no token setup.

**Option B — Stdio MCP (Claude Desktop / Offline Fallback / Zero-Python Windows):**
- **Cross-platform Python 3.9+ stdlib** (proxies live `:18430/mcp`; when the app is closed it answers from its own standalone engine with a 29-shortcut core catalog, your editor keybindings, custom shortcuts, config and trainer stats, not the desktop apps' full catalog):
  ```json
  { "mcpServers": { "keysight": { "command": "python3", "args": ["/path/to/keysight/mcp/keysight_mcp.py"] } } }
  ```
- **Windows native (zero Python):**
  ```json
  { "mcpServers": { "keysight": { "command": "C:\\path\\to\\KeySightWin.exe", "args": ["--mcp"] } } }
  ```
- **CLI Config Generators:** Run `python3 mcp/keysight_mcp.py --print-config [http|stdio|claude|cursor|antigravity|codex|vscode]`, `KeySightWin.exe --mcp-config [http|stdio|vscode]`, or `keysight mcp-config [http|stdio|vscode]`.

### MCP Tools, Resources & Prompts

| Tool | Read-Only | Destructive | Controls |
|---|---|---|---|
| `keysight_status` | Yes | No | Active app/window, overlay visibility, catalog stats, live parsers, trainer summary, Keychron & MCP status |
| `keysight_search_shortcuts` | Yes | No | Search shortcuts across apps, categories, chord/key combos, or natural-language action queries |
| `keysight_list_apps` | Yes | No | List all indexed application profiles, global layers, running status & shortcut counts |
| `keysight_audit_conflicts` | Yes | No | Detect duplicate/conflicting global & per-app bindings, shadowed combos & ergonomic defaults |
| `keysight_overlay` | No | No | `show`, `hide`, `toggle`, `filter` live HUD overlay for any target app/scope/query, plus `xray` & `strip` |
| `keysight_custom_shortcuts` | No | Yes | `list`, `upsert`, `delete`, `import`, `export` custom shortcuts in `~/.config/keysight/custom_shortcuts.json` |
| `keysight_trainer` | No | Yes | Active-recall SM-2 spaced-repetition trainer (`stats`, `next_card`, `submit_answer`, `reset_deck`) |
| `keysight_keychron` | No | Yes | Keychron Q12 HE / QMK/VIA layer studio (`status`, `list_layers`, `set_layer_binding`, `export_profile`) |
| `keysight_config` | No | Yes | `get` (secrets redacted) and `set` preferences (`hotkey_toggle_hud`, `theme`, `overlay_opacity`, ...); `agent_*` keys and `keystroke_echo_only_known_shortcuts` are user-only |
| `keysight_reload` | No | No | Immediately reload live config parsers, custom shortcuts, Keychron EEPROM & active app UI menus |

Destructive tools carry `destructiveHint: true` and `idempotentHint: false` (they can delete custom shortcuts or SM-2 progress, write keyboard EEPROM or change settings), so MCP clients that auto-approve by annotation still ask before calling them.

- **4 Live Resources (`resources/read`):** `keysight://status`, `keysight://shortcuts`, `keysight://conflicts`, `keysight://config` *(secret tokens automatically redacted)*.
- **3 Built-In Prompts (`prompts/get`):** `audit-my-shortcuts`, `learn-app-shortcuts`, `design-ergonomic-keymap`.

### What Your AI Agent Can Do (Example Prompts)

- **Audit cross-layer hotkey collisions (Read):** *"Find every shortcut conflict across my VS Code, Raycast, PowerToys, Hammerspoon, and OS global layers and recommend collision-free replacements."* → calls `keysight_audit_conflicts` and `keysight_search_shortcuts`.
- **Pop open a filtered HUD overlay (Write):** *"Show the KeySight HUD filtered to window-tiling shortcuts for my active app, then toggle Spatial X-Ray badges."* → calls `keysight_overlay(action="show", ...)` and `keysight_overlay(action="xray")`.
- **Manage custom shortcuts & reload live (Write):** *"Add my new custom Ghostty split-pane shortcuts to `~/.config/keysight/custom_shortcuts.json` and immediately reload KeySight's catalog."* → calls `keysight_custom_shortcuts(action="upsert", ...)` followed by `keysight_reload`.
- **Run an SM-2 muscle-memory drill (Read + Write):** *"Quiz me on my 5 weakest terminal and IDE shortcuts using spaced repetition and record my scores."* → calls `keysight_trainer(action="next_card")` and `keysight_trainer(action="submit_answer", ...)`.
- **Design & safely guard Keychron Q12 HE QMK/VIA layers (Write + Guardrail):** *"Inspect Layer 2 of my Keychron Q12 HE profile and bind the rotary knob click to mute."* → calls `keysight_keychron(action="list_layers")` and `keysight_keychron(action="set_layer_binding", ...)` (saved safely to `keychron_profiles.json`; live USB EEPROM flashing stays locked behind the user-set `agent_allow_hardware_flash: true`, an on-screen confirmation for every flash and a keycode allowlist; each key write is read back from the keyboard).

### Local REST API v1, OpenAPI 3.1 & Real-Time SSE

All tools are also exposed as standard JSON HTTP endpoints on `http://127.0.0.1:18430`:
- **Discovery & Live Stream:** `GET /.well-known/agent.json`, `GET /openapi.json` (OpenAPI 3.1.0), `GET /api/v1/status`, `GET /api/v1/shortcuts`, `GET /api/v1/apps`, `GET /api/v1/conflicts`, `GET /api/v1/config`, `GET /api/v1/events` (`text/event-stream` SSE).
- **Tool Execution (`POST`):** `POST /api/v1/tool/<tool_name>`.

```bash
# Every route needs the per-install token (PowerShell: $env:KS_TOKEN = Get-Content ~/.config/keysight/agent_token)
KS_TOKEN="$(cat ~/.config/keysight/agent_token)"

# Inspect unified live status
curl -s -H "Authorization: Bearer $KS_TOKEN" http://127.0.0.1:18430/api/v1/status

# Audit cross-layer shortcut conflicts
curl -s -X POST http://127.0.0.1:18430/api/v1/tool/keysight_audit_conflicts \
  -H "Authorization: Bearer $KS_TOKEN" \
  -H "Content-Type: application/json" \
  -d '{"conflicts_only":true}'

# Subscribe to real-time state updates (SSE)
curl -N -H "Authorization: Bearer $KS_TOKEN" http://127.0.0.1:18430/api/v1/events
```

See [mcp/README.md](mcp/README.md) for full schemas, Bearer token setup, and self-test instructions (`python3 mcp/keysight_mcp.py --self-test`).

---

## Zero-Conflict Triggers

| Action | macOS (`KeySight.app`) | Windows 11 (`KeySightWin`) |
| --- | --- | --- |
| Instant Context Peek | Hold Left `⌘` (`0.55s`) | Hold Left `Ctrl` (`0.55s`) |
| Global / Tiling Layer Peek | Hold Left `⌥` (`0.65s`) | Hold Left `Alt` (`0.65s`) |
| Toggle Pinned Interactive HUD | `⌃ ⌥ ⌘ /` | `Ctrl + Alt + Win + /` |
| Interactive Live Trainer Arena | `⌃ ⌥ ⌘ L` | `Ctrl + Alt + Win + L` |
| Spatial X-Ray On-UI Badges | `⌃ ⌥ ⌘ X` | `Ctrl + Alt + Win + X` |
| Pinned Practice Strip | `⌃ ⌥ ⌘ H` | `Ctrl + Alt + Win + H` |
| Keychron Q12 HE Firmware Studio | `⌃ ⌥ ⌘ G` | `Ctrl + Alt + Win + G` |

---

<!-- sovereign-studio:arch:start -->
## Architecture & Signal Flow

<p align="center">
  <img src="docs/assets/architecture.png" alt="KeySight Architecture & Signal Flow" width="100%" />
</p>
<!-- sovereign-studio:arch:end -->

---

## Repository Layout

```text
keysight/
├── macos/
│   └── KeySight/                 # Native Swift / AppKit / SwiftUI KeySight.app + KeySightCLI + Embedded MCP
├── windows/
│   ├── KeySightWin/              # Native .NET 10 WPF + Win32 tray app, Named Pipe IPC, Keychron HID & Embedded MCP
│   ├── bin/                      # keysight.ps1 and keysight.cmd CLI shims
│   ├── raycast/                  # Windows Raycast Script Command (keysight-hud.ps1)
│   └── build.ps1                 # Single-file .NET 10 Release publisher (supports -RestartTray)
├── mcp/
│   ├── keysight_mcp.py           # Universal zero-dependency Python 3.9+ stdlib MCP server (stdio + --http + --self-test)
│   └── README.md                 # MCP client configs (Claude, Cursor, Antigravity, Codex, VS Code) & REST/SSE reference
├── skills/
│   └── keysight/SKILL.md         # Portable cross-agent skill definition
├── config/
│   └── config.example.json       # Shared ~/.config/keysight/config.json schema
├── .github/workflows/ci.yml      # CI: Windows build/tests/publish/self-test/live server, macOS Swift build/tests/self-test, Python on 3 OSes, zero-PII audit
├── scripts/pii_scan.py          # Zero-PII & secret scan over `git ls-files` (run by CI; tests in scripts/tests)
├── llms.txt                      # Machine-readable AI discovery index
├── AGENTS.md                     # Developer / coding-agent quick context
├── SECURITY.md                   # Security policy & threat model
├── CONTRIBUTING.md               # Contribution & testing guide
└── LICENSE                       # MIT License
```

---

## Quick Start

### Prerequisites

| Platform | Required | Optional |
|---|---|---|
| **macOS** | macOS 14+ (Apple Silicon), Xcode Command Line Tools (`swiftc`) | Accessibility permission (live `AXMenuBar` scraping, Hold-Peek & X-Ray), Keychron Q12 HE USB keyboard |
| **Windows 11** | Windows 11 (x64), [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (or .NET 10 SDK to build from source) | Raycast, PowerToys, Keychron Q12 HE USB keyboard |
| **Headless / Linux MCP** | Python 3.9+ (zero pip dependencies) | Any MCP-compatible AI agent client |

### Build & Run

#### macOS
```bash
git clone https://github.com/mischa-thisness/keysight.git
cd keysight/macos/KeySight
./build.sh
open /Applications/KeySight.app
```
`build.sh` signs the app with the hardened runtime, so no library can be injected into the process that holds the Accessibility permission. Set `KEYSIGHT_SIGN_IDENTITY` to your "Developer ID Application" identity (see `security find-identity -v -p codesigning`) for a stable signature that keeps the Accessibility grant across rebuilds, and `KEYSIGHT_NOTARY_PROFILE` to a `notarytool` keychain profile to notarize and staple it. Any code-signing identity in your keychain keeps the grant stable, including a self-signed "Code Signing" certificate made with Keychain Access > Certificate Assistant (notarization still needs a Developer ID). Without an identity the app is ad-hoc signed for local use, and each rebuild silently invalidates the Accessibility grant: System Settings still shows KeySight enabled, but hold-peek, X-Ray and live menus stop working until you remove KeySight under Privacy & Security > Accessibility and add it again. `build.sh` prints this reminder after an ad-hoc build.

To launch automatically at login, turn on **Launch KeySight at Login** in KeySight's Settings (it registers the app with `SMAppService`). The LaunchAgent template that used to live in `macos/launchagents/` is gone; if you installed it, remove it so KeySight does not start twice:
```bash
launchctl bootout gui/$(id -u)/us.thisness.keysight
rm ~/Library/LaunchAgents/us.thisness.keysight.plist
```

#### Windows 11
```powershell
git clone https://github.com/mischa-thisness/keysight.git
cd keysight
.\windows\build.ps1
.\windows\install.ps1
```
`install.ps1` copies the build to `%LOCALAPPDATA%\Programs\KeySight`, adds that folder to your user `PATH` (so `keysight` works in new terminals) and registers the `\KeySightWin-Tray` logon task (defined in [windows/KeySightWin-Tray.xml](windows/KeySightWin-Tray.xml)) with normal rights. Options: `-NoAutostart`, `-NoPath`, `-NoStart`. Re-run it after each build to upgrade.

KeySight only sees keystrokes in administrator windows when it runs elevated. To get that, run `.\windows\install.ps1 -Elevated` from an elevated PowerShell instead: it installs to `%ProgramFiles%\KeySight` (writable only by Administrators and SYSTEM) and registers the task with `RunLevel=HighestAvailable`. Never point an elevated task at the repository or a folder in your profile; any program running as you could swap the file and gain administrator rights. Even from Program Files, an elevated .NET app still reads per-user environment variables (`DOTNET_ROOT`, `CORECLR_*` profiler settings) that a program running as you can set, so treat `-Elevated` as a convenience, not a security boundary (see [SECURITY.md](SECURITY.md)). If you set up `\KeySightWin-Tray` by hand to start `windows\KeySightWin\publish\KeySightWin.exe`, re-run `install.ps1 -Elevated` (elevated) to replace it.

`.\windows\uninstall.ps1` removes the task, the install folder and the `PATH` entry (run it elevated after an `-Elevated` install); your settings in `~/.config/keysight` and `%LOCALAPPDATA%\KeySightWin` are kept. For a quick development run without installing: `.\windows\KeySightWin\publish\KeySightWin.exe --tray`.

#### Universal Python MCP Server (macOS / Windows / Linux)
```bash
# Run isolated end-to-end self-test
python3 mcp/keysight_mcp.py --self-test

# Or start standalone Streamable HTTP MCP + REST + SSE server
python3 mcp/keysight_mcp.py --http --port 18430
```

---

## Configuration (`~/.config/keysight/`)

Both desktop apps and `mcp/keysight_mcp.py` share a clean, portable configuration directory at `~/.config/keysight/` (override via `KEYSIGHT_CONFIG_DIR`; an elevated `KeySightWin.exe` ignores the override):

- `config.json` — Preferences & AI Agent guardrails (copy from [config/config.example.json](config/config.example.json)):
  - `agent_mcp_enabled` (default `true`): Master kill switch for `/mcp` and `/api/v1/*`. Only a literal `true` keeps it on; any other value (for example the string `"false"`) turns the API off, and the other `agent_*` switches are likewise on only for `true`.
  - `agent_mcp_port` (default `18430`, override via `KEYSIGHT_MCP_PORT`): Loopback HTTP MCP/REST/SSE port.
  - `agent_remote_token` (default `""`, override via `KEYSIGHT_MCP_TOKEN`): Optional extra shared secret for `Authorization: Bearer <token>`, for example for a client reaching the app through an SSH tunnel; remote callers of `mcp/keysight_mcp.py --http` must send it, and it must then be at least 32 characters.
  - `agent_allow_remote` (default `false`): The desktop apps ignore it and always listen on `127.0.0.1` only (use an SSH tunnel for remote agents). It only lets `mcp/keysight_mcp.py --http --host <address>` bind one non-loopback interface, which also needs `--tls-cert`/`--tls-key` and a token of at least 32 characters; see [SECURITY.md](SECURITY.md).
  - `agent_allow_hardware_flash` (default `false`): Opt-in guard required before `keysight_keychron` writes directly to live USB keyboard EEPROM. Even when `true`, every single flash must be approved in an on-screen prompt, and only allowlisted keycodes (basic keys, modifier chords, layer keys, macros `M0`-`M15`) are accepted.
  - `keychron_backup_macros` (default `true`): Keep keyboard macro text in the desktop apps' owner-only Keychron firmware backups; set `false` to leave it out. Macro text never appears in the catalog, search results or `export_profile`.
  - All `agent_*` keys are user-only: `keysight_config(action="set")` rejects them, so an agent cannot switch on its own permissions. `keystroke_echo_only_known_shortcuts` is user-only too, because `false` echoes every unmapped chord on screen. Change them by editing `config.json`.
  - If `config.json` cannot be parsed after a hand edit, the agent API, remote access and hardware flashing are treated as off (fail closed), the error is logged and reported as `config_unreadable`, and KeySight never overwrites the file; fix the JSON to restore your settings.
- `agent_token` — Per-install random API token (owner-only file, created on first run). Every HTTP request must send it as `Authorization: Bearer <token>`; delete the file to rotate it, then re-run the config printer.
- `custom_shortcuts.json` — Portable custom user shortcuts. Both desktop apps write every add, edit and delete made in their UI to this file, and `keysight_reload` and the next launch read it back. Deleted ids are kept in its `deleted_ids` list so a stale copy cannot bring them back.
- `trainer_stats.json` — SM-2 mastery and review-deck summary, written when an agent records or resets trainer results through `keysight_trainer` and read by the standalone MCP engines when the desktop app is closed. The desktop apps keep their own deck in `state.json` and do not load this file at start-up, so copying it to another machine does not move trainer progress there.
- `keychron_profiles.json` — Saved Keychron Q12 HE / QMK/VIA layer & rotary encoder studio profiles.
- `keychron-backups/` — Keychron Studio firmware backups (`q12he_<yyyy-MM-dd_HH-mm-ss>_<label>.json`, labels `manual`, `pre_write`, `pre_restore`) and agent `export_profile` files, listed newest first. Backups that older versions saved in `~/Library/Application Support/KeySight/keychron-backups` (macOS) or `%LOCALAPPDATA%\KeySightWin\keychron-backups` (Windows) are still listed and restorable but are not moved.

---

## Security Model

- **Zero Cloud:** All shortcut indexing, UI Automation / Accessibility inspection, Keychron USB HID I/O, and MCP/REST/SSE traffic stays strictly local.
- **Loopback-Only & Browser CSRF Defense:** HTTP endpoints bind to `127.0.0.1:18430` by default, reject every request containing a browser `Origin:` header or a non-loopback `Host:` header (`403 Forbidden`, DNS-rebinding guard), require `Content-Type: application/json` on `POST`, and send `Cache-Control: no-store` + `X-Content-Type-Options: nosniff`.
- **Token on Every Route & Secret Redaction:** Every HTTP request, loopback included, must present the per-install Bearer token (constant-time comparison), so other OS users and sandboxed apps cannot use the API, and `keysight://config` / `GET /api/v1/config` / `keysight_config(action="get")` always redact tokens as `***REDACTED***`.
- **Opt-In Hardware EEPROM Flashing:** Keychron layer edits save safely to `keychron_profiles.json` by default; direct USB Raw HID EEPROM flashing requires an explicit opt-in (`agent_allow_hardware_flash: true`) that only the user can set by editing `config.json` (the agent API cannot change any `agent_*` key), an on-screen approval for every single flash (default deny, 30 s timeout), and a keycode from the agent allowlist (no bootloader, EEPROM-clear, lighting or vendor keycodes). Each key write is read back and compared; the first write to a keyboard saves an automatic firmware backup, and later writes do not, so take a manual backup in Keychron Studio before larger changes (see [SECURITY.md](SECURITY.md) for the threat model and known gaps).

---

## AI Authorship & Provenance

This project — including its native platform implementations, embedded & stdio MCP/REST/OpenAPI/SSE server, CLI tooling, test suites, CI workflows, and documentation — was generated and built by **Gemini 4 Neon (Extra High / XHigh reasoning effort)** in **Google Antigravity**, under the direction, testing, and architectural review of Mischa.

---

## Documentation

- [mcp/README.md](mcp/README.md) — MCP Streamable HTTP & stdio setup, 10 tools, 4 resources, 3 prompts, REST/SSE API & security guardrails.
- [llms.txt](llms.txt) — Machine-readable index for LLMs and autonomous coding agents.
- [AGENTS.md](AGENTS.md) — Developer & coding-agent quick workspace context.
- [skills/keysight/SKILL.md](skills/keysight/SKILL.md) — Drop-in portable AI agent skill.
- [macos/KeySight/README.md](macos/KeySight/README.md) — macOS `KeySight.app` triggers, live sources & CLI reference.
- [windows/KeySightWin/README.md](windows/KeySightWin/README.md) — Windows `KeySightWin` tray applet, live parsers & CLI reference.
- [config/config.example.json](config/config.example.json) — Shared `~/.config/keysight/config.json` schema.
- [SECURITY.md](SECURITY.md) — Security architecture, EEPROM flash guardrails & vulnerability reporting.
- [CONTRIBUTING.md](CONTRIBUTING.md) — Contribution workflow & parity verification checklist.
- [LICENSE](LICENSE) — MIT License.
