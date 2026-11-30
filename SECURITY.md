# Security Policy

## Architecture & Threat Model

KeySight is a **100% local, zero-cloud** desktop shortcut overlay, auditor, spaced-repetition trainer, Keychron Q12 HE USB Raw HID studio, and embedded MCP / REST / SSE server (`127.0.0.1:18430`).

### Built-In Guardrails

- **Zero Telemetry & Zero Cloud:** All shortcut indexing, UI Automation / Accessibility inspection, config parsing, Keychron HID I/O, and MCP traffic remain strictly local.
- **Loopback-Only by Default:** Both embedded MCP servers (`KeySight.app` and `KeySightWin.exe`) and `mcp/keysight_mcp.py --http` bind exclusively to `127.0.0.1:18430`. Binding a non-loopback interface requires explicitly configuring `agent_allow_remote: true` and a strong `agent_remote_token` (or `KEYSIGHT_MCP_TOKEN`).
- **Browser CSRF & DNS-Rebinding Protection:** Every HTTP route rejects requests containing a browser `Origin:` header (`403 Forbidden`, `browser_origin_forbidden`) and sets `Cache-Control: no-store` and `X-Content-Type-Options: nosniff`.
- **Constant-Time Bearer Auth:** Remote calls (and loopback calls when `KEYSIGHT_MCP_TOKEN` is set) validate `Authorization: Bearer <token>` using constant-time byte comparison (`hmac.compare_digest` in Python, XOR accumulator in C# and Swift).
- **Master Kill Switch:** Setting `"agent_mcp_enabled": false` in `~/.config/keysight/config.json` immediately disables `/mcp` and `/api/v1/*` (`503 Service Unavailable`).
- **Automatic Secret Redaction:** `keysight_config(action="get")`, `GET /api/v1/config`, and `keysight://config` automatically replace configured tokens with `***REDACTED***`.
- **Opt-In Hardware EEPROM Flashing:** `keysight_keychron(action="set_layer_binding")` writes safely to `~/.config/keysight/keychron_profiles.json` by default. Direct USB Raw HID EEPROM flashing (`flash_eeprom: true`) is disabled unless `"agent_allow_hardware_flash": true` is explicitly set in `~/.config/keysight/config.json`, and always takes an automatic pre-flash backup plus readback verification.

## Reporting a Vulnerability

Please report security issues privately via GitHub Security Advisories at:
https://github.com/mischa-thisness/keysight/security/advisories/new

Include reproduction steps, OS/version, and impact. Please do not open public issues for unpatched security vulnerabilities.
