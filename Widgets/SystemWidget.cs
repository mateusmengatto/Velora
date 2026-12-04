using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Velora.Core;
using Velora.Services;

namespace Velora.Widgets;

public sealed class SystemWidget : WidgetShellWindow
{
    private readonly SysMonitorService _monitor;
    private readonly Dictionary<string, (TextBlock Val, Border Bar)> _rows = new();
    private TextBlock? _lineText;

    public SystemWidget(AppConfig cfg, ThemePalette theme, SysMonitorService monitor) : base(cfg, theme)
    {
        _monitor = monitor;
        ApplyConfig(theme);
    }

    protected override (double X, double Y) GetPositionFraction() => (Cfg.SysX, Cfg.SysY);
    protected override void SetPositionFraction(double x, double y) { Cfg.SysX = x; Cfg.SysY = y; }
    protected override double GetWidgetScale() => Cfg.SysScale;
    protected override bool IsWidgetEnabled() => Cfg.SysEnabled;
    protected override void SetWidgetEnabled(bool enabled) => Cfg.SysEnabled = enabled;

    protected override void RebuildContent()
    {
        _rows.Clear();
        _lineText = null;

        if (Cfg.SysStyle == "line")
        {
            _lineText = new TextBlock
            {
                Width = 376,
                Height = 22,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas, Segoe UI"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.TextPrimaryBrush,
                VerticalAlignment = VerticalAlignment.Center
            };
            ContentHost.Child = _lineText;
            Tick();
            return;
        }

        if (Cfg.SysStyle == "bars")
        {
            var sp = new StackPanel { Width = 216, Height = 94, Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
            void AddCol(string key, string label)
            {
                var col = new StackPanel { Width = 44, Margin = new Thickness(4, 0, 4, 0), HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
                var track = new Grid { Width = 14, Height = 56, VerticalAlignment = VerticalAlignment.Bottom };
                track.Children.Add(new Border { Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 130)), CornerRadius = new CornerRadius(5) });
                var fill = new Border { Background = Theme.AccentGradient(), CornerRadius = new CornerRadius(5), VerticalAlignment = VerticalAlignment.Bottom, Height = 10 };
                track.Children.Add(fill);
                var val = new TextBlock { Text = "0%", FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = Theme.TextPrimaryBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 5, 0, 0) };
                var lbl = new TextBlock { Text = label, FontSize = 9.5, Foreground = Theme.TextMutedBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
                col.Children.Add(track); col.Children.Add(val); col.Children.Add(lbl);
                sp.Children.Add(col);
                _rows[key] = (val, fill);
            }
            if (Cfg.SysShowCpu) AddCol("cpu", "CPU");
            if (Cfg.SysShowRam) AddCol("ram", "RAM");
            if (Cfg.SysShowDisk) AddCol("disk", "SSD");
            if (Cfg.SysShowPing) AddCol("ping", "PING");
            ContentHost.Child = sp;
            Tick();
            return;
        }

        // Default: card
        var root = new StackPanel { Width = 232, Height = 192 };
        var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        hdr.Children.Add(new TextBlock { Text = "SISTEMA", FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush });
        var up = new TextBlock { Text = "ONLINE", FontSize = 9.5, Foreground = Theme.TextMutedBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
        DockPanel.SetDock(up, Dock.Right);
        hdr.Children.Add(up);
        root.Children.Add(hdr);

        void AddRow(string key, string label)
        {
            var block = new StackPanel { Margin = new Thickness(0, 0, 0, 7) };
            var top = new DockPanel();
            top.Children.Add(new TextBlock { Text = label, FontSize = 11.5, Foreground = Theme.TextMutedBrush });
            var val = new TextBlock { Text = "--", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextPrimaryBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
            DockPanel.SetDock(val, Dock.Right);
            top.Children.Add(val);
            block.Children.Add(top);

            var track = new Border { Height = 5, Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 120)), CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 4, 0, 0) };
            var fill = new Border { Height = 5, Width = 8, HorizontalAlignment = System.Windows.HorizontalAlignment.Left, Background = Theme.AccentGradient(), CornerRadius = new CornerRadius(3) };
            track.Child = fill;
            block.Children.Add(track);

            root.Children.Add(block);
            _rows[key] = (val, fill);
        }

        if (Cfg.SysShowCpu) AddRow("cpu", "CPU");
        if (Cfg.SysShowRam) AddRow("ram", "Memória RAM");
        if (Cfg.SysShowDisk) AddRow("disk", "Disco C:");
        if (Cfg.SysShowNet) AddRow("net", "Rede");
        if (Cfg.SysShowPing) AddRow("ping", "Ping");

        ContentHost.Child = root;
        Tick();
    }

    public override void Tick()
    {
        if (!IsVisible) return;
        var s = _monitor.Current;

        if (_lineText != null)
        {
            var parts = new List<string>();
            if (Cfg.SysShowCpu) parts.Add($"CPU {s.CpuPercent:0}%");
            if (Cfg.SysShowRam) parts.Add($"RAM {s.RamPercent:0}%");
            if (Cfg.SysShowDisk) parts.Add($"SSD {s.DiskPercent:0}%");
            if (Cfg.SysShowNet) parts.Add($"↓{FormatRate(s.NetDownKbps)}");
            if (Cfg.SysShowPing) parts.Add(s.PingMs >= 0 ? $"PING {s.PingMs}ms" : "PING --");
            _lineText.Text = string.Join("  ·  ", parts);
            return;
        }

        bool vertical = Cfg.SysStyle == "bars";
        double maxSpan = vertical ? 56 : 224;

        void UpdateMetric(string key, string text, double pct)
        {
            if (!_rows.TryGetValue(key, out var r)) return;
            r.Val.Text = text;
            double sz = Math.Clamp(pct / 100.0, 0.04, 1.0) * maxSpan;
            if (vertical) r.Bar.Height = sz;
            else r.Bar.Width = sz;
        }

        UpdateMetric("cpu", $"{s.CpuPercent:0}%", s.CpuPercent);
        UpdateMetric("ram", vertical ? $"{s.RamPercent:0}%" : $"{s.RamUsedGb:0.0}/{s.RamTotalGb:0} GB ({s.RamPercent:0}%)", s.RamPercent);
        UpdateMetric("disk", $"{s.DiskPercent:0}%", s.DiskPercent);
        UpdateMetric("net", $"↓{FormatRate(s.NetDownKbps)} ↑{FormatRate(s.NetUpKbps)}", Math.Min(100, (s.NetDownKbps + s.NetUpKbps) / 40.0));
        UpdateMetric("ping", s.PingMs >= 0 ? $"{s.PingMs} ms" : "--", s.PingMs >= 0 ? Math.Min(100, s.PingMs) : 5);
    }

    private static string FormatRate(double kbps) => kbps >= 1024 ? $"{kbps / 1024.0:0.0}MB/s" : $"{kbps:0}KB/s";
}
