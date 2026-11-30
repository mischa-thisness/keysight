import Foundation

public enum CuratedCatalog {
    public static let allProfiles: [AppProfile] =
        CuratedCatalogSystem.profiles +
        CuratedCatalogAI.profiles +
        CuratedCatalogApps.profiles

    public static let allShortcuts: [ShortcutItem] =
        CuratedCatalogSystem.shortcuts +
        CuratedCatalogAI.shortcuts +
        CuratedCatalogApps.shortcuts

    public static func profile(forBundleID bundleID: String) -> AppProfile? {
        allProfiles.first { $0.id == bundleID || $0.bundleIDs.contains(bundleID) }
    }

    public static let guidedTours: [GuidedTour] = [
        GuidedTour(
            id: "tour.antigravity",
            title: "Antigravity Speed Mastery",
            subtitle: "Switch conversations, search projects, toggle side panel, quote code & run integrated terminals hands-free.",
            sfSymbol: "atom",
            accentHex: "#699BFF",
            shortcutIDs: [
                "agy.prev_next_conversation",
                "agy.search_conversations",
                "agy.new_conversation",
                "agy.toggle_sidebar",
                "agy.toggle_side_panel",
                "agy.toggle_overview",
                "agy.focus_or_quote",
                "agy.search_files",
                "agy.command_palette",
                "agy.search_projects",
                "agy.toggle_terminal",
                "agy.pin_conversation"
            ]
        ),
        GuidedTour(
            id: "tour.spaceman",
            title: "Spaceman Tiling Mastery",
            subtitle: "Switch workspaces 1–10, send windows to workspaces, Vim-focus tiles, move tiles, flip splits & resize.",
            sfSymbol: "rectangle.split.3x1",
            accentHex: "#B57BFF",
            shortcutIDs: [
                "sm.switch_workspace",
                "sm.move_window_workspace",
                "sm.back_and_forth",
                "sm.focus_left",
                "sm.focus_down",
                "sm.focus_up",
                "sm.focus_right",
                "sm.cycle_window",
                "sm.move_tile_left",
                "sm.move_tile_right",
                "sm.flip_split",
                "sm.shrink_tile",
                "sm.grow_tile",
                "sm.fullscreen_layout"
            ]
        ),
        GuidedTour(
            id: "tour.power_system",
            title: "macOS Power, Lock, Sleep & Spaces",
            subtitle: "Lock screen, force quit, instant Spaces, App Exposé, screenshots, and universal word-level text speed.",
            sfSymbol: "lock.shield.fill",
            accentHex: "#66B8FF",
            shortcutIDs: [
                "sys.lock_screen",
                "sys.force_quit_dialog",
                "mac.space_left_right",
                "mac.mission_control",
                "mac.app_expose",
                "mac.app_switcher",
                "mac.cycle_app_windows",
                "mac.fullscreen_space",
                "mac.help_menu_search",
                "sys.screenshot_area",
                "sys.screenshot_panel",
                "sys.emoji_picker",
                "sys.text_delete_word"
            ]
        ),
        GuidedTour(
            id: "tour.hardware_voice",
            title: "Hammerspoon, Sonos, Pixel & Hex",
            subtitle: "Master your macOS hardware & automation stack: Chrome OLED Zero-Bar, Android Flex display, AirPods handoff, Sonos Beam, and Hex.",
            sfSymbol: "hammer.fill",
            accentHex: "#FFAD47",
            shortcutIDs: [
                "hs.chrome_zerobar",
                "hs.chrome_split",
                "hs.pixel_flex",
                "hs.pixel_mirror",
                "hs.airpods_mac",
                "hs.airpods_pixel",
                "hs.sonos_toggle",
                "hs.sonos_vol_up",
                "hs.sonos_vol_down",
                "hs.sonos_mute",
                "hex.paste_last",
                "hex.capture"
            ]
        ),
        GuidedTour(
            id: "tour.chrome_power",
            title: "Chrome 158 Power Browsing",
            subtitle: "Split View, Vertical Tabs, Tab Search, DevTools, Omnibox, and OLED Zero-Bar immersion.",
            sfSymbol: "globe",
            accentHex: "#5CA8FF",
            shortcutIDs: [
                "chr.search_tabs",
                "chr.split_view",
                "chr.vertical_tabs",
                "chr.reopen_tab",
                "chr.location_bar",
                "chr.back_forward",
                "chr.switch_tabs",
                "chr.devtools",
                "chr.task_manager",
                "chr.oled_zerobar"
            ]
        ),
        GuidedTour(
            id: "tour.finder_terminal",
            title: "Finder + Ghostty Zero-Mouse Flow",
            subtitle: "Jump folders, show dotfiles, copy paths, move files, and split/navigate Ghostty panes seamlessly.",
            sfSymbol: "apple.terminal.fill",
            accentHex: "#7AA2F7",
            shortcutIDs: [
                "fnd.go_to_folder",
                "fnd.toggle_hidden",
                "fnd.copy_path",
                "fnd.move_here",
                "fnd.open_parent",
                "fnd.views",
                "gh.split_right",
                "gh.split_down",
                "gh.goto_split",
                "gh.resize_split",
                "gh.zoom_split"
            ]
        ),
        GuidedTour(
            id: "tour.inbox_zero",
            title: "Beeper & Fastmail Keyboard Inbox",
            subtitle: "Blast through messages and email with single-key triage, Quick Connect, archive, snooze, and jump unread.",
            sfSymbol: "tray.full.fill",
            accentHex: "#5E8BFF",
            shortcutIDs: [
                "beep.quick_connect",
                "beep.archive",
                "beep.toggle_archive_view",
                "beep.jump_unread",
                "beep.nav_chats",
                "fm.compose",
                "fm.send",
                "fm.nav_threads",
                "fm.archive",
                "fm.snooze",
                "fm.move",
                "fm.search"
            ]
        ),
        GuidedTour(
            id: "tour.keysight_q12",
            title: "KeySight & Keychron Q12 HE Mastery",
            subtitle: "Summon Context HUD, Hold-Peek without touching Right ⌘/⌥, launch Spatial X-Ray, Practice Strip & flash Q12 HE layers.",
            sfSymbol: "keyboard.badge.ellipsis",
            accentHex: "#54E6C5",
            shortcutIDs: [
                "ks.toggle_hud",
                "ks.open_trainer",
                "ks.toggle_xray",
                "ks.toggle_strip",
                "ks.keychron_studio",
                "ks.hold_cmd_peek",
                "ks.hold_opt_peek"
            ]
        )
    ]
}
