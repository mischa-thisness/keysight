import Darwin
import Foundation

/// Local command channel between KeySightCLI and KeySight.app: a Unix domain socket at
/// `~/Library/Application Support/KeySight/command.sock`, created mode 0600 inside a 0700 folder. Each connection
/// carries one `keysight://...` line. The server accepts it only when the peer runs as the same user
/// (`getpeereid`), so unlike a DistributedNotification the command (and any search text in it) is never
/// broadcast to other processes in the session, and sandboxed apps cannot reach it.
final class KeySightCommandSocket: @unchecked Sendable {
    static let fileName = "command.sock"

    static var socketPath: String {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/KeySight", isDirectory: true)
            .appendingPathComponent(fileName).path
    }

    private let path: String
    private let handler: @Sendable (URL) -> Void
    private let queue = DispatchQueue(label: "us.thisness.keysight.command-socket", qos: .userInitiated)
    private var listenFD: Int32 = -1
    private var source: DispatchSourceRead?

    init(path: String = KeySightCommandSocket.socketPath, handler: @escaping @Sendable (URL) -> Void) {
        self.path = path
        self.handler = handler
    }

    /// Fills a sockaddr_un for `path`; returns nil if the path does not fit in sun_path.
    static func makeAddress(_ path: String) -> sockaddr_un? {
        var addr = sockaddr_un()
        let bytes = Array(path.utf8)
        let capacity = MemoryLayout.size(ofValue: addr.sun_path)
        guard !bytes.isEmpty, bytes.count < capacity else { return nil }
        addr.sun_family = sa_family_t(AF_UNIX)
        withUnsafeMutableBytes(of: &addr.sun_path) { raw in
            raw.copyBytes(from: bytes)
            raw[bytes.count] = 0
        }
        return addr
    }

    @discardableResult
    func start() -> Bool {
        let dir = (path as NSString).deletingLastPathComponent
        try? FileManager.default.createDirectory(atPath: dir, withIntermediateDirectories: true,
                                                 attributes: [.posixPermissions: NSNumber(value: 0o700)])
        chmod(dir, 0o700)

        // Remove a stale socket from an earlier run, but never follow or delete anything that is not a socket.
        var st = stat()
        if lstat(path, &st) == 0 {
            guard (st.st_mode & S_IFMT) == S_IFSOCK, st.st_uid == getuid() else {
                NSLog("[KeySight] command socket path is not our socket; CLI commands are disabled")
                return false
            }
            unlink(path)
        }

        guard var addr = Self.makeAddress(path) else { return false }
        let fd = socket(AF_UNIX, SOCK_STREAM, 0)
        guard fd >= 0 else { return false }
        let oldMask = umask(0o077)
        let bound = withUnsafePointer(to: &addr) { ptr in
            ptr.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                Darwin.bind(fd, $0, socklen_t(MemoryLayout<sockaddr_un>.size))
            }
        }
        umask(oldMask)
        guard bound == 0, chmod(path, 0o600) == 0, listen(fd, 8) == 0 else {
            Darwin.close(fd)
            return false
        }
        _ = fcntl(fd, F_SETFL, fcntl(fd, F_GETFL) | O_NONBLOCK)
        listenFD = fd

        let src = DispatchSource.makeReadSource(fileDescriptor: fd, queue: queue)
        src.setEventHandler { [weak self] in self?.acceptPending() }
        src.setCancelHandler { _ = Darwin.close(fd) }
        source = src
        src.resume()
        return true
    }

    func stop() {
        source?.cancel()
        source = nil
        if listenFD >= 0 { unlink(path) }
        listenFD = -1
    }

    private func acceptPending() {
        while true {
            let client = accept(listenFD, nil, nil)
            guard client >= 0 else { return }
            serve(client)
        }
    }

    private func serve(_ client: Int32) {
        defer { Darwin.close(client) }
        _ = fcntl(client, F_SETFL, fcntl(client, F_GETFL) & ~O_NONBLOCK)
        var peerUID: uid_t = 0
        var peerGID: gid_t = 0
        guard getpeereid(client, &peerUID, &peerGID) == 0, peerUID == getuid() else { return }
        // A client that hangs up before the reply must not raise SIGPIPE and terminate the app.
        var noSigPipe: Int32 = 1
        _ = setsockopt(client, SOL_SOCKET, SO_NOSIGPIPE, &noSigPipe, socklen_t(MemoryLayout<Int32>.size))

        var tv = timeval(tv_sec: 1, tv_usec: 0)
        _ = setsockopt(client, SOL_SOCKET, SO_RCVTIMEO, &tv, socklen_t(MemoryLayout<timeval>.size))
        var buf = [UInt8](repeating: 0, count: 4096)
        let n = read(client, &buf, buf.count)
        guard n > 0 else { return }
        let line = String(decoding: buf[0..<n], as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines)
        guard let url = URL(string: line), url.scheme == "keysight" else {
            _ = "rejected\n".withCString { write(client, $0, strlen($0)) }
            return
        }
        handler(url)
        _ = "ok\n".withCString { write(client, $0, strlen($0)) }
    }
}
