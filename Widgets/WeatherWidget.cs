using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Velora.Core;
using Velora.Services;
using WpfColor = System.Windows.Media.Color;

namespace Velora.Widgets;

public sealed class WeatherWidget : WidgetShellWindow
{
    private readonly WeatherService _weather;

    public WeatherWidget(AppConfig cfg, ThemePalette theme, WeatherService weather) : base(cfg, theme)
    {
        _weather = weather;
        _weather.Updated += _ => Dispatcher.Invoke(RebuildContent);
        ApplyConfig(theme);
    }

    protected override (double X, double Y) GetPositionFraction() => (Cfg.WeatherX, Cfg.WeatherY);
    protected override void SetPositionFraction(double x, double y) { Cfg.WeatherX = x; Cfg.WeatherY = y; }
    protected override double GetWidgetScale() => Cfg.WeatherScale;
    protected override bool IsWidgetEnabled() => Cfg.WeatherEnabled;
    protected override void SetWidgetEnabled(bool enabled) => Cfg.WeatherEnabled = enabled;
    protected override bool SupportsCardSurface => Cfg.WeatherStyle != "minimal";

    protected override void ApplySurfaceChrome()
    {
        if (Cfg.WeatherStyle == "sky" && _weather.Current != null)
        {
            bool day = _weather.Current.IsDay;
            int hr = DateTime.Now.Hour;
            WpfColor c1, c2;
            if (!day) { c1 = WpfColor.FromArgb(210, 16, 24, 52); c2 = WpfColor.FromArgb(205, 36, 26, 72); }
            else if (hr is >= 17 and <= 19) { c1 = WpfColor.FromArgb(210, 195, 92, 68); c2 = WpfColor.FromArgb(205, 68, 34, 82); }
            else { c1 = WpfColor.FromArgb(205, 28, 86, 152); c2 = WpfColor.FromArgb(200, 18, 42, 82); }

            CardBorder.Background = new LinearGradientBrush(c1, c2, new System.Windows.Point(0, 0), new System.Windows.Point(1, 1));
            CardBorder.BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Colors.White, 75));
            CardBorder.BorderThickness = new Thickness(1);
            return;
        }
        base.ApplySurfaceChrome();
    }

    protected override void RebuildContent()
    {
        ApplySurfaceChrome();
        var w = _weather.Current;
        string city = w?.City ?? "Carregando...";
        double temp = w == null ? 0 : (Cfg.WeatherFahrenheit ? w.TempC * 9 / 5 + 32 : w.TempC);
        double feels = w == null ? 0 : (Cfg.WeatherFahrenheit ? w.FeelsLikeC * 9 / 5 + 32 : w.FeelsLikeC);
        string unit = Cfg.WeatherFahrenheit ? "°F" : "°C";
        string icon = w?.IconGlyph ?? "⛅";
        string cond = w?.ConditionPt ?? "Buscando clima";

        var fgMain = Cfg.WeatherStyle == "sky" ? System.Windows.Media.Brushes.White : Theme.TextPrimaryBrush;
        var fgSub = Cfg.WeatherStyle == "sky"
            ? new SolidColorBrush(WpfColor.FromArgb(200, 235, 242, 255))
            : Theme.TextMutedBrush;

        if (Cfg.WeatherStyle == "line")
        {
            var row = new StackPanel { Width = 248, Height = 28, Orientation = System.Windows.Controls.Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = icon, FontSize = 18, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            row.Children.Add(new TextBlock { Text = w != null ? $"{temp:0}{unit}" : "--", FontSize = 16, FontWeight = FontWeights.Bold, Foreground = fgMain, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
            row.Children.Add(new TextBlock { Text = $"{city} · {cond}", FontSize = 12, Foreground = fgSub, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 152, TextTrimming = TextTrimming.CharacterEllipsis });
            ContentHost.Child = row;
            return;
        }

        var root = new StackPanel { Width = 232, Height = 114 };
        var top = new DockPanel();
        var left = new StackPanel();
        left.Children.Add(new TextBlock { Text = city.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = fgSub });
        left.Children.Add(new TextBlock { Text = w != null ? $"{temp:0}{unit}" : "--°", FontSize = 36, FontWeight = FontWeights.Bold, Foreground = fgMain, Margin = new Thickness(0, -2, 0, 0) });
        top.Children.Add(left);

        var ico = new TextBlock { Text = icon, FontSize = 36, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(ico, Dock.Right);
        top.Children.Add(ico);
        root.Children.Add(top);

        root.Children.Add(new TextBlock { Text = cond, FontSize = 12.5, FontWeight = FontWeights.Medium, Foreground = fgMain, Margin = new Thickness(0, 2, 0, 4) });
        if (w != null)
        {
            root.Children.Add(new TextBlock
            {
                Text = $"Sensação {feels:0}° · Umidade {w.Humidity}% · Vento {w.WindKmh:0} km/h",
                FontSize = 10.5,
                Foreground = fgSub
            });
        }
        ContentHost.Child = root;
    }
}
