using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Velora.Core;
using Velora.Services;
using WpfColor = System.Windows.Media.Color;
using WpfPen = System.Windows.Media.Pen;
using WpfPoint = System.Windows.Point;

namespace Velora.Overlays;

/// <summary>
/// Real-time WASAPI loopback FFT desktop audio visualizer supporting Bars, Wave, Mirror, Ring, and Dots modes.
/// </summary>
public sealed class VisualizerOverlayWindow : Window
{
    private readonly AppConfig _cfg;
    private readonly AudioTapService _tap;
    private ThemePalette _theme;
    private readonly VisCanvas _canvas;

    private bool _dragging;
    private WpfPoint _dragStartScreen;
    private double _dragOrigLeft, _dragOrigTop;

    public VisualizerOverlayWindow(AppConfig cfg, ThemePalette theme, AudioTapService tap)
    {
        _cfg = cfg;
        _theme = theme;
        _tap = tap;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        Topmost = cfg.AlwaysOnTopWidgets;

        _canvas = new VisCanvas(cfg, theme, tap);
        Content = _canvas;

        SourceInitialized += (_, _) =>
        {
            Win32Interop.MakeToolWindow(this, clickThrough: cfg.WidgetsLocked, noActivate: true);
            if (!cfg.AlwaysOnTopWidgets) Win32Interop.SendToBottom(this);
        };

        MouseLeftButtonDown += (_, e) =>
        {
            if (_cfg.WidgetsLocked) return;
            _dragging = true;
            _dragStartScreen = PointToScreen(e.GetPosition(this));
            _dragOrigLeft = Left; _dragOrigTop = Top;
            CaptureMouse();
        };
        MouseMove += (_, e) =>
        {
            if (!_dragging) return;
            var cur = PointToScreen(e.GetPosition(this));
            double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            Left = _dragOrigLeft + (cur.X - _dragStartScreen.X) / dpi;
            Top = _dragOrigTop + (cur.Y - _dragStartScreen.Y) / dpi;
        };
        MouseLeftButtonUp += (_, _) =>
        {
            if (!_dragging) return;
            _dragging = false;
            ReleaseMouseCapture();
            var wa = SystemParameters.WorkArea;
            _cfg.VisX = Math.Clamp((Left - wa.Left) / Math.Max(1, wa.Width), 0, 0.92);
            _cfg.VisY = Math.Clamp((Top - wa.Top) / Math.Max(1, wa.Height), 0, 0.92);
            _cfg.Save();
        };
    }

    public void ApplyConfig(ThemePalette theme)
    {
        _theme = theme;
        _canvas.UpdateTheme(theme);

        double sc = Math.Clamp(_cfg.VisScale, 0.5, 2.2);
        bool isRing = _cfg.VisMode == "ring";
        Width = (isRing ? 280 : 540) * sc;
        Height = (isRing ? 280 : 155) * sc;
        Topmost = _cfg.AlwaysOnTopWidgets;

        if (_cfg.VisEnabled)
        {
            _tap.Start();
            if (!IsVisible) Show();
            var wa = SystemParameters.WorkArea;
            Left = wa.Left + _cfg.VisX * wa.Width;
            Top = wa.Top + _cfg.VisY * wa.Height;
            Win32Interop.MakeToolWindow(this, clickThrough: _cfg.WidgetsLocked, noActivate: true);
            if (!_cfg.AlwaysOnTopWidgets) Win32Interop.SendToBottom(this);
        }
        else
        {
            if (IsVisible) Hide();
            _tap.Stop();
        }
    }

    public void StepFrame(double dt)
    {
        if (!IsVisible || !_cfg.VisEnabled) return;
        _tap.Poll(_cfg.VisSensitivity);
        _canvas.Step(dt);
    }

    private sealed class VisCanvas : FrameworkElement
    {
        private readonly AppConfig _cfg;
        private readonly AudioTapService _tap;
        private ThemePalette _theme;
        private double _phase;

        public VisCanvas(AppConfig cfg, ThemePalette theme, AudioTapService tap)
        {
            _cfg = cfg;
            _theme = theme;
            _tap = tap;
        }

        public void UpdateTheme(ThemePalette t) { _theme = t; InvalidateVisual(); }
        public void Step(double dt) { _phase += dt; InvalidateVisual(); }

        private WpfColor BandColor(int idx, int total, byte alpha = 230)
        {
            double t = total <= 1 ? 0 : idx / (double)(total - 1);
            WpfColor c = _cfg.VisColorMode switch
            {
                "rainbow" => HsvToColor((t * 300 + _phase * 32) % 360, 0.85, 1.0),
                "duo" => ThemePalette.Mix(_theme.AccentA, _theme.AccentB, t),
                "mono" => _theme.TextPrimary,
                _ => ThemePalette.Mix(_theme.AccentA, _theme.AccentB, t * 0.85)
            };
            return ThemePalette.WithAlpha(c, alpha);
        }

        private float GetBand(int i)
        {
            float lvl = _tap.Levels[i];
            if (!_tap.IsLive)
            {
                // Subtle alive idle breathing curve when no audio is playing
                float idle = (float)(0.05 + 0.045 * Math.Sin(_phase * 2.1 + i * 0.35));
                return MathF.Max(lvl, idle);
            }
            return MathF.Max(0.03f, lvl);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 10 || h <= 10) return;

            int n = AudioTapService.Bands;
            string mode = _cfg.VisMode.ToLowerInvariant();

            if (mode == "ring")
            {
                double cx = w / 2, cy = h / 2;
                double baseR = Math.Min(w, h) * 0.27;
                double maxLen = Math.Min(w, h) * 0.19;
                double bassBoost = _tap.Bass * 10;

                dc.DrawEllipse(null, new WpfPen(new SolidColorBrush(ThemePalette.WithAlpha(_theme.AccentA, 90)), 1.5),
                    new WpfPoint(cx, cy), baseR + bassBoost * 0.5, baseR + bassBoost * 0.5);

                for (int i = 0; i < n; i++)
                {
                    double ang = (i / (double)n) * Math.PI * 2 - Math.PI / 2 + _phase * 0.18;
                    double len = 5 + GetBand(i) * maxLen;
                    var p0 = new WpfPoint(cx + Math.Cos(ang) * (baseR + bassBoost * 0.3), cy + Math.Sin(ang) * (baseR + bassBoost * 0.3));
                    var p1 = new WpfPoint(cx + Math.Cos(ang) * (baseR + bassBoost * 0.3 + len), cy + Math.Sin(ang) * (baseR + bassBoost * 0.3 + len));
                    var pen = new WpfPen(new SolidColorBrush(BandColor(i, n)), Math.Max(3.2, w * 0.016))
                    {
                        StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round
                    };
                    dc.DrawLine(pen, p0, p1);
                }
                return;
            }

            if (mode == "wave")
            {
                var pts = new WpfPoint[n];
                double step = w / (n - 1);
                for (int i = 0; i < n; i++)
                {
                    double y = h - 10 - GetBand(i) * (h - 24);
                    pts[i] = new WpfPoint(i * step, y);
                }

                var fillGeo = new StreamGeometry();
                using (var ctx = fillGeo.Open())
                {
                    ctx.BeginFigure(new WpfPoint(0, h - 6), true, true);
                    ctx.LineTo(pts[0], true, false);
                    for (int i = 0; i < n - 1; i++)
                    {
                        var mid = new WpfPoint((pts[i].X + pts[i + 1].X) / 2, (pts[i].Y + pts[i + 1].Y) / 2);
                        ctx.QuadraticBezierTo(pts[i], mid, true, false);
                    }
                    ctx.LineTo(pts[^1], true, false);
                    ctx.LineTo(new WpfPoint(w, h - 6), true, false);
                }
                fillGeo.Freeze();

                var grad = new LinearGradientBrush(
                    ThemePalette.WithAlpha(BandColor(0, n), 135),
                    ThemePalette.WithAlpha(BandColor(n - 1, n), 8),
                    new WpfPoint(0, 0), new WpfPoint(0, 1));
                dc.DrawGeometry(grad, null, fillGeo);

                var lineGeo = new StreamGeometry();
                using (var ctx = lineGeo.Open())
                {
                    ctx.BeginFigure(pts[0], false, false);
                    for (int i = 0; i < n - 1; i++)
                    {
                        var mid = new WpfPoint((pts[i].X + pts[i + 1].X) / 2, (pts[i].Y + pts[i + 1].Y) / 2);
                        ctx.QuadraticBezierTo(pts[i], mid, true, false);
                    }
                    ctx.LineTo(pts[^1], true, false);
                }
                lineGeo.Freeze();
                var strokeGrad = new LinearGradientBrush(BandColor(0, n), BandColor(n - 1, n), 0);
                dc.DrawGeometry(null, new WpfPen(strokeGrad, 3.0) { LineJoin = PenLineJoin.Round }, lineGeo);
                return;
            }

            double slotW = w / n;
            double barW = Math.Max(3, slotW * 0.62);

            if (mode == "mirror")
            {
                double midY = h / 2;
                for (int i = 0; i < n; i++)
                {
                    double bh = Math.Max(4, GetBand(i) * (h * 0.44));
                    double x = i * slotW + (slotW - barW) / 2;
                    dc.DrawRoundedRectangle(new SolidColorBrush(BandColor(i, n)), null, new Rect(x, midY - bh, barW, bh * 2), barW / 2, barW / 2);
                }
                return;
            }

            if (mode == "dots")
            {
                for (int i = 0; i < n; i++)
                {
                    double x = i * slotW + slotW / 2;
                    int dots = Math.Max(1, (int)(GetBand(i) * 11));
                    double r = Math.Max(2.4, barW * 0.42);
                    for (int d = 0; d < dots; d++)
                    {
                        double y = h - 10 - d * (r * 2.8);
                        dc.DrawEllipse(new SolidColorBrush(BandColor(i, n, (byte)(150 + d * 9))), null, new WpfPoint(x, y), r, r);
                    }
                }
                return;
            }

            // Default: bars + peak caps
            for (int i = 0; i < n; i++)
            {
                double bh = Math.Max(4, GetBand(i) * (h - 18));
                double x = i * slotW + (slotW - barW) / 2;
                var br = new SolidColorBrush(BandColor(i, n));
                dc.DrawRoundedRectangle(br, null, new Rect(x, h - 6 - bh, barW, bh), barW / 2, barW / 2);

                double py = h - 8 - Math.Max(GetBand(i), _tap.Peaks[i]) * (h - 18);
                dc.DrawRoundedRectangle(new SolidColorBrush(ThemePalette.WithAlpha(Colors.White, 190)), null, new Rect(x, py - 3, barW, 2.5), 1, 1);
            }
        }

        private static WpfColor HsvToColor(double h, double s, double v)
        {
            double c = v * s;
            double x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
            double m = v - c;
            (double r, double g, double b) = h switch
            {
                < 60 => (c, x, 0.0),
                < 120 => (x, c, 0.0),
                < 180 => (0.0, c, x),
                < 240 => (0.0, x, c),
                < 300 => (x, 0.0, c),
                _ => (c, 0.0, x)
            };
            return WpfColor.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
        }
    }
}
