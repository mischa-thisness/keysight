using KeySightWin.Models;

namespace KeySightWin.Catalog;

/// <summary>
/// Rich curated Windows 11 shortcut catalog for developer &amp; power-user workflows (29 app &amp; global profiles + 9 Guided Tours).
/// Dynamically overlaid by LiveConfigParser (PowerToys, Hex, Raycast, Windows Terminal, Antigravity/VS Code,
/// Chrome extensions, .lnk hotkeys) and KeychronHidEngine (live Q12 HE VIA v12 EEPROM).
/// </summary>
public static class CuratedCatalog
{
    public static readonly List<AppProfile> AllProfiles = new()
    {
        // Global System & Hardware Layers
        new() { Id = "layer.windows", DisplayName = "Windows 11 System & Power", ShortName = "Win 11", Glyph = "⊞", IsGlobalLayer = true, AccentHex = "#66B8FF", Summary = "Snap Layouts, Virtual Desktops, Lock, Clipboard, Snipping Tool, Display Off & universal text editing." },
        new() { Id = "layer.spacewin", DisplayName = "SpaceWin Tiling WM", ShortName = "SpaceWin", Glyph = "⊞", IsGlobalLayer = true, AccentHex = "#38D9F5", Summary = "Automatic Dwindle/Columns window tiling (Spaceman parity) — 18 zero-hook Alt chords." },
        new() { Id = "layer.powertoys", DisplayName = "PowerToys (FancyZones / Peek)", ShortName = "PowerToys", Glyph = "⊞", IsGlobalLayer = true, AccentHex = "#B57BFF", Summary = "FancyZones tiling, Peek Quick-Look, LightSwitch, Always On Top, Color Picker, OCR & Advanced Paste." },
        new() { Id = "layer.raycast", DisplayName = "Raycast & Script Commands", ShortName = "Raycast", Glyph = "⌘", IsGlobalLayer = true, AccentHex = "#FF6363", Summary = "Double-Tap Win launcher, Clipboard History, Snippets, Window Management & custom script commands." },
        new() { Id = "layer.hex", DisplayName = "Hex Voice Dictation (Local STT)", ShortName = "Hex", Glyph = "🎙", IsGlobalLayer = true, AccentHex = "#FF70A8", Summary = "Local GPU/Vulkan STT: Right Alt hold/double-tap, Paste Last, Annotate." },
        new() { Id = "layer.beamwin", DisplayName = "BeamWin (Sonos Beam Gen 2)", ShortName = "BeamWin", Glyph = "🔊", IsGlobalLayer = true, AccentHex = "#FFB84D", Summary = "Local UPnP Sonos Beam flyout, Keychron volume knob hook & BeamLink audio." },
        new() { Id = "layer.desklux", DisplayName = "DeskLuxWin (Multi-Display Nits)", ShortName = "DeskLux", Glyph = "☀", IsGlobalLayer = true, AccentHex = "#FFD166", Summary = "Unified multi-display luminance sync across external OLED & laptop panels, presets & Calibration Studio." },
        new() { Id = "layer.pixelwin", DisplayName = "PixelWin (Android / Pixel Bridge)", ShortName = "PixelWin", Glyph = "📱", IsGlobalLayer = true, AccentHex = "#64D2FF", Summary = "Android scrcpy mirror, WarpKM cursor, DeskPresence BLE proximity & Beam audio." },
        new() { Id = "layer.warpkm", DisplayName = "WarpKMWin (Dual-Host KVM)", ShortName = "WarpKM", Glyph = "⇄", IsGlobalLayer = true, AccentHex = "#58F2C8", Summary = "Ultra-low-latency PC ↔ Mac bidirectional KVM & panic unlock." },
        new() { Id = "layer.legion", DisplayName = "Laptop Hardware (Legion Toolkit)", ShortName = "Legion", Glyph = "⚡", IsGlobalLayer = true, AccentHex = "#4CC2FF", Summary = "Legion Toolkit Fn thermal modes, refresh-rate switch, RGB & power profiles." },
        new() { Id = "layer.keychron", DisplayName = "Keychron Q12 HE Firmware", ShortName = "Q12 HE", Glyph = "⌨", IsGlobalLayer = true, AccentHex = "#C59BFF", Summary = "Live USB Raw HID VIA v12 8-layer EEPROM, rotary knob, wireless channels & hardware macros." },
        new() { Id = "layer.keysight", DisplayName = "KeySightWin Overlay & Trainer", ShortName = "KeySight", Glyph = "✦", IsGlobalLayer = true, AccentHex = "#58F2C8", Summary = "Context HUD, Hold-Peek, Live Trainer, Spatial X-Ray, Strip & Q12 Studio." },

        // AI & Developer Apps
        new() { Id = "Antigravity", DisplayName = "Antigravity", ShortName = "Antigravity", Glyph = "⚛", ProcessNames = new() { "Antigravity", "Antigravity IDE" }, AccentHex = "#699BFF", Summary = "Agent conversations, side panel, overview, inline quoting, voice, splits & integrated terminal." },
        new() { Id = "antigravity-cli", DisplayName = "Antigravity CLI (agy)", ShortName = "agy CLI", Glyph = ">_", ProcessNames = new() { "agy" }, AccentHex = "#58F2C8", Summary = "Terminal agent modes, trajectory review, artifacts, subagent jump/approve & swarm board." },
        new() { Id = "Claude", DisplayName = "Claude Desktop", ShortName = "Claude", Glyph = "💬", ProcessNames = new() { "Claude", "claude" }, AccentHex = "#E89B6C", Summary = "Claude Desktop & Claude Code panes: Quick Entry, session switching, diff/files/terminal splits & palette." },
        new() { Id = "gemini", DisplayName = "Google Gemini", ShortName = "Gemini", Glyph = "✦", ProcessNames = new() { "gemini" }, AccentHex = "#8AB4FF", Summary = "Gemini chat & PWA: new/temporary chats, search, recent chats 1–9, model cycling & sidebar." },
        new() { Id = "ChatGPT", DisplayName = "ChatGPT / Codex", ShortName = "ChatGPT", Glyph = "◎", ProcessNames = new() { "ChatGPT", "codex" }, AccentHex = "#4BD8A5", Summary = "ChatGPT & Codex desktop: Companion bar, quick search, new thread, sidebar & stop generating." },
        new() { Id = "Code", DisplayName = "VS Code / Visual Studio", ShortName = "VS Code", Glyph = "</>", ProcessNames = new() { "Code", "devenv" }, AccentHex = "#4CC2FF", Summary = "Command Palette, multi-cursor, Go to Symbol, refactor & debug." },
        new() { Id = "WindowsTerminal", DisplayName = "Windows Terminal (pwsh)", ShortName = "Terminal", Glyph = ">_", ProcessNames = new() { "WindowsTerminal", "pwsh", "powershell", "cmd" }, AccentHex = "#7AA2F7", Summary = "Split panes, tabs, scrollback search, command palette & PSReadLine speed keys." },

        // Daily Productivity, Browsers, Media & Creative
        new() { Id = "chrome", DisplayName = "Google Chrome", ShortName = "Chrome", Glyph = "🌐", ProcessNames = new() { "chrome", "msedge" }, AccentHex = "#5CA8FF", Summary = "Tabs, Omnibox, DevTools, Tab Search, history/downloads & installed extension hotkeys." },
        new() { Id = "explorer", DisplayName = "File Explorer", ShortName = "Explorer", Glyph = "📁", ProcessNames = new() { "explorer" }, AccentHex = "#FFD166", Summary = "Zero-mouse navigation, tabs, rename, PowerToys Peek & address bar." },
        new() { Id = "Beeper", DisplayName = "Beeper Desktop", ShortName = "Beeper", Glyph = "✉", ProcessNames = new() { "Beeper", "BeeperTexts" }, AccentHex = "#6698FF", Summary = "Unified inbox: Quick Switcher (Ctrl+K), archive triage, unread jumps & sidebar." },
        new() { Id = "fastmail", DisplayName = "Fastmail", ShortName = "Fastmail", Glyph = "📨", ProcessNames = new() { "Fastmail" }, AccentHex = "#5E8BFF", Summary = "Single-key keyboard triage (J/K, E, B, M, R/A/F, C, Ctrl+Enter) & Shift+G view jumps." },
        new() { Id = "1Password", DisplayName = "1Password 8", ShortName = "1Password", Glyph = "🔐", ProcessNames = new() { "1Password" }, AccentHex = "#4F8BFF", Summary = "Quick Access, autofill, password & TOTP copy, SSH agent & vault lock." },
        new() { Id = "yazi", DisplayName = "Yazi File Manager", ShortName = "Yazi", Glyph = "📂", ProcessNames = new() { "yazi" }, AccentHex = "#FFD166", Summary = "Modal Vim file manager: H/J/K/L navigation, Space select, yank/cut/paste, filter & hidden files." },
        new() { Id = "youtube", DisplayName = "YouTube Music / YouTube", ShortName = "YouTube", Glyph = "▶", ProcessNames = new() { "YouTube Music", "ytmdesktop" }, AccentHex = "#FF4D4D", Summary = "Playback controls: Play/Pause, seek/track skip, mute, search & fullscreen." },
        new() { Id = "blender", DisplayName = "Blender 5.3", ShortName = "Blender", Glyph = "🧊", ProcessNames = new() { "blender" }, AccentHex = "#FF9248", Summary = "3D viewport transform, shading, selection & animation speed keys." },
        new() { Id = "gimp", DisplayName = "GIMP / Paint.NET", ShortName = "GIMP/PDN", Glyph = "🎨", ProcessNames = new() { "gimp-3.2", "gimp-2.10", "gimp", "paintdotnet" }, AccentHex = "#E68AFF", Summary = "Layers, selection, brush sizing, zoom & export shortcuts." },
        new() { Id = "steam", DisplayName = "Gaming / Steam / Apollo / Moonlight", ShortName = "Gaming", Glyph = "🎮", ProcessNames = new() { "steam", "steamwebhelper", "Playnite.DesktopApp", "sunshine", "Moonlight" }, AccentHex = "#5EE6A0", Summary = "Steam Overlay, FPS counter, Apollo/Artemis & Moonlight remote stream controls." }
    };

    public static AppProfile? ProfileForProcess(string procName) =>
        AllProfiles.FirstOrDefault(p => p.MatchesProcess(procName));

    private static ShortcutItem S(
        string id, string appId, string appName, string cat, string title, string desc,
        string[] tokens, ShortcutSource src = ShortcutSource.Curated, bool essential = false,
        bool global = false, params string[] kw) => new()
    {
        Id = id,
        AppId = appId,
        AppName = appName,
        Category = cat,
        Title = title,
        Description = desc,
        Tokens = new List<string>(tokens),
        DefaultTokens = new List<string>(tokens),
        Source = src,
        Essential = essential,
        IsGlobal = global,
        Keywords = new List<string>(kw)
    };

    public static readonly List<ShortcutItem> AllShortcuts = BuildCatalog();

    private static List<ShortcutItem> BuildCatalog()
    {
        var list = new List<ShortcutItem>
        {
            // === KEY SIGHT WIN (Global Layer) ===
            S("ks.toggle_hud", "layer.keysight", "KeySightWin", "Overlay & Peek", "Toggle Pinned Context HUD", "Opens or closes the interactive searchable shortcut overlay for the active app + global layers.", new[]{"Ctrl","Alt","Win","/"}, ShortcutSource.LiveConfig, true, true, "keysight","hud","overlay","shortcuts","help"),
            S("ks.peek_ctrl", "layer.keysight", "KeySightWin", "Overlay & Peek", "Instant Context Peek (Hold Left Ctrl)", "Hold Left Ctrl for 0.55s to peek active app shortcuts. Tap Space to pin open; release to dismiss.", new[]{"Hold","Left Ctrl"}, ShortcutSource.LiveConfig, true, true, "peek","hold","overlay"),
            S("ks.peek_alt", "layer.keysight", "KeySightWin", "Overlay & Peek", "SpaceWin & Global Layers Peek (Hold Left Alt)", "Hold Left Alt for 0.65s to peek SpaceWin tiling & Global Layers (DeskLux, PixelWin, BeamWin, WarpKM, Hex). Right Alt untouched!", new[]{"Hold","Left Alt"}, ShortcutSource.LiveConfig, true, true, "peek","global","alt","spacewin"),
            S("ks.trainer", "layer.keysight", "KeySightWin", "Training & Studio", "Open Interactive Live Trainer Arena", "Launches safe physical keypress practice, 4-Choice Quiz, Guided Tours & SM-2 Weak-Spot Dashboard.", new[]{"Ctrl","Alt","Win","L"}, ShortcutSource.LiveConfig, true, true, "train","practice","quiz","sm2"),
            S("ks.xray", "layer.keysight", "KeySightWin", "Overlay & Peek", "Toggle Spatial X-Ray On-UI Badges", "Floats glowing keycap badges directly over visible toolbar/window buttons in the focused app.", new[]{"Ctrl","Alt","Win","X"}, ShortcutSource.LiveConfig, true, true, "xray","badges","spatial","ui"),
            S("ks.strip", "layer.keysight", "KeySightWin", "Training & Studio", "Toggle Always-On Pinned Practice Strip", "Shows or hides the whisper-thin floating bar of your pinned shortcuts (supports click-through mode).", new[]{"Ctrl","Alt","Win","H"}, ShortcutSource.LiveConfig, true, true, "strip","pinned","practice"),
            S("ks.keychron", "layer.keysight", "KeySightWin", "Training & Studio", "Open Keychron Q12 HE Firmware Studio", "Live USB Raw HID VIA v12 visual keymap, rotary knob, macros M0–M15 & EEPROM backup studio.", new[]{"Ctrl","Alt","Win","G"}, ShortcutSource.LiveConfig, true, true, "keychron","q12","firmware","via","hid"),

            // === WINDOWS 11 SYSTEM & POWER ===
            S("win.lock", "layer.windows", "Windows 11", "Power & Security", "Lock Screen", "Immediately locks Windows 11 workstation.", new[]{"Win","L"}, ShortcutSource.WindowsSystem, true, true, "lock","security","sleep"),
            S("sys.display_off", "layer.windows", "Windows 11", "Power & Security", "Turn Off Display (display-off.exe)", "Instantly sleeps displays without locking/suspending PC (Start Menu .lnk hotkey).", new[]{"Ctrl","Alt","0"}, ShortcutSource.LiveConfig, true, true, "display","off","monitor","oled","sleep"),
            S("win.quick_link", "layer.windows", "Windows 11", "Power & Security", "Power User Menu (WinX)", "Opens Quick Link menu (Terminal Admin, Device Manager, Task Manager, Shut down).", new[]{"Win","X"}, ShortcutSource.WindowsSystem, true, true, "power","admin","shutdown","menu"),
            S("win.task_mgr", "layer.windows", "Windows 11", "Power & Security", "Open Task Manager Directly", "Launches Task Manager immediately without the Ctrl+Alt+Del screen.", new[]{"Ctrl","Shift","Esc"}, ShortcutSource.WindowsSystem, true, true, "task","manager","cpu","gpu","kill"),
            S("win.clipboard", "layer.windows", "Windows 11", "Clipboard & Capture", "Clipboard History", "Opens Windows 11 multi-item clipboard history & pinned clips.", new[]{"Win","V"}, ShortcutSource.WindowsSystem, true, true, "clipboard","paste","history"),
            S("win.snip", "layer.windows", "Windows 11", "Clipboard & Capture", "Snipping Tool Region Screenshot", "Freezes screen to capture a rectangle, window, or screen recording.", new[]{"Win","Shift","S"}, ShortcutSource.WindowsSystem, true, true, "screenshot","snip","capture"),
            S("win.emoji", "layer.windows", "Windows 11", "Clipboard & Capture", "Emoji, Kaomoji & Symbols Picker", "Inserts emojis, special symbols (→ ⌘ ⌥), GIFs & clipboard items anywhere.", new[]{"Win","."}, ShortcutSource.WindowsSystem, false, true, "emoji","symbol","picker"),
            S("win.paste_plain", "layer.windows", "Windows 11", "Universal Text Editing", "Paste as Plain Text", "Pastes clipboard text without source fonts, colors, or rich HTML formatting across browsers & Electron apps.", new[]{"Ctrl","Shift","V"}, ShortcutSource.WindowsSystem, true, true, "paste","plain text","unformatted","clipboard"),
            S("win.text_word_jump", "layer.windows", "Windows 11", "Universal Text Editing", "Jump Word Left / Right", "Moves the text cursor one whole word left or right in any Windows text field (add Shift to select words).", new[]{"Ctrl","←","/","→"}, ShortcutSource.WindowsSystem, true, true, "word","cursor","text","navigate","select"),
            S("win.text_line_jump", "layer.windows", "Windows 11", "Universal Text Editing", "Jump Start / End of Line", "Moves the cursor to the beginning (Home) or end (End) of the current line (add Shift to select).", new[]{"Home","/","End"}, ShortcutSource.WindowsSystem, false, true, "line","home","end","start","cursor","text"),
            S("win.text_doc_jump", "layer.windows", "Windows 11", "Universal Text Editing", "Jump Start / End of Document", "Jumps immediately to the very top (Ctrl+Home) or bottom (Ctrl+End) of a document or editor.", new[]{"Ctrl","Home","/","End"}, ShortcutSource.WindowsSystem, false, true, "document","top","bottom","home","end","text"),
            S("win.text_delete_word", "layer.windows", "Windows 11", "Universal Text Editing", "Delete Word Backward", "Deletes the entire word to the left of the text cursor in one stroke.", new[]{"Ctrl","Backspace"}, ShortcutSource.WindowsSystem, true, true, "delete word","backspace","editing","text"),
            S("win.text_delete_word_fwd", "layer.windows", "Windows 11", "Universal Text Editing", "Delete Word Forward", "Deletes the entire word to the right of the text cursor in one stroke.", new[]{"Ctrl","Del"}, ShortcutSource.WindowsSystem, false, true, "delete word","forward delete","editing","text"),
            S("win.snap_layouts", "layer.windows", "Windows 11", "Window & Desktop", "Open Snap Layouts Flyout", "Shows Windows 11 Snap Layout zone templates for the active window.", new[]{"Win","Z"}, ShortcutSource.WindowsSystem, true, true, "snap","layout","tile","window"),
            S("win.snap_left", "layer.windows", "Windows 11", "Window & Desktop", "Snap Window Left / Right", "Snaps active window to left/right zone (routed through FancyZones when override enabled).", new[]{"Win","←","/","→"}, ShortcutSource.WindowsSystem, true, true, "snap","tile","left","right"),
            S("win.maximize", "layer.windows", "Windows 11", "Window & Desktop", "Maximize Window", "Maximizes the currently focused window.", new[]{"Win","↑"}, ShortcutSource.WindowsSystem, true, true, "maximize","fullscreen","window"),
            S("win.minimize", "layer.windows", "Windows 11", "Window & Desktop", "Minimize / Restore Window", "Restores maximized window or minimizes it to taskbar.", new[]{"Win","↓"}, ShortcutSource.WindowsSystem, false, true, "minimize","window"),
            S("win.move_monitor", "layer.windows", "Windows 11", "Window & Desktop", "Move Window to Next Monitor", "Moves the active window cleanly to the adjacent display (primary ↔ secondary monitor).", new[]{"Win","Shift","←","/","→"}, ShortcutSource.WindowsSystem, true, true, "monitor","display","move","screen"),
            S("win.task_view", "layer.windows", "Windows 11", "Window & Desktop", "Task View & Virtual Desktops", "Opens full window overview and virtual desktop switcher.", new[]{"Win","Tab"}, ShortcutSource.WindowsSystem, true, true, "spaces","desktops","overview","expose"),
            S("win.virtual_desktop_new", "layer.windows", "Windows 11", "Window & Desktop", "New Virtual Desktop", "Creates and switches to a new Windows 11 Virtual Desktop.", new[]{"Win","Ctrl","D"}, ShortcutSource.WindowsSystem, false, true, "desktop","space","new"),
            S("win.virtual_desktop_switch", "layer.windows", "Windows 11", "Window & Desktop", "Switch Virtual Desktop Left / Right", "Switches instantly between adjacent Windows Virtual Desktops.", new[]{"Win","Ctrl","←","/","→"}, ShortcutSource.WindowsSystem, true, true, "desktop","space","switch"),
            S("win.virtual_desktop_close", "layer.windows", "Windows 11", "Window & Desktop", "Close Current Virtual Desktop", "Closes the active Virtual Desktop and moves its windows to the previous desktop.", new[]{"Win","Ctrl","F4"}, ShortcutSource.WindowsSystem, false, true, "desktop","close"),
            S("win.show_desktop", "layer.windows", "Windows 11", "Window & Desktop", "Toggle Show Desktop", "Minimizes or restores all open windows.", new[]{"Win","D"}, ShortcutSource.WindowsSystem, false, true, "desktop","hide","minimize all"),
            S("win.explorer", "layer.windows", "Windows 11", "Launch & Navigation", "Open File Explorer", "Opens a new File Explorer window.", new[]{"Win","E"}, ShortcutSource.WindowsSystem, true, true, "files","explorer","finder"),
            S("win.settings", "layer.windows", "Windows 11", "Launch & Navigation", "Open Windows Settings", "Opens Windows 11 Settings app.", new[]{"Win","I"}, ShortcutSource.WindowsSystem, true, true, "settings","preferences"),
            S("win.run", "layer.windows", "Windows 11", "Launch & Navigation", "Run Dialog", "Opens Windows Run command prompt.", new[]{"Win","R"}, ShortcutSource.WindowsSystem, false, true, "run","exec"),
            S("win.quick_settings", "layer.windows", "Windows 11", "Launch & Navigation", "Quick Settings (Wi-Fi, Audio, HDR)", "Opens bottom-right Quick Settings flyout.", new[]{"Win","A"}, ShortcutSource.WindowsSystem, false, true, "audio","wifi","brightness","quick"),
            S("win.notifications", "layer.windows", "Windows 11", "Launch & Navigation", "Notification Center & Calendar", "Opens Windows Notification Center.", new[]{"Win","N"}, ShortcutSource.WindowsSystem, false, true, "notifications","calendar"),
            S("win.project", "layer.windows", "Windows 11", "Display & GPU", "Display Projection / Multi-Monitor Mode", "Switches Extend / Duplicate / Second Screen Only.", new[]{"Win","P"}, ShortcutSource.WindowsSystem, false, true, "monitor","display","project"),
            S("win.hdr_toggle", "layer.windows", "Windows 11", "Display & GPU", "Toggle Windows HDR", "Toggles HDR on/off on the current HDR-capable display.", new[]{"Win","Alt","B"}, ShortcutSource.WindowsSystem, true, true, "hdr","oled","display","color"),
            S("win.gpu_reset", "layer.windows", "Windows 11", "Display & GPU", "Restart Graphics Driver (GPU)", "Safely resets WDDM graphics driver if a screen freezes or blacks out.", new[]{"Win","Ctrl","Shift","B"}, ShortcutSource.WindowsSystem, false, true, "gpu","driver","reset","black screen"),
            S("win.close_window", "layer.windows", "Windows 11", "Window & Desktop", "Close Active Window / App", "Closes the currently focused application window.", new[]{"Alt","F4"}, ShortcutSource.WindowsSystem, true, true, "close","quit","exit"),
            S("win.alt_tab", "layer.windows", "Windows 11", "Window & Desktop", "Switch Between Open Windows", "Cycles through open windows in MRU order.", new[]{"Alt","Tab"}, ShortcutSource.WindowsSystem, true, true, "switch","window","cycle"),
            S("win.taskbar_pin", "layer.windows", "Windows 11", "Launch & Navigation", "Launch / Focus Taskbar Pinned App 1–9", "Focuses or opens the Nth pinned app on the Windows taskbar.", new[]{"Win","1–9"}, ShortcutSource.WindowsSystem, false, true, "taskbar","app","focus"),

            // === POWERTOYS (Curated Defaults — Overlaid Live by PowerToys settings.json) ===
            S("pt.fancyzones_editor", "layer.powertoys", "PowerToys", "FancyZones", "FancyZones Layout Editor", "Opens PowerToys FancyZones zone layout editor (overlaid live from PowerToys settings).", new[]{"Win","Shift","`"}, ShortcutSource.PowerToys, true, true, "powertoys","fancyzones","zones","layout","editor"),
            S("pt.fancyzones_next_tab", "layer.powertoys", "PowerToys", "FancyZones", "FancyZones Next Window in Zone", "Cycles to the next stacked window in the current FancyZones zone.", new[]{"Win","PgUp"}, ShortcutSource.PowerToys, false, true, "powertoys","fancyzones","next","zone","window"),
            S("pt.fancyzones_prev_tab", "layer.powertoys", "PowerToys", "FancyZones", "FancyZones Previous Window in Zone", "Cycles to the previous stacked window in the current FancyZones zone.", new[]{"Win","PgDn"}, ShortcutSource.PowerToys, false, true, "powertoys","fancyzones","previous","zone","window"),
            S("pt.peek", "layer.powertoys", "PowerToys", "Peek", "PowerToys Peek (Quick Look)", "Instant Quick-Look file preview inside File Explorer.", new[]{"Ctrl","Space"}, ShortcutSource.PowerToys, true, true, "powertoys","peek","preview","quick look","explorer"),
            S("pt.lightswitch", "layer.powertoys", "PowerToys", "LightSwitch", "Toggle Windows Light / Dark Theme", "PowerToys LightSwitch instant dark/light theme toggle.", new[]{"Win","Ctrl","Shift","D"}, ShortcutSource.PowerToys, true, true, "powertoys","lightswitch","theme","dark","light"),
            S("pt.always_on_top", "layer.powertoys", "PowerToys", "AlwaysOnTop", "Pin Window Always On Top", "Pins the focused window above all other windows (PowerToys AlwaysOnTop).", new[]{"Win","Ctrl","T"}, ShortcutSource.PowerToys, false, true, "powertoys","always on top","pin","window"),
            S("pt.color_picker", "layer.powertoys", "PowerToys", "ColorPicker", "PowerToys Color Picker", "Samples HEX/RGB color under cursor and copies to clipboard.", new[]{"Win","Shift","C"}, ShortcutSource.PowerToys, false, true, "powertoys","color","picker","eyedropper","hex"),
            S("pt.text_extractor", "layer.powertoys", "PowerToys", "TextExtractor", "PowerToys OCR Text Extractor", "Copies text from any screen region using built-in Windows OCR.", new[]{"Win","Shift","T"}, ShortcutSource.PowerToys, false, true, "powertoys","ocr","text","extract","copy"),
            S("pt.advanced_paste", "layer.powertoys", "PowerToys", "AdvancedPaste", "PowerToys Advanced Paste", "Pastes clipboard as plain text, markdown, JSON, or AI-transformed output.", new[]{"Win","Shift","V"}, ShortcutSource.PowerToys, false, true, "powertoys","paste","plain","markdown","json"),
            S("pt.workspaces", "layer.powertoys", "PowerToys", "Workspaces", "PowerToys Workspaces Launcher", "Launches saved multi-app window arrangements in one keystroke.", new[]{"Win","Ctrl","`"}, ShortcutSource.PowerToys, false, true, "powertoys","workspaces","layout","apps"),

            // === SPACEWIN AUTOMATIC TILING WM (18 Live Zero-Hook Alt Chords — Spaceman Parity) ===
            S("sw.focus_left", "layer.spacewin", "SpaceWin", "Focus & Tile Navigation", "Focus Tile Left", "Moves keyboard focus to the tiled window directly to the left on the active monitor.", new[]{"Alt","H"}, ShortcutSource.SpaceWin, true, true, "spacewin","spaceman","focus","left","tile"),
            S("sw.focus_down", "layer.spacewin", "SpaceWin", "Focus & Tile Navigation", "Focus Tile Down", "Moves keyboard focus to the tiled window directly below the focused window.", new[]{"Alt","J"}, ShortcutSource.SpaceWin, true, true, "spacewin","spaceman","focus","down","tile"),
            S("sw.focus_up", "layer.spacewin", "SpaceWin", "Focus & Tile Navigation", "Focus Tile Up", "Moves keyboard focus to the tiled window directly above the focused window.", new[]{"Alt","K"}, ShortcutSource.SpaceWin, true, true, "spacewin","spaceman","focus","up","tile"),
            S("sw.focus_right", "layer.spacewin", "SpaceWin", "Focus & Tile Navigation", "Focus Tile Right", "Moves keyboard focus to the tiled window directly to the right on the active monitor.", new[]{"Alt","L"}, ShortcutSource.SpaceWin, true, true, "spacewin","spaceman","focus","right","tile"),
            S("sw.move_left", "layer.spacewin", "SpaceWin", "Move, Resize & Layout", "Move / Swap Tile Left", "Reorders or swaps the focused window leftward within the SpaceWin tiling tree.", new[]{"Alt","Shift","H"}, ShortcutSource.SpaceWin, true, true, "spacewin","spaceman","move","swap","left"),
            S("sw.move_down", "layer.spacewin", "SpaceWin", "Move, Resize & Layout", "Move / Swap Tile Down", "Reorders or swaps the focused window downward within the SpaceWin tiling tree.", new[]{"Alt","Shift","J"}, ShortcutSource.SpaceWin, false, true, "spacewin","spaceman","move","swap","down"),
            S("sw.move_up", "layer.spacewin", "SpaceWin", "Move, Resize & Layout", "Move / Swap Tile Up", "Reorders or swaps the focused window upward within the SpaceWin tiling tree.", new[]{"Alt","Shift","K"}, ShortcutSource.SpaceWin, false, true, "spacewin","spaceman","move","swap","up"),
            S("sw.move_right", "layer.spacewin", "SpaceWin", "Move, Resize & Layout", "Move / Swap Tile Right", "Reorders or swaps the focused window rightward within the SpaceWin tiling tree.", new[]{"Alt","Shift","L"}, ShortcutSource.SpaceWin, true, true, "spacewin","spaceman","move","swap","right"),
            S("sw.float", "layer.spacewin", "SpaceWin", "Float & Fullscreen", "Toggle Float Window", "Floats or re-tiles the currently focused window without changing persistent rules.", new[]{"Alt","Shift","Space"}, ShortcutSource.SpaceWin, true, true, "spacewin","spaceman","float","untile"),
            S("sw.float_remember", "layer.spacewin", "SpaceWin", "Float & Fullscreen", "Float & Remember App Rule", "Floats the active window and appends a permanent float rule to SpaceWin config.toml.", new[]{"Alt","Ctrl","Space"}, ShortcutSource.SpaceWin, true, true, "spacewin","spaceman","float","remember","rule"),
            S("sw.fullscreen", "layer.spacewin", "SpaceWin", "Float & Fullscreen", "Toggle Fullscreen Tile", "Expands the focused tile to fill the monitor work area or restores its split.", new[]{"Alt","Shift","F"}, ShortcutSource.SpaceWin, true, true, "spacewin","spaceman","fullscreen","maximize"),
            S("sw.flip_axis", "layer.spacewin", "SpaceWin", "Move, Resize & Layout", "Flip Split Axis (Horizontal ↔ Vertical)", "Toggles the split orientation of the active Dwindle container.", new[]{"Alt","/"}, ShortcutSource.SpaceWin, true, true, "spacewin","spaceman","flip","split","axis"),
            S("sw.resize_shrink", "layer.spacewin", "SpaceWin", "Move, Resize & Layout", "Shrink Active Tile", "Shrinks the focused tile by resize_step DIPs (default 50px).", new[]{"Alt","-"}, ShortcutSource.SpaceWin, false, true, "spacewin","spaceman","resize","shrink"),
            S("sw.resize_grow", "layer.spacewin", "SpaceWin", "Move, Resize & Layout", "Grow Active Tile", "Expands the focused tile by resize_step DIPs (default 50px).", new[]{"Alt","="}, ShortcutSource.SpaceWin, false, true, "spacewin","spaceman","resize","grow"),
            S("sw.balance", "layer.spacewin", "SpaceWin", "Move, Resize & Layout", "Balance All Split Ratios", "Resets all splits on the active monitor back to equal 50/50 ratios.", new[]{"Alt","Shift","B"}, ShortcutSource.SpaceWin, false, true, "spacewin","spaceman","balance","equalize"),
            S("sw.retile", "layer.spacewin", "SpaceWin", "Control", "Retile Active Monitor", "Forces a clean layout pass across all tiled windows on the current monitor.", new[]{"Alt","Shift","R"}, ShortcutSource.SpaceWin, false, true, "spacewin","spaceman","retile","refresh"),
            S("sw.toggle_pause", "layer.spacewin", "SpaceWin", "Control", "Pause / Resume Auto-Tiling", "Temporarily pauses or resumes SpaceWin automatic window reframing.", new[]{"Alt","Shift","P"}, ShortcutSource.SpaceWin, true, true, "spacewin","spaceman","pause","resume"),
            S("sw.layout_toggle", "layer.spacewin", "SpaceWin", "Move, Resize & Layout", "Toggle Layout Mode (Dwindle ↔ Columns)", "Switches monitor tiling mode between Dwindle spiral and equal Columns.", new[]{"Alt","Shift","M"}, ShortcutSource.SpaceWin, true, true, "spacewin","spaceman","layout","dwindle","columns"),

            // === KEYCHRON Q12 HE HARDWARE DEFAULTS (Live EEPROM Layers Appended Automatically When Connected) ===
            S("kc.fn_win_layer", "layer.keychron", "Keychron Q12 HE", "Hardware Layers", "Hold Fn for Windows Function Layer (L3)", "Accesses media, RGB, Bluetooth/2.4GHz and secondary bindings on VIA Layer 3 when Win switch is active.", new[]{"Fn"}, ShortcutSource.Keychron, true, true, "keychron","q12","fn","layer","via"),
            S("kc.knob_vol", "layer.keychron", "Keychron Q12 HE", "Rotary Knob", "Turn Rotary Knob (Volume ±)", "Rotates top-left southpaw aluminum encoder for fine volume steps (or Sonos Beam via BeamWin).", new[]{"Vol+","/","Vol-"}, ShortcutSource.Keychron, true, true, "keychron","q12","knob","encoder","volume"),
            S("kc.knob_mute", "layer.keychron", "Keychron Q12 HE", "Rotary Knob", "Press Rotary Knob (Mute Toggle)", "Clicks the Q12 HE rotary encoder to mute/unmute system or Sonos Beam audio.", new[]{"Mute"}, ShortcutSource.Keychron, true, true, "keychron","q12","knob","encoder","mute"),
            S("kc.rgb_toggle", "layer.keychron", "Keychron Q12 HE", "Lighting & Wireless", "Toggle Backlight Effect / Brightness", "Fn+Tab toggles backlight on/off; Fn+Q/A cycles RGB effects; Fn+W/S adjusts LED brightness.", new[]{"Fn","Tab"}, ShortcutSource.Keychron, false, true, "keychron","q12","rgb","backlight","lighting"),
            S("kc.bt_switch", "layer.keychron", "Keychron Q12 HE", "Lighting & Wireless", "Switch Bluetooth Host 1–3 (Fn+1/2/3)", "Pairs or switches Keychron Q12 HE Bluetooth host slot 1–3 (Fn+4 selects 2.4 GHz dongle).", new[]{"Fn","1–3"}, ShortcutSource.Keychron, false, true, "keychron","q12","bluetooth","wireless","host"),
            S("kc.factory_reset", "layer.keychron", "Keychron Q12 HE", "Maintenance", "Hardware Factory Reset (Hold 4s)", "Hold Fn+J+Z for 4 seconds to reset Q12 HE EEPROM to factory defaults (back up in KeySight Studio first!).", new[]{"Fn","J","Z"}, ShortcutSource.Keychron, false, true, "keychron","q12","reset","eeprom","factory"),

            // === SOVEREIGN HARDWARE STACK (BeamWin, DeskLuxWin, PixelWin, WarpKMWin, Hex, Raycast, Legion) ===
            S("beam.toggle_flyout", "layer.beamwin", "BeamWin", "Sonos Beam Gen 2", "Toggle Beam Control Center Flyout", "Opens/closes BeamWin tray flyout (EQ, Night Sound, Speech, BeamLink lossless bridge, TTS).", new[]{"Ctrl","Alt","B"}, ShortcutSource.BeamWin, true, true, "sonos","beam","audio","volume","flyout"),
            S("beam.vol_step", "layer.beamwin", "BeamWin", "Sonos Beam Gen 2", "Sonos Volume ±1% (Keychron Knob / Media Keys)", "BeamWin elevated VolumeKeyHook intercepts volume knob/keys for 1% UPnP Sonos steps.", new[]{"Vol+","/","Vol-"}, ShortcutSource.BeamWin, true, true, "sonos","volume","knob"),
            S("beam.vol_coarse", "layer.beamwin", "BeamWin", "Sonos Beam Gen 2", "Sonos Volume ±5% Coarse Step", "Hold Alt+Shift while turning the Keychron knob or pressing volume keys for 5% steps.", new[]{"Alt","Shift","Vol+","/","Vol-"}, ShortcutSource.BeamWin, false, true, "sonos","volume","coarse","5%"),
            S("beam.mute", "layer.beamwin", "BeamWin", "Sonos Beam Gen 2", "Toggle Sonos Beam Mute", "Press the Keychron rotary knob or Mute key to mute/unmute Sonos Beam.", new[]{"Mute"}, ShortcutSource.BeamWin, true, true, "sonos","mute","knob"),

            S("dl.toggle_flyout", "layer.desklux", "DeskLuxWin", "Multi-Display Brightness Sync", "Toggle DeskLux Control Center Flyout", "Opens/closes DeskLuxWin multi-display luminance sync popover across connected monitors and peer displays.", new[]{"Ctrl","Alt","D"}, ShortcutSource.DeskLux, true, true, "desklux","brightness","nits","display","oled","flyout"),
            S("dl.step_down", "layer.desklux", "DeskLuxWin", "Multi-Display Brightness Sync", "Step All Displays Dimmer", "Decreases synchronized nits across all connected local and peer displays (cross-OS parity with macOS Hyper+-).", new[]{"Ctrl","Alt","-"}, ShortcutSource.DeskLux, true, true, "desklux","brightness","dim","down","nits"),
            S("dl.step_up", "layer.desklux", "DeskLuxWin", "Multi-Display Brightness Sync", "Step All Displays Brighter", "Increases synchronized nits across all connected local and peer displays (cross-OS parity with macOS Hyper+=).", new[]{"Ctrl","Alt","="}, ShortcutSource.DeskLux, true, true, "desklux","brightness","brighten","up","nits"),
            S("dl.cal_fullscreen", "layer.desklux", "DeskLuxWin", "Calibration Studio", "Toggle Calibration Studio Fullscreen", "Inside DeskLux Calibration Studio: press F for full-screen split patch, -/+ to step nits, Esc to exit.", new[]{"F"}, ShortcutSource.DeskLux, false, false, "desklux","calibrate","fullscreen","patch"),

            S("px.toggle_flyout", "layer.pixelwin", "PixelWin", "Android / Pixel Bridge", "Toggle PixelWin Control Center Flyout", "Opens/closes PixelWin flyout (Mirroring, WarpKM Direct Cursor, DeskPresence BLE, Beam Audio, Clipboard & Notifications).", new[]{"Ctrl","Alt","P"}, ShortcutSource.PixelWin, true, true, "pixel","pixelwin","android","scrcpy","mirror","deskpresence"),
            S("px.mirror_oled_off", "layer.pixelwin", "PixelWin", "scrcpy Mirror Window", "Turn Phone OLED Off While Mirroring", "Inside active scrcpy mirror window: turns physical Android phone screen off while streaming continues.", new[]{"Alt","O"}, ShortcutSource.PixelWin, false, false, "pixel","scrcpy","oled","screen off"),
            S("px.mirror_oled_on", "layer.pixelwin", "PixelWin", "scrcpy Mirror Window", "Turn Phone OLED Back On", "Inside active scrcpy mirror window: wakes physical Android phone display.", new[]{"Alt","Shift","O"}, ShortcutSource.PixelWin, false, false, "pixel","scrcpy","oled","screen on"),

            S("wkm.toggle_flyout", "layer.warpkm", "WarpKMWin", "Dual-Host KVM", "Toggle WarpKM KVM Flyout", "Opens/closes WarpKMWin control center (Dual/Host/Client role, USB4/LAN transport, Latency Lab).", new[]{"Ctrl","Alt","W"}, ShortcutSource.WarpKM, true, true, "warpkm","kvm","macbook","mouse","keyboard"),
            S("wkm.panic", "layer.warpkm", "WarpKMWin", "Dual-Host KVM", "Hardware Panic Release Cursor & Keys", "Instantly breaks remote KVM capture and restores local PC cursor/keyboard control.", new[]{"Ctrl","Alt","Win","Esc"}, ShortcutSource.WarpKM, true, true, "warpkm","panic","unlock","release","stuck"),

            S("hex.dictate", "layer.hex", "Hex", "Voice Dictation (Local STT)", "Hold or Double-Tap Right Alt to Dictate", "Hold Right Alt for push-to-talk, or double-tap (300ms) to lock hands-free local Vulkan STT.", new[]{"Right Alt"}, ShortcutSource.Hex, true, true, "hex","voice","dictation","stt","mic","speech"),
            S("hex.paste_last", "layer.hex", "Hex", "Voice Dictation (Local STT)", "Paste Last Dictation Transcript", "Pastes the most recent Hex transcription into the active app (works inside elevated windows).", new[]{"Alt","Shift","V"}, ShortcutSource.Hex, true, true, "hex","paste","transcript","last"),
            S("hex.annotate", "layer.hex", "Hex", "Capture & Annotate", "Hex Screen Annotate Capture", "Starts Hex visual annotate & steer capture flow (check capture.enabled in Hex).", new[]{"Alt","Shift","S"}, ShortcutSource.Hex, false, true, "hex","annotate","capture","screenshot"),
            S("hex.dictate_f19", "layer.hex", "Hex", "Voice Dictation (Local STT)", "Secondary Dictation Key (F19)", "Alternate single-key dictation trigger (enable labs.second_dictation_shortcut in Hex).", new[]{"F19"}, ShortcutSource.Hex, false, true, "hex","f19","dictation"),
            S("hex.cancel", "layer.hex", "Hex", "Voice Dictation (Local STT)", "Cancel Active Dictation", "Cancels live Hex recording without pasting text.", new[]{"Esc"}, ShortcutSource.Hex, false, false, "hex","cancel","stop"),

            S("ray.open", "layer.raycast", "Raycast", "Launcher", "Open Raycast Command Bar", "Opens Raycast launcher via Raycast.UIAccess double-tap Win hook.", new[]{"Double-Tap","Win"}, ShortcutSource.Raycast, true, true, "raycast","launcher","search","spotlight"),
            S("ray.actions", "layer.raycast", "Raycast", "Inside Raycast", "Open Action Panel", "Shows all secondary actions for the selected Raycast result (Copy, Reveal, Pin, Configure Hotkey).", new[]{"Ctrl","K"}, ShortcutSource.Raycast, true, false, "raycast","actions","menu"),
            S("ray.settings", "layer.raycast", "Raycast", "Inside Raycast", "Open Raycast Settings", "Opens Raycast preferences, Extensions & Shortcuts.", new[]{"Ctrl",","}, ShortcutSource.Raycast, false, false, "raycast","settings","preferences"),
            S("ray.pop_root", "layer.raycast", "Raycast", "Inside Raycast", "Pop Back to Root Search", "Inside any Raycast extension or sub-view, jumps immediately back to the root command bar.", new[]{"Ctrl","Esc"}, ShortcutSource.Raycast, false, false, "raycast","back","root"),
            S("ray.clipboard", "layer.raycast", "Raycast", "Productivity", "Raycast Clipboard History", "Search and paste recent copied text, links, code snippets, and images via Raycast Clipboard History.", new[]{"Double-Tap","Win","then","clip"}, ShortcutSource.Raycast, true, true, "raycast","clipboard","history","paste"),
            S("ray.snippets", "layer.raycast", "Raycast", "Productivity", "Raycast Snippets & Quicklinks", "Expand reusable text snippets or launch parameterized Quicklinks directly from the command bar.", new[]{"Double-Tap","Win","then","snip"}, ShortcutSource.Raycast, false, true, "raycast","snippets","quicklinks","templates"),

            S("legion.power", "layer.legion", "Lenovo Legion Toolkit", "Hardware Fn Controls", "Cycle Thermal / Power Mode", "Cycles Quiet (Blue) → Balance (White) → Performance (Red) → Custom (Purple).", new[]{"Fn","Q"}, ShortcutSource.Legion, true, true, "legion","thermal","fan","performance","quiet"),
            S("legion.refresh", "layer.legion", "Lenovo Legion Toolkit", "Hardware Fn Controls", "Switch Built-in Panel Refresh Rate", "Toggles Lenovo laptop panel between 60 Hz (battery) and 240 Hz (smooth).", new[]{"Fn","R"}, ShortcutSource.Legion, true, true, "legion","refresh","240hz","60hz","display"),
            S("legion.rgb", "layer.legion", "Lenovo Legion Toolkit", "Hardware Fn Controls", "Cycle Laptop Keyboard RGB Profile", "Cycles Lenovo Spectrum per-key RGB lighting profiles.", new[]{"Fn","Space"}, ShortcutSource.Legion, false, true, "legion","rgb","backlight"),
            S("legion.fnlock", "layer.legion", "Lenovo Legion Toolkit", "Hardware Fn Controls", "Toggle Fn Lock", "Switches top row between F1–F12 and media/hardware functions.", new[]{"Fn","Esc"}, ShortcutSource.Legion, false, true, "legion","fnlock"),
            S("legion.touchpad", "layer.legion", "Lenovo Legion Toolkit", "Hardware Fn Controls", "Toggle Touchpad Lock", "Enables or disables the built-in ELAN touchpad.", new[]{"Fn","F10"}, ShortcutSource.Legion, false, true, "legion","touchpad"),

            // === ANTIGRAVITY (Desktop & IDE — Full Cross-OS Parity) ===
            S("agy.new_conversation", "Antigravity", "Antigravity", "Conversations & Sidebar", "New Conversation", "Starts a fresh Antigravity agent conversation.", new[]{"Ctrl","N"}, ShortcutSource.Curated, true, false, "chat","new","conversation","antigravity"),
            S("agy.prev_next_conversation", "Antigravity", "Antigravity", "Conversations & Sidebar", "Previous / Next Conversation", "Steps rapidly up or down through conversations in the left sidebar.", new[]{"Alt","↑","/","↓"}, ShortcutSource.Curated, true, false, "switch","conversation","next","previous","sidebar"),
            S("agy.move_conversation", "Antigravity", "Antigravity", "Conversations & Sidebar", "Reorder Conversation Up / Down", "Moves the active conversation up or down in the sidebar, including into or out of Pinned.", new[]{"Alt","Shift","↑","/","↓"}, ShortcutSource.Curated, false, false, "move","reorder","conversation","sidebar"),
            S("agy.pin_conversation", "Antigravity", "Antigravity", "Conversations & Sidebar", "Pin / Unpin Conversation", "Pins or unpins the active conversation at the top of the sidebar.", new[]{"Ctrl","Alt","P"}, ShortcutSource.Curated, false, false, "pin","favorite","conversation"),
            S("agy.archive_conversation", "Antigravity", "Antigravity", "Conversations & Sidebar", "Archive Conversation", "Archives the current conversation cleanly and returns to the Home view.", new[]{"Ctrl","Alt","A"}, ShortcutSource.Curated, false, false, "archive","clean","done","conversation"),
            S("agy.split_right", "Antigravity", "Antigravity", "Conversations & Sidebar", "Split Conversation Right", "Opens a second conversation side-by-side in a horizontal split pane.", new[]{"Ctrl","D"}, ShortcutSource.Curated, false, false, "split","side by side","pane"),
            S("agy.split_down", "Antigravity", "Antigravity", "Conversations & Sidebar", "Split Conversation Down", "Stacks a second conversation vertically below the active one.", new[]{"Ctrl","Shift","D"}, ShortcutSource.Curated, false, false, "split","vertical","stack"),
            S("agy.new_window", "Antigravity", "Antigravity", "Conversations & Sidebar", "New Antigravity Window", "Opens an additional standalone Antigravity window.", new[]{"Ctrl","Shift","N"}, ShortcutSource.Curated, false, false, "new window","window"),
            S("agy.search_conversations", "Antigravity", "Antigravity", "Search & Palettes", "Search & Switch Conversations", "Opens the Conversation Picker to fuzzy-jump across titles, projects, prompts, and responses.", new[]{"Ctrl","K"}, ShortcutSource.Curated, true, false, "search","find","conversation","picker"),
            S("agy.command_palette", "Antigravity", "Antigravity", "Search & Palettes", "Command Palette", "Opens the full Antigravity / IDE command palette.", new[]{"Ctrl","Shift","P"}, ShortcutSource.Curated, true, false, "command","palette","actions"),
            S("agy.search_files", "Antigravity", "Antigravity", "Search & Palettes", "Quick Open File", "Fuzzy-finds and opens any file in the active workspace.", new[]{"Ctrl","P"}, ShortcutSource.Curated, true, false, "file","open","search","quick open"),
            S("agy.search_projects", "Antigravity", "Antigravity", "Search & Palettes", "Search Across Workspace / Projects", "Full-text ripgrep search across open workspace files (Ctrl+Shift+K switches projects).", new[]{"Ctrl","Shift","F"}, ShortcutSource.Curated, true, false, "grep","find","workspace","search","project"),
            S("agy.find", "Antigravity", "Antigravity", "Search & Palettes", "Find in Conversation / File / Browser", "Opens Find bar inside the focused chat, file, diff, artifact, or built-in browser.", new[]{"Ctrl","F"}, ShortcutSource.Curated, true, false, "find","search","match"),
            S("agy.toggle_sidebar", "Antigravity", "Antigravity", "Side Panel & Tabs", "Toggle Primary Sidebar", "Shows or hides the left navigation sidebar.", new[]{"Ctrl","B"}, ShortcutSource.Curated, true, false, "sidebar","panel","layout"),
            S("agy.toggle_side_panel", "Antigravity", "Antigravity", "Side Panel & Tabs", "Toggle Right Side Panel / Agent Pane", "Shows or hides the secondary side panel (artifacts / diffs / preview).", new[]{"Ctrl","Alt","B"}, ShortcutSource.Curated, true, false, "side panel","agent","artifacts","diffs"),
            S("agy.toggle_overview", "Antigravity", "Antigravity", "Side Panel & Tabs", "Toggle Agent Manager / Overview", "Switches between Agent Manager overview and editor focus.", new[]{"Ctrl","E"}, ShortcutSource.Curated, false, false, "overview","manager","agents"),
            S("agy.new_tab", "Antigravity", "Antigravity", "Side Panel & Tabs", "New Side Panel Tab", "Opens the New Tab launcher to jump to files, Browser, Terminal, or Review tabs.", new[]{"Ctrl","T"}, ShortcutSource.Curated, false, false, "new tab","launcher","side panel"),
            S("agy.close_tab", "Antigravity", "Antigravity", "Side Panel & Tabs", "Close Active Tab", "Closes the current editor or artifact tab.", new[]{"Ctrl","W"}, ShortcutSource.Curated, true, false, "close","tab"),
            S("agy.reopen_tab", "Antigravity", "Antigravity", "Side Panel & Tabs", "Reopen Last Closed Tab", "Restores the most recently closed side panel tab at its previous scroll position.", new[]{"Ctrl","Shift","T"}, ShortcutSource.Curated, false, false, "reopen","undo close","tab"),
            S("agy.switch_tabs", "Antigravity", "Antigravity", "Side Panel & Tabs", "Next / Previous Side Panel Tab", "Cycles forward (Ctrl+Tab) or backward (Ctrl+Shift+Tab) across open tabs.", new[]{"Ctrl","Tab","/","Ctrl","Shift","Tab"}, ShortcutSource.Curated, false, false, "switch tab","next tab","previous tab"),
            S("agy.maximize_side_panel", "Antigravity", "Antigravity", "Side Panel & Tabs", "Maximize / Restore Side Panel", "Expands the side panel full-width over the conversation or restores side-by-side split.", new[]{"Ctrl","Shift","M"}, ShortcutSource.Curated, false, false, "maximize","expand","side panel"),
            S("agy.focus_or_quote", "Antigravity", "Antigravity", "Composer & Review", "Focus Chat / Quote Selection", "Focuses the Antigravity prompt input or quotes selected code lines.", new[]{"Ctrl","L"}, ShortcutSource.Curated, true, false, "chat","quote","focus","prompt","composer"),
            S("agy.comment_selection", "Antigravity", "Antigravity", "Composer & Review", "Add Inline Review Comment", "With text selected in a file, diff, artifact, or browser tab, attaches an anchored inline comment.", new[]{"C"}, ShortcutSource.Curated, false, false, "comment","review","annotate","diff"),
            S("agy.paste_plain", "Antigravity", "Antigravity", "Composer & Review", "Paste Plain Text", "Pastes clipboard contents into the composer with rich formatting stripped.", new[]{"Ctrl","Shift","V"}, ShortcutSource.Curated, false, false, "paste","plain"),
            S("agy.newline", "Antigravity", "Antigravity", "Composer & Review", "Insert New Line Without Sending", "Adds a line break in the prompt box without submitting.", new[]{"Shift","Enter"}, ShortcutSource.Curated, false, false, "newline","enter","prompt"),
            S("agy.slash_menu", "Antigravity", "Antigravity", "Composer & Review", "Slash Commands Menu", "Opens power workflows and skills (/plan, /goal, /boost, /swarm, /teamwork, /btw).", new[]{"/"}, ShortcutSource.Curated, false, false, "slash","command","skill","workflow"),
            S("agy.at_mentions", "Antigravity", "Antigravity", "Composer & Review", "@ Mention Context Chips", "Attaches files, folders, @rules:, or @conversation: context straight into your prompt.", new[]{"@"}, ShortcutSource.Curated, false, false, "mention","attach","file","context"),
            S("agy.toggle_terminal", "Antigravity", "Antigravity", "Terminal & Voice", "Toggle Integrated Terminal", "Opens or hides the integrated PowerShell 7 terminal.", new[]{"Ctrl","`"}, ShortcutSource.Curated, true, false, "terminal","shell","pwsh","console"),
            S("agy.split_terminal", "Antigravity", "Antigravity", "Terminal & Voice", "Split Terminal Side-by-Side", "Splits the integrated terminal into side-by-side shell panes.", new[]{"Ctrl","Shift","5"}, ShortcutSource.Curated, false, false, "split","terminal","pane"),
            S("agy.voice_dictate", "Antigravity", "Antigravity", "Terminal & Voice", "Start / Stop Voice Dictation", "Streams live speech-to-text transcription directly into the Antigravity composer.", new[]{"Ctrl","M"}, ShortcutSource.Curated, false, false, "voice","dictate","microphone"),
            S("agy.voice_mute_mic", "Antigravity", "Antigravity", "Terminal & Voice", "Mute / Unmute Voice Mic", "Mutes or unmutes your microphone during two-way Live Voice mode.", new[]{"Alt","M"}, ShortcutSource.Curated, false, false, "mute","mic","voice"),
            S("agy.settings", "Antigravity", "Antigravity", "Settings & View", "Open Settings", "Opens Antigravity settings & keybindings.", new[]{"Ctrl",","}, ShortcutSource.Curated, false, false, "settings","preferences","shortcuts"),
            S("agy.zoom", "Antigravity", "Antigravity", "Settings & View", "Zoom In / Out / Reset", "Scales the Antigravity interface larger (Ctrl++), smaller (Ctrl+-), or back to 100% (Ctrl+0).", new[]{"Ctrl","+","/","-","/","0"}, ShortcutSource.Curated, false, false, "zoom","scale","font size"),

            // === ANTIGRAVITY CLI (agy — Full Cross-OS Parity) ===
            S("cli.cycle_mode", "antigravity-cli", "Antigravity CLI (agy)", "Execution & Flow", "Cycle Approval / Plan Mode", "Cycles agy CLI execution mode (default → accept-edits → auto → plan).", new[]{"Shift","Tab"}, ShortcutSource.Curated, true, false, "mode","plan","auto","cycle","agy"),
            S("cli.submit_alternate", "antigravity-cli", "Antigravity CLI (agy)", "Execution & Flow", "Submit Alternate (Queue vs Immediate)", "Sends a prompt using the opposite behavior of your Queued Messages default.", new[]{"Alt","M"}, ShortcutSource.Curated, true, false, "queue","submit","steer"),
            S("cli.toggle_trajectory", "antigravity-cli", "Antigravity CLI (agy)", "Execution & Flow", "Toggle Trajectory / Tool Details", "Expands or collapses detailed tool calls and reasoning outputs in the terminal UI.", new[]{"Ctrl","O"}, ShortcutSource.Curated, true, false, "trajectory","tools","expand","logs"),
            S("cli.review_artifact", "antigravity-cli", "Antigravity CLI (agy)", "Execution & Flow", "Open Artifact Review Panel", "Opens the full-screen Artifact Picker to inspect, comment on, approve (Shift+A), or reject (Shift+R) artifacts.", new[]{"Ctrl","R"}, ShortcutSource.Curated, true, false, "artifact","review","approve"),
            S("cli.tasks", "antigravity-cli", "Antigravity CLI (agy)", "Execution & Flow", "Open Background Tasks (/tasks)", "Inspects running background commands and dynamic workflows.", new[]{"Ctrl","T"}, ShortcutSource.Curated, false, false, "tasks","background","workflows"),
            S("cli.jump_subagent", "antigravity-cli", "Antigravity CLI (agy)", "Subagents & Swarms", "Jump to Waiting Subagent", "Teleports directly into the next subagent or workflow worker awaiting input or approval.", new[]{"Alt","J"}, ShortcutSource.Curated, true, false, "subagent","jump","approval"),
            S("cli.approve_subagent", "antigravity-cli", "Antigravity CLI (agy)", "Subagents & Swarms", "Fast-Approve Pending Subagent", "Approves the pending subagent action in place without switching panes.", new[]{"Ctrl","K"}, ShortcutSource.Curated, true, false, "subagent","approve","fast"),
            S("cli.swarm_board", "antigravity-cli", "Antigravity CLI (agy)", "Subagents & Swarms", "Open Live Swarm Board", "Opens the full-screen /swarm board (Tab / Shift+Tab cycles Roster, Posts, Message panes).", new[]{"Alt","S"}, ShortcutSource.Curated, false, false, "swarm","board","agents"),
            S("cli.open_editor", "antigravity-cli", "Antigravity CLI (agy)", "Prompt & Control", "Edit Prompt in External Editor", "Opens current multi-line prompt in your configured external editor.", new[]{"Ctrl","G"}, ShortcutSource.Curated, true, false, "editor","prompt","edit"),
            S("cli.paste", "antigravity-cli", "Antigravity CLI (agy)", "Prompt & Control", "Paste Text or Screenshot", "Pastes clipboard text or attaches copied screenshots straight into the CLI prompt.", new[]{"Ctrl","V"}, ShortcutSource.Curated, false, false, "paste","screenshot","image"),
            S("cli.cancel", "antigravity-cli", "Antigravity CLI (agy)", "Prompt & Control", "Interrupt Active Generation", "Cancels the currently streaming agent turn cleanly.", new[]{"Esc"}, ShortcutSource.Curated, true, false, "stop","interrupt","cancel"),

            // === CLAUDE DESKTOP (Cross-OS Parity) ===
            S("claude.quick_entry", "Claude", "Claude Desktop", "Quick Entry & Navigation", "Claude Quick Entry (Global)", "Double-tap Alt or press Ctrl+Alt+Space from any app to open Claude's floating prompt launcher.", new[]{"Ctrl","Alt","Space"}, ShortcutSource.Curated, true, false, "claude","quick entry","launcher"),
            S("claude.command_palette", "Claude", "Claude Desktop", "Quick Entry & Navigation", "Command Palette", "Switches chats, runs commands, or jumps views from the keyboard.", new[]{"Ctrl","K"}, ShortcutSource.Curated, true, false, "claude","command","palette","switch"),
            S("claude.search_palette", "Claude", "Claude Desktop", "Quick Entry & Navigation", "Search Conversations", "Opens the dedicated Search Palette across past Claude chats and Code sessions.", new[]{"Ctrl","Shift","K"}, ShortcutSource.Curated, true, false, "claude","search","conversations"),
            S("claude.new_session", "Claude", "Claude Desktop", "Quick Entry & Navigation", "New Chat / Code Session", "Starts a fresh chat, Cowork task, or Claude Code session.", new[]{"Ctrl","N"}, ShortcutSource.Curated, true, false, "claude","new","session","chat"),
            S("claude.toggle_sidebar", "Claude", "Claude Desktop", "Quick Entry & Navigation", "Toggle Sidebar", "Shows or hides the left sidebar in Claude Desktop.", new[]{"Ctrl","B"}, ShortcutSource.Curated, true, false, "claude","sidebar","toggle"),
            S("claude.prev_next_session", "Claude", "Claude Desktop", "Quick Entry & Navigation", "Previous / Next Session", "Steps backward (Ctrl+Shift+[) or forward (Ctrl+Shift+]) across open Claude sessions.", new[]{"Ctrl","Shift","[","/","]"}, ShortcutSource.Curated, true, false, "claude","switch","session","next","previous"),
            S("claude.toggle_terminal", "Claude", "Claude Desktop", "Panes & Splits", "Toggle Terminal Pane", "Shows or hides the integrated terminal inside Claude Code desktop.", new[]{"Ctrl","J"}, ShortcutSource.Curated, true, false, "claude","terminal","pane"),
            S("claude.toggle_diff", "Claude", "Claude Desktop", "Panes & Splits", "Toggle Diff Review Pane", "Opens or closes the code changes diff viewer pane.", new[]{"Ctrl","Shift","D"}, ShortcutSource.Curated, true, false, "claude","diff","changes","review"),
            S("claude.toggle_files", "Claude", "Claude Desktop", "Panes & Splits", "Toggle Files Tree Pane", "Shows or hides the workspace file tree.", new[]{"Ctrl","Shift","F"}, ShortcutSource.Curated, false, false, "claude","files","tree"),
            S("claude.split_right_below", "Claude", "Claude Desktop", "Panes & Splits", "Split Session Right / Below", "Splits the session right (Ctrl+Alt+\\) or below (Ctrl+Alt+-).", new[]{"Ctrl","Alt","\\","/","Ctrl","Alt","-"}, ShortcutSource.Curated, true, false, "claude","split","pane"),
            S("claude.shortcuts_modal", "Claude", "Claude Desktop", "Help & Controls", "Open Built-In Shortcuts Modal", "Displays Claude's built-in shortcut reference dialog.", new[]{"Ctrl","/"}, ShortcutSource.Curated, false, false, "claude","shortcuts","help"),

            // === GOOGLE GEMINI (Cross-OS Parity) ===
            S("gem.new_chat", "gemini", "Google Gemini", "Chats & Models", "New Chat", "Starts a fresh Gemini conversation.", new[]{"Ctrl","Shift","O"}, ShortcutSource.Curated, true, false, "gemini","new chat","conversation"),
            S("gem.new_temp_chat", "gemini", "Google Gemini", "Chats & Models", "New Temporary Chat", "Starts an off-the-record temporary chat not saved to history.", new[]{"Ctrl","Shift","N"}, ShortcutSource.Curated, false, false, "gemini","temporary","incognito","private chat"),
            S("gem.search_chats", "gemini", "Google Gemini", "Chats & Models", "Search Chats", "Opens the search bar to find past Gemini conversations.", new[]{"Ctrl","Shift","F"}, ShortcutSource.Curated, true, false, "gemini","search","chats","find"),
            S("gem.recent_chats", "gemini", "Google Gemini", "Chats & Models", "Jump to Recent Chat 1–9", "Switches directly to one of your 9 most recent Gemini chats.", new[]{"Ctrl","1–9"}, ShortcutSource.Curated, true, false, "gemini","recent","switch chat","jump"),
            S("gem.switch_model", "gemini", "Google Gemini", "Chats & Models", "Next / Previous Gemini Model", "Cycles forward (Ctrl+Shift+]) or backward (Ctrl+Shift+[) through available Gemini models.", new[]{"Ctrl","Shift","]","/","["}, ShortcutSource.Curated, true, false, "gemini","model","switch","next","previous"),
            S("gem.toggle_sidebar", "gemini", "Google Gemini", "Layout & Controls", "Toggle Sidebar", "Shows or hides the left conversations sidebar in Gemini.", new[]{"Ctrl","Shift","S"}, ShortcutSource.Curated, true, false, "gemini","sidebar","toggle"),
            S("gem.copy_response", "gemini", "Google Gemini", "Layout & Controls", "Copy Last Response", "Copies the most recent Gemini response cleanly to your clipboard.", new[]{"Ctrl","Shift","C"}, ShortcutSource.Curated, false, false, "gemini","copy","response"),

            // === CHATGPT / CODEX (Cross-OS Parity) ===
            S("gpt.quick_bar", "ChatGPT", "ChatGPT / Codex", "Chats & Navigation", "Open Companion Window (Global)", "Summons the floating ChatGPT companion bar from any Windows app.", new[]{"Alt","Space"}, ShortcutSource.Curated, true, false, "chatgpt","codex","companion","quick"),
            S("gpt.new_chat", "ChatGPT", "ChatGPT / Codex", "Chats & Navigation", "New Chat / Thread", "Starts a fresh ChatGPT or Codex conversation thread.", new[]{"Ctrl","N"}, ShortcutSource.Curated, true, false, "chatgpt","codex","new","chat","thread"),
            S("gpt.search_chats", "ChatGPT", "ChatGPT / Codex", "Chats & Navigation", "Search Chats / Quick Switch", "Fuzzy-searches across past ChatGPT / Codex threads and commands.", new[]{"Ctrl","K"}, ShortcutSource.Curated, true, false, "chatgpt","codex","search","switch","command"),
            S("gpt.toggle_sidebar", "ChatGPT", "ChatGPT / Codex", "Chats & Navigation", "Toggle Sidebar", "Shows or hides the threads sidebar.", new[]{"Ctrl","Shift","S"}, ShortcutSource.Curated, true, false, "chatgpt","codex","sidebar"),
            S("gpt.stop_generating", "ChatGPT", "ChatGPT / Codex", "Chats & Navigation", "Stop Generating Response", "Aborts an active streaming response immediately.", new[]{"Esc"}, ShortcutSource.Curated, true, false, "chatgpt","codex","stop","cancel","abort"),
            S("gpt.shortcuts", "ChatGPT", "ChatGPT / Codex", "Help & Controls", "Show Shortcuts Cheat Sheet", "Opens the app's native shortcuts reference overlay.", new[]{"Ctrl","/"}, ShortcutSource.Curated, false, false, "chatgpt","codex","shortcuts","help"),

            // === WINDOWS TERMINAL + PSREADLINE ===
            S("wt.new_tab", "WindowsTerminal", "Windows Terminal", "Tabs", "New Tab (Default Profile)", "Opens a new PowerShell 7 tab.", new[]{"Ctrl","Shift","T"}, ShortcutSource.Curated, true, false, "tab","new","shell"),
            S("wt.close_pane", "WindowsTerminal", "Windows Terminal", "Panes & Tabs", "Close Active Pane / Tab", "Closes the focused pane or tab.", new[]{"Ctrl","Shift","W"}, ShortcutSource.Curated, true, false, "close","pane","tab"),
            S("wt.split_auto", "WindowsTerminal", "Windows Terminal", "Panes & Tabs", "Duplicate Pane (Auto Split)", "Splits the current pane automatically along the longer axis (synced from settings.json).", new[]{"Alt","Shift","D"}, ShortcutSource.LiveConfig, true, false, "split","pane","duplicate"),
            S("wt.split_vert", "WindowsTerminal", "Windows Terminal", "Panes & Tabs", "Split Pane Vertically", "Splits current terminal vertically side-by-side.", new[]{"Alt","Shift","+"}, ShortcutSource.Curated, false, false, "split","vertical","pane"),
            S("wt.split_horiz", "WindowsTerminal", "Windows Terminal", "Panes & Tabs", "Split Pane Horizontally", "Splits current terminal horizontally top/bottom.", new[]{"Alt","Shift","-"}, ShortcutSource.Curated, false, false, "split","horizontal","pane"),
            S("wt.focus_pane", "WindowsTerminal", "Windows Terminal", "Panes & Tabs", "Move Focus Between Panes", "Moves keyboard focus to the adjacent split pane.", new[]{"Alt","←","/","→"}, ShortcutSource.Curated, true, false, "focus","pane","navigate"),
            S("wt.resize_pane", "WindowsTerminal", "Windows Terminal", "Panes & Tabs", "Resize Split Pane", "Expands or shrinks the active split pane.", new[]{"Alt","Shift","←","/","→"}, ShortcutSource.Curated, false, false, "resize","pane"),
            S("wt.command_palette", "WindowsTerminal", "Windows Terminal", "Navigation", "Command Palette", "Opens Windows Terminal searchable command palette.", new[]{"Ctrl","Shift","P"}, ShortcutSource.Curated, true, false, "palette","commands"),
            S("wt.find", "WindowsTerminal", "Windows Terminal", "Navigation", "Find in Scrollback", "Searches terminal output history.", new[]{"Ctrl","Shift","F"}, ShortcutSource.Curated, true, false, "find","search","scrollback"),
            S("wt.history_search", "WindowsTerminal", "Windows Terminal", "PSReadLine Speed", "Reverse Search Shell History", "Incremental reverse search through past PowerShell / bash commands (press Ctrl+R again to step older).", new[]{"Ctrl","R"}, ShortcutSource.Curated, true, false, "history","search","pwsh","readline","terminal"),
            S("wt.clear_screen", "WindowsTerminal", "Windows Terminal", "PSReadLine Speed", "Clear Terminal Viewport", "Clears the visible terminal viewport cleanly without losing prompt state.", new[]{"Ctrl","L"}, ShortcutSource.Curated, true, false, "clear","clean","screen","pwsh"),
            S("wt.history_prefix", "WindowsTerminal", "Windows Terminal", "PSReadLine Speed", "Search History Matching Prefix", "Cycles previous commands starting with the text already typed on the current prompt line.", new[]{"F8"}, ShortcutSource.Curated, false, false, "history","prefix","pwsh","readline"),
            S("wt.last_arg", "WindowsTerminal", "Windows Terminal", "PSReadLine Speed", "Insert Last Argument from Previous Command", "Pastes the final argument from the previous shell command (repeat Alt+. to step older).", new[]{"Alt","."}, ShortcutSource.Curated, false, false, "argument","yank","last","pwsh","readline"),
            S("wt.settings", "WindowsTerminal", "Windows Terminal", "Settings", "Open Settings UI / JSON", "Opens Windows Terminal Settings (Ctrl+Shift+, opens raw settings.json).", new[]{"Ctrl",","}, ShortcutSource.Curated, false, false, "settings","json"),
            S("wt.fullscreen", "WindowsTerminal", "Windows Terminal", "View", "Toggle Fullscreen", "Enters or exits fullscreen terminal mode.", new[]{"Alt","Enter"}, ShortcutSource.Curated, false, false, "fullscreen","focus"),
            S("wt.quake", "WindowsTerminal", "Windows Terminal", "View", "Toggle Quake Drop-Down Window", "Summons/hides global Quake-style terminal window.", new[]{"Win","`"}, ShortcutSource.Curated, false, true, "quake","dropdown","terminal"),

            // === VS CODE / VISUAL STUDIO ===
            S("vsc.palette", "Code", "VS Code / Visual Studio", "Navigation", "Command Palette", "Opens all editor commands.", new[]{"Ctrl","Shift","P"}, ShortcutSource.Curated, true, false, "palette","commands"),
            S("vsc.quick_open", "Code", "VS Code / Visual Studio", "Navigation", "Quick Open File", "Fuzzy-opens workspace files.", new[]{"Ctrl","P"}, ShortcutSource.Curated, true, false, "open","file"),
            S("vsc.symbol", "Code", "VS Code / Visual Studio", "Navigation", "Go to Symbol in File", "Jumps directly to any class/method in the current file.", new[]{"Ctrl","Shift","O"}, ShortcutSource.Curated, true, false, "symbol","outline","method"),
            S("vsc.multi_cursor", "Code", "VS Code / Visual Studio", "Editing", "Select Next Occurrence (Multi-Cursor)", "Adds another cursor at the next matching token.", new[]{"Ctrl","D"}, ShortcutSource.Curated, true, false, "cursor","select","multi"),
            S("vsc.move_line", "Code", "VS Code / Visual Studio", "Editing", "Move Line Up / Down", "Shifts current line or selection up/down cleanly.", new[]{"Alt","↑","/","↓"}, ShortcutSource.Curated, true, false, "move","line"),
            S("vsc.comment", "Code", "VS Code / Visual Studio", "Editing", "Toggle Line Comment", "Comments or uncomments selected lines.", new[]{"Ctrl","/"}, ShortcutSource.Curated, true, false, "comment"),
            S("vsc.rename", "Code", "VS Code / Visual Studio", "Refactor", "Rename Symbol Across Project", "Semantic LSP rename across all references.", new[]{"F2"}, ShortcutSource.Curated, true, false, "rename","refactor"),
            S("vsc.def", "Code", "VS Code / Visual Studio", "Navigation", "Go to Definition", "Jumps to symbol definition.", new[]{"F12"}, ShortcutSource.Curated, true, false, "definition","jump"),
            S("vsc.quick_fix", "Code", "VS Code / Visual Studio", "Refactor", "Quick Fix / Code Actions", "Shows lightbulb refactors, imports & fixes.", new[]{"Ctrl","."}, ShortcutSource.Curated, true, false, "fix","refactor","import"),

            // === GOOGLE CHROME ===
            S("chr.new_tab", "chrome", "Google Chrome", "Tabs", "New Tab", "Opens a new browser tab and focuses the address bar.", new[]{"Ctrl","T"}, ShortcutSource.Curated, true, false, "tab","new"),
            S("chr.close_tab", "chrome", "Google Chrome", "Tabs", "Close Current Tab", "Closes the focused tab.", new[]{"Ctrl","W"}, ShortcutSource.Curated, true, false, "close","tab"),
            S("chr.reopen_tab", "chrome", "Google Chrome", "Tabs", "Reopen Last Closed Tab", "Restores recently closed tabs in order.", new[]{"Ctrl","Shift","T"}, ShortcutSource.Curated, true, false, "reopen","undo","tab"),
            S("chr.tab_search", "chrome", "Google Chrome", "Tabs", "Fuzzy Tab Search", "Searches across all open & recently closed tabs across all windows.", new[]{"Ctrl","Shift","A"}, ShortcutSource.Curated, true, false, "search","tabs","find"),
            S("chr.omnibox", "chrome", "Google Chrome", "Navigation", "Focus Address Bar (Omnibox)", "Highlights the URL bar for instant navigation or search.", new[]{"Ctrl","L"}, ShortcutSource.Curated, true, false, "url","address","omnibox"),
            S("chr.cycle_tab", "chrome", "Google Chrome", "Tabs", "Next / Previous Tab", "Cycles forward or backward through open tabs.", new[]{"Ctrl","Tab","/","Ctrl","Shift","Tab"}, ShortcutSource.Curated, true, false, "next","previous","tab"),
            S("chr.jump_tab", "chrome", "Google Chrome", "Tabs", "Jump to Tab 1–8 (9 = Last)", "Switches directly to tab position 1–8 or the final tab.", new[]{"Ctrl","1–9"}, ShortcutSource.Curated, false, false, "jump","tab"),
            S("chr.back_fwd", "chrome", "Google Chrome", "Navigation", "Navigate Back / Forward", "Moves back or forward in page history.", new[]{"Alt","←","/","→"}, ShortcutSource.Curated, true, false, "back","forward","history"),
            S("chr.find", "chrome", "Google Chrome", "Navigation", "Find on Page", "Opens Find bar (Ctrl+F), next match (Enter / F3), previous match (Shift+Enter).", new[]{"Ctrl","F"}, ShortcutSource.Curated, true, false, "find","search page","match"),
            S("chr.hard_reload", "chrome", "Google Chrome", "Navigation", "Hard Reload (Bypass Cache)", "Reloads page ignoring cached assets (Ctrl+R normal reload).", new[]{"Ctrl","Shift","R"}, ShortcutSource.Curated, true, false, "reload","refresh","cache"),
            S("chr.history_downloads", "chrome", "Google Chrome", "Navigation", "Full History / Downloads", "Opens Full History (Ctrl+H) or Downloads Manager (Ctrl+J).", new[]{"Ctrl","H","/","Ctrl","J"}, ShortcutSource.Curated, false, false, "history","downloads"),
            S("chr.devtools", "chrome", "Google Chrome", "Developer", "Open Chrome DevTools", "Opens Inspector / Console / Network panel (Ctrl+Shift+C element picker).", new[]{"Ctrl","Shift","I"}, ShortcutSource.Curated, true, false, "devtools","inspect","console"),
            S("chr.incognito", "chrome", "Google Chrome", "Windows", "New Incognito Window", "Opens a private browsing window.", new[]{"Ctrl","Shift","N"}, ShortcutSource.Curated, false, false, "incognito","private"),
            S("chr.bookmarks_bar", "chrome", "Google Chrome", "View", "Toggle Bookmarks Bar", "Shows or hides the bookmarks bar.", new[]{"Ctrl","Shift","B"}, ShortcutSource.Curated, false, false, "bookmarks","bar"),
            S("chr.task_manager", "chrome", "Google Chrome", "Developer", "Chrome Task Manager", "Shows per-tab RAM & CPU usage.", new[]{"Shift","Esc"}, ShortcutSource.Curated, false, false, "task","memory","cpu"),
            S("chr.fullscreen", "chrome", "Google Chrome", "View", "Toggle Fullscreen Immersion", "Hides Chrome toolbar & taskbar for pure OLED viewing.", new[]{"F11"}, ShortcutSource.Curated, false, false, "fullscreen","oled","hide"),
            S("chr.claude_panel", "chrome", "Google Chrome", "Chrome Extensions", "Claude Extension: Toggle Side Panel", "Opens/closes Claude browser side panel (note: overrides default Omnibox Ctrl+E).", new[]{"Ctrl","E"}, ShortcutSource.LiveConfig, true, false, "claude","ai","side panel"),

            // === FILE EXPLORER ===
            S("exp.new_tab", "explorer", "File Explorer", "Tabs", "New Explorer Tab", "Opens a new tab inside Windows 11 File Explorer.", new[]{"Ctrl","T"}, ShortcutSource.Curated, true, false, "tab","new"),
            S("exp.close_tab", "explorer", "File Explorer", "Tabs", "Close Explorer Tab", "Closes current File Explorer tab.", new[]{"Ctrl","W"}, ShortcutSource.Curated, true, false, "close","tab"),
            S("exp.address", "explorer", "File Explorer", "Navigation", "Focus Path / Address Bar", "Selects current folder path to type or copy a path directly.", new[]{"Alt","D"}, ShortcutSource.Curated, true, false, "path","address","location"),
            S("exp.up_folder", "explorer", "File Explorer", "Navigation", "Go Up One Folder", "Navigates to the parent directory.", new[]{"Alt","↑"}, ShortcutSource.Curated, true, false, "up","parent","folder"),
            S("exp.back_fwd", "explorer", "File Explorer", "Navigation", "Navigate Back / Forward", "Moves through folder visit history.", new[]{"Alt","←","/","→"}, ShortcutSource.Curated, true, false, "back","forward"),
            S("exp.new_folder", "explorer", "File Explorer", "File Operations", "Create New Folder", "Instantly creates a new folder ready for naming.", new[]{"Ctrl","Shift","N"}, ShortcutSource.Curated, true, false, "new","folder","mkdir"),
            S("exp.rename", "explorer", "File Explorer", "File Operations", "Rename Selected File", "Enters inline rename mode.", new[]{"F2"}, ShortcutSource.Curated, true, false, "rename"),
            S("exp.copy_path", "explorer", "File Explorer", "File Operations", "Copy File Path to Clipboard", "Copies the full quoted path of selected files.", new[]{"Ctrl","Shift","C"}, ShortcutSource.Curated, true, false, "copy","path"),
            S("exp.properties", "explorer", "File Explorer", "File Operations", "Open File Properties", "Shows size, permissions & metadata dialog.", new[]{"Alt","Enter"}, ShortcutSource.Curated, false, false, "properties","info"),
            S("exp.perm_delete", "explorer", "File Explorer", "File Operations", "Permanent Delete (Skip Recycle Bin)", "Deletes selected items immediately without Recycle Bin.", new[]{"Shift","Del"}, ShortcutSource.Curated, false, false, "delete","permanent"),
            S("exp.peek", "explorer", "File Explorer", "Preview", "PowerToys Peek (Quick Look)", "Instant Quick-Look preview of images, code, PDFs & folders.", new[]{"Ctrl","Space"}, ShortcutSource.PowerToys, true, false, "peek","preview","quick look"),

            // === BEEPER DESKTOP (Cross-OS Parity) ===
            S("beep.quick_connect", "Beeper", "Beeper Desktop", "Navigation & Search", "Quick Switcher / Search Chats", "Instantly jumps to any conversation across Matrix, RCS/SMS, Signal, WhatsApp & iMessage.", new[]{"Ctrl","K"}, ShortcutSource.Curated, true, false, "search","switch chat","quick connect","beeper"),
            S("beep.archive", "Beeper", "Beeper Desktop", "Inbox Triage", "Archive Chat & Mark Read", "Archives the current thread cleanly out of your Inbox (Ctrl+Shift+E archives all read chats).", new[]{"Ctrl","E"}, ShortcutSource.Curated, true, false, "archive","done","triage","inbox zero"),
            S("beep.toggle_archive_view", "Beeper", "Beeper Desktop", "Inbox Triage", "Toggle Inbox ↔ Archive View", "Flips between your active Inbox and archived conversations.", new[]{"Ctrl",";"}, ShortcutSource.Curated, true, false, "inbox","archive","toggle"),
            S("beep.jump_unread", "Beeper", "Beeper Desktop", "Navigation & Search", "Jump to Next Unread Chat", "Teleports directly to the most recent unread message thread.", new[]{"Ctrl","U"}, ShortcutSource.Curated, true, false, "unread","next","jump"),
            S("beep.nav_chats", "Beeper", "Beeper Desktop", "Navigation & Search", "Previous / Next Chat in List", "Moves up or down through your chat list from the keyboard.", new[]{"Ctrl","Alt","↑","/","↓"}, ShortcutSource.Curated, true, false, "next chat","previous chat","switch"),
            S("beep.sidebar", "Beeper", "Beeper Desktop", "Layout & Help", "Toggle Left Sidebar", "Collapses or expands the networks/spaces sidebar.", new[]{"Ctrl","S"}, ShortcutSource.Curated, false, false, "sidebar","collapse"),
            S("beep.shortcuts", "Beeper", "Beeper Desktop", "Layout & Help", "Open Beeper Shortcuts Dialog", "Displays all Beeper Desktop keyboard bindings and lets you remap them.", new[]{"Ctrl","/"}, ShortcutSource.Curated, false, false, "shortcuts","help"),

            // === FASTMAIL (Cross-OS Parity) ===
            S("fm.compose", "fastmail", "Fastmail", "Compose & Reply", "Compose New Email", "Opens a new email composer immediately.", new[]{"C"}, ShortcutSource.Curated, true, false, "compose","new email","write"),
            S("fm.send", "fastmail", "Fastmail", "Compose & Reply", "Send Message", "Sends the currently open draft email.", new[]{"Ctrl","Enter"}, ShortcutSource.Curated, true, false, "send","email"),
            S("fm.reply_all_fwd", "fastmail", "Fastmail", "Compose & Reply", "Reply / Reply All / Forward", "R replies to sender, A replies to all recipients, F forwards the message.", new[]{"R","/","A","/","F"}, ShortcutSource.Curated, true, false, "reply","forward","respond"),
            S("fm.nav_threads", "fastmail", "Fastmail", "Inbox Triage", "Next / Previous Thread", "Moves selection down (J) or up (K) through your mail list without touching the mouse.", new[]{"J","/","K"}, ShortcutSource.Curated, true, false, "next","previous","navigate","threads"),
            S("fm.archive", "fastmail", "Fastmail", "Inbox Triage", "Archive Thread", "Archives the selected email conversation out of your Inbox (E or Y).", new[]{"E","/","Y"}, ShortcutSource.Curated, true, false, "archive","done","inbox zero"),
            S("fm.snooze", "fastmail", "Fastmail", "Inbox Triage", "Snooze Conversation", "Opens the Snooze picker to bring this thread back later.", new[]{"B"}, ShortcutSource.Curated, false, false, "snooze","later","remind"),
            S("fm.move", "fastmail", "Fastmail", "Inbox Triage", "Move / Label Thread", "Opens the folder/label fuzzy picker to file the email immediately.", new[]{"M"}, ShortcutSource.Curated, true, false, "move","label","folder"),
            S("fm.delete", "fastmail", "Fastmail", "Inbox Triage", "Delete / Trash Email", "Moves the selected conversation to Trash (# or Backspace).", new[]{"#"}, ShortcutSource.Curated, false, false, "delete","trash"),
            S("fm.search", "fastmail", "Fastmail", "Navigation", "Focus Mail Search", "Jumps cursor straight into the Fastmail search box.", new[]{"/"}, ShortcutSource.Curated, true, false, "search","find"),
            S("fm.undo", "fastmail", "Fastmail", "Inbox Triage", "Undo Last Mail Action", "Instantly reverses your last archive, delete, or move action.", new[]{"Z"}, ShortcutSource.Curated, false, false, "undo"),
            S("fm.goto_views", "fastmail", "Fastmail", "Navigation", "Jump to Mail / Calendar / Contacts / Settings", "Press Shift+G then M (Mail), C (Calendar), A (Contacts), N (Notes), or S (Settings).", new[]{"Shift","G","then","M"}, ShortcutSource.Curated, false, false, "go to","calendar","contacts","settings"),

            // === 1PASSWORD 8 ===
            S("1p.quick_access", "1Password", "1Password 8", "Global", "Open 1Password Quick Access", "Global spotlight search for logins, passkeys, 2FA OTPs & notes.", new[]{"Ctrl","Shift","Space"}, ShortcutSource.LiveConfig, true, true, "1password","password","otp","quick access"),
            S("1p.autofill", "1Password", "1Password 8", "Browser", "Autofill Current Page (1Password Ext)", "Fills login credentials or opens 1Password popup in Chrome.", new[]{"Ctrl","Shift","X"}, ShortcutSource.LiveConfig, true, false, "1password","autofill","login"),
            S("1p.lock", "1Password", "1Password 8", "Security", "Lock 1Password Vault", "Immediately locks 1Password desktop/extension.", new[]{"Ctrl","Shift","L"}, ShortcutSource.Curated, true, false, "1password","lock"),
            S("1p.copy_pass", "1Password", "1Password 8", "Items", "Copy Password", "Copies password of the selected item.", new[]{"Ctrl","Shift","C"}, ShortcutSource.Curated, false, false, "copy","password"),
            S("1p.copy_otp", "1Password", "1Password 8", "Items", "Copy One-Time Password (TOTP)", "Copies live 6-digit 2FA code.", new[]{"Ctrl","Alt","C"}, ShortcutSource.Curated, false, false, "otp","2fa","totp"),

            // === YAZI FILE MANAGER (Cross-OS Parity) ===
            S("yazi.nav", "yazi", "Yazi", "Navigation", "Vim Navigation (Parent / Down / Up / Enter)", "H goes to parent directory, J/K moves down/up, L enters folder or opens file.", new[]{"H","/","J","/","K","/","L"}, ShortcutSource.Curated, true, false, "vim","navigate","directory","yazi"),
            S("yazi.select_yank_paste", "yazi", "Yazi", "File Operations", "Select / Copy / Cut / Paste", "Space toggles selection (V for visual range), Y copies, X cuts, P pastes.", new[]{"Space","/","Y","/","X","/","P"}, ShortcutSource.Curated, true, false, "copy","cut","paste","select","yank"),
            S("yazi.create_rename_trash", "yazi", "Yazi", "File Operations", "Create / Rename / Trash", "A creates file or folder (end with /), R renames, D moves to Recycle Bin, Shift+D permanently deletes.", new[]{"A","/","R","/","D"}, ShortcutSource.Curated, true, false, "create","rename","delete","trash"),
            S("yazi.search_filter", "yazi", "Yazi", "Search & Tabs", "Filter / Search / Toggle Hidden", "F filters live as you type, / searches, . toggles hidden dotfiles, ~ opens Yazi help.", new[]{"F","/",".","/","~"}, ShortcutSource.Curated, true, false, "filter","search","hidden","help"),

            // === YOUTUBE MUSIC / YOUTUBE (Cross-OS Parity) ===
            S("yt.play_pause", "youtube", "YouTube Music", "Playback", "Play / Pause", "Toggles audio/video playback immediately (Space or K).", new[]{"Space","/","K"}, ShortcutSource.Curated, true, false, "play","pause","music","youtube"),
            S("yt.next_prev_track", "youtube", "YouTube Music", "Playback", "Next / Previous Track (or Seek ±10s)", "Skips track (Shift+N / Shift+P) or seeks ±10s (J / L) in YouTube & YouTube Music.", new[]{"J","/","L"}, ShortcutSource.Curated, true, false, "next","previous","skip","seek","track"),
            S("yt.mute_search", "youtube", "YouTube Music", "Controls", "Mute / Search / Fullscreen", "M mutes audio, / focuses search, F toggles fullscreen, C toggles captions.", new[]{"M","or","/","or","F"}, ShortcutSource.Curated, true, false, "mute","search","fullscreen","captions"),

            // === BLENDER 5.3 ===
            S("bl.search", "blender", "Blender 5.3", "Workflow", "Operator Search Menu", "Fuzzy-searches every Blender operator and tool.", new[]{"F3"}, ShortcutSource.Curated, true, false, "search","command"),
            S("bl.transform", "blender", "Blender 5.3", "Modeling", "Grab / Rotate / Scale (G / R / S)", "Press G (move), R (rotate), or S (scale), then X/Y/Z to constrain axis.", new[]{"G","/","R","/","S"}, ShortcutSource.Curated, true, false, "move","rotate","scale"),
            S("bl.edit_mode", "blender", "Blender 5.3", "Modeling", "Toggle Edit / Object Mode", "Switches active mesh between Object and Edit mode.", new[]{"Tab"}, ShortcutSource.Curated, true, false, "edit","mode"),
            S("bl.shading", "blender", "Blender 5.3", "Viewport", "Viewport Shading Pie Menu", "Switches Wireframe / Solid / Material Preview / Rendered.", new[]{"Z"}, ShortcutSource.Curated, true, false, "shading","render","wireframe"),
            S("bl.add", "blender", "Blender 5.3", "Modeling", "Add Mesh / Object Menu", "Inserts primitives, lights, cameras & nodes.", new[]{"Shift","A"}, ShortcutSource.Curated, true, false, "add","mesh","create"),
            S("bl.render", "blender", "Blender 5.3", "Rendering", "Render Current Frame", "Starts GPU OptiX/Cycles render of active camera.", new[]{"F12"}, ShortcutSource.Curated, false, false, "render","optix"),

            // === GIMP / PAINT.NET ===
            S("img.new_layer", "gimp", "GIMP / Paint.NET", "Layers", "New Layer", "Adds a new transparent layer above active layer.", new[]{"Ctrl","Shift","N"}, ShortcutSource.Curated, true, false, "layer","new"),
            S("img.export", "gimp", "GIMP / Paint.NET", "File", "Export Image", "Exports flattened PNG/WebP/JPEG.", new[]{"Ctrl","Shift","E"}, ShortcutSource.Curated, true, false, "export","save"),
            S("img.deselect", "gimp", "GIMP / Paint.NET", "Selection", "Select None / Deselect", "Clears active pixel selection.", new[]{"Ctrl","Shift","A"}, ShortcutSource.Curated, true, false, "deselect","selection"),
            S("img.brush_size", "gimp", "GIMP / Paint.NET", "Tools", "Decrease / Increase Brush Size", "Adjusts active brush diameter smoothly.", new[]{"[","/","]"}, ShortcutSource.Curated, true, false, "brush","size"),

            // === GAMING / STEAM / APOLLO / MOONLIGHT ===
            S("gam.steam_overlay", "steam", "Gaming / Steam / Apollo / Moonlight", "Steam", "Toggle Steam In-Game Overlay", "Opens Steam friends, guides, performance & browser in-game.", new[]{"Shift","Tab"}, ShortcutSource.Curated, true, false, "steam","overlay","game"),
            S("gam.steam_shot", "steam", "Gaming / Steam / Apollo / Moonlight", "Steam", "Capture Steam Screenshot", "Saves an in-game Steam screenshot.", new[]{"F12"}, ShortcutSource.Curated, false, false, "screenshot","steam"),
            S("gam.apollo_quit", "steam", "Gaming / Steam / Apollo / Moonlight", "Apollo / Moonlight / Sunshine", "Exit Remote Stream Session", "Disconnects active Moonlight/Artemis remote desktop session cleanly.", new[]{"Ctrl","Alt","Shift","Q"}, ShortcutSource.Curated, true, false, "apollo","sunshine","moonlight","artemis","stream","quit"),
            S("gam.moonlight_stats", "steam", "Gaming / Steam / Apollo / Moonlight", "Apollo / Moonlight / Sunshine", "Toggle Moonlight Performance Stats HUD", "Shows live HEVC/AV1 bitrate, decode latency, FPS & frame drops overlay.", new[]{"Ctrl","Alt","Shift","S"}, ShortcutSource.Curated, true, false, "moonlight","stats","fps","latency","stream"),
            S("gam.moonlight_mouse", "steam", "Gaming / Steam / Apollo / Moonlight", "Apollo / Moonlight / Sunshine", "Toggle Mouse Capture (Local ↔ Remote)", "Releases or recaptures mouse cursor inside Moonlight remote streaming window.", new[]{"Ctrl","Alt","Shift","Z"}, ShortcutSource.Curated, false, false, "moonlight","mouse","capture","release"),
            S("gam.moonlight_fullscreen", "steam", "Gaming / Steam / Apollo / Moonlight", "Apollo / Moonlight / Sunshine", "Toggle Moonlight Fullscreen / Windowed", "Switches Moonlight stream between borderless fullscreen and windowed mode.", new[]{"Ctrl","Alt","Shift","X"}, ShortcutSource.Curated, false, false, "moonlight","fullscreen","window")
        };
        return list;
    }

    public static readonly List<GuidedTour> GuidedTours = new()
    {
        new("tour.spacewin", "SpaceWin Automatic Tiling Mastery",
            "Focus and swap tiles with Alt+H/J/K/L, float & remember rules, flip split axes, resize, balance & switch Dwindle ↔ Columns.",
            "⊞", "#38D9F5",
            new() { "sw.focus_left", "sw.focus_right", "sw.move_left", "sw.move_right", "sw.float", "sw.float_remember", "sw.fullscreen", "sw.flip_axis", "sw.resize_grow", "sw.balance", "sw.layout_toggle", "sw.toggle_pause" }),

        new("tour.antigravity", "Antigravity Speed Mastery",
            "Switch conversations, search files & workspaces, toggle side panels, quote code & summon terminals hands-free.",
            "⚛", "#699BFF",
            new() { "agy.prev_next_conversation", "agy.search_conversations", "agy.new_conversation", "agy.toggle_sidebar", "agy.toggle_side_panel", "agy.focus_or_quote", "agy.search_files", "agy.command_palette", "agy.search_projects", "agy.toggle_terminal", "agy.close_tab", "agy.pin_conversation" }),

        new("tour.windows_power", "Windows 11 Power, Snap & Virtual Desktops",
            "Lock, sleep displays, switch Virtual Desktops, toggle HDR, clipboard history, Snipping Tool & Task Manager.",
            "⊞", "#66B8FF",
            new() { "win.lock", "sys.display_off", "win.virtual_desktop_switch", "win.task_view", "win.snap_layouts", "win.move_monitor", "win.clipboard", "win.snip", "win.hdr_toggle", "win.task_mgr", "win.quick_link", "win.text_delete_word" }),

        new("tour.sovereign_stack", "Desktop Hardware Stack (Beam · DeskLux · Pixel · WarpKM · Hex)",
            "Master your cross-OS hardware & companion suite: Sonos Beam, Multi-Display DeskLux, PixelWin, WarpKM KVM, Hex STT & laptop controls.",
            "⚡", "#FFB84D",
            new() { "beam.toggle_flyout", "dl.toggle_flyout", "dl.step_down", "dl.step_up", "px.toggle_flyout", "wkm.toggle_flyout", "wkm.panic", "hex.dictate", "hex.paste_last", "ray.open", "legion.power", "sys.display_off" }),

        new("tour.powertoys_raycast", "PowerToys FancyZones, Peek & Raycast",
            "Layout zones, cycle stacked windows, Quick-Look preview in Explorer, LightSwitch dark/light mode & Raycast.",
            "✦", "#B57BFF",
            new() { "pt.fancyzones_editor", "pt.fancyzones_next_tab", "pt.fancyzones_prev_tab", "pt.peek", "pt.lightswitch", "ray.open", "ray.actions", "win.snap_left" }),

        new("tour.chrome_power", "Chrome Power Browsing & Extensions",
            "Tab Search, Omnibox, DevTools, reopen closed tabs, 1Password autofill, Claude side panel & hard reload.",
            "🌐", "#5CA8FF",
            new() { "chr.tab_search", "chr.omnibox", "chr.new_tab", "chr.close_tab", "chr.reopen_tab", "chr.cycle_tab", "chr.back_fwd", "chr.hard_reload", "chr.devtools", "1p.autofill", "chr.claude_panel" }),

        new("tour.explorer_terminal", "Explorer + Windows Terminal Zero-Mouse Flow",
            "Jump folders, copy paths, Quick-Look with Peek, split terminal panes, navigate splits & search scrollback.",
            ">_", "#7AA2F7",
            new() { "exp.new_tab", "exp.address", "exp.up_folder", "exp.new_folder", "exp.copy_path", "exp.rename", "exp.peek", "wt.new_tab", "wt.split_auto", "wt.focus_pane", "wt.find", "wt.command_palette" }),

        new("tour.inbox_zero", "Beeper & Fastmail Keyboard Inbox",
            "Blast through messages and email with single-key triage, Quick Switcher, archive, snooze & unread jumps.",
            "✉", "#5E8BFF",
            new() { "beep.quick_connect", "beep.archive", "beep.toggle_archive_view", "beep.jump_unread", "beep.nav_chats", "fm.compose", "fm.send", "fm.nav_threads", "fm.archive", "fm.snooze", "fm.move", "fm.search" }),

        new("tour.keysight_q12", "KeySightWin & Keychron Q12 HE Mastery",
            "Summon Context HUD, Hold-Peek without touching Right Alt, launch Spatial X-Ray, Practice Strip & flash Q12 HE layers.",
            "⌨", "#58F2C8",
            new() { "ks.toggle_hud", "ks.trainer", "ks.xray", "ks.strip", "ks.keychron", "ks.peek_ctrl", "ks.peek_alt" })
    };
}
