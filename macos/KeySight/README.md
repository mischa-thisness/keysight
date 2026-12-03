# KeySight — Native macOS Shortcut Overlay, Auditor, Trainer & MCP Server

**KeySight** (`us.thisness.keysight`) is a 100% native Swift / AppKit / SwiftUI macOS menu-bar shortcut overlay, live `AXMenuBar` scraper, SM-2 muscle-memory trainer, Keychron Q12 HE USB Raw HID studio, and **embedded Streamable HTTP MCP / REST / OpenAPI 3.1 / SSE AI-agent server** (`http://127.0.0.1:18430/mcp`).

## Zero-Conflict Triggers

| Trigger | Action | Notes |
| --- | --- | --- |
| **Hold Left `⌘` (0.55s)** | Instant Context Overlay Peek | Strictly Left `⌘` — Right `⌘` push-to-talk tools remain untouched. Tap `Space` to pin open; release to dismiss. |
| **Hold Left `⌥` (0.65s)** | Instant Spaceman / Option Peek | Strictly Left `⌥` — Right `⌥` dictation triggers remain untouched. |
| **`⌃ ⌥ ⌘ /`** | Toggle Pinned Interactive HUD | Works everywhere (even without Accessibility). Instant fuzzy search across all apps, features & live menus. |
| **`⌃ ⌥ ⌘ L`** | Interactive Live Trainer Arena | Safe physical keypress practice, 4-Choice Quiz (`1`–`4`/`Enter`), 8 Guided App Tours & SM-2 Weak-Spot Dashboard. |
| **`⌃ ⌥ ⌘ X`** | Spatial X-Ray On-UI Badges | Floats shortcut keycaps directly over visible toolbar/window buttons in the frontmost app. |
| **`⌃ ⌥ ⌘ H`** | Always-On Pinned Practice Strip | Whisper-thin floating bar of your pinned shortcuts (supports click-through mode). |
| **`⌃ ⌥ ⌘ G`** | Keychron Q12 HE Firmware Studio | Direct USB Raw HID (`0xFF60/0x61`, VIA v12) live keymap/knob/macro/raw-hex flasher & cross-OS JSON backup/restore. |

## Live Synced Sources & Audit Engine

KeySight automatically reads and merges **308 curated shortcuts across 34 app & system profiles** plus live data from:
- **Live macOS `AXMenuBar` scraping** for **any** focused app on macOS with **1-click `AXPress` execution**
- `~/.config/keysight/{config.json, custom_shortcuts.json, keychron_profiles.json}` (KeySight also writes `trainer_stats.json` there when an agent records trainer results through `keysight_trainer`, but keeps its own trainer deck in `state.json` and does not read that file back)
- `~/Library/Application Support/Spaceman/config.toml` (live workspace routing rules, custom modifier/shortcuts, Labs scratchpad)
- `~/.hammerspoon/init.lua` (any `hs.hotkey.bind` user hotkeys)
- `~/Library/Application Support/hex/settings.json`
- `~/Library/Preferences/com.interversehq.InstantSpaceSwitcher.cmdtab.plist`
- `~/.config/ghostty/config` & `~/.tmux.conf`
- Antigravity / VS Code / Antigravity CLI `keybindings.json`
- Google Chrome installed extension commands (`Preferences` + `_locales`)
- `NSUserKeyEquivalents` across app preference domains
- `~/Library/Preferences/com.apple.symbolichotkeys.plist`
- **Cross-Layer Conflict & Occupancy Audit** (`Audit & Conflicts` HUD scope + `keysight audit`)

Rebinding a VS Code / Antigravity / Antigravity CLI shortcut from the editor rewrites that app's `keybindings.json`. KeySight reads the file as JSONC (comments and trailing commas are fine), refuses to write when the existing file cannot be parsed, and first copies it to `keybindings.json.keysight.<timestamp>.bak` in the same folder (the newest five are kept). Comments are not carried into the rewritten file; they remain in the backup. Ghostty, VS Code / Antigravity and Antigravity CLI bindings are written with each app's own key names (`up` / `arrow_up`, `backspace`, `escape`, `pageup` / `page_up`); a key the target has no name for is refused instead of written. A VS Code / Antigravity key sequence such as `cmd+k cmd+s` is read as one two-step shortcut (shown as `⌘ K then ⌘ S`), never as the separate chords ⌘K and ⌘S, so it does not clash with ⌘S (Save) in the conflict audit or count as Save in usage tracking; rebinding it writes the whole sequence.

## Embedded AI Agent / MCP Server (`:18430`)

When `KeySight.app` is running, it exposes a loopback-only (`127.0.0.1:18430`) **Streamable HTTP MCP** server (`POST /mcp`), **OpenAPI 3.1** schema (`GET /openapi.json`), **Agent Manifest** (`GET /.well-known/agent.json`), **REST API v1** (`GET /api/v1/status`, `POST /api/v1/tool/<name>`), and live **SSE stream** (`GET /api/v1/events`) with 10 read/write tools, 4 resources, and 3 prompts. Every HTTP route requires `Authorization: Bearer <token>` with the per-install token from `~/.config/keysight/agent_token` (created `0600` on first run); `keysight mcp-config` prints a client snippet that includes it. See [../../mcp/README.md](../../mcp/README.md) for client configuration.

## CLI Companion (`~/.local/bin/keysight`)

```bash
keysight toggle            # Toggle Context HUD Overlay
keysight search "sleep"    # Open HUD pre-filtered to sleep/lock commands
keysight train             # Open Interactive Live Keypress Trainer Arena
keysight quiz              # Open 4-Choice Speed Quiz
keysight tours             # Open Guided App Tours
keysight xray              # Toggle Spatial X-Ray On-UI Badges
keysight strip             # Toggle Pinned Practice Strip
keysight keychron          # Open Keychron Q12 HE Live Firmware Studio
keysight audit             # Print live cross-layer shortcut conflict audit
keysight conflicts         # Open Audit & Conflicts HUD view
keysight status            # Inspect live accessibility, Q12 HE, conflicts & mastery status JSON
keysight mcp-config        # Print MCP JSON client config (incl. local Bearer token) for http://127.0.0.1:18430/mcp
```

The CLI sends commands to `KeySight.app` over a Unix socket, `~/Library/Application Support/KeySight/command.sock` (mode `0600`, folder `0700`); the app accepts a connection only from a process running as the same user, so search text is never broadcast. `keysight://` links from a browser or another app still work, but unknown commands are ignored, commands that open a window (`train`, `quiz`, `tours`, `keychron`, `settings`, `refresh`, `audit`) ask for confirmation first, and full rescans run at most once every 10 seconds. The old `us.thisness.keysight.command` distributed notification is still accepted, but only to show or hide the HUD or refresh the status file.

## Saved State

Pins, mastery, trainer cards, overrides, UI-created custom shortcuts and settings live in `~/Library/Application Support/KeySight/state.json`, which carries a `schemaVersion` field. Fields missing from an older file take their defaults, and unknown fields are ignored. If the file cannot be read, KeySight never overwrites it: it is renamed to `state.corrupt-<timestamp>.json` in the same folder, the app starts with defaults, and a notice is shown and logged. A file written by a newer version is copied to `state.from-v<N>-<timestamp>.json` before this version saves over it. Items read from VS Code / Antigravity `keybindings.json` have ids derived from the entry's command and `when` clause (the key is added only when that pair occurs twice), the same on macOS, Windows and the MCP server (`spec/live_keybinding_ids.json`), so editing other lines of the file keeps overrides, pins and trainer history on the right command. Schema version 2 introduced these ids; on the first launch after upgrading, entries stored under the old position-based ids are moved to the new ids by matching them against the current `keybindings.json`.

## Build & Self-Test

```bash
cd macos/KeySight
./build.sh
/Applications/KeySight.app/Contents/MacOS/KeySight --self-test
/Applications/KeySight.app/Contents/MacOS/KeySight --diagnose   # optional: checks that depend on this Mac
swift test    # XCTest unit tests in Tests/KeySightTests (temp folders only; no real config or dotfiles)
```

`--self-test` keeps state, the status file and the shared config dir in a throwaway temp folder (deleted
afterwards) and reads neither your app configs, the frontmost app nor Accessibility, so it gives the same result on
every Mac. `--diagnose` reads your live configs and a copy of `state.json`, scrapes Finder's menus when
Accessibility is granted, prints `SKIP` for checks it cannot run, and writes none of your files.

The unit tests cover the agent API token and Host checks, the shared config store under a temporary
`KEYSIGHT_CONFIG_DIR`, the JSON rebind writers against fixture files in a temporary home folder
(`ShortcutRebindEngine(homeDirectory:)`), `state.json` decoding across layouts, chord parsing, and the
QMK codec cases in `spec/qmk_golden.json` that the Python and Windows tests also check.
