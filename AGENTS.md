# KeySight — Workspace Context

Read `README.md` and `mcp/README.md` for architecture, MCP/REST/SSE schemas, and platform build instructions.

## Quick Orientation
- **Public Repo (MIT):** `https://github.com/mischa-thisness/keysight`
- **Components:**
  - **Windows (`windows/KeySightWin/`):** `.NET 8` WPF + Win32 tray app, Named Pipe CLI (`windows/bin/keysight.ps1`, `keysight.cmd`), Raycast script (`windows/raycast/keysight-hud.ps1`), Keychron Q12 HE Win32 Raw HID VIA v12 engine, and embedded MCP/REST/OpenAPI/SSE server (`Services/KeySightAgentServer.cs`, `:18430`, plus native `--mcp` stdio & `--mcp-config`). Build via `windows/build.ps1`.
  - **macOS (`macos/KeySight/`):** Native Swift / AppKit / SwiftUI `KeySight.app` (`us.thisness.keysight`), `KeySightCLI`, IOKit Raw HID VIA v12 Keychron engine, `AXMenuBar` live menu scraper, LaunchAgent template (`macos/launchagents/us.thisness.keysight.plist`), and embedded MCP/REST/OpenAPI/SSE server (`Sources/KeySight/Engine/KeySightAgentServer.swift`, `:18430`). Build via `macos/KeySight/build.sh`.
  - **AI / MCP (`mcp/`, `skills/`, `llms.txt`):** Universal zero-dependency Python 3.9+ stdlib MCP server (`mcp/keysight_mcp.py`, stdio + `--http` + `--print-config` + isolated `--self-test`) and portable skill (`skills/keysight/SKILL.md`).
- **Configuration:** Shared user config and portable state live strictly outside the repo in `~/.config/keysight/` (`config.json`, `custom_shortcuts.json`, `trainer_stats.json`, `keychron_profiles.json`; overridable via `KEYSIGHT_CONFIG_DIR`). Schema template in `config/config.example.json`. Never commit personal hostnames, IPs, paths, or tokens.
- **Agent Protocol (`127.0.0.1:18430`):** `POST /mcp` (Streamable HTTP MCP JSON-RPC 2.0, protocols `2024-11-05`–`2026-01-26`), `GET /openapi.json`, `GET /.well-known/agent.json`, `GET /api/v1/{status|shortcuts|apps|conflicts|config|events}`, `POST /api/v1/tool/<name>`. Rejects browser `Origin:` headers and non-loopback `Host:` headers (`403`), requires `Content-Type: application/json` on `POST` (`415`), enforces `Cache-Control: no-store`, requires a constant-time-checked Bearer token on every route, loopback included (per-install `~/.config/keysight/agent_token`, or `agent_remote_token` / `KEYSIGHT_MCP_TOKEN`), kill switch (`agent_mcp_enabled`), secret redaction, and opt-in EEPROM flashing (`agent_allow_hardware_flash`).
