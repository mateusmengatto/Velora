using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Velora.Core;
using MediaColor = System.Windows.Media.Color;

namespace Velora.Services;

public static class WallpaperService
{
    private const uint SPI_GETDESKWALLPAPER = 0x0073;
    private const uint SPI_SETDESKWALLPAPER = 0x0014;
    private const uint SPIF_UPDATEINIFILE = 0x01;
    private const uint SPIF_SENDCHANGE = 0x02;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, StringBuilder pvParam, uint fWinIni);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, string pvParam, uint fWinIni);

    public static string FilteredDir => Path.Combine(AppConfig.AppDir, "walls");

    public static string GetCurrentWallpaperPath()
    {
        try
        {
            var sb = new StringBuilder(512);
            if (SystemParametersInfo(SPI_GETDESKWALLPAPER, (uint)sb.Capacity, sb, 0))
            {
                string p = sb.ToString().TrimEnd('\0');
                if (File.Exists(p)) return p;
            }
        }
        catch { }
        return "";
    }

    public static bool SetWallpaper(string imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath)) return false;
        try
        {
            return SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, Path.GetFullPath(imagePath), SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
        }
        catch { return false; }
    }

    /// <summary>
    /// Extracts a cohesive dark background and vivid accent color from the image.
    /// </summary>
    public static (string BgHex, string AccentHex) ExtractThemeColors(string imagePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
                imagePath = GetCurrentWallpaperPath();
            if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
                return ("#14182B", "#A878FF");

            using var src = new Bitmap(imagePath);
            using var small = new Bitmap(src, new Size(96, 54));

            double sumR = 0, sumG = 0, sumB = 0, wTotal = 0;
            double bestScore = -1;
            Color bestAccent = Color.FromArgb(168, 120, 255);

            for (int y = 0; y < small.Height; y++)
            {
                for (int x = 0; x < small.Width; x++)
                {
                    var c = small.GetPixel(x, y);
                    sumR += c.R; sumG += c.G; sumB += c.B; wTotal += 1;

                    float sat = c.GetSaturation();
                    float bri = c.GetBrightness();
                    // Prefer vivid, mid-bright colors for accent
                    double score = sat * sat * (1.0 - Math.Abs(bri - 0.56) * 1.4);
                    if (score > bestScore && bri > 0.28 && bri < 0.85)
                    {
                        bestScore = score;
                        bestAccent = c;
                    }
                }
            }

            // Build dark atmospheric base tinted by average color
            int avgR = (int)(sumR / Math.Max(1, wTotal));
            int avgG = (int)(sumG / Math.Max(1, wTotal));
            int avgB = (int)(sumB / Math.Max(1, wTotal));

            byte bgR = (byte)Math.Clamp((int)(avgR * 0.16 + 10), 10, 42);
            byte bgG = (byte)Math.Clamp((int)(avgG * 0.16 + 10), 10, 42);
            byte bgB = (byte)Math.Clamp((int)(avgB * 0.18 + 14), 12, 48);

            // Boost accent brightness if too dim
            var ac = MediaColor.FromRgb(bestAccent.R, bestAccent.G, bestAccent.B);
            if (ThemePalette.RelativeLuminance(ac) < 0.22)
                ac = ThemePalette.Mix(ac, System.Windows.Media.Colors.White, 0.35);

            return (ThemePalette.ToHex(MediaColor.FromRgb(bgR, bgG, bgB)), ThemePalette.ToHex(ac));
        }
        catch
        {
            return ("#14182B", "#A878FF");
        }
    }

    /// <summary>
    /// Applies frost blur, saturation adjustment, film grain, and horizontal mirror to a wallpaper.
    /// </summary>
    public static string? ApplyFiltersAndSet(string sourcePath, double blur, double saturation, double grain, bool mirror)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            sourcePath = GetCurrentWallpaperPath();
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            return null;

        bool noFilter = blur < 0.02 && Math.Abs(saturation - 1.0) < 0.02 && grain < 0.02 && !mirror;
        if (noFilter)
        {
            SetWallpaper(sourcePath);
            return sourcePath;
        }

        try
        {
            Directory.CreateDirectory(FilteredDir);
            using var orig = new Bitmap(sourcePath);

            // Cap working size at 2560px wide for fast real-time filtering
            int w = orig.Width, h = orig.Height;
            if (w > 2560)
            {
                h = (int)(h * (2560.0 / w));
                w = 2560;
            }
            using var work = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(work))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                if (Math.Abs(saturation - 1.0) >= 0.02)
                {
                    using var attrs = new ImageAttributes();
                    attrs.SetColorMatrix(CreateSaturationMatrix((float)saturation));
                    g.DrawImage(orig, new Rectangle(0, 0, w, h), 0, 0, orig.Width, orig.Height, GraphicsUnit.Pixel, attrs);
                }
                else
                {
                    g.DrawImage(orig, 0, 0, w, h);
                }
            }

            if (mirror)
                work.RotateFlip(RotateFlipType.RotateNoneFlipX);

            Bitmap finalBmp = work;
            Bitmap? blurred = null;
            if (blur >= 0.02)
            {
                // Fast downscale-upscale frost blur (silky smooth and fast!)
                double factor = Math.Clamp(1.0 - blur * 0.90, 0.06, 0.85);
                int bw = Math.Max(24, (int)(w * factor));
                int bh = Math.Max(14, (int)(h * factor));
                using var tiny = new Bitmap(bw, bh, PixelFormat.Format32bppArgb);
                using (var gt = Graphics.FromImage(tiny))
                {
                    gt.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                    gt.DrawImage(work, 0, 0, bw, bh);
                }
                blurred = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                using (var gb = Graphics.FromImage(blurred))
                {
                    gb.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    gb.DrawImage(tiny, 0, 0, w, h);
                }
                finalBmp = blurred;
            }

            if (grain >= 0.02)
                ApplyGrain(finalBmp, (int)(grain * 42));

            string outPath = Path.Combine(FilteredDir, $"velora_wall_{DateTime.Now:HHmmssfff}.png");
            finalBmp.Save(outPath, ImageFormat.Png);
            blurred?.Dispose();

            // Clean old cached wallpapers (keep last 3)
            foreach (var old in Directory.GetFiles(FilteredDir, "velora_wall_*.png")
                                         .OrderByDescending(File.GetCreationTimeUtc).Skip(3))
            {
                try { File.Delete(old); } catch { }
            }

            SetWallpaper(outPath);
            return outPath;
        }
        catch { return null; }
    }

    private static ColorMatrix CreateSaturationMatrix(float s)
    {
        float sr = (1 - s) * 0.3086f;
        float sg = (1 - s) * 0.6094f;
        float sb = (1 - s) * 0.0820f;
        return new ColorMatrix(new[]
        {
            new[] { sr + s, sr,     sr,     0f, 0f },
            new[] { sg,     sg + s, sg,     0f, 0f },
            new[] { sb,     sb,     sb + s, 0f, 0f },
            new[] { 0f,     0f,     0f,     1f, 0f },
            new[] { 0f,     0f,     0f,     0f, 1f }
        });
    }

    private static unsafe void ApplyGrain(Bitmap bmp, int intensity)
    {
        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride;
            byte* scan0 = (byte*)data.Scan0;
            uint seed = 0x9E3779B9;
            for (int y = 0; y < bmp.Height; y++)
            {
                byte* row = scan0 + y * stride;
                for (int x = 0; x < bmp.Width; x++)
                {
                    seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
                    int delta = (int)(seed % (uint)(intensity * 2 + 1)) - intensity;
                    int idx = x * 4;
                    row[idx] = (byte)Math.Clamp(row[idx] + delta, 0, 255);
                    row[idx + 1] = (byte)Math.Clamp(row[idx + 1] + delta, 0, 255);
                    row[idx + 2] = (byte)Math.Clamp(row[idx + 2] + delta, 0, 255);
                }
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }
}
