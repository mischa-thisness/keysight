using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using KeySightWin.Models;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using FontFamily = System.Windows.Media.FontFamily;
using LinearGradientBrush = System.Windows.Media.LinearGradientBrush;
using Orientation = System.Windows.Controls.Orientation;
using Point = System.Windows.Point;
using WinForms = System.Windows.Forms;

namespace KeySightWin.UI;

/// <summary>
/// Cached &amp; frozen WPF brush factory (zero per-render SolidColorBrush allocations)
/// + tactile 3D keycap strip, source badge, mastery ring, Segoe Fluent icons, and dark tray menu renderer.
/// </summary>
public static class UiTheme
{
    public static readonly FontFamily SansFont = new("Segoe UI Variable Text, Segoe UI");
    public static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas");
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private static readonly ConcurrentDictionary<string, SolidColorBrush> BrushCache = new(StringComparer.OrdinalIgnoreCase);

    public static SolidColorBrush Brush(string hex, double opacity = 1.0)
    {
        string key = $"{hex}@{opacity:F2}";
        return BrushCache.GetOrAdd(key, _ =>
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            if (opacity < 0.999) c.A = (byte)Math.Clamp((int)(c.A * opacity), 0, 255);
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        });
    }

    public static readonly LinearGradientBrush KeycapNormalBg = CreateFrozenGrad("#33FFFFFF", "#17FFFFFF");
    public static readonly LinearGradientBrush KeycapHighlightBg = CreateFrozenGrad("#FF58F2C8", "#FF3BC8F6");
    public static readonly LinearGradientBrush GlassBorderGrad = CreateFrozenGrad("#3DFFFFFF", "#14FFFFFF");

    private static LinearGradientBrush CreateFrozenGrad(string topHex, string botHex)
    {
        var g = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString(topHex),
            (Color)ColorConverter.ConvertFromString(botHex),
            new Point(0.5, 0), new Point(0.5, 1));
        g.Freeze();
        return g;
    }

    public static readonly DropShadowEffect WindowShadow = CreateFrozenShadow(28, 0.62, 14);

    private static DropShadowEffect CreateFrozenShadow(double blur, double opacity, double depth)
    {
        var e = new DropShadowEffect { Color = Colors.Black, BlurRadius = blur, Opacity = opacity, ShadowDepth = depth, Direction = 270 };
        e.Freeze();
        return e;
    }
}

public static class AppIconCache
{
    private static readonly ConcurrentDictionary<string, ImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? GetIcon(int pid, string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return null;
        if (Cache.TryGetValue(processName, out var cached)) return cached;

        try
        {
            string? exePath = null;
            if (pid > 0)
            {
                try
                {
                    using var p = Process.GetProcessById(pid);
                    exePath = p.MainModule?.FileName;
                }
                catch { }
            }
            if (string.IsNullOrEmpty(exePath))
            {
                var procs = Process.GetProcessesByName(processName);
                foreach (var p in procs)
                {
                    try { exePath ??= p.MainModule?.FileName; } catch { }
                    finally { p.Dispose(); }
                }
            }
            if (string.IsNullOrEmpty(exePath)) return null;

            using var ico = Icon.ExtractAssociatedIcon(exePath);
            if (ico == null) return null;
            var src = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(32, 32));
            src.Freeze();
            Cache[processName] = src;
            return src;
        }
        catch { return null; }
    }
}

public enum KeycapSize { Compact, Regular, Large, Hero }

public static class UiFactory
{
    private static readonly ConcurrentDictionary<double, ControlTemplate> ButtonTemplateCache = new();

    public static void EnableHorizontalWheelScroll(ScrollViewer sv)
    {
        sv.PreviewMouseWheel += (_, e) =>
        {
            if (sv.ScrollableWidth <= 0) return;
            double next = Math.Clamp(sv.HorizontalOffset - e.Delta * 0.65, 0, sv.ScrollableWidth);
            sv.ScrollToHorizontalOffset(next);
            e.Handled = true;
        };
    }

    public static TextBlock FluentGlyph(string glyph, double size = 12, string hex = "#F0FFFFFF") => new()
    {
        Text = glyph,
        FontFamily = UiTheme.IconFont,
        FontSize = size,
        Foreground = UiTheme.Brush(hex),
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = System.Windows.HorizontalAlignment.Center
    };

    public static StackPanel BuildKeycapStrip(IReadOnlyList<string> tokens, KeycapSize size = KeycapSize.Regular, bool highlight = false)
    {
        var (fontSize, hPad, vPad, radius, spacing) = size switch
        {
            KeycapSize.Compact => (10.5, 5.5, 2.2, 5.0, 3.5),
            KeycapSize.Regular => (12.0, 7.0, 3.2, 6.0, 4.0),
            KeycapSize.Large => (15.5, 10.0, 5.5, 8.0, 5.5),
            KeycapSize.Hero => (22.0, 14.0, 8.5, 10.0, 7.0),
            _ => (12.0, 7.0, 3.2, 6.0, 4.0)
        };

        var sepIndices = KeyCodeMap.GetSeparatorIndices(tokens);
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < tokens.Count; i++)
        {
            string tok = tokens[i];
            if (sepIndices.Contains(i))
            {
                panel.Children.Add(new TextBlock
                {
                    Text = tok,
                    FontFamily = UiTheme.SansFont,
                    FontSize = Math.Max(9.5, fontSize - 1),
                    FontWeight = FontWeights.Medium,
                    Foreground = UiTheme.Brush("#73FFFFFF"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(2, 0, 2 + spacing * 0.5, 0)
                });
            }
            else
            {
                // Tactile 3D bottom keycap lip via crisp border bevel (zero GPU blur-shader overhead across hundreds of rows)
                var border = new Border
                {
                    CornerRadius = new CornerRadius(radius),
                    Background = highlight ? UiTheme.KeycapHighlightBg : UiTheme.KeycapNormalBg,
                    BorderBrush = highlight ? UiTheme.Brush("#99FFFFFF") : UiTheme.Brush("#42FFFFFF"),
                    BorderThickness = new Thickness(0.8, 0.8, 0.8, 1.8),
                    Padding = new Thickness(hPad, vPad, hPad, vPad),
                    Margin = new Thickness(0, 0, i < tokens.Count - 1 ? spacing : 0, 0),
                    Child = new TextBlock
                    {
                        Text = tok,
                        FontFamily = UiTheme.SansFont,
                        FontSize = fontSize,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = highlight ? UiTheme.Brush("#EB05070B") : UiTheme.Brush("#F5FFFFFF"),
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                panel.Children.Add(border);
            }
        }
        return panel;
    }

    public static Border BuildSourceBadge(ShortcutSource source)
    {
        string hex = source.AccentHex();
        return new Border
        {
            CornerRadius = new CornerRadius(99),
            Background = UiTheme.Brush(hex, 0.16),
            BorderBrush = UiTheme.Brush(hex, 0.38),
            BorderThickness = new Thickness(0.7),
            Padding = new Thickness(6, 1.5, 6, 1.5),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = source.BadgeLabel(),
                FontFamily = UiTheme.SansFont,
                FontSize = 9.5,
                FontWeight = FontWeights.Bold,
                Foreground = UiTheme.Brush(hex)
            }
        };
    }

    public static FrameworkElement BuildMasteryDot(bool isMastered, double score, int uses)
    {
        var grid = new Grid
        {
            Width = 15,
            Height = 15,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 0, 0),
            ToolTip = isMastered ? $"Mastered ({uses}× live uses)" : $"Learning — {(int)(score * 100)}% ({uses}× live uses)"
        };
        grid.Children.Add(new Ellipse { Width = 14, Height = 14, Stroke = UiTheme.Brush("#24FFFFFF"), StrokeThickness = 2 });

        if (isMastered || score > 0.001)
        {
            // StrokeDashArray is in StrokeThickness units: centerline diameter = 14 - 2 = 12 => circ / 2 = 6 * PI ≈ 18.85
            const double circUnits = Math.PI * 6.0;
            double dashLen = isMastered ? circUnits : Math.Clamp(score, 0.08, 1.0) * circUnits;
            string colorHex = isMastered ? "#45E6A6" : "#6BA8FF";
            var ring = new Ellipse
            {
                Width = 14,
                Height = 14,
                Stroke = UiTheme.Brush(colorHex),
                StrokeThickness = 2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                RenderTransform = new RotateTransform(-90, 7, 7)
            };
            if (!isMastered)
                ring.StrokeDashArray = new DoubleCollection { dashLen, circUnits + 2.0 };
            grid.Children.Add(ring);
        }

        if (isMastered)
        {
            grid.Children.Add(new TextBlock
            {
                Text = "✓",
                FontSize = 8.5,
                FontWeight = FontWeights.Black,
                Foreground = UiTheme.Brush("#45E6A6"),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        return grid;
    }

    public static System.Windows.Controls.Button PillButton(
        string text, Action onClick, bool active = false, string activeHex = "#58F2C8",
        double fontSize = 11.5, double padH = 10, double padV = 5, string? tooltip = null, string? fluentIcon = null)
    {
        object content;
        if (!string.IsNullOrEmpty(fluentIcon))
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock
            {
                Text = fluentIcon,
                FontFamily = UiTheme.IconFont,
                FontSize = fontSize - 0.5,
                Foreground = active ? UiTheme.Brush("#EB05070B") : UiTheme.Brush("#B4FFFFFF"),
                Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            content = sp;
        }
        else content = text;

        var btn = new System.Windows.Controls.Button
        {
            Content = content,
            FontFamily = UiTheme.SansFont,
            FontSize = fontSize,
            FontWeight = active ? FontWeights.Bold : FontWeights.Medium,
            Foreground = active ? UiTheme.Brush("#EB05070B") : UiTheme.Brush("#D4FFFFFF"),
            Background = active ? UiTheme.Brush(activeHex) : UiTheme.Brush("#14FFFFFF"),
            BorderBrush = active ? UiTheme.Brush(activeHex) : UiTheme.Brush("#24FFFFFF"),
            BorderThickness = new Thickness(0.8),
            Padding = new Thickness(padH, padV, padH, padV),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = tooltip,
            Template = BuildRoundedButtonTemplate(99)
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    public static System.Windows.Controls.Button ActionButton(
        string text, Action onClick, string bgHex = "#1AFFFFFF", string fgHex = "#F0FFFFFF",
        double fontSize = 11.5, double padH = 10, double padV = 5, string? tooltip = null, double radius = 8, string? fluentIcon = null)
    {
        object content;
        if (!string.IsNullOrEmpty(fluentIcon))
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock
            {
                Text = fluentIcon,
                FontFamily = UiTheme.IconFont,
                FontSize = fontSize,
                Foreground = UiTheme.Brush(fgHex),
                Margin = string.IsNullOrEmpty(text) ? new Thickness(0) : new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            if (!string.IsNullOrEmpty(text))
                sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            content = sp;
        }
        else content = text;

        var btn = new System.Windows.Controls.Button
        {
            Content = content,
            FontFamily = UiTheme.SansFont,
            FontSize = fontSize,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiTheme.Brush(fgHex),
            Background = UiTheme.Brush(bgHex),
            BorderBrush = UiTheme.Brush("#28FFFFFF"),
            BorderThickness = new Thickness(0.8),
            Padding = new Thickness(padH, padV, padH, padV),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = tooltip,
            Template = BuildRoundedButtonTemplate(radius)
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    public static ControlTemplate BuildRoundedButtonTemplate(double radius)
    {
        return ButtonTemplateCache.GetOrAdd(radius, static r =>
        {
            var tpl = new ControlTemplate(typeof(System.Windows.Controls.Button));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(r));
            bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.86, "bd"));
            tpl.Triggers.Add(hover);

            var pressed = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(UIElement.OpacityProperty, 0.68, "bd"));
            tpl.Triggers.Add(pressed);

            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.42, "bd"));
            tpl.Triggers.Add(disabled);

            tpl.Seal();
            return tpl;
        });
    }
}

/// <summary>
/// Sleek Dark Windows 11 / macOS-parity ContextMenuStrip renderer (eliminates bright white WinForms chrome).
/// </summary>
public sealed class DarkFluentMenuRenderer : WinForms.ToolStripProfessionalRenderer
{
    public DarkFluentMenuRenderer() : base(new DarkColorTable()) { RoundedEdges = false; }

    protected override void OnRenderToolStripBackground(WinForms.ToolStripRenderEventArgs e)
    {
        using var b = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(255, 22, 26, 36));
        e.Graphics.FillRectangle(b, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(WinForms.ToolStripRenderEventArgs e)
    {
        using var p = new System.Drawing.Pen(System.Drawing.Color.FromArgb(255, 52, 60, 78));
        var r = new System.Drawing.Rectangle(0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
        e.Graphics.DrawRectangle(p, r);
    }

    protected override void OnRenderMenuItemBackground(WinForms.ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(4, 1, e.Item.Width - 8, e.Item.Height - 2);
        using var path = new GraphicsPath();
        float d = 10f;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        using var b = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(255, 42, 52, 72));
        e.Graphics.FillPath(b, path);
    }

    protected override void OnRenderItemText(WinForms.ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = !e.Item.Enabled
            ? System.Drawing.Color.FromArgb(255, 134, 148, 174)
            : e.Item.Selected
                ? System.Drawing.Color.FromArgb(255, 255, 255, 255)
                : System.Drawing.Color.FromArgb(255, 236, 240, 248);
        base.OnRenderItemText(e);
    }

    protected override void OnRenderItemCheck(WinForms.ToolStripItemImageRenderEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var r = e.ImageRectangle;
        float s = Math.Max(12f, Math.Min(r.Width, r.Height));
        float ox = r.X + (r.Width - s) * 0.5f;
        float oy = r.Y + (r.Height - s) * 0.5f;
        using var p = new System.Drawing.Pen(System.Drawing.Color.FromArgb(255, 88, 242, 200), Math.Max(1.8f, s * 0.13f))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        e.Graphics.DrawLines(p, new[]
        {
            new PointF(ox + s * 0.18f, oy + s * 0.52f),
            new PointF(ox + s * 0.40f, oy + s * 0.74f),
            new PointF(ox + s * 0.84f, oy + s * 0.26f)
        });
    }

    protected override void OnRenderSeparator(WinForms.ToolStripSeparatorRenderEventArgs e)
    {
        using var p = new System.Drawing.Pen(System.Drawing.Color.FromArgb(255, 44, 52, 68));
        int y = e.Item.Height / 2;
        e.Graphics.DrawLine(p, 10, y, e.Item.Width - 10, y);
    }

    private sealed class DarkColorTable : WinForms.ProfessionalColorTable
    {
        public override System.Drawing.Color ImageMarginGradientBegin => System.Drawing.Color.FromArgb(255, 22, 26, 36);
        public override System.Drawing.Color ImageMarginGradientMiddle => System.Drawing.Color.FromArgb(255, 22, 26, 36);
        public override System.Drawing.Color ImageMarginGradientEnd => System.Drawing.Color.FromArgb(255, 22, 26, 36);
        public override System.Drawing.Color ToolStripDropDownBackground => System.Drawing.Color.FromArgb(255, 22, 26, 36);
    }
}

public static class Win32WindowHelper
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_CAPTION_COLOR = 35;

    public static void ApplyDarkTitleBar(Window win, uint captionColorBgr = 0x0019110E)
    {
        void Apply()
        {
            var hwnd = new WindowInteropHelper(win).Handle;
            if (hwnd == IntPtr.Zero) return;
            int dark = 1;
            int round = 2; // DWMWCP_ROUND
            uint border = 0x002B221D;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
            DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref captionColorBgr, sizeof(uint));
            DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref border, sizeof(uint));
        }

        if (new WindowInteropHelper(win).Handle != IntPtr.Zero) Apply();
        else win.SourceInitialized += (_, _) => Apply();
    }

    public static void ApplyAmbientStyles(Window win, bool clickThrough, bool noActivate = true)
    {
        var hwnd = new WindowInteropHelper(win).Handle;
        if (hwnd == IntPtr.Zero) return;
        int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
        ex |= WS_EX_TOOLWINDOW;
        if (noActivate) ex |= WS_EX_NOACTIVATE;
        else ex &= ~WS_EX_NOACTIVATE;
        if (clickThrough) ex |= WS_EX_TRANSPARENT;
        else ex &= ~WS_EX_TRANSPARENT;
        SetWindowLong(hwnd, GWL_EXSTYLE, ex);
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    public static bool TryGetWindowPhysicalRect(Window win, out int left, out int top, out int right, out int bottom)
    {
        var hwnd = new WindowInteropHelper(win).Handle;
        if (hwnd != IntPtr.Zero && GetWindowRect(hwnd, out RECT r))
        {
            left = r.Left; top = r.Top; right = r.Right; bottom = r.Bottom;
            return true;
        }
        left = top = right = bottom = 0;
        return false;
    }

    private static (double ScaleX, double ScaleY) GetMonitorDipScale(IntPtr hMon, Window refWin)
    {
        try
        {
            if (hMon != IntPtr.Zero && GetDpiForMonitor(hMon, 0, out uint dpiX, out uint dpiY) == 0 && dpiX >= 72 && dpiY >= 72)
                return (96.0 / dpiX, 96.0 / dpiY);
        }
        catch { }
        var src = PresentationSource.FromVisual(refWin);
        if (src?.CompositionTarget != null)
            return (src.CompositionTarget.TransformFromDevice.M11, src.CompositionTarget.TransformFromDevice.M22);
        return (1.0, 1.0);
    }

    public static Rect GetActiveMonitorWorkAreaDip(Window refWin)
    {
        GetCursorPos(out POINT pt);
        IntPtr hMon = MonitorFromPoint(pt, 2);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (GetMonitorInfo(hMon, ref mi))
        {
            var (scaleX, scaleY) = GetMonitorDipScale(hMon, refWin);
            return new Rect(mi.rcWork.Left * scaleX, mi.rcWork.Top * scaleY,
                (mi.rcWork.Right - mi.rcWork.Left) * scaleX, (mi.rcWork.Bottom - mi.rcWork.Top) * scaleY);
        }
        return SystemParameters.WorkArea;
    }

    public static Rect GetActiveMonitorFullBoundsDip(Window refWin)
    {
        GetCursorPos(out POINT pt);
        IntPtr hMon = MonitorFromPoint(pt, 2);
        return GetMonitorFullBoundsDip(hMon, refWin);
    }

    public static Rect GetMonitorFullBoundsDipForHwnd(IntPtr targetHwnd, Window refWin)
    {
        IntPtr hMon = targetHwnd != IntPtr.Zero ? MonitorFromWindow(targetHwnd, 2) : IntPtr.Zero;
        if (hMon == IntPtr.Zero)
        {
            GetCursorPos(out POINT pt);
            hMon = MonitorFromPoint(pt, 2);
        }
        return GetMonitorFullBoundsDip(hMon, refWin);
    }

    public static (Rect BoundsDip, double ScaleX, double ScaleY) GetMonitorFullBoundsAndScaleForHwnd(IntPtr targetHwnd, Window refWin)
    {
        IntPtr hMon = targetHwnd != IntPtr.Zero ? MonitorFromWindow(targetHwnd, 2) : IntPtr.Zero;
        if (hMon == IntPtr.Zero)
        {
            GetCursorPos(out POINT pt);
            hMon = MonitorFromPoint(pt, 2);
        }
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (GetMonitorInfo(hMon, ref mi))
        {
            var (scaleX, scaleY) = GetMonitorDipScale(hMon, refWin);
            var rect = new Rect(mi.rcMonitor.Left * scaleX, mi.rcMonitor.Top * scaleY,
                (mi.rcMonitor.Right - mi.rcMonitor.Left) * scaleX, (mi.rcMonitor.Bottom - mi.rcMonitor.Top) * scaleY);
            return (rect, scaleX, scaleY);
        }
        return (new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight), 1.0, 1.0);
    }

    private static Rect GetMonitorFullBoundsDip(IntPtr hMon, Window refWin)
    {
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (GetMonitorInfo(hMon, ref mi))
        {
            var (scaleX, scaleY) = GetMonitorDipScale(hMon, refWin);
            return new Rect(mi.rcMonitor.Left * scaleX, mi.rcMonitor.Top * scaleY,
                (mi.rcMonitor.Right - mi.rcMonitor.Left) * scaleX, (mi.rcMonitor.Bottom - mi.rcMonitor.Top) * scaleY);
        }
        return new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref uint attrValue, int attrSize);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
}
