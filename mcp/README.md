# MCP & AI Agent Integration (`keysight` v1.2.0)

`keysight` ships as a **first-class, AI-agent-native shortcut, conflict-auditing, SM-2 training, and Keychron QMK/VIA platform** with zero cloud dependencies. Whenever `KeySight.app` (macOS), `KeySightWin.exe` (Windows 11), or `python3 mcp/keysight_mcp.py --http` is running, it exposes:

- **Embedded Streamable HTTP MCP:** `POST http://127.0.0.1:18430/mcp` (zero runtime dependencies; protocols `2024-11-05`–`2026-01-26`)
- **Universal Stdio & Standalone HTTP MCP:** `python3 mcp/keysight_mcp.py` (macOS / Windows / Linux, pure Python 3.9+ stdlib, zero pip packages, with full standalone catalog/config/trainer/Keychron fallback when the GUI app is closed) or native `KeySightWin.exe --mcp` (Windows, zero Python required)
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
      "url": "http://127.0.0.1:18430/mcp"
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
      "url": "http://127.0.0.1:18430/mcp"
    }
  }
}
```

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
```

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
| `keysight_trainer` | No | Active-recall SM-2 spaced-repetition trainer: `stats`, `next_card`, `submit_answer`, `reset_deck` |
| `keysight_keychron` | No | Keychron Q12 HE / QMK/VIA layer studio: `status`, `list_layers`, `set_layer_binding` (opt-in EEPROM flash guard), `export_profile` |
| `keysight_config` | No | `get` (secrets automatically redacted) and `set` preferences (`hotkey_toggle_hud`, `theme`, `overlay_opacity`, `agent_mcp_enabled`, `agent_allow_hardware_flash`) |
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
# Discover agent manifest & OpenAPI 3.1 schema
curl -s http://127.0.0.1:18430/.well-known/agent.json
curl -s http://127.0.0.1:18430/openapi.json

# Inspect live status & search shortcuts
curl -s http://127.0.0.1:18430/api/v1/status
curl -s "http://127.0.0.1:18430/api/v1/shortcuts?q=command+palette&limit=10"

# Invoke any MCP tool directly via REST POST
curl -s -X POST http://127.0.0.1:18430/api/v1/tool/keysight_audit_conflicts \
  -H "Content-Type: application/json" \
  -d '{"conflicts_only":true,"include_ergonomic_suggestions":true}'

# Subscribe to real-time SSE state updates
curl -N http://127.0.0.1:18430/api/v1/events
```

---

## Safety & Security Guardrails

- **Loopback-Only by Default (`127.0.0.1:18430`):** Override port via `KEYSIGHT_MCP_PORT` or `agent_mcp_port`. Non-loopback binding is disabled unless `agent_allow_remote: true` and a non-empty `agent_remote_token` (or `KEYSIGHT_MCP_TOKEN`) are configured.
- **Browser CSRF & DNS-Rebinding Rejection:** Every HTTP route rejects requests carrying an `Origin:` header (`403 browser_origin_forbidden`) and returns `Cache-Control: no-store`.
- **Constant-Time Bearer Auth:** Remote requests (and loopback requests when `KEYSIGHT_MCP_TOKEN` is set) require `Authorization: Bearer <token>` verified in constant time.
- **Master Kill Switch (`agent_mcp_enabled`):** Set `"agent_mcp_enabled": false` in `~/.config/keysight/config.json` to disable `/mcp` and `/api/v1/*` (`503`).
- **Secret Redaction & Opt-In Hardware Flash:** Tokens are automatically redacted in config outputs, and Keychron EEPROM flashing (`flash_eeprom: true`) requires opt-in `"agent_allow_hardware_flash": true`.
