import Foundation

/// Real-time `DispatchSourceFileSystemObject` watcher across all local shortcut config directories
/// (Spaceman, Hammerspoon, Hex, Ghostty, tmux, Antigravity CLI, and macOS ~/Library/Preferences for
/// NSUserKeyEquivalents / SymbolicHotKeys / InstantSpaceSwitcher). Debounces changes cleanly at 300ms
/// so KeySight updates immediately whenever you change a binding in ANY app or config file!
public final class ConfigFileWatcher: @unchecked Sendable {
    private let queue = DispatchQueue(label: "us.thisness.keysight.fsmonitor", qos: .utility)
    private var sources: [DispatchSourceFileSystemObject] = []
    private var debounceWork: DispatchWorkItem?
    private let onChanged: @Sendable (String) -> Void

    public init(onChanged: @escaping @Sendable (String) -> Void) {
        self.onChanged = onChanged
    }

    public func start() {
        stop()
        let home = FileManager.default.homeDirectoryForCurrentUser.path
        let watchedTargets: [(path: String, label: String, debounceSec: TimeInterval)] = [
            ("\(home)/Library/Application Support/Spaceman", "Spaceman", 0.35),
            ("\(home)/.hammerspoon", "Hammerspoon", 0.35),
            ("\(home)/Library/Application Support/hex", "Hex", 0.35),
            ("\(home)/.config/ghostty", "Ghostty", 0.35),
            ("\(home)/.gemini/antigravity-cli", "Antigravity CLI", 0.35),
            ("\(home)/Library/Application Support/Antigravity/User", "Antigravity", 0.45),
            ("\(home)/Library/Application Support/Code/User", "VS Code", 0.45),
            ("\(home)/Library/Application Support/Google/Chrome/Default", "Chrome Extensions", 1.2),
            ("\(home)/.tmux.conf", "tmux (.tmux.conf)", 0.35),
            ("\(home)/Library/Preferences", "macOS Preferences", 1.8)
        ]

        for entry in watchedTargets {
            watchPath(path: entry.path, label: entry.label, debounceSec: entry.debounceSec)
        }
    }

    public func stop() {
        debounceWork?.cancel()
        debounceWork = nil
        for src in sources {
            src.cancel()
        }
        sources.removeAll()
    }

    private func watchPath(path: String, label: String, debounceSec: TimeInterval) {
        let fd = open(path, O_EVTONLY)
        guard fd >= 0 else { return }

        let src = DispatchSource.makeFileSystemObjectSource(
            fileDescriptor: fd,
            eventMask: [.write, .rename, .delete, .attrib],
            queue: queue
        )
        src.setEventHandler { [weak self] in
            guard let self else { return }
            self.debounceWork?.cancel()
            let work = DispatchWorkItem { [weak self] in
                self?.onChanged(label)
            }
            self.debounceWork = work
            self.queue.asyncAfter(deadline: .now() + debounceSec, execute: work)
        }
        src.setCancelHandler {
            close(fd)
        }
        src.resume()
        sources.append(src)
    }

    deinit {
        stop()
    }
}
