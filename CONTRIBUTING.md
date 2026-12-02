# Contributing to KeySight

Contributions, bug reports, catalog additions, and cross-OS parity improvements are welcome!

## Development Setup

### Windows 11 (`KeySightWin`)
- Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows 11 (x64). `global.json` pins
  SDK 10.0 (10.0.100 or any later 10.0 feature band).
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

### Continuous Integration
`.github/workflows/ci.yml` runs on every pull request, so contributors without a Mac (or without Windows) still
see whether they broke the other platform:
- **Python:** the `mcp/tests` suite on Ubuntu, macOS and Windows with Python 3.11 and 3.13.
- **Windows (.NET 10):** `dotnet build` and `dotnet test` with warnings as errors, the same single-file `dotnet publish` as
  `windows/build.ps1` (uploaded as the `KeySightWin-win-x64` artifact), the published exe's `--self-test`,
  the `--mcp` stdio handshake, and a smoke test of the embedded HTTP server on an ephemeral port.
- **macOS:** `swift build -c release`, `swift test`, the built binary's `--self-test` with a throwaway `HOME`,
  and `build.sh` itself (ad-hoc signed).
- **Zero-PII audit** over the whole tree.

## Standards & Pull Request Checklist

1. **Cross-OS & MCP Parity:** Keep tool names, parameters, annotations, resources, and prompts synchronized across `windows/KeySightWin/Services/KeySightAgentServer.cs`, `macos/KeySight/Sources/KeySight/Engine/KeySightAgentServer.swift`, and `mcp/keysight_mcp.py`.
2. **Zero-PII Hygiene:** Never commit personal hostnames, LAN/Tailscale IPs, device serial numbers, personal emails, hardcoded user home paths, or tokens. Use RFC 5737 / RFC 6598 documentation IPs and generic labels in examples.
3. **Tests:** Cover new parsers, writers, auth and codec logic with unit tests: `mcp/tests` (Python `unittest`), `windows/KeySightWin.Tests` (xUnit) and `macos/KeySight/Tests/KeySightTests` (XCTest). Writers that touch other apps' files take temporary roots in tests (`RebindRoots` on Windows, `homeDirectory` on macOS) and must never run against real dotfiles. Codec changes update `spec/qmk_golden.json`, which all three suites read.
4. **Zero External Dependencies:** Keep `mcp/keysight_mcp.py` 100% Python stdlib, `KeySightWin` 100% .NET 10 BCL, and `KeySight.app` 100% Apple system frameworks. Test-only packages (xUnit in `windows/KeySightWin.Tests`) are fine; they never ship.
5. **Verify Reality:** Run the relevant build, unit tests and `--self-test` commands before opening a PR.
