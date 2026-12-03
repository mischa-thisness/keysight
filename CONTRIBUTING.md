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
  # KeySightWin.exe is a GUI-subsystem exe: PowerShell does not wait for it, so use Start-Process -Wait.
  $p = Start-Process .\windows\KeySightWin\publish\KeySightWin.exe -ArgumentList '--self-test' -Wait -PassThru
  Get-Content "$env:TEMP\keysightwin-selftest.json"
  if ($p.ExitCode -ne 0) { throw "self-test failed ($($p.ExitCode))" }
  ```
- `--self-test` is isolated: state, log, status file and the shared config dir go to a throwaway folder under
  `%TEMP%` that is deleted afterwards, and it does not read your app configs, the window in front or an attached
  keyboard, so it gives the same result on every machine. `--diagnose` (same `Start-Process -Wait -PassThru` pattern,
  report in `%TEMP%\keysightwin-diagnose.json`) runs the checks that depend on your machine against your real configs
  and a copy of `state.json`; a check that cannot run there is reported as `skip`.

### macOS (`KeySight.app`)
- Requires macOS 14+ (Apple Silicon) and Xcode Command Line Tools (`swiftc`).
- Build and verify:
  ```bash
  cd macos/KeySight
  ./build.sh
  /Applications/KeySight.app/Contents/MacOS/KeySight --self-test
  swift test
  ```
- `--self-test` keeps its state, status file and shared config dir in a throwaway temp folder and does not read your
  app configs, the frontmost app or Accessibility. `--diagnose` runs those machine-dependent checks (live configs,
  the Accessibility menu scrape) against your real configs and a copy of `state.json`, printing `SKIP` for any it
  cannot run.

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
- **Python:** the `mcp/tests` suite on Ubuntu, macOS and Windows with Python 3.11 and 3.13, `spec/generate.py --check`,
  and the conformance corpus (`tests/conformance`) against `mcp/keysight_mcp.py --http`.
- **Windows (.NET 10):** `dotnet build` and `dotnet test` with warnings as errors, the same single-file `dotnet publish` as
  `windows/build.ps1` (uploaded as the `KeySightWin-win-x64` artifact), the published exe's `--self-test`,
  the `--mcp` stdio handshake, and a smoke test of the embedded HTTP server on an ephemeral port; the conformance corpus
  runs against both `--mcp` and the live server.
- **macOS:** `swift build -c release`, `swift test`, the built binary's `--self-test` with a throwaway `HOME`, the
  conformance corpus against the running app's embedded server, and `build.sh` itself (ad-hoc signed).
- **Zero-PII audit:** `scripts/pii_scan.py` over every file `git ls-files` lists (tracked and untracked-but-not-ignored), plus
  its unit tests in `scripts/tests`. Run `python3 scripts/pii_scan.py` before opening a PR. Workflow actions are pinned
  to commit SHAs with a read-only token; Dependabot (`.github/dependabot.yml`) proposes action updates.

## Standards & Pull Request Checklist

1. **Cross-OS & MCP Parity:** Tool names, input schemas, annotations, descriptions, resources, prompts, the server version and protocol versions, and every `config.json` key with its default live only in `spec/` (`mcp-tools.json`, `resources.json`, `prompts.json`, `server.json`, `config.schema.json`). Change them there, run `python3 spec/generate.py` (it rewrites `KeySightSpec.generated.swift`; never edit that file by hand) and keep `config/config.example.json` in step. Behaviour still lives in the three servers (`windows/KeySightWin/Services/KeySightAgentServer.cs`, `macos/KeySight/Sources/KeySight/Engine/KeySightAgentServer.swift`, `mcp/keysight_mcp.py`); a behaviour change that every server must share gets a case in `tests/conformance/cases.json`.
2. **Zero-PII Hygiene:** Never commit personal hostnames, LAN/Tailscale IPs, device serial numbers, personal emails, hardcoded user home paths, or tokens. Use RFC 5737 / RFC 6598 documentation IPs and generic labels in examples.
3. **Tests:** Cover new parsers, writers, auth and codec logic with unit tests: `mcp/tests` (Python `unittest`), `windows/KeySightWin.Tests` (xUnit) and `macos/KeySight/Tests/KeySightTests` (XCTest). Writers that touch other apps' files take temporary roots in tests (`RebindRoots` on Windows, `homeDirectory` on macOS) and must never run against real dotfiles. Codec changes update `spec/qmk_golden.json`, which all three suites read.
4. **Zero External Dependencies:** Keep `mcp/keysight_mcp.py` 100% Python stdlib, `KeySightWin` 100% .NET 10 BCL, and `KeySight.app` 100% Apple system frameworks. Test-only packages (xUnit in `windows/KeySightWin.Tests`) are fine; they never ship.
5. **Verify Reality:** Run the relevant build, unit tests and `--self-test` commands before opening a PR.
