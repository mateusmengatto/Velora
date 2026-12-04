using System.Windows;
using System.Windows.Media;
using Velora.Core;
using WpfColor = System.Windows.Media.Color;
using WpfPen = System.Windows.Media.Pen;
using WpfPoint = System.Windows.Point;

namespace Velora.Overlays;

/// <summary>
/// Fullscreen click-through transparent desktop overlay rendering GPU-accelerated particles
/// (Rain, Snow, Sparks, Sakura, Starfield) plus VHS scanlines and Glitch strips.
/// </summary>
public sealed class EffectsOverlayWindow : Window
{
    private readonly AppConfig _cfg;
    private ThemePalette _theme;
    private readonly EffectsCanvas _canvas;

    public bool IsEffectActive =>
        (!string.IsNullOrWhiteSpace(_cfg.FxEffect) && _cfg.FxEffect != "none")
        || _cfg.FxVhsEnabled
        || _cfg.FxGlitchEnabled;

    public EffectsOverlayWindow(AppConfig cfg, ThemePalette theme)
    {
        _cfg = cfg;
        _theme = theme;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        IsHitTestVisible = false;
        Topmost = false;

        _canvas = new EffectsCanvas(cfg, theme);
        Content = _canvas;

        SourceInitialized += (_, _) =>
        {
            Win32Interop.MakeToolWindow(this, clickThrough: true, noActivate: true);
            Win32Interop.SendToBottom(this);
        };
    }

    public void ApplyConfig(ThemePalette theme)
    {
        _theme = theme;
        _canvas.UpdateConfig(theme);

        if (IsEffectActive)
        {
            Left = 0;
            Top = 0;
            Width = SystemParameters.PrimaryScreenWidth;
            Height = SystemParameters.PrimaryScreenHeight;
            if (!IsVisible) Show();
            Win32Interop.MakeToolWindow(this, clickThrough: true, noActivate: true);
            Win32Interop.SendToBottom(this);
        }
        else
        {
            if (IsVisible) Hide();
        }
    }

    public void StepFrame(double dt)
    {
        if (!IsVisible || !IsEffectActive) return;
        _canvas.Step(dt);
    }

    private sealed class EffectsCanvas : FrameworkElement
    {
        private readonly AppConfig _cfg;
        private ThemePalette _theme;
        private readonly Random _rng = new();

        private struct Particle
        {
            public double X, Y, Vx, Vy, Size, Phase, Alpha, Rot, VRot;
        }

        private Particle[] _particles = Array.Empty<Particle>();
        private string _lastMode = "";
        private double _clock;
        private double _glitchTimer;
        private readonly List<(double Y, double H, double Shift, bool Cyan)> _glitchStrips = new();

        public EffectsCanvas(AppConfig cfg, ThemePalette theme)
        {
            _cfg = cfg;
            _theme = theme;
            IsHitTestVisible = false;
        }

        public void UpdateConfig(ThemePalette theme)
        {
            _theme = theme;
            int targetCount = _cfg.FxEffect == "none"
                ? 0
                : Math.Clamp((int)(40 + _cfg.FxDensity * 180), 20, 240);

            if (_lastMode != _cfg.FxEffect || _particles.Length != targetCount)
            {
                _lastMode = _cfg.FxEffect;
                _particles = new Particle[targetCount];
                double w = Math.Max(800, ActualWidth > 0 ? ActualWidth : SystemParameters.PrimaryScreenWidth);
                double h = Math.Max(600, ActualHeight > 0 ? ActualHeight : SystemParameters.PrimaryScreenHeight);
                for (int i = 0; i < targetCount; i++)
                    _particles[i] = Spawn(w, h, initial: true);
            }
            InvalidateVisual();
        }

        private Particle Spawn(double w, double h, bool initial)
        {
            string mode = _cfg.FxEffect;
            double x = _rng.NextDouble() * (w + 200) - 100;
            double y = initial ? _rng.NextDouble() * h : (mode == "sparks" ? h + 20 : -20);

            return mode switch
            {
                "rain" => new Particle
                {
                    X = x, Y = y,
                    Vx = 70 + _cfg.FxWind * 140,
                    Vy = 540 + _rng.NextDouble() * 380,
                    Size = 12 + _rng.NextDouble() * 18,
                    Alpha = 0.25 + _rng.NextDouble() * 0.50
                },
                "snow" => new Particle
                {
                    X = x, Y = y,
                    Vx = (_rng.NextDouble() - 0.5) * 30 + _cfg.FxWind * 50,
                    Vy = 32 + _rng.NextDouble() * 58,
                    Size = 2.0 + _rng.NextDouble() * 4.5,
                    Phase = _rng.NextDouble() * Math.PI * 2,
                    Alpha = 0.35 + _rng.NextDouble() * 0.55
                },
                "sparks" => new Particle
                {
                    X = x, Y = y,
                    Vx = (_rng.NextDouble() - 0.5) * 45 + _cfg.FxWind * 60,
                    Vy = -(55 + _rng.NextDouble() * 110),
                    Size = 1.8 + _rng.NextDouble() * 3.2,
                    Phase = _rng.NextDouble() * Math.PI * 2,
                    Alpha = 0.45 + _rng.NextDouble() * 0.55
                },
                "sakura" => new Particle
                {
                    X = x, Y = y,
                    Vx = 28 + _cfg.FxWind * 85 + _rng.NextDouble() * 25,
                    Vy = 40 + _rng.NextDouble() * 55,
                    Size = 4.5 + _rng.NextDouble() * 5.5,
                    Phase = _rng.NextDouble() * Math.PI * 2,
                    Rot = _rng.NextDouble() * 360,
                    VRot = (_rng.NextDouble() - 0.5) * 140,
                    Alpha = 0.55 + _rng.NextDouble() * 0.40
                },
                _ => new Particle // starfield
                {
                    X = _rng.NextDouble() * w,
                    Y = _rng.NextDouble() * h,
                    Vx = (_rng.NextDouble() - 0.5) * 12,
                    Vy = (_rng.NextDouble() - 0.5) * 12,
                    Size = 1.5 + _rng.NextDouble() * 3.0,
                    Phase = _rng.NextDouble() * Math.PI * 2,
                    Alpha = 0.25 + _rng.NextDouble() * 0.65
                }
            };
        }

        public void Step(double dt)
        {
            _clock += dt;
            double spd = Math.Clamp(_cfg.FxSpeed, 0.2, 3.0);
            double w = ActualWidth > 0 ? ActualWidth : SystemParameters.PrimaryScreenWidth;
            double h = ActualHeight > 0 ? ActualHeight : SystemParameters.PrimaryScreenHeight;
            string mode = _cfg.FxEffect;

            for (int i = 0; i < _particles.Length; i++)
            {
                ref var p = ref _particles[i];
                double flutter = mode is "snow" or "sakura" or "sparks"
                    ? Math.Sin(_clock * 2.1 + p.Phase) * 28.0
                    : 0;
                p.X += (p.Vx + flutter) * dt * spd;
                p.Y += p.Vy * dt * spd;
                p.Rot += p.VRot * dt * spd;

                if (mode == "starfield")
                {
                    if (p.X < 0) p.X = w; if (p.X > w) p.X = 0;
                    if (p.Y < 0) p.Y = h; if (p.Y > h) p.Y = 0;
                }
                else if (mode == "sparks")
                {
                    if (p.Y < -30 || p.X < -120 || p.X > w + 120) p = Spawn(w, h, false);
                }
                else
                {
                    if (p.Y > h + 30 || p.X < -150 || p.X > w + 150) p = Spawn(w, h, false);
                }
            }

            if (_cfg.FxGlitchEnabled)
            {
                _glitchTimer -= dt;
                if (_glitchTimer <= 0)
                {
                    _glitchStrips.Clear();
                    if (_rng.NextDouble() < 0.45 + _cfg.FxGlitchStrength * 0.4)
                    {
                        int n = 1 + _rng.Next(2, 6);
                        for (int k = 0; k < n; k++)
                        {
                            _glitchStrips.Add((
                                _rng.NextDouble() * h,
                                2 + _rng.NextDouble() * (10 + _cfg.FxGlitchStrength * 22),
                                (_rng.NextDouble() - 0.5) * 40,
                                _rng.NextDouble() > 0.5));
                        }
                        _glitchTimer = 0.06 + _rng.NextDouble() * 0.14;
                    }
                    else
                    {
                        _glitchTimer = 0.35 + _rng.NextDouble() * (1.2 - _cfg.FxGlitchStrength * 0.8);
                    }
                }
            }
            else if (_glitchStrips.Count > 0) _glitchStrips.Clear();

            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;

            WpfColor baseColor = !string.IsNullOrWhiteSpace(_cfg.FxColorHex)
                ? ThemePalette.Parse(_cfg.FxColorHex, _theme.AccentA)
                : _cfg.FxEffect switch
                {
                    "rain" => ThemePalette.Mix(_theme.AccentA, WpfColor.FromRgb(165, 220, 255), 0.55),
                    "snow" => WpfColor.FromRgb(240, 248, 255),
                    "sparks" => ThemePalette.Mix(_theme.AccentA, WpfColor.FromRgb(255, 165, 65), 0.65),
                    "sakura" => WpfColor.FromRgb(255, 178, 206),
                    _ => _theme.AccentA
                };

            string mode = _cfg.FxEffect;
            for (int i = 0; i < _particles.Length; i++)
            {
                ref readonly var p = ref _particles[i];
                byte a = (byte)Math.Clamp(p.Alpha * 255, 15, 245);

                if (mode == "rain")
                {
                    var pen = new WpfPen(new SolidColorBrush(ThemePalette.WithAlpha(baseColor, a)), 1.35);
                    double dx = (p.Vx / Math.Max(1, p.Vy)) * p.Size;
                    dc.DrawLine(pen, new WpfPoint(p.X, p.Y), new WpfPoint(p.X + dx, p.Y + p.Size));
                }
                else if (mode == "sakura")
                {
                    var br = new SolidColorBrush(ThemePalette.WithAlpha(baseColor, a));
                    dc.PushTransform(new RotateTransform(p.Rot, p.X, p.Y));
                    dc.DrawEllipse(br, null, new WpfPoint(p.X, p.Y), p.Size, p.Size * 0.55);
                    dc.Pop();
                }
                else if (mode == "starfield")
                {
                    double tw = 0.4 + 0.6 * (0.5 + 0.5 * Math.Sin(_clock * 2.6 + p.Phase));
                    byte ta = (byte)Math.Clamp(p.Alpha * tw * 255, 10, 240);
                    dc.DrawEllipse(new SolidColorBrush(ThemePalette.WithAlpha(baseColor, ta)), null, new WpfPoint(p.X, p.Y), p.Size, p.Size);
                }
                else // snow or sparks
                {
                    double flicker = mode == "sparks" ? (0.65 + 0.35 * Math.Sin(_clock * 11 + p.Phase)) : 1.0;
                    byte ta = (byte)Math.Clamp(p.Alpha * flicker * 255, 20, 250);
                    var glow = new SolidColorBrush(ThemePalette.WithAlpha(baseColor, (byte)(ta / 3)));
                    var core = new SolidColorBrush(ThemePalette.WithAlpha(baseColor, ta));
                    dc.DrawEllipse(glow, null, new WpfPoint(p.X, p.Y), p.Size * 2.1, p.Size * 2.1);
                    dc.DrawEllipse(core, null, new WpfPoint(p.X, p.Y), p.Size, p.Size);
                }
            }

            // VHS Scanlines & tracking wave
            if (_cfg.FxVhsEnabled)
            {
                byte scanA = (byte)Math.Clamp(_cfg.FxVhsStrength * 52, 8, 65);
                var scanBr = new SolidColorBrush(WpfColor.FromArgb(scanA, 0, 0, 0));
                for (double y = 0; y < h; y += 4)
                    dc.DrawRectangle(scanBr, null, new Rect(0, y, w, 1.5));

                double bandY = ((_clock * 75) % (h + 120)) - 60;
                var trackBr = new SolidColorBrush(ThemePalette.WithAlpha(_theme.AccentA, (byte)(scanA * 0.55)));
                dc.DrawRectangle(trackBr, null, new Rect(0, bandY, w, 18));
            }

            // Glitch strips
            if (_cfg.FxGlitchEnabled && _glitchStrips.Count > 0)
            {
                byte ga = (byte)Math.Clamp(45 + _cfg.FxGlitchStrength * 95, 35, 145);
                foreach (var st in _glitchStrips)
                {
                    var c = st.Cyan ? WpfColor.FromArgb(ga, 0, 240, 255) : WpfColor.FromArgb(ga, 255, 45, 115);
                    dc.DrawRectangle(new SolidColorBrush(c), null, new Rect(Math.Max(0, st.Shift), st.Y, w - Math.Abs(st.Shift), st.H));
                }
            }
        }
    }
}
