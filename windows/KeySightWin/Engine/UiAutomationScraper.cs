using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using KeySightWin.Models;

namespace KeySightWin.Engine;

/// <summary>
/// Live Windows UI Automation menu/ribbon/toolbar shortcut scraper — exact Windows equivalent
/// of macOS AXMenuScraper.swift. Scrapes AcceleratorKey &amp; AccessKey from ANY focused Windows app
/// and supports 1-click InvokePattern execution directly from the KeySight HUD!
///
/// Chromium/Electron protection: skips UIA queries (FromHandle / FromPoint) on Chrome_WidgetWin_*
/// and Electron/CEF/WebView2 windows before sending WM_GETOBJECT, because touching UIA permanently
/// activates Chromium's full BrowserAccessibilityManagerWin tree and causes typing lag until restart.
/// </summary>
public sealed class UiAutomationScraper
{
    private const uint GA_ROOT = 2;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    private static readonly HashSet<string> ChromiumElectronProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "antigravity", "chrome", "msedge", "msedgewebview2", "brave", "vivaldi", "opera", "arc",
        "code", "cursor", "windsurf", "beeper", "1password", "discord", "slack", "obsidian",
        "spotify", "notion", "claude", "chatgpt", "codex", "steamwebhelper"
    };

    private sealed record CacheEntry(DateTime ScrapedUtc, List<ShortcutItem> Items);
    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new(StringComparer.OrdinalIgnoreCase);

    public static bool IsChromiumOrElectronWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        if (IsChromiumWindowClass(hwnd)) return true;

        IntPtr root = GetAncestor(hwnd, GA_ROOT);
        if (root != IntPtr.Zero && root != hwnd && IsChromiumWindowClass(root))
            return true;

        IntPtr target = root != IntPtr.Zero ? root : hwnd;
        GetWindowThreadProcessId(target, out uint pid);
        if (pid != 0)
        {
            string? procName = TryGetProcessNameNoExt(pid);
            if (!string.IsNullOrEmpty(procName) && ChromiumElectronProcesses.Contains(procName))
                return true;
        }
        return false;
    }

    private static bool IsChromiumWindowClass(IntPtr hwnd)
    {
        var sb = new StringBuilder(128);
        int len = GetClassNameW(hwnd, sb, sb.Capacity);
        if (len <= 0) return false;
        string cls = sb.ToString();
        return cls.StartsWith("Chrome_", StringComparison.OrdinalIgnoreCase)
            || cls.Equals("Intermediate D3D Window", StringComparison.OrdinalIgnoreCase)
            || cls.Equals("CefBrowserWindow", StringComparison.OrdinalIgnoreCase)
            || cls.Equals("Electron_WidgetWin_1", StringComparison.OrdinalIgnoreCase);
    }

    private static string? TryGetProcessNameNoExt(uint pid)
    {
        IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProc == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(512);
            uint size = (uint)sb.Capacity;
            if (QueryFullProcessImageNameW(hProc, 0, sb, ref size) && size > 0)
                return Path.GetFileNameWithoutExtension(sb.ToString());
        }
        catch { }
        finally
        {
            CloseHandle(hProc);
        }
        return null;
    }

    public void InvalidateCache(string? appId = null)
    {
        if (string.IsNullOrEmpty(appId))
        {
            _cache.Clear();
            return;
        }
        string prefix = $"{appId}#";
        foreach (var k in _cache.Keys)
        {
            if (k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || k.Equals(appId, StringComparison.OrdinalIgnoreCase))
                _cache.TryRemove(k, out _);
        }
    }

    public List<ShortcutItem> ScrapeWindowControls(IntPtr hwnd, string appId, string appName, bool forceRefresh = false)
    {
        if (hwnd == IntPtr.Zero) return new();

        // Never send WM_GETOBJECT / UIA tree walks to Chromium/Electron windows (already covered by CuratedCatalog).
        if (IsChromiumOrElectronWindow(hwnd)) return new();

        string cacheKey = $"{appId}#{hwnd.ToInt64()}";
        if (!forceRefresh && _cache.TryGetValue(cacheKey, out var entry)
            && (DateTime.UtcNow - entry.ScrapedUtc).TotalSeconds < 25)
        {
            return entry.Items;
        }

        var found = new List<ShortcutItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            if (root == null) return found;

            var deadline = DateTime.UtcNow.AddMilliseconds(180);
            int visited = 0;
            const int maxVisited = 420;

            Walk(root, new List<string>(), 0);

            void Walk(AutomationElement el, List<string> trail, int depth)
            {
                if (depth > 6 || visited >= maxVisited || DateTime.UtcNow > deadline) return;
                visited++;

                string name = "";
                string accel = "";
                string access = "";
                string autoId = "";
                ControlType? ctype = null;

                try
                {
                    name = (el.Current.Name ?? "").Trim();
                    accel = (el.Current.AcceleratorKey ?? "").Trim();
                    access = (el.Current.AccessKey ?? "").Trim();
                    autoId = (el.Current.AutomationId ?? "").Trim();
                    ctype = el.Current.ControlType;
                }
                catch { return; }

                // Extract AcceleratorKey (e.g. "Ctrl+S", "Ctrl+Shift+P") or parenthetical shortcut in name ("Save\tCtrl+S" / "Refresh (F5)")
                string? rawChord = !string.IsNullOrWhiteSpace(accel) ? accel : ExtractTrailingShortcut(name, out name);
                if (!string.IsNullOrWhiteSpace(rawChord) && !string.IsNullOrWhiteSpace(name))
                {
                    var tokens = KeyCodeMap.ParseStringChordToTokens(rawChord);
                    if (tokens.Count > 0)
                    {
                        string category = trail.Count > 0 ? trail[0] : (ctype?.ProgrammaticName.Replace("ControlType.", "") ?? "Menu");
                        string keySig = $"{appId}:{name}:{string.Join("+", tokens)}";
                        if (seen.Add(keySig))
                        {
                            var menuPath = new List<string>(trail) { name };
                            found.Add(new ShortcutItem
                            {
                                Id = $"uia.{appId.ToLowerInvariant()}.{SanitizeId(category)}.{SanitizeId(name)}",
                                AppId = appId,
                                AppName = appName,
                                Category = $"{category} (Live UI)",
                                Title = name,
                                Description = SynthesizeDescription(name, trail, appName),
                                Tokens = tokens,
                                DefaultTokens = new List<string>(tokens),
                                Source = ShortcutSource.LiveMenu,
                                Essential = IsEssentialMenuTitle(name),
                                MenuPath = menuPath,
                                UiaAutomationId = string.IsNullOrEmpty(autoId) ? null : autoId,
                                Keywords = new() { name.ToLowerInvariant(), category.ToLowerInvariant(), appName.ToLowerInvariant(), "live", "menu" }
                            });
                        }
                    }
                }
                else if (ctype == ControlType.MenuItem && !string.IsNullOrWhiteSpace(access) && !string.IsNullOrWhiteSpace(name))
                {
                    var tokens = KeyCodeMap.ParseStringChordToTokens(access.Replace(",", " "));
                    if (tokens.Count > 0)
                    {
                        string keySig = $"{appId}:acc:{name}";
                        if (seen.Add(keySig))
                        {
                            found.Add(new ShortcutItem
                            {
                                Id = $"uia.acc.{appId.ToLowerInvariant()}.{SanitizeId(name)}",
                                AppId = appId,
                                AppName = appName,
                                Category = "Menu Bar (Access Key)",
                                Title = name,
                                Description = SynthesizeDescription(name, trail, appName),
                                Tokens = tokens,
                                DefaultTokens = new List<string>(tokens),
                                Source = ShortcutSource.LiveMenu,
                                Essential = IsEssentialMenuTitle(name),
                                MenuPath = new List<string>(trail) { name },
                                UiaAutomationId = string.IsNullOrEmpty(autoId) ? null : autoId,
                                Keywords = new() { name.ToLowerInvariant(), "menu", appName.ToLowerInvariant() }
                            });
                        }
                    }
                }

                // Skip deep document / data grid trees
                if (depth >= 3 && (ctype == ControlType.Document || ctype == ControlType.DataGrid || ctype == ControlType.Table))
                    return;

                try
                {
                    var walker = TreeWalker.ControlViewWalker;
                    var child = walker.GetFirstChild(el);
                    int count = 0;
                    var nextTrail = (!string.IsNullOrWhiteSpace(name) && (ctype == ControlType.MenuBar || ctype == ControlType.Menu || ctype == ControlType.ToolBar || ctype == ControlType.Tab))
                        ? new List<string>(trail) { name }
                        : trail;

                    while (child != null && count < 40 && DateTime.UtcNow <= deadline)
                    {
                        Walk(child, nextTrail, depth + 1);
                        child = walker.GetNextSibling(child);
                        count++;
                    }
                }
                catch { }
            }
        }
        catch { }

        var now = DateTime.UtcNow;
        _cache[cacheKey] = new CacheEntry(now, found);
        if (_cache.Count > 24)
        {
            foreach (var kv in _cache)
            {
                if ((now - kv.Value.ScrapedUtc).TotalMinutes > 5)
                    _cache.TryRemove(kv.Key, out _);
            }
        }
        return found;
    }

    public bool ExecuteControl(IntPtr hwnd, ShortcutItem item)
    {
        if (hwnd == IntPtr.Zero) return false;
        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            if (root == null) return false;

            AutomationElement? target = null;
            if (!string.IsNullOrEmpty(item.UiaAutomationId))
            {
                target = root.FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.AutomationIdProperty, item.UiaAutomationId));
            }
            if (target == null && !string.IsNullOrEmpty(item.Title))
            {
                target = root.FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.NameProperty, item.Title));
            }
            if (target != null)
            {
                if (target.TryGetCurrentPattern(InvokePattern.Pattern, out object inv))
                {
                    ((InvokePattern)inv).Invoke();
                    return true;
                }
                if (target.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object sel))
                {
                    ((SelectionItemPattern)sel).Select();
                    return true;
                }
                if (target.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out object exp))
                {
                    ((ExpandCollapsePattern)exp).Expand();
                    return true;
                }
            }
        }
        catch { }
        return false;
    }

    public (string Name, string Accel, string ControlType)? InspectElementAtPoint(int screenX, int screenY)
    {
        try
        {
            // Pure Win32 pre-check BEFORE AutomationElement.FromPoint so WM_GETOBJECT is never sent to
            // Chromium / Electron / WebView2 windows (which permanently enables BrowserAccessibilityManagerWin).
            IntPtr hwnd = WindowFromPoint(new POINT { X = screenX, Y = screenY });
            if (hwnd == IntPtr.Zero || IsChromiumOrElectronWindow(hwnd))
                return null;

            var el = AutomationElement.FromPoint(new System.Windows.Point(screenX, screenY));
            if (el == null) return null;
            string name = (el.Current.Name ?? "").Trim();
            string accel = (el.Current.AcceleratorKey ?? "").Trim();
            string ct = el.Current.ControlType?.ProgrammaticName.Replace("ControlType.", "") ?? "";

            // Walk up 1 level if clicking a Text inside a Button/MenuItem
            if (ct is "Text" or "Image")
            {
                var parent = TreeWalker.ControlViewWalker.GetParent(el);
                if (parent != null)
                {
                    string pName = (parent.Current.Name ?? "").Trim();
                    string pAccel = (parent.Current.AcceleratorKey ?? "").Trim();
                    string pCt = parent.Current.ControlType?.ProgrammaticName.Replace("ControlType.", "") ?? "";
                    if (pCt is "Button" or "MenuItem" or "TabItem" or "SplitButton")
                    {
                        if (!string.IsNullOrEmpty(pName)) name = pName;
                        if (!string.IsNullOrEmpty(pAccel)) accel = pAccel;
                        ct = pCt;
                    }
                }
            }

            if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(accel)) return null;
            return (name, accel, ct);
        }
        catch
        {
            return null;
        }
    }

    private static string? ExtractTrailingShortcut(string name, out string cleanName)
    {
        cleanName = name;
        int tabIdx = name.IndexOf('\t');
        if (tabIdx > 0 && tabIdx < name.Length - 1)
        {
            cleanName = name[..tabIdx].Trim();
            return name[(tabIdx + 1)..].Trim();
        }
        // Match "(Ctrl+Shift+T)" or "(F5)".."(F12)" at end of tooltip/label
        int lp = name.LastIndexOf('(');
        int rp = name.LastIndexOf(')');
        if (lp > 0 && rp == name.Length - 1 && rp - lp >= 3)
        {
            string inside = name[(lp + 1)..rp].Trim();
            bool isFKey = inside.Length is 2 or 3 && (inside[0] is 'F' or 'f')
                && int.TryParse(inside[1..], out int fn) && fn is >= 1 and <= 24;
            if (isFKey
                || inside.Contains("Ctrl", StringComparison.OrdinalIgnoreCase)
                || inside.Contains("Alt", StringComparison.OrdinalIgnoreCase)
                || inside.Contains("Win+", StringComparison.OrdinalIgnoreCase)
                || inside.Contains("Shift+", StringComparison.OrdinalIgnoreCase))
            {
                cleanName = name[..lp].Trim();
                return inside;
            }
        }
        return null;
    }

    private static bool IsEssentialMenuTitle(string title)
    {
        string low = title.ToLowerInvariant();
        string[] hits =
        {
            "new tab", "new window", "new chat", "find", "settings", "preferences",
            "close", "reopen", "sidebar", "split", "fullscreen", "full screen",
            "reload", "refresh", "developer tools", "inspector", "search", "save", "export"
        };
        foreach (var h in hits)
            if (low.Contains(h, StringComparison.Ordinal)) return true;
        return false;
    }

    private static readonly (string Needle, string Template)[] DescriptionTemplates =
    {
        ("new tab", "Opens a new tab inside {0}."),
        ("new window", "Opens a new window of {0}."),
        ("new incognito", "Opens a private window that does not save history or cookies."),
        ("new private", "Opens a private window that does not save history or cookies."),
        ("reopen closed", "Restores the most recently closed tab or window."),
        ("close tab", "Closes only the currently active tab."),
        ("close window", "Closes the active window."),
        ("save as", "Saves a copy of the current document under a new name or location."),
        ("save", "Saves changes to the active document."),
        ("print", "Opens the print / Save as PDF dialog."),
        ("undo", "Reverses your most recent edit or action."),
        ("redo", "Re-applies the last undone edit."),
        ("cut", "Removes the selection and places it on the clipboard."),
        ("copy", "Copies the current selection to the clipboard."),
        ("paste plain", "Pastes clipboard contents as unformatted plain text."),
        ("paste", "Inserts clipboard contents at the current cursor position."),
        ("select all", "Selects every item or character in the focused view."),
        ("find next", "Jumps forward to the next search match."),
        ("find previous", "Jumps backward to the previous search match."),
        ("find", "Opens the in-view Find bar to search text in {0}."),
        ("zoom in", "Enlarges the content view or typography scale."),
        ("zoom out", "Shrinks the content view or typography scale."),
        ("actual size", "Resets zoom level cleanly back to 100%."),
        ("reset zoom", "Resets zoom level cleanly back to 100%."),
        ("full screen", "Expands {0} into full-screen mode."),
        ("settings", "Opens {0} settings and preferences."),
        ("preferences", "Opens {0} preferences."),
        ("reload", "Refreshes the active page or view."),
        ("refresh", "Refreshes the active page or view."),
        ("sidebar", "Shows or hides the sidebar panel in {0}."),
        ("bookmarks", "Controls bookmarks visibility or opens Bookmarks Manager."),
        ("history", "Opens browsing or navigation history in {0}."),
        ("downloads", "Opens the Downloads panel."),
        ("developer tools", "Toggles built-in Developer Tools / Web Inspector."),
        ("inspect", "Opens the interactive UI / DOM Element Inspector."),
        ("split", "Creates or toggles a split view pane in {0}."),
        ("duplicate", "Creates a duplicate copy of the selected item."),
        ("rename", "Renames the currently selected item.")
    };

    private static string SynthesizeDescription(string title, List<string> trail, string appName)
    {
        string low = title.ToLowerInvariant().Replace("…", "").Replace("...", "");
        string breadcrumb = trail.Count == 0 ? appName : $"{string.Join(" → ", trail)} in {appName}";
        foreach (var (needle, template) in DescriptionTemplates)
        {
            if (low.Contains(needle, StringComparison.Ordinal))
                return $"{string.Format(template, appName)} ({breadcrumb})";
        }
        return $"Triggers \"{title}\" directly via {breadcrumb}.";
    }

    private static string SanitizeId(string s)
    {
        var chars = s.ToLowerInvariant().Where(char.IsLetterOrDigit).Take(28).ToArray();
        return chars.Length > 0 ? new string(chars) : "item";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
}
