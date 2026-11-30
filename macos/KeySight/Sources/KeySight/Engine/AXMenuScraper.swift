import AppKit
import ApplicationServices
import Foundation

/// Ultra-fast live macOS Accessibility `AXMenuBar` scraper + 1-click Menu Action executor.
/// Works on ANY running macOS app, even apps with zero curated entries, and synthesizes clear
/// plain-English "What it does" descriptions for every menu shortcut.
public final class AXMenuScraper: @unchecked Sendable {
    private let lock = NSLock()
    private var cache: [String: (timestamp: Date, items: [ShortcutItem])] = [:]
    private let cacheTTL: TimeInterval = 45

    public init() {}

    public func invalidateCache(forBundleID bundleID: String? = nil) {
        lock.lock()
        defer { lock.unlock() }
        if let bid = bundleID {
            let prefix = "\(bid)#"
            cache = cache.filter { !$0.key.hasPrefix(prefix) && $0.key != bid }
        } else {
            cache.removeAll()
        }
    }

    public func scrapeMenus(pid: pid_t, bundleID: String, appName: String, forceRefresh: Bool = false) -> [ShortcutItem] {
        guard AXIsProcessTrusted() else { return [] }

        let cacheKey = "\(bundleID)#\(pid)"
        if !forceRefresh {
            lock.lock()
            let cached = cache[cacheKey]
            lock.unlock()
            if let entry = cached, Date().timeIntervalSince(entry.timestamp) < cacheTTL {
                return entry.items
            }
        }

        let appEl = AXUIElementCreateApplication(pid)
        var menuBarRef: CFTypeRef?
        let err = AXUIElementCopyAttributeValue(appEl, kAXMenuBarAttribute as CFString, &menuBarRef)
        guard err == .success, let menuBarObj = menuBarRef,
              CFGetTypeID(menuBarObj) == AXUIElementGetTypeID() else { return [] }
        let menuBar = menuBarObj as! AXUIElement

        var results: [ShortcutItem] = []
        var seenKeySignatures: Set<String> = []
        let start = CFAbsoluteTimeGetCurrent()

        func walk(_ element: AXUIElement, path: [String], depth: Int) {
            if depth > 5 { return }
            if CFAbsoluteTimeGetCurrent() - start > 0.35 { return } // Never stall slow Electron menus

            var childrenRef: CFTypeRef?
            guard AXUIElementCopyAttributeValue(element, kAXChildrenAttribute as CFString, &childrenRef) == .success,
                  let children = childrenRef as? [AXUIElement] else { return }

            for child in children {
                var roleRef: CFTypeRef?
                AXUIElementCopyAttributeValue(child, kAXRoleAttribute as CFString, &roleRef)
                let role = (roleRef as? String) ?? ""

                var titleRef: CFTypeRef?
                AXUIElementCopyAttributeValue(child, kAXTitleAttribute as CFString, &titleRef)
                let title = ((titleRef as? String) ?? "").trimmingCharacters(in: .whitespacesAndNewlines)

                // Skip Apple menu & Services noise (Apple menu power/lock items live cleanly in macOS System layer)
                if depth == 0 && (title == "Apple" || title == "") {
                    continue
                }
                if title == "Services" || title == "Recent Items" || title == "Open Recent" {
                    continue
                }

                // Skip disabled/dynamic giant filename items (e.g. Finder "New Folder with <120-char filename>")
                let cleanTitle = sanitizeMenuTitle(title)

                if role == "AXMenuItem" && !cleanTitle.isEmpty {
                    var cmdCharRef: CFTypeRef?
                    var cmdModsRef: CFTypeRef?
                    var cmdGlyphRef: CFTypeRef?
                    AXUIElementCopyAttributeValue(child, "AXMenuItemCmdChar" as CFString, &cmdCharRef)
                    AXUIElementCopyAttributeValue(child, "AXMenuItemCmdModifiers" as CFString, &cmdModsRef)
                    AXUIElementCopyAttributeValue(child, "AXMenuItemCmdGlyph" as CFString, &cmdGlyphRef)

                    let cmdChar = (cmdCharRef as? String) ?? ""
                    let cmdGlyph = (cmdGlyphRef as? Int) ?? 0
                    let cmdModsInt = (cmdModsRef as? Int) ?? 0

                    if let tokens = buildTokens(cmdChar: cmdChar, cmdGlyph: cmdGlyph, cmdMods: cmdModsInt) {
                        let topMenu = path.first ?? "Menu"
                        let fullPath = path + [title]
                        let sig = "\(topMenu)|\(cleanTitle.lowercased())|\(tokens.joined())"
                        if !seenKeySignatures.contains(sig) {
                            seenKeySignatures.insert(sig)
                            let stableID = "ax.\(bundleID).\(fullPath.joined(separator: ".").lowercased().filter { $0.isLetter || $0.isNumber || $0 == "." })"
                            results.append(ShortcutItem(
                                id: stableID,
                                appID: bundleID,
                                appName: appName,
                                category: "\(topMenu) Menu",
                                title: cleanTitle,
                                description: synthesizeDescription(title: cleanTitle, menuPath: path, appName: appName),
                                tokens: tokens,
                                source: .liveMenu,
                                essential: isEssentialMenuTitle(cleanTitle),
                                isGlobal: false,
                                menuPath: fullPath,
                                keywords: [topMenu.lowercased(), cleanTitle.lowercased(), appName.lowercased(), "menu"]
                            ))
                        }
                    }
                }

                let nextPath: [String]
                if role == "AXMenu" || title.isEmpty {
                    nextPath = path
                } else {
                    nextPath = path + [title]
                }
                walk(child, path: nextPath, depth: depth + 1)
            }
        }

        walk(menuBar, path: [], depth: 0)

        let now = Date()
        lock.lock()
        cache[cacheKey] = (now, results)
        if cache.count > 24 {
            cache = cache.filter { now.timeIntervalSince($0.value.timestamp) < 300 }
        }
        lock.unlock()
        return results
    }

    /// Execute a live menu bar item in the target app via AXPress (zero cursor hijacking!).
    @discardableResult
    public func executeMenuItem(pid: pid_t, menuPath: [String]) -> Bool {
        guard AXIsProcessTrusted(), !menuPath.isEmpty else { return false }
        let appEl = AXUIElementCreateApplication(pid)
        var menuBarRef: CFTypeRef?
        guard AXUIElementCopyAttributeValue(appEl, kAXMenuBarAttribute as CFString, &menuBarRef) == .success,
              let menuBarObj = menuBarRef,
              CFGetTypeID(menuBarObj) == AXUIElementGetTypeID() else { return false }

        var current: AXUIElement = menuBarObj as! AXUIElement
        for (idx, stepTitle) in menuPath.enumerated() {
            guard let matched = findChild(of: current, matchingTitle: stepTitle) else {
                return false
            }
            if idx == menuPath.count - 1 {
                let err = AXUIElementPerformAction(matched, kAXPressAction as CFString)
                return err == .success
            } else {
                // Step into the submenu AXMenu child
                var childrenRef: CFTypeRef?
                if AXUIElementCopyAttributeValue(matched, kAXChildrenAttribute as CFString, &childrenRef) == .success,
                   let children = childrenRef as? [AXUIElement],
                   let submenu = children.first {
                    current = submenu
                } else {
                    current = matched
                }
            }
        }
        return false
    }

    private func findChild(of element: AXUIElement, matchingTitle target: String) -> AXUIElement? {
        var childrenRef: CFTypeRef?
        guard AXUIElementCopyAttributeValue(element, kAXChildrenAttribute as CFString, &childrenRef) == .success,
              let children = childrenRef as? [AXUIElement] else { return nil }
        for child in children {
            var titleRef: CFTypeRef?
            AXUIElementCopyAttributeValue(child, kAXTitleAttribute as CFString, &titleRef)
            if let t = titleRef as? String, t == target {
                return child
            }
        }
        return nil
    }

    private func buildTokens(cmdChar: String, cmdGlyph: Int, cmdMods: Int) -> [String]? {
        let keyLabel: String
        if cmdGlyph != 0, let mapped = KeyCodeMap.axGlyphToLabel[cmdGlyph] {
            keyLabel = mapped
        } else if !cmdChar.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            keyLabel = KeyCodeMap.normalizeKeyLabel(cmdChar)
        } else {
            return nil
        }

        let mods = KeyModifiers(axMenuModifiers: cmdMods)
        return mods.symbols + [keyLabel]
    }

    private func sanitizeMenuTitle(_ title: String) -> String {
        // Shorten Finder's dynamic selection titles like `New Folder with "HugeFilename.mp4"`
        if title.hasPrefix("New Folder with") && title.count > 36 {
            return "New Folder with Selection"
        }
        if title.hasPrefix("Duplicate ") && title.count > 36 {
            return "Duplicate Selection"
        }
        if title.hasPrefix("Quick Look ") && title.count > 36 {
            return "Quick Look Selection"
        }
        if title.count > 58 {
            return String(title.prefix(55)) + "…"
        }
        return title
    }

    private func isEssentialMenuTitle(_ title: String) -> Bool {
        let low = title.lowercased()
        let hits = [
            "new tab", "new window", "new chat", "find", "settings", "preferences",
            "close", "reopen", "sidebar", "split", "fullscreen", "full screen",
            "reload", "developer tools", "inspector", "search", "save", "export"
        ]
        return hits.contains { low.contains($0) }
    }

    /// Synthesizes a helpful plain-English description for ANY scraped macOS menu item so no row is ever blank.
    private func synthesizeDescription(title: String, menuPath: [String], appName: String) -> String {
        let low = title.lowercased().replacingOccurrences(of: "…", with: "")
        let breadcrumb = menuPath.isEmpty ? appName : "\(menuPath.joined(separator: " → ")) in \(appName)"

        let dictionary: [(String, String)] = [
            ("new tab", "Opens a new tab inside \(appName)."),
            ("new window", "Opens a new window of \(appName)."),
            ("new incognito", "Opens a private window that does not save history or cookies."),
            ("new private", "Opens a private window that does not save history or cookies."),
            ("reopen closed", "Restores the most recently closed tab or window."),
            ("close tab", "Closes only the currently active tab."),
            ("close window", "Closes the active window."),
            ("close all", "Closes all open windows of \(appName)."),
            ("save as", "Saves a copy of the current document under a new name or location."),
            ("save", "Saves changes to the active document."),
            ("print", "Opens the macOS print / Save as PDF dialog."),
            ("undo", "Reverses your most recent edit or action."),
            ("redo", "Re-applies the last undone edit."),
            ("cut", "Removes the selection and places it on the clipboard."),
            ("copy", "Copies the current selection to the clipboard."),
            ("paste and match style", "Pastes clipboard contents as plain text matching surrounding formatting."),
            ("paste", "Inserts clipboard contents at the current cursor position."),
            ("select all", "Selects every item or character in the focused view."),
            ("find next", "Jumps forward to the next search match."),
            ("find previous", "Jumps backward to the previous search match."),
            ("find", "Opens the in-view Find bar to search text in \(appName)."),
            ("zoom in", "Enlarges the content view or typography scale."),
            ("zoom out", "Shrinks the content view or typography scale."),
            ("actual size", "Resets zoom level cleanly back to 100%."),
            ("enter full screen", "Expands \(appName) into full-screen mode."),
            ("minimize", "Sends the active window down to the macOS Dock."),
            ("hide others", "Hides every other running app so only \(appName) remains visible."),
            ("hide ", "Hides all \(appName) windows without quitting."),
            ("quit", "Exits \(appName) completely."),
            ("settings", "Opens \(appName) settings and preferences."),
            ("preferences", "Opens \(appName) preferences."),
            ("reload", "Refreshes the active page or view."),
            ("sidebar", "Shows or hides the sidebar panel in \(appName)."),
            ("bookmarks", "Controls bookmarks visibility or opens Bookmarks Manager."),
            ("history", "Opens browsing or navigation history in \(appName)."),
            ("downloads", "Opens the Downloads panel."),
            ("developer tools", "Toggles built-in Developer Tools / Web Inspector."),
            ("inspect", "Opens the interactive UI / DOM Element Inspector."),
            ("split", "Creates or toggles a split view pane in \(appName)."),
            ("duplicate", "Creates a duplicate copy of the selected item."),
            ("move to trash", "Moves the selected item safely to Trash."),
            ("empty trash", "Permanently empties the macOS Trash."),
            ("quick look", "Previews the selected item immediately without launching another app."),
            ("get info", "Shows detailed file metadata, size, and permissions."),
            ("connect to server", "Connects to a remote SMB, AFP, or file server.")
        ]

        for (needle, desc) in dictionary {
            if low.contains(needle) {
                return "\(desc) (\(breadcrumb))"
            }
        }
        return "Triggers “\(title)” directly via \(breadcrumb)."
    }
}
