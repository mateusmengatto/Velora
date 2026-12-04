using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Velora.Core;
using WpfButton = System.Windows.Controls.Button;

namespace Velora.Widgets;

public sealed class CalendarWidget : WidgetShellWindow
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private DateTime _shownMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    public CalendarWidget(AppConfig cfg, ThemePalette theme) : base(cfg, theme)
    {
        ApplyConfig(theme);
    }

    protected override (double X, double Y) GetPositionFraction() => (Cfg.CalendarX, Cfg.CalendarY);
    protected override void SetPositionFraction(double x, double y) { Cfg.CalendarX = x; Cfg.CalendarY = y; }
    protected override double GetWidgetScale() => Cfg.CalendarScale;
    protected override bool IsWidgetEnabled() => Cfg.CalendarEnabled;
    protected override void SetWidgetEnabled(bool enabled) => Cfg.CalendarEnabled = enabled;

    protected override void RebuildContent()
    {
        var today = DateTime.Today;

        if (Cfg.CalendarStyle == "day")
        {
            var sp = new StackPanel { Width = 132, Height = 108, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock
            {
                Text = today.ToString("MMMM", PtBr).ToUpperInvariant(),
                FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            });
            sp.Children.Add(new TextBlock
            {
                Text = today.Day.ToString("00"),
                FontSize = 48, FontWeight = FontWeights.ExtraBold, Foreground = Theme.TextPrimaryBrush,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, -4, 0, -2)
            });
            string dow = today.ToString("dddd", PtBr);
            sp.Children.Add(new TextBlock
            {
                Text = char.ToUpper(dow[0]) + dow[1..],
                FontSize = 12, Foreground = Theme.TextMutedBrush,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            });
            ContentHost.Child = sp;
            return;
        }

        if (Cfg.CalendarStyle == "line")
        {
            var row = new StackPanel { Width = 252, Height = 52, Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
            var start = today.AddDays(-(int)today.DayOfWeek);
            string[] names = { "D", "S", "T", "Q", "Q", "S", "S" };
            for (int i = 0; i < 7; i++)
            {
                var d = start.AddDays(i);
                bool isToday = d == today;
                var cell = new Border
                {
                    Width = 32, Padding = new Thickness(0, 6, 0, 6), Margin = new Thickness(2, 0, 2, 0),
                    CornerRadius = new CornerRadius(10),
                    Background = isToday ? Theme.AccentGradient() : System.Windows.Media.Brushes.Transparent
                };
                var col = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
                col.Children.Add(new TextBlock { Text = names[i], FontSize = 9.5, Foreground = isToday ? Theme.OnAccentBrush : Theme.TextMutedBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center });
                col.Children.Add(new TextBlock { Text = d.Day.ToString(), FontSize = 13, FontWeight = FontWeights.Bold, Foreground = isToday ? Theme.OnAccentBrush : Theme.TextPrimaryBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) });
                cell.Child = col;
                row.Children.Add(cell);
            }
            ContentHost.Child = row;
            return;
        }

        // Default: full month grid (fixed height for 6 rows so switching months never resizes widget)
        var root = new StackPanel { Width = 224, Height = 204 };
        var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        string monthTitle = _shownMonth.ToString("MMMM yyyy", PtBr);
        monthTitle = char.ToUpper(monthTitle[0]) + monthTitle[1..];

        var nav = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        DockPanel.SetDock(nav, Dock.Right);
        var btnPrev = MakeMiniNav("‹", () => { _shownMonth = _shownMonth.AddMonths(-1); RebuildContent(); });
        var btnNext = MakeMiniNav("›", () => { _shownMonth = _shownMonth.AddMonths(1); RebuildContent(); });
        nav.Children.Add(btnPrev);
        nav.Children.Add(btnNext);

        hdr.Children.Add(nav);
        hdr.Children.Add(new TextBlock { Text = monthTitle, FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Theme.TextPrimaryBrush, VerticalAlignment = VerticalAlignment.Center });
        root.Children.Add(hdr);

        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 7 };
        foreach (var dname in new[] { "D", "S", "T", "Q", "Q", "S", "S" })
        {
            grid.Children.Add(new TextBlock
            {
                Text = dname, FontSize = 10, FontWeight = FontWeights.Bold,
                Foreground = Theme.TextMutedBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 5)
            });
        }

        int firstDow = (int)_shownMonth.DayOfWeek;
        int days = DateTime.DaysInMonth(_shownMonth.Year, _shownMonth.Month);
        for (int i = 0; i < firstDow; i++) grid.Children.Add(new Border());

        for (int day = 1; day <= days; day++)
        {
            bool isToday = _shownMonth.Year == today.Year && _shownMonth.Month == today.Month && day == today.Day;
            var b = new Border
            {
                Width = 26, Height = 24, CornerRadius = new CornerRadius(7), Margin = new Thickness(1),
                Background = isToday ? Theme.AccentGradient() : System.Windows.Media.Brushes.Transparent,
                Child = new TextBlock
                {
                    Text = day.ToString(),
                    FontSize = 11.5,
                    FontWeight = isToday ? FontWeights.Bold : FontWeights.Normal,
                    Foreground = isToday ? Theme.OnAccentBrush : Theme.TextPrimaryBrush,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            grid.Children.Add(b);
        }

        root.Children.Add(grid);
        ContentHost.Child = root;
    }

    private WpfButton MakeMiniNav(string glyph, Action onClick)
    {
        var btn = new WpfButton
        {
            Content = glyph, Width = 22, Height = 22, Margin = new Thickness(2, 0, 0, 0),
            Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 90)),
            Foreground = Theme.TextPrimaryBrush, BorderThickness = new Thickness(0),
            FontSize = 13, Cursor = System.Windows.Input.Cursors.Hand
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }
}
