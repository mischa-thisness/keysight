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
- **Opt-In, User-Confirmed Hardware EEPROM Flashing:** `keysight_keychron(action="set_layer_binding")` writes safely to `~/.config/keysight/keychron_profiles.json` by default. Direct USB Raw HID EEPROM flashing (`flash_eeprom: true`) needs all of the following:
  1. The user has set `"agent_allow_hardware_flash": true` by editing `~/.config/keysight/config.json`. The agent API cannot change this key.
  2. The user approves that single write in a native, always-on-top prompt in `KeySight.app` / `KeySightWin.exe` that names the layer, key and new binding. The prompt denies by default and closes without flashing after 30 seconds; a declined request saves and flashes nothing (`hardware_flash_declined`).
  3. The keycode is on the agent allowlist: basic HID keys (including media, mouse and modifiers), modifier chords, mod-tap, layer-tap, layer-mod, layer switching (`TO`/`MO`/`DF`/`TG`/`OSL`/`OSM`/`TT`) and macros `M0`-`M15`. Bootloader, reboot, EEPROM-clear and the rest of the QMK quantum range, magic, lighting, persistent default layer, wireless and vendor keycodes are rejected (`keycode_not_allowed`), for saved profiles as well.

  Every flash still takes an automatic pre-flash backup plus readback verification. The allowlist and prompt restrain the agent API only: the Keychron Studio UI is unrestricted, and software already running as you can talk to the keyboard's VIA interface directly.
- **Elevation on Windows Is Opt-In and Installed Under Program Files:** `KeySightWin.exe` runs with normal rights unless the user installs it with `windows\install.ps1 -Elevated`, which copies it to `%ProgramFiles%\KeySight` (writable only by Administrators and SYSTEM) and registers the elevated `\KeySightWin-Tray` logon task with that absolute path. An elevated task must never start a copy in the repository or the user profile. The app is built with .NET startup hooks and BinaryFormatter disabled, starts `schtasks.exe` by its full System32 path, ignores `KEYSIGHT_CONFIG_DIR` while elevated, writes its own files through randomly named temp files, and, while elevated, refuses to write through a symbolic link or junction in its config, state or log paths.

## Reporting a Vulnerability

Please report security issues privately via GitHub Security Advisories at:
https://github.com/mischa-thisness/keysight/security/advisories/new

Include reproduction steps, OS/version, and impact. Please do not open public issues for unpatched security vulnerabilities.
