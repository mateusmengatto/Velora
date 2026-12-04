using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Velora.Core;

namespace Velora.Widgets;

public sealed class ClockWidget : WidgetShellWindow
{
    private TextBlock? _timeMain;
    private TextBlock? _timeSub;
    private TextBlock? _dateText;
    private Path? _secArc;
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public ClockWidget(AppConfig cfg, ThemePalette theme) : base(cfg, theme)
    {
        ApplyConfig(theme);
    }

    protected override (double X, double Y) GetPositionFraction() => (Cfg.ClockX, Cfg.ClockY);
    protected override void SetPositionFraction(double x, double y) { Cfg.ClockX = x; Cfg.ClockY = y; }
    protected override double GetWidgetScale() => Cfg.ClockScale;
    protected override bool IsWidgetEnabled() => Cfg.ClockEnabled;
    protected override void SetWidgetEnabled(bool enabled) => Cfg.ClockEnabled = enabled;
    protected override bool SupportsCardSurface => Cfg.ClockStyle is not ("grand" or "minimal" or "vertical");

    protected override void RebuildContent()
    {
        var ff = new System.Windows.Media.FontFamily(string.IsNullOrWhiteSpace(Cfg.ClockFont) ? "Segoe UI" : Cfg.ClockFont);
        var shadow = Cfg.WidgetShadows
            ? new DropShadowEffect { Color = Colors.Black, BlurRadius = 14, ShadowDepth = 2, Opacity = 0.55 }
            : null;

        _timeMain = null; _timeSub = null; _dateText = null; _secArc = null;

        switch (Cfg.ClockStyle.ToLowerInvariant())
        {
            case "split":
            {
                var root = new StackPanel { Width = 224, Height = 104, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var row = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
                _timeMain = new TextBlock { FontFamily = ff, FontSize = 44, FontWeight = FontWeights.Bold, Foreground = Theme.TextPrimaryBrush, TextAlignment = TextAlignment.Center, Width = 64 };
                var colon = new TextBlock { Text = ":", FontFamily = ff, FontSize = 40, FontWeight = FontWeights.Light, Foreground = Theme.AccentABrush, Margin = new Thickness(6, 0, 6, 4), VerticalAlignment = VerticalAlignment.Center };
                _timeSub = new TextBlock { FontFamily = ff, FontSize = 44, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush, TextAlignment = TextAlignment.Center, Width = 64 };
                var b1 = new Border { Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 160)), CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 4, 10, 4), Child = _timeMain };
                var b2 = new Border { Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 160)), CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 4, 10, 4), Child = _timeSub };
                row.Children.Add(b1); row.Children.Add(colon); row.Children.Add(b2);
                root.Children.Add(row);
                if (Cfg.ClockShowDate)
                {
                    _dateText = new TextBlock { FontSize = 12, Foreground = Theme.TextMutedBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
                    root.Children.Add(_dateText);
                }
                ContentHost.Child = root;
                break;
            }
            case "vertical":
            {
                var sp = new StackPanel { Width = 148, Height = 170, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                _timeMain = new TextBlock { FontFamily = ff, FontSize = 68, FontWeight = FontWeights.ExtraBold, Foreground = Theme.TextPrimaryBrush, LineHeight = 64, Effect = shadow, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
                _timeSub = new TextBlock { FontFamily = ff, FontSize = 68, FontWeight = FontWeights.Light, Foreground = Theme.AccentABrush, LineHeight = 64, Effect = shadow, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
                sp.Children.Add(_timeMain);
                sp.Children.Add(_timeSub);
                if (Cfg.ClockShowDate)
                {
                    _dateText = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextPrimaryBrush, Opacity = 0.85, Effect = shadow, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
                    sp.Children.Add(_dateText);
                }
                ContentHost.Child = sp;
                break;
            }
            case "ring":
            {
                var grid = new Grid { Width = 152, Height = 152 };
                var bgRing = new Ellipse { Width = 136, Height = 136, Stroke = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 140)), StrokeThickness = 4 };
                _secArc = new Path { Stroke = Theme.AccentGradient(), StrokeThickness = 4.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
                var center = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
                _timeMain = new TextBlock { FontFamily = ff, FontSize = 28, FontWeight = FontWeights.Bold, Foreground = Theme.TextPrimaryBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
                _dateText = new TextBlock { FontSize = 10.5, Foreground = Theme.TextMutedBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0), MaxWidth = 108, TextTrimming = TextTrimming.CharacterEllipsis };
                center.Children.Add(_timeMain);
                if (Cfg.ClockShowDate) center.Children.Add(_dateText);
                grid.Children.Add(bgRing);
                grid.Children.Add(_secArc);
                grid.Children.Add(center);
                ContentHost.Child = grid;
                break;
            }
            case "minimal":
            {
                var sp = new StackPanel { Width = 228, Height = 96, VerticalAlignment = VerticalAlignment.Center };
                _timeMain = new TextBlock { FontFamily = ff, FontSize = 52, FontWeight = FontWeights.Light, Foreground = Theme.TextPrimaryBrush, Effect = shadow };
                sp.Children.Add(_timeMain);
                if (Cfg.ClockShowDate)
                {
                    _dateText = new TextBlock { FontSize = 13, Foreground = Theme.AccentABrush, FontWeight = FontWeights.Medium, Effect = shadow, Margin = new Thickness(3, -4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
                    sp.Children.Add(_dateText);
                }
                ContentHost.Child = sp;
                break;
            }
            default: // grand
            {
                var sp = new StackPanel { Width = 264, Height = 132, VerticalAlignment = VerticalAlignment.Center };
                _timeMain = new TextBlock
                {
                    FontFamily = ff,
                    FontSize = 72,
                    FontWeight = FontWeights.Bold,
                    Foreground = Theme.TextPrimaryBrush,
                    Effect = shadow
                };
                sp.Children.Add(_timeMain);
                if (Cfg.ClockShowDate)
                {
                    var pill = new Border
                    {
                        Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 130)),
                        BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Theme.AccentA, 120)),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(99),
                        Padding = new Thickness(12, 4, 12, 4),
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                        Margin = new Thickness(2, -2, 0, 0)
                    };
                    _dateText = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextPrimaryBrush, MaxWidth = 230, TextTrimming = TextTrimming.CharacterEllipsis };
                    pill.Child = _dateText;
                    sp.Children.Add(pill);
                }
                ContentHost.Child = sp;
                break;
            }
        }

        Tick();
    }

    public override void Tick()
    {
        if (!IsVisible) return;
        var now = DateTime.Now;
        string hh = Cfg.Clock24Hour ? now.ToString("HH") : now.ToString("hh");
        string mm = now.ToString("mm");
        string ss = now.ToString("ss");
        string fmt = Cfg.ClockShowSeconds ? $"{hh}:{mm}:{ss}" : $"{hh}:{mm}";

        if (Cfg.ClockStyle is "split" or "vertical")
        {
            if (_timeMain != null) _timeMain.Text = hh;
            if (_timeSub != null) _timeSub.Text = mm;
        }
        else
        {
            if (_timeMain != null) _timeMain.Text = fmt;
        }

        if (_dateText != null)
        {
            string d = now.ToString("dddd, dd 'de' MMMM", PtBr);
            _dateText.Text = char.ToUpper(d[0]) + d[1..];
        }

        if (_secArc != null)
        {
            double frac = (now.Second + now.Millisecond / 1000.0) / 60.0;
            double angle = Math.Max(0.02, frac) * 359.5;
            double r = 68, cx = 74, cy = 74;
            double rad = (angle - 90) * Math.PI / 180.0;
            var start = new System.Windows.Point(cx, cy - r);
            var end = new System.Windows.Point(cx + r * Math.Cos(rad), cy + r * Math.Sin(rad));
            var fig = new PathFigure { StartPoint = start };
            fig.Segments.Add(new ArcSegment(end, new System.Windows.Size(r, r), 0, angle > 180, SweepDirection.Clockwise, true));
            var geo = new PathGeometry();
            geo.Figures.Add(fig);
            _secArc.Data = geo;
        }
    }
}
