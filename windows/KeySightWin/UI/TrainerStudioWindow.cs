using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using KeySightWin.Catalog;
using KeySightWin.Engine;
using KeySightWin.Models;
using Brushes = System.Windows.Media.Brushes;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Orientation = System.Windows.Controls.Orientation;

namespace KeySightWin.UI;

/// <summary>
/// Interactive Shortcut Trainer Studio — exact 1:1 parity with macOS TrainerStudioView.swift:
/// 1. Live Keypress Arena (safe WH_KEYBOARD_LL chord swallowing + zero-rebuild live Ctrl/Alt/Shift/Win LEDs)
/// 2. 4-Choice Speed Quiz (with 1–4 &amp; Enter keyboard hotkeys)
/// 3. 9 Guided App Tours with mastery progress bars
/// 4. Mastery Analytics, Mouse-Miss Weak Spots &amp; Per-App Progress Grid
/// </summary>
public sealed class TrainerStudioWindow : Window
{
    private readonly KeySightController _ctrl;
    private readonly StackPanel _tabsBar;
    private readonly ContentControl _bodyHost;
    private readonly Action _onStateChanged;
    private readonly Action<KeyModifiers> _onTrainerModsChanged;

    private Border? _ledCtrl, _ledAlt, _ledShift, _ledWin;
    private TextBlock? _ledCtrlTxt, _ledAltTxt, _ledShiftTxt, _ledWinTxt;

    public bool AllowClose { get; set; }

    public TrainerStudioWindow(KeySightController controller)
    {
        _ctrl = controller;
        Title = "KeySight Trainer Studio";
        Width = 960;
        Height = 680;
        MinWidth = 760;
        MinHeight = 540;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = UiTheme.Brush("#0E1119");
        Foreground = UiTheme.Brush("#FFFFFF");
        FontFamily = UiTheme.SansFont;
        Icon = TrayIconRenderer.GetWpfAppIcon();
        Win32WindowHelper.ApplyDarkTitleBar(this);

        Closing += (_, e) =>
        {
            if (!AllowClose)
            {
                e.Cancel = true;
                _ctrl.CloseTrainer();
            }
        };
        Deactivated += (_, _) => _ctrl.EventEngine.IsTrainerCapturing = false;
        Activated += (_, _) =>
        {
            // Arm capture only after confirming this window is the real foreground window
            // (an Activated window can still be refused the foreground by the foreground lock).
            _ctrl.EventEngine.CaptureWindowHandle = new WindowInteropHelper(this).Handle;
            _ctrl.SyncTrainerCapture();
        };
        PreviewKeyDown += OnPreviewKeyDown;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new DockPanel { Margin = new Thickness(20, 16, 20, 12) };
        _tabsBar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(_tabsBar, Dock.Right);
        header.Children.Add(_tabsBar);

        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(9),
            Background = UiTheme.Brush("#5865F2", 0.2),
            Margin = new Thickness(0, 0, 11, 0),
            Child = UiFactory.FluentGlyph("\uE7FC", 16, "#8EA2FF")
        });
        var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock { Text = "KeySight Trainer Studio", FontSize = 16.5, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush("#FFFFFF") });
        titleStack.Children.Add(new TextBlock { Text = "SM-2 Spaced Repetition · Safe WH_KEYBOARD_LL Keypress Capture · Real-World Mastery Sync", FontSize = 11, Foreground = UiTheme.Brush("#8EFFFFFF"), Margin = new Thickness(0, 2, 0, 0) });
        titleRow.Children.Add(titleStack);
        header.Children.Add(titleRow);
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        _bodyHost = new ContentControl
        {
            BorderBrush = UiTheme.Brush("#1AFFFFFF"),
            BorderThickness = new Thickness(0, 1, 0, 0)
        };
        Grid.SetRow(_bodyHost, 1);
        root.Children.Add(_bodyHost);

        Content = root;

        _onStateChanged = () => { if (IsVisible) RefreshView(); };
        _onTrainerModsChanged = UpdateModifierLeds;
        _ctrl.StateChanged += _onStateChanged;
        _ctrl.TrainerModifiersChanged += _onTrainerModsChanged;
        Closed += (_, _) =>
        {
            _ctrl.StateChanged -= _onStateChanged;
            _ctrl.TrainerModifiersChanged -= _onTrainerModsChanged;
        };
    }

    public void OpenTrainerWindow()
    {
        var wa = Win32WindowHelper.GetActiveMonitorWorkAreaDip(this);
        Width = Math.Min(980, Math.Max(MinWidth, wa.Width * 0.72));
        Height = Math.Min(700, Math.Max(MinHeight, wa.Height * 0.78));
        Left = wa.Left + (wa.Width - Width) / 2;
        Top = wa.Top + (wa.Height - Height) / 2;
        RefreshView();
        Show();
        Activate();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is System.Windows.Controls.ComboBox or System.Windows.Controls.ComboBoxItem)
            return;

        if (_ctrl.ActiveTrainerTab == TrainerTab.SpeedQuiz)
        {
            if (_ctrl.QuizPickedId == null)
            {
                int idx = e.Key switch
                {
                    Key.D1 or Key.NumPad1 => 0,
                    Key.D2 or Key.NumPad2 => 1,
                    Key.D3 or Key.NumPad3 => 2,
                    Key.D4 or Key.NumPad4 => 3,
                    _ => -1
                };
                if (idx >= 0 && idx < _ctrl.DrillChoices.Count)
                {
                    _ctrl.SubmitQuizChoice(_ctrl.DrillChoices[idx]);
                    e.Handled = true;
                }
            }
            else if (e.Key is Key.Enter or Key.Return or Key.Space)
            {
                _ctrl.PickNextDrillCard();
                e.Handled = true;
            }
            return;
        }

        // Local window-scoped fallback capture when global WH_KEYBOARD_LL hook is paused/unavailable
        if (_ctrl.ActiveTrainerTab == TrainerTab.LiveArena && !_ctrl.EventEngine.IsRunning)
        {
            Key k = e.Key == Key.System ? e.SystemKey : e.Key;
            int vk = KeyInterop.VirtualKeyFromKey(k);
            if (vk <= 0 || KeyCodeMap.IsModifierVk(vk)) return;
            var mods = EventMonitorEngine.ReadHardwareModifiers();
            _ctrl.HandleTrainerPhysicalKey(mods, vk);
            e.Handled = true;
        }
    }

    private void UpdateModifierLeds(KeyModifiers mods)
    {
        ApplyLedState(_ledCtrl, _ledCtrlTxt, mods.HasFlag(KeyModifiers.Control));
        ApplyLedState(_ledAlt, _ledAltTxt, mods.HasFlag(KeyModifiers.Alt));
        ApplyLedState(_ledShift, _ledShiftTxt, mods.HasFlag(KeyModifiers.Shift));
        ApplyLedState(_ledWin, _ledWinTxt, mods.HasFlag(KeyModifiers.Win));
    }

    private static void ApplyLedState(Border? border, TextBlock? txt, bool active)
    {
        if (border == null || txt == null) return;
        border.Background = active ? UiTheme.Brush("#58F2C8") : UiTheme.Brush("#10FFFFFF");
        border.BorderBrush = active ? UiTheme.Brush("#B4FFFFFF") : UiTheme.Brush("#24FFFFFF");
        txt.Foreground = active ? UiTheme.Brush("#070A10") : UiTheme.Brush("#66FFFFFF");
    }

    public void RefreshView()
    {
        _ledCtrl = _ledAlt = _ledShift = _ledWin = null;
        _ledCtrlTxt = _ledAltTxt = _ledShiftTxt = _ledWinTxt = null;

        _tabsBar.Children.Clear();
        var tabs = new (TrainerTab Tab, string Label)[]
        {
            (TrainerTab.LiveArena, "Live Keypress Arena"),
            (TrainerTab.SpeedQuiz, "4-Choice Quiz"),
            (TrainerTab.GuidedTours, "Guided Tours"),
            (TrainerTab.Analytics, "Mastery & Weak Spots")
        };
        foreach (var (tab, label) in tabs)
        {
            var b = UiFactory.PillButton(label, () => _ctrl.SetTrainerTab(tab), active: _ctrl.ActiveTrainerTab == tab);
            b.Margin = new Thickness(5, 0, 0, 0);
            _tabsBar.Children.Add(b);
        }

        _bodyHost.Content = _ctrl.ActiveTrainerTab switch
        {
            TrainerTab.LiveArena => BuildLiveArena(),
            TrainerTab.SpeedQuiz => BuildSpeedQuiz(),
            TrainerTab.GuidedTours => BuildGuidedTours(),
            TrainerTab.Analytics => BuildAnalytics(),
            _ => BuildLiveArena()
        };
    }

    private UIElement BuildScopeBar()
    {
        var dock = new DockPanel { Margin = new Thickness(24, 14, 24, 10) };
        var stats = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(stats, Dock.Right);
        stats.Children.Add(StatPill("Session", $"{_ctrl.ArenaSessionRight}/{_ctrl.ArenaSessionTotal}", "#6BA8FF"));
        stats.Children.Add(StatPill("Streak", _ctrl.ArenaSessionStreak.ToString(), "#FFB84D", "\uE945"));
        stats.Children.Add(StatPill("Mastered", _ctrl.State.MasteredIds.Count.ToString(), "#45E6A6"));
        dock.Children.Add(stats);

        if (_ctrl.ActiveTour != null)
        {
            var tp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            tp.Children.Add(new TextBlock { Text = $"{_ctrl.ActiveTour.Glyph} Guided Tour: {_ctrl.ActiveTour.Title}", FontSize = 13, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush(_ctrl.ActiveTour.AccentHex), VerticalAlignment = VerticalAlignment.Center });
            tp.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(99),
                Background = UiTheme.Brush("#58F2C8", 0.16),
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(8, 0, 8, 0),
                Child = new TextBlock { Text = $"Step {Math.Min(_ctrl.TourIndex + 1, _ctrl.ActiveTour.ShortcutIds.Count)} / {_ctrl.ActiveTour.ShortcutIds.Count}", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.Brush("#58F2C8") }
            });
            tp.Children.Add(UiFactory.ActionButton("Exit Tour", () => { _ctrl.ActiveTour = null; _ctrl.PickNextDrillCard(); }, fontSize: 10.5, padH: 8, padV: 3));
            dock.Children.Add(tp);
        }
        else
        {
            var cb = new System.Windows.Controls.ComboBox
            {
                Width = 260,
                FontSize = 12
            };
            var opts = new List<(string Tag, string Label)>
            {
                ("__ACTIVE__", $"{_ctrl.ActiveAppName} + Global"),
                ("__MISSED__", "Mouse Misses (Weak Spots)"),
                ("__PINNED__", "Practicing Now ★"),
                ("__ALL__", "All Apps & Global Layers")
            };
            foreach (var p in CuratedCatalog.AllProfiles) opts.Add((p.Id, p.DisplayName));

            foreach (var (tag, lbl) in opts)
                cb.Items.Add(new ComboBoxItem { Content = lbl, Tag = tag });

            int selIdx = opts.FindIndex(o => o.Tag == _ctrl.TrainerScopeAppId);
            cb.SelectedIndex = selIdx >= 0 ? selIdx : 0;
            cb.SelectionChanged += (_, _) =>
            {
                if (cb.SelectedItem is ComboBoxItem ci && ci.Tag is string t && t != _ctrl.TrainerScopeAppId)
                {
                    _ctrl.TrainerScopeAppId = t;
                    _ctrl.PickNextDrillCard();
                }
            };
            dock.Children.Add(cb);
        }

        return dock;
    }

    private UIElement BuildLiveArena()
    {
        var root = new StackPanel { Margin = new Thickness(0, 0, 0, 18) };
        root.Children.Add(BuildScopeBar());

        var item = _ctrl.CurrentDrillItem;
        if (item == null)
        {
            root.Children.Add(new TextBlock { Text = "No shortcuts available in this deck.", Foreground = UiTheme.Brush("#99FFFFFF"), HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 80, 0, 0) });
            return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root };
        }

        var card = _ctrl.State.Cards.TryGetValue(item.Id, out var c) ? c : new SM2CardState();
        bool playable = item.PlayableChords.Count > 0;

        var metaRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 8) };
        metaRow.Children.Add(UiFactory.BuildSourceBadge(item.Source));
        metaRow.Children.Add(new TextBlock { Text = $"  {item.AppName}  ·  {item.Category}", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.Brush("#A8FFFFFF"), VerticalAlignment = VerticalAlignment.Center });
        if (card.MouseMisses > 0)
        {
            metaRow.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(99),
                Background = UiTheme.Brush("#FFB84D", 0.18),
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(8, 0, 0, 0),
                Child = new TextBlock { Text = $"Clicked with mouse {card.MouseMisses}×", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush("#FFB84D") }
            });
        }
        root.Children.Add(metaRow);

        root.Children.Add(new TextBlock { Text = item.Title, FontSize = 26, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush("#FFFFFF"), TextAlignment = TextAlignment.Center, Margin = new Thickness(24, 0, 24, 6), TextWrapping = TextWrapping.Wrap });
        root.Children.Add(new TextBlock { Text = item.Description, FontSize = 13.5, Foreground = UiTheme.Brush("#B8FFFFFF"), TextAlignment = TextAlignment.Center, MaxWidth = 660, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24, 0, 24, 20) });

        // Interactive Stage Box
        var stageInner = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (_ctrl.ArenaCorrectBanner != null)
        {
            var kc = UiFactory.BuildKeycapStrip(item.Tokens, KeycapSize.Hero, highlight: true);
            kc.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
            stageInner.Children.Add(kc);
            stageInner.Children.Add(new TextBlock { Text = $"✓ {_ctrl.ArenaCorrectBanner}", FontSize = 15, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush("#45E6A6"), HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) });
        }
        else if (!playable)
        {
            stageInner.Children.Add(new TextBlock { Text = "Hardware / Gesture Shortcut — recall mentally then verify:", FontSize = 12.5, Foreground = UiTheme.Brush("#A0FFFFFF"), HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) });
            if (_ctrl.ArenaHintLevel >= 1)
            {
                var kc = UiFactory.BuildKeycapStrip(item.Tokens, KeycapSize.Hero);
                kc.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
                stageInner.Children.Add(kc);
                var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
                var b1 = UiFactory.ActionButton("Still Learning", () => _ctrl.MarkArenaSelfConfirm(false));
                b1.Margin = new Thickness(0, 0, 10, 0);
                row.Children.Add(b1);
                row.Children.Add(UiFactory.ActionButton("Knew It ✓", () => _ctrl.MarkArenaSelfConfirm(true), "#45E6A6", "#05090E"));
                stageInner.Children.Add(row);
            }
            else
            {
                stageInner.Children.Add(UiFactory.ActionButton("Reveal Shortcut", () => { _ctrl.ArenaHintLevel = 2; RefreshView(); }, "#5865F2", "#FFFFFF", 13, 18, 8));
            }
        }
        else
        {
            // Live Modifier LEDs (updated in-place via TrainerModifiersChanged — zero visual tree rebuild!)
            var leds = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) };
            (_ledCtrl, _ledCtrlTxt) = CreateModLed("Ctrl", _ctrl.TrainerLivePressedMods.HasFlag(KeyModifiers.Control));
            (_ledAlt, _ledAltTxt) = CreateModLed("Alt", _ctrl.TrainerLivePressedMods.HasFlag(KeyModifiers.Alt));
            (_ledShift, _ledShiftTxt) = CreateModLed("Shift", _ctrl.TrainerLivePressedMods.HasFlag(KeyModifiers.Shift));
            (_ledWin, _ledWinTxt) = CreateModLed("Win", _ctrl.TrainerLivePressedMods.HasFlag(KeyModifiers.Win));
            leds.Children.Add(_ledCtrl);
            leds.Children.Add(_ledAlt);
            leds.Children.Add(_ledShift);
            leds.Children.Add(_ledWin);
            stageInner.Children.Add(leds);

            stageInner.Children.Add(new TextBlock { Text = "Press the real shortcut on your keyboard right now!", FontSize = 13.5, FontWeight = FontWeights.Medium, Foreground = UiTheme.Brush("#58F2C8"), HorizontalAlignment = System.Windows.HorizontalAlignment.Center });

            if (_ctrl.ArenaLastWrongTokens.Count > 0)
            {
                var wr = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
                wr.Children.Add(new TextBlock { Text = "You pressed:  ", FontSize = 12, Foreground = UiTheme.Brush("#FF7878"), VerticalAlignment = VerticalAlignment.Center });
                wr.Children.Add(UiFactory.BuildKeycapStrip(_ctrl.ArenaLastWrongTokens, KeycapSize.Regular));
                wr.Children.Add(new TextBlock { Text = "  — try again!", FontSize = 12, Foreground = UiTheme.Brush("#FF7878"), VerticalAlignment = VerticalAlignment.Center });
                stageInner.Children.Add(wr);
            }

            if (_ctrl.ArenaHintLevel == 1 && item.PlayableChords.Count > 0)
            {
                var hr = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };
                hr.Children.Add(new TextBlock { Text = "Hint (Modifiers):  ", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.Brush("#FFD166"), VerticalAlignment = VerticalAlignment.Center });
                var mToks = item.PlayableChords[0].Modifiers.ToTokens();
                if (mToks.Count == 0) mToks.Add("No Modifiers"); else mToks.Add("?");
                hr.Children.Add(UiFactory.BuildKeycapStrip(mToks, KeycapSize.Large));
                stageInner.Children.Add(hr);
            }
            else if (_ctrl.ArenaHintLevel >= 2)
            {
                stageInner.Children.Add(new TextBlock { Text = "Now press it to build muscle memory:", FontSize = 12, Foreground = UiTheme.Brush("#A8FFFFFF"), HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 6) });
                var kc = UiFactory.BuildKeycapStrip(item.Tokens, KeycapSize.Hero);
                kc.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
                stageInner.Children.Add(kc);
            }
        }

        root.Children.Add(new Border
        {
            Width = 680,
            MinHeight = 185,
            CornerRadius = new CornerRadius(20),
            Background = UiTheme.Brush("#0CFFFFFF"),
            BorderBrush = _ctrl.ArenaCorrectBanner != null ? UiTheme.Brush("#45E6A6", 0.85) : UiTheme.Brush("#22FFFFFF"),
            BorderThickness = new Thickness(1.2),
            Padding = new Thickness(24),
            Child = stageInner
        });

        var footerBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 12) };
        if (_ctrl.ArenaHintLevel < 2)
        {
            var hb = UiFactory.ActionButton(_ctrl.ArenaHintLevel == 0 ? "Hint: Modifiers (Esc)" : "Reveal Answer (Esc)", () => { _ctrl.ArenaHintLevel = Math.Min(2, _ctrl.ArenaHintLevel + 1); RefreshView(); });
            hb.Margin = new Thickness(0, 0, 10, 0);
            footerBtns.Children.Add(hb);
        }
        var skip = UiFactory.ActionButton("Skip →", () => _ctrl.PickNextDrillCard());
        skip.Margin = new Thickness(0, 0, 10, 0);
        footerBtns.Children.Add(skip);
        footerBtns.Children.Add(UiFactory.ActionButton(_ctrl.IsPinned(item.Id) ? "★ Pinned" : "☆ Pin to Strip", () => _ctrl.TogglePin(item.Id)));
        root.Children.Add(footerBtns);

        bool hooksActive = _ctrl.EventEngine.IsRunning;
        root.Children.Add(new TextBlock
        {
            Text = hooksActive
                ? "Safe Sandbox Capture ACTIVE — pressing Ctrl+W, Alt+F4, or Ctrl+Shift+Q here is safely swallowed by WH_KEYBOARD_LL."
                : "Window-Scoped Capture Mode — global WH_KEYBOARD_LL hook is paused; system-reserved chords (e.g. Win+L, Alt+F4) may not be swallowed.",
            FontSize = 11,
            Foreground = UiTheme.Brush(hooksActive ? "#73FFFFFF" : "#FFB84D"),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(24, 0, 24, 0)
        });
        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root };
    }

    private UIElement BuildSpeedQuiz()
    {
        var root = new StackPanel { Margin = new Thickness(0, 0, 0, 18) };
        root.Children.Add(BuildScopeBar());
        var item = _ctrl.CurrentDrillItem;
        if (item == null || _ctrl.DrillChoices.Count == 0)
        {
            root.Children.Add(new TextBlock
            {
                Text = "No quiz cards available in this scope. Choose another app or switch to All Apps.",
                Foreground = UiTheme.Brush("#99FFFFFF"),
                FontSize = 13,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Margin = new Thickness(24, 80, 24, 0)
            });
            return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root };
        }

        root.Children.Add(new TextBlock { Text = $"{item.AppName}  ·  {item.Category}", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.Brush(item.Source.AccentHex()), HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 6) });
        root.Children.Add(new TextBlock { Text = item.Title, FontSize = 24, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush("#FFFFFF"), HorizontalAlignment = System.Windows.HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24, 0, 24, 6) });
        root.Children.Add(new TextBlock { Text = item.Description, FontSize = 13, Foreground = UiTheme.Brush("#B2FFFFFF"), HorizontalAlignment = System.Windows.HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, MaxWidth = 620, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24, 0, 24, 22) });

        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Width = 660 };
        bool answered = _ctrl.QuizPickedId != null;
        for (int i = 0; i < _ctrl.DrillChoices.Count; i++)
        {
            var ch = _ctrl.DrillChoices[i];
            bool isRight = ch.Id == item.Id;
            bool isPicked = ch.Id == _ctrl.QuizPickedId;
            string bgHex = answered && isRight ? "#3845E6A6" : answered && isPicked ? "#38FF6B6B" : "#10FFFFFF";
            string bdHex = answered && isRight ? "#45E6A6" : answered && isPicked ? "#FF6B6B" : "#24FFFFFF";

            var choiceContent = new DockPanel { LastChildFill = true };
            var numPill = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(6),
                Background = UiTheme.Brush("#1AFFFFFF"),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = (i + 1).ToString(), FontFamily = UiTheme.MonoFont, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush("#99FFFFFF"), HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            DockPanel.SetDock(numPill, Dock.Left);
            choiceContent.Children.Add(numPill);
            var kc = UiFactory.BuildKeycapStrip(ch.Tokens, KeycapSize.Large, highlight: answered && isRight);
            kc.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
            choiceContent.Children.Add(kc);

            var btn = new System.Windows.Controls.Button
            {
                Content = choiceContent,
                Background = UiTheme.Brush(bgHex),
                BorderBrush = UiTheme.Brush(bdHex),
                BorderThickness = new Thickness(1.2),
                Padding = new Thickness(14, 18, 14, 18),
                Margin = new Thickness(7),
                Cursor = System.Windows.Input.Cursors.Hand,
                IsEnabled = !answered,
                Template = UiFactory.BuildRoundedButtonTemplate(14)
            };
            var captured = ch;
            btn.Click += (_, _) => _ctrl.SubmitQuizChoice(captured);
            grid.Children.Add(btn);
        }
        root.Children.Add(grid);

        if (answered)
        {
            bool ok = _ctrl.QuizPickedId == item.Id;
            var resRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 0) };
            resRow.Children.Add(new TextBlock { Text = ok ? "✓ Spot on!" : $"Correct shortcut: {item.KeyString}", FontSize = 14, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush(ok ? "#45E6A6" : "#FFB84D"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) });
            resRow.Children.Add(UiFactory.ActionButton("Next Card (Enter) →", () => _ctrl.PickNextDrillCard(), "#58F2C8", "#05090E"));
            root.Children.Add(resRow);
        }
        else
        {
            root.Children.Add(new TextBlock
            {
                Text = "Tip: Press keys 1–4 on your keyboard to answer instantly, then Enter for the next card.",
                FontSize = 11,
                Foreground = UiTheme.Brush("#73FFFFFF"),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Margin = new Thickness(0, 14, 0, 0)
            });
        }

        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root };
    }

    private UIElement BuildGuidedTours()
    {
        var wrap = new WrapPanel { Margin = new Thickness(20) };
        foreach (var tour in CuratedCatalog.GuidedTours)
        {
            int done = tour.ShortcutIds.Count(id => _ctrl.IsMastered(id));
            double pct = (double)done / Math.Max(1, tour.ShortcutIds.Count);

            var sp = new StackPanel();
            var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            top.Children.Add(new Border
            {
                Width = 36, Height = 36, CornerRadius = new CornerRadius(10),
                Background = UiTheme.Brush(tour.AccentHex, 0.2),
                Margin = new Thickness(0, 0, 10, 0),
                Child = new TextBlock { Text = tour.Glyph, FontSize = 17, Foreground = UiTheme.Brush(tour.AccentHex), HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            });
            var titleBox = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titleBox.Children.Add(new TextBlock { Text = tour.Title, FontSize = 14.5, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush("#FFFFFF") });
            titleBox.Children.Add(new TextBlock { Text = $"{tour.ShortcutIds.Count} essential shortcuts · {done} mastered", FontSize = 11, Foreground = UiTheme.Brush("#99FFFFFF") });
            top.Children.Add(titleBox);
            sp.Children.Add(top);

            sp.Children.Add(new TextBlock { Text = tour.Subtitle, FontSize = 12, Foreground = UiTheme.Brush("#C0FFFFFF"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
            sp.Children.Add(BuildProgressBar(pct, tour.AccentHex));

            var startBtn = UiFactory.ActionButton("Start Live Keypress Tour →", () => _ctrl.OpenTrainer(TrainerTab.LiveArena, tour), tour.AccentHex, "#06090F", 11.5, 12, 6);
            startBtn.HorizontalAlignment = System.Windows.HorizontalAlignment.Right;
            startBtn.Margin = new Thickness(0, 10, 0, 0);
            sp.Children.Add(startBtn);

            wrap.Children.Add(new Border
            {
                Width = 430,
                CornerRadius = new CornerRadius(15),
                Background = UiTheme.Brush("#0DFFFFFF"),
                BorderBrush = UiTheme.Brush("#20FFFFFF"),
                BorderThickness = new Thickness(0.9),
                Padding = new Thickness(16),
                Margin = new Thickness(7),
                Child = sp
            });
        }
        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = wrap };
    }

    private UIElement BuildAnalytics()
    {
        var root = new StackPanel { Margin = new Thickness(22) };

        var knownIds = new HashSet<string>(_ctrl.CuratedAndConfigShortcuts.Select(s => s.Id), StringComparer.OrdinalIgnoreCase);
        int masteredKnown = _ctrl.State.MasteredIds.Count(id => knownIds.Contains(id));

        // Metric cards
        var metrics = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 18) };
        metrics.Children.Add(MetricCard("Mastered", masteredKnown.ToString(), $"of {_ctrl.CuratedAndConfigShortcuts.Count} tracked", "#45E6A6"));
        metrics.Children.Add(MetricCard("Real-World Uses", _ctrl.State.TotalShortcutsUsedLive.ToString(), "detected passively in apps", "#6BA8FF"));
        metrics.Children.Add(MetricCard("Mouse Misses Caught", _ctrl.State.TotalMouseMissesCaught.ToString(), "button clicks coached", "#FFB84D"));
        metrics.Children.Add(MetricCard("Daily Streak", $"{_ctrl.State.DailyStreakDays}d", "active training streak", "#B57BFF"));
        root.Children.Add(metrics);

        // Weak Spots (Top 10 matching macOS)
        var missed = _ctrl.AllKnownShortcuts()
            .Where(s => _ctrl.State.Cards.TryGetValue(s.Id, out var c) && c.MouseMisses > 0)
            .OrderByDescending(s => _ctrl.State.Cards[s.Id].MouseMisses)
            .Take(10).ToList();

        var weakHdr = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        if (missed.Count > 0)
        {
            var drillBtn = UiFactory.ActionButton("Drill Weak Spots Now →", () => { _ctrl.TrainerScopeAppId = "__MISSED__"; _ctrl.SetTrainerTab(TrainerTab.LiveArena); }, "#FFB84D", "#06090F", 11, 10, 4);
            DockPanel.SetDock(drillBtn, Dock.Right);
            weakHdr.Children.Add(drillBtn);
        }
        weakHdr.Children.Add(new TextBlock { Text = "MOUSE-CLICKED WEAK SPOTS (HIGHEST ROI TO DRILL)", FontSize = 11, FontWeight = FontWeights.ExtraBold, Foreground = UiTheme.Brush("#FFB84D"), VerticalAlignment = VerticalAlignment.Center });
        root.Children.Add(weakHdr);

        if (missed.Count == 0)
        {
            root.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(12), Background = UiTheme.Brush("#0AFFFFFF"), Padding = new Thickness(14), Margin = new Thickness(0, 0, 0, 18),
                Child = new TextBlock { Text = "No mouse misses recorded yet! Keep KeySightWin running — whenever you click a button/menu item that has a keyboard shortcut, it will automatically queue here.", FontSize = 12, Foreground = UiTheme.Brush("#96FFFFFF"), TextWrapping = TextWrapping.Wrap }
            });
        }
        else
        {
            foreach (var m in missed)
            {
                int count = _ctrl.State.Cards[m.Id].MouseMisses;
                var row = new DockPanel();
                var kc = UiFactory.BuildKeycapStrip(m.Tokens, KeycapSize.Compact, highlight: true);
                DockPanel.SetDock(kc, Dock.Right);
                row.Children.Add(kc);
                var cnt = new TextBlock { Text = $"Clicked {count}×  ", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush("#FFB84D"), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(cnt, Dock.Right);
                row.Children.Add(cnt);

                var txts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                txts.Children.Add(new TextBlock { Text = $"{m.Title} · {m.AppName}", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.Brush("#FFFFFF"), TextTrimming = TextTrimming.CharacterEllipsis });
                txts.Children.Add(new TextBlock { Text = m.Description, FontSize = 10.5, Foreground = UiTheme.Brush("#8EFFFFFF"), TextTrimming = TextTrimming.CharacterEllipsis });
                row.Children.Add(txts);
                root.Children.Add(new Border { CornerRadius = new CornerRadius(10), Background = UiTheme.Brush("#0DFFFFFF"), Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 6), Child = row });
            }
        }

        // Per-App Mastery Grid
        root.Children.Add(new TextBlock { Text = "MASTERY BY APP & SYSTEM LAYER", FontSize = 11, FontWeight = FontWeights.ExtraBold, Foreground = UiTheme.Brush("#8BB8FF"), Margin = new Thickness(0, 10, 0, 8) });
        var appWrap = new WrapPanel();
        foreach (var p in CuratedCatalog.AllProfiles)
        {
            var items = _ctrl.CuratedAndConfigShortcuts.Where(s => s.AppId.Equals(p.Id, StringComparison.OrdinalIgnoreCase)).ToList();
            int done = items.Count(s => _ctrl.IsMastered(s.Id));
            double frac = (double)done / Math.Max(1, items.Count);

            var sp = new StackPanel();
            var h = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var fracTxt = new TextBlock { Text = $"{done}/{items.Count}", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush("#A8FFFFFF") };
            DockPanel.SetDock(fracTxt, Dock.Right);
            h.Children.Add(fracTxt);
            h.Children.Add(new TextBlock { Text = $"{p.Glyph} {p.DisplayName}", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.Brush("#FFFFFF"), TextTrimming = TextTrimming.CharacterEllipsis });
            sp.Children.Add(h);
            sp.Children.Add(BuildProgressBar(frac, p.AccentHex));

            appWrap.Children.Add(new Border { Width = 285, CornerRadius = new CornerRadius(11), Background = UiTheme.Brush("#0BFFFFFF"), Padding = new Thickness(11), Margin = new Thickness(0, 0, 8, 8), Child = sp });
        }
        root.Children.Add(appWrap);

        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root };
    }

    private static (Border Box, TextBlock Label) CreateModLed(string label, bool active)
    {
        var txt = new TextBlock
        {
            Text = label,
            FontSize = 13.5,
            FontWeight = FontWeights.Bold,
            Foreground = active ? UiTheme.Brush("#070A10") : UiTheme.Brush("#66FFFFFF"),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var box = new Border
        {
            Width = 60, Height = 38, CornerRadius = new CornerRadius(9),
            Margin = new Thickness(5, 0, 5, 0),
            Background = active ? UiTheme.Brush("#58F2C8") : UiTheme.Brush("#10FFFFFF"),
            BorderBrush = active ? UiTheme.Brush("#B4FFFFFF") : UiTheme.Brush("#24FFFFFF"),
            BorderThickness = new Thickness(1),
            Child = txt
        };
        return (box, txt);
    }

    private static Border StatPill(string label, string val, string hex, string? fluentIcon = null)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new TextBlock { Text = label + " ", FontSize = 10.5, Foreground = UiTheme.Brush("#8EFFFFFF"), VerticalAlignment = VerticalAlignment.Center });
        if (!string.IsNullOrEmpty(fluentIcon))
        {
            var ic = UiFactory.FluentGlyph(fluentIcon, 10.5, hex);
            ic.Margin = new Thickness(1, 0, 3, 0);
            sp.Children.Add(ic);
        }
        sp.Children.Add(new TextBlock { Text = val, FontSize = 11.5, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush(hex), VerticalAlignment = VerticalAlignment.Center });
        return new Border { CornerRadius = new CornerRadius(99), Background = UiTheme.Brush("#10FFFFFF"), Padding = new Thickness(9, 4, 9, 4), Margin = new Thickness(6, 0, 0, 0), Child = sp };
    }

    private static Border MetricCard(string title, string val, string sub, string hex)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = title.ToUpperInvariant(), FontSize = 10, FontWeight = FontWeights.ExtraBold, Foreground = UiTheme.Brush("#8EFFFFFF") });
        sp.Children.Add(new TextBlock { Text = val, FontSize = 25, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush(hex), Margin = new Thickness(0, 2, 0, 2) });
        sp.Children.Add(new TextBlock { Text = sub, FontSize = 11, Foreground = UiTheme.Brush("#84FFFFFF") });
        return new Border { CornerRadius = new CornerRadius(13), Background = UiTheme.Brush("#0DFFFFFF"), BorderBrush = UiTheme.Brush(hex, 0.3), BorderThickness = new Thickness(0.9), Padding = new Thickness(14), Margin = new Thickness(0, 0, 10, 0), Child = sp };
    }

    private static Border BuildProgressBar(double frac, string hex)
    {
        double clamped = Math.Clamp(frac, 0, 1);
        var grid = new Grid { Height = 5 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, clamped), GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, 1.0 - clamped), GridUnitType.Star) });
        var track = new Border { CornerRadius = new CornerRadius(3), Background = UiTheme.Brush("#1AFFFFFF") };
        Grid.SetColumnSpan(track, 2);
        grid.Children.Add(track);
        if (clamped > 0.0001)
        {
            var fill = new Border { CornerRadius = new CornerRadius(3), Background = UiTheme.Brush(hex) };
            Grid.SetColumn(fill, 0);
            grid.Children.Add(fill);
        }
        return new Border { Child = grid };
    }
}
