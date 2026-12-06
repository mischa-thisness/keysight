# Changelog

All notable changes to **KeySight** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Changed
- **OLED × Google Neon Visual Rebrand & Technical Copy Polish (`README.md`, `docs/assets/`, `llms.txt`, `SECURITY.md`, `mcp/README.md`, `skills/`):** Regenerated hero banner, GitHub social preview, luminous vector icon, architecture blueprint, and showcase frames in true `#000000` OLED Neon styling, and refined repo descriptions, badges, and docs to focus on concrete engineering specifications and technical differentiators.
- **Documentation Alignment (`2026-12-05`):** Updated `README.md` heading version to `v1.2.1` to match the latest release.

## [v1.2.1] — 2026-12-04

### Highlights
- **Audit PR #1 Agent API & Data Safety (`cb56747`):** Per-install bearer token & `Host` validation across all three servers, read-only `agent_*` guardrails, Keychron `M0–M15` allowlist + flash confirmation, safe non-destructive `keybindings.json` / `state.json` writes, macOS hardened runtime, and opt-in Windows logon task.
- **CI & Repo Hygiene (`305d339`):** Upgraded CI to Node 24-compatible Actions (`@v7`/`@v6`) with concurrency/timeouts, normalized `.gitattributes`, and added Dependabot & Issue/PR templates.

### Changed
- **Documentation & Sovereign Studio Visuals (`f2f2fe4`, `e0aa412`):** Added Sovereign Studio hero art, hardware icons, architecture schematics, cross-OS screenshots, and an evergreen README hero banner.

## [v1.2.0] — 2026-11-29

### Added
- **Initial MIT Public Release (`eca72e6`, `d2a4a92`, `61cf16a`):**
  - Cross-OS native keyboard shortcut overlay, spaced-repetition shortcut trainer, and Keychron QMK/VIA studio for macOS (`KeySight.app`) and Windows 11 (`KeySightWin`).
  - Live per-application shortcut discovery, Hold-modifier HUD, and guarded EEPROM keymap operations.
  - Embedded Streamable HTTP MCP, REST API v1, OpenAPI 3.1, and SSE server, standalone stdio MCP proxy, portable AI agent skill (`skills/keysight/SKILL.md`), `llms.txt`, `AGENTS.md`, `SECURITY.md`, and `CONTRIBUTING.md`.
