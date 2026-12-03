using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using KeySightWin.Engine;
using KeySightWin.Models;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MessageBox = System.Windows.MessageBox;
using Orientation = System.Windows.Controls.Orientation;

namespace KeySightWin.UI;

/// <summary>
/// Keychron Q12 HE Live USB Raw HID (0xFF60/0x0061, VIA v12) Firmware Studio —
/// 1:1 parity with macOS KeychronStudioView.swift, defaulting to L2: Win Base on Windows.
/// </summary>
public sealed class KeychronStudioWindow : Window
{
    private enum StudioTab { Keymap, Macros, Backups }
    private enum TargetKind { MatrixKey, EncoderCw, EncoderCcw }

    private readonly KeySightController _ctrl;
    private readonly TextBlock _hdrTitle;
    private readonly Border _hdrStatusPill;
    private readonly TextBlock _hdrStatusTxt;
    private readonly StackPanel _tabsBar;
    private readonly ContentControl _bodyHost;
    private readonly Action _onStateChanged;

    private StudioTab _activeTab = StudioTab.Keymap;
    private int _selectedLayer = 2; // Default to L2: Win Base on Windows!
    private TargetKind _targetKind = TargetKind.MatrixKey;
    private Q12PhysicalKey _selectedKey = QmkKeycodeCodec.Q12HeLayout[1]; // F13 default
    private string _shortcutSearch = "";
    private string _rawHexInput = "";
    private bool _isRecordingChord;
    private KeyChord? _recordedChord;
    private string? _statusMessage;
    private bool _isErrorStatus;
    private bool _isFlashing;
    private bool _macrosDirty;
    private readonly string[] _macroDrafts = new string[16];
    private ShortcutItem? _pendingBindShortcut;

    private const double UnitSize = 39.0;

    public bool AllowClose { get; set; }

    public KeychronStudioWindow(KeySightController controller)
    {
        _ctrl = controller;
        for (int i = 0; i < 16; i++) _macroDrafts[i] = "";

        Title = "Keychron Q12 HE Live Firmware Studio — KeySight";
        Width = 1040;
        Height = 760;
        MinWidth = 820;
        MinHeight = 600;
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
                _isRecordingChord = false;
                Hide();
            }
        };
        PreviewKeyDown += OnPreviewKeyDown;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new DockPanel { Margin = new Thickness(18, 14, 18, 12) };
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(right, Dock.Right);
        _tabsBar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(_tabsBar);

        var refBtn = UiFactory.ActionButton("", () => _ = _ctrl.KeychronEngine.RefreshAsync(notifyIfUnchanged: true), padH: 8, tooltip: "Re-read live Q12 HE EEPROM", fluentIcon: "\uE72C");
        refBtn.Margin = new Thickness(8, 0, 6, 0);
        right.Children.Add(refBtn);
        right.Children.Add(UiFactory.ActionButton("Keychron Launcher", () => _ctrl.RebindEngine.OpenKeychronLauncher(), tooltip: "Open Keychron Launcher for Hall Effect actuation & Rapid Trigger", fluentIcon: "\uE8A7"));
        header.Children.Add(right);

        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(9),
            Background = UiTheme.Brush("#58F2C8", 0.18),
            Margin = new Thickness(0, 0, 10, 0),
            Child = UiFactory.FluentGlyph("\uE765", 16, "#58F2C8")
        });
        var titleCol = new StackPanel();
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _hdrTitle = new TextBlock { Text = "Keychron Q12 HE Firmware Studio", FontSize = 15, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush("#FFFFFF") };
        titleRow.Children.Add(_hdrTitle);
        _hdrStatusTxt = new TextBlock { FontSize = 10, FontWeight = FontWeights.ExtraBold };
        _hdrStatusPill = new Border { CornerRadius = new CornerRadius(99), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(8, 0, 0, 0), Child = _hdrStatusTxt };
        titleRow.Children.Add(_hdrStatusPill);
        titleCol.Children.Add(titleRow);
        titleCol.Children.Add(new TextBlock { Text = "Direct native Win32 Raw HID (0xFF60/0x61, VIA v12) read/write — changes flash to EEPROM & sync with Keychron Launcher.", FontSize = 11, Foreground = UiTheme.Brush("#8EFFFFFF"), Margin = new Thickness(0, 2, 0, 0) });
        left.Children.Add(titleCol);
        header.Children.Add(left);

        Grid.SetRow(header, 0);
        root.Children.Add(header);

        _bodyHost = new ContentControl { BorderBrush = UiTheme.Brush("#1AFFFFFF"), BorderThickness = new Thickness(0, 1, 0, 0) };
        Grid.SetRow(_bodyHost, 1);
        root.Children.Add(_bodyHost);
        Content = root;

        _onStateChanged = () =>
        {
            if (IsVisible)
            {
                if (_activeTab == StudioTab.Macros && _macrosDirty) return;
                SyncMacrosFromSnapshot(force: false);
                RefreshView();
            }
        };
        _ctrl.StateChanged += _onStateChanged;
        Closed += (_, _) => _ctrl.StateChanged -= _onStateChanged;
    }

    public void OpenStudio(ShortcutItem? preselectShortcut = null)
    {
        if (preselectShortcut != null)
        {
            _pendingBindShortcut = preselectShortcut;
            _activeTab = StudioTab.Keymap;
        }
        _isRecordingChord = false;
        SyncMacrosFromSnapshot(force: false);
        _ = _ctrl.KeychronEngine.RefreshAsync(notifyIfUnchanged: true);

        var wa = Win32WindowHelper.GetActiveMonitorWorkAreaDip(this);
        Width = Math.Min(1080, Math.Max(MinWidth, wa.Width * 0.80));
        Height = Math.Min(780, Math.Max(MinHeight, wa.Height * 0.82));
        Left = wa.Left + (wa.Width - Width) / 2;
        Top = wa.Top + (wa.Height - Height) / 2;

        RefreshView();
        Show();
        Activate();
    }

    private void SyncMacrosFromSnapshot(bool force = false)
    {
        if (!force && _macrosDirty) return;
        var snap = _ctrl.KeychronSnapshot;
        if (snap == null) return;
        for (int i = 0; i < 16; i++)
            _macroDrafts[i] = i < snap.Macros.Count ? snap.Macros[i] : "";
        _macrosDirty = false;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_isRecordingChord)
        {
            if (e.Key == Key.Escape && Keyboard.FocusedElement is not System.Windows.Controls.TextBox)
            {
                Hide();
                e.Handled = true;
            }
            return;
        }

        if (e.Key == Key.Escape)
        {
            _isRecordingChord = false;
            e.Handled = true;
            RefreshView();
            return;
        }

        Key k = e.Key == Key.System ? e.SystemKey : e.Key;
        int vk = KeyInterop.VirtualKeyFromKey(k);
        if (vk <= 0 || KeyCodeMap.IsModifierVk(vk)) { e.Handled = true; return; }

        // Use hardware modifier state so Win key chords are captured reliably!
        var mods = EventMonitorEngine.ReadHardwareModifiers();
        if (mods == KeyModifiers.None)
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= KeyModifiers.Control;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= KeyModifiers.Alt;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= KeyModifiers.Shift;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= KeyModifiers.Win;
        }

        _recordedChord = new KeyChord(mods, KeyCodeMap.LabelForVk(vk), vk);
        _isRecordingChord = false;
        e.Handled = true;
        RefreshView();
    }

    public void RefreshView()
    {
        var snap = _ctrl.KeychronSnapshot;
        _hdrTitle.Text = snap?.ProductName ?? "Keychron Q12 HE Firmware Studio";
        if (snap != null)
        {
            _hdrStatusTxt.Text = $"LIVE · VIA v{snap.ViaProtocolVersion} · {snap.LayerCount} Layers · {snap.MacroCount} Macros";
            _hdrStatusTxt.Foreground = UiTheme.Brush("#45E6A6");
            _hdrStatusPill.Background = UiTheme.Brush("#45E6A6", 0.16);
        }
        else
        {
            _hdrStatusTxt.Text = "DISCONNECTED";
            _hdrStatusTxt.Foreground = UiTheme.Brush("#FFB84D");
            _hdrStatusPill.Background = UiTheme.Brush("#FFB84D", 0.16);
        }

        _tabsBar.Children.Clear();
        foreach (var (tab, lbl) in new[] { (StudioTab.Keymap, "Visual Keymap & Knob"), (StudioTab.Macros, "Hardware Macros (M0–M15)"), (StudioTab.Backups, "Backups & Launcher") })
        {
            var capturedTab = tab;
            var b = UiFactory.PillButton(lbl, () =>
            {
                _isRecordingChord = false;
                _activeTab = capturedTab;
                if (capturedTab == StudioTab.Macros) SyncMacrosFromSnapshot(force: false);
                RefreshView();
            }, active: _activeTab == tab, fontSize: 11, padH: 9, padV: 5);
            b.Margin = new Thickness(4, 0, 0, 0);
            _tabsBar.Children.Add(b);
        }

        if (snap == null)
        {
            _bodyHost.Content = BuildDisconnectedView();
            return;
        }

        _bodyHost.Content = _activeTab switch
        {
            StudioTab.Keymap => BuildKeymapWorkspace(snap),
            StudioTab.Macros => BuildMacrosWorkspace(snap),
            StudioTab.Backups => BuildBackupsWorkspace(snap),
            _ => BuildKeymapWorkspace(snap)
        };
    }

    private UIElement BuildKeymapWorkspace(KeychronFirmwareSnapshot snap)
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Pending bind
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Layer bar
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Physical keyboard diagram
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Bottom split

        if (_pendingBindShortcut != null)
        {
            var ban = new DockPanel { Margin = new Thickness(18, 8, 18, 8) };
            var cancel = UiFactory.ActionButton("Cancel", () => { _pendingBindShortcut = null; RefreshView(); }, fontSize: 10.5, padH: 8, padV: 3);
            DockPanel.SetDock(cancel, Dock.Right);
            ban.Children.Add(cancel);
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var bolt = UiFactory.FluentGlyph("\uE945", 13, "#58F2C8");
            bolt.Margin = new Thickness(0, 0, 6, 0);
            sp.Children.Add(bolt);
            sp.Children.Add(new TextBlock { Text = $"Click any physical Q12 HE key below to assign: {_pendingBindShortcut.AppName} — {_pendingBindShortcut.Title}  ", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.Brush("#58F2C8"), VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(UiFactory.BuildKeycapStrip(_pendingBindShortcut.Tokens, KeycapSize.Compact, highlight: true));
            ban.Children.Add(sp);
            var banBorder = new Border { Background = UiTheme.Brush("#58F2C8", 0.12), Child = ban };
            Grid.SetRow(banBorder, 0);
            grid.Children.Add(banBorder);
        }

        // Layer Bar + Knob CW/CCW selectors
        var layerBar = new DockPanel { Margin = new Thickness(18, 10, 18, 10) };
        var knobs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        DockPanel.SetDock(knobs, Dock.Right);
        ushort ccwCode = _selectedLayer < snap.EncodersCcw.Count ? snap.EncodersCcw[_selectedLayer] : (ushort)0;
        ushort cwCode = _selectedLayer < snap.EncodersCw.Count ? snap.EncodersCw[_selectedLayer] : (ushort)0;
        var ccwBtn = UiFactory.PillButton($"↺ Knob CCW: {QmkKeycodeCodec.Decode(ccwCode).ShortLabel}", () => { _targetKind = TargetKind.EncoderCcw; RefreshView(); }, active: _targetKind == TargetKind.EncoderCcw, fontSize: 10.5, padH: 9, padV: 4);
        ccwBtn.Margin = new Thickness(0, 0, 6, 0);
        knobs.Children.Add(ccwBtn);
        knobs.Children.Add(UiFactory.PillButton($"↻ Knob CW: {QmkKeycodeCodec.Decode(cwCode).ShortLabel}", () => { _targetKind = TargetKind.EncoderCw; RefreshView(); }, active: _targetKind == TargetKind.EncoderCw, fontSize: 10.5, padH: 9, padV: 4));
        layerBar.Children.Add(knobs);

        var layerPills = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        layerPills.Children.Add(new TextBlock { Text = "LAYER:", FontSize = 10.5, FontWeight = FontWeights.ExtraBold, Foreground = UiTheme.Brush("#80FFFFFF"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        for (int l = 0; l < Math.Min(snap.LayerCount, QmkKeycodeCodec.LayerNames.Length); l++)
        {
            int capturedL = l;
            var lb = UiFactory.PillButton(QmkKeycodeCodec.LayerNames[l], () => { _selectedLayer = capturedL; RefreshView(); }, active: _selectedLayer == l, activeHex: "#B57BFF", fontSize: 10.5, padH: 8, padV: 4);
            lb.Margin = new Thickness(0, 0, 5, 0);
            layerPills.Children.Add(lb);
        }
        var layerScroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = layerPills };
        UiFactory.EnableHorizontalWheelScroll(layerScroll);
        layerBar.Children.Add(layerScroll);
        Grid.SetRow(layerBar, 1);
        grid.Children.Add(layerBar);

        // Physical Keychron Q12 HE 6x19 Southpaw Canvas (horizontally scrollable on narrow windows)
        var canvas = new Canvas
        {
            Width = UnitSize * 20.5 + 24,
            Height = UnitSize * 6.15 + 24
        };
        foreach (var k in QmkKeycodeCodec.Q12HeLayout)
        {
            ushort code = snap.Keycode(_selectedLayer, k.Row, k.Col);
            var dec = QmkKeycodeCodec.Decode(code);
            bool isSel = _targetKind == TargetKind.MatrixKey && _selectedKey.Id == k.Id;
            ushort fac = k.FactoryCodeForLayer(_selectedLayer);
            bool isRemapped = (_selectedLayer is 0 or 2) && fac != 0 && code != fac;

            string fillHex = isSel ? "#58F2C8"
                : (code is 0x0000 or 0x0001) ? "#0AFFFFFF"
                : isRemapped ? "#3858F2C8"
                : dec.IsCustomShortcutChord ? "#42B57BFF"
                : dec.Category is "Keychron" or "RGB" ? "#2E6BA8FF"
                : dec.Category == "Layer" ? "#38FFB84D"
                : "#1AFFFFFF";

            string borderHex = isSel ? "#FFFFFF"
                : isRemapped ? "#D858F2C8"
                : dec.IsCustomShortcutChord ? "#D8B57BFF"
                : "#2EFFFFFF";

            var keyContent = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
            keyContent.Children.Add(new TextBlock
            {
                Text = dec.ShortLabel,
                FontSize = dec.ShortLabel.Length > 4 ? 8.2 : 10.2,
                FontWeight = FontWeights.Bold,
                Foreground = code == 0x0001 ? UiTheme.Brush("#52FFFFFF") : (isSel ? UiTheme.Brush("#05090E") : UiTheme.Brush("#F4FFFFFF")),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            if (isRemapped || dec.IsCustomShortcutChord)
            {
                keyContent.Children.Add(new TextBlock
                {
                    Text = k.PhysicalLegend,
                    FontSize = 7.5,
                    Foreground = isSel ? UiTheme.Brush("#A805090E") : UiTheme.Brush("#D858F2C8"),
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center
                });
            }

            var btn = new System.Windows.Controls.Button
            {
                Width = k.Width * UnitSize - 3,
                Height = k.Height * UnitSize - 3,
                Background = UiTheme.Brush(fillHex),
                BorderBrush = UiTheme.Brush(borderHex),
                BorderThickness = new Thickness(isSel ? 1.8 : 0.9),
                Cursor = System.Windows.Input.Cursors.Hand,
                Content = keyContent,
                ToolTip = $"[{k.PhysicalLegend}] (R{k.Row},C{k.Col}) → {dec.FullName} (0x{code:X4})",
                Template = UiFactory.BuildRoundedButtonTemplate(k.IsEncoderClick ? 18 : 6.5)
            };
            var capturedKey = k;
            btn.Click += (_, _) =>
            {
                _targetKind = TargetKind.MatrixKey;
                _selectedKey = capturedKey;
                if (_pendingBindShortcut != null && _pendingBindShortcut.PlayableChords.Count > 0)
                {
                    ushort? enc = QmkKeycodeCodec.Encode(_pendingBindShortcut.PlayableChords[0]);
                    if (enc.HasValue)
                    {
                        var sc = _pendingBindShortcut;
                        _pendingBindShortcut = null;
                        FlashSelected(enc.Value, $"{sc.Title} ({sc.KeyString})");
                        return;
                    }
                }
                RefreshView();
            };
            Canvas.SetLeft(btn, 12 + k.X * UnitSize);
            Canvas.SetTop(btn, 12 + k.Y * UnitSize);
            canvas.Children.Add(btn);
        }

        var boardScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = canvas
        };
        UiFactory.EnableHorizontalWheelScroll(boardScroll);
        var boardBorder = new Border
        {
            CornerRadius = new CornerRadius(14),
            Background = UiTheme.Brush("#73000000"),
            BorderBrush = UiTheme.Brush("#20FFFFFF"),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Margin = new Thickness(18, 0, 18, 12),
            Child = boardScroll
        };
        Grid.SetRow(boardBorder, 2);
        grid.Children.Add(boardBorder);

        // Bottom Split: Selected Key Inspector | Bind Any KeySight Shortcut
        var split = new Grid { Margin = new Thickness(18, 0, 18, 14) };
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(440) });
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var leftPane = BuildSelectedKeyInspector(snap);
        Grid.SetColumn(leftPane, 0);
        split.Children.Add(leftPane);

        var rightPane = BuildBindShortcutPanel();
        Grid.SetColumn(rightPane, 2);
        split.Children.Add(rightPane);

        Grid.SetRow(split, 3);
        grid.Children.Add(split);
        return grid;
    }

    private UIElement BuildSelectedKeyInspector(KeychronFirmwareSnapshot snap)
    {
        string title;
        ushort curCode;
        ushort? factoryCode;

        if (_targetKind == TargetKind.EncoderCw)
        {
            title = "Rotary Knob Turn Clockwise (CW)";
            curCode = _selectedLayer < snap.EncodersCw.Count ? snap.EncodersCw[_selectedLayer] : (ushort)0;
            factoryCode = _selectedLayer is 0 or 2 ? (ushort)0x00A9 : (_selectedLayer is 1 or 3 ? (ushort)0x7827 : (ushort)0x0001);
        }
        else if (_targetKind == TargetKind.EncoderCcw)
        {
            title = "Rotary Knob Turn Counter-Clockwise (CCW)";
            curCode = _selectedLayer < snap.EncodersCcw.Count ? snap.EncodersCcw[_selectedLayer] : (ushort)0;
            factoryCode = _selectedLayer is 0 or 2 ? (ushort)0x00AA : (_selectedLayer is 1 or 3 ? (ushort)0x7828 : (ushort)0x0001);
        }
        else
        {
            title = $"Physical [{_selectedKey.PhysicalLegend}] · Row {_selectedKey.Row}, Col {_selectedKey.Col}";
            curCode = snap.Keycode(_selectedLayer, _selectedKey.Row, _selectedKey.Col);
            factoryCode = _selectedLayer is 0 or 2 ? _selectedKey.FactoryCodeForLayer(_selectedLayer) : null;
        }

        var dec = QmkKeycodeCodec.Decode(curCode);
        var sp = new StackPanel();

        var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        if (factoryCode.HasValue && factoryCode.Value != 0 && factoryCode.Value != curCode)
        {
            ushort fac = factoryCode.Value;
            var resetBtn = UiFactory.ActionButton("Reset Factory", () => FlashSelected(fac, $"Factory {QmkKeycodeCodec.Decode(fac).ShortLabel}"), fontSize: 10.5, padH: 8, padV: 4);
            resetBtn.IsEnabled = !_isFlashing;
            DockPanel.SetDock(resetBtn, Dock.Right);
            hdr.Children.Add(resetBtn);
        }
        var tCol = new StackPanel();
        tCol.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush("#FFFFFF") });
        tCol.Children.Add(new TextBlock { Text = $"Live EEPROM: {dec.FullName} (0x{curCode:X4})", FontFamily = UiTheme.MonoFont, FontSize = 11.2, Foreground = UiTheme.Brush("#58F2C8") });
        hdr.Children.Add(tCol);
        sp.Children.Add(hdr);

        sp.Children.Add(new TextBlock { Text = dec.Description, FontSize = 11.2, Foreground = UiTheme.Brush("#ADFFFFFF"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });

        if (!string.IsNullOrEmpty(_statusMessage))
            sp.Children.Add(BuildStatusBanner());

        // Record Chord & Flash
        var recStack = new StackPanel();
        recStack.Children.Add(new TextBlock { Text = "RECORD ANY KEY OR SHORTCUT CHORD → FLASH TO HARDWARE", FontSize = 9.8, FontWeight = FontWeights.ExtraBold, Foreground = UiTheme.Brush("#8BB8FF"), Margin = new Thickness(0, 0, 0, 7) });
        var recRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var recBtn = UiFactory.ActionButton(_isRecordingChord ? "Listening… Press Chord (Esc cancels)" : "Record Key / Chord", () =>
        {
            _isRecordingChord = !_isRecordingChord;
            if (_isRecordingChord) _recordedChord = null;
            RefreshView();
        }, _isRecordingChord ? "#FFB84D" : "#5865F2", _isRecordingChord ? "#06090F" : "#FFFFFF", 11, 10, 5);
        recBtn.Margin = new Thickness(0, 0, 8, 0);
        recRow.Children.Add(recBtn);

        if (_recordedChord != null)
        {
            var kc = UiFactory.BuildKeycapStrip(_recordedChord.Tokens, KeycapSize.Compact, highlight: true);
            kc.Margin = new Thickness(0, 0, 8, 0);
            recRow.Children.Add(kc);
            ushort? encoded = QmkKeycodeCodec.Encode(_recordedChord);
            if (encoded.HasValue)
            {
                var flashBtn = UiFactory.ActionButton("Flash to Q12 HE", () =>
                {
                    var rc = _recordedChord;
                    _recordedChord = null;
                    FlashSelected(encoded.Value, rc.DisplayString);
                }, "#45E6A6", "#05090E", 11, 10, 5);
                flashBtn.IsEnabled = !_isFlashing;
                recRow.Children.Add(flashBtn);
            }
        }
        recStack.Children.Add(recRow);
        sp.Children.Add(new Border { CornerRadius = new CornerRadius(10), Background = UiTheme.Brush("#0DFFFFFF"), Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 10), Child = recStack });

        // Raw Hex QMK Keycode Flash (1:1 parity with macOS KeychronStudioView.swift)
        var hexStack = new StackPanel();
        hexStack.Children.Add(new TextBlock { Text = "FLASH RAW QMK KEYCODE (HEX)", FontSize = 9.8, FontWeight = FontWeights.ExtraBold, Foreground = UiTheme.Brush("#58F2C8"), Margin = new Thickness(0, 0, 0, 6) });
        var hexDock = new DockPanel();
        var hexPreview = new TextBlock { FontFamily = UiTheme.MonoFont, FontSize = 10.5, Foreground = UiTheme.Brush("#99FFFFFF"), Margin = new Thickness(0, 5, 0, 0) };
        var hexBox = new System.Windows.Controls.TextBox
        {
            Text = _rawHexInput,
            Background = UiTheme.Brush("#14FFFFFF"),
            Foreground = UiTheme.Brush("#FFFFFF"),
            CaretBrush = UiTheme.Brush("#58F2C8"),
            BorderBrush = UiTheme.Brush("#24FFFFFF"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 4, 8, 4),
            FontFamily = UiTheme.MonoFont,
            FontSize = 11.5
        };
        var hexFlashBtn = UiFactory.ActionButton("Flash Hex", () =>
        {
            if (TryParseQmkHex(_rawHexInput, out ushort parsedHex))
            {
                var d = QmkKeycodeCodec.Decode(parsedHex);
                FlashSelected(parsedHex, $"{d.ShortLabel} (0x{parsedHex:X4})");
            }
            else
            {
                _isErrorStatus = true;
                _statusMessage = "✗ Enter a valid 16-bit QMK hex code (e.g. 0x00A8 or 0x7700).";
                RefreshView();
            }
        }, "#58F2C8", "#05090E", 10.5, 10, 4);
        hexFlashBtn.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(hexFlashBtn, Dock.Right);

        void UpdateHexPreview()
        {
            if (TryParseQmkHex(hexBox.Text, out ushort code))
            {
                var d = QmkKeycodeCodec.Decode(code);
                hexPreview.Text = $"Decoded: {d.FullName} ({d.Category})";
                hexPreview.Foreground = UiTheme.Brush("#58F2C8");
                hexFlashBtn.IsEnabled = !_isFlashing;
            }
            else
            {
                hexPreview.Text = string.IsNullOrWhiteSpace(hexBox.Text)
                    ? "Enter 0x0000–0xFFFF (e.g. 0x7700 for Macro M0, 0x00A8 for Mute)"
                    : "Invalid 16-bit hex code";
                hexPreview.Foreground = UiTheme.Brush(string.IsNullOrWhiteSpace(hexBox.Text) ? "#73FFFFFF" : "#FF7878");
                hexFlashBtn.IsEnabled = false;
            }
        }
        hexBox.TextChanged += (_, _) => { _rawHexInput = hexBox.Text; UpdateHexPreview(); };
        UpdateHexPreview();

        hexDock.Children.Add(hexFlashBtn);
        hexDock.Children.Add(hexBox);
        hexStack.Children.Add(hexDock);
        hexStack.Children.Add(hexPreview);
        sp.Children.Add(new Border { CornerRadius = new CornerRadius(10), Background = UiTheme.Brush("#0DFFFFFF"), Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 10), Child = hexStack });

        // Quick QMK Presets
        sp.Children.Add(new TextBlock { Text = "QUICK QMK / KEYCHRON FIRMWARE PRESETS (1-CLICK FLASH)", FontSize = 9.8, FontWeight = FontWeights.ExtraBold, Foreground = UiTheme.Brush("#B57BFF"), Margin = new Thickness(0, 0, 0, 6) });
        var wrap = new WrapPanel();
        foreach (var preset in QmkKeycodeCodec.SpecialPresets)
        {
            var captured = preset;
            var pb = UiFactory.ActionButton(preset.Label, () => FlashSelected(captured.Code, captured.Label), "#14FFFFFF", "#E6FFFFFF", 10.5, 8, 4, preset.Desc, 7);
            pb.IsEnabled = !_isFlashing;
            pb.Margin = new Thickness(0, 0, 5, 5);
            wrap.Children.Add(pb);
        }
        sp.Children.Add(wrap);

        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = sp };
    }

    private UIElement BuildBindShortcutPanel()
    {
        var dock = new DockPanel();
        var hdr = new TextBlock { Text = "BIND ANY WINDOWS / APP / SOVEREIGN SHORTCUT TO THIS PHYSICAL KEY", FontSize = 9.8, FontWeight = FontWeights.ExtraBold, Foreground = UiTheme.Brush("#58F2C8"), Margin = new Thickness(0, 0, 0, 7) };
        DockPanel.SetDock(hdr, Dock.Top);
        dock.Children.Add(hdr);

        var searchGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        var placeholder = new TextBlock
        {
            Text = "Filter shortcuts by app, title, keyword, or key…",
            FontSize = 11.5,
            Foreground = UiTheme.Brush("#66FFFFFF"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(9, 0, 8, 0),
            IsHitTestVisible = false,
            Visibility = string.IsNullOrEmpty(_shortcutSearch) ? Visibility.Visible : Visibility.Collapsed
        };
        var sb = new System.Windows.Controls.TextBox
        {
            Text = _shortcutSearch,
            Background = UiTheme.Brush("#14FFFFFF"),
            Foreground = UiTheme.Brush("#FFFFFF"),
            CaretBrush = UiTheme.Brush("#58F2C8"),
            BorderBrush = UiTheme.Brush("#24FFFFFF"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 5, 8, 5),
            FontSize = 12
        };
        searchGrid.Children.Add(sb);
        searchGrid.Children.Add(placeholder);
        DockPanel.SetDock(searchGrid, Dock.Top);
        dock.Children.Add(searchGrid);

        var listPanel = new StackPanel();
        void PopulateList()
        {
            listPanel.Children.Clear();
            string q = _shortcutSearch.Trim().ToLowerInvariant();
            int added = 0;
            foreach (var item in _ctrl.AllKnownShortcuts())
            {
                if (item.PlayableChords.Count == 0) continue;
                ushort? qmk = QmkKeycodeCodec.Encode(item.PlayableChords[0]);
                if (!qmk.HasValue) continue;
                if (!string.IsNullOrEmpty(q))
                {
                    string kw = string.Join(" ", item.Keywords);
                    string hay = $"{item.Title} {item.AppName} {item.Description} {item.KeyString} {kw}".ToLowerInvariant();
                    if (!hay.Contains(q)) continue;
                }
                var row = new DockPanel();
                var captured = item;
                ushort code = qmk.Value;
                var flashBtn = UiFactory.ActionButton("Flash", () => FlashSelected(code, $"{captured.Title} ({captured.KeyString})"), "#58F2C8", "#05090E", 10.5, 9, 3);
                flashBtn.IsEnabled = !_isFlashing;
                flashBtn.Margin = new Thickness(8, 0, 0, 0);
                DockPanel.SetDock(flashBtn, Dock.Right);
                row.Children.Add(flashBtn);

                var kc = UiFactory.BuildKeycapStrip(item.Tokens, KeycapSize.Compact);
                DockPanel.SetDock(kc, Dock.Right);
                row.Children.Add(kc);

                var txts = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
                txts.Children.Add(new TextBlock { Text = $"{item.AppName} · {item.Title}", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.Brush("#FFFFFF"), TextTrimming = TextTrimming.CharacterEllipsis });
                txts.Children.Add(new TextBlock { Text = item.Description, FontSize = 10, Foreground = UiTheme.Brush("#8EFFFFFF"), TextTrimming = TextTrimming.CharacterEllipsis });
                row.Children.Add(txts);

                listPanel.Children.Add(new Border { CornerRadius = new CornerRadius(8), Background = UiTheme.Brush("#0BFFFFFF"), Padding = new Thickness(9, 6, 9, 6), Margin = new Thickness(0, 0, 0, 5), Child = row });
                if (++added >= 45) break;
            }
        }
        sb.TextChanged += (_, _) =>
        {
            _shortcutSearch = sb.Text;
            placeholder.Visibility = string.IsNullOrEmpty(sb.Text) ? Visibility.Visible : Visibility.Collapsed;
            PopulateList();
        };
        PopulateList();

        dock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = listPanel });
        return dock;
    }

    private UIElement BuildMacrosWorkspace(KeychronFirmwareSnapshot snap)
    {
        var dock = new DockPanel { Margin = new Thickness(18) };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var rightActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(rightActions, Dock.Right);

        if (_macrosDirty)
        {
            var reloadBtn = UiFactory.ActionButton("Reload from EEPROM", () =>
            {
                SyncMacrosFromSnapshot(force: true);
                RefreshView();
            }, "#1AFFFFFF", "#FFB84D", 11, 10, 6, "Discard unsaved draft edits and reload live macros from Q12 HE");
            reloadBtn.Margin = new Thickness(0, 0, 8, 0);
            reloadBtn.IsEnabled = !_isFlashing;
            rightActions.Children.Add(reloadBtn);
        }

        var flashBtn = UiFactory.ActionButton(_isFlashing ? "Flashing…" : "Flash All Macros to Q12 HE",
            () => _ = FlashMacrosAsync(), "#58F2C8", "#05090E", 11.5, 14, 7);
        flashBtn.IsEnabled = !_isFlashing;
        rightActions.Children.Add(flashBtn);
        top.Children.Add(rightActions);

        var tStack = new StackPanel();
        tStack.Children.Add(new TextBlock { Text = $"Hardware Macros Stored in Q12 HE EEPROM ({snap.MacroBufferSize} bytes total)", FontSize = 13.5, FontWeight = FontWeights.Bold });
        tStack.Children.Add(new TextBlock { Text = "Assign Macro M0–M15 onto any physical key in the Visual Keymap tab, then flash macro text below.", FontSize = 11.5, Foreground = UiTheme.Brush("#99FFFFFF") });
        top.Children.Add(tStack);
        DockPanel.SetDock(top, Dock.Top);
        dock.Children.Add(top);

        if (!string.IsNullOrEmpty(_statusMessage))
        {
            var banner = BuildStatusBanner();
            DockPanel.SetDock(banner, Dock.Top);
            dock.Children.Add(banner);
        }

        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        for (int i = 0; i < 16; i++)
        {
            int idx = i;
            var row = new DockPanel();
            var lbl = new TextBlock { Text = $"M{idx}", FontFamily = UiTheme.MonoFont, FontSize = 11.5, FontWeight = FontWeights.ExtraBold, Foreground = UiTheme.Brush("#B57BFF"), Width = 34, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(lbl, Dock.Left);
            row.Children.Add(lbl);
            var tb = new System.Windows.Controls.TextBox
            {
                Text = _macroDrafts[idx],
                Background = UiTheme.Brush("#14FFFFFF"),
                Foreground = UiTheme.Brush("#FFFFFF"),
                CaretBrush = UiTheme.Brush("#58F2C8"),
                BorderBrush = UiTheme.Brush("#24FFFFFF"),
                Padding = new Thickness(7, 4, 7, 4),
                FontSize = 12
            };
            tb.TextChanged += (_, _) => { _macroDrafts[idx] = tb.Text; _macrosDirty = true; };
            row.Children.Add(tb);
            grid.Children.Add(new Border { CornerRadius = new CornerRadius(9), Background = UiTheme.Brush("#0BFFFFFF"), Padding = new Thickness(8), Margin = new Thickness(4), Child = row });
        }
        dock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = grid });
        return dock;
    }

    private UIElement BuildBackupsWorkspace(KeychronFirmwareSnapshot snap)
    {
        var sp = new StackPanel { Margin = new Thickness(18) };
        var topRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        var saveBtn = UiFactory.ActionButton("Save Snapshot Backup Now", () =>
        {
            string? path = _ctrl.KeychronEngine.SaveBackup(snap, "manual");
            _isErrorStatus = path == null;
            _statusMessage = path != null ? $"✓ Saved backup: {Path.GetFileName(path)}" : "✗ Failed to save backup.";
            RefreshView();
        }, "#58F2C8", "#05090E", 11.5, 14, 7);
        saveBtn.Margin = new Thickness(0, 0, 10, 0);
        topRow.Children.Add(saveBtn);
        topRow.Children.Add(UiFactory.ActionButton("Open Keychron Launcher (Hall Effect / Rapid Trigger) ↗", () => _ctrl.RebindEngine.OpenKeychronLauncher()));
        sp.Children.Add(topRow);

        if (!string.IsNullOrEmpty(_statusMessage))
            sp.Children.Add(BuildStatusBanner());

        sp.Children.Add(new TextBlock { Text = "SAVED Q12 HE FIRMWARE SNAPSHOTS, NEWEST FIRST (CROSS-OS MAC/WIN JSON · PRE-WRITE BACKUP EACH SESSION, THEN EVERY 15 MIN)", FontSize = 10.5, FontWeight = FontWeights.ExtraBold, Foreground = UiTheme.Brush("#8BB8FF"), Margin = new Thickness(0, 0, 0, 8) });

        var backups = _ctrl.KeychronEngine.ListBackups();
        if (backups.Count == 0)
        {
            sp.Children.Add(new TextBlock { Text = "No backups saved yet. Click 'Save Snapshot Backup Now' to archive your current 8-layer Q12 HE layout.", FontSize = 12, Foreground = UiTheme.Brush("#99FFFFFF") });
        }
        else
        {
            foreach (var fp in backups)
            {
                string capturedPath = fp;
                var row = new DockPanel();
                var resBtn = UiFactory.ActionButton("Restore to Q12 HE", () =>
                {
                    if (_isFlashing) return;
                    var confirm = MessageBox.Show(
                        this,
                        $"Restore firmware snapshot \"{Path.GetFileName(capturedPath)}\" into your Keychron Q12 HE EEPROM?\n\nA pre-restore safety backup of your current layout will be saved automatically.",
                        "Confirm Keychron Q12 HE Restore",
                        MessageBoxButton.OKCancel,
                        MessageBoxImage.Warning);
                    if (confirm == MessageBoxResult.OK)
                        _ = RestoreBackupSafeAsync(capturedPath);
                }, fontSize: 11, padH: 10, padV: 4);
                resBtn.IsEnabled = !_isFlashing;
                DockPanel.SetDock(resBtn, Dock.Right);
                row.Children.Add(resBtn);
                var fnRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var docIc = UiFactory.FluentGlyph("\uE8A5", 13, "#8BB8FF");
                docIc.Margin = new Thickness(0, 0, 7, 0);
                fnRow.Children.Add(docIc);
                fnRow.Children.Add(new TextBlock { Text = Path.GetFileName(fp), FontFamily = UiTheme.MonoFont, FontSize = 12, Foreground = UiTheme.Brush("#E8FFFFFF"), VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(fnRow);
                sp.Children.Add(new Border { CornerRadius = new CornerRadius(9), Background = UiTheme.Brush("#0DFFFFFF"), Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 6), Child = row });
            }
        }
        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = sp };
    }

    private UIElement BuildDisconnectedView()
    {
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
        sp.Children.Add(UiFactory.FluentGlyph("\uE765", 42, "#FFB84D"));
        sp.Children.Add(new TextBlock { Text = "Keychron Q12 HE Not Detected on USB Raw HID", FontSize = 16, FontWeight = FontWeights.Bold, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 6) });
        sp.Children.Add(new TextBlock { Text = "Connect your Keychron Q12 HE via USB cable (or close Keychron Launcher if holding an exclusive lock), then click Rescan.", FontSize = 12.5, Foreground = UiTheme.Brush("#A8FFFFFF"), TextAlignment = TextAlignment.Center, MaxWidth = 460, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) });
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
        var rBtn = UiFactory.ActionButton("Rescan USB HID", () => _ = _ctrl.KeychronEngine.RefreshAsync(notifyIfUnchanged: true), "#58F2C8", "#05090E");
        rBtn.Margin = new Thickness(0, 0, 10, 0);
        row.Children.Add(rBtn);
        row.Children.Add(UiFactory.ActionButton("Open Keychron Launcher ↗", () => _ctrl.RebindEngine.OpenKeychronLauncher()));
        sp.Children.Add(row);
        return sp;
    }

    private Border BuildStatusBanner() => new()
    {
        CornerRadius = new CornerRadius(8),
        Background = UiTheme.Brush(_isErrorStatus ? "#FF6B6B" : "#45E6A6", 0.15),
        Padding = new Thickness(9, 6, 9, 6),
        Margin = new Thickness(0, 0, 0, 10),
        Child = new TextBlock { Text = _statusMessage ?? "", FontSize = 11.2, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.Brush(_isErrorStatus ? "#FF7878" : "#45E6A6"), TextWrapping = TextWrapping.Wrap }
    };

    private static bool TryParseQmkHex(string? raw, out ushort value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string s = raw.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        return ushort.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
    }

    private void FlashSelected(ushort keycode, string label) => _ = FlashSelectedAsync(keycode, label);

    private async Task FlashSelectedAsync(ushort keycode, string label)
    {
        if (_isFlashing) return;
        _isFlashing = true;
        _isErrorStatus = false;
        _statusMessage = $"Flashing {label} to Keychron Q12 HE EEPROM…";
        RefreshView();

        try
        {
            (bool Ok, string Message, KeychronFirmwareSnapshot? Snapshot) res = _targetKind switch
            {
                TargetKind.MatrixKey => await _ctrl.KeychronEngine.WriteKeycodeAsync(_selectedLayer, _selectedKey.Row, _selectedKey.Col, keycode),
                TargetKind.EncoderCw => await _ctrl.KeychronEngine.WriteEncoderAsync(_selectedLayer, true, keycode),
                TargetKind.EncoderCcw => await _ctrl.KeychronEngine.WriteEncoderAsync(_selectedLayer, false, keycode),
                _ => (false, "Unknown target", (KeychronFirmwareSnapshot?)null)
            };
            _isErrorStatus = !res.Ok;
            _statusMessage = (res.Ok ? "✓ " : "✗ ") + res.Message;
        }
        catch (Exception ex)
        {
            _isErrorStatus = true;
            _statusMessage = $"✗ Flash error: {ex.Message}";
        }
        finally
        {
            _isFlashing = false;
            RefreshView();
        }
    }

    private async Task FlashMacrosAsync()
    {
        if (_isFlashing) return;
        _isFlashing = true;
        _isErrorStatus = false;
        _statusMessage = "Flashing M0–M15 hardware macros to Keychron Q12 HE EEPROM…";
        RefreshView();

        try
        {
            var res = await _ctrl.KeychronEngine.WriteMacrosAsync(_macroDrafts);
            _isErrorStatus = !res.Ok;
            _statusMessage = (res.Ok ? "✓ " : "✗ ") + res.Message;
            if (res.Ok) _macrosDirty = false;
        }
        catch (Exception ex)
        {
            _isErrorStatus = true;
            _statusMessage = $"✗ Macro flash error: {ex.Message}";
        }
        finally
        {
            _isFlashing = false;
            RefreshView();
        }
    }

    private async Task RestoreBackupSafeAsync(string path)
    {
        if (_isFlashing) return;
        _isFlashing = true;
        _isErrorStatus = false;
        _statusMessage = $"Restoring {Path.GetFileName(path)} to Keychron Q12 HE EEPROM…";
        RefreshView();

        try
        {
            var res = await _ctrl.KeychronEngine.RestoreBackupAsync(path);
            _isErrorStatus = !res.Ok;
            _statusMessage = (res.Ok ? "✓ " : "✗ ") + res.Message;
            if (res.Ok) _macrosDirty = false;
        }
        catch (Exception ex)
        {
            _isErrorStatus = true;
            _statusMessage = $"✗ Restore error: {ex.Message}";
        }
        finally
        {
            _isFlashing = false;
            RefreshView();
        }
    }
}
