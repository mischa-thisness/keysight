# MCP & AI Agent Integration (`keysight` v1.2.0)

`keysight` ships as a **first-class, AI-agent-native shortcut, conflict-auditing, SM-2 training, and Keychron QMK/VIA platform** with zero cloud dependencies. Whenever `KeySight.app` (macOS), `KeySightWin.exe` (Windows 11), or `python3 mcp/keysight_mcp.py --http` is running, it exposes:

- **Embedded Streamable HTTP MCP:** `POST http://127.0.0.1:18430/mcp` (zero runtime dependencies; protocols `2024-11-05`–`2026-01-26`)
- **Universal Stdio & Standalone HTTP MCP:** `python3 mcp/keysight_mcp.py` (macOS / Windows / Linux, pure Python 3.9+ stdlib, zero pip packages, with a standalone fallback when the GUI app is closed: a 29-shortcut core catalog plus your VS Code / Antigravity keybindings, custom shortcuts, config, trainer stats and Keychron profiles; the desktop apps' full curated catalog is only available while they run) or native `KeySightWin.exe --mcp` (Windows, zero Python required)
- **Local REST API v1 + OpenAPI 3.1:** `GET http://127.0.0.1:18430/openapi.json`, `GET /api/v1/{status|shortcuts|apps|conflicts|config}`, and `POST /api/v1/tool/<name>`
- **Live Server-Sent Events (SSE):** `GET http://127.0.0.1:18430/api/v1/events`
- **Agent Discovery Manifest:** `GET http://127.0.0.1:18430/.well-known/agent.json`

---

## 1-Step Client Setup

### Option A — Embedded Streamable HTTP MCP (Recommended: Zero Dependencies)
Works with **Antigravity, Cursor, Claude Code, Codex, Windsurf, OpenAI Agents SDK**:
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
**VS Code (`.vscode/mcp.json`):**
```json
{
  "servers": {
    "keysight": {
      "type": "http",
      "url": "http://127.0.0.1:18430/mcp",
      "headers": { "Authorization": "Bearer <your-local-token>" }
    }
  }
}
```
Every HTTP route requires the per-install token stored in `~/.config/keysight/agent_token` (created on first run, readable only by you). The config generators below print these snippets with your token already filled in; treat their output like a password. **Upgrading from 1.2.0 or earlier:** URL-only client entries now get `403 unauthorized_bearer_token`. Re-run a config generator and paste the new snippet, or switch to a stdio entry (Option B), which needs no token setup.

### Option B — Stdio MCP (Claude Desktop / Offline Fallback / Zero-Python Windows)
Cross-platform Python 3.9+ stdlib (zero pip installs):
```json
{
  "mcpServers": {
    "keysight": {
      "command": "python3",
      "args": ["/absolute/path/to/keysight/mcp/keysight_mcp.py"]
    }
  }
}
```
`keysight_mcp.py` reads its tool, resource, prompt and config definitions from the repository's `spec/` folder at
start-up, so run it from a checkout. To use the script elsewhere, copy `spec/` next to it (`<dir>/keysight_mcp.py`
plus `<dir>/spec/`); without it the script exits with an error naming the missing files.
Windows native (zero Python required):
```json
{
  "mcpServers": {
    "keysight": {
      "command": "C:\\path\\to\\KeySightWin.exe",
      "args": ["--mcp"]
    }
  }
}
```

### Config Generators & Standalone HTTP Mode
```bash
# Print ready-to-paste config snippets
python3 mcp/keysight_mcp.py --print-config http
python3 mcp/keysight_mcp.py --print-config claude
python3 mcp/keysight_mcp.py --print-config vscode
KeySightWin.exe --mcp-config http
keysight mcp-config http

# Run standalone HTTP MCP + REST + SSE server (headless / Linux / macOS / Windows)
python3 mcp/keysight_mcp.py --http --port 18430

# Run isolated end-to-end self-test (zero mutation to your real ~/.config/keysight/)
python3 mcp/keysight_mcp.py --self-test

# Same suite through unittest directly (stdlib only; tests live in mcp/tests/)
python3 -m unittest discover -s mcp/tests -v
```

`--self-test` runs the `mcp/tests` unittest suite: protocol, tools, guardrails, HTTP auth, the stdio proxy,
malformed-input handling and the QMK codec cases in `spec/qmk_golden.json` (shared with the C# and Swift tests). Each test uses its own
temporary `KEYSIGHT_CONFIG_DIR` and a closed proxy port, so it never touches your real config or a running app.
The suite ships with the repository; a copy of `keysight_mcp.py` on its own reports that the tests are missing.
It includes `test_conformance.py`, which runs the shared corpus in `tests/conformance/` against the engine, the stdio
process and the HTTP server (see [Shared spec & conformance](#shared-spec--conformance)).

### Shared spec & conformance

`spec/` is the single source for what every KeySight server exposes: `mcp-tools.json` (tool names, input schemas,
annotations, descriptions), `resources.json`, `prompts.json`, `server.json` (version, MCP protocol versions,
instructions) and `config.schema.json` (every `config.json` key with its type and default; the `readOnly` keys are the
user-only `agent_*` guardrails). `mcp/keysight_mcp.py` reads these files, KeySightWin embeds them as resources and
KeySight.app compiles in `KeySightSpec.generated.swift`, which `python3 spec/generate.py` regenerates
(`--check` fails when it is stale). `config/config.example.json` must list the same defaults.

`tests/conformance/conformance.py` sends the JSON-RPC corpus in `tests/conformance/cases.json` to a running server
and checks each answer against `spec/`. Give the server a throwaway `KEYSIGHT_CONFIG_DIR`, because the corpus writes
`config.json` (every writable key set to its default value):

```bash
# stdio (KEYSIGHT_MCP_PORT set to a port nothing listens on keeps the stdio server from forwarding to a running app)
KEYSIGHT_CONFIG_DIR="$(mktemp -d)" KEYSIGHT_MCP_PORT=<free-port> python3 tests/conformance/conformance.py --stdio python3 mcp/keysight_mcp.py
# Streamable HTTP (token from the environment, never the command line)
KEYSIGHT_MCP_TOKEN=<token> python3 tests/conformance/conformance.py --http http://127.0.0.1:<port>/mcp
```
CI runs it against the Python server, `KeySightWin.exe --mcp`, the live KeySightWin server and the live KeySight.app server.

---

## MCP Capabilities

### 10 Read & Write Tools (with MCP Annotations & `structuredContent`)

| Tool | Read-Only | What It Controls |
|---|---|---|
| `keysight_status` | Yes | Active app/window, overlay visibility, catalog stats, live config parsers, SM-2 trainer summary, Keychron status & MCP state |
| `keysight_search_shortcuts` | Yes | Fuzzy search across apps, categories, chord/key combos (`keys`), or natural-language queries (`query`) |
| `keysight_list_apps` | Yes | List all indexed apps & global layers with shortcut counts and live running status |
| `keysight_audit_conflicts` | Yes | Detect duplicate/conflicting global & per-app bindings, shadowed combos, OS hotkey occupancy & ergonomic suggestions |
| `keysight_overlay` | No | `show`, `hide`, `toggle`, `filter` live HUD overlay for any target app/scope/query, plus `xray` and `strip` |
| `keysight_custom_shortcuts` | No | `list`, `upsert`, `delete`, `import`, `export` custom user shortcuts in `~/.config/keysight/custom_shortcuts.json` |
| `keysight_trainer` | No | Active-recall SM-2 spaced-repetition trainer: `stats`, `next_card`, `submit_answer`, `reset_deck`. An `app` that matches nothing returns `app_not_found` (never the whole deck); `reset_deck` without `app` needs `confirm: true` |
| `keysight_keychron` | No | Keychron Q12 HE / QMK/VIA layer studio: `status`, `list_layers`, `set_layer_binding` (allowlisted keycodes only; EEPROM flash needs the user-set opt-in plus an on-screen confirmation per flash; the reply's `flashed_eeprom` says whether the keyboard was written, and `flash_pending: true` means the write was still running when the reply was sent), `export_profile` |
| `keysight_config` | No | `get` (secrets automatically redacted) and `set` display preferences (`hotkey_toggle_hud`, `theme`, `overlay_opacity`, peek/echo toggles). `agent_*` safety keys and `keystroke_echo_only_known_shortcuts` are read-only and come back under `rejected`. A `set` changes only the keys it names; keys that are saved but have no live effect in the running app (theme, hotkeys, the other platform's peek keys) are also listed under `ignored` |
| `keysight_reload` | No | Immediately reload live config parsers, custom shortcuts, Keychron EEPROM, and active app UI menus |

### 4 Live Resources (`resources/read`)
- `keysight://status` — Live unified status JSON
- `keysight://shortcuts` — Complete indexed shortcut catalog JSON
- `keysight://conflicts` — Live conflict & occupancy audit JSON
- `keysight://config` — Current `~/.config/keysight/config.json` *(secret tokens automatically redacted)*

### 3 Built-In Prompts (`prompts/get`)
- `audit-my-shortcuts` — Inspect active parsers/layers, detect hotkey collisions, and propose clean zero-conflict fixes
- `learn-app-shortcuts` (`app`) — Run an interactive SM-2 spaced-repetition quiz session
- `design-ergonomic-keymap` (`workflow`) — Design a conflict-free Keychron Q12 HE / QMK/VIA layer map

---

## REST API v1 & Live SSE Examples

```bash
# Every route needs the per-install token (PowerShell: $env:KS_TOKEN = Get-Content ~/.config/keysight/agent_token)
KS_TOKEN="$(cat ~/.config/keysight/agent_token)"
AUTH="Authorization: Bearer $KS_TOKEN"

# Discover agent manifest & OpenAPI 3.1 schema. The manifest's "security" block reports live state in
# listening_loopback_only, remote_access_enabled, tls (Python --http only) and hardware_flash_enabled; see SECURITY.md.
curl -s -H "$AUTH" http://127.0.0.1:18430/.well-known/agent.json
curl -s -H "$AUTH" http://127.0.0.1:18430/openapi.json

# Inspect live status & search shortcuts
curl -s -H "$AUTH" http://127.0.0.1:18430/api/v1/status
curl -s -H "$AUTH" "http://127.0.0.1:18430/api/v1/shortcuts?q=command+palette&limit=10"

# Invoke any MCP tool directly via REST POST
curl -s -X POST http://127.0.0.1:18430/api/v1/tool/keysight_audit_conflicts \
  -H "$AUTH" \
  -H "Content-Type: application/json" \
  -d '{"conflicts_only":true,"include_ergonomic_suggestions":true}'

# Subscribe to real-time SSE state updates
curl -N -H "$AUTH" http://127.0.0.1:18430/api/v1/events
```

---

## Safety & Security Guardrails

- **Loopback-Only by Default (`127.0.0.1:18430`):** Override port via `KEYSIGHT_MCP_PORT` or `agent_mcp_port`; every server, stdio proxy and `--print-config`/`mcp-config` printer uses the same order (env, then config, then 18430). A busy port is never swapped for another: the server stays off and says why. The desktop apps never bind another interface (use an SSH tunnel for remote agents). `--http --host <address>` refuses a non-loopback address unless `agent_allow_remote: true`, a token (`KEYSIGHT_MCP_TOKEN` or `agent_remote_token`) of at least 32 characters, and `--tls-cert`/`--tls-key` are all present; `0.0.0.0` and `::` are always refused. Remote callers that send a wrong token are locked out with exponential backoff (`429`).
- **Browser CSRF & DNS-Rebinding Rejection:** Every HTTP route rejects requests carrying an `Origin:` header (`403 browser_origin_forbidden`), requires loopback callers to send `Host: 127.0.0.1:<port>`, `localhost:<port>` or `[::1]:<port>` (`403 host_header_forbidden`), requires `Content-Type: application/json` on `POST` (`415 unsupported_media_type`), and returns `Cache-Control: no-store`.
- **Bearer Token on Every Route:** Every request, loopback included, requires `Authorization: Bearer <token>` verified in constant time (`403 unauthorized_bearer_token` otherwise). The token is the per-install secret in `~/.config/keysight/agent_token` (random 32 bytes, owner-only file, generated on first run; delete the file to rotate it). `KEYSIGHT_MCP_TOKEN` set in the server's environment replaces it, and `agent_remote_token` is accepted too (it is the only token accepted from non-loopback callers). The stdio servers (`mcp/keysight_mcp.py`, `KeySightWin.exe --mcp`) read the token themselves and send it only after the listener proves it already holds it through the token-free `GET /api/v1/handshake?nonce=<hex>` route (HMAC-SHA256 proofs); otherwise (another user's instance, an older KeySight, a program squatting on the port) they use their standalone engine. A non-loopback `KEYSIGHT_MCP_URL` must be `https://` (its TLS certificate, not the handshake, authenticates the server; remote callers get no proofs), answers that are not JSON-RPC are wrapped in a JSON-RPC error, and a server whose port is taken stays off instead of moving to another port.
- **Bounded Connections:** At most 32 connections are served at once (`503 too_many_connections` otherwise), at most 16 of them SSE streams (`503 too_many_sse_clients`, checked before any data is sent), and every request must arrive completely within 10 seconds.
- **Live Proxy Never Runs a Call Twice:** The stdio servers use their standalone engine only when the desktop app cannot be reached (connection refused or no connect within 350 ms) or rejects the request before running it. Once a request has been sent they wait for the answer (60 s by default, `KEYSIGHT_MCP_LIVE_TIMEOUT=<seconds>` to change it) and otherwise return a JSON-RPC error (`-32000`); the call is not repeated against the standalone store.
- **Master Kill Switch (`agent_mcp_enabled`):** Set `"agent_mcp_enabled": false` in `~/.config/keysight/config.json` to disable `/mcp` and `/api/v1/*` (`503`). A `config.json` that cannot be parsed fails closed: the API, remote access and flashing stay off (`503`, `"reason": "config_unreadable"`) and `keysight_config(action="set")` refuses to overwrite the file until it is fixed.
- **Secret Redaction & Opt-In Hardware Flash:** Tokens are automatically redacted in config outputs, and Keychron EEPROM flashing (`flash_eeprom: true`) requires opt-in `"agent_allow_hardware_flash": true`, which only the user can set by editing `config.json`: `keysight_config(action="set")` rejects every `agent_*` key. Each flash must then be approved in a native on-screen prompt (default deny, 30 s timeout, `hardware_flash_declined` otherwise), and `set_layer_binding` only accepts allowlisted keycodes (basic HID, modifier chords, mod-tap/layer-tap, layer switching, macros `M0`-`M15`); anything else returns `keycode_not_allowed`.
