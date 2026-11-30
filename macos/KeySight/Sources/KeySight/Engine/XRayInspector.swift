import AppKit
import ApplicationServices
import Foundation

/// Spatial On-UI "X-Ray" Inspector:
/// Scans visible toolbar buttons, tabs, window controls, and interactive elements of the frontmost app window,
/// matches them to shortcuts, and produces screen-anchored `XRayBadge` overlays!
public final class XRayInspector: Sendable {
    public init() {}

    public func inspectFrontmostWindow(pid: pid_t, shortcuts: [ShortcutItem], primaryHeight: CGFloat) -> (badges: [XRayBadge], windowFrame: CGRect?) {
        guard AXIsProcessTrusted() else { return ([], nil) }

        let appEl = AXUIElementCreateApplication(pid)
        var winRef: CFTypeRef?
        if AXUIElementCopyAttributeValue(appEl, kAXFocusedWindowAttribute as CFString, &winRef) != .success {
            AXUIElementCopyAttributeValue(appEl, kAXMainWindowAttribute as CFString, &winRef)
        }
        guard let winObj = winRef, CFGetTypeID(winObj) == AXUIElementGetTypeID() else { return ([], nil) }
        let window = winObj as! AXUIElement

        let windowCocoaFrame: CGRect? = frameOf(window).map { axWin in
            CGRect(
                x: axWin.origin.x,
                y: primaryHeight - (axWin.origin.y + axWin.height),
                width: axWin.width,
                height: axWin.height
            )
        }

        // Index shortcuts for fast fuzzy matching against button titles/descriptions/subroles
        let indexed: [(ShortcutItem, [String])] = shortcuts.map { sc in
            var terms = [sc.title.lowercased()]
            terms.append(contentsOf: sc.keywords.map { $0.lowercased() })
            if let lastMenu = sc.menuPath?.last {
                terms.append(lastMenu.lowercased().replacingOccurrences(of: "…", with: ""))
            }
            return (sc, terms)
        }

        var badges: [XRayBadge] = []
        var usedShortcutIDs: Set<String> = []
        var usedRects: [CGRect] = []
        var visited = 0
        let maxVisited = 480
        let deadline = CFAbsoluteTimeGetCurrent() + 0.14

        let interestingRoles: Set<String> = [
            "AXButton", "AXMenuButton", "AXPopUpButton", "AXCheckBox", "AXRadioButton",
            "AXTabButton", "AXTextField", "AXSearchField", "AXComboBox"
        ]

        func walk(_ el: AXUIElement, depth: Int) {
            if depth > 7 || visited >= maxVisited || CFAbsoluteTimeGetCurrent() > deadline { return }
            visited += 1

            var roleRef: CFTypeRef?
            AXUIElementCopyAttributeValue(el, kAXRoleAttribute as CFString, &roleRef)
            let role = (roleRef as? String) ?? ""

            if interestingRoles.contains(role) {
                if let axRect = frameOf(el), axRect.width >= 10, axRect.height >= 10, axRect.width < 600 {
                    let cocoaRect = CGRect(
                        x: axRect.origin.x,
                        y: primaryHeight - (axRect.origin.y + axRect.height),
                        width: axRect.width,
                        height: axRect.height
                    )

                    if let match = matchControl(el, role: role, indexed: indexed, usedIDs: usedShortcutIDs) {
                        // Avoid overlapping badges
                        let tooClose = usedRects.contains { existing in
                            abs(existing.midX - cocoaRect.midX) < 52 && abs(existing.midY - cocoaRect.midY) < 24
                        }
                        if !tooClose {
                            usedShortcutIDs.insert(match.shortcut.id)
                            usedRects.append(cocoaRect)
                            badges.append(XRayBadge(
                                id: "xray.\(match.shortcut.id)",
                                shortcut: match.shortcut,
                                screenRect: cocoaRect,
                                controlTitle: match.controlTitle
                            ))
                        }
                    }
                }
            }

            // Skip diving deeply into huge web content / table scroll areas unless depth is shallow
            if (role == "AXWebArea" || role == "AXTable" || role == "AXOutline") && depth >= 4 {
                return
            }

            var childrenRef: CFTypeRef?
            guard AXUIElementCopyAttributeValue(el, kAXChildrenAttribute as CFString, &childrenRef) == .success,
                  let children = childrenRef as? [AXUIElement] else { return }
            for child in children.prefix(40) {
                walk(child, depth: depth + 1)
            }
        }

        walk(window, depth: 0)
        return (badges, windowCocoaFrame)
    }

    private func matchControl(
        _ el: AXUIElement,
        role: String,
        indexed: [(ShortcutItem, [String])],
        usedIDs: Set<String>
    ) -> (shortcut: ShortcutItem, controlTitle: String)? {
        let subrole = attrString(el, kAXSubroleAttribute)
        let title = attrString(el, kAXTitleAttribute)
        let desc = attrString(el, kAXDescriptionAttribute)
        let help = attrString(el, kAXHelpAttribute)

        // Direct macOS traffic-light subrole matching
        if subrole == "AXCloseButton" {
            if let sc = indexed.first(where: { !usedIDs.contains($0.0.id) && ($0.0.tokens == ["⌘", "W"] || $0.0.id == "mac.close_window") })?.0 {
                return (sc, "Close Window")
            }
        } else if subrole == "AXMinimizeButton" {
            if let sc = indexed.first(where: { !usedIDs.contains($0.0.id) && ($0.0.tokens == ["⌘", "M"] || $0.0.id == "mac.minimize") })?.0 {
                return (sc, "Minimize")
            }
        } else if subrole == "AXFullScreenButton" {
            if let sc = indexed.first(where: { !usedIDs.contains($0.0.id) && ($0.0.tokens.contains("F") && $0.0.title.lowercased().contains("full")) })?.0 {
                return (sc, "Full Screen")
            }
        }

        let label = [title, desc, help].first(where: { !$0.isEmpty }) ?? ""

        // Extract inline parenthetical shortcut hints from AXHelp/AXDescription (e.g. "Reload (⌘R)" or "Toggle Sidebar (⌘B)")
        for candidateText in [help, desc, title] where candidateText.contains("(") && candidateText.contains(")") {
            if let parenTokens = extractParentheticalMacShortcut(from: candidateText) {
                let keySig = parenTokens.joined(separator: " ")
                if let matched = indexed.first(where: { !usedIDs.contains($0.0.id) && $0.0.keyString == keySig })?.0 {
                    return (matched, label.isEmpty ? matched.title : label)
                }
            }
        }

        guard label.count >= 2 else {
            if role == "AXSearchField" {
                if let sc = indexed.first(where: { !usedIDs.contains($0.0.id) && ($0.0.tokens == ["⌘", "F"] || $0.0.tokens == ["⌘", "L"] || $0.0.tokens == ["⌘", "K"]) })?.0 {
                    return (sc, "Search")
                }
            }
            return nil
        }

        let low = label.lowercased()
        let synonymPairs: [(String, [String])] = [
            ("back", ["back"]),
            ("forward", ["forward"]),
            ("reload", ["reload", "refresh"]),
            ("refresh", ["reload", "refresh"]),
            ("new tab", ["new tab"]),
            ("new chat", ["new chat", "new conversation"]),
            ("new conversation", ["new conversation", "new chat"]),
            ("sidebar", ["sidebar"]),
            ("side panel", ["side panel"]),
            ("search", ["search", "find", "omnibox", "address"]),
            ("address", ["address bar", "omnibox", "url"]),
            ("settings", ["settings", "preferences"]),
            ("compose", ["compose"]),
            ("archive", ["archive"]),
            ("split", ["split"]),
            ("terminal", ["terminal"]),
            ("bookmark", ["bookmark"]),
            ("play", ["play"]),
            ("pause", ["pause"]),
            ("mute", ["mute"])
        ]

        var bestScore = 0
        var bestItem: ShortcutItem?

        for (sc, terms) in indexed {
            if usedIDs.contains(sc.id) { continue }
            var score = 0
            for t in terms where t.count >= 3 {
                if low == t { score = max(score, 100) }
                else if low.contains(t) && t.count >= 4 { score = max(score, 70) }
                else if t.contains(low) && low.count >= 4 { score = max(score, 65) }
            }
            for (needle, synList) in synonymPairs where low.contains(needle) {
                for syn in synList where sc.title.lowercased().contains(syn) {
                    score = max(score, 58)
                }
            }
            if score > bestScore {
                bestScore = score
                bestItem = sc
            }
        }

        if bestScore >= 58, let winner = bestItem {
            return (winner, label)
        }
        return nil
    }

    private func extractParentheticalMacShortcut(from text: String) -> [String]? {
        guard let open = text.lastIndex(of: "("),
              let close = text.lastIndex(of: ")"),
              open < close else { return nil }
        let inside = String(text[text.index(after: open)..<close]).trimmingCharacters(in: .whitespaces)
        guard inside.contains("⌘") || inside.contains("⌃") || inside.contains("⌥") else { return nil }
        var tokens: [String] = []
        var rem = ""
        for ch in inside {
            if ch == "⌃" || ch == "⌥" || ch == "⇧" || ch == "⌘" {
                tokens.append(String(ch))
            } else if !ch.isWhitespace && ch != "+" {
                rem.append(ch)
            }
        }
        if !rem.isEmpty {
            tokens.append(KeyCodeMap.normalizeKeyLabel(rem))
        }
        return tokens.count >= 2 ? tokens : nil
    }

    private func attrString(_ el: AXUIElement, _ attr: String) -> String {
        var ref: CFTypeRef?
        guard AXUIElementCopyAttributeValue(el, attr as CFString, &ref) == .success,
              let s = ref as? String else { return "" }
        return s.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    private func frameOf(_ el: AXUIElement) -> CGRect? {
        var posRef: CFTypeRef?
        var sizeRef: CFTypeRef?
        guard AXUIElementCopyAttributeValue(el, kAXPositionAttribute as CFString, &posRef) == .success,
              AXUIElementCopyAttributeValue(el, kAXSizeAttribute as CFString, &sizeRef) == .success,
              let posVal = posRef, let sizeVal = sizeRef,
              CFGetTypeID(posVal) == AXValueGetTypeID(),
              CFGetTypeID(sizeVal) == AXValueGetTypeID() else { return nil }
        var pt = CGPoint.zero
        var sz = CGSize.zero
        guard AXValueGetValue(posVal as! AXValue, .cgPoint, &pt),
              AXValueGetValue(sizeVal as! AXValue, .cgSize, &sz) else { return nil }
        return CGRect(origin: pt, size: sz)
    }
}
