using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Velora.Core;
using WpfButton = System.Windows.Controls.Button;

namespace Velora.Widgets;

public sealed class FolderWidget : WidgetShellWindow
{
    public FolderWidget(AppConfig cfg, ThemePalette theme) : base(cfg, theme)
    {
        ApplyConfig(theme);
    }

    protected override (double X, double Y) GetPositionFraction() => (Cfg.FolderX, Cfg.FolderY);
    protected override void SetPositionFraction(double x, double y) { Cfg.FolderX = x; Cfg.FolderY = y; }
    protected override double GetWidgetScale() => Cfg.FolderScale;
    protected override bool IsWidgetEnabled() => Cfg.FolderEnabled;
    protected override void SetWidgetEnabled(bool enabled) => Cfg.FolderEnabled = enabled;

    protected override void RebuildContent()
    {
        string dir = string.IsNullOrWhiteSpace(Cfg.FolderPath) || !Directory.Exists(Cfg.FolderPath)
            ? Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
            : Cfg.FolderPath;

        int cols = Math.Clamp(Cfg.FolderColumns, 2, 5);
        var root = new StackPanel { Width = cols * 74 };

        var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var openBtn = new WpfButton
        {
            Content = "↗", Width = 22, Height = 22,
            Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 90)),
            Foreground = Theme.TextPrimaryBrush, BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand, ToolTip = "Abrir no Explorer"
        };
        openBtn.Click += (_, _) => TryOpen(dir);
        DockPanel.SetDock(openBtn, Dock.Right);

        var refBtn = new WpfButton
        {
            Content = "↻", Width = 22, Height = 22, Margin = new Thickness(0, 0, 4, 0),
            Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 90)),
            Foreground = Theme.TextPrimaryBrush, BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand, ToolTip = "Atualizar"
        };
        refBtn.Click += (_, _) => RebuildContent();
        DockPanel.SetDock(refBtn, Dock.Right);

        hdr.Children.Add(openBtn);
        hdr.Children.Add(refBtn);
        hdr.Children.Add(new TextBlock
        {
            Text = $"📁 {Path.GetFileName(dir).ToUpperInvariant()}",
            FontSize = 10.5, FontWeight = FontWeights.Bold,
            Foreground = Theme.AccentABrush, VerticalAlignment = VerticalAlignment.Center
        });
        root.Children.Add(hdr);

        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = cols };
        try
        {
            var entries = Directory.EnumerateFileSystemEntries(dir)
                .Where(p => !Path.GetFileName(p).StartsWith('.') && !Path.GetFileName(p).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(Directory.Exists)
                .ThenBy(Path.GetFileName)
                .Take(cols * 3)
                .ToList();

            foreach (var entry in entries)
            {
                bool isDir = Directory.Exists(entry);
                string name = Path.GetFileName(entry);
                string glyph = isDir ? "📁" : IconForExt(Path.GetExtension(entry));
                var tile = new WpfButton
                {
                    Margin = new Thickness(3), Padding = new Thickness(4, 6, 4, 6),
                    Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 115)),
                    BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 80)),
                    BorderThickness = new Thickness(1),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = name
                };
                var sp = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
                sp.Children.Add(new TextBlock { Text = glyph, FontSize = 18, HorizontalAlignment = System.Windows.HorizontalAlignment.Center });
                sp.Children.Add(new TextBlock
                {
                    Text = name.Length > 10 ? name[..9] + "…" : name,
                    FontSize = 9.5, Foreground = Theme.TextPrimaryBrush,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    Margin = new Thickness(0, 3, 0, 0)
                });
                tile.Content = sp;
                string target = entry;
                tile.Click += (_, _) => TryOpen(target);
                grid.Children.Add(tile);
            }
        }
        catch { }

        root.Children.Add(grid);
        ContentHost.Child = root;
    }

    private static string IconForExt(string ext) => ext.ToLowerInvariant() switch
    {
        ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" => "🖼",
        ".mp3" or ".wav" or ".flac" or ".m4a" => "🎵",
        ".mp4" or ".mkv" or ".mov" => "🎬",
        ".pdf" or ".doc" or ".docx" or ".txt" or ".md" => "📄",
        ".zip" or ".rar" or ".7z" => "📦",
        ".exe" or ".lnk" => "⚡",
        _ => "📄"
    };

    private static void TryOpen(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch { }
    }
}
