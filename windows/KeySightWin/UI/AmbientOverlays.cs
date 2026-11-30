using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using KeySightWin.Engine;
using KeySightWin.Models;
using Brushes = System.Windows.Media.Brushes;
using Orientation = System.Windows.Controls.Orientation;

namespace KeySightWin.UI;

/// <summary>
/// 1. CoachToastWindow — TOP-CENTER Mouse-to-Shortcut Coach &amp; Keystroke Echo pill
/// (exact 1:1 position &amp; style parity with macOS OverlayWindowManager.swift: 22px below top edge).
/// </summary>
public sealed class CoachToastWindow : Window
{
    private readonly Border _card;
    private readonly Border _iconCircle;
    private readonly TextBlock _iconTxt;
    private readonly TextBlock _titleTxt;
    private readonly Border _badgePill;
    private readonly TextBlock _badgeTxt;
    private readonly TextBlock _subTxt;
    private readonly StackPanel _keysHost;

    public CoachToastWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        FontFamily = UiTheme.SansFont;

        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _iconTxt = new TextBlock { FontFamily = UiTheme.IconFont, FontSize = 15, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _iconCircle = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Margin = new Thickness(0, 0, 12, 0), Child = _iconTxt };
        row.Children.Add(_iconCircle);

        var textStack = new StackPanel { MaxWidth = 400, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        var topLine = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _titleTxt = new TextBlock { FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.Brush("#FFFFFF") };
        topLine.Children.Add(_titleTxt);
        _badgeTxt = new TextBlock { FontSize = 10, FontWeight = FontWeights.Bold };
        _badgePill = new Border { CornerRadius = new CornerRadius(99), Padding = new Thickness(6, 1.5, 6, 1.5), Margin = new Thickness(7, 0, 0, 0), Child = _badgeTxt };
        topLine.Children.Add(_badgePill);
        textStack.Children.Add(topLine);

        _subTxt = new TextBlock { FontSize = 11.5, Foreground = UiTheme.Brush("#B8FFFFFF"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
        textStack.Children.Add(_subTxt);
        row.Children.Add(textStack);

        _keysHost = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(_keysHost);

        _card = new Border
        {
            CornerRadius = new CornerRadius(18),
            Background = UiTheme.Brush("#0D1018", 0.90),
            BorderThickness = new Thickness(1.2),
            Padding = new Thickness(16, 11, 16, 11),
            Margin = new Thickness(12),
            Effect = UiTheme.WindowShadow,
            Child = row
        };
        Content = _card;
        SourceInitialized += (_, _) => Win32WindowHelper.ApplyAmbientStyles(this, clickThrough: true, noActivate: true);
    }

    public void ShowToast(CoachToast? toast)
    {
        if (toast == null) { BeginAnimation(OpacityProperty, null); Hide(); return; }

        string accent = toast.Kind switch
        {
            CoachToastKind.MouseCoach => "#FFB84D",
            CoachToastKind.KeystrokeEcho => "#58F2C8",
            CoachToastKind.MasteryUnlocked => "#73F58C",
            _ => "#6BA8FF"
        };
        _iconTxt.Text = toast.Kind switch
        {
            CoachToastKind.MouseCoach => "\uEA80",      // Lightbulb
            CoachToastKind.KeystrokeEcho => "\uE765",   // KeyboardClassic
            CoachToastKind.MasteryUnlocked => "\uE735", // FavoriteStarFill
            _ => "\uE946"                               // Info
        };
        _iconTxt.Foreground = UiTheme.Brush(accent);
        _iconCircle.Background = UiTheme.Brush(accent, 0.22);
        _card.BorderBrush = UiTheme.Brush(accent, 0.58);
        _titleTxt.Text = toast.Title;
        _subTxt.Text = toast.Subtitle;

        if (!string.IsNullOrEmpty(toast.Badge))
        {
            _badgePill.Visibility = Visibility.Visible;
            _badgePill.Background = UiTheme.Brush(accent, 0.18);
            _badgeTxt.Foreground = UiTheme.Brush(accent);
            _badgeTxt.Text = toast.Badge;
        }
        else _badgePill.Visibility = Visibility.Collapsed;

        _keysHost.Children.Clear();
        _keysHost.Children.Add(UiFactory.BuildKeycapStrip(toast.Tokens, KeycapSize.Regular, highlight: toast.Kind == CoachToastKind.MouseCoach));

        bool wasVisible = IsVisible;
        BeginAnimation(OpacityProperty, null);
        if (!wasVisible)
        {
            Opacity = 0;
            Show();
        }
        UpdateLayout();
        var wa = Win32WindowHelper.GetActiveMonitorWorkAreaDip(this);
        Left = wa.Left + (wa.Width - ActualWidth) / 2;
        Top = wa.Top + 18; // Top-center parity with macOS KeySight!

        Opacity = 1;
        if (!wasVisible)
        {
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(130))
            {
                FillBehavior = FillBehavior.Stop
            });
        }
    }
}

/// <summary>
/// 2. ModifierRibbonWindow — BOTTOM-CENTER Live Modifier-Hold Chord Ribbon (34px above bottom edge, macOS parity).
/// </summary>
public sealed class ModifierRibbonWindow : Window
{
    private readonly KeySightController _ctrl;
    private readonly StackPanel _modsHost;
    private readonly TextBlock _appLbl;
    private readonly TextBlock _availLbl;
    private readonly StackPanel _itemsHost;

    public ModifierRibbonWindow(KeySightController controller)
    {
        _ctrl = controller;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        MaxWidth = 1040;
        ResizeMode = ResizeMode.NoResize;
        FontFamily = UiTheme.SansFont;

        var root = new StackPanel();
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
        _availLbl = new TextBlock { FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.Brush("#58F2C8"), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(_availLbl, Dock.Right);
        top.Children.Add(_availLbl);

        var leftTop = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        leftTop.Children.Add(new TextBlock { Text = "HELD CHORD", FontSize = 10, FontWeight = FontWeights.ExtraBold, Foreground = UiTheme.Brush("#8CFFFFFF"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        _modsHost = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 0) };
        leftTop.Children.Add(_modsHost);
        _appLbl = new TextBlock { FontSize = 11, Foreground = UiTheme.Brush("#B4FFFFFF"), VerticalAlignment = VerticalAlignment.Center };
        leftTop.Children.Add(_appLbl);
        top.Children.Add(leftTop);
        root.Children.Add(top);

        _itemsHost = new StackPanel { Orientation = Orientation.Horizontal };
        root.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _itemsHost });

        Content = new Border
        {
            CornerRadius = new CornerRadius(16),
            Background = UiTheme.Brush("#0A0D14", 0.92),
            BorderBrush = UiTheme.Brush("#58F2C8", 0.45),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(12),
            Effect = UiTheme.WindowShadow,
            Child = root
        };
        SourceInitialized += (_, _) => Win32WindowHelper.ApplyAmbientStyles(this, clickThrough: true, noActivate: true);
    }

    public void UpdateModifiers(KeyModifiers mods)
    {
        if (mods == KeyModifiers.None) { Hide(); return; }
        var matches = _ctrl.ShortcutsMatchingHeldModifiers(mods);
        if (matches.Count == 0) { Hide(); return; }

        var wa = Win32WindowHelper.GetActiveMonitorWorkAreaDip(this);
        MaxWidth = Math.Max(420, Math.Min(1040, wa.Width - 48));

        _modsHost.Children.Clear();
        _modsHost.Children.Add(UiFactory.BuildKeycapStrip(mods.ToTokens(), KeycapSize.Compact, highlight: true));
        _appLbl.Text = $"in {_ctrl.ActiveAppName} + Global";
        _availLbl.Text = $"{matches.Count} available";

        _itemsHost.Children.Clear();
        foreach (var item in matches.Take(10))
        {
            var pill = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            pill.Children.Add(UiFactory.BuildKeycapStrip(item.Tokens, KeycapSize.Compact));
            var txt = new StackPanel { Margin = new Thickness(7, 0, 0, 0) };
            txt.Children.Add(new TextBlock { Text = item.Title, FontSize = 11.2, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.Brush("#FFFFFF"), MaxWidth = 170, TextTrimming = TextTrimming.CharacterEllipsis });
            txt.Children.Add(new TextBlock { Text = item.AppName, FontSize = 9.5, Foreground = UiTheme.Brush(item.Source.AccentHex()) });
            pill.Children.Add(txt);

            _itemsHost.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(9),
                Background = UiTheme.Brush("#14FFFFFF"),
                BorderBrush = UiTheme.Brush("#24FFFFFF"),
                BorderThickness = new Thickness(0.7),
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 7, 0),
                Child = pill
            });
        }

        Show();
        UpdateLayout();
        Left = wa.Left + (wa.Width - ActualWidth) / 2;
        Top = wa.Bottom - ActualHeight - 30;
    }
}

/// <summary>
/// 3. PinnedStripWindow — BOTTOM-CENTER Always-On Pinned Practice Micro-Strip (14px above bottom edge, macOS parity).
/// </summary>
public sealed class PinnedStripWindow : Window
{
    private readonly KeySightController _ctrl;
    private readonly StackPanel _itemsHost;
    private readonly Border _passThroughBadge;
    private readonly Action _onStateChanged;
    private bool _positioned;
    private string _lastRenderedSignature = "";

    public PinnedStripWindow(KeySightController controller)
    {
        _ctrl = controller;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        MaxWidth = 1080;
        ResizeMode = ResizeMode.NoResize;
        FontFamily = UiTheme.SansFont;

        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var star = UiFactory.FluentGlyph("\uE735", 11, "#FFD166");
        star.Margin = new Thickness(0, 0, 5, 0);
        row.Children.Add(star);
        row.Children.Add(new TextBlock { Text = "PRACTICING", FontSize = 10, FontWeight = FontWeights.ExtraBold, Foreground = UiTheme.Brush("#A8FFFFFF"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });

        _passThroughBadge = new Border
        {
            CornerRadius = new CornerRadius(99),
            Background = UiTheme.Brush("#FFB84D", 0.22),
            Padding = new Thickness(6, 1.5, 6, 1.5),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
            Child = new TextBlock { Text = "PASS-THROUGH", FontSize = 8.5, FontWeight = FontWeights.ExtraBold, Foreground = UiTheme.Brush("#FFB84D") }
        };
        row.Children.Add(_passThroughBadge);

        _itemsHost = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var stripScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxWidth = 840,
            Content = _itemsHost
        };
        UiFactory.EnableHorizontalWheelScroll(stripScroll);
        row.Children.Add(stripScroll);

        var openBtn = UiFactory.ActionButton("", () => _ctrl.ToggleHud(forceOpen: true), "#16FFFFFF", "#D0FFFFFF", 11, 7, 4, "Open Full HUD (Ctrl+Alt+Win+/)", 99, "\uF0E2");
        openBtn.Margin = new Thickness(8, 0, 4, 0);
        row.Children.Add(openBtn);
        row.Children.Add(UiFactory.ActionButton("", () => _ctrl.TogglePinnedStrip(), "#16FFFFFF", "#99FFFFFF", 9.5, 7, 4, "Hide Practice Strip (Ctrl+Alt+Win+H)", 99, "\uE8BB"));

        Content = new Border
        {
            CornerRadius = new CornerRadius(99),
            Background = UiTheme.Brush("#0A0D14", 0.88),
            BorderBrush = UiTheme.Brush("#2EFFFFFF"),
            BorderThickness = new Thickness(0.9),
            Padding = new Thickness(14, 7, 12, 7),
            Margin = new Thickness(8),
            Effect = UiTheme.WindowShadow,
            Child = row
        };

        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed && !_ctrl.State.Settings.PinnedStripClickThrough) DragMove(); };
        SourceInitialized += (_, _) => Win32WindowHelper.ApplyAmbientStyles(this, clickThrough: _ctrl.State.Settings.PinnedStripClickThrough, noActivate: true);

        _onStateChanged = () => { if (IsVisible) RefreshStrip(); };
        _ctrl.StateChanged += _onStateChanged;
        Closed += (_, _) => _ctrl.StateChanged -= _onStateChanged;
    }

    public void ShowAndRefresh()
    {
        Show();
        RefreshStrip();
    }

    public void RefreshStrip()
    {
        var pinSet = new HashSet<string>(_ctrl.State.PinnedIds, StringComparer.OrdinalIgnoreCase);
        string activeId = _ctrl.CanonicalActiveAppId;
        var pinned = _ctrl.AllKnownShortcuts()
            .Where(s => pinSet.Contains(s.Id))
            .OrderByDescending(s => s.AppId.Equals(activeId, StringComparison.OrdinalIgnoreCase) || s.IsGlobal)
            .ThenBy(s => s.AppName)
            .Take(7)
            .ToList();

        bool passThrough = _ctrl.State.Settings.PinnedStripClickThrough;
        _passThroughBadge.Visibility = passThrough ? Visibility.Visible : Visibility.Collapsed;

        string sig = $"{passThrough}|{string.Join(",", pinned.Select(p => $"{p.Id}:{p.KeyString}"))}";
        if (sig != _lastRenderedSignature)
        {
            _lastRenderedSignature = sig;
            _itemsHost.Children.Clear();
            if (pinned.Count == 0)
            {
                _itemsHost.Children.Add(new TextBlock
                {
                    Text = "Pin shortcuts with ★ in HUD to keep them here",
                    FontSize = 11,
                    Foreground = UiTheme.Brush("#80FFFFFF"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(2, 0, 4, 0)
                });
            }
            else
            {
                foreach (var item in pinned)
                {
                    var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    sp.Children.Add(UiFactory.BuildKeycapStrip(item.Tokens, KeycapSize.Compact));
                    sp.Children.Add(new TextBlock
                    {
                        Text = item.Title,
                        FontSize = 11,
                        FontWeight = FontWeights.Medium,
                        Foreground = UiTheme.Brush("#EBFFFFFF"),
                        Margin = new Thickness(6, 0, 0, 0),
                        MaxWidth = 140,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    _itemsHost.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(8),
                        Background = UiTheme.Brush("#14FFFFFF"),
                        Padding = new Thickness(7, 3.5, 8, 3.5),
                        Margin = new Thickness(0, 0, 6, 0),
                        ToolTip = $"{item.AppName}: {item.Description}",
                        Child = sp
                    });
                }
            }
        }

        UpdateLayout();
        if (!_positioned && ActualWidth > 0 && ActualHeight > 0)
        {
            _positioned = true;
            var wa = Win32WindowHelper.GetActiveMonitorWorkAreaDip(this);
            Left = wa.Left + (wa.Width - ActualWidth) / 2;
            Top = wa.Bottom - ActualHeight - 12; // Bottom-center parity with macOS KeySight!
        }
    }

    public void SetClickThrough(bool clickThrough)
    {
        Win32WindowHelper.ApplyAmbientStyles(this, clickThrough: clickThrough, noActivate: true);
        _passThroughBadge.Visibility = clickThrough ? Visibility.Visible : Visibility.Collapsed;
    }
}

/// <summary>
/// 4. XRayOverlayWindow — Full-screen translucent scrim anchoring glowing keycap badges directly
/// over matched visible UI Automation controls in the active Windows app + bottom Legend Card!
/// </summary>
public sealed class XRayOverlayWindow : Window
{
    private readonly KeySightController _ctrl;
    private readonly Canvas _badgeCanvas;
    private readonly Border _legendBorder;
    private readonly TextBlock _legendTitle;
    private readonly StackPanel _legendEssentials;

    public XRayOverlayWindow(KeySightController controller)
    {
        _ctrl = controller;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = UiTheme.Brush("#2B000000");
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        FontFamily = UiTheme.SansFont;

        SourceInitialized += (_, _) => Win32WindowHelper.ApplyAmbientStyles(this, clickThrough: false, noActivate: false);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { _ctrl.HideXRay(); e.Handled = true; } };
        MouseLeftButtonDown += (_, _) => _ctrl.HideXRay();

        var root = new Grid();
        _badgeCanvas = new Canvas();
        root.Children.Add(_badgeCanvas);

        var legendStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var vf = UiFactory.FluentGlyph("\uE7C8", 13.5, "#58F2C8");
        vf.Margin = new Thickness(0, 0, 7, 0);
        legendStack.Children.Add(vf);
        _legendTitle = new TextBlock { FontSize = 12, FontWeight = FontWeights.ExtraBold, Foreground = UiTheme.Brush("#FFFFFF"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        legendStack.Children.Add(_legendTitle);

        _legendEssentials = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var essScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Margin = new Thickness(0, 0, 12, 0),
            Content = _legendEssentials
        };
        UiFactory.EnableHorizontalWheelScroll(essScroll);
        legendStack.Children.Add(essScroll);

        var hudBtn = UiFactory.ActionButton("Full HUD", () => { _ctrl.HideXRay(); _ctrl.ToggleHud(forceOpen: true); }, "#58F2C8", "#06090F", 11, 10, 5);
        hudBtn.Margin = new Thickness(0, 0, 6, 0);
        legendStack.Children.Add(hudBtn);
        legendStack.Children.Add(UiFactory.ActionButton("Close (Esc)", () => _ctrl.HideXRay(), "#20FFFFFF", "#FFFFFF", 11, 10, 5));

        _legendBorder = new Border
        {
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(24, 0, 24, 26),
            CornerRadius = new CornerRadius(16),
            Background = UiTheme.Brush("#0C1018", 0.94),
            BorderBrush = UiTheme.Brush("#58F2C8", 0.5),
            BorderThickness = new Thickness(1.2),
            Padding = new Thickness(16, 10, 16, 10),
            Effect = UiTheme.WindowShadow,
            Child = legendStack
        };
        _legendBorder.MouseLeftButtonDown += (_, e) => e.Handled = true;
        root.Children.Add(_legendBorder);
        Content = root;
    }

    public void ShowXRay()
    {
        // Target the exact monitor hosting the active window and use its per-monitor DPI scale!
        var (mon, scaleX, scaleY) = Win32WindowHelper.GetMonitorFullBoundsAndScaleForHwnd(_ctrl.ActiveWindowHwnd, this);
        Left = mon.Left; Top = mon.Top; Width = mon.Width; Height = mon.Height;
        _legendBorder.MaxWidth = Math.Max(420, Width - 48);
        Show(); Activate();

        _badgeCanvas.Children.Clear();
        foreach (var b in _ctrl.XRayBadges)
        {
            double dipX = (b.ScreenRect.Left + b.ScreenRect.Width / 2) * scaleX - Left;
            double dipY = (b.ScreenRect.Top + b.ScreenRect.Height / 2) * scaleY - Top;
            if (dipX < 0 || dipX > Width || dipY < 0 || dipY > Height) continue;

            var badgeBox = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
            badgeBox.Children.Add(UiFactory.BuildKeycapStrip(b.Shortcut.Tokens, KeycapSize.Compact, highlight: true));
            badgeBox.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(99),
                Background = UiTheme.Brush("#D6000000"),
                Padding = new Thickness(6, 1.5, 6, 1.5),
                Margin = new Thickness(0, 2, 0, 0),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Child = new TextBlock { Text = b.Shortcut.Title, FontSize = 9.5, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.Brush("#FFFFFF") }
            });
            badgeBox.ToolTip = $"{b.Shortcut.Title}: {b.Shortcut.Description}";
            Canvas.SetLeft(badgeBox, Math.Clamp(dipX - 38, 12, Math.Max(12, Width - 160)));
            Canvas.SetTop(badgeBox, Math.Clamp(dipY - 18, 12, Math.Max(12, Height - 95)));
            _badgeCanvas.Children.Add(badgeBox);
        }

        _legendTitle.Text = $"X-RAY · {_ctrl.ActiveAppName}  ({_ctrl.XRayBadges.Count} UI controls mapped)";
        _legendEssentials.Children.Clear();
        foreach (var item in _ctrl.ShortcutsForActiveApp().Where(s => s.Essential).Take(8))
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            p.Children.Add(UiFactory.BuildKeycapStrip(item.Tokens, KeycapSize.Compact));
            p.Children.Add(new TextBlock { Text = item.Title, FontSize = 11, Foreground = UiTheme.Brush("#E6FFFFFF"), Margin = new Thickness(5, 0, 0, 0), MaxWidth = 130, TextTrimming = TextTrimming.CharacterEllipsis });
            _legendEssentials.Children.Add(new Border { CornerRadius = new CornerRadius(7), Background = UiTheme.Brush("#14FFFFFF"), Padding = new Thickness(7, 4, 7, 4), Margin = new Thickness(0, 0, 6, 0), Child = p });
        }
    }
}
