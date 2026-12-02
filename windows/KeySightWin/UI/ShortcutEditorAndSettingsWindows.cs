using System.Diagnostics;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using KeySightWin.Catalog;
using KeySightWin.Engine;
using KeySightWin.Models;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Orientation = System.Windows.Controls.Orientation;

namespace KeySightWin.UI;

/// <summary>
/// Two-Way Shortcut Editor &amp; Custom Shortcut Creator — 1:1 parity with macOS ShortcutEditorView.swift:
/// Dark Fluent titlebar, live real-time tactile Keycap Preview strip, Win-aware chord recorder,
/// full metadata editing for custom shortcuts, smart Save/Apply Live Rebind CTA, and 1-click Q12 HE flashing.
/// </summary>
public sealed class ShortcutEditorWindow : Window
{
    private readonly KeySightController _ctrl;
    private readonly ShortcutItem? _existing;
    private readonly bool _isEditingMeta;
    private readonly System.Windows.Controls.TextBox _titleBox;
    private readonly System.Windows.Controls.TextBox _catBox;
    private readonly System.Windows.Controls.TextBox _descBox;
    private readonly System.Windows.Controls.TextBox _tokensBox;
    private readonly System.Windows.Controls.ComboBox _appCombo;
    private readonly System.Windows.Controls.CheckBox _applyRealCb;
    private readonly System.Windows.Controls.CheckBox _globalCb;
    private readonly System.Windows.Controls.Button _recordBtn;
    private readonly System.Windows.Controls.Button _saveBtn;
    private readonly Border _previewHost;
    private readonly TextBlock _statusTxt;
    private bool _recording;

    public ShortcutEditorWindow(KeySightController controller, ShortcutItem? existing)
    {
        _ctrl = controller;
        _existing = existing;
        _isEditingMeta = existing == null || existing.IsCustom;

        Title = existing != null ? $"Edit / Rebind: {existing.Title}" : "Add Custom Shortcut — KeySight";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = UiTheme.Brush("#0E1119");
        Foreground = UiTheme.Brush("#FFFFFF");
        ResizeMode = ResizeMode.NoResize;
        FontFamily = UiTheme.SansFont;
        Icon = TrayIconRenderer.GetWpfAppIcon();
        Win32WindowHelper.ApplyDarkTitleBar(this);

        PreviewKeyDown += OnPreviewKeyDown;

        var sp = new StackPanel { Margin = new Thickness(20, 18, 20, 18) };

        // Header row with optional Q12 HE direct button (matches ShortcutEditorView.swift)
        var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        if (existing != null && existing.PlayableChords.Count > 0)
        {
            var q12Btn = UiFactory.ActionButton("Assign to Q12 HE Key…", () =>
            {
                Close();
                _ctrl.OpenKeychronStudio(existing);
            }, "#28B57BFF", "#D9C2FF", 11, 10, 5, "Flash this shortcut directly onto a physical Keychron Q12 HE key", 8, "\uE765");
            DockPanel.SetDock(q12Btn, Dock.Right);
            hdr.Children.Add(q12Btn);
        }
        var titleBlock = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titleBlock.Children.Add(new TextBlock
        {
            Text = existing != null ? $"Edit / Rebind: {existing.Title}" : "Add Custom Windows Shortcut",
            FontSize = 15.5,
            FontWeight = FontWeights.Bold,
            Foreground = UiTheme.Brush("#FFFFFF"),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        titleBlock.Children.Add(new TextBlock
        {
            Text = existing != null ? $"{existing.AppName} · {existing.Category}" : "Add to any app or global shortcut layer",
            FontSize = 11,
            Foreground = UiTheme.Brush("#8EFFFFFF"),
            Margin = new Thickness(0, 2, 0, 0)
        });
        hdr.Children.Add(titleBlock);
        sp.Children.Add(hdr);

        // Live Tactile Keycap Preview Card (1:1 with macOS ShortcutEditorView.swift)
        _previewHost = new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = UiTheme.Brush("#0DFFFFFF"),
            BorderBrush = UiTheme.Brush("#24FFFFFF"),
            BorderThickness = new Thickness(0.9),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(0, 0, 0, 14),
            MinHeight = 56
        };
        sp.Children.Add(_previewHost);

        _appCombo = new System.Windows.Controls.ComboBox { Margin = new Thickness(0, 0, 0, 4) };
        string targetAppId = existing?.AppId ?? _ctrl.CanonicalActiveAppId;
        string targetAppName = existing?.AppName ?? _ctrl.ActiveAppName;
        bool targetInCatalog = CuratedCatalog.AllProfiles.Any(p => p.Id.Equals(targetAppId, StringComparison.OrdinalIgnoreCase));
        if (!targetInCatalog && !string.IsNullOrWhiteSpace(targetAppId))
        {
            _appCombo.Items.Add(new ComboBoxItem
            {
                Content = $"Current App ({targetAppName})",
                Tag = (Id: targetAppId, Name: targetAppName)
            });
        }
        foreach (var p in CuratedCatalog.AllProfiles)
            _appCombo.Items.Add(new ComboBoxItem { Content = p.DisplayName, Tag = (Id: p.Id, Name: p.DisplayName) });

        int selectedIdx = 0;
        for (int i = 0; i < _appCombo.Items.Count; i++)
        {
            if (_appCombo.Items[i] is ComboBoxItem ci && ci.Tag is ValueTuple<string, string> pair
                && pair.Item1.Equals(targetAppId, StringComparison.OrdinalIgnoreCase))
            {
                selectedIdx = i;
                break;
            }
        }
        _appCombo.SelectedIndex = selectedIdx;
        _appCombo.IsEnabled = _isEditingMeta;
        sp.Children.Add(Labeled("App / Layer", _appCombo));

        _titleBox = InputBox(existing?.Title ?? ""); _titleBox.IsReadOnly = !_isEditingMeta;
        _catBox = InputBox(existing?.Category ?? "Custom"); _catBox.IsReadOnly = !_isEditingMeta;
        _descBox = InputBox(existing?.Description ?? ""); _descBox.IsReadOnly = !_isEditingMeta;
        sp.Children.Add(Labeled("Title", _titleBox));
        sp.Children.Add(Labeled("Category", _catBox));
        sp.Children.Add(Labeled("Plain-English Description", _descBox));

        var keyDock = new DockPanel();
        _recordBtn = UiFactory.ActionButton("Record Chord", ToggleRecordMode, "#5865F2", "#FFFFFF", 11, 12, 6, fluentIcon: "\uE7C8");
        _recordBtn.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(_recordBtn, Dock.Right);
        keyDock.Children.Add(_recordBtn);
        _tokensBox = InputBox(existing != null ? string.Join(" + ", existing.Tokens) : "");
        keyDock.Children.Add(_tokensBox);
        sp.Children.Add(Labeled("Shortcut Keys (click Record or type e.g. Ctrl + Alt + K)", keyDock));

        var backend = existing != null && !existing.IsCustom ? _ctrl.RebindEngine.GetBackend(existing) : null;
        if (backend != null)
        {
            var infoStack = new StackPanel();
            var infoRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var ic = UiFactory.FluentGlyph(backend.IsRealSystemWrite ? "\uE945" : "\uE946", 13, backend.IsRealSystemWrite ? "#58F2C8" : "#8BB8FF");
            ic.Margin = new Thickness(0, 0, 8, 0);
            infoRow.Children.Add(ic);
            infoRow.Children.Add(new TextBlock
            {
                Text = (backend.IsRealSystemWrite ? "Real Two-Way Config Write: " : "") + backend.SummaryLabel,
                FontSize = 11,
                Foreground = UiTheme.Brush("#E6FFFFFF"),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 468
            });
            infoStack.Children.Add(infoRow);

            if (!backend.IsRealSystemWrite)
            {
                var openSys = UiFactory.ActionButton("Open Windows Keyboard Settings ↗", () => _ctrl.RebindEngine.OpenWindowsKeyboardSettings(), "#18FFFFFF", "#9EC5FF", 10.5, 9, 4);
                openSys.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
                openSys.Margin = new Thickness(21, 7, 0, 0);
                infoStack.Children.Add(openSys);
            }

            sp.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = UiTheme.Brush(backend.IsRealSystemWrite ? "#58F2C8" : "#6BA8FF", 0.12),
                BorderBrush = UiTheme.Brush(backend.IsRealSystemWrite ? "#58F2C8" : "#6BA8FF", 0.30),
                BorderThickness = new Thickness(0.8),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 2, 0, 10),
                Child = infoStack
            });
        }

        _applyRealCb = new System.Windows.Controls.CheckBox
        {
            Content = "Apply directly to underlying Windows app config (with .keysight.bak backup)",
            IsChecked = backend?.IsRealSystemWrite == true,
            IsEnabled = backend?.IsRealSystemWrite == true,
            Foreground = UiTheme.Brush("#DCFFFFFF"),
            FontSize = 11.5,
            Margin = new Thickness(0, 0, 0, 8),
            Visibility = existing != null && !existing.IsCustom ? Visibility.Visible : Visibility.Collapsed
        };
        sp.Children.Add(_applyRealCb);

        _globalCb = new System.Windows.Controls.CheckBox
        {
            Content = "Global Shortcut (always visible across all apps)",
            IsChecked = existing?.IsGlobal ?? false,
            Foreground = UiTheme.Brush("#DCFFFFFF"),
            FontSize = 11.5,
            Margin = new Thickness(0, 0, 0, 10),
            Visibility = _isEditingMeta ? Visibility.Visible : Visibility.Collapsed
        };
        sp.Children.Add(_globalCb);

        _statusTxt = new TextBlock { FontSize = 11.5, Foreground = UiTheme.Brush("#FF7878"), Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap };
        sp.Children.Add(_statusTxt);

        var btns = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        var rightBtns = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(rightBtns, Dock.Right);
        var cancelBtn = UiFactory.ActionButton("Cancel", Close, fontSize: 11.5, padH: 14, padV: 6);
        cancelBtn.Margin = new Thickness(0, 0, 8, 0);
        rightBtns.Children.Add(cancelBtn);
        string saveLabel = existing != null && !existing.IsCustom && _applyRealCb.IsChecked == true ? "Apply Live Rebind" : "Save";
        _saveBtn = UiFactory.ActionButton(saveLabel, SaveAndClose, "#58F2C8", "#05090E", 12, 16, 6);
        rightBtns.Children.Add(_saveBtn);
        btns.Children.Add(rightBtns);

        _applyRealCb.Checked += (_, _) => _saveBtn.Content = "Apply Live Rebind";
        _applyRealCb.Unchecked += (_, _) => _saveBtn.Content = "Save";

        var leftBtns = new StackPanel { Orientation = Orientation.Horizontal };
        if (existing != null)
        {
            if (existing.IsOverridden)
            {
                var rst = UiFactory.ActionButton("Reset Default", () => { _ctrl.ResetOverride(existing.Id); Close(); }, "#22FFB84D", "#FFB84D", 11, 10, 6);
                rst.Margin = new Thickness(0, 0, 6, 0);
                leftBtns.Children.Add(rst);
            }
            if (existing.IsCustom)
            {
                var del = UiFactory.ActionButton("Delete", () => { _ctrl.DeleteCustomShortcut(existing.Id); Close(); }, "#28FF6B6B", "#FF7878", 11, 10, 6);
                del.Margin = new Thickness(0, 0, 6, 0);
                leftBtns.Children.Add(del);
            }
        }
        btns.Children.Add(leftBtns);
        sp.Children.Add(btns);

        _tokensBox.TextChanged += (_, _) => { UpdateKeycapPreview(); UpdateSaveEnabled(); };
        _titleBox.TextChanged += (_, _) => UpdateSaveEnabled();

        UpdateKeycapPreview();
        UpdateSaveEnabled();
        Content = sp;
    }

    private void UpdateSaveEnabled()
    {
        bool hasTokens = KeyCodeMap.ParseStringChordToTokens(_tokensBox.Text).Count > 0;
        bool hasTitle = !_isEditingMeta || !string.IsNullOrWhiteSpace(_titleBox.Text);
        _saveBtn.IsEnabled = hasTokens && hasTitle;
    }

    private void ToggleRecordMode()
    {
        _recording = !_recording;
        _recordBtn.Content = BuildRecordBtnContent(_recording);
        _recordBtn.Background = UiTheme.Brush(_recording ? "#FFB84D" : "#5865F2");
        _recordBtn.Foreground = UiTheme.Brush(_recording ? "#06090F" : "#FFFFFF");
        UpdateKeycapPreview();
    }

    private static StackPanel BuildRecordBtnContent(bool recording)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var ic = UiFactory.FluentGlyph(recording ? "\uE71A" : "\uE7C8", 11, recording ? "#06090F" : "#FFFFFF");
        ic.Margin = new Thickness(0, 0, 5, 0);
        sp.Children.Add(ic);
        sp.Children.Add(new TextBlock { Text = recording ? "Listening… (Esc cancels)" : "Record Chord", VerticalAlignment = VerticalAlignment.Center });
        return sp;
    }

    private void UpdateKeycapPreview()
    {
        var tokens = KeyCodeMap.ParseStringChordToTokens(_tokensBox.Text);
        if (_recording)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var dot = new Ellipse { Width = 8, Height = 8, Fill = UiTheme.Brush("#FFB84D"), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(dot);
            row.Children.Add(new TextBlock { Text = "Press your new shortcut chord on the keyboard now (Esc cancels)…", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.Brush("#FFB84D"), VerticalAlignment = VerticalAlignment.Center });
            _previewHost.BorderBrush = UiTheme.Brush("#FFB84D", 0.7);
            _previewHost.Child = row;
            return;
        }

        _previewHost.BorderBrush = tokens.Count > 0 ? UiTheme.Brush("#58F2C8", 0.35) : UiTheme.Brush("#24FFFFFF");
        if (tokens.Count == 0)
        {
            _previewHost.Child = new TextBlock
            {
                Text = "Live keycap preview will appear here",
                FontSize = 11.5,
                Foreground = UiTheme.Brush("#66FFFFFF"),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }
        else
        {
            var strip = UiFactory.BuildKeycapStrip(tokens, KeycapSize.Large, highlight: true);
            strip.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
            _previewHost.Child = strip;
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_recording)
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            return;
        }
        if (e.Key == Key.Escape)
        {
            ToggleRecordMode();
            e.Handled = true;
            return;
        }

        Key k = e.Key == Key.System ? e.SystemKey : e.Key;
        int vk = KeyInterop.VirtualKeyFromKey(k);
        if (vk <= 0 || KeyCodeMap.IsModifierVk(vk)) { e.Handled = true; return; }

        // Read hardware modifiers so Win-key chords capture reliably!
        var mods = EventMonitorEngine.ReadHardwareModifiers();
        if (mods == KeyModifiers.None)
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= KeyModifiers.Control;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= KeyModifiers.Alt;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= KeyModifiers.Shift;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= KeyModifiers.Win;
        }

        var chord = new KeyChord(mods, KeyCodeMap.LabelForVk(vk), vk);
        _recording = false;
        _tokensBox.Text = chord.DisplayString;
        _recordBtn.Content = BuildRecordBtnContent(false);
        _recordBtn.Background = UiTheme.Brush("#5865F2");
        _recordBtn.Foreground = UiTheme.Brush("#FFFFFF");
        UpdateKeycapPreview();
        UpdateSaveEnabled();
        e.Handled = true;
    }

    private void SaveAndClose()
    {
        var tokens = KeyCodeMap.ParseStringChordToTokens(_tokensBox.Text);
        if (tokens.Count == 0) { _statusTxt.Text = "Please enter or record at least one key."; return; }

        if (_existing != null && !_existing.IsCustom)
        {
            var res = _ctrl.SaveRebind(_existing, tokens, _applyRealCb.IsChecked == true);
            if (!res.Ok) { _statusTxt.Text = res.Message; return; }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(_titleBox.Text)) { _statusTxt.Text = "Please enter a title."; return; }
            string appId = "layer.windows";
            string appName = "Windows 11";
            if ((_appCombo.SelectedItem as ComboBoxItem)?.Tag is ValueTuple<string, string> pair)
            {
                appId = pair.Item1;
                appName = pair.Item2;
            }
            if (_existing != null && _existing.IsCustom)
            {
                _ctrl.UpdateCustomShortcut(_existing.Id, appId, appName, _catBox.Text,
                    _titleBox.Text.Trim(), _descBox.Text.Trim(), tokens, _globalCb.IsChecked == true);
            }
            else
            {
                _ctrl.AddCustomShortcut(appId, appName, _catBox.Text,
                    _titleBox.Text.Trim(), _descBox.Text.Trim(), tokens, _globalCb.IsChecked == true);
            }
        }
        Close();
    }

    private static StackPanel Labeled(string lbl, UIElement child)
    {
        var s = new StackPanel { Margin = new Thickness(0, 0, 0, 9) };
        s.Children.Add(new TextBlock { Text = lbl, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = UiTheme.Brush("#99FFFFFF"), Margin = new Thickness(0, 0, 0, 4) });
        s.Children.Add(child);
        return s;
    }

    private static System.Windows.Controls.TextBox InputBox(string text) => new()
    {
        Text = text,
        Background = UiTheme.Brush("#14FFFFFF"),
        Foreground = UiTheme.Brush("#FFFFFF"),
        CaretBrush = UiTheme.Brush("#58F2C8"),
        BorderBrush = UiTheme.Brush("#24FFFFFF"),
        BorderThickness = new Thickness(1),
        Padding = new Thickness(8, 6, 8, 6),
        FontSize = 12
    };
}

/// <summary>
/// KeySight Preferences Window — 4-card dark glass layout matching macOS SettingsView.swift 1:1:
///  1. Permissions &amp; Live Engines (hook health, elevation, synced config sources)
///  2. Instant Peek &amp; Global Triggers (Left Ctrl + Left Alt delay sliders, global hotkeys)
///  3. Ambient Trainer &amp; Habit-Building Overlays (Coach, Echo, Echo-only-known, Ribbon, Strip, Auto-Master stepper)
///  4. Appearance &amp; Startup (HUD glass opacity, Hide Mastered, Launch at Login)
/// </summary>
public sealed class SettingsWindow : Window
{
    private readonly KeySightController _ctrl;
    private readonly StackPanel _bodyPanel;
    private readonly Action _onStateChanged;
    private bool _suppressEvents;
    private bool _isDraggingSlider;

    public bool AllowClose { get; set; }

    public SettingsWindow(KeySightController controller)
    {
        _ctrl = controller;
        Title = "KeySight Settings";
        Width = 600;
        Height = 700;
        MinWidth = 540;
        MinHeight = 560;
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
                Hide();
            }
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Hide(); e.Handled = true; } };

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Header
        var hdr = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 16, 20, 12), VerticalAlignment = VerticalAlignment.Center };
        hdr.Children.Add(new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(9),
            ClipToBounds = true, Margin = new Thickness(0, 0, 11, 0),
            Child = new System.Windows.Controls.Image { Width = 32, Height = 32, Source = TrayIconRenderer.GetWpfAppIcon() }
        });
        var titleCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titleCol.Children.Add(new TextBlock { Text = "KeySight Settings", FontSize = 16, FontWeight = FontWeights.Bold, Foreground = UiTheme.Brush("#FFFFFF") });
        titleCol.Children.Add(new TextBlock { Text = "Zero-conflict triggers · Right Alt reserved for Hex · Double-Tap Win reserved for Raycast", FontSize = 11, Foreground = UiTheme.Brush("#8EFFFFFF"), Margin = new Thickness(0, 2, 0, 0) });
        hdr.Children.Add(titleCol);
        Grid.SetRow(hdr, 0);
        root.Children.Add(hdr);

        // Scrollable 4-card body
        _bodyPanel = new StackPanel { Margin = new Thickness(20, 6, 20, 16) };
        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            BorderBrush = UiTheme.Brush("#1AFFFFFF"),
            BorderThickness = new Thickness(0, 1, 0, 1),
            Content = _bodyPanel
        };
        Grid.SetRow(scroller, 1);
        root.Children.Add(scroller);

        // Footer Actions
        var footer = new DockPanel { Margin = new Thickness(20, 12, 20, 14) };
        var doneBtn = UiFactory.ActionButton("Done", Hide, "#58F2C8", "#05090E", 12, 18, 6);
        DockPanel.SetDock(doneBtn, Dock.Right);
        footer.Children.Add(doneBtn);

        var leftBtns = new StackPanel { Orientation = Orientation.Horizontal };
        var kbBtn = UiFactory.ActionButton("Windows Keyboard Settings", () => _ctrl.RebindEngine.OpenWindowsKeyboardSettings(), fontSize: 11, padH: 10, padV: 6, fluentIcon: "\uE765");
        kbBtn.Margin = new Thickness(0, 0, 8, 0);
        leftBtns.Children.Add(kbBtn);
        leftBtns.Children.Add(UiFactory.ActionButton("State & Backups Folder", () =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", PersistenceStore.DataDir) { UseShellExecute = true }); } catch { }
        }, fontSize: 11, padH: 10, padV: 6, fluentIcon: "\uE8B7"));
        footer.Children.Add(leftBtns);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);

        Content = root;
        _onStateChanged = () =>
        {
            if (IsVisible && !_isDraggingSlider && !_suppressEvents)
                RefreshView();
        };
        _ctrl.StateChanged += _onStateChanged;
        Closed += (_, _) => _ctrl.StateChanged -= _onStateChanged;
        RefreshView();
        _ = RefreshLogonLaunchAsync();
    }

    private LogonLaunch.Status? _logonStatus;

    private async Task RefreshLogonLaunchAsync()
    {
        var status = await Task.Run(LogonLaunch.Query);
        ApplyLogonStatus(status);
    }

    private async Task SetLogonLaunchAsync(bool enable)
    {
        var status = await Task.Run(() => LogonLaunch.SetEnabled(enable));
        ApplyLogonStatus(status);
    }

    /// <summary>Stores the real logon state, keeps the saved setting in line with it and reports failures.</summary>
    private void ApplyLogonStatus(LogonLaunch.Status status)
    {
        _logonStatus = status;
        if (_ctrl.State.Settings.LaunchAtLogin != status.Enabled)
            _ctrl.UpdateSettings(x => x.LaunchAtLogin = status.Enabled);
        if (!_isDraggingSlider && !_suppressEvents) RefreshView();
        if (status.Error != null)
        {
            PersistenceStore.Log("[settings] launch at logon: " + status.Error);
            if (IsVisible)
                System.Windows.MessageBox.Show(this, status.Error, "Launch at Logon", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public void RefreshView()
    {
        _suppressEvents = true;
        try
        {
            _bodyPanel.Children.Clear();
            var s = _ctrl.State.Settings;

            // CARD 1: PERMISSIONS & LIVE ENGINES
            var c1 = new StackPanel();
            bool hooksOk = _ctrl.EventEngine.IsRunning;
            bool elevated = IsElevated();
            var statusRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var elevPill = new Border
            {
                CornerRadius = new CornerRadius(99),
                Background = UiTheme.Brush(elevated ? "#45E6A6" : "#FFB84D", 0.16),
                Padding = new Thickness(8, 2, 8, 2),
                Child = new TextBlock
                {
                    Text = elevated ? "High Integrity (UIPI Ready)" : "Standard User",
                    FontSize = 10,
                    FontWeight = FontWeights.Bold,
                    Foreground = UiTheme.Brush(elevated ? "#45E6A6" : "#FFB84D")
                }
            };
            DockPanel.SetDock(elevPill, Dock.Right);
            statusRow.Children.Add(elevPill);

            var dotRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            dotRow.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = UiTheme.Brush(hooksOk ? "#45E6A6" : "#FFB84D"), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            dotRow.Children.Add(new TextBlock
            {
                Text = hooksOk ? "Low-Level Input Hooks & UI Automation: Live" : "Input Hooks: Paused / Unavailable",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = UiTheme.Brush("#F0FFFFFF"),
                VerticalAlignment = VerticalAlignment.Center
            });
            statusRow.Children.Add(dotRow);
            c1.Children.Add(statusRow);

            if (!elevated)
            {
                c1.Children.Add(new TextBlock
                {
                    Text = "Tip: install with windows\\install.ps1 -Elevated from an elevated PowerShell so shortcuts also work inside elevated/Admin windows. It installs KeySight under Program Files and starts it at logon via the \\KeySightWin-Tray task.",
                    FontSize = 10.8,
                    Foreground = UiTheme.Brush("#FFD699"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 6)
                });
            }

            string sourcesText = _ctrl.SyncedConfigSources.Count > 0
                ? string.Join(" · ", _ctrl.SyncedConfigSources)
                : "Curated Windows Catalog";
            c1.Children.Add(new TextBlock
            {
                Text = $"Synced Live Sources ({_ctrl.SyncedConfigSources.Count}): {sourcesText}",
                FontFamily = UiTheme.MonoFont,
                FontSize = 10.5,
                Foreground = UiTheme.Brush("#8EFFFFFF"),
                TextWrapping = TextWrapping.Wrap
            });
            _bodyPanel.Children.Add(Card("PERMISSIONS & LIVE ENGINES", "#45E6A6", c1));

            // CARD 2: INSTANT PEEK & GLOBAL TRIGGERS (ZERO CONFLICT)
            var c2 = new StackPanel();
            c2.Children.Add(Toggle("Hold Left Ctrl → Instant Context Peek (Tap Space to Pin)", s.HoldLeftCtrlPeekEnabled, v => _ctrl.UpdateSettings(x => x.HoldLeftCtrlPeekEnabled = v)));
            c2.Children.Add(SliderRow("Hold Left Ctrl Delay", s.HoldLeftCtrlDelay, 0.30, 1.20, 0.05, v => $"{v:0.00}s", v => _ctrl.UpdateSettings(x => x.HoldLeftCtrlDelay = Math.Round(v, 2)), enabled: s.HoldLeftCtrlPeekEnabled));
            c2.Children.Add(Toggle("Hold Left Alt → SpaceWin & Global Layers Peek (Right Alt untouched for Hex)", s.HoldLeftAltPeekEnabled, v => _ctrl.UpdateSettings(x => x.HoldLeftAltPeekEnabled = v)));
            c2.Children.Add(SliderRow("Hold Left Alt Delay", s.HoldLeftAltDelay, 0.30, 1.20, 0.05, v => $"{v:0.00}s", v => _ctrl.UpdateSettings(x => x.HoldLeftAltDelay = Math.Round(v, 2)), enabled: s.HoldLeftAltPeekEnabled));
            c2.Children.Add(Toggle("Include Global Layers in Hold-Ctrl Peek", s.ShowGlobalLayersInPeek, v => _ctrl.UpdateSettings(x => x.ShowGlobalLayersInPeek = v)));
            c2.Children.Add(Toggle("Only show Essential shortcuts in Peek mode", s.OnlyEssentialsInPeek, v => _ctrl.UpdateSettings(x => x.OnlyEssentialsInPeek = v)));

            c2.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = UiTheme.Brush("#0BFFFFFF"),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 4, 0, 0),
                Child = new TextBlock
                {
                    Text = "Global Chords: Ctrl+Alt+Win+/ HUD · +L Trainer · +X X-Ray · +H Practice Strip · +G Q12 HE",
                    FontFamily = UiTheme.MonoFont,
                    FontSize = 10.5,
                    Foreground = UiTheme.Brush("#8BB8FF"),
                    TextWrapping = TextWrapping.Wrap
                }
            });
            _bodyPanel.Children.Add(Card("INSTANT PEEK & GLOBAL TRIGGERS (ZERO CONFLICT)", "#8BB8FF", c2));

            // CARD 3: AMBIENT TRAINER & HABIT-BUILDING OVERLAYS
            var c3 = new StackPanel();
            c3.Children.Add(Toggle("Mouse-to-Shortcut Coach (amber tip when clicking shortcut buttons)", s.MouseToShortcutCoachEnabled, v => _ctrl.UpdateSettings(x => x.MouseToShortcutCoachEnabled = v)));
            c3.Children.Add(Toggle("Keystroke Echo Pill (show subtle badge when pressing shortcuts live)", s.KeystrokeEchoEnabled, v => _ctrl.UpdateSettings(x => x.KeystrokeEchoEnabled = v)));
            var echoKnownToggle = Toggle("Keystroke Echo: only show known catalog shortcuts (suppress unmapped chords)", s.KeystrokeEchoOnlyKnownShortcuts, v => _ctrl.UpdateSettings(x => x.KeystrokeEchoOnlyKnownShortcuts = v));
            echoKnownToggle.Margin = new Thickness(24, -2, 0, 8);
            echoKnownToggle.IsEnabled = s.KeystrokeEchoEnabled;
            echoKnownToggle.Opacity = s.KeystrokeEchoEnabled ? 1.0 : 0.45;
            c3.Children.Add(echoKnownToggle);
            c3.Children.Add(Toggle("Live Modifier-Hold Chord Ribbon (hold 2+ modifiers ≥ 280ms)", s.LiveModifierRibbonEnabled, v => _ctrl.UpdateSettings(x => x.LiveModifierRibbonEnabled = v)));
            c3.Children.Add(Toggle("Always-On Pinned Practice Strip visible (Ctrl+Alt+Win+H)", s.PinnedStripVisible, v => _ctrl.UpdateSettings(x => x.PinnedStripVisible = v)));
            c3.Children.Add(Toggle("Practice Strip Click-Through Mode (WS_EX_TRANSPARENT)", s.PinnedStripClickThrough, v => _ctrl.UpdateSettings(x => x.PinnedStripClickThrough = v)));

            // Auto-Master Stepper (2..20)
            var masterRow = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var stepper = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(stepper, Dock.Right);
            var valTxt = new TextBlock
            {
                Text = $"{s.AutoMasterAfterUses}×",
                FontFamily = UiTheme.MonoFont,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Foreground = UiTheme.Brush("#58F2C8"),
                Width = 34,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var minusBtn = UiFactory.ActionButton("−", () =>
            {
                int next = Math.Max(2, _ctrl.State.Settings.AutoMasterAfterUses - 1);
                _ctrl.UpdateSettings(x => x.AutoMasterAfterUses = next);
                valTxt.Text = $"{next}×";
            }, fontSize: 12, padH: 9, padV: 2, radius: 6);
            var plusBtn = UiFactory.ActionButton("+", () =>
            {
                int next = Math.Min(20, _ctrl.State.Settings.AutoMasterAfterUses + 1);
                _ctrl.UpdateSettings(x => x.AutoMasterAfterUses = next);
                valTxt.Text = $"{next}×";
            }, fontSize: 12, padH: 9, padV: 2, radius: 6);
            stepper.Children.Add(minusBtn);
            stepper.Children.Add(valTxt);
            stepper.Children.Add(plusBtn);
            masterRow.Children.Add(stepper);
            masterRow.Children.Add(new TextBlock
            {
                Text = "Auto-Master shortcut after live keyboard uses",
                FontSize = 12,
                Foreground = UiTheme.Brush("#E6FFFFFF"),
                VerticalAlignment = VerticalAlignment.Center
            });
            c3.Children.Add(masterRow);
            _bodyPanel.Children.Add(Card("AMBIENT TRAINER & HABIT-BUILDING OVERLAYS", "#FFB84D", c3));

            // CARD 4: APPEARANCE & STARTUP
            var c4 = new StackPanel();
            c4.Children.Add(Toggle("Hide Mastered shortcuts in HUD", s.HideMasteredInHud, v => _ctrl.UpdateSettings(x => x.HideMasteredInHud = v)));
            c4.Children.Add(SliderRow("HUD Glass Opacity", s.HudOpacity, 0.72, 0.99, 0.01, v => $"{(int)Math.Round(v * 100)}%", v => _ctrl.UpdateSettings(x => x.HudOpacity = v)));
            // Shows the real logon mechanism (scheduled task or Run entry) once it has been read; the saved
            // setting is only a fallback until then.
            c4.Children.Add(Toggle("Launch KeySight at Windows Logon", _logonStatus?.Enabled ?? s.LaunchAtLogin, v => _ = SetLogonLaunchAsync(v)));
            c4.Children.Add(new TextBlock
            {
                Text = _logonStatus?.Describe() ?? "Checking the current logon setup…",
                FontSize = 10.5,
                Foreground = UiTheme.Brush("#8EFFFFFF"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(24, -4, 0, 8)
            });
            _bodyPanel.Children.Add(Card("APPEARANCE & STARTUP", "#B57BFF", c4));
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private static Border Card(string title, string accentHex, UIElement content)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 10,
            FontWeight = FontWeights.ExtraBold,
            Foreground = UiTheme.Brush(accentHex),
            Margin = new Thickness(0, 0, 0, 9)
        });
        sp.Children.Add(content);
        return new Border
        {
            CornerRadius = new CornerRadius(14),
            Background = UiTheme.Brush("#0DFFFFFF"),
            BorderBrush = UiTheme.Brush("#20FFFFFF"),
            BorderThickness = new Thickness(0.9),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(0, 0, 0, 12),
            Child = sp
        };
    }

    private System.Windows.Controls.CheckBox Toggle(string text, bool init, Action<bool> onChanged)
    {
        var cb = new System.Windows.Controls.CheckBox
        {
            Content = text,
            IsChecked = init,
            Foreground = UiTheme.Brush("#E6FFFFFF"),
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 8)
        };
        cb.Checked += (_, _) => { if (!_suppressEvents) onChanged(true); };
        cb.Unchecked += (_, _) => { if (!_suppressEvents) onChanged(false); };
        return cb;
    }

    private DockPanel SliderRow(string label, double init, double min, double max, double tick, Func<double, string> format, Action<double> onChanged, bool enabled = true)
    {
        var row = new DockPanel
        {
            Margin = new Thickness(40, -2, 0, 10),
            IsEnabled = enabled,
            Opacity = enabled ? 1.0 : 0.42
        };
        var valTxt = new TextBlock
        {
            Text = format(init),
            FontFamily = UiTheme.MonoFont,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiTheme.Brush("#58F2C8"),
            Width = 44,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(valTxt, Dock.Right);
        row.Children.Add(valTxt);

        var lbl = new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            Foreground = UiTheme.Brush("#A8FFFFFF"),
            Width = 152,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(lbl, Dock.Left);
        row.Children.Add(lbl);

        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(init, min, max),
            TickFrequency = tick,
            IsSnapToTickEnabled = true,
            Margin = new Thickness(8, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        slider.PreviewMouseLeftButtonDown += (_, _) => _isDraggingSlider = true;
        slider.PreviewMouseLeftButtonUp += (_, _) => _isDraggingSlider = false;
        slider.LostMouseCapture += (_, _) => _isDraggingSlider = false;
        slider.ValueChanged += (_, e) =>
        {
            if (_suppressEvents) return;
            valTxt.Text = format(e.NewValue);
            onChanged(e.NewValue);
        };
        row.Children.Add(slider);
        return row;
    }

    private static bool IsElevated()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }
}
