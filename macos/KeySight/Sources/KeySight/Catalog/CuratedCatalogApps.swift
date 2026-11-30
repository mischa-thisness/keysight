import Foundation

public enum CuratedCatalogApps {
    public static let profiles: [AppProfile] = [
        AppProfile(
            id: "com.google.Chrome",
            displayName: "Google Chrome 158",
            shortName: "Chrome",
            sfSymbol: "globe",
            bundleIDs: [
                "com.google.Chrome",
                "com.google.Chrome.app.fmgjjmmmlfnkbppncabfkddbjimcfncm",
                "com.google.Chrome.app.lodlkdfmihgonocnmddehnfgiljnadcf",
                "com.google.Chrome.app.gmnjgfglkfehpaoeommhkckmmpccipbj"
            ],
            accentHex: "#5CA8FF",
            summary: "Chrome 158 tabs, native Split View, Vertical Tabs, DevTools, OLED Zero-Bar fullscreen, and omnibox mastery."
        ),
        AppProfile(
            id: "com.apple.Safari",
            displayName: "Safari",
            shortName: "Safari",
            sfSymbol: "safari.fill",
            bundleIDs: ["com.apple.Safari"],
            accentHex: "#38B6FF",
            summary: "Safari tab overview, Reader mode, Sidebar, Private Windows, and Web Inspector."
        ),
        AppProfile(
            id: "com.apple.finder",
            displayName: "Finder",
            shortName: "Finder",
            sfSymbol: "folder.fill",
            bundleIDs: ["com.apple.finder"],
            accentHex: "#52B4FF",
            summary: "Finder navigation, hidden files, Quick Look, copy path, move here, view modes, and instant folder jumps."
        ),
        AppProfile(
            id: "com.mitchellh.ghostty",
            displayName: "Ghostty Terminal",
            shortName: "Ghostty",
            sfSymbol: "apple.terminal.fill",
            bundleIDs: ["com.mitchellh.ghostty"],
            accentHex: "#7AA2F7",
            summary: "Ghostty tabs, splits, zoom, and your custom ~/.config/ghostty/config split navigation & resizing."
        ),
        AppProfile(
            id: "layer.tmux",
            displayName: "tmux (Prefix ⌃Space)",
            shortName: "tmux",
            sfSymbol: "rectangle.split.2x2",
            isGlobalLayer: false,
            bundleIDs: ["layer.tmux"],
            accentHex: "#50D890",
            summary: "Your custom ~/.tmux.conf bindings: ⌃Space prefix, | / - splits, AI CLI switcher popup (P), and vi copy mode."
        ),
        AppProfile(
            id: "dev.warp.Warp-Stable",
            displayName: "Warp Terminal",
            shortName: "Warp",
            sfSymbol: "chevron.right.square.fill",
            bundleIDs: ["dev.warp.Warp-Stable"],
            accentHex: "#38E0C4",
            summary: "Warp blocks, splits, command palette, workflows, and AI Agent mode."
        ),
        AppProfile(
            id: "com.apple.Terminal",
            displayName: "macOS Terminal",
            shortName: "Terminal",
            sfSymbol: "terminal",
            bundleIDs: ["com.apple.Terminal"],
            accentHex: "#9EA7B3",
            summary: "Native macOS Terminal.app tabs, split panes, clear scrollback, and readline controls."
        ),
        AppProfile(
            id: "com.automattic.beeper.desktop",
            displayName: "Beeper Desktop",
            shortName: "Beeper",
            sfSymbol: "message.fill",
            bundleIDs: ["com.automattic.beeper.desktop"],
            accentHex: "#6698FF",
            summary: "Beeper unified inbox: Quick Connect (⌘K), archive, jump unread, sidebar, and rapid keyboard triage."
        ),
        AppProfile(
            id: "com.fastmail.mac.Fastmail",
            displayName: "Fastmail",
            shortName: "Fastmail",
            sfSymbol: "envelope.fill",
            bundleIDs: ["com.fastmail.mac.Fastmail"],
            accentHex: "#5E8BFF",
            summary: "Fastmail single-key keyboard triage (j/k, e, b, m, s, r/a/f, c, ⌘Enter) and Shift+G view jumps."
        ),
        AppProfile(
            id: "com.1password.1password",
            displayName: "1Password 8",
            shortName: "1Password",
            sfSymbol: "key.fill",
            bundleIDs: ["com.1password.1password"],
            accentHex: "#479BFF",
            summary: "1Password Quick Access, Universal Autofill (⌘\\), rapid credential copying, and instant vault lock."
        ),
        AppProfile(
            id: "com.colliderli.iina",
            displayName: "IINA Media Player",
            shortName: "IINA",
            sfSymbol: "play.rectangle.fill",
            bundleIDs: ["com.colliderli.iina"],
            accentHex: "#9D7BFF",
            summary: "IINA playback speed, frame stepping, fine/coarse seeking, Picture-in-Picture, audio, and subtitles."
        ),
        AppProfile(
            id: "local.yazi-launcher",
            displayName: "Yazi File Manager",
            shortName: "Yazi",
            sfSymbol: "doc.text.magnifyingglass",
            bundleIDs: ["local.yazi-launcher", "yazi"],
            accentHex: "#FFD166",
            summary: "Yazi modal Vim file manager: h/j/k/l navigation, Space select, yank/cut/paste, fd search, and tabs."
        ),
        AppProfile(
            id: "org.m0k.transmission",
            displayName: "Transmission",
            shortName: "Transmission",
            sfSymbol: "arrow.down.circle.fill",
            bundleIDs: ["org.m0k.transmission"],
            accentHex: "#FF6B6B",
            summary: "Transmission torrent open, pause/resume, inspector, and queue controls."
        ),
        AppProfile(
            id: "com.google.Chrome.app.cinhimbnkkaeohfgghhklpknlkffjgod",
            displayName: "YouTube Music / YouTube",
            shortName: "YouTube",
            sfSymbol: "play.circle.fill",
            bundleIDs: [
                "com.google.Chrome.app.cinhimbnkkaeohfgghhklpknlkffjgod",
                "com.google.Chrome.app.agimnkijcaahngcdmfeangaknmldooml"
            ],
            accentHex: "#FF4D4D",
            summary: "YouTube Music (Spaceman WS 7) & YouTube player hotkeys: play/pause, seek, mute, next/prev track, and speed."
        ),
        AppProfile(
            id: "com.apple.Preview",
            displayName: "Preview",
            shortName: "Preview",
            sfSymbol: "doc.richtext.fill",
            bundleIDs: ["com.apple.Preview"],
            accentHex: "#66C2FF",
            summary: "PDF & image markup, rotation, thumbnails, zoom, and instant selection cropping."
        ),
        AppProfile(
            id: "com.apple.Notes",
            displayName: "Apple Notes",
            shortName: "Notes",
            sfSymbol: "note.text",
            bundleIDs: ["com.apple.Notes"],
            accentHex: "#FFD166",
            summary: "Quick notes, checklists, headings, search across all notes, and linking."
        ),
        AppProfile(
            id: "com.microsoft.VSCode",
            displayName: "VS Code",
            shortName: "VS Code",
            sfSymbol: "chevron.left.forwardslash.chevron.right",
            bundleIDs: ["com.microsoft.VSCode", "com.microsoft.VSCodeInsiders"],
            accentHex: "#4CC2FF",
            summary: "Command Palette, multi-cursor, Go to Symbol, LSP rename, quick fix & integrated terminal."
        ),
        AppProfile(
            id: "org.blenderfoundation.blender",
            displayName: "Blender",
            shortName: "Blender",
            sfSymbol: "cube.fill",
            bundleIDs: ["org.blenderfoundation.blender"],
            accentHex: "#FF9248",
            summary: "3D viewport transform (G/R/S), Edit/Object mode, shading pie menu, add mesh & render."
        ),
        AppProfile(
            id: "org.gimp.gimp",
            displayName: "GIMP",
            shortName: "GIMP",
            sfSymbol: "paintbrush.pointed.fill",
            bundleIDs: ["org.gimp.gimp", "org.gimp.gimp-2.10", "org.gimp.gimp-3.0"],
            accentHex: "#E68AFF",
            summary: "Layers, export, selection clear & smooth brush size controls."
        ),
        AppProfile(
            id: "com.moonlight-stream.Moonlight",
            displayName: "Moonlight / Steam",
            shortName: "Gaming",
            sfSymbol: "gamecontroller.fill",
            bundleIDs: ["com.moonlight-stream.Moonlight", "com.valvesoftware.steam"],
            accentHex: "#5EE6A0",
            summary: "Moonlight / Apollo remote stream HUD, mouse capture, fullscreen toggle & Steam Overlay."
        )
    ]

    public static let shortcuts: [ShortcutItem] = [
        // ═══════════════════════════════════════════════════════════════════
        // GOOGLE CHROME 158
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "chr.new_tab",
            appID: "com.google.Chrome",
            appName: "Google Chrome",
            category: "Tabs & Split View",
            title: "New Tab",
            description: "Opens a new browser tab and places the cursor in the omnibox.",
            tokens: ["⌘", "T"],
            source: .curated,
            essential: true,
            keywords: ["new tab", "chrome"]
        ),
        ShortcutItem(
            id: "chr.close_tab",
            appID: "com.google.Chrome",
            appName: "Google Chrome",
            category: "Tabs & Split View",
            title: "Close Current Tab",
            description: "Closes the currently focused browser tab (⌘⇧W closes the entire window).",
            tokens: ["⌘", "W"],
            source: .curated,
            essential: true,
            keywords: ["close", "tab", "chrome"]
        ),
        ShortcutItem(
            id: "chr.reopen_tab",
            appID: "com.google.Chrome",
            appName: "Google Chrome",
            category: "Tabs & Split View",
            title: "Reopen Last Closed Tab",
            description: "Restores recently closed tabs or windows in reverse order.",
            tokens: ["⌘", "⇧", "T"],
            source: .curated,
            essential: true,
            keywords: ["reopen", "undo close", "tab"]
        ),
        ShortcutItem(
            id: "chr.search_tabs",
            appID: "com.google.Chrome",
            appName: "Google Chrome",
            category: "Tabs & Split View",
            title: "Search Open & Recent Tabs",
            description: "Fuzzy-searches across every open tab and recently closed tab in all Chrome windows.",
            tokens: ["⌘", "⇧", "A"],
            source: .curated,
            essential: true,
            keywords: ["search tabs", "switch tab", "find tab"]
        ),
        ShortcutItem(
            id: "chr.split_view",
            appID: "com.google.Chrome",
            appName: "Google Chrome",
            category: "Tabs & Split View",
            title: "Add Tab to Split View",
            description: "Chrome 158 native side-by-side Split View (custom NSUserKeyEquivalent; ⌃⌥⌘S via Hammerspoon also toggles).",
            tokens: ["⌥", "⌘", "S"],
            source: .liveConfig,
            essential: true,
            keywords: ["split view", "side by side", "tabs"]
        ),
        ShortcutItem(
            id: "chr.vertical_tabs",
            appID: "com.google.Chrome",
            appName: "Google Chrome",
            category: "Tabs & Split View",
            title: "Toggle Vertical / Horizontal Tabs",
            description: "Switches Chrome 158 between top horizontal tabs and left vertical sidebar tabs.",
            tokens: ["⌥", "⌘", "V"],
            source: .liveConfig,
            essential: true,
            keywords: ["vertical tabs", "sidebar", "tabs"]
        ),
        ShortcutItem(
            id: "chr.switch_tabs",
            appID: "com.google.Chrome",
            appName: "Google Chrome",
            category: "Tabs & Split View",
            title: "Next / Previous Tab",
            description: "Cycles forward (⌃Tab) or backward (⌃⇧Tab) across tabs; ⌥⌘→ / ⌥⌘← also work.",
            tokens: ["⌃", "Tab", "/", "⌃", "⇧", "Tab"],
            source: .curated,
            essential: true,
            keywords: ["next tab", "previous tab", "cycle"]
        ),
        ShortcutItem(
            id: "chr.jump_tab",
            appID: "com.google.Chrome",
            appName: "Google Chrome",
            category: "Tabs & Split View",
            title: "Jump to Tab 1–8 / Last Tab (9)",
            description: "Jumps directly to tabs 1–8 by position, or ⌘9 for the rightmost tab.",
            tokens: ["⌘", "1", "–", "9"],
            source: .curated,
            essential: true,
            keywords: ["jump tab", "switch tab", "number"]
        ),
        ShortcutItem(
            id: "chr.location_bar",
            appID: "com.google.Chrome",
            appName: "Google Chrome",
            category: "Navigation & Search",
            title: "Focus Address Bar (Omnibox)",
            description: "Highlights the URL bar to type a URL, query, or @tabs / @bookmarks / @history.",
            tokens: ["⌘", "L"],
            source: .curated,
            essential: true,
            keywords: ["url", "omnibox", "address bar", "search"]
        ),
        ShortcutItem(
            id: "chr.back_forward",
            appID: "com.google.Chrome",
            appName: "Google Chrome",
            category: "Navigation & Search",
            title: "Navigate Back / Forward",
            description: "Steps back (⌘[) or forward (⌘]) in the current tab's history.",
            tokens: ["⌘", "[", "/", "]"],
            source: .curated,
            essential: true,
            keywords: ["back", "forward", "history"]
        ),
        ShortcutItem(
            id: "chr.reload",
            appID: "com.google.Chrome",
            appName: "Google Chrome",
            category: "Navigation & Search",
            title: "Reload / Hard Reload (Bypass Cache)",
            description: "Refreshes the page (⌘R) or hard-reloads bypassing cache (⌘⇧R); ⌘. stops loading.",
            tokens: ["⌘", "R", "/", "⌘", "⇧", "R"],
            source: .curated,
            essential: true,
            keywords: ["reload", "refresh", "cache"]
        ),
        ShortcutItem(
            id: "chr.find",
            appID: "com.google.Chrome",
            appName: "Google Chrome",
            category: "Navigation & Search",
            title: "Find on Page (Next / Previous)",
            description: "Opens Find bar (⌘F), next match (⌘G), previous match (⌘⇧G).",
            tokens: ["⌘", "F"],
            source: .curated,
            essential: true,
            keywords: ["find", "search page"]
        ),
        ShortcutItem(
            id: "chr.history_downloads",
            appID: "com.google.Chrome",
            appName: "Google Chrome",
            category: "Navigation & Search",
            title: "Full History / Downloads",
            description: "Opens Full History (⌘Y) or Downloads Manager (⌘⇧J).",
            tokens: ["⌘", "Y", "/", "⌘", "⇧", "J"],
            source: .curated,
            keywords: ["history", "downloads"]
        ),
        ShortcutItem(
            id: "chr.incognito",
            appID: "com.google.Chrome",
            appName: "Google Chrome",
            category: "Tabs & Split View",
            title: "New Incognito Window",
            description: "Opens a private Incognito Chrome window.",
            tokens: ["⌘", "⇧", "N"],
            source: .curated,
            keywords: ["incognito", "private"]
        ),
        ShortcutItem(
            id: "chr.bookmarks_bar",
            appID: "com.google.Chrome",
            appName: "Google Chrome",
            category: "Bookmarks & View",
            title: "Toggle Bookmarks Bar",
            description: "Shows or hides the Bookmarks Bar (⌥⌘B opens Bookmarks Manager; ⌘D bookmarks current tab).",
            tokens: ["⌘", "⇧", "B"],
            source: .curated,
            keywords: ["bookmarks", "bar"]
        ),
        ShortcutItem(
            id: "chr.oled_zerobar",
            appID: "com.google.Chrome",
            appName: "Google Chrome",
            category: "Bookmarks & View",
            title: "OLED Zero-Bar Fullscreen",
            description: "Hammerspoon macro: auto-hides Chrome toolbar and enters true 0-bar fullscreen for OLED displays.",
            tokens: ["⌃", "⌥", "⌘", "B"],
            source: .hammerspoon,
            essential: true,
            keywords: ["oled", "fullscreen", "zero bar", "immersive"]
        ),
        ShortcutItem(
            id: "chr.devtools",
            appID: "com.google.Chrome",
            appName: "Google Chrome",
            category: "DevTools & Power",
            title: "Toggle Chrome DevTools",
            description: "Opens or closes Developer Tools on the active tab (⌥⌘C opens Element Inspector; ⌥⌘J opens Console).",
            tokens: ["⌥", "⌘", "I"],
            source: .curated,
            essential: true,
            keywords: ["devtools", "inspect", "console", "debug"]
        ),
        ShortcutItem(
            id: "chr.task_manager",
            appID: "com.google.Chrome",
            appName: "Google Chrome",
            category: "DevTools & Power",
            title: "Chrome Task Manager",
            description: "Shows per-tab CPU, GPU, and RAM usage to spot and kill heavy tabs.",
            tokens: ["⌥", "⌘", "T"],
            source: .liveConfig,
            keywords: ["task manager", "memory", "cpu", "ram"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // SAFARI (com.apple.Safari)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "saf.url_bar",
            appID: "com.apple.Safari",
            appName: "Safari",
            category: "Navigation & Tabs",
            title: "Focus Smart Search / URL Field",
            description: "Highlights Safari's Smart Search bar to enter a URL or search query.",
            tokens: ["⌘", "L"],
            source: .curated,
            essential: true,
            keywords: ["url", "search", "address"]
        ),
        ShortcutItem(
            id: "saf.tab_overview",
            appID: "com.apple.Safari",
            appName: "Safari",
            category: "Navigation & Tabs",
            title: "Show Tab Overview Grid",
            description: "Displays all open Safari tabs in a visual grid for quick switching.",
            tokens: ["⌘", "⇧", "\\"],
            source: .curated,
            essential: true,
            keywords: ["tab overview", "tabs", "grid"]
        ),
        ShortcutItem(
            id: "saf.reader",
            appID: "com.apple.Safari",
            appName: "Safari",
            category: "Reading & View",
            title: "Toggle Reader View",
            description: "Strips clutter and ads to show a clean, readable article view.",
            tokens: ["⌘", "⇧", "R"],
            source: .curated,
            essential: true,
            keywords: ["reader", "clean", "article"]
        ),
        ShortcutItem(
            id: "saf.sidebar",
            appID: "com.apple.Safari",
            appName: "Safari",
            category: "Reading & View",
            title: "Toggle Sidebar (Tab Groups / Bookmarks)",
            description: "Shows or hides Safari's left sidebar for Tab Groups, Bookmarks, and Reading List.",
            tokens: ["⌘", "⇧", "L"],
            source: .curated,
            keywords: ["sidebar", "tab groups", "bookmarks"]
        ),
        ShortcutItem(
            id: "saf.private",
            appID: "com.apple.Safari",
            appName: "Safari",
            category: "Navigation & Tabs",
            title: "New Private Window",
            description: "Opens a new Safari Private Browsing window.",
            tokens: ["⌘", "⇧", "N"],
            source: .curated,
            keywords: ["private", "incognito"]
        ),
        ShortcutItem(
            id: "saf.inspector",
            appID: "com.apple.Safari",
            appName: "Safari",
            category: "Developer",
            title: "Show Web Inspector",
            description: "Opens Safari's Developer Web Inspector on the current page.",
            tokens: ["⌥", "⌘", "I"],
            source: .curated,
            keywords: ["inspector", "devtools", "debug"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // FINDER (com.apple.finder)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "fnd.go_to_folder",
            appID: "com.apple.finder",
            appName: "Finder",
            category: "Navigation & Jumps",
            title: "Go to Folder (Path Autocomplete)",
            description: "Opens the Go to Folder path jumper (supports ~, /, and Tab completion).",
            tokens: ["⌘", "⇧", "G"],
            source: .curated,
            essential: true,
            keywords: ["go to folder", "path", "jump", "cd"]
        ),
        ShortcutItem(
            id: "fnd.toggle_hidden",
            appID: "com.apple.finder",
            appName: "Finder",
            category: "Navigation & Jumps",
            title: "Show / Hide Hidden Dotfiles",
            description: "Toggles visibility of hidden files and folders like .config, .gemini, and .ssh in Finder and file dialogs.",
            tokens: ["⌘", "⇧", "."],
            source: .curated,
            essential: true,
            keywords: ["hidden files", "dotfiles", "show hidden"]
        ),
        ShortcutItem(
            id: "fnd.quick_look",
            appID: "com.apple.finder",
            appName: "Finder",
            category: "Files & Actions",
            title: "Quick Look Preview",
            description: "Instantly previews the selected file (PDF, image, video, Markdown via QLMarkdown) without opening an app.",
            tokens: ["Space"],
            source: .curated,
            essential: true,
            keywords: ["quick look", "preview", "space"]
        ),
        ShortcutItem(
            id: "fnd.rename",
            appID: "com.apple.finder",
            appName: "Finder",
            category: "Files & Actions",
            title: "Rename Selected File",
            description: "Begins inline renaming of the selected file or folder (⌘O or ⌘↓ opens it).",
            tokens: ["Enter"],
            source: .curated,
            essential: true,
            keywords: ["rename", "file"]
        ),
        ShortcutItem(
            id: "fnd.open_parent",
            appID: "com.apple.finder",
            appName: "Finder",
            category: "Navigation & Jumps",
            title: "Open Parent Folder / Open Selected",
            description: "Jumps up to the enclosing folder (⌘↑) or opens the selected folder/file (⌘↓).",
            tokens: ["⌘", "↑", "/", "↓"],
            source: .curated,
            essential: true,
            keywords: ["parent", "up", "open", "folder"]
        ),
        ShortcutItem(
            id: "fnd.copy_path",
            appID: "com.apple.finder",
            appName: "Finder",
            category: "Files & Actions",
            title: "Copy Selected File Path",
            description: "Copies the full POSIX filesystem path of the selected item to your clipboard.",
            tokens: ["⌥", "⌘", "C"],
            source: .curated,
            essential: true,
            keywords: ["copy path", "pathname", "clipboard"]
        ),
        ShortcutItem(
            id: "fnd.move_here",
            appID: "com.apple.finder",
            appName: "Finder",
            category: "Files & Actions",
            title: "Move Copied Item Here (Cut + Paste)",
            description: "After copying a file with ⌘C, moves it cleanly to the current folder instead of duplicating.",
            tokens: ["⌥", "⌘", "V"],
            source: .curated,
            essential: true,
            keywords: ["move", "cut", "paste", "transfer"]
        ),
        ShortcutItem(
            id: "fnd.trash",
            appID: "com.apple.finder",
            appName: "Finder",
            category: "Files & Actions",
            title: "Move to Trash",
            description: "Sends selected files safely to the Trash (⌥⌘⌫ deletes immediately bypassing Trash).",
            tokens: ["⌘", "⌫"],
            source: .curated,
            essential: true,
            keywords: ["trash", "delete", "remove"]
        ),
        ShortcutItem(
            id: "fnd.new_folder",
            appID: "com.apple.finder",
            appName: "Finder",
            category: "Files & Actions",
            title: "New Folder / Folder with Selection",
            description: "Creates a new folder (⌘⇧N) or wraps all selected items into a new folder (⌃⌘N).",
            tokens: ["⌘", "⇧", "N"],
            source: .curated,
            keywords: ["new folder", "mkdir"]
        ),
        ShortcutItem(
            id: "fnd.get_info",
            appID: "com.apple.finder",
            appName: "Finder",
            category: "Files & Actions",
            title: "Get Info / Dynamic Inspector",
            description: "Opens file size, permissions, and default-app info (⌥⌘I opens a live single Inspector panel).",
            tokens: ["⌘", "I"],
            source: .curated,
            keywords: ["info", "size", "permissions"]
        ),
        ShortcutItem(
            id: "fnd.views",
            appID: "com.apple.finder",
            appName: "Finder",
            category: "Views & Bars",
            title: "Switch View (Icons / List / Columns / Gallery)",
            description: "Switches Finder view immediately: ⌘1 Icons, ⌘2 List, ⌘3 Columns, ⌘4 Gallery.",
            tokens: ["⌘", "1", "–", "4"],
            source: .curated,
            essential: true,
            keywords: ["view", "columns", "list", "gallery"]
        ),
        ShortcutItem(
            id: "fnd.path_bar",
            appID: "com.apple.finder",
            appName: "Finder",
            category: "Views & Bars",
            title: "Toggle Path Bar",
            description: "Shows or hides the clickable breadcrumb path bar at the bottom of Finder windows.",
            tokens: ["⌥", "⌘", "P"],
            source: .curated,
            keywords: ["path bar", "breadcrumb"]
        ),
        ShortcutItem(
            id: "fnd.quick_places",
            appID: "com.apple.finder",
            appName: "Finder",
            category: "Navigation & Jumps",
            title: "Jump to Home / Downloads / Desktop / Apps",
            description: "⌘⇧H Home, ⌥⌘L Downloads, ⌘⇧D Desktop, ⌘⇧A Applications, ⌘⇧R AirDrop.",
            tokens: ["⌘", "⇧", "H", "/", "⌥", "⌘", "L"],
            source: .curated,
            keywords: ["home", "downloads", "desktop", "applications", "airdrop"]
        ),
        ShortcutItem(
            id: "fnd.connect_server",
            appID: "com.apple.finder",
            appName: "Finder",
            category: "Navigation & Jumps",
            title: "Connect to Network Server (SMB/SSH)",
            description: "Opens Finder's Connect to Server dialog for mounting NAS / SMB shares.",
            tokens: ["⌘", "K"],
            source: .curated,
            keywords: ["smb", "server", "network", "mount"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // GHOSTTY TERMINAL (com.mitchellh.ghostty)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "gh.split_right",
            appID: "com.mitchellh.ghostty",
            appName: "Ghostty",
            category: "Splits & Panes",
            title: "Split Pane Right",
            description: "Splits the active terminal horizontally into a new pane to the right.",
            tokens: ["⌘", "D"],
            source: .curated,
            essential: true,
            keywords: ["split", "pane", "right", "ghostty"]
        ),
        ShortcutItem(
            id: "gh.split_down",
            appID: "com.mitchellh.ghostty",
            appName: "Ghostty",
            category: "Splits & Panes",
            title: "Split Pane Down",
            description: "Splits the active terminal vertically into a new pane below.",
            tokens: ["⌘", "⇧", "D"],
            source: .curated,
            essential: true,
            keywords: ["split", "pane", "down"]
        ),
        ShortcutItem(
            id: "gh.goto_split",
            appID: "com.mitchellh.ghostty",
            appName: "Ghostty",
            category: "Splits & Panes",
            title: "Focus Split Left / Right / Up / Down",
            description: "Moves focus between Ghostty split panes using your custom ~/.config/ghostty/config bindings.",
            tokens: ["⌥", "⌘", "←", "/", "→"],
            source: .liveConfig,
            essential: true,
            keywords: ["focus", "split", "navigate", "arrows"]
        ),
        ShortcutItem(
            id: "gh.resize_split",
            appID: "com.mitchellh.ghostty",
            appName: "Ghostty",
            category: "Splits & Panes",
            title: "Resize Split Left / Right / Up / Down",
            description: "Resizes the active split divider in 20px increments (~/.config/ghostty/config).",
            tokens: ["⌃", "⌘", "←", "/", "→"],
            source: .liveConfig,
            essential: true,
            keywords: ["resize", "split", "pane"]
        ),
        ShortcutItem(
            id: "gh.zoom_split",
            appID: "com.mitchellh.ghostty",
            appName: "Ghostty",
            category: "Splits & Panes",
            title: "Toggle Split Zoom",
            description: "Temporarily zooms the focused split pane to fill the entire Ghostty window.",
            tokens: ["⌘", "⇧", "Enter"],
            source: .curated,
            essential: true,
            keywords: ["zoom", "maximize", "split"]
        ),
        ShortcutItem(
            id: "gh.equalize_splits",
            appID: "com.mitchellh.ghostty",
            appName: "Ghostty",
            category: "Splits & Panes",
            title: "Equalize All Splits",
            description: "Resets all split panes in the current tab to equal widths/heights.",
            tokens: ["⌃", "⌘", "="],
            source: .curated,
            keywords: ["equalize", "balance", "splits"]
        ),
        ShortcutItem(
            id: "gh.new_tab",
            appID: "com.mitchellh.ghostty",
            appName: "Ghostty",
            category: "Tabs & Config",
            title: "New Terminal Tab",
            description: "Opens a new native macOS tab in Ghostty (⌘1–9 jumps directly to tab).",
            tokens: ["⌘", "T"],
            source: .curated,
            essential: true,
            keywords: ["tab", "new"]
        ),
        ShortcutItem(
            id: "gh.switch_tab",
            appID: "com.mitchellh.ghostty",
            appName: "Ghostty",
            category: "Tabs & Config",
            title: "Previous / Next Tab",
            description: "Steps to the previous (⌘⇧[) or next (⌘⇧]) Ghostty tab.",
            tokens: ["⌘", "⇧", "[", "/", "]"],
            source: .curated,
            essential: true,
            keywords: ["switch tab", "next", "previous"]
        ),
        ShortcutItem(
            id: "gh.reload_config",
            appID: "com.mitchellh.ghostty",
            appName: "Ghostty",
            category: "Tabs & Config",
            title: "Reload Ghostty Config",
            description: "Hot-reloads ~/.config/ghostty/config without restarting your terminals (⌘, opens config).",
            tokens: ["⌘", "⇧", ","],
            source: .curated,
            keywords: ["reload", "config", "settings"]
        ),
        ShortcutItem(
            id: "gh.clear",
            appID: "com.mitchellh.ghostty",
            appName: "Ghostty",
            category: "Tabs & Config",
            title: "Clear Terminal Buffer",
            description: "Clears visible terminal scrollback cleanly.",
            tokens: ["⌘", "K"],
            source: .curated,
            keywords: ["clear", "scrollback"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // TMUX (~/.tmux.conf)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "tmux.prefix",
            appID: "layer.tmux",
            appName: "tmux",
            category: "Custom ~/.tmux.conf",
            title: "tmux Prefix Key",
            description: "Your custom tmux command prefix (~/.tmux.conf) — press before any tmux command key.",
            tokens: ["⌃", "Space"],
            source: .liveConfig,
            essential: true,
            keywords: ["tmux", "prefix"]
        ),
        ShortcutItem(
            id: "tmux.ai_switcher",
            appID: "layer.tmux",
            appName: "tmux",
            category: "Custom ~/.tmux.conf",
            title: "AI CLI Session Switcher Popup",
            description: "Press Prefix then P to open your custom floating ai-cli-launch --switch popup (Claude, Codex, Gemini, agy).",
            tokens: ["⌃", "Space", "then", "P"],
            source: .liveConfig,
            essential: true,
            keywords: ["tmux", "ai", "popup", "switch", "cli"]
        ),
        ShortcutItem(
            id: "tmux.split_h",
            appID: "layer.tmux",
            appName: "tmux",
            category: "Custom ~/.tmux.conf",
            title: "Split Pane Side-by-Side (|)",
            description: "Splits the active tmux pane horizontally keeping the current working directory.",
            tokens: ["⌃", "Space", "then", "|"],
            source: .liveConfig,
            essential: true,
            keywords: ["tmux", "split", "horizontal"]
        ),
        ShortcutItem(
            id: "tmux.split_v",
            appID: "layer.tmux",
            appName: "tmux",
            category: "Custom ~/.tmux.conf",
            title: "Split Pane Below (-)",
            description: "Splits the active tmux pane vertically keeping the current working directory.",
            tokens: ["⌃", "Space", "then", "-"],
            source: .liveConfig,
            essential: true,
            keywords: ["tmux", "split", "vertical"]
        ),
        ShortcutItem(
            id: "tmux.reload",
            appID: "layer.tmux",
            appName: "tmux",
            category: "Custom ~/.tmux.conf",
            title: "Reload ~/.tmux.conf",
            description: "Reloads tmux configuration live without closing sessions.",
            tokens: ["⌃", "Space", "then", "R"],
            source: .liveConfig,
            keywords: ["tmux", "reload", "config"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // WARP TERMINAL (dev.warp.Warp-Stable)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "warp.palette",
            appID: "dev.warp.Warp-Stable",
            appName: "Warp",
            category: "Navigation & AI",
            title: "Warp Command Palette",
            description: "Fuzzy-searches every Warp action, theme, split, and workflow.",
            tokens: ["⌘", "P"],
            source: .curated,
            essential: true,
            keywords: ["palette", "commands"]
        ),
        ShortcutItem(
            id: "warp.agent_mode",
            appID: "dev.warp.Warp-Stable",
            appName: "Warp",
            category: "Navigation & AI",
            title: "Toggle Warp AI Agent Mode",
            description: "Switches the Warp input bar into natural-language Agent Mode.",
            tokens: ["⌘", "I"],
            source: .curated,
            essential: true,
            keywords: ["ai", "agent", "natural language"]
        ),
        ShortcutItem(
            id: "warp.split_right",
            appID: "dev.warp.Warp-Stable",
            appName: "Warp",
            category: "Tabs & Panes",
            title: "Split Pane Right / Down",
            description: "Splits the terminal right (⌘D) or down (⌘⇧D); ⌘⇧Enter zooms the active pane.",
            tokens: ["⌘", "D", "/", "⌘", "⇧", "D"],
            source: .curated,
            essential: true,
            keywords: ["split", "pane"]
        ),
        ShortcutItem(
            id: "warp.blocks",
            appID: "dev.warp.Warp-Stable",
            appName: "Warp",
            category: "Navigation & AI",
            title: "Select Previous / Next Command Block",
            description: "Jumps cleanly between output blocks in Warp's block-structured history.",
            tokens: ["⌘", "↑", "/", "↓"],
            source: .curated,
            keywords: ["blocks", "history", "navigate"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // BEEPER DESKTOP (com.automattic.beeper.desktop)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "beep.quick_connect",
            appID: "com.automattic.beeper.desktop",
            appName: "Beeper Desktop",
            category: "Navigation & Search",
            title: "Quick Switcher / Search Chats",
            description: "Instantly jumps to any conversation across Matrix, RCS/SMS, iMessage, Signal, or WhatsApp.",
            tokens: ["⌘", "K"],
            source: .curated,
            essential: true,
            keywords: ["search", "switch chat", "quick connect", "beeper"]
        ),
        ShortcutItem(
            id: "beep.archive",
            appID: "com.automattic.beeper.desktop",
            appName: "Beeper Desktop",
            category: "Inbox Triage",
            title: "Archive Chat & Mark Read",
            description: "Archives the current thread cleanly out of your Inbox (⌘⇧E archives all read chats).",
            tokens: ["⌘", "E"],
            source: .curated,
            essential: true,
            keywords: ["archive", "done", "triage", "inbox zero"]
        ),
        ShortcutItem(
            id: "beep.toggle_archive_view",
            appID: "com.automattic.beeper.desktop",
            appName: "Beeper Desktop",
            category: "Inbox Triage",
            title: "Toggle Inbox ↔ Archive View",
            description: "Flips between your active Inbox and archived conversations.",
            tokens: ["⌘", ";"],
            source: .curated,
            essential: true,
            keywords: ["inbox", "archive", "toggle"]
        ),
        ShortcutItem(
            id: "beep.jump_unread",
            appID: "com.automattic.beeper.desktop",
            appName: "Beeper Desktop",
            category: "Navigation & Search",
            title: "Jump to Next Unread Chat",
            description: "Teleports directly to the most recent unread message thread.",
            tokens: ["⌘", "U"],
            source: .curated,
            essential: true,
            keywords: ["unread", "next", "jump"]
        ),
        ShortcutItem(
            id: "beep.nav_chats",
            appID: "com.automattic.beeper.desktop",
            appName: "Beeper Desktop",
            category: "Navigation & Search",
            title: "Previous / Next Chat in List",
            description: "Moves up or down through your chat list from the keyboard.",
            tokens: ["⌥", "⌘", "↑", "/", "↓"],
            source: .curated,
            essential: true,
            keywords: ["next chat", "previous chat", "switch"]
        ),
        ShortcutItem(
            id: "beep.sidebar",
            appID: "com.automattic.beeper.desktop",
            appName: "Beeper Desktop",
            category: "Layout & Help",
            title: "Toggle Left Sidebar",
            description: "Collapses or expands the networks/spaces sidebar.",
            tokens: ["⌘", "S"],
            source: .curated,
            keywords: ["sidebar", "collapse"]
        ),
        ShortcutItem(
            id: "beep.shortcuts",
            appID: "com.automattic.beeper.desktop",
            appName: "Beeper Desktop",
            category: "Layout & Help",
            title: "Open Beeper Shortcuts Dialog",
            description: "Displays all Beeper Desktop keyboard bindings and lets you remap them.",
            tokens: ["⌘", "/"],
            source: .curated,
            keywords: ["shortcuts", "help"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // FASTMAIL (com.fastmail.mac.Fastmail)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "fm.compose",
            appID: "com.fastmail.mac.Fastmail",
            appName: "Fastmail",
            category: "Compose & Reply",
            title: "Compose New Email",
            description: "Opens a new email composer immediately.",
            tokens: ["C"],
            source: .curated,
            essential: true,
            keywords: ["compose", "new email", "write"]
        ),
        ShortcutItem(
            id: "fm.send",
            appID: "com.fastmail.mac.Fastmail",
            appName: "Fastmail",
            category: "Compose & Reply",
            title: "Send Message",
            description: "Sends the currently open draft email.",
            tokens: ["⌘", "Enter"],
            source: .curated,
            essential: true,
            keywords: ["send", "email"]
        ),
        ShortcutItem(
            id: "fm.reply_all_fwd",
            appID: "com.fastmail.mac.Fastmail",
            appName: "Fastmail",
            category: "Compose & Reply",
            title: "Reply / Reply All / Forward",
            description: "R replies to sender, A replies to all recipients, F forwards the message.",
            tokens: ["R", "/", "A", "/", "F"],
            source: .curated,
            essential: true,
            keywords: ["reply", "forward", "respond"]
        ),
        ShortcutItem(
            id: "fm.nav_threads",
            appID: "com.fastmail.mac.Fastmail",
            appName: "Fastmail",
            category: "Inbox Triage",
            title: "Next / Previous Thread",
            description: "Moves selection down (J) or up (K) through your mail list without touching the mouse.",
            tokens: ["J", "/", "K"],
            source: .curated,
            essential: true,
            keywords: ["next", "previous", "navigate", "threads"]
        ),
        ShortcutItem(
            id: "fm.archive",
            appID: "com.fastmail.mac.Fastmail",
            appName: "Fastmail",
            category: "Inbox Triage",
            title: "Archive Thread",
            description: "Archives the selected email conversation out of your Inbox (E or Y).",
            tokens: ["E", "/", "Y"],
            source: .curated,
            essential: true,
            keywords: ["archive", "done", "inbox zero"]
        ),
        ShortcutItem(
            id: "fm.snooze",
            appID: "com.fastmail.mac.Fastmail",
            appName: "Fastmail",
            category: "Inbox Triage",
            title: "Snooze Conversation",
            description: "Opens the Snooze picker to bring this thread back later.",
            tokens: ["B"],
            source: .curated,
            keywords: ["snooze", "later", "remind"]
        ),
        ShortcutItem(
            id: "fm.move",
            appID: "com.fastmail.mac.Fastmail",
            appName: "Fastmail",
            category: "Inbox Triage",
            title: "Move / Label Thread",
            description: "Opens the folder/label fuzzy picker to file the email immediately.",
            tokens: ["M"],
            source: .curated,
            essential: true,
            keywords: ["move", "label", "folder"]
        ),
        ShortcutItem(
            id: "fm.delete",
            appID: "com.fastmail.mac.Fastmail",
            appName: "Fastmail",
            category: "Inbox Triage",
            title: "Delete / Trash Email",
            description: "Moves the selected conversation to Trash (# or Backspace).",
            tokens: ["#"],
            source: .curated,
            keywords: ["delete", "trash"]
        ),
        ShortcutItem(
            id: "fm.search",
            appID: "com.fastmail.mac.Fastmail",
            appName: "Fastmail",
            category: "Navigation",
            title: "Focus Mail Search",
            description: "Jumps cursor straight into the Fastmail search box.",
            tokens: ["/"],
            source: .curated,
            essential: true,
            keywords: ["search", "find"]
        ),
        ShortcutItem(
            id: "fm.undo",
            appID: "com.fastmail.mac.Fastmail",
            appName: "Fastmail",
            category: "Inbox Triage",
            title: "Undo Last Mail Action",
            description: "Instantly reverses your last archive, delete, or move action.",
            tokens: ["Z"],
            source: .curated,
            keywords: ["undo"]
        ),
        ShortcutItem(
            id: "fm.goto_views",
            appID: "com.fastmail.mac.Fastmail",
            appName: "Fastmail",
            category: "Navigation",
            title: "Jump to Mail / Calendar / Contacts / Settings",
            description: "Press ⇧G then M (Mail), C (Calendar), A (Contacts), N (Notes), or S (Settings).",
            tokens: ["⇧", "G", "then", "M"],
            source: .curated,
            keywords: ["go to", "calendar", "contacts", "settings"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // 1PASSWORD 8 (com.1password.1password)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "op.quick_access",
            appID: "com.1password.1password",
            appName: "1Password",
            category: "Global & Autofill",
            title: "1Password Quick Access (Global)",
            description: "Summons the floating 1Password search & autofill bar from anywhere on macOS.",
            tokens: ["⌘", "⇧", "Space"],
            source: .curated,
            essential: true,
            isGlobal: true,
            keywords: ["1password", "quick access", "password", "search", "global"]
        ),
        ShortcutItem(
            id: "op.autofill",
            appID: "com.1password.1password",
            appName: "1Password",
            category: "Global & Autofill",
            title: "Universal Autofill Login (Global)",
            description: "Automatically fills credentials and 2FA codes into the focused browser or app login form.",
            tokens: ["⌘", "\\"],
            source: .curated,
            essential: true,
            isGlobal: true,
            keywords: ["1password", "autofill", "login", "password"]
        ),
        ShortcutItem(
            id: "op.copy_pass",
            appID: "com.1password.1password",
            appName: "1Password",
            category: "Vault Actions",
            title: "Copy Password / Username",
            description: "Inside 1Password: ⌘C copies password, ⌘⇧C copies username.",
            tokens: ["⌘", "C", "/", "⌘", "⇧", "C"],
            source: .curated,
            essential: true,
            keywords: ["copy", "password", "username"]
        ),
        ShortcutItem(
            id: "op.copy_otp",
            appID: "com.1password.1password",
            appName: "1Password",
            category: "Vault Actions",
            title: "Copy One-Time Password (TOTP)",
            description: "Copies the live 6-digit 2FA verification code of the selected 1Password item.",
            tokens: ["⌥", "⌘", "C"],
            source: .curated,
            keywords: ["otp", "2fa", "totp", "copy", "code"]
        ),
        ShortcutItem(
            id: "op.lock",
            appID: "com.1password.1password",
            appName: "1Password",
            category: "Vault Actions",
            title: "Lock 1Password Immediately",
            description: "Locks all unlocked 1Password vaults immediately.",
            tokens: ["⌃", "⌘", "L"],
            source: .curated,
            essential: true,
            keywords: ["lock", "vault", "security"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // IINA MEDIA PLAYER (com.colliderli.iina)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "iina.play_pause",
            appID: "com.colliderli.iina",
            appName: "IINA",
            category: "Playback",
            title: "Play / Pause Video",
            description: "Toggles media playback immediately.",
            tokens: ["Space"],
            source: .curated,
            essential: true,
            keywords: ["play", "pause", "video"]
        ),
        ShortcutItem(
            id: "iina.seek",
            appID: "com.colliderli.iina",
            appName: "IINA",
            category: "Playback",
            title: "Seek Backward / Forward",
            description: "←/→ seeks short step; ⇧←/→ seeks medium step; ⌥←/→ seeks long jump.",
            tokens: ["←", "/", "→"],
            source: .curated,
            essential: true,
            keywords: ["seek", "skip", "rewind", "forward"]
        ),
        ShortcutItem(
            id: "iina.frame_step",
            appID: "com.colliderli.iina",
            appName: "IINA",
            category: "Playback",
            title: "Step Single Frame Forward / Backward",
            description: "Advances (.) or steps back (,) one exact video frame at a time.",
            tokens: [".", "/", ","],
            source: .curated,
            keywords: ["frame", "step", "precise"]
        ),
        ShortcutItem(
            id: "iina.speed",
            appID: "com.colliderli.iina",
            appName: "IINA",
            category: "Playback",
            title: "Faster / Slower / Reset Speed",
            description: "Increases (⌘]), decreases (⌘[), or resets playback speed to 1.0× (⌘0).",
            tokens: ["⌘", "[", "/", "]", "/", "0"],
            source: .curated,
            essential: true,
            keywords: ["speed", "faster", "slower", "reset"]
        ),
        ShortcutItem(
            id: "iina.pip",
            appID: "com.colliderli.iina",
            appName: "IINA",
            category: "Window & Audio",
            title: "Toggle Picture-in-Picture (PiP)",
            description: "Floats the video in a compact corner window over all apps and Spaces.",
            tokens: ["⌥", "⌘", "P"],
            source: .curated,
            essential: true,
            keywords: ["pip", "picture in picture", "float"]
        ),
        ShortcutItem(
            id: "iina.mute",
            appID: "com.colliderli.iina",
            appName: "IINA",
            category: "Window & Audio",
            title: "Mute / Volume Up & Down",
            description: "Press M to mute audio, or ↑ / ↓ arrows to adjust playback volume.",
            tokens: ["M", "/", "↑", "/", "↓"],
            source: .curated,
            keywords: ["mute", "volume", "audio"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // YAZI FILE MANAGER (local.yazi-launcher)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "yazi.nav",
            appID: "local.yazi-launcher",
            appName: "Yazi",
            category: "Navigation",
            title: "Vim Navigation (Parent / Down / Up / Enter)",
            description: "H goes to parent directory, J/K moves down/up, L enters folder or opens file.",
            tokens: ["H", "/", "J", "/", "K", "/", "L"],
            source: .curated,
            essential: true,
            keywords: ["vim", "navigate", "directory", "yazi"]
        ),
        ShortcutItem(
            id: "yazi.select_yank_paste",
            appID: "local.yazi-launcher",
            appName: "Yazi",
            category: "File Operations",
            title: "Select / Copy / Cut / Paste",
            description: "Space toggles selection (V for visual range), Y copies, X cuts, P pastes.",
            tokens: ["Space", "/", "Y", "/", "X", "/", "P"],
            source: .curated,
            essential: true,
            keywords: ["copy", "cut", "paste", "select", "yank"]
        ),
        ShortcutItem(
            id: "yazi.create_rename_trash",
            appID: "local.yazi-launcher",
            appName: "Yazi",
            category: "File Operations",
            title: "Create / Rename / Trash",
            description: "A creates file or folder (end with /), R renames, D moves to Trash, ⇧D permanently deletes.",
            tokens: ["A", "/", "R", "/", "D"],
            source: .curated,
            essential: true,
            keywords: ["create", "rename", "delete", "trash"]
        ),
        ShortcutItem(
            id: "yazi.search_filter",
            appID: "local.yazi-launcher",
            appName: "Yazi",
            category: "Search & Tabs",
            title: "Filter / Search / Toggle Hidden",
            description: "F filters live as you type, / searches, . toggles hidden dotfiles, ~ opens Yazi help.",
            tokens: ["F", "/", ".", "/", "~"],
            source: .curated,
            essential: true,
            keywords: ["filter", "search", "hidden", "help"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // TRANSMISSION (org.m0k.transmission)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "tr.pause_resume",
            appID: "org.m0k.transmission",
            appName: "Transmission",
            category: "Queue Control",
            title: "Pause / Resume Selected Torrent",
            description: "Pauses (⌘.) or resumes (⌘R) selected transfers (add ⌥ for All transfers).",
            tokens: ["⌘", ".", "/", "⌘", "R"],
            source: .curated,
            essential: true,
            keywords: ["pause", "resume", "torrent"]
        ),
        ShortcutItem(
            id: "tr.inspector",
            appID: "org.m0k.transmission",
            appName: "Transmission",
            category: "Queue Control",
            title: "Toggle Torrent Inspector",
            description: "Opens peers, trackers, file selection, and speed details for the selected transfer.",
            tokens: ["⌘", "I"],
            source: .curated,
            essential: true,
            keywords: ["inspector", "info", "peers", "files"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // macOS TERMINAL.APP & ZSH READLINE (com.apple.Terminal)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "term.history_search",
            appID: "com.apple.Terminal",
            appName: "Terminal",
            category: "Zsh & Readline Speed",
            title: "Reverse Search Shell History",
            description: "Fuzzy/incremental reverse search through past shell commands (keep pressing ⌃R to step older).",
            tokens: ["⌃", "R"],
            source: .curated,
            essential: true,
            keywords: ["history", "search", "zsh", "bash", "terminal"]
        ),
        ShortcutItem(
            id: "term.clear_scrollback",
            appID: "com.apple.Terminal",
            appName: "Terminal",
            category: "Tabs & Display",
            title: "Clear Scrollback Buffer",
            description: "Wipes the entire terminal scrollback cleanly (⌃L clears just the visible viewport).",
            tokens: ["⌘", "K"],
            source: .curated,
            essential: true,
            keywords: ["clear", "scrollback", "clean"]
        ),
        ShortcutItem(
            id: "term.line_edit",
            appID: "com.apple.Terminal",
            appName: "Terminal",
            category: "Zsh & Readline Speed",
            title: "Kill Line / Delete Word / Yank",
            description: "⌃U clears line before cursor, ⌃K clears after cursor, ⌃W deletes previous word, ⌃Y pastes back.",
            tokens: ["⌃", "U", "/", "⌃", "W"],
            source: .curated,
            essential: true,
            keywords: ["delete", "kill", "readline", "line"]
        ),
        ShortcutItem(
            id: "term.split_pane",
            appID: "com.apple.Terminal",
            appName: "Terminal",
            category: "Tabs & Display",
            title: "Split / Close Split Pane",
            description: "Splits the active Terminal window horizontally (⌘D) or closes the split (⌘⇧D).",
            tokens: ["⌘", "D", "/", "⌘", "⇧", "D"],
            source: .curated,
            keywords: ["split", "pane"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // YOUTUBE MUSIC / YOUTUBE PWA (Spaceman WS 7)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "yt.play_pause",
            appID: "com.google.Chrome.app.cinhimbnkkaeohfgghhklpknlkffjgod",
            appName: "YouTube Music",
            category: "Playback",
            title: "Play / Pause",
            description: "Toggles audio/video playback immediately (Space or K).",
            tokens: ["Space", "/", "K"],
            source: .curated,
            essential: true,
            keywords: ["play", "pause", "music", "youtube"]
        ),
        ShortcutItem(
            id: "yt.next_prev_track",
            appID: "com.google.Chrome.app.cinhimbnkkaeohfgghhklpknlkffjgod",
            appName: "YouTube Music",
            category: "Playback",
            title: "Next / Previous Track",
            description: "Skips to the next song (J) or previous song (K / ⇧P) in YouTube Music; on YouTube video, J/L seeks ±10s.",
            tokens: ["J", "/", "L"],
            source: .curated,
            essential: true,
            keywords: ["next", "previous", "skip", "seek", "track"]
        ),
        ShortcutItem(
            id: "yt.mute_search",
            appID: "com.google.Chrome.app.cinhimbnkkaeohfgghhklpknlkffjgod",
            appName: "YouTube Music",
            category: "Controls",
            title: "Mute / Search / Fullscreen",
            description: "M mutes audio, / focuses search, F toggles fullscreen, C toggles captions.",
            tokens: ["M", "or", "/", "or", "F"],
            source: .curated,
            essential: true,
            keywords: ["mute", "search", "fullscreen", "captions"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // PREVIEW & APPLE NOTES
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "prev.markup",
            appID: "com.apple.Preview",
            appName: "Preview",
            category: "PDF & Images",
            title: "Toggle Markup Toolbar",
            description: "Shows annotation tools (text, arrows, signatures, highlights, shapes) on PDFs and images.",
            tokens: ["⌘", "⇧", "A"],
            source: .curated,
            essential: true,
            keywords: ["markup", "annotate", "sign", "pdf"]
        ),
        ShortcutItem(
            id: "prev.rotate_crop",
            appID: "com.apple.Preview",
            appName: "Preview",
            category: "PDF & Images",
            title: "Rotate Left / Right & Crop Selection",
            description: "⌘L / ⌘R rotates left/right; drag a selection and press ⌘K to crop immediately.",
            tokens: ["⌘", "R", "/", "⌘", "K"],
            source: .curated,
            essential: true,
            keywords: ["rotate", "crop", "image"]
        ),
        ShortcutItem(
            id: "prev.thumbnails",
            appID: "com.apple.Preview",
            appName: "Preview",
            category: "PDF & Images",
            title: "Show Thumbnails / Table of Contents",
            description: "⌥⌘2 toggles page thumbnails, ⌥⌘3 shows PDF table of contents, ⌥⌘1 hides sidebar.",
            tokens: ["⌥", "⌘", "2", "/", "3"],
            source: .curated,
            keywords: ["thumbnails", "sidebar", "toc", "pdf"]
        ),
        ShortcutItem(
            id: "notes.checklist",
            appID: "com.apple.Notes",
            appName: "Apple Notes",
            category: "Formatting & Search",
            title: "Insert Checklist / Toggle Checked",
            description: "⌘⇧L inserts an interactive checklist item; ⌘⇧U checks or unchecks the current item.",
            tokens: ["⌘", "⇧", "L", "/", "⌘", "⇧", "U"],
            source: .curated,
            essential: true,
            keywords: ["checklist", "todo", "notes"]
        ),
        ShortcutItem(
            id: "notes.search_all",
            appID: "com.apple.Notes",
            appName: "Apple Notes",
            category: "Formatting & Search",
            title: "Search Across All Notes",
            description: "Jumps directly to the global Notes search field (⌘F searches inside the active note).",
            tokens: ["⌥", "⌘", "F"],
            source: .curated,
            essential: true,
            keywords: ["search", "find", "notes"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // VS CODE (com.microsoft.VSCode — Cross-OS Parity)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "vsc.palette",
            appID: "com.microsoft.VSCode",
            appName: "VS Code",
            category: "Navigation",
            title: "Command Palette",
            description: "Opens all VS Code editor and extension commands.",
            tokens: ["⌘", "⇧", "P"],
            source: .curated,
            essential: true,
            keywords: ["palette", "commands", "vscode"]
        ),
        ShortcutItem(
            id: "vsc.quick_open",
            appID: "com.microsoft.VSCode",
            appName: "VS Code",
            category: "Navigation",
            title: "Quick Open File",
            description: "Fuzzy-finds and opens workspace files immediately.",
            tokens: ["⌘", "P"],
            source: .curated,
            essential: true,
            keywords: ["open", "file", "quick open"]
        ),
        ShortcutItem(
            id: "vsc.symbol",
            appID: "com.microsoft.VSCode",
            appName: "VS Code",
            category: "Navigation",
            title: "Go to Symbol in File",
            description: "Jumps directly to any class, struct, or function in the current file.",
            tokens: ["⌘", "⇧", "O"],
            source: .curated,
            essential: true,
            keywords: ["symbol", "outline", "method"]
        ),
        ShortcutItem(
            id: "vsc.multi_cursor",
            appID: "com.microsoft.VSCode",
            appName: "VS Code",
            category: "Editing",
            title: "Select Next Occurrence (Multi-Cursor)",
            description: "Adds another cursor at the next matching token.",
            tokens: ["⌘", "D"],
            source: .curated,
            essential: true,
            keywords: ["cursor", "select", "multi"]
        ),
        ShortcutItem(
            id: "vsc.move_line",
            appID: "com.microsoft.VSCode",
            appName: "VS Code",
            category: "Editing",
            title: "Move Line Up / Down",
            description: "Shifts the current line or selection up/down cleanly.",
            tokens: ["⌥", "↑", "/", "↓"],
            source: .curated,
            essential: true,
            keywords: ["move", "line"]
        ),
        ShortcutItem(
            id: "vsc.comment",
            appID: "com.microsoft.VSCode",
            appName: "VS Code",
            category: "Editing",
            title: "Toggle Line Comment",
            description: "Comments or uncomments selected lines.",
            tokens: ["⌘", "/"],
            source: .curated,
            essential: true,
            keywords: ["comment"]
        ),
        ShortcutItem(
            id: "vsc.rename",
            appID: "com.microsoft.VSCode",
            appName: "VS Code",
            category: "Refactor",
            title: "Rename Symbol Across Project",
            description: "Semantic LSP rename across all workspace references.",
            tokens: ["F2"],
            source: .curated,
            essential: true,
            keywords: ["rename", "refactor"]
        ),
        ShortcutItem(
            id: "vsc.def",
            appID: "com.microsoft.VSCode",
            appName: "VS Code",
            category: "Navigation",
            title: "Go to Definition",
            description: "Jumps straight to symbol definition.",
            tokens: ["F12"],
            source: .curated,
            essential: true,
            keywords: ["definition", "jump"]
        ),
        ShortcutItem(
            id: "vsc.quick_fix",
            appID: "com.microsoft.VSCode",
            appName: "VS Code",
            category: "Refactor",
            title: "Quick Fix / Code Actions",
            description: "Shows lightbulb refactors, imports & quick fixes.",
            tokens: ["⌘", "."],
            source: .curated,
            essential: true,
            keywords: ["fix", "refactor", "import"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // BLENDER (org.blenderfoundation.blender — Cross-OS Parity)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "bl.search",
            appID: "org.blenderfoundation.blender",
            appName: "Blender",
            category: "Workflow",
            title: "Operator Search Menu",
            description: "Fuzzy-searches every Blender operator and tool.",
            tokens: ["F3"],
            source: .curated,
            essential: true,
            keywords: ["search", "command", "blender"]
        ),
        ShortcutItem(
            id: "bl.transform",
            appID: "org.blenderfoundation.blender",
            appName: "Blender",
            category: "Modeling",
            title: "Grab / Rotate / Scale (G / R / S)",
            description: "Press G (move), R (rotate), or S (scale), then X/Y/Z to constrain axis.",
            tokens: ["G", "/", "R", "/", "S"],
            source: .curated,
            essential: true,
            keywords: ["move", "rotate", "scale", "transform"]
        ),
        ShortcutItem(
            id: "bl.edit_mode",
            appID: "org.blenderfoundation.blender",
            appName: "Blender",
            category: "Modeling",
            title: "Toggle Edit / Object Mode",
            description: "Switches active mesh between Object and Edit mode.",
            tokens: ["Tab"],
            source: .curated,
            essential: true,
            keywords: ["edit", "mode"]
        ),
        ShortcutItem(
            id: "bl.shading",
            appID: "org.blenderfoundation.blender",
            appName: "Blender",
            category: "Viewport",
            title: "Viewport Shading Pie Menu",
            description: "Switches Wireframe / Solid / Material Preview / Rendered.",
            tokens: ["Z"],
            source: .curated,
            essential: true,
            keywords: ["shading", "render", "wireframe"]
        ),
        ShortcutItem(
            id: "bl.add",
            appID: "org.blenderfoundation.blender",
            appName: "Blender",
            category: "Modeling",
            title: "Add Mesh / Object Menu",
            description: "Inserts primitives, lights, cameras & nodes.",
            tokens: ["⇧", "A"],
            source: .curated,
            essential: true,
            keywords: ["add", "mesh", "create"]
        ),
        ShortcutItem(
            id: "bl.render",
            appID: "org.blenderfoundation.blender",
            appName: "Blender",
            category: "Rendering",
            title: "Render Current Frame",
            description: "Starts Metal GPU render of the active camera.",
            tokens: ["F12"],
            source: .curated,
            keywords: ["render", "metal"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // GIMP (org.gimp.gimp — Cross-OS Parity)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "img.new_layer",
            appID: "org.gimp.gimp",
            appName: "GIMP",
            category: "Layers",
            title: "New Layer",
            description: "Adds a new transparent layer above the active layer.",
            tokens: ["⌘", "⇧", "N"],
            source: .curated,
            essential: true,
            keywords: ["layer", "new", "gimp"]
        ),
        ShortcutItem(
            id: "img.export",
            appID: "org.gimp.gimp",
            appName: "GIMP",
            category: "File",
            title: "Export Image",
            description: "Exports flattened PNG, WebP, or JPEG.",
            tokens: ["⌘", "⇧", "E"],
            source: .curated,
            essential: true,
            keywords: ["export", "save"]
        ),
        ShortcutItem(
            id: "img.deselect",
            appID: "org.gimp.gimp",
            appName: "GIMP",
            category: "Selection",
            title: "Select None / Deselect",
            description: "Clears the active pixel selection.",
            tokens: ["⌘", "⇧", "A"],
            source: .curated,
            essential: true,
            keywords: ["deselect", "selection"]
        ),
        ShortcutItem(
            id: "img.brush_size",
            appID: "org.gimp.gimp",
            appName: "GIMP",
            category: "Tools",
            title: "Decrease / Increase Brush Size",
            description: "Adjusts active brush diameter smoothly.",
            tokens: ["[", "/", "]"],
            source: .curated,
            essential: true,
            keywords: ["brush", "size"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // MOONLIGHT / STEAM (com.moonlight-stream.Moonlight — Cross-OS Parity)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "gam.steam_overlay",
            appID: "com.moonlight-stream.Moonlight",
            appName: "Moonlight / Steam",
            category: "Steam",
            title: "Toggle Steam In-Game Overlay",
            description: "Opens Steam friends, guides, performance & browser in-game.",
            tokens: ["⇧", "Tab"],
            source: .curated,
            essential: true,
            keywords: ["steam", "overlay", "game"]
        ),
        ShortcutItem(
            id: "gam.apollo_quit",
            appID: "com.moonlight-stream.Moonlight",
            appName: "Moonlight / Steam",
            category: "Moonlight / Apollo",
            title: "Exit Remote Stream Session",
            description: "Disconnects active Moonlight / Apollo remote stream session cleanly.",
            tokens: ["⌃", "⌥", "⇧", "Q"],
            source: .curated,
            essential: true,
            keywords: ["apollo", "sunshine", "moonlight", "stream", "quit"]
        ),
        ShortcutItem(
            id: "gam.moonlight_stats",
            appID: "com.moonlight-stream.Moonlight",
            appName: "Moonlight / Steam",
            category: "Moonlight / Apollo",
            title: "Toggle Moonlight Performance Stats HUD",
            description: "Shows live HEVC/AV1 bitrate, decode latency, FPS & frame drop stats.",
            tokens: ["⌃", "⌥", "⇧", "S"],
            source: .curated,
            essential: true,
            keywords: ["moonlight", "stats", "fps", "latency", "stream"]
        ),
        ShortcutItem(
            id: "gam.moonlight_mouse",
            appID: "com.moonlight-stream.Moonlight",
            appName: "Moonlight / Steam",
            category: "Moonlight / Apollo",
            title: "Toggle Mouse Capture (Local ↔ Remote)",
            description: "Releases or recaptures the mouse cursor inside the Moonlight window.",
            tokens: ["⌃", "⌥", "⇧", "Z"],
            source: .curated,
            keywords: ["moonlight", "mouse", "capture", "release"]
        ),
        ShortcutItem(
            id: "gam.moonlight_fullscreen",
            appID: "com.moonlight-stream.Moonlight",
            appName: "Moonlight / Steam",
            category: "Moonlight / Apollo",
            title: "Toggle Moonlight Fullscreen / Windowed",
            description: "Switches Moonlight stream between borderless fullscreen and windowed mode.",
            tokens: ["⌃", "⌥", "⇧", "X"],
            source: .curated,
            keywords: ["moonlight", "fullscreen", "window"]
        )
    ]
}
