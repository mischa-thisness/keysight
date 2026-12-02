import AppKit
import Foundation

@MainActor
public final class MenuBarManager: NSObject, NSMenuDelegate {
    private unowned let controller: KeySightController
    private var statusItem: NSStatusItem
    private var menu = NSMenu()

    public init(controller: KeySightController) {
        self.controller = controller
        self.statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        super.init()

        if let button = statusItem.button {
            button.image = Self.renderWindowsParityMenuBarIcon()
            updateTooltip()
        }

        menu.delegate = self
        statusItem.menu = menu
    }

    public func updateTooltip() {
        let kc = controller.keychronSnapshot != nil ? " · Q12 HE Live" : ""
        let conflicts = controller.auditEntries.filter(\.isConflict).count
        let confStr = conflicts > 0 ? " · \(conflicts) conflict\(conflicts == 1 ? "" : "s")" : ""
        statusItem.button?.toolTip = "KeySight · \(controller.curatedAndConfigShortcuts.count) shortcuts\(kc)\(confStr) (⌃⌥⌘/)"
    }

    /// Exact 1:1 geometric port of Windows `KeySightWin/UI/TrayIconRenderer.RenderTrayBitmap`:
    /// Solid rounded square (2..30, r=6.2 on 32x32 logical canvas) with precision geometric
    /// Apple Command (⌘) cloverleaf alpha-knockout (halfSpan=8.9, inner=35%, strokeWidth=1.70).
    /// Marked `isTemplate = true` so macOS tints crisp white on dark menu bars and charcoal on light.
    private static func renderWindowsParityMenuBarIcon() -> NSImage {
        let ptSize: CGFloat = 18.0
        let image = NSImage(size: NSSize(width: ptSize, height: ptSize), flipped: true) { bounds in
            guard let ctx = NSGraphicsContext.current?.cgContext else { return false }
            ctx.saveGState()
            ctx.setAllowsAntialiasing(true)
            ctx.setShouldAntialias(true)

            let scale = bounds.width / 32.0
            ctx.scaleBy(x: scale, y: scale)

            // 1. Solid rounded square filling 87.5% of 32x32 canvas (matches TrayIconRenderer.cs 2..30, r=6.2)
            let sqRect = CGRect(x: 2.0, y: 2.0, width: 28.0, height: 28.0)
            let sqPath = CGPath(roundedRect: sqRect, cornerWidth: 6.2, cornerHeight: 6.2, transform: nil)
            ctx.setFillColor(NSColor.black.cgColor)
            ctx.addPath(sqPath)
            ctx.fillPath()

            // 2. Exact Porter-Duff DestinationOut (.clear) knockout of the geometric ⌘ cloverleaf
            let cx: CGFloat = 16.0
            let cy: CGFloat = 16.0
            let halfSpan: CGFloat = 8.9
            let inner: CGFloat = halfSpan * 0.35      // 3.115
            let r: CGFloat = (halfSpan - inner) * 0.5 // 2.8925
            let strokeWidth: CGFloat = 1.70

            let clover = CGMutablePath()
            // 4 straight bars forming the inner square and tangent to each corner loop
            clover.move(to: CGPoint(x: cx - inner, y: cy - inner - r))
            clover.addLine(to: CGPoint(x: cx - inner, y: cy + inner + r))
            clover.move(to: CGPoint(x: cx + inner, y: cy - inner - r))
            clover.addLine(to: CGPoint(x: cx + inner, y: cy + inner + r))
            clover.move(to: CGPoint(x: cx - inner - r, y: cy - inner))
            clover.addLine(to: CGPoint(x: cx + inner + r, y: cy - inner))
            clover.move(to: CGPoint(x: cx - inner - r, y: cy + inner))
            clover.addLine(to: CGPoint(x: cx + inner + r, y: cy + inner))

            // 4 outer corner loops (270-degree arcs smoothly tangent to the straight bars; y-down flipped coords)
            // Top-Left center: (cx - inner - r, cy - inner - r), start 90° -> +270° = 360° (clockwise in y-down)
            clover.move(to: CGPoint(x: cx - inner - r, y: cy - inner))
            clover.addArc(
                center: CGPoint(x: cx - inner - r, y: cy - inner - r),
                radius: r,
                startAngle: .pi * 0.5,
                endAngle: .pi * 2.0,
                clockwise: false
            )
            // Top-Right center: (cx + inner + r, cy - inner - r), start 180° -> +270° = 450° (90°)
            clover.move(to: CGPoint(x: cx + inner, y: cy - inner - r))
            clover.addArc(
                center: CGPoint(x: cx + inner + r, y: cy - inner - r),
                radius: r,
                startAngle: .pi,
                endAngle: .pi * 2.5,
                clockwise: false
            )
            // Bottom-Right center: (cx + inner + r, cy + inner + r), start 270° -> +270° = 540° (180°)
            clover.move(to: CGPoint(x: cx + inner + r, y: cy + inner))
            clover.addArc(
                center: CGPoint(x: cx + inner + r, y: cy + inner + r),
                radius: r,
                startAngle: .pi * 1.5,
                endAngle: .pi * 3.0,
                clockwise: false
            )
            // Bottom-Left center: (cx - inner - r, cy + inner + r), start 0° -> +270°
            clover.move(to: CGPoint(x: cx - inner, y: cy + inner + r))
            clover.addArc(
                center: CGPoint(x: cx - inner - r, y: cy + inner + r),
                radius: r,
                startAngle: 0,
                endAngle: .pi * 1.5,
                clockwise: false
            )

            ctx.setBlendMode(.clear)
            ctx.setStrokeColor(NSColor.black.cgColor)
            ctx.setLineWidth(strokeWidth)
            ctx.setLineCap(.butt)
            ctx.setLineJoin(.round)
            ctx.addPath(clover)
            ctx.strokePath()

            ctx.restoreGState()
            return true
        }
        image.isTemplate = true
        image.accessibilityDescription = "KeySight"
        return image
    }

    public func menuNeedsUpdate(_ menu: NSMenu) {
        updateTooltip()
        menu.removeAllItems()

        let header = NSMenuItem(title: "KeySight · Active: \(controller.activeAppName)", action: nil, keyEquivalent: "")
        header.isEnabled = false
        menu.addItem(header)

        let statusText: String
        if controller.isAccessibilityTrusted {
            let s = controller.state.settings
            var activeEngines: [String] = ["Menus (\(controller.liveMenuShortcuts.count))"]
            if s.holdLeftCmdPeekEnabled || s.holdLeftOptPeekEnabled { activeEngines.append("Hold Peek") }
            if s.mouseToShortcutCoachEnabled { activeEngines.append("Mouse Coach") }
            statusText = "✓ " + activeEngines.joined(separator: " · ")
        } else {
            statusText = "⚠ Accessibility Off — Click below to enable Live Menus & Hold ⌘"
        }
        let statusRow = NSMenuItem(title: statusText, action: nil, keyEquivalent: "")
        statusRow.isEnabled = false
        menu.addItem(statusRow)

        if !controller.isAccessibilityTrusted {
            let grant = NSMenuItem(title: "Grant Accessibility Permission…", action: #selector(grantAccessibility), keyEquivalent: "")
            grant.target = self
            menu.addItem(grant)
        }

        menu.addItem(.separator())

        addItem("Show Shortcut Overlay HUD  (⌃⌥⌘/)", action: #selector(toggleHUD))
        let conflicts = controller.auditEntries.filter(\.isConflict).count
        let auditTitle = conflicts > 0
            ? "Shortcut Audit & Conflicts View  (\(conflicts) found)"
            : "Shortcut Audit & Conflicts View"
        addItem(auditTitle, action: #selector(openAudit))
        addItem("Open Live Keypress Trainer  (⌃⌥⌘L)", action: #selector(openTrainer))
        addItem("Guided App Tours…", action: #selector(openTours))
        addItem("Spatial X-Ray On-UI Badges  (⌃⌥⌘X)", action: #selector(toggleXRay))
        addToggle("Always-On Pinned Practice Strip  (⌃⌥⌘H)", isOn: controller.isPinnedStripVisible, action: #selector(toggleStrip))
        let kcLabel = controller.keychronSnapshot != nil
            ? "Keychron Q12 HE Firmware Studio  (⌃⌥⌘G)  ● Live"
            : "Keychron Q12 HE Firmware Studio  (⌃⌥⌘G)"
        addItem(kcLabel, action: #selector(openKeychronStudio))

        menu.addItem(.separator())

        addToggle("Hold Left ⌘ Instant Peek", isOn: controller.state.settings.holdLeftCmdPeekEnabled, action: #selector(toggleHoldCmd))
        addToggle("Hold Left ⌥ Spaceman Peek", isOn: controller.state.settings.holdLeftOptPeekEnabled, action: #selector(toggleHoldOpt))
        addToggle("Mouse-to-Shortcut Coach", isOn: controller.state.settings.mouseToShortcutCoachEnabled, action: #selector(toggleMouseCoach))
        addToggle("Live Keystroke Echo Pill", isOn: controller.state.settings.keystrokeEchoEnabled, action: #selector(toggleEcho))
        addToggle("Modifier-Hold Chord Ribbon", isOn: controller.state.settings.liveModifierRibbonEnabled, action: #selector(toggleRibbon))

        menu.addItem(.separator())

        addItem("Rescan Live Menus & Local Configs", action: #selector(rescan))
        addItem("Settings…", action: #selector(openSettings))

        menu.addItem(.separator())

        addItem("Quit KeySight", action: #selector(quitApp))
    }

    private func addItem(_ title: String, action: Selector) {
        let item = NSMenuItem(title: title, action: action, keyEquivalent: "")
        item.target = self
        menu.addItem(item)
    }

    private func addToggle(_ title: String, isOn: Bool, action: Selector) {
        let item = NSMenuItem(title: title, action: action, keyEquivalent: "")
        item.target = self
        item.state = isOn ? .on : .off
        menu.addItem(item)
    }

    @objc private func toggleHUD() { controller.toggleHUD() }
    @objc private func openAudit() {
        controller.reloadLiveConfig()
        controller.toggleHUD(forceOpen: true, scope: .auditConflicts)
    }
    @objc private func openTrainer() { controller.openTrainer(tab: .liveArena) }
    @objc private func openTours() { controller.openTrainer(tab: .guidedTours) }
    @objc private func toggleXRay() { controller.toggleXRay() }
    @objc private func toggleStrip() { controller.togglePinnedStrip() }
    @objc private func openKeychronStudio() { controller.openKeychronStudio() }
    @objc private func grantAccessibility() { controller.requestAccessibilityPermission() }
    @objc private func rescan() {
        controller.reloadLiveConfig(reason: "manual rescan")
        controller.refreshRunningApps()
        controller.refreshKeychronFirmware()
        controller.refreshLiveMenusForActiveApp(force: true)
        updateTooltip()
    }
    @objc private func openSettings() { controller.openSettings() }
    @objc private func quitApp() { NSApp.terminate(nil) }

    @objc private func toggleHoldCmd() {
        controller.updateSettings { $0.holdLeftCmdPeekEnabled.toggle() }
    }
    @objc private func toggleHoldOpt() {
        controller.updateSettings { $0.holdLeftOptPeekEnabled.toggle() }
    }
    @objc private func toggleMouseCoach() {
        controller.updateSettings { $0.mouseToShortcutCoachEnabled.toggle() }
    }
    @objc private func toggleEcho() {
        controller.updateSettings { $0.keystrokeEchoEnabled.toggle() }
    }
    @objc private func toggleRibbon() {
        controller.updateSettings { $0.liveModifierRibbonEnabled.toggle() }
    }
}
