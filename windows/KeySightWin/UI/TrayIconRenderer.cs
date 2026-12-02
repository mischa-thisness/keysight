using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using KeySightWin.Engine;
using Microsoft.Win32;

namespace KeySightWin.UI;

/// <summary>
/// Renders pixel-faithful icons matching macOS KeySight.app 1:1:
///  1. System Tray Icon: Exact silhouette of Apple SF Symbol `command.square.fill`
///     (monochrome template white #FFFFFF on dark Windows 11 taskbar / charcoal #1C1C1E on light taskbar)
///     with razor-sharp transparent ⌘ Command cloverleaf knockout at 16px, 24px, and 32px.
///  2. Application Icon (.ico &amp; WPF window icon): Exact match to macOS KeySight build.sh AppIcon.icns
///     (obsidian gradient squircle + mint rim + inner tactile dark keycap + glowing mint ⌘ cloverleaf).
/// </summary>
public static class TrayIconRenderer
{
    private static BitmapImage? _cachedAppBadge;

    public static bool IsLightTaskbar()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("SystemUsesLightTheme") is int v)
                return v == 1;
        }
        catch { }
        return false;
    }

    /// <summary>
    /// Exact silhouette of macOS SF Symbol `command.square.fill` rendered on 0..32 logical canvas.
    /// Crisp pure white on dark taskbar, charcoal on light taskbar, with true alpha knockout for ⌘.
    /// </summary>
    public static Bitmap RenderTrayBitmap(int size, bool? lightTaskbarOverride = null)
    {
        bool lightBar = lightTaskbarOverride ?? IsLightTaskbar();
        Color fg = lightBar
            ? Color.FromArgb(255, 28, 28, 30)     // macOS light-bar template charcoal
            : Color.FromArgb(255, 255, 255, 255); // macOS dark-bar template crisp white

        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;

        float s = size / 32f;
        g.ScaleTransform(s, s);

        // 1. Solid rounded square filling ~86% of canvas (exact SF Symbol `*.square.fill` proportions)
        using (var sq = RoundedRect(new RectangleF(2.0f, 2.0f, 28.0f, 28.0f), 6.2f))
        using (var fill = new SolidBrush(fg))
        {
            g.FillPath(fill, sq);
        }

        // 2. Render ⌘ cloverleaf onto a separate high-quality AA alpha mask and punch out via exact Porter-Duff DestinationOut
        using var mask = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var mg = Graphics.FromImage(mask))
        {
            mg.Clear(Color.Transparent);
            mg.SmoothingMode = SmoothingMode.AntiAlias;
            mg.PixelOffsetMode = PixelOffsetMode.HighQuality;
            mg.CompositingQuality = CompositingQuality.HighQuality;
            mg.ScaleTransform(s, s);
            float sw = size <= 18 ? 1.85f : (size <= 26 ? 1.75f : 1.70f);
            DrawCommandCloverleaf(mg, Color.White, cx: 16f, cy: 16f, halfSpan: 8.9f, strokeWidth: sw);
        }
        ApplyDestinationOutKnockout(bmp, mask);

        return bmp;
    }

    private static void ApplyDestinationOutKnockout(Bitmap dst, Bitmap mask)
    {
        int w = dst.Width, h = dst.Height;
        var rect = new Rectangle(0, 0, w, h);
        var dData = dst.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        var mData = mask.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int bytes = Math.Abs(dData.Stride) * h;
            var dBuf = new byte[bytes];
            var mBuf = new byte[bytes];
            Marshal.Copy(dData.Scan0, dBuf, 0, bytes);
            Marshal.Copy(mData.Scan0, mBuf, 0, bytes);

            for (int y = 0; y < h; y++)
            {
                int row = y * Math.Abs(dData.Stride);
                for (int x = 0; x < w; x++)
                {
                    int i = row + x * 4;
                    byte ma = mBuf[i + 3];
                    if (ma == 0) continue;
                    byte da = dBuf[i + 3];
                    byte outA = (byte)((da * (255 - ma) + 127) / 255);
                    dBuf[i + 3] = outA;
                    if (outA == 0) { dBuf[i] = 0; dBuf[i + 1] = 0; dBuf[i + 2] = 0; }
                }
            }
            Marshal.Copy(dBuf, 0, dData.Scan0, bytes);
        }
        finally
        {
            dst.UnlockBits(dData);
            mask.UnlockBits(mData);
        }
    }

    /// <summary>
    /// Exact replica of macOS KeySight.app AppIcon.icns from ~/Projects/keysight/macos/KeySight/build.sh:
    /// Obsidian squircle + mint rim + inner tactile keycap + glowing mint ⌘ cloverleaf.
    /// </summary>
    public static Bitmap RenderAppIconBitmap(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;

        float s = size / 128f;
        g.ScaleTransform(s, s);

        // Outer obsidian squircle (8% inset, 22% radius)
        var card = new RectangleF(10.24f, 10.24f, 107.52f, 107.52f);
        using (var path = RoundedRect(card, 28.16f))
        {
            using var grad = new LinearGradientBrush(
                new PointF(64f, card.Top),
                new PointF(64f, card.Bottom),
                Color.FromArgb(255, 23, 28, 46),  // (0.09, 0.11, 0.18)
                Color.FromArgb(255, 10, 13, 23)); // (0.04, 0.05, 0.09)
            g.FillPath(grad, path);

            using var rimPen = new Pen(Color.FromArgb(170, 89, 242, 199), Math.Max(2.8f, 3.2f));
            g.DrawPath(rimPen, path);
        }

        // Inner tactile dark keycap (+14% inset, 12% radius)
        var inner = new RectangleF(28.16f, 28.16f, 71.68f, 71.68f);
        using (var innerPath = RoundedRect(inner, 15.36f))
        {
            using var innerGrad = new LinearGradientBrush(
                new PointF(64f, inner.Top),
                new PointF(64f, inner.Bottom),
                Color.FromArgb(242, 51, 64, 92),  // (0.20, 0.25, 0.36)
                Color.FromArgb(242, 28, 36, 56)); // (0.11, 0.14, 0.22)
            g.FillPath(innerGrad, innerPath);

            using var innerBorder = new Pen(Color.FromArgb(72, 255, 255, 255), 2.0f);
            g.DrawPath(innerBorder, innerPath);
        }

        // Glowing mint ⌘ cloverleaf
        DrawCommandCloverleaf(g, Color.FromArgb(255, 89, 242, 199), cx: 64f, cy: 64f, halfSpan: 21.0f, strokeWidth: 5.0f);
        return bmp;
    }

    /// <summary>
    /// Precision geometric Apple Command (⌘) looped-square symbol matching SF Symbol proportions:
    /// 4 symmetrical outer rounded loops + 4 straight bars forming the inner square.
    /// </summary>
    private static void DrawCommandCloverleaf(Graphics g, Color color, float cx, float cy, float halfSpan, float strokeWidth)
    {
        float inner = halfSpan * 0.35f;      // half-side of central square (exact SF Symbol proportion)
        float r = (halfSpan - inner) * 0.5f; // radius of each corner loop
        float d = r * 2f;

        using var pen = new Pen(color, strokeWidth)
        {
            StartCap = LineCap.Flat,
            EndCap = LineCap.Flat,
            LineJoin = LineJoin.Round
        };

        // 4 straight bars forming the inner square and tangent to each corner loop
        g.DrawLine(pen, cx - inner, cy - inner - r, cx - inner, cy + inner + r); // left vertical bar
        g.DrawLine(pen, cx + inner, cy - inner - r, cx + inner, cy + inner + r); // right vertical bar
        g.DrawLine(pen, cx - inner - r, cy - inner, cx + inner + r, cy - inner); // top horizontal bar
        g.DrawLine(pen, cx - inner - r, cy + inner, cx + inner + r, cy + inner); // bottom horizontal bar

        // 4 outer corner loops (270-degree arcs smoothly tangent to the straight bars)
        g.DrawArc(pen, cx - inner - d, cy - inner - d, d, d, 90f, 270f);  // Top-Left
        g.DrawArc(pen, cx + inner, cy - inner - d, d, d, 180f, 270f);     // Top-Right
        g.DrawArc(pen, cx + inner, cy + inner, d, d, 270f, 270f);         // Bottom-Right
        g.DrawArc(pen, cx - inner - d, cy + inner, d, d, 0f, 270f);       // Bottom-Left
    }

    public static int GetNativeTrayIconSize()
    {
        try
        {
            int sz = GetSystemMetrics(49); // SM_CXSMICON (16 @100%, 24 @150%, 32 @200%)
            if (sz >= 16 && sz <= 64) return sz;
        }
        catch { }
        return 32;
    }

    public static IntPtr CreateTrayHicon(int size = 0)
    {
        int actual = size > 0 ? size : GetNativeTrayIconSize();
        using var bmp = RenderTrayBitmap(actual);
        return bmp.GetHicon();
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    public static BitmapImage GetWpfAppIcon()
    {
        if (_cachedAppBadge != null) return _cachedAppBadge;
        using var bmp = RenderAppIconBitmap(64);
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        ms.Position = 0;
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.StreamSource = ms;
        bi.EndInit();
        bi.Freeze();
        _cachedAppBadge = bi;
        return bi;
    }

    public static void SaveAppIconFile(string path)
    {
        int[] sizes = { 16, 24, 32, 48, 64, 256 };
        var bitmaps = new List<Bitmap>(sizes.Length);
        try
        {
            foreach (var sz in sizes) bitmaps.Add(RenderAppIconBitmap(sz));
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            SafeFile.WriteAllBytes(path, BuildMultiSizeIco(bitmaps));
        }
        finally
        {
            foreach (var b in bitmaps) b.Dispose();
        }
    }

    /// <summary>
    /// Exports a visual QA contact sheet (dark taskbar 32px/16px + light taskbar 32px/16px + AppIcon 64px)
    /// to verify razor-sharp parity against macOS KeySight.app.
    /// </summary>
    public static void SavePreviewContactSheet(string outPath)
    {
        var dir = Path.GetDirectoryName(outPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        using var sheet = new Bitmap(520, 140, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(sheet);
        g.Clear(Color.FromArgb(255, 24, 27, 34));

        // Dark taskbar swatch (32px, 24px, 16px)
        using (var bDark = new SolidBrush(Color.FromArgb(255, 31, 31, 31))) g.FillRectangle(bDark, 10, 10, 195, 120);
        // Light taskbar swatch (32px, 24px, 16px)
        using (var bLight = new SolidBrush(Color.FromArgb(255, 238, 240, 245))) g.FillRectangle(bLight, 215, 10, 195, 120);
        // App badge swatch (64px)
        using (var bApp = new SolidBrush(Color.FromArgb(255, 16, 20, 30))) g.FillRectangle(bApp, 420, 10, 90, 120);

        using var td32 = RenderTrayBitmap(32, lightTaskbarOverride: false);
        using var td24 = RenderTrayBitmap(24, lightTaskbarOverride: false);
        using var td16 = RenderTrayBitmap(16, lightTaskbarOverride: false);
        using var tl32 = RenderTrayBitmap(32, lightTaskbarOverride: true);
        using var tl24 = RenderTrayBitmap(24, lightTaskbarOverride: true);
        using var tl16 = RenderTrayBitmap(16, lightTaskbarOverride: true);
        using var app64 = RenderAppIconBitmap(64);

        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(td32, new Rectangle(22, 38, 64, 64));
        g.DrawImage(td24, new Rectangle(96, 46, 48, 48));
        g.DrawImage(td16, new Rectangle(154, 54, 32, 32));
        g.DrawImage(tl32, new Rectangle(227, 38, 64, 64));
        g.DrawImage(tl24, new Rectangle(301, 46, 48, 48));
        g.DrawImage(tl16, new Rectangle(359, 54, 32, 32));
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(app64, new Rectangle(433, 38, 64, 64));

        sheet.Save(outPath, ImageFormat.Png);
    }

    private static byte[] BuildMultiSizeIco(IReadOnlyList<Bitmap> bitmaps)
    {
        var payloads = new List<byte[]>(bitmaps.Count);
        foreach (var bmp in bitmaps)
        {
            if (bmp.Width >= 256 || bmp.Height >= 256)
            {
                using var png = new MemoryStream();
                bmp.Save(png, ImageFormat.Png);
                payloads.Add(png.ToArray());
            }
            else payloads.Add(EncodeDibIconImage(bmp));
        }

        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            bw.Write((ushort)0); bw.Write((ushort)1); bw.Write((ushort)bitmaps.Count);
            uint offset = (uint)(6 + 16 * bitmaps.Count);
            for (int i = 0; i < bitmaps.Count; i++)
            {
                var b = bitmaps[i]; var p = payloads[i];
                bw.Write((byte)(b.Width >= 256 ? 0 : b.Width));
                bw.Write((byte)(b.Height >= 256 ? 0 : b.Height));
                bw.Write((byte)0); bw.Write((byte)0);
                bw.Write((ushort)1); bw.Write((ushort)32);
                bw.Write((uint)p.Length); bw.Write(offset);
                offset += (uint)p.Length;
            }
            foreach (var p in payloads) bw.Write(p);
        }
        return ms.ToArray();
    }

    private static byte[] EncodeDibIconImage(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        int xorBytes = w * h * 4;
        int andStride = ((w + 31) / 32) * 4;
        int andBytes = andStride * h;
        var data = new byte[40 + xorBytes + andBytes];
        using (var ms = new MemoryStream(data))
        using (var bw = new BinaryWriter(ms))
        {
            bw.Write(40); bw.Write(w); bw.Write(h * 2);
            bw.Write((ushort)1); bw.Write((ushort)32); bw.Write(0);
            bw.Write(xorBytes + andBytes);
            bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
        }
        var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var raw = new byte[Math.Abs(bd.Stride) * h];
            Marshal.Copy(bd.Scan0, raw, 0, raw.Length);
            int xorBase = 40, andBase = 40 + xorBytes;
            for (int y = 0; y < h; y++)
            {
                int srcRow = (h - 1 - y) * bd.Stride;
                int dstXor = xorBase + y * w * 4;
                int dstAnd = andBase + y * andStride;
                for (int x = 0; x < w; x++)
                {
                    int si = srcRow + x * 4, di = dstXor + x * 4;
                    data[di] = raw[si]; data[di + 1] = raw[si + 1]; data[di + 2] = raw[si + 2]; data[di + 3] = raw[si + 3];
                    if (raw[si + 3] == 0) data[dstAnd + (x >> 3)] |= (byte)(0x80 >> (x & 7));
                }
            }
        }
        finally { bmp.UnlockBits(bd); }
        return data;
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = radius * 2f;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
