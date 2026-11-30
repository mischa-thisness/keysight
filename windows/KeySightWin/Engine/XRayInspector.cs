using System.Windows;
using System.Windows.Automation;
using KeySightWin.Models;

namespace KeySightWin.Engine;

/// <summary>
/// Spatial On-UI "X-Ray" Inspector for Windows 11:
/// Scans visible toolbar buttons, tabs, caption controls, and interactive elements of the
/// frontmost window via UI Automation and anchors glowing keycap badges directly over them!
/// </summary>
public sealed class XRayInspector
{
    private static readonly (string Needle, string[] Synonyms)[] SynonymPairs =
    {
        ("back", new[] { "back" }),
        ("forward", new[] { "forward" }),
        ("reload", new[] { "reload", "refresh" }),
        ("refresh", new[] { "reload", "refresh" }),
        ("new tab", new[] { "new tab" }),
        ("new chat", new[] { "new chat", "new conversation" }),
        ("new conversation", new[] { "new conversation", "new chat" }),
        ("sidebar", new[] { "sidebar", "side bar" }),
        ("side panel", new[] { "side panel" }),
        ("search", new[] { "search", "find", "omnibox", "address" }),
        ("address", new[] { "address bar", "omnibox", "url" }),
        ("settings", new[] { "settings", "preferences" }),
        ("compose", new[] { "compose", "new message" }),
        ("archive", new[] { "archive" }),
        ("split", new[] { "split" }),
        ("terminal", new[] { "terminal" }),
        ("bookmark", new[] { "bookmark" }),
        ("close", new[] { "close window", "close tab" }),
        ("minimize", new[] { "minimize" }),
        ("maximize", new[] { "maximize" }),
        ("play", new[] { "play" }),
        ("pause", new[] { "pause" }),
        ("mute", new[] { "mute" }),
        ("copy", new[] { "copy" }),
        ("paste", new[] { "paste" }),
        ("undo", new[] { "undo" })
    };

    public List<XRayBadge> InspectWindow(IntPtr hwnd, IReadOnlyList<ShortcutItem> shortcuts)
    {
        var badges = new List<XRayBadge>();
        if (hwnd == IntPtr.Zero) return badges;

        AutomationElement? root;
        try { root = AutomationElement.FromHandle(hwnd); }
        catch { return badges; }
        if (root == null) return badges;

        var indexed = shortcuts.Select(sc =>
        {
            var terms = new List<string> { sc.Title.ToLowerInvariant() };
            terms.AddRange(sc.Keywords.Select(k => k.ToLowerInvariant()));
            if (sc.MenuPath is { Count: > 0 })
                terms.Add(sc.MenuPath[^1].ToLowerInvariant().Replace("…", "").Replace("...", ""));
            return (Shortcut: sc, Terms: terms);
        }).ToList();

        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usedRects = new List<Rect>();
        int visited = 0;
        const int maxVisited = 460;
        var deadline = DateTime.UtcNow.AddMilliseconds(180);

        void Walk(AutomationElement el, int depth)
        {
            if (depth > 7 || visited >= maxVisited || DateTime.UtcNow > deadline) return;
            visited++;

            ControlType? ct;
            Rect bounds;
            string name, help, accel;
            try
            {
                if (el.Current.IsOffscreen) return;
                ct = el.Current.ControlType;
                bounds = el.Current.BoundingRectangle;
                name = (el.Current.Name ?? "").Trim();
                help = (el.Current.HelpText ?? "").Trim();
                accel = (el.Current.AcceleratorKey ?? "").Trim();
            }
            catch { return; }

            bool interesting = ct == ControlType.Button || ct == ControlType.MenuItem || ct == ControlType.SplitButton
                || ct == ControlType.TabItem || ct == ControlType.Edit || ct == ControlType.ComboBox
                || ct == ControlType.CheckBox || ct == ControlType.RadioButton;

            if (interesting && !bounds.IsEmpty && bounds.Width >= 12 && bounds.Height >= 12 && bounds.Width < 700 && bounds.Height < 160)
            {
                var match = MatchControl(name, help, accel, ct, indexed, usedIds);
                if (match != null)
                {
                    double cx = bounds.Left + bounds.Width / 2;
                    double cy = bounds.Top + bounds.Height / 2;
                    bool tooClose = usedRects.Any(r =>
                        Math.Abs((r.Left + r.Width / 2) - cx) < 62 && Math.Abs((r.Top + r.Height / 2) - cy) < 28);
                    if (!tooClose)
                    {
                        usedIds.Add(match.Value.Shortcut.Id);
                        usedRects.Add(bounds);
                        badges.Add(new XRayBadge($"xray.{match.Value.Shortcut.Id}", match.Value.Shortcut, bounds, match.Value.Label));
                    }
                }
            }

            if (depth >= 4 && (ct == ControlType.Document || ct == ControlType.DataGrid || ct == ControlType.Table))
                return;

            try
            {
                var child = TreeWalker.ControlViewWalker.GetFirstChild(el);
                int count = 0;
                while (child != null && count < 40 && DateTime.UtcNow <= deadline)
                {
                    Walk(child, depth + 1);
                    child = TreeWalker.ControlViewWalker.GetNextSibling(child);
                    count++;
                }
            }
            catch { }
        }

        Walk(root, 0);
        return badges;
    }

    private static (ShortcutItem Shortcut, string Label)? MatchControl(
        string name, string help, string accel, ControlType? ct,
        List<(ShortcutItem Shortcut, List<string> Terms)> indexed, HashSet<string> usedIds)
    {
        string label = !string.IsNullOrEmpty(name) ? name : help;

        // 1. Direct AcceleratorKey match
        if (!string.IsNullOrEmpty(accel))
        {
            var tokens = KeyCodeMap.ParseStringChordToTokens(accel);
            if (tokens.Count > 0)
            {
                string keySig = string.Join(" ", tokens);
                var byAccel = indexed.FirstOrDefault(x => !usedIds.Contains(x.Shortcut.Id)
                    && string.Equals(x.Shortcut.KeyString, keySig, StringComparison.OrdinalIgnoreCase));
                if (byAccel.Shortcut != null)
                    return (byAccel.Shortcut, string.IsNullOrEmpty(label) ? byAccel.Shortcut.Title : label);

                if (!string.IsNullOrEmpty(label))
                {
                    var synth = new ShortcutItem
                    {
                        Id = $"xray.accel.{label.ToLowerInvariant().GetHashCode():X}",
                        Title = label,
                        Description = $"Live AcceleratorKey on button \"{label}\".",
                        Tokens = tokens,
                        Source = ShortcutSource.LiveMenu
                    };
                    return (synth, label);
                }
            }
        }

        if (label.Length < 2)
        {
            if (ct == ControlType.Edit)
            {
                var srch = indexed.FirstOrDefault(x => !usedIds.Contains(x.Shortcut.Id)
                    && (x.Shortcut.KeyString is "Ctrl F" or "Ctrl L" or "Ctrl K"));
                if (srch.Shortcut != null) return (srch.Shortcut, "Search / Address");
            }
            return null;
        }

        string low = label.ToLowerInvariant();
        if (low == "close")
        {
            var sc = indexed.FirstOrDefault(x => !usedIds.Contains(x.Shortcut.Id) && (x.Shortcut.KeyString is "Alt F4" or "Ctrl W"));
            if (sc.Shortcut != null) return (sc.Shortcut, "Close");
        }
        if (low == "minimize")
        {
            var sc = indexed.FirstOrDefault(x => !usedIds.Contains(x.Shortcut.Id) && x.Shortcut.Id == "win.minimize");
            if (sc.Shortcut != null) return (sc.Shortcut, "Minimize");
        }
        if (low is "maximize" or "restore")
        {
            var sc = indexed.FirstOrDefault(x => !usedIds.Contains(x.Shortcut.Id) && x.Shortcut.Id == "win.maximize");
            if (sc.Shortcut != null) return (sc.Shortcut, "Maximize");
        }

        int bestScore = 0;
        ShortcutItem? best = null;
        foreach (var (sc, terms) in indexed)
        {
            if (usedIds.Contains(sc.Id)) continue;
            int score = 0;
            foreach (var t in terms)
            {
                if (t.Length < 3) continue;
                if (low == t) score = Math.Max(score, 100);
                else if (low.Contains(t) && t.Length >= 4) score = Math.Max(score, 70);
                else if (t.Contains(low) && low.Length >= 4) score = Math.Max(score, 65);
            }
            foreach (var (needle, syns) in SynonymPairs)
            {
                if (!low.Contains(needle)) continue;
                foreach (var syn in syns)
                {
                    if (sc.Title.Contains(syn, StringComparison.OrdinalIgnoreCase))
                        score = Math.Max(score, 58);
                }
            }
            if (score > bestScore) { bestScore = score; best = sc; }
        }

        return bestScore >= 58 && best != null ? (best, label) : null;
    }
}
