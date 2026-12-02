import Foundation

/// Live watcher for the exact local config files KeySight parses (Spaceman, Hammerspoon, Hex, Ghostty, tmux,
/// Antigravity / VS Code, Antigravity CLI, Chrome extension commands, macOS symbolic hotkeys,
/// InstantSpaceSwitcher and the preference plists that carry NSUserKeyEquivalents).
///
/// - Each config file is watched through a vnode source on the file itself, so in-place saves fire. When an
///   editor or cfprefsd replaces the file by rename (atomic save), the dead descriptor is dropped and the watch
///   is re-armed on the new file.
/// - A file that does not exist yet is picked up by watching its parent directory (entry changes only), and a
///   parent that does not exist yet is retried on a slow cadence, so tools installed after launch are synced.
/// - Every source has its own debounce, and a change is only reported when the source's signature
///   (inode, size, mtime, or a content fingerprint for noisy files) actually differs from the last report.
/// - Broad directories such as ~/Library/Preferences or the Chrome profile are never watched as a whole.
public final class ConfigFileWatcher: @unchecked Sendable {
    /// One logical config source reported to `onChanged` by `label`.
    public struct Target: Sendable {
        public var label: String
        /// Files watched individually (fd on the file, re-armed after atomic saves).
        public var files: [String]
        /// Directories whose entry list matters (watched non-recursively).
        public var directories: [String]
        public var debounceSec: TimeInterval
        /// Optional per-file content fingerprint. When set, a file only counts as changed when this value changes,
        /// which keeps files that are rewritten for unrelated reasons (Chrome Preferences, global prefs) quiet.
        public var fingerprint: (@Sendable (String) -> String?)?

        public init(label: String, files: [String], directories: [String] = [], debounceSec: TimeInterval,
                    fingerprint: (@Sendable (String) -> String?)? = nil) {
            self.label = label
            self.files = files
            self.directories = directories
            self.debounceSec = debounceSec
            self.fingerprint = fingerprint
        }
    }

    /// Label used for NSUserKeyEquivalents (App Shortcuts) changes; the controller invalidates menu caches on it.
    public static let userKeyEquivalentsLabel = "macOS App Shortcuts"
    /// Slow safety net: re-arm missing paths and report any change a vnode event could not deliver.
    private static let retryInterval: TimeInterval = 300

    private struct Armed {
        let source: DispatchSourceFileSystemObject
        let token: Int
    }

    private let queue = DispatchQueue(label: "us.thisness.keysight.fsmonitor", qos: .utility)
    private let queueKey = DispatchSpecificKey<Bool>()
    private let onChanged: @Sendable (String) -> Void

    // All mutable state below is only touched on `queue`.
    private var targets: [String: Target] = [:]
    private var fileSources: [String: Armed] = [:]
    private var dirSources: [String: Armed] = [:]
    private var lastSignature: [String: String] = [:]
    private var fingerprintCache: [String: (stat: String, value: String)] = [:]
    private var debounceWork: [String: DispatchWorkItem] = [:]
    private var retryTimer: DispatchSourceTimer?
    private var dynamicUserKeyEquivalentFiles: [String] = []
    private var nextToken = 0
    private var running = false

    public init(onChanged: @escaping @Sendable (String) -> Void) {
        self.onChanged = onChanged
        queue.setSpecific(key: queueKey, value: true)
    }

    public func start() {
        onQueue {
            self.stopLocked()
            self.running = true
            for var t in Self.defaultTargets() {
                if t.label == Self.userKeyEquivalentsLabel {
                    t.files = Array(Set(t.files + self.dynamicUserKeyEquivalentFiles)).sorted()
                }
                self.targets[t.label] = t
            }
            self.refreshWatches()
            for t in self.targets.values { self.lastSignature[t.label] = self.signature(of: t) }
            let timer = DispatchSource.makeTimerSource(queue: self.queue)
            timer.schedule(deadline: .now() + Self.retryInterval, repeating: Self.retryInterval, leeway: .seconds(30))
            timer.setEventHandler { [weak self] in self?.periodicCheck() }
            timer.resume()
            self.retryTimer = timer
        }
    }

    public func stop() {
        onQueue { self.stopLocked() }
    }

    /// Replaces the set of preference plists watched for NSUserKeyEquivalents (the plists that contained
    /// App Shortcuts at the last full scan, as reported by `LiveConfigParser`).
    public func setUserKeyEquivalentFiles(_ paths: [String]) {
        queue.async {
            self.dynamicUserKeyEquivalentFiles = paths
            guard self.running, var t = self.targets[Self.userKeyEquivalentsLabel] else { return }
            let wanted = Array(Set(Self.staticUserKeyEquivalentFiles() + paths)).sorted()
            guard wanted != t.files.sorted() else { return }
            t.files = wanted
            self.targets[t.label] = t
            self.refreshWatches()
            // The parse that produced this list already reflects the files' current contents.
            self.lastSignature[t.label] = self.signature(of: t)
        }
    }

    // MARK: - Targets

    private static func home() -> String {
        FileManager.default.homeDirectoryForCurrentUser.path
    }

    private static func staticUserKeyEquivalentFiles() -> [String] {
        let prefs = "\(home())/Library/Preferences"
        return [
            // Global App Shortcuts ("All Applications") live in the global domain.
            "\(prefs)/.GlobalPreferences.plist",
            // System Settings records which apps have App Shortcuts here, so a first shortcut for a new app is seen.
            "\(prefs)/com.apple.universalaccess.plist"
        ]
    }

    static func defaultTargets() -> [Target] {
        let home = home()
        let appSupport = "\(home)/Library/Application Support"
        let prefs = "\(home)/Library/Preferences"
        let chrome = "\(appSupport)/Google/Chrome/Default"
        return [
            Target(label: "Spaceman", files: ["\(appSupport)/Spaceman/config.toml"], debounceSec: 0.35),
            Target(label: "Hammerspoon", files: ["\(home)/.hammerspoon/init.lua"], debounceSec: 0.35),
            Target(label: "Hex", files: ["\(appSupport)/hex/settings.json"], debounceSec: 0.35),
            Target(label: "Ghostty", files: ["\(home)/.config/ghostty/config"], debounceSec: 0.35),
            Target(label: "tmux (.tmux.conf)", files: ["\(home)/.tmux.conf"], debounceSec: 0.35),
            Target(label: "Antigravity CLI", files: ["\(home)/.gemini/antigravity-cli/keybindings.json"], debounceSec: 0.35),
            Target(label: "Antigravity", files: ["\(appSupport)/Antigravity/User/keybindings.json"], debounceSec: 0.45),
            Target(label: "VS Code", files: ["\(appSupport)/Code/User/keybindings.json"], debounceSec: 0.45),
            Target(label: "Chrome Extensions",
                   files: ["\(chrome)/Preferences"],
                   directories: ["\(chrome)/Extensions"],
                   debounceSec: 1.2,
                   fingerprint: { ConfigFileWatcher.chromeCommandsFingerprint(path: $0) }),
            Target(label: "macOS Keyboard Shortcuts", files: ["\(prefs)/com.apple.symbolichotkeys.plist"], debounceSec: 1.0),
            Target(label: "InstantSpaceSwitcher", files: ["\(prefs)/com.interversehq.InstantSpaceSwitcher.cmdtab.plist"], debounceSec: 1.0),
            Target(label: userKeyEquivalentsLabel,
                   files: staticUserKeyEquivalentFiles(),
                   debounceSec: 1.5,
                   fingerprint: { ConfigFileWatcher.userKeyEquivalentsFingerprint(path: $0) })
        ]
    }

    // MARK: - Fingerprints

    /// Chrome rewrites Preferences for every pref change; only `extensions.commands` matters to KeySight.
    static func chromeCommandsFingerprint(path: String) -> String? {
        guard let data = FileManager.default.contents(atPath: path),
              let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return nil }
        let commands = (root["extensions"] as? [String: Any])?["commands"]
        return stableDescription(commands)
    }

    /// Only NSUserKeyEquivalents (or, for universalaccess, the list of apps with App Shortcuts) matters.
    static func userKeyEquivalentsFingerprint(path: String) -> String? {
        guard let data = FileManager.default.contents(atPath: path),
              let dict = try? PropertyListSerialization.propertyList(from: data, format: nil) as? [String: Any] else { return nil }
        if path.hasSuffix("/com.apple.universalaccess.plist") {
            return stableDescription(dict["com.apple.custommenu.apps"])
        }
        return stableDescription(dict["NSUserKeyEquivalents"])
    }

    /// Order-independent textual form of a JSON / plist value, used only for change detection.
    static func stableDescription(_ value: Any?) -> String {
        guard let value else { return "nil" }
        switch value {
        case let dict as [String: Any]:
            return "{" + dict.keys.sorted().map { "\($0)=\(stableDescription(dict[$0]))" }.joined(separator: ",") + "}"
        case let arr as [Any]:
            return "[" + arr.map { stableDescription($0) }.joined(separator: ",") + "]"
        default:
            return "\(value)"
        }
    }

    /// Cheap identity of a file: inode, size and modification time ("-" when missing).
    static func statSignature(_ path: String) -> String {
        var st = stat()
        guard stat(path, &st) == 0 else { return "-" }
        return "\(st.st_ino):\(st.st_size):\(st.st_mtimespec.tv_sec).\(st.st_mtimespec.tv_nsec)"
    }

    private static func directorySignature(_ path: String) -> String {
        guard let names = try? FileManager.default.contentsOfDirectory(atPath: path) else { return "-" }
        return names.sorted().joined(separator: "\u{1F}")
    }

    private func signature(of t: Target) -> String {
        var parts: [String] = []
        for f in t.files {
            let st = Self.statSignature(f)
            if let fp = t.fingerprint, st != "-" {
                if let cached = fingerprintCache[f], cached.stat == st {
                    parts.append(cached.value)
                } else {
                    let value = fp(f) ?? "unreadable:\(st)"
                    fingerprintCache[f] = (st, value)
                    parts.append(value)
                }
            } else {
                fingerprintCache[f] = nil
                parts.append(st)
            }
        }
        for d in t.directories { parts.append(Self.directorySignature(d)) }
        return parts.joined(separator: "|")
    }

    // MARK: - Watch management (queue only)

    private func onQueue(_ work: () -> Void) {
        if DispatchQueue.getSpecific(key: queueKey) == true {
            work()
        } else {
            queue.sync(execute: work)
        }
    }

    private func stopLocked() {
        running = false
        retryTimer?.cancel()
        retryTimer = nil
        for w in debounceWork.values { w.cancel() }
        debounceWork.removeAll()
        for a in fileSources.values { a.source.cancel() }
        fileSources.removeAll()
        for a in dirSources.values { a.source.cancel() }
        dirSources.removeAll()
        targets.removeAll()
        lastSignature.removeAll()
        fingerprintCache.removeAll()
    }

    /// Arms every file that exists, watches the parent of every file that does not, watches target directories,
    /// and drops watches nobody needs any more.
    private func refreshWatches() {
        guard running else { return }
        var wantedFiles = Set<String>()
        var wantedDirs = Set<String>()
        for t in targets.values {
            for f in t.files {
                wantedFiles.insert(f)
                if fileSources[f] == nil { armFile(f) }
                if fileSources[f] == nil { wantedDirs.insert((f as NSString).deletingLastPathComponent) }
            }
            for d in t.directories { wantedDirs.insert(d) }
        }
        for (p, a) in fileSources where !wantedFiles.contains(p) {
            a.source.cancel()
            fileSources[p] = nil
        }
        for (p, a) in dirSources where !wantedDirs.contains(p) {
            a.source.cancel()
            dirSources[p] = nil
        }
        for p in wantedDirs where dirSources[p] == nil {
            armDirectory(p)
        }
    }

    private func makeToken() -> Int {
        nextToken += 1
        return nextToken
    }

    @discardableResult
    private func armFile(_ path: String) -> Bool {
        if fileSources[path] != nil { return true }
        let fd = open(path, O_EVTONLY)
        guard fd >= 0 else { return false }
        let token = makeToken()
        let src = DispatchSource.makeFileSystemObjectSource(
            fileDescriptor: fd,
            eventMask: [.write, .extend, .attrib, .delete, .rename, .revoke],
            queue: queue
        )
        src.setEventHandler { [weak self] in
            self?.fileEvent(path: path, token: token)
        }
        src.setCancelHandler {
            close(fd)
        }
        src.resume()
        fileSources[path] = Armed(source: src, token: token)
        return true
    }

    private func armDirectory(_ path: String) {
        let fd = open(path, O_EVTONLY)
        guard fd >= 0 else { return } // Missing parent: picked up by the periodic check.
        let token = makeToken()
        let src = DispatchSource.makeFileSystemObjectSource(
            fileDescriptor: fd,
            eventMask: [.write, .delete, .rename, .revoke],
            queue: queue
        )
        src.setEventHandler { [weak self] in
            self?.directoryEvent(path: path, token: token)
        }
        src.setCancelHandler {
            close(fd)
        }
        src.resume()
        dirSources[path] = Armed(source: src, token: token)
    }

    private func fileEvent(path: String, token: Int) {
        guard running, let armed = fileSources[path], armed.token == token else { return }
        let flags = armed.source.data
        if !flags.intersection([.delete, .rename, .revoke]).isEmpty {
            // Atomic save: the path now names a new inode (or nothing for a moment). Drop the dead fd and re-arm.
            armed.source.cancel()
            fileSources[path] = nil
            if !armFile(path) {
                queue.asyncAfter(deadline: .now() + 0.3) { [weak self] in
                    guard let self, self.running else { return }
                    self.refreshWatches() // re-arms, or falls back to watching the parent directory
                    self.scheduleTargets(containingFile: path)
                }
            }
        }
        scheduleTargets(containingFile: path)
    }

    private func directoryEvent(path: String, token: Int) {
        guard running, let armed = dirSources[path], armed.token == token else { return }
        let flags = armed.source.data
        if !flags.intersection([.delete, .rename, .revoke]).isEmpty {
            armed.source.cancel()
            dirSources[path] = nil
        }
        var touched = Set<String>()
        var armedSomething = false
        for t in targets.values {
            if t.directories.contains(path) { touched.insert(t.label) }
            for f in t.files where fileSources[f] == nil && (f as NSString).deletingLastPathComponent == path {
                if armFile(f) {
                    armedSomething = true
                    touched.insert(t.label)
                }
            }
        }
        if armedSomething || dirSources[path] == nil { refreshWatches() }
        for label in touched { schedule(label) }
    }

    private func scheduleTargets(containingFile path: String) {
        for t in targets.values where t.files.contains(path) {
            schedule(t.label)
        }
    }

    private func schedule(_ label: String) {
        guard let t = targets[label] else { return }
        debounceWork[label]?.cancel()
        let work = DispatchWorkItem { [weak self] in
            self?.fireIfChanged(label)
        }
        debounceWork[label] = work
        queue.asyncAfter(deadline: .now() + t.debounceSec, execute: work)
    }

    private func fireIfChanged(_ label: String) {
        debounceWork[label] = nil
        guard running, let t = targets[label] else { return }
        let sig = signature(of: t)
        guard sig != lastSignature[label] else { return }
        lastSignature[label] = sig
        onChanged(label)
    }

    private func periodicCheck() {
        guard running else { return }
        refreshWatches()
        for label in targets.keys where debounceWork[label] == nil {
            fireIfChanged(label)
        }
    }

    deinit {
        stop()
    }
}
