# Contributing to KeySight

Contributions, bug reports, catalog additions, and cross-OS parity improvements are welcome!

## Development Setup

### Windows 11 (`KeySightWin`)
- Requires [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows 11 (x64).
- Build and verify:
  ```powershell
  dotnet build windows\KeySightWin\KeySightWin.csproj -c Release
  dotnet test windows\KeySightWin.Tests -c Release
  .\windows\build.ps1
  .\windows\KeySightWin\publish\KeySightWin.exe --self-test
  Get-Content "$env:TEMP\keysightwin-selftest.json"
  ```

### macOS (`KeySight.app`)
- Requires macOS 14+ (Apple Silicon) and Xcode Command Line Tools (`swiftc`).
- Build and verify:
  ```bash
  cd macos/KeySight
  ./build.sh
  /Applications/KeySight.app/Contents/MacOS/KeySight --self-test
  swift test
  ```

### Universal Python MCP Server (`mcp/keysight_mcp.py`)
- Pure Python 3.9+ standard library (zero third-party dependencies).
- Syntax check and run the full isolated self-test (uses a temporary directory and never mutates your real `~/.config/keysight/`):
  ```bash
  python3 -m py_compile mcp/keysight_mcp.py
  python3 mcp/keysight_mcp.py --self-test          # runs the mcp/tests unittest suite
  python3 -m unittest discover -s mcp/tests -v     # same suite, run directly
  ```
- New behaviour gets a test in `mcp/tests/` (stdlib `unittest`, no pytest). Derive from
  `_support.IsolatedConfigTestCase` so the test gets its own temporary config directory.

## Standards & Pull Request Checklist

1. **Cross-OS & MCP Parity:** Keep tool names, parameters, annotations, resources, and prompts synchronized across `windows/KeySightWin/Services/KeySightAgentServer.cs`, `macos/KeySight/Sources/KeySight/Engine/KeySightAgentServer.swift`, and `mcp/keysight_mcp.py`.
2. **Zero-PII Hygiene:** Never commit personal hostnames, LAN/Tailscale IPs, device serial numbers, personal emails, hardcoded user home paths, or tokens. Use RFC 5737 / RFC 6598 documentation IPs and generic labels in examples.
3. **Tests:** Cover new parsers, writers, auth and codec logic with unit tests: `mcp/tests` (Python `unittest`), `windows/KeySightWin.Tests` (xUnit) and `macos/KeySight/Tests/KeySightTests` (XCTest). Writers that touch other apps' files take temporary roots in tests (`RebindRoots` on Windows, `homeDirectory` on macOS) and must never run against real dotfiles. Codec changes update `spec/qmk_golden.json`, which all three suites read.
4. **Zero External Dependencies:** Keep `mcp/keysight_mcp.py` 100% Python stdlib, `KeySightWin` 100% .NET 8 BCL, and `KeySight.app` 100% Apple system frameworks. Test-only packages (xUnit in `windows/KeySightWin.Tests`) are fine; they never ship.
5. **Verify Reality:** Run the relevant build, unit tests and `--self-test` commands before opening a PR.
