using KeySightWin.Engine;
using KeySightWin.Models;

namespace KeySightWin.UI;

/// <summary>
/// Manages all KeySightWin overlay &amp; studio window lifecycles cleanly on the WPF Dispatcher thread.
/// </summary>
public sealed class OverlayWindowManager : IDisposable
{
    private readonly KeySightController _ctrl;
    private readonly ContextHudWindow _hud;
    private CoachToastWindow? _toast;
    private ModifierRibbonWindow? _ribbon;
    private PinnedStripWindow? _strip;
    private XRayOverlayWindow? _xray;
    private TrainerStudioWindow? _trainer;
    private KeychronStudioWindow? _keychron;
    private SettingsWindow? _settings;
    private bool _isModalDialogOpen;
    private bool _disposed;

    private readonly Action<bool> _onShowHud;
    private readonly Action _onHideHud;
    private readonly Action _onShowTrainer;
    private readonly Action _onHideTrainer;
    private readonly Action _onShowXRay;
    private readonly Action _onHideXRay;
    private readonly Action<bool> _onStripVis;
    private readonly Action<bool> _onStripClickThrough;
    private readonly Action<ShortcutItem?> _onShowKeychron;
    private readonly Action _onShowSettings;
    private readonly Action<ShortcutItem?> _onShowEditor;
    private readonly Action<CoachToast?> _onToast;
    private readonly Action<KeyModifiers> _onRibbon;
    private readonly Action<double> _onHudOpacity;

    public OverlayWindowManager(KeySightController controller)
    {
        _ctrl = controller;
        _hud = new ContextHudWindow(_ctrl, () => _isModalDialogOpen || (_settings?.IsVisible == true));
        _ctrl.EventEngine.ShouldIgnoreMouseDownAtPoint = _hud.ContainsPhysicalPoint;

        _onShowHud = activate => _hud.ShowOverlay(activate);
        _onHideHud = () => _hud.HideOverlayAnimated();
        _onShowTrainer = () =>
        {
            _trainer ??= new TrainerStudioWindow(_ctrl);
            _trainer.OpenTrainerWindow();
        };
        _onHideTrainer = () => _trainer?.Hide();
        _onShowXRay = () =>
        {
            _xray ??= new XRayOverlayWindow(_ctrl);
            _xray.ShowXRay();
        };
        _onHideXRay = () => _xray?.Hide();
        _onStripVis = visible =>
        {
            if (visible)
            {
                _strip ??= new PinnedStripWindow(_ctrl);
                _strip.ShowAndRefresh();
            }
            else
            {
                _strip?.Hide();
            }
        };
        _onStripClickThrough = ct => _strip?.SetClickThrough(ct);
        _onShowKeychron = preselect =>
        {
            _keychron ??= new KeychronStudioWindow(_ctrl);
            _keychron.OpenStudio(preselect);
        };
        _onShowSettings = () =>
        {
            _settings ??= new SettingsWindow(_ctrl);
            _settings.RefreshView();
            _settings.Show();
            _settings.Activate();
        };
        _onShowEditor = existing =>
        {
            _isModalDialogOpen = true;
            try
            {
                var dlg = new ShortcutEditorWindow(_ctrl, existing);
                dlg.ShowDialog();
            }
            finally
            {
                _isModalDialogOpen = false;
            }
        };
        _onToast = toast =>
        {
            if (toast == null) { _toast?.Hide(); return; }
            _toast ??= new CoachToastWindow();
            _toast.ShowToast(toast);
        };
        _onRibbon = mods =>
        {
            if (mods == KeyModifiers.None) { _ribbon?.Hide(); return; }
            _ribbon ??= new ModifierRibbonWindow(_ctrl);
            _ribbon.UpdateModifiers(mods);
        };
        _onHudOpacity = opacity => _hud.UpdateOpacity(opacity);

        _ctrl.ShowHudRequested += _onShowHud;
        _ctrl.HideHudRequested += _onHideHud;
        _ctrl.ShowTrainerRequested += _onShowTrainer;
        _ctrl.HideTrainerRequested += _onHideTrainer;
        _ctrl.ShowXRayRequested += _onShowXRay;
        _ctrl.HideXRayRequested += _onHideXRay;
        _ctrl.PinnedStripVisibilityChanged += _onStripVis;
        _ctrl.PinnedStripClickThroughChanged += _onStripClickThrough;
        _ctrl.ShowKeychronStudioRequested += _onShowKeychron;
        _ctrl.ShowSettingsRequested += _onShowSettings;
        _ctrl.ShowEditorRequested += _onShowEditor;
        _ctrl.ToastChanged += _onToast;
        _ctrl.RibbonChanged += _onRibbon;
        _ctrl.HudOpacityChanged += _onHudOpacity;

        if (_ctrl.IsPinnedStripVisible)
        {
            _strip ??= new PinnedStripWindow(_ctrl);
            _strip.ShowAndRefresh();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _ctrl.EventEngine.ShouldIgnoreMouseDownAtPoint = null;
        _ctrl.ShowHudRequested -= _onShowHud;
        _ctrl.HideHudRequested -= _onHideHud;
        _ctrl.ShowTrainerRequested -= _onShowTrainer;
        _ctrl.HideTrainerRequested -= _onHideTrainer;
        _ctrl.ShowXRayRequested -= _onShowXRay;
        _ctrl.HideXRayRequested -= _onHideXRay;
        _ctrl.PinnedStripVisibilityChanged -= _onStripVis;
        _ctrl.PinnedStripClickThroughChanged -= _onStripClickThrough;
        _ctrl.ShowKeychronStudioRequested -= _onShowKeychron;
        _ctrl.ShowSettingsRequested -= _onShowSettings;
        _ctrl.ShowEditorRequested -= _onShowEditor;
        _ctrl.ToastChanged -= _onToast;
        _ctrl.RibbonChanged -= _onRibbon;
        _ctrl.HudOpacityChanged -= _onHudOpacity;

        try { _hud.AllowClose = true; _hud.Close(); } catch { }
        try { _toast?.Close(); } catch { }
        try { _ribbon?.Close(); } catch { }
        try { _strip?.Close(); } catch { }
        try { _xray?.Close(); } catch { }
        try { if (_trainer != null) { _trainer.AllowClose = true; _trainer.Close(); } } catch { }
        try { if (_keychron != null) { _keychron.AllowClose = true; _keychron.Close(); } } catch { }
        try { if (_settings != null) { _settings.AllowClose = true; _settings.Close(); } } catch { }
    }
}
