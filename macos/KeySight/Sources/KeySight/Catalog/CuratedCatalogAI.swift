import Foundation

public enum CuratedCatalogAI {
    public static let profiles: [AppProfile] = [
        AppProfile(
            id: "com.google.antigravity",
            displayName: "Antigravity",
            shortName: "Antigravity",
            sfSymbol: "atom",
            bundleIDs: ["com.google.antigravity"],
            accentHex: "#699BFF",
            summary: "Antigravity desktop app: conversation switching, side panel, Overview, inline quoting, voice, and integrated terminal."
        ),
        AppProfile(
            id: "com.local.antigravity-cli",
            displayName: "Antigravity CLI (agy)",
            shortName: "AGY CLI",
            sfSymbol: "terminal.fill",
            bundleIDs: ["com.local.antigravity-cli"],
            accentHex: "#54D9FF",
            summary: "Interactive agy terminal UI: mode cycling, subagent jump/approve, Swarm board, artifacts, and /diff navigation."
        ),
        AppProfile(
            id: "com.google.GeminiMacOS",
            displayName: "Gemini",
            shortName: "Gemini",
            sfSymbol: "sparkle",
            bundleIDs: ["com.google.GeminiMacOS"],
            accentHex: "#8AB4FF",
            summary: "Gemini macOS app: global Mini Chat overlay, switching to Antigravity, model cycling, and recent chats 1–9."
        ),
        AppProfile(
            id: "com.anthropic.claudefordesktop",
            displayName: "Claude Desktop",
            shortName: "Claude",
            sfSymbol: "bubble.left.and.text.bubble.right.fill",
            bundleIDs: ["com.anthropic.claudefordesktop", "com.local.claude-code"],
            accentHex: "#E89B6C",
            summary: "Claude Desktop & Claude Code panes: Quick Entry, session switching, diff/files/terminal splits, and command palette."
        ),
        AppProfile(
            id: "com.openai.codex",
            displayName: "ChatGPT / Codex",
            shortName: "ChatGPT",
            sfSymbol: "ellipsis.message.fill",
            bundleIDs: ["com.openai.codex", "com.openai.chat", "com.local.codex-cli"],
            accentHex: "#4BD8A5",
            summary: "ChatGPT / Codex macOS app: quick bar, search chats, temporary chats, sidebar, and generation control."
        ),
        AppProfile(
            id: "com.anysphere.sand",
            displayName: "Grok Bot",
            shortName: "Grok Bot",
            sfSymbol: "bolt.circle.fill",
            bundleIDs: ["com.anysphere.sand", "com.local.grok-cli"],
            accentHex: "#D2D7E2",
            summary: "Grok Bot desktop & CLI controls."
        ),
        AppProfile(
            id: "com.t3tools.t3code",
            displayName: "T3 Code",
            shortName: "T3 Code",
            sfSymbol: "chevron.left.forwardslash.chevron.right",
            bundleIDs: ["com.t3tools.t3code"],
            accentHex: "#A68BFF",
            summary: "T3 Code multi-agent coding interface."
        )
    ]

    public static let shortcuts: [ShortcutItem] = [
        // ═══════════════════════════════════════════════════════════════════
        // ANTIGRAVITY APP (com.google.antigravity)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "agy.prev_next_conversation",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Conversations & Sidebar",
            title: "Switch Previous / Next Conversation",
            description: "Steps up or down through conversations in the left sidebar without touching the mouse.",
            tokens: ["⌥", "↑", "/", "↓"],
            source: .curated,
            essential: true,
            keywords: ["switch", "conversation", "chat", "next", "previous", "sidebar", "antigravity"]
        ),
        ShortcutItem(
            id: "agy.search_conversations",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Search & Palettes",
            title: "Search & Switch Conversations",
            description: "Opens the Conversation Picker to fuzzy-jump across titles, projects, prompts, and responses.",
            tokens: ["⌘", "K"],
            source: .curated,
            essential: true,
            keywords: ["search", "switch", "conversation", "picker", "jump", "find chat"]
        ),
        ShortcutItem(
            id: "agy.search_files",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Search & Palettes",
            title: "Quick Open File",
            description: "Searches workspace files by name/path and opens them directly in the side panel.",
            tokens: ["⌘", "P"],
            source: .curated,
            essential: true,
            keywords: ["file", "open", "quick open", "search"]
        ),
        ShortcutItem(
            id: "agy.command_palette",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Search & Palettes",
            title: "Command Palette",
            description: "Lists and runs any available Antigravity command for the active view.",
            tokens: ["⌘", "⇧", "P"],
            source: .curated,
            essential: true,
            keywords: ["command", "palette", "actions"]
        ),
        ShortcutItem(
            id: "agy.search_projects",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Search & Palettes",
            title: "Switch / Search Projects",
            description: "Jumps to any project workspace to start a new conversation there, or chooses Outside of Project.",
            tokens: ["⌘", "⇧", "K"],
            source: .curated,
            essential: true,
            keywords: ["project", "workspace", "switch"]
        ),
        ShortcutItem(
            id: "agy.find",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Search & Palettes",
            title: "Find in Conversation / File / Browser",
            description: "Opens Find bar inside the focused chat, file, diff, artifact, or built-in browser (Enter / ⇧Enter steps matches).",
            tokens: ["⌘", "F"],
            source: .curated,
            essential: true,
            keywords: ["find", "search", "match"]
        ),
        ShortcutItem(
            id: "agy.new_conversation",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Conversations & Sidebar",
            title: "New Conversation",
            description: "Starts a fresh conversation (on Home, toggles between your last project and standalone).",
            tokens: ["⌘", "N"],
            source: .curated,
            essential: true,
            keywords: ["new", "chat", "conversation", "start"]
        ),
        ShortcutItem(
            id: "agy.toggle_sidebar",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Conversations & Sidebar",
            title: "Toggle Left Sidebar",
            description: "Shows or hides the left conversations, projects, and plugins sidebar.",
            tokens: ["⌘", "B"],
            source: .curated,
            essential: true,
            keywords: ["sidebar", "left", "collapse", "hide"]
        ),
        ShortcutItem(
            id: "agy.move_conversation",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Conversations & Sidebar",
            title: "Reorder Conversation Up / Down",
            description: "Moves the active conversation up or down in the sidebar, including into or out of Pinned.",
            tokens: ["⌥", "⇧", "↑", "/", "↓"],
            source: .curated,
            keywords: ["move", "reorder", "conversation", "sidebar"]
        ),
        ShortcutItem(
            id: "agy.pin_conversation",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Conversations & Sidebar",
            title: "Pin / Unpin Conversation",
            description: "Pins or unpins the active conversation at the top of the sidebar.",
            tokens: ["⌥", "⌘", "P"],
            source: .curated,
            keywords: ["pin", "favorite", "conversation"]
        ),
        ShortcutItem(
            id: "agy.archive_conversation",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Conversations & Sidebar",
            title: "Archive Conversation",
            description: "Archives the current conversation cleanly and returns to the Home view.",
            tokens: ["⌥", "⌘", "A"],
            source: .curated,
            keywords: ["archive", "clean", "done", "conversation"]
        ),
        ShortcutItem(
            id: "agy.split_right",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Conversations & Sidebar",
            title: "Split Conversation Right",
            description: "Opens a second conversation side-by-side in a horizontal split pane.",
            tokens: ["⌘", "D"],
            source: .curated,
            keywords: ["split", "side by side", "pane"]
        ),
        ShortcutItem(
            id: "agy.split_down",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Conversations & Sidebar",
            title: "Split Conversation Down",
            description: "Stacks a second conversation vertically below the active one.",
            tokens: ["⌘", "⇧", "D"],
            source: .curated,
            keywords: ["split", "vertical", "stack"]
        ),
        ShortcutItem(
            id: "agy.new_window",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Conversations & Sidebar",
            title: "New Antigravity Window",
            description: "Opens an additional standalone Antigravity window.",
            tokens: ["⌘", "⇧", "N"],
            source: .curated,
            keywords: ["new window", "window"]
        ),
        ShortcutItem(
            id: "agy.toggle_side_panel",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Side Panel & Tabs",
            title: "Toggle Right Side Panel",
            description: "Shows or hides the right-hand side panel (files, diffs, artifacts, terminals, and UI plugins).",
            tokens: ["⌘", "⇧", "B"],
            source: .curated,
            essential: true,
            keywords: ["side panel", "right panel", "artifacts", "diffs"]
        ),
        ShortcutItem(
            id: "agy.toggle_overview",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Side Panel & Tabs",
            title: "Toggle Overview Panel",
            description: "Opens or closes the floating Overview panel (Review, Files, Terminal, Plugins, Artifacts).",
            tokens: ["⌥", "⌘", "O"],
            source: .curated,
            essential: true,
            keywords: ["overview", "review", "files", "artifacts"]
        ),
        ShortcutItem(
            id: "agy.new_tab",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Side Panel & Tabs",
            title: "New Side Panel Tab",
            description: "Opens the New Tab launcher to jump to files, Browser, Terminal, or Review tabs.",
            tokens: ["⌘", "T"],
            source: .curated,
            keywords: ["new tab", "launcher", "side panel"]
        ),
        ShortcutItem(
            id: "agy.close_tab",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Side Panel & Tabs",
            title: "Close Side Panel Tab / Dialog",
            description: "Closes the active side panel tab or top modal dialog (closes window if no tabs remain).",
            tokens: ["⌘", "W"],
            source: .curated,
            keywords: ["close", "tab", "dismiss"]
        ),
        ShortcutItem(
            id: "agy.reopen_tab",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Side Panel & Tabs",
            title: "Reopen Last Closed Tab",
            description: "Restores the most recently closed side panel tab at its previous scroll position.",
            tokens: ["⌘", "⇧", "T"],
            source: .curated,
            keywords: ["reopen", "undo close", "tab"]
        ),
        ShortcutItem(
            id: "agy.switch_tabs",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Side Panel & Tabs",
            title: "Next / Previous Side Panel Tab",
            description: "Cycles forward (⌃Tab) or backward (⌃⇧Tab) across open side panel tabs.",
            tokens: ["⌃", "Tab", "/", "⌃", "⇧", "Tab"],
            source: .curated,
            keywords: ["switch tab", "next tab", "previous tab"]
        ),
        ShortcutItem(
            id: "agy.maximize_side_panel",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Side Panel & Tabs",
            title: "Maximize / Restore Side Panel",
            description: "Expands the side panel full-width over the conversation or restores side-by-side split.",
            tokens: ["⌘", "⇧", "M"],
            source: .curated,
            keywords: ["maximize", "expand", "side panel"]
        ),
        ShortcutItem(
            id: "agy.focus_or_quote",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Composer & Review",
            title: "Focus Composer / Quote Selection",
            description: "Focuses the prompt box; if text is selected in chat, file, diff, or browser, quotes it directly into the prompt.",
            tokens: ["⌘", "L"],
            source: .curated,
            essential: true,
            keywords: ["composer", "prompt", "focus", "quote", "input"]
        ),
        ShortcutItem(
            id: "agy.comment_selection",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Composer & Review",
            title: "Add Inline Review Comment",
            description: "With text selected in a file, diff, artifact, or browser tab, attaches an anchored inline comment.",
            tokens: ["C"],
            source: .curated,
            keywords: ["comment", "review", "annotate", "diff"]
        ),
        ShortcutItem(
            id: "agy.paste_plain",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Composer & Review",
            title: "Paste Plain Text",
            description: "Pastes clipboard contents into the composer with rich formatting stripped.",
            tokens: ["⌘", "⇧", "V"],
            source: .curated,
            keywords: ["paste", "plain"]
        ),
        ShortcutItem(
            id: "agy.newline",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Composer & Review",
            title: "Insert Newline Without Sending",
            description: "Inserts a line break in the prompt box and continues bulleted/numbered lists.",
            tokens: ["⇧", "Enter"],
            source: .curated,
            keywords: ["newline", "line break", "composer"]
        ),
        ShortcutItem(
            id: "agy.slash_menu",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Composer & Review",
            title: "Slash Commands Menu",
            description: "Opens power workflows and skills (/plan, /goal, /boost, /swarm, /teamwork, /btw, /shortcuts).",
            tokens: ["/"],
            source: .curated,
            keywords: ["slash", "command", "skill", "workflow"]
        ),
        ShortcutItem(
            id: "agy.at_mentions",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Composer & Review",
            title: "@ Mention Context Chips",
            description: "Attaches files, folders, @rules:, or @conversation: context straight into your prompt.",
            tokens: ["@"],
            source: .curated,
            keywords: ["mention", "attach", "file", "context"]
        ),
        ShortcutItem(
            id: "agy.toggle_terminal",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Terminal & Browser",
            title: "Toggle Integrated Terminal",
            description: "Shows or hides the built-in side-panel terminal (⌘` also toggles embedded terminal).",
            tokens: ["⌘", "J"],
            source: .curated,
            essential: true,
            keywords: ["terminal", "shell", "console"]
        ),
        ShortcutItem(
            id: "agy.split_terminal",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Terminal & Browser",
            title: "Split Terminal Side-by-Side",
            description: "Splits the integrated terminal into side-by-side shell panes.",
            tokens: ["⌘", "\\"],
            source: .curated,
            keywords: ["split", "terminal"]
        ),
        ShortcutItem(
            id: "agy.terminal_btw",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Terminal & Browser",
            title: "Ask /btw About Terminal Output",
            description: "Starts a quick side question about currently selected text in the integrated terminal.",
            tokens: ["⌘", "E"],
            source: .curated,
            keywords: ["btw", "terminal", "question"]
        ),
        ShortcutItem(
            id: "agy.voice_dictate",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Voice & Dictation",
            title: "Start / Stop Voice Dictation",
            description: "Streams live speech-to-text transcription directly into the Antigravity composer.",
            tokens: ["⌃", "M"],
            source: .curated,
            keywords: ["voice", "dictate", "microphone"]
        ),
        ShortcutItem(
            id: "agy.voice_mute_mic",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Voice & Dictation",
            title: "Mute / Unmute Voice Mic",
            description: "Mutes or unmutes your microphone during two-way Gemini Live Voice mode.",
            tokens: ["⌥", "M"],
            source: .curated,
            keywords: ["mute", "mic", "voice"]
        ),
        ShortcutItem(
            id: "agy.voice_mute_speaker",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Voice & Dictation",
            title: "Mute / Unmute Agent Speaker",
            description: "Mutes or unmutes spoken agent audio during Live Voice mode.",
            tokens: ["⌥", "⇧", "M"],
            source: .curated,
            keywords: ["mute", "speaker", "audio", "voice"]
        ),
        ShortcutItem(
            id: "agy.settings",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Settings & Window",
            title: "Open Settings & Shortcuts",
            description: "Opens Antigravity Settings — go to Settings → Shortcuts to inspect or rebind app keys.",
            tokens: ["⌘", ","],
            source: .curated,
            essential: true,
            keywords: ["settings", "shortcuts", "preferences"]
        ),
        ShortcutItem(
            id: "agy.zoom",
            appID: "com.google.antigravity",
            appName: "Antigravity",
            category: "Settings & Window",
            title: "Zoom UI In / Out / Reset",
            description: "Scales the Antigravity interface larger (⌘+), smaller (⌘-), or back to 100% (⌘0).",
            tokens: ["⌘", "+", "/", "-", "/", "0"],
            source: .curated,
            keywords: ["zoom", "font size", "scale"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // ANTIGRAVITY CLI (agy)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "cli.cycle_mode",
            appID: "com.local.antigravity-cli",
            appName: "Antigravity CLI",
            category: "Execution & Flow",
            title: "Cycle Execution Mode",
            description: "Cycles agy execution mode: default → accept-edits → auto → plan inside the prompt box.",
            tokens: ["⇧", "Tab"],
            source: .curated,
            essential: true,
            keywords: ["mode", "auto", "plan", "agy"]
        ),
        ShortcutItem(
            id: "cli.submit_alternate",
            appID: "com.local.antigravity-cli",
            appName: "Antigravity CLI",
            category: "Execution & Flow",
            title: "Submit Alternate (Queue vs Immediate)",
            description: "Sends a prompt using the opposite behavior of your Queued Messages default.",
            tokens: ["⌥", "M"],
            source: .curated,
            essential: true,
            keywords: ["queue", "submit", "steer"]
        ),
        ShortcutItem(
            id: "cli.toggle_trajectory",
            appID: "com.local.antigravity-cli",
            appName: "Antigravity CLI",
            category: "Execution & Flow",
            title: "Expand / Collapse Tool Trajectory",
            description: "Toggles detailed tool calls, reasoning outputs, and workflow phase trees.",
            tokens: ["⌃", "O"],
            source: .curated,
            essential: true,
            keywords: ["trajectory", "expand", "tools", "logs"]
        ),
        ShortcutItem(
            id: "cli.review_artifact",
            appID: "com.local.antigravity-cli",
            appName: "Antigravity CLI",
            category: "Execution & Flow",
            title: "Open Artifact Review Panel",
            description: "Opens the full-screen Artifact Picker to inspect, comment on, approve (⇧A), or reject (⇧R) artifacts.",
            tokens: ["⌃", "R"],
            source: .curated,
            essential: true,
            keywords: ["artifact", "review", "approve"]
        ),
        ShortcutItem(
            id: "cli.tasks",
            appID: "com.local.antigravity-cli",
            appName: "Antigravity CLI",
            category: "Execution & Flow",
            title: "Open Background Tasks (/tasks)",
            description: "Inspects running background commands and dynamic workflows.",
            tokens: ["⌃", "T"],
            source: .curated,
            keywords: ["tasks", "background", "workflows"]
        ),
        ShortcutItem(
            id: "cli.jump_subagent",
            appID: "com.local.antigravity-cli",
            appName: "Antigravity CLI",
            category: "Subagents & Swarms",
            title: "Jump to Waiting Subagent",
            description: "Teleports directly into the next subagent or workflow worker awaiting input or approval.",
            tokens: ["⌥", "J"],
            source: .curated,
            essential: true,
            keywords: ["subagent", "jump", "approval"]
        ),
        ShortcutItem(
            id: "cli.approve_subagent",
            appID: "com.local.antigravity-cli",
            appName: "Antigravity CLI",
            category: "Subagents & Swarms",
            title: "Fast-Approve Pending Subagent",
            description: "Approves the pending subagent action in place without switching panes.",
            tokens: ["⌃", "K"],
            source: .curated,
            essential: true,
            keywords: ["subagent", "approve", "fast"]
        ),
        ShortcutItem(
            id: "cli.swarm_board",
            appID: "com.local.antigravity-cli",
            appName: "Antigravity CLI",
            category: "Subagents & Swarms",
            title: "Open Live Swarm Board",
            description: "Opens the full-screen /swarm board (Tab / ⇧Tab cycles Roster, Posts, Message panes).",
            tokens: ["⌥", "S"],
            source: .curated,
            keywords: ["swarm", "board", "agents"]
        ),
        ShortcutItem(
            id: "cli.open_editor",
            appID: "com.local.antigravity-cli",
            appName: "Antigravity CLI",
            category: "Prompt & Voice",
            title: "Edit Prompt in $EDITOR",
            description: "Opens the current prompt or pending shell command in your external editor.",
            tokens: ["⌃", "G"],
            source: .curated,
            essential: true,
            keywords: ["editor", "edit", "prompt"]
        ),
        ShortcutItem(
            id: "cli.paste",
            appID: "com.local.antigravity-cli",
            appName: "Antigravity CLI",
            category: "Prompt & Voice",
            title: "Paste Text or Screenshot",
            description: "Pastes clipboard text or attaches copied screenshots straight into the CLI prompt.",
            tokens: ["⌃", "V"],
            source: .curated,
            keywords: ["paste", "screenshot", "image"]
        ),
        ShortcutItem(
            id: "cli.cancel",
            appID: "com.local.antigravity-cli",
            appName: "Antigravity CLI",
            category: "Prompt & Voice",
            title: "Interrupt Active Generation",
            description: "Cancels the currently streaming agent turn cleanly.",
            tokens: ["Esc"],
            source: .curated,
            essential: true,
            keywords: ["stop", "interrupt", "cancel"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // GEMINI MACOS APP (com.google.GeminiMacOS)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "gem.mini_chat_global",
            appID: "com.google.GeminiMacOS",
            appName: "Gemini",
            category: "Global & Quick Access",
            title: "Open Gemini Mini Chat (Global)",
            description: "Summons the floating Gemini Mini Chat overlay above any app on your Mac.",
            tokens: ["⌥", "Space"],
            source: .curated,
            essential: true,
            isGlobal: true,
            keywords: ["gemini", "mini chat", "overlay", "global"]
        ),
        ShortcutItem(
            id: "gem.open_app_global",
            appID: "com.google.GeminiMacOS",
            appName: "Gemini",
            category: "Global & Quick Access",
            title: "Open Full Gemini App (Global)",
            description: "Brings up or jumps straight into the full Gemini desktop window from anywhere.",
            tokens: ["⌥", "⇧", "Space"],
            source: .curated,
            essential: true,
            isGlobal: true,
            keywords: ["gemini", "full app", "global"]
        ),
        ShortcutItem(
            id: "gem.toggle_mini_chat",
            appID: "com.google.GeminiMacOS",
            appName: "Gemini",
            category: "Global & Quick Access",
            title: "Toggle Mini Chat ↔ Full Window",
            description: "Expands Mini Chat into the full Gemini window or collapses back to Mini Chat.",
            tokens: ["⌘", "\\"],
            source: .curated,
            essential: true,
            keywords: ["mini chat", "expand", "toggle"]
        ),
        ShortcutItem(
            id: "gem.toggle_antigravity",
            appID: "com.google.GeminiMacOS",
            appName: "Gemini",
            category: "Global & Quick Access",
            title: "Switch Between Gemini & Antigravity",
            description: "Jumps directly between Gemini.app and Antigravity (View → Toggle Antigravity).",
            tokens: ["⌘", "⇧", "A"],
            source: .curated,
            essential: true,
            keywords: ["antigravity", "switch", "toggle"]
        ),
        ShortcutItem(
            id: "gem.new_chat",
            appID: "com.google.GeminiMacOS",
            appName: "Gemini",
            category: "Chats & Models",
            title: "New Chat",
            description: "Starts a fresh Gemini conversation.",
            tokens: ["⌘", "⇧", "O"],
            source: .curated,
            essential: true,
            keywords: ["new chat", "conversation"]
        ),
        ShortcutItem(
            id: "gem.new_temp_chat",
            appID: "com.google.GeminiMacOS",
            appName: "Gemini",
            category: "Chats & Models",
            title: "New Temporary Chat",
            description: "Starts an off-the-record temporary chat not saved to history.",
            tokens: ["⌘", "⇧", "N"],
            source: .curated,
            keywords: ["temporary", "incognito", "private chat"]
        ),
        ShortcutItem(
            id: "gem.search_chats",
            appID: "com.google.GeminiMacOS",
            appName: "Gemini",
            category: "Chats & Models",
            title: "Search Chats",
            description: "Opens the search bar to find past Gemini conversations.",
            tokens: ["⌘", "⇧", "F"],
            source: .curated,
            essential: true,
            keywords: ["search", "chats", "find"]
        ),
        ShortcutItem(
            id: "gem.recent_chats",
            appID: "com.google.GeminiMacOS",
            appName: "Gemini",
            category: "Chats & Models",
            title: "Jump to Recent Chat 1–9",
            description: "Switches directly to one of your 9 most recent Gemini chats.",
            tokens: ["⌘", "1", "–", "9"],
            source: .curated,
            essential: true,
            keywords: ["recent", "switch chat", "jump"]
        ),
        ShortcutItem(
            id: "gem.switch_model",
            appID: "com.google.GeminiMacOS",
            appName: "Gemini",
            category: "Chats & Models",
            title: "Next / Previous Gemini Model",
            description: "Cycles forward (⌘⇧]) or backward (⌘⇧[) through available Gemini models.",
            tokens: ["⌘", "⇧", "]", "/", "["],
            source: .curated,
            essential: true,
            keywords: ["model", "switch", "next", "previous"]
        ),
        ShortcutItem(
            id: "gem.toggle_sidebar",
            appID: "com.google.GeminiMacOS",
            appName: "Gemini",
            category: "Layout & Controls",
            title: "Toggle Sidebar",
            description: "Shows or hides the left conversations sidebar in Gemini.app.",
            tokens: ["⌃", "⌘", "S"],
            source: .curated,
            essential: true,
            keywords: ["sidebar", "toggle"]
        ),
        ShortcutItem(
            id: "gem.switch_task",
            appID: "com.google.GeminiMacOS",
            appName: "Gemini",
            category: "Chats & Models",
            title: "Switch to Task View",
            description: "Jumps to the Tasks / Cowork view inside Gemini.app.",
            tokens: ["⌘", "."],
            source: .curated,
            keywords: ["task", "view", "cowork"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // CLAUDE DESKTOP (com.anthropic.claudefordesktop)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "claude.quick_entry",
            appID: "com.anthropic.claudefordesktop",
            appName: "Claude Desktop",
            category: "Quick Entry & Navigation",
            title: "Claude Quick Entry (Global)",
            description: "Double-tap Option from any app to open Claude's floating prompt & screenshot launcher.",
            tokens: ["2× ⌥"],
            source: .curated,
            essential: true,
            isGlobal: true,
            keywords: ["claude", "quick entry", "global"]
        ),
        ShortcutItem(
            id: "claude.command_palette",
            appID: "com.anthropic.claudefordesktop",
            appName: "Claude Desktop",
            category: "Quick Entry & Navigation",
            title: "Command Palette",
            description: "Switches chats, runs commands, or jumps views from the keyboard.",
            tokens: ["⌘", "K"],
            source: .curated,
            essential: true,
            keywords: ["command", "palette", "switch"]
        ),
        ShortcutItem(
            id: "claude.search_palette",
            appID: "com.anthropic.claudefordesktop",
            appName: "Claude Desktop",
            category: "Quick Entry & Navigation",
            title: "Search Conversations",
            description: "Opens the dedicated Search Palette across past Claude chats and Code sessions.",
            tokens: ["⌘", "⇧", "K"],
            source: .curated,
            essential: true,
            keywords: ["search", "conversations"]
        ),
        ShortcutItem(
            id: "claude.new_session",
            appID: "com.anthropic.claudefordesktop",
            appName: "Claude Desktop",
            category: "Quick Entry & Navigation",
            title: "New Chat / Code Session",
            description: "Starts a fresh chat, Cowork task, or Claude Code session.",
            tokens: ["⌘", "N"],
            source: .curated,
            essential: true,
            keywords: ["new", "session", "chat"]
        ),
        ShortcutItem(
            id: "claude.toggle_sidebar",
            appID: "com.anthropic.claudefordesktop",
            appName: "Claude Desktop",
            category: "Quick Entry & Navigation",
            title: "Toggle Sidebar",
            description: "Shows or hides the left sidebar in Claude Desktop.",
            tokens: ["⌘", "B"],
            source: .curated,
            essential: true,
            keywords: ["sidebar"]
        ),
        ShortcutItem(
            id: "claude.prev_next_session",
            appID: "com.anthropic.claudefordesktop",
            appName: "Claude Desktop",
            category: "Quick Entry & Navigation",
            title: "Previous / Next Session",
            description: "Steps backward (⌘⇧[) or forward (⌘⇧]) across open Claude sessions.",
            tokens: ["⌘", "⇧", "[", "/", "]"],
            source: .curated,
            essential: true,
            keywords: ["switch", "session", "next", "previous"]
        ),
        ShortcutItem(
            id: "claude.toggle_terminal",
            appID: "com.anthropic.claudefordesktop",
            appName: "Claude Desktop",
            category: "Panes & Splits",
            title: "Toggle Terminal Pane",
            description: "Shows or hides the integrated terminal inside Claude Code desktop.",
            tokens: ["⌘", "J"],
            source: .curated,
            essential: true,
            keywords: ["terminal", "pane"]
        ),
        ShortcutItem(
            id: "claude.toggle_diff",
            appID: "com.anthropic.claudefordesktop",
            appName: "Claude Desktop",
            category: "Panes & Splits",
            title: "Toggle Diff Review Pane",
            description: "Opens or closes the code changes diff viewer pane.",
            tokens: ["⌘", "⇧", "D"],
            source: .curated,
            essential: true,
            keywords: ["diff", "changes", "review"]
        ),
        ShortcutItem(
            id: "claude.toggle_files",
            appID: "com.anthropic.claudefordesktop",
            appName: "Claude Desktop",
            category: "Panes & Splits",
            title: "Toggle Files Tree Pane",
            description: "Shows or hides the workspace file tree.",
            tokens: ["⌘", "⇧", "F"],
            source: .curated,
            keywords: ["files", "tree"]
        ),
        ShortcutItem(
            id: "claude.split_right_below",
            appID: "com.anthropic.claudefordesktop",
            appName: "Claude Desktop",
            category: "Panes & Splits",
            title: "Split Session Right / Below",
            description: "Splits the session right (⌃⌘\\) or below (⌃⌘-); close split with ⌃⌘W.",
            tokens: ["⌃", "⌘", "\\", "/", "⌃", "⌘", "-"],
            source: .curated,
            essential: true,
            keywords: ["split", "pane"]
        ),
        ShortcutItem(
            id: "claude.shortcuts_modal",
            appID: "com.anthropic.claudefordesktop",
            appName: "Claude Desktop",
            category: "Help & Controls",
            title: "Open Built-In Shortcuts Modal",
            description: "Displays Claude's built-in shortcut reference dialog.",
            tokens: ["⌘", "/"],
            source: .curated,
            keywords: ["shortcuts", "help"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // CHATGPT / CODEX (com.openai.codex)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "gpt.new_chat",
            appID: "com.openai.codex",
            appName: "ChatGPT / Codex",
            category: "Chats & Navigation",
            title: "New Chat / Thread",
            description: "Starts a fresh ChatGPT or Codex conversation thread.",
            tokens: ["⌘", "N"],
            source: .curated,
            essential: true,
            keywords: ["new", "chat", "thread"]
        ),
        ShortcutItem(
            id: "gpt.search_chats",
            appID: "com.openai.codex",
            appName: "ChatGPT / Codex",
            category: "Chats & Navigation",
            title: "Search Chats / Quick Switch",
            description: "Fuzzy-searches across past ChatGPT / Codex threads and commands.",
            tokens: ["⌘", "K"],
            source: .curated,
            essential: true,
            keywords: ["search", "switch", "command"]
        ),
        ShortcutItem(
            id: "gpt.toggle_sidebar",
            appID: "com.openai.codex",
            appName: "ChatGPT / Codex",
            category: "Chats & Navigation",
            title: "Toggle Sidebar",
            description: "Shows or hides the threads sidebar.",
            tokens: ["⌘", "B"],
            source: .curated,
            essential: true,
            keywords: ["sidebar"]
        ),
        ShortcutItem(
            id: "gpt.stop_generating",
            appID: "com.openai.codex",
            appName: "ChatGPT / Codex",
            category: "Chats & Navigation",
            title: "Stop Generating Response",
            description: "Aborts an active streaming response immediately.",
            tokens: ["⌘", "."],
            source: .curated,
            essential: true,
            keywords: ["stop", "cancel", "abort"]
        ),
        ShortcutItem(
            id: "gpt.prev_next_chat",
            appID: "com.openai.codex",
            appName: "ChatGPT / Codex",
            category: "Chats & Navigation",
            title: "Previous / Next Chat",
            description: "Moves backward (⌘[) or forward (⌘]) across recent chats.",
            tokens: ["⌘", "[", "/", "]"],
            source: .curated,
            keywords: ["previous", "next", "switch"]
        ),
        ShortcutItem(
            id: "gpt.shortcuts",
            appID: "com.openai.codex",
            appName: "ChatGPT / Codex",
            category: "Help & Controls",
            title: "Show Shortcuts Cheat Sheet",
            description: "Opens the app's native shortcuts reference overlay.",
            tokens: ["⌘", "/"],
            source: .curated,
            keywords: ["shortcuts", "help"]
        ),

        // ═══════════════════════════════════════════════════════════════════
        // GROK BOT (com.anysphere.sand) & T3 CODE (com.t3tools.t3code)
        // ═══════════════════════════════════════════════════════════════════
        ShortcutItem(
            id: "grok.new_chat",
            appID: "com.anysphere.sand",
            appName: "Grok Bot",
            category: "Chats & Commands",
            title: "New Chat / Session",
            description: "Starts a new Grok Bot conversation or task session.",
            tokens: ["⌘", "N"],
            source: .curated,
            essential: true,
            keywords: ["grok", "new", "chat"]
        ),
        ShortcutItem(
            id: "grok.palette",
            appID: "com.anysphere.sand",
            appName: "Grok Bot",
            category: "Chats & Commands",
            title: "Quick Switch / Command Palette",
            description: "Fuzzy-switches threads or opens commands in Grok Bot.",
            tokens: ["⌘", "K"],
            source: .curated,
            essential: true,
            keywords: ["grok", "search", "switch", "palette"]
        ),
        ShortcutItem(
            id: "grok.sidebar",
            appID: "com.anysphere.sand",
            appName: "Grok Bot",
            category: "Chats & Commands",
            title: "Toggle Sidebar",
            description: "Shows or hides the Grok Bot navigation sidebar.",
            tokens: ["⌘", "B"],
            source: .curated,
            keywords: ["grok", "sidebar"]
        ),
        ShortcutItem(
            id: "t3.palette",
            appID: "com.t3tools.t3code",
            appName: "T3 Code",
            category: "Workspace & Agents",
            title: "Command Palette / Switch Thread",
            description: "Opens T3 Code quick switcher across active coding threads and commands.",
            tokens: ["⌘", "K"],
            source: .curated,
            essential: true,
            keywords: ["t3", "switch", "palette", "thread"]
        ),
        ShortcutItem(
            id: "t3.new_thread",
            appID: "com.t3tools.t3code",
            appName: "T3 Code",
            category: "Workspace & Agents",
            title: "New Coding Thread",
            description: "Creates a new multi-agent thread in T3 Code.",
            tokens: ["⌘", "N"],
            source: .curated,
            essential: true,
            keywords: ["t3", "new", "thread"]
        ),
        ShortcutItem(
            id: "t3.sidebar",
            appID: "com.t3tools.t3code",
            appName: "T3 Code",
            category: "Workspace & Agents",
            title: "Toggle Sidebar / Terminal",
            description: "Toggles left sidebar (⌘B) or integrated terminal (⌘J).",
            tokens: ["⌘", "B", "/", "⌘", "J"],
            source: .curated,
            keywords: ["t3", "sidebar", "terminal"]
        )
    ]
}
