import AppKit
import ApplicationServices
import Darwin
import Foundation

let args = Array(CommandLine.arguments.dropFirst())
let cmd = args.first?.lowercased() ?? "toggle"

let supportDir = FileManager.default.homeDirectoryForCurrentUser
    .appendingPathComponent("Library/Application Support/KeySight", isDirectory: true)
let stateURL = supportDir.appendingPathComponent("state.json")
let statusURL = supportDir.appendingPathComponent("keysight-status.json")

func printHelp() {
    print("""
    KeySight CLI — Native macOS Shortcut Key Overlay & Trainer

    Usage:
      keysight toggle              Toggle the floating Shortcut HUD Overlay (⌃⌥⌘/)
      keysight show                Show the Shortcut HUD Overlay
      keysight hide                Hide the Shortcut HUD Overlay
      keysight search <query>      Open Overlay pre-filtered to a feature/app/key (e.g. 'keysight search sleep')
      keysight audit               Print live cross-layer shortcut conflict & system hotkey audit (add --hud to open in HUD)
      keysight conflicts           Open the Audit & Conflicts view in the HUD
      keysight train               Open Interactive Live Keypress Trainer Arena (⌃⌥⌘L)
      keysight quiz                Open 4-Choice Speed Quiz
      keysight tours               Open Guided App Tours
      keysight xray                Toggle Spatial X-Ray On-UI Badges (⌃⌥⌘X)
      keysight strip               Toggle Always-On Pinned Practice Strip (⌃⌥⌘H)
      keysight keychron            Open Keychron Q12 HE Live Firmware Studio (⌃⌥⌘G)
      keysight settings            Open KeySight Settings
      keysight refresh             Rescan live menus & local config files
      keysight status              Print live JSON status (running, shortcuts, Q12 HE, conflicts, Accessibility)
      keysight mcp-config [client] Print MCP JSON client snippet (http|stdio|claude|cursor|antigravity|codex|vscode)
    """)
}

let commandSocketPath = supportDir.appendingPathComponent("command.sock").path

/// Sends one command line to KeySight.app over its 0600 command socket. The socket file must be a socket owned by
/// this user, so a file planted by someone else is never used. Retries briefly while a just-launched app starts up.
func sendOverCommandSocket(_ urlString: String, attempts: Int = 8) -> Bool {
    for attempt in 0..<attempts {
        if attempt > 0 { Thread.sleep(forTimeInterval: 0.15) }
        var st = stat()
        guard lstat(commandSocketPath, &st) == 0, (st.st_mode & S_IFMT) == S_IFSOCK, st.st_uid == getuid() else { continue }
        var addr = sockaddr_un()
        let pathBytes = Array(commandSocketPath.utf8)
        guard pathBytes.count < MemoryLayout.size(ofValue: addr.sun_path) else { return false }
        addr.sun_family = sa_family_t(AF_UNIX)
        withUnsafeMutableBytes(of: &addr.sun_path) { raw in
            raw.copyBytes(from: pathBytes)
            raw[pathBytes.count] = 0
        }
        let fd = socket(AF_UNIX, SOCK_STREAM, 0)
        guard fd >= 0 else { return false }
        defer { Darwin.close(fd) }
        var noSigPipe: Int32 = 1
        _ = setsockopt(fd, SOL_SOCKET, SO_NOSIGPIPE, &noSigPipe, socklen_t(MemoryLayout<Int32>.size))
        let connected = withUnsafePointer(to: &addr) { ptr in
            ptr.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                Darwin.connect(fd, $0, socklen_t(MemoryLayout<sockaddr_un>.size))
            }
        }
        guard connected == 0 else { continue }
        let line = Array((urlString + "\n").utf8)
        let written = line.withUnsafeBytes { Darwin.write(fd, $0.baseAddress, $0.count) }
        guard written == line.count else { continue }
        var tv = timeval(tv_sec: 2, tv_usec: 0)
        _ = setsockopt(fd, SOL_SOCKET, SO_RCVTIMEO, &tv, socklen_t(MemoryLayout<timeval>.size))
        var ack = [UInt8](repeating: 0, count: 64)
        _ = Darwin.read(fd, &ack, ack.count)
        return true
    }
    return false
}

/// Commands an older KeySight.app (without the command socket) still accepts as a DistributedNotification.
/// Anything else, and in particular search text, is never broadcast to other processes.
let broadcastSafeCommands: Set<String> = ["keysight://toggle", "keysight://show", "keysight://hide", "keysight://status"]

func postCommand(_ urlString: String) {
    if sendOverCommandSocket(urlString) { return }
    guard broadcastSafeCommands.contains(urlString) else {
        fputs("KeySight.app did not accept the command (no command socket; update or restart KeySight.app).\n", stderr)
        return
    }
    DistributedNotificationCenter.default().postNotificationName(
        NSNotification.Name("us.thisness.keysight.command"),
        object: urlString,
        userInfo: nil,
        deliverImmediately: true
    )
    RunLoop.main.run(until: Date().addingTimeInterval(0.08))
}

func ensureRunning() -> Bool {
    if !NSRunningApplication.runningApplications(withBundleIdentifier: "us.thisness.keysight").isEmpty {
        return true
    }
    let candidates = [
        "/Applications/KeySight.app",
        FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Applications/KeySight.app").path
    ]
    for path in candidates where FileManager.default.fileExists(atPath: path) {
        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: "/usr/bin/open")
        proc.arguments = ["-gj", path, "--args", "--background"]
        try? proc.run()
        proc.waitUntilExit()
        Thread.sleep(forTimeInterval: 0.65)
        return true
    }
    return false
}

if cmd == "-h" || cmd == "--help" || cmd == "help" {
    printHelp()
    exit(0)
}

/// The shared config folder: `KEYSIGHT_CONFIG_DIR`, else ~/.config/keysight (as KeySight.app and Python use).
func sharedConfigDir() -> URL {
    let env = ProcessInfo.processInfo.environment
    if let d = env["KEYSIGHT_CONFIG_DIR"]?.trimmingCharacters(in: .whitespacesAndNewlines), !d.isEmpty {
        return URL(fileURLWithPath: (d as NSString).expandingTildeInPath, isDirectory: true)
    }
    return FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".config/keysight", isDirectory: true)
}

func loadSharedConfig() -> [String: Any] {
    guard let data = try? Data(contentsOf: sharedConfigDir().appendingPathComponent("config.json")),
          let cfg = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else { return [:] }
    return cfg
}

/// The agent API port, by the same rule as KeySight.app, KeySightWin and mcp/keysight_mcp.py:
/// `KEYSIGHT_MCP_PORT` (1024-65535), else `agent_mcp_port` from config.json, else 18430.
func resolveAgentPort() -> Int {
    if let raw = ProcessInfo.processInfo.environment["KEYSIGHT_MCP_PORT"]?.trimmingCharacters(in: .whitespacesAndNewlines),
       let p = Int(raw), (1024...65535).contains(p) {
        return p
    }
    if let n = loadSharedConfig()["agent_mcp_port"] as? NSNumber, CFGetTypeID(n) != CFBooleanGetTypeID() {
        let d = n.doubleValue
        if d >= 1024 && d <= 65535 && d.rounded() == d { return Int(d) }
    }
    return 18430
}

/// Token an HTTP MCP client must send on every request: `KEYSIGHT_MCP_TOKEN`, else `agent_remote_token`
/// from config.json, else the per-install token in `<config dir>/agent_token` (created 0600 if missing;
/// the same file KeySight.app and mcp/keysight_mcp.py use).
func resolveAgentClientToken() -> String {
    let env = ProcessInfo.processInfo.environment
    if let t = env["KEYSIGHT_MCP_TOKEN"]?.trimmingCharacters(in: .whitespacesAndNewlines), !t.isEmpty {
        return t
    }
    let configDir = sharedConfigDir()
    if let t = (loadSharedConfig()["agent_remote_token"] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines), !t.isEmpty {
        return t
    }
    let tokenPath = configDir.appendingPathComponent("agent_token").path
    func readToken() -> String? {
        guard let data = FileManager.default.contents(atPath: tokenPath),
              let t = String(data: data, encoding: .utf8)?.trimmingCharacters(in: .whitespacesAndNewlines),
              t.utf8.count >= 32 else { return nil }
        return t
    }
    if let existing = readToken() { return existing }
    try? FileManager.default.createDirectory(at: configDir, withIntermediateDirectories: true,
                                             attributes: [.posixPermissions: NSNumber(value: 0o700)])
    let fd = Darwin.open(tokenPath, O_WRONLY | O_CREAT | O_EXCL, 0o600)
    guard fd >= 0 else { return readToken() ?? "" }
    var rng = SystemRandomNumberGenerator()
    let fresh = (0..<32).map { _ in String(format: "%02x", UInt8.random(in: 0...255, using: &rng)) }.joined()
    let line = Array((fresh + "\n").utf8)
    let written = line.withUnsafeBytes { Darwin.write(fd, $0.baseAddress, $0.count) }
    Darwin.close(fd)
    guard written == line.count else {
        Darwin.unlink(tokenPath)
        return ""
    }
    return fresh
}

/// Absolute path of mcp/keysight_mcp.py for a stdio client entry, like the Python and Windows printers give:
/// `KEYSIGHT_MCP_SCRIPT` if set, else `mcp/keysight_mcp.py` under the current directory (a checkout), else a
/// placeholder with a note on stderr. A relative path would resolve against the MCP client's own directory.
func resolvePythonServerScript() -> String {
    let env = ProcessInfo.processInfo.environment
    if let s = env["KEYSIGHT_MCP_SCRIPT"]?.trimmingCharacters(in: .whitespacesAndNewlines), !s.isEmpty {
        return URL(fileURLWithPath: (s as NSString).expandingTildeInPath).standardizedFileURL.path
    }
    let local = URL(fileURLWithPath: FileManager.default.currentDirectoryPath, isDirectory: true)
        .appendingPathComponent("mcp/keysight_mcp.py").standardizedFileURL
    if FileManager.default.fileExists(atPath: local.path) { return local.path }
    fputs("NOTE: run this from your keysight checkout or set KEYSIGHT_MCP_SCRIPT, then replace the placeholder path.\n", stderr)
    return "/path/to/keysight/mcp/keysight_mcp.py"
}

if cmd == "mcp-config" || cmd == "--mcp-config" {
    let client = (args.count > 1 ? args[1] : "http").lowercased()
    let port = resolveAgentPort()
    let url = "http://127.0.0.1:\(port)/mcp"
    let obj: [String: Any]
    if client == "stdio" || client == "claude" {
        // The stdio server reads the local token itself; nothing secret goes into the client config.
        obj = ["mcpServers": ["keysight": ["command": "python3", "args": [resolvePythonServerScript()]]]]
    } else {
        var entry: [String: Any] = ["url": url]
        if client == "vscode" { entry["type"] = "http" }
        let token = resolveAgentClientToken()
        if !token.isEmpty {
            entry["headers"] = ["Authorization": "Bearer \(token)"]
            fputs("NOTE: this snippet contains your local KeySight API token. Treat it like a password.\n", stderr)
        }
        obj = client == "vscode" ? ["servers": ["keysight": entry]] : ["mcpServers": ["keysight": entry]]
    }
    if let data = try? JSONSerialization.data(withJSONObject: obj, options: [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]),
       let str = String(data: data, encoding: .utf8) {
        print(str)
    }
    exit(0)
}

if cmd == "status" {
    let running = !NSRunningApplication.runningApplications(withBundleIdentifier: "us.thisness.keysight").isEmpty
    if running {
        postCommand("keysight://status")
        Thread.sleep(forTimeInterval: 0.12)
    }
    if running,
       let data = try? Data(contentsOf: statusURL),
       var json = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] {
        json.removeValue(forKey: "entries") // keep status compact; `audit` dumps full entries
        if let pretty = try? JSONSerialization.data(withJSONObject: json, options: [.prettyPrinted, .sortedKeys]),
           let str = String(data: pretty, encoding: .utf8) {
            print(str)
            exit(0)
        }
    }
    let fallback: [String: Any] = [
        "running": running,
        "app_path": "/Applications/KeySight.app",
        "state_path": stateURL.path,
        "state_exists": FileManager.default.fileExists(atPath: stateURL.path),
        "accessibility_trusted": AXIsProcessTrusted()
    ]
    if let pretty = try? JSONSerialization.data(withJSONObject: fallback, options: [.prettyPrinted, .sortedKeys]),
       let str = String(data: pretty, encoding: .utf8) {
        print(str)
    }
    exit(0)
}

if cmd == "audit" && !args.contains("--hud") {
    let running = !NSRunningApplication.runningApplications(withBundleIdentifier: "us.thisness.keysight").isEmpty
    if running {
        postCommand("keysight://status")
        Thread.sleep(forTimeInterval: 0.15)
    }
    if let data = try? Data(contentsOf: statusURL),
       let json = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any],
       let entries = json["entries"] as? [[String: Any]] {
        let conflicts = entries.filter { ($0["isConflict"] as? Bool) == true }
        print("KeySight Shortcut Audit — \(entries.count) audited entries · \(conflicts.count) conflict(s)")
        print(String(repeating: "─", count: 78))
        for e in entries {
            let status = e["status"] as? String ?? "INFO"
            let chord = e["chord"] as? String ?? ""
            let owner = e["owner"] as? String ?? ""
            let notes = e["notes"] as? String ?? ""
            let flag = (e["isConflict"] as? Bool) == true ? "⚠" : "✓"
            print("  \(flag) [\(status)] \(chord)  —  \(owner)")
            if !notes.isEmpty {
                print("      \(notes)")
            }
        }
        exit(0)
    }
    if !ensureRunning() {
        fputs("KeySight.app is not running and was not found at /Applications/KeySight.app\n", stderr)
        exit(1)
    }
    postCommand("keysight://audit")
    exit(0)
}

var urlString = "keysight://\(cmd)"
if cmd == "search" && args.count > 1 {
    let q = args.dropFirst().joined(separator: " ")
    // .urlQueryAllowed keeps '&', '=', '+' and '#', which would end or change the q value.
    var allowed = CharacterSet.urlQueryAllowed
    allowed.remove(charactersIn: "&=+#")
    let enc = q.addingPercentEncoding(withAllowedCharacters: allowed) ?? q
    urlString = "keysight://search?q=\(enc)"
}

if !ensureRunning() {
    fputs("KeySight.app not found at /Applications/KeySight.app\n", stderr)
    exit(1)
}

postCommand(urlString)
