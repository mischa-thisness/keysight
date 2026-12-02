using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using KeySightWin.Catalog;
using KeySightWin.Engine;
using KeySightWin.Models;
using Brushes = System.Windows.Media.Brushes;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Orientation = System.Windows.Controls.Orientation;

namespace KeySightWin.UI;

/// <summary>
/// Floating Dark-Glass Interactive Context HUD Overlay — 1:1 visual &amp; UX parity with macOS ContextHUDView.swift:
/// Smooth fade-in/out (140ms / 110ms), resizable dark-glass shell, draggable header, real native app icons,
/// debounced fuzzy search (Ctrl+F), adaptive 2/3-column grid, hover-revealed zero-jump row actions, and double-click execution!
/// </summary>
public sealed class ContextHudWindow : Window
{
    private readonly KeySightController _ctrl;
    private readonly Func<bool>? _shouldSuppressDeactivateHide;
    private readonly Border _shell;
    private readonly System.Windows.Controls.Image _appIconImg;
    private readonly TextBlock _appTitleTxt;
    private readonly Border _peekBadge;
    private readonly Border _liveMenuBadge;
    private readonly TextBlock _liveMenuBadgeTxt;
    private readonly System.Windows.Controls.Button _pinPeekBtn;
    private readonly System.Windows.Controls.Button _stripBtn;
    private readonly Border _q12Dot;
    private readonly StackPanel _scopeBar;
    private readonly System.Windows.Controls.TextBox _searchBox;
    private readonly TextBlock _searchPlaceholder;
    private readonly System.Windows.Controls.Button _clearSearchBtn;
    private readonly TextBlock _countBadgeTxt;
    private readonly StackPanel _categoryBar;
    private readonly System.Windows.Controls.CheckBox _hideMasteredCb;
    private readonly Border _hooksWarningBanner;
    private readonly Border _allAppsHost;
    private readonly StackPanel _allAppsPanel;
    private readonly Border _runningAppsHost;
    private readonly StackPanel _runningAppsPanel;
    private readonly WrapPanel _cardsWrap;
    private readonly ScrollViewer _scrollViewer;
    private readonly TextBlock _footerStatsTxt;
    private readonly System.Windows.Controls.Button _footerConflictsBtn;
    private readonly TextBlock _footerPtTxt;
    private readonly DispatcherTimer _searchDebounceTimer;
    private readonly Action _onStateChanged;

    private bool _suppressSearchEvent;
    private bool _suppressHideMasteredEvent;
    private bool _hasShownOnce;
    private double _lastCardLayoutWidth;

    private volatile bool _isVisibleForHitTest;
    private int _physLeft;
    private int _physTop;
    private int _physRight;
    private int _physBottom;

    public bool AllowClose { get; set; }

    public ContextHudWindow(KeySightController controller, Func<bool>? shouldSuppressDeactivateHide = null)
    {
        _ctrl = controller;
        _shouldSuppressDeactivateHide = shouldSuppressDeactivateHide;

        Title = "KeySight HUD";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        Width = 1180;
        Height = 760;
        MinWidth = 760;
        MinHeight = 480;
        FontFamily = UiTheme.SansFont;

        _searchDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
        _searchDebounceTimer.Tick += (_, _) =>
        {
            _searchDebounceTimer.Stop();
            _ctrl.SearchQuery = _searchBox!.Text;
            RefreshView();
        };

        PreviewKeyDown += OnPreviewKeyDown;
        Closing += (_, e) =>
        {
            if (!AllowClose)
            {
                e.Cancel = true;
                _ctrl.HideHud();
            }
        };
        Deactivated += (_, _) =>
        {
            if (!_ctrl.IsHudPeekMode && IsVisible && !(_shouldSuppressDeactivateHide?.Invoke() ?? false))
                _ctrl.HideHud();
        };
        LocationChanged += (_, _) => UpdateCachedPhysicalBounds();
        IsVisibleChanged += (_, _) => UpdateCachedPhysicalBounds();
        SizeChanged += (_, _) =>
        {
            UpdateCachedPhysicalBounds();
            UpdateCardWidthsForResize();
        };

        var rootGrid = new Grid();
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Scope + Search
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Warning / All Apps / Running Apps
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Category Chips
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Grid
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Footer

        // --- Row 0: Draggable Header ---
        var header = new DockPanel { Margin = new Thickness(18, 14, 18, 10), Background = Brushes.Transparent };
        header.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };

        var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(rightBtns, Dock.Right);

        rightBtns.Children.Add(WithGap(UiFactory.ActionButton("Train", () => _ctrl.OpenTrainer(TrainerTab.LiveArena), "#5865F2", "#FFFFFF", tooltip: "Interactive Live Keypress Trainer (Ctrl+Alt+Win+L)", fluentIcon: "\uE7FC")));
        rightBtns.Children.Add(WithGap(UiFactory.ActionButton("X-Ray", () => { _ctrl.HideHud(); _ctrl.ToggleXRay(); }, tooltip: "Spatial X-Ray On-UI Badges (Ctrl+Alt+Win+X)", fluentIcon: "\uE7C8")));
        _stripBtn = UiFactory.ActionButton("Strip", () => _ctrl.TogglePinnedStrip(), tooltip: "Toggle Always-On Pinned Practice Strip (Ctrl+Alt+Win+H)", fluentIcon: "\uE718");
        rightBtns.Children.Add(WithGap(_stripBtn));

        var q12Content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _q12Dot = new Border { Width = 6.5, Height = 6.5, CornerRadius = new CornerRadius(4), Background = UiTheme.Brush("#55FFFFFF"), Margin = new Thickness(0, 0, 5, 0) };
        q12Content.Children.Add(_q12Dot);
        q12Content.Children.Add(new TextBlock { Text = "Q12 HE", FontWeight = FontWeights.SemiBold, FontSize = 11.5, Foreground = UiTheme.Brush("#F0FFFFFF") });
        var q12Btn = new System.Windows.Controls.Button
        {
            Content = q12Content,
            Background = UiTheme.Brush("#1AFFFFFF"),
            BorderBrush = UiTheme.Brush("#28FFFFFF"),
            BorderThickness = new Thickness(0.8),
            Padding = new Thickness(10, 5, 10, 5),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = "Keychron Q12 HE Live Firmware Studio (Ctrl+Alt+Win+G)",
            Template = UiFactory.BuildRoundedButtonTemplate(8)
        };
        q12Btn.Click += (_, _) => _ctrl.OpenKeychronStudio();
        rightBtns.Children.Add(WithGap(q12Btn));

        rightBtns.Children.Add(WithGap(UiFactory.ActionButton("", () => _ctrl.OpenEditor(null), padH: 8, tooltip: "Add Custom Shortcut", fluentIcon: "\uE710")));
        rightBtns.Children.Add(WithGap(UiFactory.ActionButton("", () =>
        {
            _ = _ctrl.ReloadLiveConfigAsync(includeWin32Probes: true, reason: "manual rescan"); // refreshes the view when applied
            _ctrl.RefreshRunningApps();
            _ = _ctrl.KeychronEngine.RefreshAsync(notifyIfUnchanged: true);
            _ctrl.RefreshLiveMenusForActiveApp(force: true);
            RefreshView();
        }, padH: 8, tooltip: "Rescan Live UI Menus, Configs & Q12 HE EEPROM", fluentIcon: "\uE72C")));
        rightBtns.Children.Add(WithGap(UiFactory.ActionButton("", () => _ctrl.OpenSettings(), padH: 8, tooltip: "KeySight Settings", fluentIcon: "\uE713")));
        _pinPeekBtn = UiFactory.ActionButton("Pin", () => _ctrl.PinPeekHud(), "#58F2C8", "#070A10", tooltip: "Pin Peek HUD Open (Space)");
        _pinPeekBtn.Visibility = Visibility.Collapsed;
        rightBtns.Children.Add(WithGap(_pinPeekBtn));
        rightBtns.Children.Add(UiFactory.ActionButton("", () => _ctrl.HideHud(), "#18FFFFFF", "#B8FFFFFF", fontSize: 10, padH: 8, padV: 6, radius: 99, tooltip: "Close Overlay (Esc)", fluentIcon: "\uE8BB"));
        header.Children.Add(rightBtns);

        var leftTitle = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _appIconImg = new System.Windows.Controls.Image { Width = 26, Height = 26, Source = TrayIconRenderer.GetWpfAppIcon() };
        leftTitle.Children.Add(new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(7),
            ClipToBounds = true, Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _appIconImg
        });

        var titleTextCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _appTitleTxt = new TextBlock { Text = "Antigravity", FontSize = 15.5, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush("#FFFFFF"), VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(_appTitleTxt);

        _peekBadge = new Border
        {
            CornerRadius = new CornerRadius(99),
            Background = UiTheme.Brush("#58F2C8", 0.18),
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(8, 0, 0, 0),
            Visibility = Visibility.Collapsed,
            Child = new TextBlock { Text = "PEEK · Tap Space to Pin", FontSize = 10, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush("#58F2C8") }
        };
        titleRow.Children.Add(_peekBadge);

        _liveMenuBadgeTxt = new TextBlock { Text = "", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.Brush("#5CE0B2") };
        _liveMenuBadge = new Border
        {
            CornerRadius = new CornerRadius(99),
            Background = UiTheme.Brush("#5CE0B2", 0.14),
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(8, 0, 0, 0),
            Visibility = Visibility.Collapsed,
            Child = _liveMenuBadgeTxt
        };
        titleRow.Children.Add(_liveMenuBadge);
        titleTextCol.Children.Add(titleRow);
        titleTextCol.Children.Add(new TextBlock
        {
            Text = "Every feature, shortcut & plain-English action · live-synced with PowerToys, Raycast, Hex, BeamWin, WarpKM & Q12 HE",
            FontSize = 11,
            Foreground = UiTheme.Brush("#8EFFFFFF"),
            Margin = new Thickness(0, 1.5, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        leftTitle.Children.Add(titleTextCol);
        header.Children.Add(leftTitle);
        Grid.SetRow(header, 0);
        rootGrid.Children.Add(header);

        // --- Row 1: Scope Tabs & Debounced Fuzzy Search ---
        var scopeRow = new DockPanel { Margin = new Thickness(18, 0, 18, 9) };
        var searchBorder = new Border
        {
            Width = 370,
            CornerRadius = new CornerRadius(10),
            Background = UiTheme.Brush("#14FFFFFF"),
            BorderBrush = UiTheme.Brush("#4458F2C8"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 5, 8, 5),
            Margin = new Thickness(10, 0, 0, 0)
        };
        DockPanel.SetDock(searchBorder, Dock.Right);
        var searchInner = new DockPanel();

        _countBadgeTxt = new TextBlock { Text = "0", FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush("#99FFFFFF") };
        var countPill = new Border { CornerRadius = new CornerRadius(99), Background = UiTheme.Brush("#16FFFFFF"), Padding = new Thickness(6, 1.5, 6, 1.5), Margin = new Thickness(4, 0, 0, 0), Child = _countBadgeTxt, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(countPill, Dock.Right);
        searchInner.Children.Add(countPill);

        _clearSearchBtn = UiFactory.ActionButton("", () =>
        {
            _searchDebounceTimer.Stop();
            _searchBox!.Text = "";
            _ctrl.SearchQuery = "";
            _searchBox.Focus();
            RefreshView();
        }, "#00FFFFFF", "#8EFFFFFF", 9.5, 4, 2, "Clear search (Esc)", 99, "\uE8BB");
        _clearSearchBtn.BorderThickness = new Thickness(0);
        _clearSearchBtn.Visibility = Visibility.Collapsed;
        DockPanel.SetDock(_clearSearchBtn, Dock.Right);
        searchInner.Children.Add(_clearSearchBtn);

        var mag = UiFactory.FluentGlyph("\uE721", 11.5, "#80FFFFFF");
        mag.Margin = new Thickness(0, 0, 7, 0);
        DockPanel.SetDock(mag, Dock.Left);
        searchInner.Children.Add(mag);

        var searchOverlay = new Grid();
        _searchPlaceholder = new TextBlock
        {
            Text = "Search any app, feature, or key (Ctrl+F)…",
            FontSize = 12,
            Foreground = UiTheme.Brush("#66FFFFFF"),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        _searchBox = new System.Windows.Controls.TextBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = UiTheme.Brush("#FFFFFF"),
            CaretBrush = UiTheme.Brush("#58F2C8"),
            FontSize = 12.5,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        _searchBox.TextChanged += (_, _) =>
        {
            bool empty = string.IsNullOrEmpty(_searchBox.Text);
            _searchPlaceholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            _clearSearchBtn.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            if (_suppressSearchEvent) return;
            if (empty)
            {
                _searchDebounceTimer.Stop();
                _ctrl.SearchQuery = "";
                RefreshView();
            }
            else
            {
                _searchDebounceTimer.Stop();
                _searchDebounceTimer.Start();
            }
        };
        searchOverlay.Children.Add(_searchPlaceholder);
        searchOverlay.Children.Add(_searchBox);
        searchInner.Children.Add(searchOverlay);
        searchBorder.Child = searchInner;
        scopeRow.Children.Add(searchBorder);

        var scopeScroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _scopeBar = new StackPanel { Orientation = Orientation.Horizontal };
        scopeScroll.Content = _scopeBar;
        UiFactory.EnableHorizontalWheelScroll(scopeScroll);
        scopeRow.Children.Add(scopeScroll);
        Grid.SetRow(scopeRow, 1);
        rootGrid.Children.Add(scopeRow);

        // --- Row 2: Hooks Warning / All Apps / Running Apps Strip ---
        var barsStack = new StackPanel();

        var warnRow = new DockPanel();
        var warnSettingsBtn = UiFactory.ActionButton("Settings", () => _ctrl.OpenSettings(), "#28FFB84D", "#FFD699", fontSize: 10.5, padH: 9, padV: 3);
        DockPanel.SetDock(warnSettingsBtn, Dock.Right);
        warnRow.Children.Add(warnSettingsBtn);
        var warnLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var warnIc = UiFactory.FluentGlyph("\uE7BA", 12, "#FFB84D");
        warnIc.Margin = new Thickness(0, 0, 7, 0);
        warnLeft.Children.Add(warnIc);
        warnLeft.Children.Add(new TextBlock
        {
            Text = "Low-level input hooks are paused — Hold-Ctrl Peek, Modifier Ribbon & Mouse Coach require active hooks (restart elevated via \\KeySightWin-Tray).",
            FontSize = 11,
            Foreground = UiTheme.Brush("#FFD699"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        warnRow.Children.Add(warnLeft);
        _hooksWarningBanner = new Border
        {
            Margin = new Thickness(18, 0, 18, 8),
            Padding = new Thickness(10, 5, 10, 5),
            CornerRadius = new CornerRadius(9),
            Background = UiTheme.Brush("#FFB84D", 0.12),
            BorderBrush = UiTheme.Brush("#FFB84D", 0.35),
            BorderThickness = new Thickness(0.8),
            Visibility = Visibility.Collapsed,
            Child = warnRow
        };
        barsStack.Children.Add(_hooksWarningBanner);

        _allAppsPanel = new StackPanel { Orientation = Orientation.Horizontal };
        var allAppsScroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _allAppsPanel };
        UiFactory.EnableHorizontalWheelScroll(allAppsScroll);
        _allAppsHost = new Border
        {
            Margin = new Thickness(18, 0, 18, 8),
            Visibility = Visibility.Collapsed,
            Child = allAppsScroll
        };
        barsStack.Children.Add(_allAppsHost);

        _runningAppsPanel = new StackPanel { Orientation = Orientation.Horizontal };
        var runningRow = new DockPanel();
        var loadedLbl = new TextBlock { Text = "LOADED APPS:", FontSize = 9.5, FontWeight = FontWeights.ExtraBold, Foreground = UiTheme.Brush("#73FFFFFF"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        DockPanel.SetDock(loadedLbl, Dock.Left);
        runningRow.Children.Add(loadedLbl);
        var runningScroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _runningAppsPanel };
        UiFactory.EnableHorizontalWheelScroll(runningScroll);
        runningRow.Children.Add(runningScroll);
        _runningAppsHost = new Border { Margin = new Thickness(18, 0, 18, 8), Visibility = Visibility.Collapsed, Child = runningRow };
        barsStack.Children.Add(_runningAppsHost);
        Grid.SetRow(barsStack, 2);
        rootGrid.Children.Add(barsStack);

        // --- Row 3: Category Filter Chips + Hide Mastered ---
        var catDock = new DockPanel { Margin = new Thickness(18, 0, 18, 9) };
        _hideMasteredCb = new System.Windows.Controls.CheckBox
        {
            Content = "Hide Mastered",
            Foreground = UiTheme.Brush("#B8FFFFFF"),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0)
        };
        _hideMasteredCb.Checked += (_, _) => { if (!_suppressHideMasteredEvent) _ctrl.UpdateSettings(s => s.HideMasteredInHud = true); };
        _hideMasteredCb.Unchecked += (_, _) => { if (!_suppressHideMasteredEvent) _ctrl.UpdateSettings(s => s.HideMasteredInHud = false); };
        DockPanel.SetDock(_hideMasteredCb, Dock.Right);
        catDock.Children.Add(_hideMasteredCb);

        _categoryBar = new StackPanel { Orientation = Orientation.Horizontal };
        var catScroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _categoryBar };
        UiFactory.EnableHorizontalWheelScroll(catScroll);
        catDock.Children.Add(catScroll);
        Grid.SetRow(catDock, 3);
        rootGrid.Children.Add(catDock);

        // --- Row 4: Adaptive 2/3-Column Card Grid ---
        _cardsWrap = new WrapPanel { Margin = new Thickness(14, 10, 14, 14), Orientation = Orientation.Horizontal };
        _scrollViewer = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            BorderBrush = UiTheme.Brush("#1AFFFFFF"),
            BorderThickness = new Thickness(0, 1, 0, 1),
            Content = _cardsWrap
        };
        Grid.SetRow(_scrollViewer, 4);
        rootGrid.Children.Add(_scrollViewer);

        // --- Row 5: Footer ---
        var footerBorder = new Border
        {
            Background = UiTheme.Brush("#3D000000"),
            CornerRadius = new CornerRadius(0, 0, 18, 18),
            Padding = new Thickness(18, 9, 18, 9)
        };
        var footerDock = new DockPanel();
        var hintTxt = new TextBlock
        {
            Text = "Hold Left Ctrl Peek · Ctrl+Alt+Win+/ HUD · +L Train · +X X-Ray · +G Q12 HE",
            FontFamily = UiTheme.MonoFont,
            FontSize = 10.5,
            Foreground = UiTheme.Brush("#73FFFFFF"),
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(hintTxt, Dock.Right);
        footerDock.Children.Add(hintTxt);

        var footLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _footerStatsTxt = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.Brush("#D0FFFFFF"), VerticalAlignment = VerticalAlignment.Center };
        _footerConflictsBtn = UiFactory.ActionButton("0 conflicts", () =>
        {
            _ctrl.HudScope = HudScope.AuditConflicts;
            _ctrl.SelectedCategory = "All";
            _ctrl.SearchQuery = "";
            RefreshView();
        }, "#24FFB84D", "#FFB84D", fontSize: 10.5, padH: 8, padV: 2, tooltip: "Open Shortcut Audit & Conflicts View", radius: 99, fluentIcon: "\uE7BA");
        _footerConflictsBtn.Margin = new Thickness(10, 0, 0, 0);
        _footerPtTxt = new TextBlock { FontSize = 10.5, Foreground = UiTheme.Brush("#C59BFF"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        footLeft.Children.Add(_footerStatsTxt);
        footLeft.Children.Add(_footerConflictsBtn);
        footLeft.Children.Add(_footerPtTxt);
        footerDock.Children.Add(footLeft);
        footerBorder.Child = footerDock;
        Grid.SetRow(footerBorder, 5);
        rootGrid.Children.Add(footerBorder);

        _shell = new Border
        {
            CornerRadius = new CornerRadius(20),
            Background = UiTheme.Brush("#0B0E16", 0.94),
            BorderBrush = UiTheme.GlassBorderGrad,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(14),
            Effect = UiTheme.WindowShadow,
            Child = rootGrid
        };
        Content = _shell;

        _onStateChanged = () => { if (IsVisible) RefreshView(); };
        _ctrl.StateChanged += _onStateChanged;
        Closed += (_, _) =>
        {
            _searchDebounceTimer.Stop();
            _ctrl.StateChanged -= _onStateChanged;
            _isVisibleForHitTest = false;
        };
    }

    public bool ContainsPhysicalPoint(int x, int y)
    {
        if (!_isVisibleForHitTest) return false;
        int l = Volatile.Read(ref _physLeft);
        int t = Volatile.Read(ref _physTop);
        int r = Volatile.Read(ref _physRight);
        int b = Volatile.Read(ref _physBottom);
        return x >= l && x <= r && y >= t && y <= b;
    }

    private void UpdateCachedPhysicalBounds()
    {
        if (IsVisible && Win32WindowHelper.TryGetWindowPhysicalRect(this, out int l, out int t, out int r, out int b))
        {
            Volatile.Write(ref _physLeft, l);
            Volatile.Write(ref _physTop, t);
            Volatile.Write(ref _physRight, r);
            Volatile.Write(ref _physBottom, b);
            _isVisibleForHitTest = true;
        }
        else
        {
            _isVisibleForHitTest = false;
        }
    }

    public void UpdateOpacity(double opacity)
    {
        _shell.Background = UiTheme.Brush("#0B0E16", Math.Clamp(opacity, 0.72, 0.99));
    }

    public void ShowOverlay(bool activateForSearch)
    {
        bool wasVisible = IsVisible;
        var wa = Win32WindowHelper.GetActiveMonitorWorkAreaDip(this);
        if (!wasVisible)
        {
            if (!_hasShownOnce)
            {
                Width = Math.Min(1200, Math.Max(840, wa.Width * 0.78));
                Height = Math.Min(780, Math.Max(540, wa.Height * 0.80));
                _hasShownOnce = true;
            }
            else
            {
                Width = Math.Min(Width, Math.Max(MinWidth, wa.Width - 24));
                Height = Math.Min(Height, Math.Max(MinHeight, wa.Height - 24));
            }
            Left = wa.Left + (wa.Width - Width) / 2;
            Top = wa.Top + (wa.Height - Height) / 2;
        }

        UpdateOpacity(_ctrl.State.Settings.HudOpacity);
        RefreshView();

        BeginAnimation(OpacityProperty, null);
        if (!wasVisible)
        {
            ShowActivated = activateForSearch;
            Opacity = 0;
            Show();
            UpdateCachedPhysicalBounds();
            if (activateForSearch)
            {
                Activate();
                _searchBox.Focus();
                _searchBox.CaretIndex = _searchBox.Text.Length;
            }
            var anim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            Opacity = 1;
            BeginAnimation(OpacityProperty, anim);
        }
        else
        {
            Opacity = 1;
            if (activateForSearch)
            {
                Activate();
                _searchBox.Focus();
                _searchBox.CaretIndex = _searchBox.Text.Length;
            }
            UpdateCachedPhysicalBounds();
        }
    }

    public void HideOverlayAnimated()
    {
        _isVisibleForHitTest = false;
        _searchDebounceTimer.Stop();
        if (!IsVisible) return;
        var anim = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(110)) { FillBehavior = FillBehavior.Stop };
        anim.Completed += (_, _) =>
        {
            if (!_ctrl.IsHudVisible)
            {
                Hide();
                _isVisibleForHitTest = false;
            }
        };
        BeginAnimation(OpacityProperty, anim);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            _searchBox.Focus();
            _searchBox.SelectAll();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape)
        {
            if (!string.IsNullOrEmpty(_searchBox.Text))
            {
                _searchDebounceTimer.Stop();
                _suppressSearchEvent = true;
                _searchBox.Text = "";
                _searchPlaceholder.Visibility = Visibility.Visible;
                _clearSearchBtn.Visibility = Visibility.Collapsed;
                _suppressSearchEvent = false;
                _ctrl.SearchQuery = "";
                RefreshView();
            }
            else
            {
                _ctrl.HideHud();
            }
            e.Handled = true;
        }
    }

    private double ComputeCardWidth()
    {
        double hostW = ActualWidth > 100 ? ActualWidth : Width;
        double avail = Math.Max(480, hostW - 76);
        int cols = avail >= 1040 ? 3 : 2;
        return Math.Max(260, Math.Floor(avail / cols) - 12);
    }

    private void UpdateCardWidthsForResize()
    {
        if (!IsVisible || _cardsWrap.Children.Count == 0) return;
        double w = ActualWidth > 100 ? ActualWidth : Width;
        if (Math.Abs(w - _lastCardLayoutWidth) < 4) return;
        _lastCardLayoutWidth = w;
        double cardWidth = ComputeCardWidth();
        foreach (UIElement child in _cardsWrap.Children)
        {
            if (child is Border card && card.Tag as string == "section_card")
                card.Width = cardWidth;
        }
    }

    public void RefreshView()
    {
        _appTitleTxt.Text = _ctrl.ActiveAppName;
        _appIconImg.Source = AppIconCache.GetIcon(_ctrl.ActiveAppPid, _ctrl.ActiveAppProcess) ?? TrayIconRenderer.GetWpfAppIcon();
        _peekBadge.Visibility = _ctrl.IsHudPeekMode ? Visibility.Visible : Visibility.Collapsed;
        _pinPeekBtn.Visibility = _ctrl.IsHudPeekMode ? Visibility.Visible : Visibility.Collapsed;
        _hooksWarningBanner.Visibility = _ctrl.EventEngine.IsRunning ? Visibility.Collapsed : Visibility.Visible;

        int liveCount = _ctrl.LiveMenuShortcuts.Count;
        _liveMenuBadge.Visibility = liveCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        _liveMenuBadgeTxt.Text = $"{liveCount} Live UI Keys";

        _q12Dot.Background = _ctrl.KeychronSnapshot != null ? UiTheme.Brush("#45E6A6") : UiTheme.Brush("#55FFFFFF");
        _stripBtn.Background = _ctrl.IsPinnedStripVisible ? UiTheme.Brush("#38FFD166") : UiTheme.Brush("#1AFFFFFF");

        _suppressSearchEvent = true;
        if (_searchBox.Text != _ctrl.SearchQuery) _searchBox.Text = _ctrl.SearchQuery;
        bool emptyQ = string.IsNullOrEmpty(_searchBox.Text);
        _searchPlaceholder.Visibility = emptyQ ? Visibility.Visible : Visibility.Collapsed;
        _clearSearchBtn.Visibility = emptyQ ? Visibility.Collapsed : Visibility.Visible;
        _suppressSearchEvent = false;

        _suppressHideMasteredEvent = true;
        _hideMasteredCb.IsChecked = _ctrl.State.Settings.HideMasteredInHud;
        _suppressHideMasteredEvent = false;

        int conflicts = _ctrl.AuditEntries.Count(a => a.IsConflict);

        // Scope Pills with crisp Segoe Fluent Icons
        _scopeBar.Children.Clear();
        foreach (HudScope scope in Enum.GetValues<HudScope>())
        {
            bool sel = _ctrl.HudScope == scope;
            string icon = scope switch
            {
                HudScope.ActiveApp => "\uE737",
                HudScope.ActivePlus => "\uE81E",
                HudScope.GlobalOnly => "\uE774",
                HudScope.LiveMenus => "\uE700",
                HudScope.AllApps => "\uF0E2",
                HudScope.Practicing => "\uE735",
                HudScope.Missed => "\uE962",
                HudScope.AuditConflicts => "\uE7BA",
                _ => "\uE81E"
            };
            string pillText = scope == HudScope.AuditConflicts && conflicts > 0
                ? $"{scope.Label()} ({conflicts})"
                : scope.Label();
            var btn = UiFactory.PillButton(pillText, () =>
            {
                _ctrl.HudScope = scope;
                _ctrl.SelectedCategory = "All";
                if (scope == HudScope.AllApps) _ctrl.SelectedAppFilterId = null;
                RefreshView();
            }, active: sel, activeHex: scope == HudScope.AuditConflicts ? "#FFB84D" : "#58F2C8", fluentIcon: icon);
            btn.Margin = new Thickness(0, 0, 5, 0);
            _scopeBar.Children.Add(btn);
        }

        // All Apps Strip
        bool showAllApps = _ctrl.HudScope == HudScope.AllApps && string.IsNullOrEmpty(_ctrl.SearchQuery);
        _allAppsHost.Visibility = showAllApps ? Visibility.Visible : Visibility.Collapsed;
        if (showAllApps)
        {
            _allAppsPanel.Children.Clear();
            var allBtn = UiFactory.PillButton("Everything", () => { _ctrl.SelectedAppFilterId = null; _ctrl.SelectedCategory = "All"; RefreshView(); }, active: _ctrl.SelectedAppFilterId == null, activeHex: "#6BA8FF", fontSize: 11, padH: 9, padV: 4);
            allBtn.Margin = new Thickness(0, 0, 5, 0);
            _allAppsPanel.Children.Add(allBtn);
            foreach (var p in CuratedCatalog.AllProfiles)
            {
                var pb = UiFactory.PillButton(p.ShortName, () => { _ctrl.SelectedAppFilterId = p.Id; _ctrl.SelectedCategory = "All"; RefreshView(); }, active: _ctrl.SelectedAppFilterId == p.Id, activeHex: p.AccentHex, fontSize: 11, padH: 9, padV: 4);
                pb.Margin = new Thickness(0, 0, 5, 0);
                _allAppsPanel.Children.Add(pb);
            }
        }

        // Loaded Running Apps Bar with real native .exe icons!
        bool showRunning = (_ctrl.HudScope is HudScope.ActiveApp or HudScope.LiveMenus) && string.IsNullOrEmpty(_ctrl.SearchQuery) && _ctrl.RunningApps.Count > 0;
        _runningAppsHost.Visibility = showRunning ? Visibility.Visible : Visibility.Collapsed;
        if (showRunning)
        {
            _runningAppsPanel.Children.Clear();
            foreach (var app in _ctrl.RunningApps.Take(16))
            {
                bool sel = string.Equals(app.ProcessName, _ctrl.ActiveAppProcess, StringComparison.OrdinalIgnoreCase);
                var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var ic = AppIconCache.GetIcon(app.Pid, app.ProcessName);
                if (ic != null)
                    sp.Children.Add(new System.Windows.Controls.Image { Source = ic, Width = 14, Height = 14, Margin = new Thickness(0, 0, 5, 0) });
                sp.Children.Add(new TextBlock { Text = app.DisplayName, FontSize = 10.5, FontWeight = sel ? FontWeights.Bold : FontWeights.Medium, Foreground = sel ? UiTheme.Brush("#070A10") : UiTheme.Brush("#D4FFFFFF") });

                var captured = app;
                var rb = new System.Windows.Controls.Button
                {
                    Content = sp,
                    Background = sel ? UiTheme.Brush("#58F2C8") : UiTheme.Brush("#12FFFFFF"),
                    BorderBrush = sel ? UiTheme.Brush("#58F2C8") : UiTheme.Brush("#20FFFFFF"),
                    BorderThickness = new Thickness(0.7),
                    Padding = new Thickness(8, 3.5, 8, 3.5),
                    Margin = new Thickness(0, 0, 5, 0),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    Template = UiFactory.BuildRoundedButtonTemplate(99)
                };
                rb.Click += (_, _) => _ctrl.InspectRunningApp(captured);
                _runningAppsPanel.Children.Add(rb);
            }
        }

        // Category Chips
        _categoryBar.Children.Clear();
        var cats = ComputeCategories();
        if (cats.Count > 2 && string.IsNullOrEmpty(_ctrl.SearchQuery))
        {
            foreach (var cat in cats)
            {
                bool sel = string.Equals(_ctrl.SelectedCategory, cat, StringComparison.OrdinalIgnoreCase);
                var cb = UiFactory.PillButton(cat, () => { _ctrl.SelectedCategory = cat; RefreshView(); }, active: sel, activeHex: "#5865F2", fontSize: 10.5, padH: 9, padV: 3);
                if (sel) cb.Foreground = UiTheme.Brush("#FFFFFF");
                cb.Margin = new Thickness(0, 0, 5, 0);
                _categoryBar.Children.Add(cb);
            }
        }

        // Adaptive 3-col / 2-col Section Cards (exact macOS adaptive 340..540 feel!)
        var items = _ctrl.FilteredHudShortcuts();
        _countBadgeTxt.Text = items.Count.ToString();
        _cardsWrap.Children.Clear();

        if (items.Count == 0)
        {
            var emptyBox = new StackPanel { Margin = new Thickness(32, 48, 32, 32), HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
            emptyBox.Children.Add(UiFactory.FluentGlyph("\uE721", 28, "#66FFFFFF"));
            emptyBox.Children.Add(new TextBlock
            {
                Text = _ctrl.HudScope == HudScope.Missed
                    ? "No mouse misses recorded yet — click a toolbar/menu button with a shortcut and KeySight will coach you automatically!"
                    : _ctrl.HudScope == HudScope.LiveMenus
                        ? "No live UI Automation shortcut controls detected on this window yet."
                        : "No shortcuts match this filter.",
                Foreground = UiTheme.Brush("#B8FFFFFF"),
                FontSize = 13,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 520,
                Margin = new Thickness(0, 10, 0, 14)
            });
            var emptyActions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
            if (!string.IsNullOrEmpty(_ctrl.SearchQuery))
            {
                var clr = UiFactory.ActionButton("Clear Search", () => { _ctrl.SearchQuery = ""; RefreshView(); }, "#58F2C8", "#05090E", 11.5, 12, 5);
                clr.Margin = new Thickness(0, 0, 8, 0);
                emptyActions.Children.Add(clr);
            }
            emptyActions.Children.Add(UiFactory.ActionButton("Show App + Global", () =>
            {
                _ctrl.HudScope = HudScope.ActivePlus;
                _ctrl.SelectedCategory = "All";
                _ctrl.SearchQuery = "";
                RefreshView();
            }, "#1AFFFFFF", "#FFFFFF", 11.5, 12, 5));
            emptyBox.Children.Add(emptyActions);
            _cardsWrap.Children.Add(emptyBox);
        }
        else
        {
            _lastCardLayoutWidth = ActualWidth > 100 ? ActualWidth : Width;
            double cardWidth = ComputeCardWidth();
            foreach (var (groupTitle, groupItems) in GroupItems(items))
                _cardsWrap.Children.Add(BuildSectionCard(groupTitle, groupItems, cardWidth));
        }

        var knownIds = new HashSet<string>(_ctrl.CuratedAndConfigShortcuts.Select(s => s.Id), StringComparer.OrdinalIgnoreCase);
        int mastered = _ctrl.State.MasteredIds.Count(id => knownIds.Contains(id));
        int total = Math.Max(1, _ctrl.CuratedAndConfigShortcuts.Count);
        _footerStatsTxt.Text = $"✓ {mastered}/{total} mastered · {_ctrl.State.TotalShortcutsUsedLive} live uses · {_ctrl.State.TotalMouseMissesCaught} mouse tips";
        _footerConflictsBtn.Visibility = conflicts > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (conflicts > 0)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var ic = UiFactory.FluentGlyph("\uE7BA", 10.5, "#FFB84D");
            ic.Margin = new Thickness(0, 0, 4, 0);
            sp.Children.Add(ic);
            sp.Children.Add(new TextBlock { Text = $"{conflicts} {(conflicts == 1 ? "conflict" : "conflicts")}", VerticalAlignment = VerticalAlignment.Center });
            _footerConflictsBtn.Content = sp;
        }
        _footerPtTxt.Text = string.IsNullOrEmpty(_ctrl.PowerToysSummary) ? "" : $"PowerToys: {_ctrl.PowerToysSummary}";
    }

    private Border BuildSectionCard(string title, List<ShortcutItem> items, double cardWidth)
    {
        var body = new StackPanel();
        var hdr = new DockPanel { Margin = new Thickness(12, 8, 12, 8) };
        var cnt = new TextBlock { Text = items.Count.ToString(), FontSize = 10, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush("#73FFFFFF") };
        DockPanel.SetDock(cnt, Dock.Right);
        hdr.Children.Add(cnt);
        hdr.Children.Add(new TextBlock { Text = title.ToUpperInvariant(), FontSize = 10.2, FontWeight = FontWeights.ExtraBold, Foreground = UiTheme.Brush("#8BB8FF"), TextTrimming = TextTrimming.CharacterEllipsis });
        body.Children.Add(new Border { Background = UiTheme.Brush("#0AFFFFFF"), CornerRadius = new CornerRadius(12, 12, 0, 0), Child = hdr });

        for (int i = 0; i < items.Count; i++)
            body.Children.Add(BuildShortcutRow(items[i], showDivider: i > 0));

        return new Border
        {
            Tag = "section_card",
            Width = cardWidth,
            CornerRadius = new CornerRadius(13),
            Background = UiTheme.Brush("#0BFFFFFF"),
            BorderBrush = UiTheme.Brush("#1AFFFFFF"),
            BorderThickness = new Thickness(0.8),
            Margin = new Thickness(5.5),
            VerticalAlignment = VerticalAlignment.Top,
            Child = body
        };
    }

    private Border BuildShortcutRow(ShortcutItem item, bool showDivider)
    {
        bool pinned = _ctrl.IsPinned(item.Id);
        bool mastered = _ctrl.IsMastered(item.Id);
        var card = _ctrl.State.Cards.TryGetValue(item.Id, out var c) ? c : new SM2CardState();
        bool showAppPill = (_ctrl.HudScope == HudScope.AllApps || !string.IsNullOrEmpty(_ctrl.SearchQuery))
                           && !string.IsNullOrWhiteSpace(item.AppName);

        var grid = new Grid { Margin = new Thickness(10, 7.5, 10, 7.5) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var dot = UiFactory.BuildMasteryDot(mastered, card.MasteryScore, card.RealWorldUses);
        dot.Margin = new Thickness(0, 2, 8, 0);
        Grid.SetColumn(dot, 0);
        grid.Children.Add(dot);

        var center = new StackPanel { Margin = new Thickness(0, 0, 7, 0) };
        var topLine = new WrapPanel { Orientation = Orientation.Horizontal };
        topLine.Children.Add(new TextBlock
        {
            Text = item.Title,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = mastered ? UiTheme.Brush("#9EFFFFFF") : UiTheme.Brush("#F5FFFFFF"),
            Margin = new Thickness(0, 0, 5, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        topLine.Children.Add(UiFactory.BuildSourceBadge(item.Source));

        if (showAppPill)
        {
            topLine.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(4),
                Background = UiTheme.Brush("#14FFFFFF"),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(4, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = item.AppName, FontSize = 8.8, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.Brush("#B8FFFFFF") }
            });
        }

        if (!string.IsNullOrEmpty(item.ConflictNote))
        {
            topLine.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(4),
                Background = UiTheme.Brush("#FFB84D", 0.20),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(4, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = $"⚠ {item.ConflictNote}", FontSize = 8.8, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush("#FFB84D") }
            });
        }

        if (card.MouseMisses > 0)
            topLine.Children.Add(new TextBlock { Text = $"  {card.MouseMisses}× miss", FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush("#FFB84D"), VerticalAlignment = VerticalAlignment.Center });
        if (item.IsDisabledOnSystem)
            topLine.Children.Add(new TextBlock { Text = " OFF", FontSize = 9, FontWeight = FontWeights.Black, Foreground = UiTheme.Brush("#FF6B6B"), VerticalAlignment = VerticalAlignment.Center });

        center.Children.Add(topLine);
        center.Children.Add(new TextBlock
        {
            Text = item.Description,
            FontSize = 10.6,
            Foreground = UiTheme.Brush("#98FFFFFF"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0)
        });
        Grid.SetColumn(center, 1);
        grid.Children.Add(center);

        var right = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var keys = UiFactory.BuildKeycapStrip(item.Tokens, KeycapSize.Compact);
        keys.HorizontalAlignment = System.Windows.HorizontalAlignment.Right;
        right.Children.Add(keys);

        StackPanel? actions = null;
        if (!item.Id.StartsWith("audit.", StringComparison.Ordinal))
        {
            // Keep row height constant (Opacity + IsHitTestVisible) so hovering never shifts layout!
            actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                Margin = new Thickness(0, 4, 0, 0),
                Opacity = pinned ? 1.0 : 0.0,
                IsHitTestVisible = pinned
            };
            if (item.MenuPath != null)
                actions.Children.Add(MiniBtn("\uE768", "#58F2C8", "Execute live UI action", () => _ctrl.ExecuteShortcut(item)));
            actions.Children.Add(MiniBtn(pinned ? "\uE735" : "\uE734", pinned ? "#FFD166" : "#88FFFFFF", pinned ? "Unpin" : "Pin to Practice Strip", () => _ctrl.TogglePin(item.Id)));
            actions.Children.Add(MiniBtn("\uE73E", mastered ? "#45E6A6" : "#88FFFFFF", mastered ? "Unmark mastered" : "Mark mastered", () => _ctrl.ToggleMastered(item.Id)));
            actions.Children.Add(MiniBtn("\uE70F", "#99FFFFFF", "Edit / Rebind shortcut", () => _ctrl.OpenEditor(item)));
            if (item.PlayableChords.Count > 0)
                actions.Children.Add(MiniBtn("\uE765", "#C59BFF", "Bind directly to Keychron Q12 HE key", () => _ctrl.OpenKeychronStudio(item)));
            right.Children.Add(actions);
        }

        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        var rowBorder = new Border
        {
            BorderBrush = showDivider ? UiTheme.Brush("#0EFFFFFF") : Brushes.Transparent,
            BorderThickness = showDivider ? new Thickness(0, 1, 0, 0) : new Thickness(0),
            Background = Brushes.Transparent,
            Child = grid
        };
        rowBorder.MouseEnter += (_, _) =>
        {
            rowBorder.Background = UiTheme.Brush("#0FFFFFFF");
            if (actions != null)
            {
                actions.Opacity = 1.0;
                actions.IsHitTestVisible = true;
            }
        };
        rowBorder.MouseLeave += (_, _) =>
        {
            rowBorder.Background = Brushes.Transparent;
            if (actions != null && !pinned)
            {
                actions.Opacity = 0.0;
                actions.IsHitTestVisible = false;
            }
        };
        rowBorder.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2 && !item.Id.StartsWith("audit.", StringComparison.Ordinal))
            {
                if (item.MenuPath != null) _ctrl.ExecuteShortcut(item);
                else _ctrl.TogglePin(item.Id);
            }
        };
        return rowBorder;
    }

    private static System.Windows.Controls.Button MiniBtn(string fluentGlyph, string fgHex, string tip, Action click)
    {
        var b = UiFactory.ActionButton("", click, "#14FFFFFF", fgHex, fontSize: 9.5, padH: 5, padV: 2, tooltip: tip, radius: 5, fluentIcon: fluentGlyph);
        b.Margin = new Thickness(3, 0, 0, 0);
        return b;
    }

    private List<string> ComputeCategories()
    {
        var cats = new List<string> { "All" };
        if (_ctrl.HudScope is HudScope.Practicing or HudScope.Missed) return cats;
        var pool = _ctrl.HudScope switch
        {
            HudScope.ActiveApp => _ctrl.ShortcutsForActiveApp(),
            HudScope.ActivePlus => _ctrl.ShortcutsForActiveApp().Concat(_ctrl.GlobalLayerShortcuts()).ToList(),
            HudScope.GlobalOnly => _ctrl.GlobalLayerShortcuts(),
            HudScope.LiveMenus => _ctrl.LiveMenuShortcuts,
            HudScope.AuditConflicts => _ctrl.BuildAuditShortcuts(),
            HudScope.AllApps => string.IsNullOrEmpty(_ctrl.SelectedAppFilterId)
                ? _ctrl.CuratedAndConfigShortcuts
                : _ctrl.CuratedAndConfigShortcuts.Where(s => s.AppId.Equals(_ctrl.SelectedAppFilterId, StringComparison.OrdinalIgnoreCase)).ToList(),
            _ => _ctrl.CuratedAndConfigShortcuts
        };
        foreach (var item in pool)
        {
            string c = _ctrl.HudScope == HudScope.GlobalOnly ? item.AppName : item.Category;
            if (!cats.Contains(c, StringComparer.OrdinalIgnoreCase)) cats.Add(c);
        }
        return cats;
    }

    private List<(string Title, List<ShortcutItem> Items)> GroupItems(List<ShortcutItem> items)
    {
        var order = new List<string>();
        var map = new Dictionary<string, List<ShortcutItem>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            string key = _ctrl.HudScope switch
            {
                HudScope.ActivePlus => item.AppId.Equals(_ctrl.CanonicalActiveAppId, StringComparison.OrdinalIgnoreCase)
                    ? $"{item.AppName} — {item.Category}" : $"{item.AppName} (Global) — {item.Category}",
                HudScope.AllApps when string.IsNullOrEmpty(_ctrl.SelectedAppFilterId) => $"{item.AppName} — {item.Category}",
                HudScope.GlobalOnly => $"{item.AppName} — {item.Category}",
                _ => item.Category
            };
            if (!map.TryGetValue(key, out var list))
            {
                order.Add(key);
                list = new List<ShortcutItem>();
                map[key] = list;
            }
            list.Add(item);
        }
        return order.Select(k => (k, map[k])).ToList();
    }

    private static FrameworkElement WithGap(FrameworkElement el)
    {
        el.Margin = new Thickness(0, 0, 6, 0);
        return el;
    }
}
