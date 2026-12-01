# Security Policy

## Architecture & Threat Model

KeySight is a **100% local, zero-cloud** desktop shortcut overlay, auditor, spaced-repetition trainer, Keychron Q12 HE USB Raw HID studio, and embedded MCP / REST / SSE server (`127.0.0.1:18430`).

### Built-In Guardrails

- **Zero Telemetry & Zero Cloud:** All shortcut indexing, UI Automation / Accessibility inspection, config parsing, Keychron HID I/O, and MCP traffic remain strictly local.
- **Loopback-Only by Default:** Both embedded MCP servers (`KeySight.app` and `KeySightWin.exe`) and `mcp/keysight_mcp.py --http` bind exclusively to `127.0.0.1:18430`. Binding a non-loopback interface requires explicitly configuring `agent_allow_remote: true` and a strong `agent_remote_token` (or `KEYSIGHT_MCP_TOKEN`).
- **Browser CSRF & DNS-Rebinding Protection:** Every HTTP route rejects requests containing a browser `Origin:` header (`403 Forbidden`, `browser_origin_forbidden`). Requests from a loopback peer must also carry a `Host:` header that is exactly `127.0.0.1:<port>`, `localhost:<port>` or `[::1]:<port>` (`403 host_header_forbidden` otherwise), which stops same-origin `GET`/SSE requests from a DNS-rebound web page that carry no `Origin`. `POST` requests must declare `Content-Type: application/json` (`415` otherwise). The per-install Bearer token below applies on top of these checks, and every response sets `Cache-Control: no-store` and `X-Content-Type-Options: nosniff`.
- **Bearer Token Required on Every Route (Loopback Included):** Every HTTP request must carry `Authorization: Bearer <token>`, compared in constant time (`hmac.compare_digest` in Python, XOR accumulator in C# and Swift). On first run each server generates a random 32-byte per-install token in `~/.config/keysight/agent_token` (mode `0600` on macOS/Linux, current-user-only ACL on Windows). The stdio servers and the config printers (`--print-config`, `--mcp-config`, `keysight mcp-config`) read it automatically. `KEYSIGHT_MCP_TOKEN`, when set in the server's environment, replaces it; `agent_remote_token` is accepted as well and is the only token accepted from non-loopback callers. The token keeps other OS users and sandboxed apps out; it does not protect against software already running as you, which can read the token file.
- **Master Kill Switch:** Setting `"agent_mcp_enabled": false` in `~/.config/keysight/config.json` immediately disables `/mcp` and `/api/v1/*` (`503 Service Unavailable`).
- **Guardrail Keys Are User-Only:** `keysight_config(action="set")` rejects every `agent_*` key (`agent_mcp_enabled`, `agent_mcp_port`, `agent_allow_remote`, `agent_remote_token`, `agent_allow_hardware_flash`) in all three servers and reports them under `rejected`. An agent cannot enable its own permissions; these keys change only when the user edits `config.json`.
- **Automatic Secret Redaction:** `keysight_config(action="get")`, `GET /api/v1/config`, and `keysight://config` automatically replace configured tokens with `***REDACTED***`.
- **Opt-In Hardware EEPROM Flashing:** `keysight_keychron(action="set_layer_binding")` writes safely to `~/.config/keysight/keychron_profiles.json` by default. Direct USB Raw HID EEPROM flashing (`flash_eeprom: true`) is disabled unless the user sets `"agent_allow_hardware_flash": true` by editing `~/.config/keysight/config.json`, and always takes an automatic pre-flash backup plus readback verification.

## Reporting a Vulnerability

Please report security issues privately via GitHub Security Advisories at:
https://github.com/mischa-thisness/keysight/security/advisories/new

Include reproduction steps, OS/version, and impact. Please do not open public issues for unpatched security vulnerabilities.
