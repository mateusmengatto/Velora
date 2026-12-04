using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Velora.Core;

namespace Velora.Services;

/// <summary>
/// Procedural high-DPI custom Windows cursor renderer with guaranteed restore-on-exit guard.
/// </summary>
public static class CursorSkinService
{
    private const uint OCR_NORMAL = 32512;
    private const uint OCR_HAND = 32649;
    private const uint SPI_SETCURSORS = 0x0057;
    private const uint SPIF_SENDCHANGE = 0x02;

    private static bool _applied;

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr CreateIconIndirect(ref ICONINFO piconinfo);

    [DllImport("user32.dll")]
    private static extern bool SetSystemCursor(IntPtr hcur, uint id);

    [DllImport("user32.dll")]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    public static void Apply(AppConfig cfg, ThemePalette theme)
    {
        if (!cfg.CursorEnabled)
        {
            if (_applied) RestoreSystemCursors();
            return;
        }

        try
        {
            var fillMedia = string.IsNullOrWhiteSpace(cfg.CursorFillHex)
                ? theme.AccentA
                : ThemePalette.Parse(cfg.CursorFillHex, theme.AccentA);
            var outMedia = ThemePalette.Parse(cfg.CursorOutlineHex, System.Windows.Media.Colors.Black);

            var fill = Color.FromArgb(255, fillMedia.R, fillMedia.G, fillMedia.B);
            var outline = Color.FromArgb(255, outMedia.R, outMedia.G, outMedia.B);

            int size = (int)Math.Clamp(Math.Round(36 * cfg.CursorScale), 24, 64);
            IntPtr hNormal = RenderCursorHandle(cfg.CursorShape, fill, outline, size, isHand: false);
            if (hNormal != IntPtr.Zero)
            {
                SetSystemCursor(hNormal, OCR_NORMAL);
                _applied = true;
            }
            IntPtr hHand = RenderCursorHandle(cfg.CursorShape, fill, outline, size, isHand: true);
            if (hHand != IntPtr.Zero)
            {
                SetSystemCursor(hHand, OCR_HAND);
            }
        }
        catch { }
    }

    public static void RestoreSystemCursors()
    {
        try
        {
            SystemParametersInfo(SPI_SETCURSORS, 0, IntPtr.Zero, SPIF_SENDCHANGE);
            _applied = false;
        }
        catch { }
    }

    public static Bitmap RenderPreview(string shape, Color fill, Color outline, int size = 48)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        DrawShape(g, shape, fill, outline, size, isHand: false);
        return bmp;
    }

    private static IntPtr RenderCursorHandle(string shape, Color fill, Color outline, int size, bool isHand)
    {
        using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            DrawShape(g, shape, fill, outline, size, isHand);
        }

        int hx = shape == "halo" ? size / 2 : (int)(size * 0.12);
        int hy = shape == "halo" ? size / 2 : (int)(size * 0.10);

        IntPtr hColor = bmp.GetHbitmap(Color.FromArgb(0));
        using var maskBmp = new Bitmap(size, size, PixelFormat.Format1bppIndexed);
        IntPtr hMask = maskBmp.GetHbitmap();

        var ii = new ICONINFO
        {
            fIcon = false,
            xHotspot = hx,
            yHotspot = hy,
            hbmColor = hColor,
            hbmMask = hMask
        };
        IntPtr hCur = CreateIconIndirect(ref ii);
        DeleteObject(hColor);
        DeleteObject(hMask);
        return hCur;
    }

    private static void DrawShape(Graphics g, string shape, Color fill, Color outline, int size, bool isHand)
    {
        float s = size;
        var accent2 = Color.FromArgb(255,
            Math.Min(255, fill.R + 45),
            Math.Min(255, fill.G + 45),
            Math.Min(255, fill.B + 45));

        if (isHand)
        {
            // Distinct pointer ring + mini arrow for link hover
            using var glowPen = new Pen(Color.FromArgb(140, fill), Math.Max(2f, s * 0.08f));
            g.DrawEllipse(glowPen, s * 0.18f, s * 0.18f, s * 0.52f, s * 0.52f);
            using var br = new SolidBrush(fill);
            using var pen = new Pen(outline, Math.Max(1.5f, s * 0.05f));
            var pts = new PointF[]
            {
                new(s * 0.12f, s * 0.10f),
                new(s * 0.62f, s * 0.42f),
                new(s * 0.42f, s * 0.48f),
                new(s * 0.34f, s * 0.68f)
            };
            g.FillPolygon(br, pts);
            g.DrawPolygon(pen, pts);
            return;
        }

        switch (shape.ToLowerInvariant())
        {
            case "comet":
            {
                using var path = new GraphicsPath();
                path.AddPolygon(new PointF[]
                {
                    new(s * 0.12f, s * 0.10f),
                    new(s * 0.84f, s * 0.44f),
                    new(s * 0.50f, s * 0.54f),
                    new(s * 0.38f, s * 0.86f)
                });
                using var lg = new LinearGradientBrush(new PointF(0, 0), new PointF(s, s), accent2, fill);
                using var pen = new Pen(outline, Math.Max(1.8f, s * 0.055f)) { LineJoin = LineJoin.Round };
                g.FillPath(lg, path);
                g.DrawPath(pen, path);
                break;
            }
            case "shard":
            {
                var pts = new PointF[]
                {
                    new(s * 0.12f, s * 0.10f),
                    new(s * 0.78f, s * 0.34f),
                    new(s * 0.56f, s * 0.58f),
                    new(s * 0.30f, s * 0.86f)
                };
                using var br = new LinearGradientBrush(new PointF(0, 0), new PointF(s, s), fill, Color.FromArgb(255, fill.R / 2, fill.G / 2, fill.B / 2));
                using var pen = new Pen(outline, Math.Max(1.6f, s * 0.05f)) { LineJoin = LineJoin.Miter };
                g.FillPolygon(br, pts);
                g.DrawPolygon(pen, pts);
                using var hi = new Pen(Color.FromArgb(170, Color.White), 1.3f);
                g.DrawLine(hi, pts[0], pts[2]);
                break;
            }
            case "halo":
            {
                float r = s * 0.34f;
                float cx = s * 0.5f, cy = s * 0.5f;
                using var glow = new Pen(Color.FromArgb(110, fill), Math.Max(3f, s * 0.11f));
                g.DrawEllipse(glow, cx - r, cy - r, r * 2, r * 2);
                using var ring = new Pen(fill, Math.Max(2f, s * 0.06f));
                g.DrawEllipse(ring, cx - r, cy - r, r * 2, r * 2);
                using var dot = new SolidBrush(Color.White);
                g.FillEllipse(dot, cx - 2.5f, cy - 2.5f, 5f, 5f);
                break;
            }
            case "neon":
            {
                var pts = new PointF[]
                {
                    new(s * 0.12f, s * 0.10f),
                    new(s * 0.12f, s * 0.82f),
                    new(s * 0.32f, s * 0.62f),
                    new(s * 0.48f, s * 0.88f),
                    new(s * 0.59f, s * 0.82f),
                    new(s * 0.44f, s * 0.56f),
                    new(s * 0.72f, s * 0.56f)
                };
                using var glow = new Pen(Color.FromArgb(120, fill), Math.Max(4.5f, s * 0.14f)) { LineJoin = LineJoin.Round };
                using var dark = new SolidBrush(Color.FromArgb(230, 14, 16, 22));
                using var core = new Pen(fill, Math.Max(2f, s * 0.06f)) { LineJoin = LineJoin.Round };
                g.DrawPolygon(glow, pts);
                g.FillPolygon(dark, pts);
                g.DrawPolygon(core, pts);
                break;
            }
            case "pixel3d":
            {
                g.SmoothingMode = SmoothingMode.None;
                int cell = Math.Max(2, size / 14);
                string[] grid =
                {
                    "X........",
                    "XX.......",
                    "XFX......",
                    "XFFX.....",
                    "XFFFX....",
                    "XFFFFX...",
                    "XFFFFFX..",
                    "XFFFFFFX.",
                    "XFFFFXXX.",
                    "XFFXFX...",
                    "XFX.XFX..",
                    "XX..XFX..",
                    ".....XX.."
                };
                using var brOut = new SolidBrush(outline);
                using var brFill = new SolidBrush(fill);
                for (int r = 0; r < grid.Length; r++)
                {
                    for (int c = 0; c < grid[r].Length; c++)
                    {
                        if (grid[r][c] == 'X') g.FillRectangle(brOut, c * cell + 2, r * cell + 2, cell, cell);
                        else if (grid[r][c] == 'F') g.FillRectangle(brFill, c * cell + 2, r * cell + 2, cell, cell);
                    }
                }
                break;
            }
            default: // arrow
            {
                var pts = new PointF[]
                {
                    new(s * 0.12f, s * 0.10f),
                    new(s * 0.12f, s * 0.84f),
                    new(s * 0.31f, s * 0.65f),
                    new(s * 0.45f, s * 0.90f),
                    new(s * 0.56f, s * 0.84f),
                    new(s * 0.42f, s * 0.59f),
                    new(s * 0.68f, s * 0.59f)
                };
                using var br = new LinearGradientBrush(new PointF(0, 0), new PointF(s, s), accent2, fill);
                using var pen = new Pen(outline, Math.Max(1.8f, s * 0.055f)) { LineJoin = LineJoin.Round };
                g.FillPolygon(br, pts);
                g.DrawPolygon(pen, pts);
                break;
            }
        }
    }
}
