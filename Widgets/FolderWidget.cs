using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Velora.Core;
using Velora.Services;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfButton = System.Windows.Controls.Button;
using WpfColor = System.Windows.Media.Color;
using WpfImage = System.Windows.Controls.Image;
using WpfOrientation = System.Windows.Controls.Orientation;

namespace Velora.Widgets;

/// <summary>
/// Desktop Folder Viewer &amp; macOS-style Horizontal Scrollable Dock with automatic file-type grouping
/// (.exe / Apps, Folders, .pdf, Docs, Images, Media, Archives, Code) and real Windows Shell icons.
/// </summary>
public sealed class FolderWidget : WidgetShellWindow
{
    private string? _expandedGroup;
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly DispatcherTimer _debounce;
    private string _watchedDir = "";
    private double _preFullWidth = 780;
    private double _preFullX = 0.27;
    private bool _resizingEdge;
    private bool _resizingLeft;
    private double _resizeStartScreenX;
    private double _resizeStartWidth;
    private double _resizeStartLeft;

    public static double MaxScreenDockWidth(double scale = 1.0)
    {
        double sc = Math.Clamp(scale, 0.55, 2.2);
        double usable = Math.Max(600, SystemParameters.WorkArea.Width - 48);
        return Math.Floor(usable / sc);
    }

    public FolderWidget(AppConfig cfg, ThemePalette theme) : base(cfg, theme)
    {
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(420) };
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            ShellIconService.ClearCache();
            RebuildContent();
        };

        Closed += (_, _) => DisposeWatchers();
        ApplyConfig(theme);
    }

    protected override (double X, double Y) GetPositionFraction() => (Cfg.FolderX, Cfg.FolderY);
    protected override void SetPositionFraction(double x, double y) { Cfg.FolderX = x; Cfg.FolderY = y; }
    protected override double GetWidgetScale() => Cfg.FolderScale;
    protected override bool IsWidgetEnabled() => Cfg.FolderEnabled;
    protected override void SetWidgetEnabled(bool enabled) => Cfg.FolderEnabled = enabled;

    private string EffectiveDir =>
        string.IsNullOrWhiteSpace(Cfg.FolderPath) || !Directory.Exists(Cfg.FolderPath)
            ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            : Cfg.FolderPath;

    private void EnsureWatchers(string dir)
    {
        if (string.Equals(_watchedDir, dir, StringComparison.OrdinalIgnoreCase) && _watchers.Count > 0)
            return;

        DisposeWatchers();
        _watchedDir = dir;

        void Watch(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return;
            try
            {
                var fsw = new FileSystemWatcher(path)
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
                    IncludeSubdirectories = false,
                    EnableRaisingEvents = true
                };
                void Trigger(object? s, FileSystemEventArgs e)
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        _debounce.Stop();
                        _debounce.Start();
                    });
                }
                fsw.Created += Trigger;
                fsw.Deleted += Trigger;
                fsw.Renamed += (s, e) => Trigger(s, e);
                _watchers.Add(fsw);
            }
            catch { }
        }

        Watch(dir);
        string userDesk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string pubDesk = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        if (Cfg.FolderIncludePublicDesktop &&
            string.Equals(Path.GetFullPath(dir).TrimEnd('\\'), Path.GetFullPath(userDesk).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(userDesk, pubDesk, StringComparison.OrdinalIgnoreCase))
        {
            Watch(pubDesk);
        }
    }

    private void DisposeWatchers()
    {
        foreach (var w in _watchers)
        {
            try { w.EnableRaisingEvents = false; w.Dispose(); } catch { }
        }
        _watchers.Clear();
    }

    private sealed record FileGroup(string Key, string Label, int Order, List<DesktopEntry> Items);

    private List<FileGroup> BuildGroups(List<DesktopEntry> entries)
    {
        string mode = (Cfg.FolderGroupBy ?? "category").ToLowerInvariant();
        if (mode == "none")
            return new List<FileGroup> { new("all", "Todos", 0, entries) };

        if (mode == "extension")
        {
            return entries
                .GroupBy(e => e.Extension, StringComparer.OrdinalIgnoreCase)
                .Select(g =>
                {
                    string key = g.Key.ToLowerInvariant();
                    string label = key == "pasta" ? "Pastas" : key.ToUpperInvariant();
                    int ord = key switch
                    {
                        ".exe" or ".lnk" => 0,
                        "pasta" => 1,
                        ".pdf" => 2,
                        _ => 10
                    };
                    return new FileGroup(key, label, ord, g.OrderBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase).ToList());
                })
                .OrderBy(g => g.Order)
                .ThenByDescending(g => g.Items.Count)
                .ThenBy(g => g.Label, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        // Default: smart category grouping (Apps .exe, Pastas, PDF .pdf, Docs, Imagens, Mídia, Compactados, Código, Outros)
        return entries
            .GroupBy(e => e.CategoryKey)
            .Select(g =>
            {
                var first = g.First();
                return new FileGroup(g.Key, first.CategoryLabel, first.CategoryOrder,
                    g.OrderBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase).ToList());
            })
            .OrderBy(g => g.Order)
            .ToList();
    }

    protected override void RebuildContent()
    {
        string dir = EffectiveDir;
        EnsureWatchers(dir);

        var entries = ShellIconService.ScanDirectory(dir, Cfg.FolderIncludePublicDesktop);
        var groups = BuildGroups(entries);

        if (_expandedGroup != null && !groups.Any(g => g.Key == _expandedGroup))
            _expandedGroup = null;

        double maxW = MaxScreenDockWidth(Cfg.FolderScale);
        double dockWidth = Math.Clamp(Cfg.FolderDockWidth, 380, maxW);
        string viewMode = (Cfg.FolderViewMode ?? "dock").ToLowerInvariant();

        if (viewMode == "grouped")
        {
            CardBorder.CornerRadius = new CornerRadius(20);
            CardBorder.Padding = new Thickness(14, 12, 14, 12);
            ContentHost.Child = WrapWithResizeHandles(BuildGroupedRibbonsView(dir, entries, groups, dockWidth));
            return;
        }

        if (viewMode == "grid")
        {
            CardBorder.CornerRadius = new CornerRadius(18);
            CardBorder.Padding = new Thickness(14, 12, 14, 12);
            ContentHost.Child = BuildGridView(dir, entries, groups);
            return;
        }

        // Default: macOS-style horizontal glass Dock
        CardBorder.CornerRadius = new CornerRadius(24);
        CardBorder.Padding = new Thickness(14, 10, 14, 10);
        ContentHost.Child = WrapWithResizeHandles(BuildMacDockView(dir, entries, groups, dockWidth));
    }

    private static string CategoryGlyph(string key) => key.ToLowerInvariant() switch
    {
        "apps" or ".exe" or ".lnk" or ".url" or ".msi" => "⚡",
        "folders" or "pasta" => "📁",
        "pdf" or ".pdf" => "📕",
        "docs" or ".doc" or ".docx" or ".txt" or ".md" or ".xlsx" or ".xls" or ".pptx" => "📄",
        "images" or ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".svg" => "🖼",
        "media" or ".mp3" or ".mp4" or ".wav" or ".mkv" or ".mov" => "🎵",
        "archives" or ".zip" or ".rar" or ".7z" or ".iso" => "📦",
        "code" or ".cs" or ".py" or ".js" or ".ts" or ".json" or ".html" or ".css" => "💻",
        _ => "📎"
    };

    private static string ShortCategoryName(string key, string label) => key.ToLowerInvariant() switch
    {
        "apps" => "Apps",
        "folders" => "Pastas",
        "pdf" => "PDF",
        "docs" => "Docs",
        "images" => "Imagens",
        "media" => "Mídia",
        "archives" => "Arquivos",
        "code" => "Código",
        "other" => "Outros",
        _ => label
    };

    // ==================== MODE 1: macOS HORIZONTAL DOCK (CLICK-TO-EXPAND STACKS) ====================
    private UIElement BuildMacDockView(string dir, List<DesktopEntry> entries, List<FileGroup> groups, double dockWidth)
    {
        var root = new StackPanel { Width = dockWidth };

        // Top compact bar: title + quick mode/refresh buttons
        var topDock = new DockPanel { Margin = new Thickness(2, 0, 2, 8) };

        var rightTools = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(rightTools, Dock.Right);

        string grpTip = Cfg.FolderGroupBy == "extension" ? "Agrupando por Extensão (.exe, .pdf)" : "Agrupando por Categoria";
        rightTools.Children.Add(MakeMiniIconBtn(Cfg.FolderGroupBy == "extension" ? ".EXT" : "CAT", grpTip, () =>
        {
            Cfg.FolderGroupBy = Cfg.FolderGroupBy == "category" ? "extension" : "category";
            _expandedGroup = null;
            Cfg.Save();
            RebuildContent();
        }, wide: true));
        rightTools.Children.Add(MakeMiniIconBtn("↔", "Expandir até a largura máxima da tela / Restaurar", ToggleFullWidth));
        rightTools.Children.Add(MakeMiniIconBtn("▤", "Alternar visual (Dock / Acordeão / Grade)", () =>
        {
            Cfg.FolderViewMode = Cfg.FolderViewMode switch { "dock" => "grouped", "grouped" => "grid", _ => "dock" };
            Cfg.Save();
            RebuildContent();
        }));
        rightTools.Children.Add(MakeMiniIconBtn("↻", "Atualizar arquivos", () =>
        {
            ShellIconService.ClearCache();
            RebuildContent();
        }));
        rightTools.Children.Add(MakeMiniIconBtn("↗", "Abrir pasta no Explorer", () => TryOpen(dir)));
        topDock.Children.Add(rightTools);

        topDock.Children.Add(new TextBlock
        {
            Text = $"📁 ARQUIVOS DESKTOP · {entries.Count} itens",
            FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush,
            VerticalAlignment = VerticalAlignment.Center
        });
        root.Children.Add(topDock);

        // Clean horizontal list of Category Stacks (Icon + Description + Count)
        var stacksScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        stacksScroll.PreviewMouseWheel += OnHorizontalWheel;
        var stacksRow = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        foreach (var g in groups)
        {
            bool isOpen = _expandedGroup == g.Key;
            string glyph = CategoryGlyph(g.Key);
            string shortName = ShortCategoryName(g.Key, g.Label);
            string gk = g.Key;

            var innerRow = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            innerRow.Children.Add(new TextBlock { Text = glyph, FontSize = 17, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) });
            var txtCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            txtCol.Children.Add(new TextBlock { Text = shortName, FontSize = 12, FontWeight = FontWeights.Bold, Foreground = isOpen ? Theme.OnAccentBrush : Theme.TextPrimaryBrush });
            txtCol.Children.Add(new TextBlock { Text = $"{g.Items.Count} {(g.Items.Count == 1 ? "item" : "itens")}", FontSize = 9.5, Foreground = isOpen ? Theme.OnAccentBrush : Theme.TextMutedBrush, Opacity = isOpen ? 0.9 : 1.0 });
            innerRow.Children.Add(txtCol);
            innerRow.Children.Add(new TextBlock { Text = isOpen ? " ▾" : " ▸", FontSize = 11, Foreground = isOpen ? Theme.OnAccentBrush : Theme.TextMutedBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) });

            var stackCard = new WpfButton
            {
                Content = innerRow,
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 8, 0),
                Background = isOpen ? Theme.AccentGradient() : new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 140)),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = $"Clique para {(isOpen ? "recolher" : "expandir")} {shortName} ({g.Items.Count})"
            };
            ApplyRoundedTemplate(stackCard, 13, isOpen ? Theme.AccentA : Theme.Border, 1);
            stackCard.Click += (_, _) =>
            {
                _expandedGroup = isOpen ? null : gk;
                RebuildContent();
            };
            stacksRow.Children.Add(stackCard);
        }
        stacksScroll.Content = stacksRow;
        root.Children.Add(stacksScroll);

        // When a category is clicked, expand underneath showing ALL files in a scrollable macOS icon ribbon!
        var activeGroup = _expandedGroup != null ? groups.FirstOrDefault(g => g.Key == _expandedGroup) : null;
        if (activeGroup != null)
        {
            var expandedWrap = new Border
            {
                Margin = new Thickness(0, 10, 0, 0),
                Padding = new Thickness(8, 8, 8, 6),
                CornerRadius = new CornerRadius(16),
                Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 120)),
                BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Theme.AccentA, 110)),
                BorderThickness = new Thickness(1)
            };

            var dockArea = new DockPanel();
            var scroller = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                CanContentScroll = false,
                Padding = new Thickness(2, 8, 2, 4)
            };
            scroller.PreviewMouseWheel += OnHorizontalWheel;

            var btnLeft = MakeScrollChevron("‹", () => SmoothScrollBy(scroller, -220));
            DockPanel.SetDock(btnLeft, Dock.Left);
            var btnRight = MakeScrollChevron("›", () => SmoothScrollBy(scroller, 220));
            DockPanel.SetDock(btnRight, Dock.Right);

            dockArea.Children.Add(btnLeft);
            dockArea.Children.Add(btnRight);

            var ribbon = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
            foreach (var item in activeGroup.Items)
                ribbon.Children.Add(MakeDockIconTile(item));

            scroller.Content = ribbon;
            dockArea.Children.Add(scroller);
            expandedWrap.Child = dockArea;
            root.Children.Add(expandedWrap);
        }

        return root;
    }

    // ==================== MODE 2: COLLAPSIBLE ACCORDION BY FILE TYPE ====================
    private UIElement BuildGroupedRibbonsView(string dir, List<DesktopEntry> entries, List<FileGroup> groups, double width)
    {
        var root = new StackPanel { Width = Math.Clamp(width, 380, MaxScreenDockWidth(Cfg.FolderScale)) };

        var hdr = new DockPanel { Margin = new Thickness(2, 0, 2, 10) };
        var tools = new StackPanel { Orientation = WpfOrientation.Horizontal };
        DockPanel.SetDock(tools, Dock.Right);
        tools.Children.Add(MakeMiniIconBtn(Cfg.FolderGroupBy == "extension" ? ".EXT" : "CAT", "Alternar Categoria / Extensão", () =>
        {
            Cfg.FolderGroupBy = Cfg.FolderGroupBy == "category" ? "extension" : "category";
            _expandedGroup = null;
            Cfg.Save();
            RebuildContent();
        }, wide: true));
        tools.Children.Add(MakeMiniIconBtn("↔", "Expandir até a largura máxima da tela / Restaurar", ToggleFullWidth));
        tools.Children.Add(MakeMiniIconBtn("▤", "Voltar para Dock macOS", () => { Cfg.FolderViewMode = "dock"; Cfg.Save(); RebuildContent(); }));
        tools.Children.Add(MakeMiniIconBtn("↻", "Atualizar", () => { ShellIconService.ClearCache(); RebuildContent(); }));
        hdr.Children.Add(tools);
        hdr.Children.Add(new TextBlock
        {
            Text = $"📁 ARQUIVOS DESKTOP · {entries.Count} itens",
            FontSize = 11.5, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush,
            VerticalAlignment = VerticalAlignment.Center
        });
        root.Children.Add(hdr);

        var outerScroll = new ScrollViewer
        {
            MaxHeight = 420,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var stack = new StackPanel();

        foreach (var g in groups)
        {
            bool isOpen = _expandedGroup == g.Key;
            string glyph = CategoryGlyph(g.Key);
            string shortName = ShortCategoryName(g.Key, g.Label);
            string gk = g.Key;

            var rowHdr = new DockPanel();
            var chevron = new TextBlock { Text = isOpen ? "▾" : "▸", FontSize = 12, Foreground = Theme.TextMutedBrush, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(chevron, Dock.Right);
            rowHdr.Children.Add(chevron);
            var left = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new TextBlock { Text = glyph, FontSize = 15, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            left.Children.Add(new TextBlock { Text = shortName, FontSize = 12, FontWeight = FontWeights.Bold, Foreground = Theme.TextPrimaryBrush, VerticalAlignment = VerticalAlignment.Center });
            left.Children.Add(new TextBlock { Text = $"  ({g.Items.Count})", FontSize = 11, Foreground = Theme.AccentABrush, VerticalAlignment = VerticalAlignment.Center });
            rowHdr.Children.Add(left);

            var toggleBtn = new WpfButton
            {
                Content = rowHdr,
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, isOpen ? 4 : 6),
                Background = isOpen ? new SolidColorBrush(ThemePalette.WithAlpha(Theme.AccentA, 42)) : new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 115)),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            ApplyRoundedTemplate(toggleBtn, 12, isOpen ? Theme.AccentA : Theme.Border, 1);
            toggleBtn.Click += (_, _) => { _expandedGroup = isOpen ? null : gk; RebuildContent(); };
            stack.Children.Add(toggleBtn);

            if (isOpen)
            {
                var box = new Border
                {
                    Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 130)),
                    BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Theme.AccentA, 100)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(8, 6, 8, 6),
                    Margin = new Thickness(0, 0, 0, 8)
                };
                var rowScroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
                rowScroll.PreviewMouseWheel += OnHorizontalWheel;
                var row = new StackPanel { Orientation = WpfOrientation.Horizontal };
                foreach (var item in g.Items) row.Children.Add(MakeDockIconTile(item, compact: true));
                rowScroll.Content = row;
                box.Child = rowScroll;
                stack.Children.Add(box);
            }
        }

        outerScroll.Content = stack;
        root.Children.Add(outerScroll);
        return root;
    }

    // ==================== MODE 3: GRID WITH CLICK-TO-EXPAND CATEGORY LIST ====================
    private UIElement BuildGridView(string dir, List<DesktopEntry> entries, List<FileGroup> groups)
    {
        int cols = Math.Clamp(Cfg.FolderColumns, 3, 7);
        var root = new StackPanel { Width = cols * 78 };

        var hdr = new DockPanel { Margin = new Thickness(2, 0, 2, 8) };
        var tools = new StackPanel { Orientation = WpfOrientation.Horizontal };
        DockPanel.SetDock(tools, Dock.Right);
        tools.Children.Add(MakeMiniIconBtn("▤", "Voltar para Dock macOS", () => { Cfg.FolderViewMode = "dock"; Cfg.Save(); RebuildContent(); }));
        tools.Children.Add(MakeMiniIconBtn("↻", "Atualizar", () => { ShellIconService.ClearCache(); RebuildContent(); }));
        tools.Children.Add(MakeMiniIconBtn("↗", "Abrir no Explorer", () => TryOpen(dir)));
        hdr.Children.Add(tools);
        hdr.Children.Add(new TextBlock
        {
            Text = $"📁 ARQUIVOS DESKTOP ({entries.Count})",
            FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush,
            VerticalAlignment = VerticalAlignment.Center
        });
        root.Children.Add(hdr);

        var pills = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var g in groups)
            pills.Children.Add(MakeFilterPill(g.Key, $"{CategoryGlyph(g.Key)} {ShortCategoryName(g.Key, g.Label)}", g.Items.Count));
        root.Children.Add(pills);

        var activeGroup = _expandedGroup != null ? groups.FirstOrDefault(g => g.Key == _expandedGroup) : null;
        if (activeGroup != null)
        {
            var scroll = new ScrollViewer
            {
                MaxHeight = 320,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = cols };
            foreach (var item in activeGroup.Items)
                grid.Children.Add(MakeDockIconTile(item, compact: true));
            scroll.Content = grid;
            root.Children.Add(scroll);
        }

        return root;
    }

    // ==================== ICON TILE WITH macOS HOVER MAGNIFICATION ====================
    private UIElement MakeDockIconTile(DesktopEntry entry, bool compact = false)
    {
        double iconSz = compact ? 34 : 42;
        double tileW = Cfg.FolderShowLabels ? (compact ? 68 : 74) : (compact ? 50 : 58);

        var scaleTf = new ScaleTransform(1, 1);
        var transTf = new TranslateTransform(0, 0);
        var tfGroup = new TransformGroup();
        tfGroup.Children.Add(scaleTf);
        tfGroup.Children.Add(transTf);

        var iconWrap = new Border
        {
            Width = iconSz + 10,
            Height = iconSz + 10,
            CornerRadius = new CornerRadius(13),
            Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 85)),
            BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Colors.White, 28)),
            BorderThickness = new Thickness(1),
            RenderTransformOrigin = new System.Windows.Point(0.5, 0.85),
            RenderTransform = tfGroup,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center
        };

        var shellBmp = ShellIconService.GetIcon(entry.FullPath);
        if (shellBmp != null)
        {
            var img = new WpfImage
            {
                Source = shellBmp,
                Width = iconSz,
                Height = iconSz,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            iconWrap.Child = img;
        }
        else
        {
            iconWrap.Child = new TextBlock
            {
                Text = entry.IsDirectory ? "📁" : "📄",
                FontSize = iconSz * 0.62,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        // Subtle bottom hover glow dot (macOS indicator)
        var dot = new Border
        {
            Width = 5, Height = 5, CornerRadius = new CornerRadius(99),
            Background = Theme.AccentABrush,
            Opacity = 0,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Margin = new Thickness(0, 3, 0, 0)
        };

        var sp = new StackPanel
        {
            Width = tileW,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center
        };
        sp.Children.Add(iconWrap);

        if (Cfg.FolderShowLabels)
        {
            string lbl = entry.DisplayName.Length > 11 ? entry.DisplayName[..10] + "…" : entry.DisplayName;
            sp.Children.Add(new TextBlock
            {
                Text = lbl,
                FontSize = 10,
                FontWeight = FontWeights.Medium,
                Foreground = Theme.TextPrimaryBrush,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0)
            });
        }
        sp.Children.Add(dot);

        var btn = new WpfButton
        {
            Content = sp,
            Margin = new Thickness(2, 0, 2, 0),
            Padding = new Thickness(2, 2, 2, 2),
            Background = WpfBrushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = $"{entry.Name}\nTipo: {entry.CategoryLabel} ({entry.Extension})"
        };
        ApplyCleanTemplate(btn);

        // macOS smooth spring magnification on hover
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(130);
        btn.MouseEnter += (_, _) =>
        {
            scaleTf.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.26, dur) { EasingFunction = ease });
            scaleTf.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.26, dur) { EasingFunction = ease });
            transTf.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-6, dur) { EasingFunction = ease });
            dot.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, dur));
            iconWrap.BorderBrush = Theme.AccentABrush;
            iconWrap.Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.AccentA, 48));
            iconWrap.Effect = new DropShadowEffect { Color = Theme.AccentA, BlurRadius = 14, ShadowDepth = 0, Opacity = 0.55 };
        };
        btn.MouseLeave += (_, _) =>
        {
            scaleTf.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease });
            scaleTf.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease });
            transTf.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, dur) { EasingFunction = ease });
            dot.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, dur));
            iconWrap.BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Colors.White, 28));
            iconWrap.Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 85));
            iconWrap.Effect = null;
        };

        string fullPath = entry.FullPath;
        btn.Click += (_, _) => TryOpen(fullPath);

        // Per-icon context menu
        var cm = new ContextMenu();
        var mOpen = new MenuItem { Header = $"Abrir {entry.DisplayName}" };
        mOpen.Click += (_, _) => TryOpen(fullPath);
        var mReveal = new MenuItem { Header = "Mostrar no Explorer" };
        mReveal.Click += (_, _) =>
        {
            try { Process.Start("explorer.exe", $"/select,\"{fullPath}\""); } catch { }
        };
        var mCopy = new MenuItem { Header = "Copiar caminho" };
        mCopy.Click += (_, _) => { try { System.Windows.Clipboard.SetText(fullPath); } catch { } };
        cm.Items.Add(mOpen);
        cm.Items.Add(mReveal);
        cm.Items.Add(mCopy);
        btn.ContextMenu = cm;

        return btn;
    }

    // ==================== DOCK HELPERS ====================
    private UIElement MakeDockDivider(string nextGroupLabel)
    {
        var sp = new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 6, 8)
        };
        sp.Children.Add(new Border
        {
            Width = 1.5,
            Height = 36,
            CornerRadius = new CornerRadius(1),
            Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 180)),
            Margin = new Thickness(0, 0, 8, 0)
        });
        sp.Children.Add(MakeDockGroupBadge(nextGroupLabel));
        return sp;
    }

    private UIElement MakeDockGroupBadge(string label)
    {
        string shortLbl = label.Split(' ')[0].ToUpperInvariant();
        if (shortLbl.Length > 7) shortLbl = shortLbl[..7];
        return new Border
        {
            Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.AccentA, 32)),
            BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Theme.AccentA, 95)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(5, 3, 5, 3),
            Margin = new Thickness(0, 0, 5, 10),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = shortLbl,
                FontSize = 8.5,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.AccentABrush
            }
        };
    }

    private WpfButton MakeFilterPill(string key, string label, int count)
    {
        bool active = _expandedGroup == key;
        var btn = new WpfButton
        {
            Content = $"{label} · {count}",
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 0, 5, 5),
            FontSize = 10.5,
            FontWeight = active ? FontWeights.Bold : FontWeights.Medium,
            Background = active ? Theme.AccentGradient() : new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 130)),
            Foreground = active ? Theme.OnAccentBrush : Theme.TextPrimaryBrush,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        ApplyRoundedTemplate(btn, 99, active ? Theme.AccentA : Theme.Border, 1);
        btn.Click += (_, _) =>
        {
            _expandedGroup = active ? null : key;
            RebuildContent();
        };
        return btn;
    }

    private WpfButton MakeScrollChevron(string glyph, Action onClick)
    {
        var btn = new WpfButton
        {
            Content = glyph,
            Width = 22, Height = 44,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 2, 6),
            FontSize = 18, FontWeight = FontWeights.Bold,
            Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 125)),
            Foreground = Theme.TextPrimaryBrush,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        ApplyRoundedTemplate(btn, 10, Theme.Border, 1);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private WpfButton MakeMiniIconBtn(string glyph, string tip, Action onClick, bool wide = false)
    {
        var btn = new WpfButton
        {
            Content = glyph,
            MinWidth = wide ? 36 : 24,
            Height = 22,
            Padding = new Thickness(5, 0, 5, 0),
            Margin = new Thickness(4, 0, 0, 0),
            FontSize = wide ? 9.5 : 11.5,
            FontWeight = FontWeights.Bold,
            ToolTip = tip,
            Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 95)),
            Foreground = Theme.TextPrimaryBrush,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        ApplyRoundedTemplate(btn, 7);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static void OnHorizontalWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is ScrollViewer sv)
        {
            sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta * 0.85);
            e.Handled = true;
        }
    }

    private static void SmoothScrollBy(ScrollViewer sv, double delta)
    {
        double target = Math.Clamp(sv.HorizontalOffset + delta, 0, sv.ScrollableWidth);
        sv.ScrollToHorizontalOffset(target);
    }

    private static void ApplyCleanTemplate(WpfButton btn)
    {
        var tpl = new ControlTemplate(typeof(WpfButton));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        tpl.VisualTree = cp;
        btn.Template = tpl;
    }

    private static void ApplyRoundedTemplate(WpfButton btn, double radius, WpfColor? border = null, double borderW = 0)
    {
        var tpl = new ControlTemplate(typeof(WpfButton));
        var fe = new FrameworkElementFactory(typeof(Border));
        fe.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        fe.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        fe.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
        if (border.HasValue && borderW > 0)
        {
            fe.SetValue(Border.BorderBrushProperty, new SolidColorBrush(border.Value));
            fe.SetValue(Border.BorderThicknessProperty, new Thickness(borderW));
        }
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        fe.AppendChild(cp);
        tpl.VisualTree = fe;
        btn.Template = tpl;
    }

    private void ToggleFullWidth()
    {
        double maxW = MaxScreenDockWidth(Cfg.FolderScale);
        bool isFull = Cfg.FolderDockWidth >= maxW - 40;
        if (isFull)
        {
            Cfg.FolderDockWidth = Math.Clamp(_preFullWidth, 420, maxW - 100);
            Cfg.FolderX = _preFullX;
        }
        else
        {
            _preFullWidth = Cfg.FolderDockWidth;
            _preFullX = Cfg.FolderX;
            Cfg.FolderDockWidth = maxW;
            Cfg.FolderX = 0.0;
        }
        Cfg.Save();
        RebuildContent();
        PositionFromFraction();
    }

    private UIElement WrapWithResizeHandles(UIElement inner)
    {
        var grid = new Grid();
        grid.Children.Add(inner);

        Border MakeHandle(bool isLeft)
        {
            var pill = new Border
            {
                Width = 3, Height = 34, CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.TextMuted, 90)),
                HorizontalAlignment = isLeft ? System.Windows.HorizontalAlignment.Left : System.Windows.HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            var grip = new Border
            {
                Width = 10,
                Background = WpfBrushes.Transparent,
                HorizontalAlignment = isLeft ? System.Windows.HorizontalAlignment.Left : System.Windows.HorizontalAlignment.Right,
                Margin = isLeft ? new Thickness(-12, 0, 0, 0) : new Thickness(0, 0, -12, 0),
                Cursor = System.Windows.Input.Cursors.SizeWE,
                ToolTip = "Arraste para redimensionar a largura da barra",
                Child = pill
            };
            grip.MouseEnter += (_, _) => pill.Background = Theme.AccentABrush;
            grip.MouseLeave += (_, _) => pill.Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.TextMuted, 90));

            grip.MouseLeftButtonDown += (s, e) =>
            {
                _resizingEdge = true;
                _resizingLeft = isLeft;
                _resizeStartScreenX = PointToScreen(e.GetPosition(this)).X;
                _resizeStartWidth = Cfg.FolderDockWidth;
                _resizeStartLeft = Left;
                grip.CaptureMouse();
                e.Handled = true;
            };
            grip.MouseMove += (s, e) =>
            {
                if (!_resizingEdge) return;
                double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
                double dx = (PointToScreen(e.GetPosition(this)).X - _resizeStartScreenX) / dpi;
                double sc = Math.Clamp(Cfg.FolderScale, 0.55, 2.2);
                double maxW = MaxScreenDockWidth(sc);
                double newW = _resizingLeft ? _resizeStartWidth - dx / sc : _resizeStartWidth + dx / sc;
                newW = Math.Clamp(newW, 380, maxW);

                if (Math.Abs(newW - Cfg.FolderDockWidth) >= 6)
                {
                    double appliedDeltaPx = (newW - _resizeStartWidth) * sc;
                    Cfg.FolderDockWidth = Math.Round(newW);
                    if (_resizingLeft)
                    {
                        var wa = SystemParameters.WorkArea;
                        Left = Math.Max(wa.Left, _resizeStartLeft - appliedDeltaPx);
                        Cfg.FolderX = Math.Clamp((Left - wa.Left) / Math.Max(1, wa.Width), 0, 0.94);
                    }
                    if (inner is FrameworkElement fe) fe.Width = Cfg.FolderDockWidth;
                }
                e.Handled = true;
            };
            grip.MouseLeftButtonUp += (s, e) =>
            {
                if (!_resizingEdge) return;
                _resizingEdge = false;
                grip.ReleaseMouseCapture();
                Cfg.Save();
                e.Handled = true;
            };
            return grip;
        }

        grid.Children.Add(MakeHandle(isLeft: true));
        grid.Children.Add(MakeHandle(isLeft: false));
        return grid;
    }

    private static void TryOpen(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch { }
    }
}
