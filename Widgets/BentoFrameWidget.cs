using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Velora.Core;
using Velora.Services;
using Velora.UI;
using WpfBrush = System.Windows.Media.Brush;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfButton = System.Windows.Controls.Button;
using WpfColor = System.Windows.Media.Color;
using WpfImage = System.Windows.Controls.Image;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace Velora.Widgets;

/// <summary>
/// Unified Bento Frame &amp; Edge AppBar Shell: mounts Taskbar (Start, Running/Pinned Apps, System Tray),
/// Grouped Desktop Files (real icons + horizontal/vertical scroll), and all Widgets (Clock, Weather, System,
/// Spotify/Media Player, Calendar, Notes) inside ONE frame with clean divisions.
/// Supports Top/Bottom thin expanded strip, Left/Right vertical docked panel (reserving real Windows AppBar
/// work area so maximized windows NEVER cover it), or Floating Bento Grid.
/// </summary>
public sealed class BentoFrameWidget : WidgetShellWindow
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private readonly SysMonitorService _sysMon;
    private readonly WeatherService _weather;
    private readonly MediaRadioService _media;
    private readonly SystemMediaSessionService _sysMedia;

    private bool _editMode;
    private DateTime _calMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private string? _expandedFileGroup;
    private readonly List<Popup> _fileStackPopups = new();
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly DispatcherTimer _fsDebounce;
    private string _watchedDir = "";

    // Live-updated controls
    private TextBlock? _clockTime;
    private TextBlock? _clockTimeSub;
    private TextBlock? _clockDate;
    private TextBlock? _sysCompactTxt;
    private bool _sysBarsVertical;
    private readonly Dictionary<string, (TextBlock Val, Border Bar)> _sysBars = new();
    private TextBlock? _playerBadge;
    private TextBlock? _playerTitle;
    private TextBlock? _playerSub;
    private WpfButton? _playerPlayBtn;
    private ImageBrush? _playerCoverBrush;
    private Border? _playerProgTrack;
    private Border? _playerProgFill;
    private RotateTransform? _vinylRot;
    private double _vinylAngle;

    // Live taskbar & tray controls
    private System.Windows.Controls.Panel? _runningAppsPanel;
    private StackPanel? _trayInlinePanel;
    private WpfButton? _trayChevronBtn;
    private WpfButton? _netBtn;
    private WpfButton? _volBtn;
    private WpfButton? _batBtn;
    private Popup? _trayPopup;
    private WrapPanel? _trayPopupGrid;
    private TextBlock? _trayPopupHdr;
    private Popup? _calPopup;
    private Popup? _notesPopup;
    private WpfButton? _calPopBtn;
    private WpfButton? _notesPopBtn;

    private string _lastWindowSig = "";
    private string _lastTraySig = "";
    private List<TrayAppItem> _trayApps = new();
    private int _tickCount;

    // Floating right-edge resize
    private bool _resizing;
    private double _resizeStartX;
    private double _resizeStartW;

    public Action? OpenHubAction { get; set; }

    private string DockEdge => (Cfg.FrameDockEdge ?? "top").ToLowerInvariant();
    private bool IsEdgeDocked => DockEdge is "top" or "bottom" or "left" or "right";
    private bool IsHorizontalEdge => DockEdge is "top" or "bottom";
    private bool IsVerticalEdge => DockEdge is "left" or "right";
    protected override bool AllowDragMove => !IsEdgeDocked;

    public BentoFrameWidget(
        AppConfig cfg,
        ThemePalette theme,
        SysMonitorService sysMon,
        WeatherService weather,
        MediaRadioService media,
        SystemMediaSessionService sysMedia) : base(cfg, theme)
    {
        _sysMon = sysMon;
        _weather = weather;
        _media = media;
        _sysMedia = sysMedia;

        _fsDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _fsDebounce.Tick += (_, _) =>
        {
            _fsDebounce.Stop();
            ShellIconService.ClearCache();
            if (IsVisible) RebuildContent();
        };

        _weather.Updated += _ => Dispatcher.Invoke(() => { if (IsVisible) RebuildContent(); });
        NotesStore.Changed += () => Dispatcher.Invoke(() => { if (IsVisible) RebuildContent(); });
        _media.StateChanged += () => Dispatcher.Invoke(SyncPlayerCell);
        _sysMedia.Changed += () => Dispatcher.Invoke(SyncPlayerCell);
        NativeTrayHostService.IconsChanged += () => Dispatcher.BeginInvoke(() => { if (IsVisible) RefreshTrayAppsAsync(force: true); });
        NativeTrayHostService.IconsChanged += () => Dispatcher.BeginInvoke(() => { if (IsVisible) RefreshTrayAppsAsync(force: true); });
        Closed += (_, _) =>
        {
            AppBarService.Unregister(this);
            DisposeWatchers();
        };

        ApplyConfig(theme);
    }

    protected override (double X, double Y) GetPositionFraction() => (Cfg.FrameX, Cfg.FrameY);
    protected override void SetPositionFraction(double x, double y) { Cfg.FrameX = x; Cfg.FrameY = y; }
    protected override double GetWidgetScale() => IsEdgeDocked ? 1.0 : Cfg.FrameScale;
    protected override bool IsWidgetEnabled() => Cfg.FrameModeEnabled;
    protected override void SetWidgetEnabled(bool enabled) => Cfg.FrameModeEnabled = enabled;

    public override void ApplyConfig(ThemePalette theme)
    {
        Theme = theme;

        if (!Cfg.FrameModeEnabled)
        {
            AppBarService.Unregister(this);
            if (IsVisible) Hide();
            return;
        }

        if (IsEdgeDocked)
        {
            OuterBorder.Padding = new Thickness(0);
            ScaleTf.ScaleX = 1.0;
            ScaleTf.ScaleY = 1.0;
            Topmost = true;
            ApplySurfaceChrome();
            CardBorder.Effect = null; // Clean flush edge without drop-shadow bleed into maximized windows

            if (!IsVisible) Show();
            RebuildContent();

            double thickness = IsHorizontalEdge
                ? Math.Clamp(Cfg.FrameBarHeight, 46, 98)
                : Math.Clamp(Cfg.FrameSideWidth, 185, 520);

            if (Cfg.FrameReserveWorkArea)
            {
                AppBarService.ApplyEdge(this, DockEdge, thickness);
            }
            else
            {
                AppBarService.Unregister(this);
                PositionEdgeWithoutReserve(thickness);
            }
            Win32Interop.SetTopmost(this, true);
        }
        else
        {
            AppBarService.Unregister(this);
            OuterBorder.Padding = new Thickness(14);
            SizeToContent = SizeToContent.WidthAndHeight;
            ClearValue(WidthProperty);
            ClearValue(HeightProperty);
            base.ApplyConfig(theme);
        }
    }

    private void PositionEdgeWithoutReserve(double thickness)
    {
        SizeToContent = SizeToContent.Manual;
        double sw = SystemParameters.PrimaryScreenWidth;
        double sh = SystemParameters.PrimaryScreenHeight;
        switch (DockEdge)
        {
            case "top":    Left = 0; Top = 0; Width = sw; Height = thickness; break;
            case "bottom": Left = 0; Top = sh - thickness; Width = sw; Height = thickness; break;
            case "left":   Left = 0; Top = 0; Width = thickness; Height = sh; break;
            case "right":  Left = sw - thickness; Top = 0; Width = thickness; Height = sh; break;
        }
    }

    private bool IsSlotEnabled(string id) => id switch
    {
        "taskbar" => Cfg.FrameIncludeTaskbar,
        "files" => Cfg.FrameIncludeFiles,
        "clock" => Cfg.ClockEnabled,
        "weather" => Cfg.WeatherEnabled,
        "system" => Cfg.SysEnabled,
        "player" => Cfg.PlayerEnabled,
        "calendar" => Cfg.CalendarEnabled,
        "notes" => Cfg.NotesEnabled,
        _ => false
    };

    private static string SlotName(string id) => id switch
    {
        "taskbar" => "Tarefas",
        "files" => "Arquivos",
        "clock" => "Relógio",
        "weather" => "Clima",
        "system" => "Sistema",
        "player" => "Player",
        "calendar" => "Calendário",
        "notes" => "Notas",
        _ => id
    };

    private string EffectiveFilesDir =>
        string.IsNullOrWhiteSpace(Cfg.FolderPath) || !Directory.Exists(Cfg.FolderPath)
            ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            : Cfg.FolderPath;

    private void EnsureWatchers()
    {
        if (!Cfg.FrameIncludeFiles) { DisposeWatchers(); return; }
        string dir = EffectiveFilesDir;
        if (string.Equals(_watchedDir, dir, StringComparison.OrdinalIgnoreCase) && _watchers.Count > 0) return;

        DisposeWatchers();
        _watchedDir = dir;
        try
        {
            var fsw = new FileSystemWatcher(dir)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
                IncludeSubdirectories = false,
                EnableRaisingEvents = true
            };
            void Trig(object? s, FileSystemEventArgs e) => Dispatcher.BeginInvoke(() => { _fsDebounce.Stop(); _fsDebounce.Start(); });
            fsw.Created += Trig; fsw.Deleted += Trig; fsw.Renamed += (s, e) => Trig(s, e);
            _watchers.Add(fsw);
        }
        catch { }
    }

    private void DisposeWatchers()
    {
        foreach (var w in _watchers) { try { w.EnableRaisingEvents = false; w.Dispose(); } catch { } }
        _watchers.Clear();
    }

    private sealed record FileGroup(string Key, string Label, int Order, List<DesktopEntry> Items);

    private List<FileGroup> LoadFileGroups(out List<DesktopEntry> all)
    {
        all = ShellIconService.ScanDirectory(EffectiveFilesDir, Cfg.FolderIncludePublicDesktop);
        string mode = (Cfg.FolderGroupBy ?? "category").ToLowerInvariant();
        if (mode == "none") return new List<FileGroup> { new("all", "Todos", 0, all) };
        if (mode == "extension")
        {
            return all.GroupBy(e => e.Extension, StringComparer.OrdinalIgnoreCase)
                .Select(g => new FileGroup(g.Key.ToLowerInvariant(), g.Key == "pasta" ? "Pastas" : g.Key.ToUpperInvariant(),
                    g.Key is ".exe" or ".lnk" ? 0 : g.Key == "pasta" ? 1 : g.Key == ".pdf" ? 2 : 10,
                    g.OrderBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase).ToList()))
                .OrderBy(g => g.Order).ThenByDescending(g => g.Items.Count).ToList();
        }
        return all.GroupBy(e => e.CategoryKey)
            .Select(g => new FileGroup(g.Key, g.First().CategoryLabel, g.First().CategoryOrder,
                g.OrderBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase).ToList()))
            .OrderBy(g => g.Order).ToList();
    }

    protected override void RebuildContent()
    {
        EnsureWatchers();
        _clockTime = null; _clockTimeSub = null; _clockDate = null; _sysCompactTxt = null;
        _sysBarsVertical = false;
        _sysBars.Clear();
        _playerBadge = null; _playerTitle = null; _playerSub = null;
        _playerPlayBtn = null; _playerCoverBrush = null;
        _playerProgTrack = null; _playerProgFill = null; _vinylRot = null;
        _runningAppsPanel = null; _trayInlinePanel = null; _trayChevronBtn = null;
        _netBtn = null; _volBtn = null; _batBtn = null;
        _trayPopup = null; _calPopup = null; _notesPopup = null;
        _calPopBtn = null; _notesPopBtn = null;
        foreach (var p in _fileStackPopups) p.IsOpen = false;
        _fileStackPopups.Clear();
        _lastWindowSig = "";
        _lastTraySig = "";

        if (IsHorizontalEdge)
            ContentHost.Child = BuildSlimHorizontalEdgeBar();
        else if (IsVerticalEdge)
            ContentHost.Child = BuildVerticalEdgePanel();
        else
            ContentHost.Child = BuildFloatingBentoGrid();

        Tick();
        SyncPlayerCell();
        RefreshRunningApps();
        RefreshTrayAppsAsync(force: true);
        UpdateTraySystemIcons();
    }

    // =========================================================================
    // MODE A: SLIM EXPANDED HORIZONTAL BAR (TOP / BOTTOM APPBAR)
    // Symmetrical 3-Zone Grid (1* Left | Auto Immutable Centered Taskbar | 1* Right)
    // =========================================================================
    private UIElement BuildSlimHorizontalEdgeBar()
    {
        CardBorder.CornerRadius = DockEdge == "top" ? new CornerRadius(0, 0, 14, 14) : new CornerRadius(14, 14, 0, 0);
        CardBorder.Padding = new Thickness(8, 4, 8, 4);
        CardBorder.BorderThickness = DockEdge == "top" ? new Thickness(0, 0, 0, 1.2) : new Thickness(0, 1.2, 0, 0);

        var barGrid = new Grid { VerticalAlignment = VerticalAlignment.Stretch };
        int tbIdx = Cfg.FrameSlots.FindIndex(s => s.Id == "taskbar");
        if (tbIdx < 0) tbIdx = Cfg.FrameSlots.Count / 2;

        // Partition active non-taskbar widgets strictly by their position relative to the immutable center "taskbar"
        var leftItems = new List<(string Id, UIElement El, bool Expand)>();
        var rightItems = new List<(string Id, UIElement El, bool Expand)>();

        for (int i = 0; i < Cfg.FrameSlots.Count; i++)
        {
            var slot = Cfg.FrameSlots[i];
            if (slot.Id == "taskbar" || !IsSlotEnabled(slot.Id)) continue;

            UIElement? el = slot.Id switch
            {
                "files" => BuildSlimFilesSection(),
                "player" => BuildSlimPlayerSection(),
                "weather" => BuildSlimWeatherSection(),
                "system" => BuildSlimSystemSection(),
                "calendar" => BuildSlimCalendarButton(),
                "notes" => BuildSlimNotesButton(),
                "clock" => BuildSlimClockSection(),
                _ => null
            };
            if (el == null) continue;

            bool isLeft = i < tbIdx;
            if (isLeft) leftItems.Add((slot.Id, el, slot.Id == "files"));
            else rightItems.Add((slot.Id, el, slot.Id == "files"));
        }

        // Build Left Wing Grid (aligned left, files expands cleanly if placed on left)
        var leftGrid = new Grid { VerticalAlignment = VerticalAlignment.Stretch, HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch };
        int lCol = 0;
        for (int i = 0; i < leftItems.Count; i++)
        {
            var (id, el, expand) = leftItems[i];
            if (i > 0)
            {
                leftGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var d = MakeVerticalDivider();
                Grid.SetColumn(d, lCol++);
                leftGrid.Children.Add(d);
            }
            leftGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = expand ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            var wrap = WrapSlimCompartment(id, el);
            Grid.SetColumn(wrap, lCol++);
            leftGrid.Children.Add(wrap);
        }

        // Build Right Wing Grid (aligned right, files expands cleanly if placed on right, System Tray pinned at far right)
        var rightGrid = new Grid { VerticalAlignment = VerticalAlignment.Stretch, HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch };
        bool rightHasExpand = rightItems.Any(x => x.Expand);
        int rCol = 0;
        if (!rightHasExpand)
        {
            // Push right-side items cleanly to the right edge
            rightGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rCol++;
        }
        for (int i = 0; i < rightItems.Count; i++)
        {
            var (id, el, expand) = rightItems[i];
            if (i > 0)
            {
                rightGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var d = MakeVerticalDivider();
                Grid.SetColumn(d, rCol++);
                rightGrid.Children.Add(d);
            }
            rightGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = expand ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            var wrap = WrapSlimCompartment(id, el);
            Grid.SetColumn(wrap, rCol++);
            rightGrid.Children.Add(wrap);
        }
        if (rightItems.Count > 0)
        {
            rightGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var d = MakeVerticalDivider();
            Grid.SetColumn(d, rCol++);
            rightGrid.Children.Add(d);
        }
        rightGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var trayWrap = WrapSlimCompartment("right_tray", BuildSlimTrayAndControlsSection());
        Grid.SetColumn(trayWrap, rCol);
        rightGrid.Children.Add(trayWrap);

        // Symmetrical 3-Zone Bar: Left (1*) | Immutable Center Taskbar (Auto) | Right (1*)
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        leftGrid.Margin = new Thickness(0, 0, 8, 0);
        Grid.SetColumn(leftGrid, 0);
        barGrid.Children.Add(leftGrid);

        if (Cfg.FrameIncludeTaskbar)
        {
            var centerWrap = WrapSlimCompartment("taskbar", BuildSlimTaskbarSection());
            centerWrap.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
            centerWrap.Margin = new Thickness(6, 0, 6, 0);
            Grid.SetColumn(centerWrap, 1);
            barGrid.Children.Add(centerWrap);
        }

        rightGrid.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(rightGrid, 2);
        barGrid.Children.Add(rightGrid);

        return barGrid;
    }

    private Border WrapSlimCompartment(string id, UIElement inner)
    {
        string divStyle = (Cfg.FrameDividerStyle ?? "cards").ToLowerInvariant();
        string surf = (Cfg.SurfaceStyle ?? "glass").ToLowerInvariant();
        bool showCard = divStyle == "cards" && surf != "minimal";

        WpfBrush bg = WpfBrushes.Transparent;
        WpfBrush borderBr = WpfBrushes.Transparent;
        double bw = 0;

        if (showCard)
        {
            if (surf == "neon")
            {
                bg = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 145));
                borderBr = new SolidColorBrush(ThemePalette.WithAlpha(Theme.AccentA, 155));
                bw = 1.1;
            }
            else if (surf == "solid")
            {
                bg = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Surface, 235));
                borderBr = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 185));
                bw = 1;
            }
            else
            {
                bg = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 108));
                borderBr = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 95));
                bw = 1;
            }
        }

        var b = new Border
        {
            VerticalAlignment = VerticalAlignment.Stretch,
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(1, 0, 1, 0),
            CornerRadius = new CornerRadius(11),
            Background = bg,
            BorderBrush = borderBr,
            BorderThickness = new Thickness(bw)
        };

        if (_editMode && id is not ("right_tray" or "taskbar"))
        {
            var dp = new DockPanel();
            var arrows = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
            arrows.Children.Add(MakeTinyBtn("‹", $"Mover {SlotName(id)} para esquerda", () => MoveSlot(id, -1)));
            arrows.Children.Add(MakeTinyBtn("›", $"Mover {SlotName(id)} para direita", () => MoveSlot(id, +1)));
            dp.Children.Add(arrows);
            dp.Children.Add(inner);
            b.Child = dp;
            b.BorderBrush = Theme.AccentABrush;
            b.BorderThickness = new Thickness(1.2);
        }
        else
        {
            b.Child = inner;
            if (_editMode && id == "taskbar")
            {
                b.BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Theme.AccentA, 140));
                b.BorderThickness = new Thickness(1.2);
                b.ToolTip = "TaskBar fixada no centro (imutável)";
            }
        }
        return b;
    }

    private UIElement BuildSlimTaskbarSection()
    {
        // Always 100% visible, centered, with Apple macOS Dock Gaussian wave magnification (no clipped ScrollViewer!)
        var row = new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center
        };
        row.Children.Add(MakeSquareBtn("⊞", "Menu Iniciar (Win)", TaskbarStylerService.ToggleStartMenu, accent: true, sz: 34));
        row.Children.Add(MakeSquareBtn("V", "Abrir Velora Hub", () => OpenHubAction?.Invoke(), accent: false, sz: 34));
        row.Children.Add(MakeVerticalDivider());

        var appsPanel = new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Margin = new Thickness(4, 2, 4, 2)
        };
        _ = new AppleDockAnimator(appsPanel, maxScale: 1.36, liftPx: 6.0, sigmaPx: 54.0, liftDownward: DockEdge == "top");
        _runningAppsPanel = appsPanel;
        row.Children.Add(appsPanel);
        return row;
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

    private UIElement BuildSlimFilesSection()
    {
        var groups = LoadFileGroups(out var all);

        var dp = new DockPanel { VerticalAlignment = VerticalAlignment.Center };

        // Right: CAT / .EXT switch + scroll chevrons
        var scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalAlignment = VerticalAlignment.Center
        };
        scroller.PreviewMouseWheel += OnHorizontalWheel;

        var rightTools = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
        DockPanel.SetDock(rightTools, Dock.Right);
        rightTools.Children.Add(MakeTinyBtn(Cfg.FolderGroupBy == "extension" ? ".EXT" : "CAT", "Alternar agrupamento: Categoria / Extensão (.exe, .pdf)", () =>
        {
            Cfg.FolderGroupBy = Cfg.FolderGroupBy == "category" ? "extension" : "category";
            _expandedFileGroup = null;
            Cfg.Save();
            RebuildContent();
        }));
        rightTools.Children.Add(MakeTinyBtn("‹", "Rolar esquerda", () => scroller.ScrollToHorizontalOffset(Math.Max(0, scroller.HorizontalOffset - 160))));
        rightTools.Children.Add(MakeTinyBtn("›", "Rolar direita", () => scroller.ScrollToHorizontalOffset(Math.Min(scroller.ScrollableWidth, scroller.HorizontalOffset + 160))));
        dp.Children.Add(rightTools);

        // Clean horizontal list of Category Stacks (Icon + Description + Count); click expands popup with ALL files!
        var ribbon = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        if (groups.Count == 0)
        {
            ribbon.Children.Add(new TextBlock { Text = "📁 Desktop vazio", FontSize = 11, Foreground = Theme.TextMutedBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) });
        }
        else
        {
            foreach (var g in groups)
            {
                string glyph = CategoryGlyph(g.Key);
                string shortName = ShortCategoryName(g.Key, g.Label);
                var stackBtn = MakeFileStackChip(glyph, shortName, g.Items.Count);
                var popup = BuildFileStackPopup(stackBtn, glyph, shortName, g.Items);
                _fileStackPopups.Add(popup);

                stackBtn.Click += (_, _) =>
                {
                    bool wasOpen = popup.IsOpen;
                    foreach (var p in _fileStackPopups) p.IsOpen = false;
                    if (!wasOpen)
                    {
                        popup.Placement = DockEdge == "bottom" ? PlacementMode.Top : PlacementMode.Bottom;
                        popup.VerticalOffset = DockEdge == "bottom" ? -8 : 8;
                        popup.IsOpen = true;
                    }
                };
                ribbon.Children.Add(stackBtn);
            }
        }

        scroller.Content = ribbon;
        dp.Children.Add(scroller);
        return dp;
    }

    private WpfButton MakeFileStackChip(string glyph, string name, int count)
    {
        var row = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new TextBlock { Text = glyph, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
        row.Children.Add(new TextBlock { Text = name, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextPrimaryBrush, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new Border
        {
            Margin = new Thickness(6, 0, 0, 0),
            Padding = new Thickness(5, 1, 5, 1),
            CornerRadius = new CornerRadius(99),
            Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.AccentA, 42)),
            Child = new TextBlock { Text = count.ToString(), FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush }
        });

        var btn = new WpfButton
        {
            Content = row,
            Height = 32,
            Padding = new Thickness(9, 0, 9, 0),
            Margin = new Thickness(2.5, 0, 2.5, 0),
            Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Surface, 155)),
            Foreground = Theme.TextPrimaryBrush,
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = $"{name} ({count} itens) — clique para expandir"
        };
        ApplyRoundedTpl(btn, 10, Theme.Border, 1);
        btn.MouseEnter += (_, _) => btn.Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.AccentA, 55));
        btn.MouseLeave += (_, _) => btn.Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Surface, 155));
        return btn;
    }

    private Popup BuildFileStackPopup(UIElement anchor, string glyph, string title, List<DesktopEntry> items)
    {
        var root = new StackPanel();
        var hdr = new DockPanel { Margin = new Thickness(2, 0, 2, 8) };
        var openFolderBtn = MakeTinyBtn("↗ Pasta", "Abrir pasta no Explorer", () =>
        {
            try { Process.Start(new ProcessStartInfo(EffectiveFilesDir) { UseShellExecute = true }); } catch { }
        });
        DockPanel.SetDock(openFolderBtn, Dock.Right);
        hdr.Children.Add(openFolderBtn);
        hdr.Children.Add(new TextBlock
        {
            Text = $"{glyph}  {title.ToUpperInvariant()} ({items.Count})",
            FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush,
            VerticalAlignment = VerticalAlignment.Center
        });
        root.Children.Add(hdr);

        int cols = Math.Clamp(items.Count, 2, 5);
        var scroll = new ScrollViewer
        {
            MaxHeight = 360,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var grid = new UniformGrid { Columns = cols };
        Popup? popupRef = null;
        foreach (var entry in items)
            grid.Children.Add(MakePopupFileTile(entry, () => { if (popupRef != null) popupRef.IsOpen = false; }));
        scroll.Content = grid;
        root.Children.Add(scroll);

        popupRef = MakeGlassPopup(anchor, root, Math.Clamp(cols * 82 + 28, 220, 460));
        return popupRef;
    }

    private UIElement MakePopupFileTile(DesktopEntry entry, Action onLaunched)
    {
        var bmp = ShellIconService.GetIcon(entry.FullPath);
        var wrap = new Border
        {
            Width = 42, Height = 42, CornerRadius = new CornerRadius(11),
            Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 115)),
            BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Colors.White, 28)),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center
        };
        if (bmp != null)
        {
            var img = new WpfImage { Source = bmp, Width = 30, Height = 30, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            wrap.Child = img;
        }
        else wrap.Child = new TextBlock { Text = entry.IsDirectory ? "📁" : "📄", FontSize = 20, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

        var sp = new StackPanel { Width = 72, Margin = new Thickness(2, 4, 2, 4), HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
        sp.Children.Add(wrap);
        string lbl = entry.DisplayName.Length > 11 ? entry.DisplayName[..10] + "…" : entry.DisplayName;
        sp.Children.Add(new TextBlock
        {
            Text = lbl, FontSize = 9.5, FontWeight = FontWeights.Medium,
            Foreground = Theme.TextPrimaryBrush, TextAlignment = TextAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0)
        });

        var btn = new WpfButton
        {
            Content = sp, Background = WpfBrushes.Transparent, BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = $"{entry.Name}\n{entry.CategoryLabel} ({entry.Extension})"
        };
        var tpl = new ControlTemplate(typeof(WpfButton));
        tpl.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
        btn.Template = tpl;

        btn.MouseEnter += (_, _) => { wrap.BorderBrush = Theme.AccentABrush; wrap.Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.AccentA, 55)); };
        btn.MouseLeave += (_, _) => { wrap.BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Colors.White, 28)); wrap.Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 115)); };

        string full = entry.FullPath;
        btn.Click += (_, _) =>
        {
            onLaunched();
            try { Process.Start(new ProcessStartInfo(full) { UseShellExecute = true }); } catch { }
        };

        var cm = new ContextMenu();
        var mOpen = new MenuItem { Header = $"Abrir {entry.DisplayName}" };
        mOpen.Click += (_, _) => { onLaunched(); try { Process.Start(new ProcessStartInfo(full) { UseShellExecute = true }); } catch { } };
        var mExp = new MenuItem { Header = "Mostrar no Explorer" };
        mExp.Click += (_, _) => { onLaunched(); try { Process.Start("explorer.exe", $"/select,\"{full}\""); } catch { } };
        var mCopy = new MenuItem { Header = "Copiar caminho" };
        mCopy.Click += (_, _) => { try { System.Windows.Clipboard.SetText(full); } catch { } };
        cm.Items.Add(mOpen); cm.Items.Add(mExp); cm.Items.Add(mCopy);
        btn.ContextMenu = cm;
        return btn;
    }

    private UIElement BuildSlimPlayerSection()
    {
        string style = (Cfg.PlayerStyle ?? "vinyl").ToLowerInvariant();
        bool compact = style == "compact";
        var row = new StackPanel { Width = compact ? 216 : 252, Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        if (style == "card")
        {
            // Rounded square album cover art matching Card style
            var coverBox = new Border
            {
                Width = 32, Height = 32, CornerRadius = new CornerRadius(7),
                Margin = new Thickness(0, 0, 7, 0),
                BorderBrush = Theme.AccentGradient(), BorderThickness = new Thickness(1.1),
                Background = Theme.AccentGradient()
            };
            _playerCoverBrush = new ImageBrush { Stretch = Stretch.UniformToFill };
            coverBox.Child = new Border { CornerRadius = new CornerRadius(6), Background = _playerCoverBrush };
            row.Children.Add(coverBox);
        }
        else if (!compact)
        {
            // Spinning vinyl disc matching Vinyl style
            var disc = new Grid { Width = 32, Height = 32, Margin = new Thickness(0, 0, 7, 0) };
            _vinylRot = new RotateTransform(0, 16, 16);
            disc.RenderTransform = _vinylRot;
            disc.Children.Add(new Ellipse { Width = 32, Height = 32, Fill = Theme.AccentGradient() });
            _playerCoverBrush = new ImageBrush { Stretch = Stretch.UniformToFill };
            disc.Children.Add(new Ellipse { Width = 30, Height = 30, Fill = _playerCoverBrush });
            disc.Children.Add(new Ellipse { Width = 5, Height = 5, Fill = Theme.BgBrush });
            row.Children.Add(disc);
        }

        var meta = new StackPanel { Width = compact ? 132 : 128, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        _playerTitle = new TextBlock { Text = "Player", FontSize = 11.5, FontWeight = FontWeights.Bold, Foreground = Theme.TextPrimaryBrush, TextTrimming = TextTrimming.CharacterEllipsis };
        _playerSub = new TextBlock { Text = "Spotify / Rádio", FontSize = 9.5, Foreground = Theme.TextMutedBrush, TextTrimming = TextTrimming.CharacterEllipsis };
        meta.Children.Add(_playerTitle);
        meta.Children.Add(_playerSub);
        row.Children.Add(meta);

        row.Children.Add(MakeRoundCtrl("⏮", () => { if (UsingExternal) _ = _sysMedia.PreviousAsync(); else _media.Prev(); }, false, 22));
        _playerPlayBtn = MakeRoundCtrl("▶", () => { if (UsingExternal) _ = _sysMedia.TogglePlayPauseAsync(); else _media.TogglePlayPause(); }, true, 26);
        row.Children.Add(_playerPlayBtn);
        row.Children.Add(MakeRoundCtrl("⏭", () => { if (UsingExternal) _ = _sysMedia.NextAsync(); else _media.Next(); }, false, 22));
        return row;
    }

    private UIElement BuildSlimWeatherSection()
    {
        var w = _weather.Current;
        double temp = w == null ? 0 : (Cfg.WeatherFahrenheit ? w.TempC * 9 / 5 + 32 : w.TempC);
        string unit = Cfg.WeatherFahrenheit ? "°F" : "°C";
        string style = (Cfg.WeatherStyle ?? "sky").ToLowerInvariant();
        string tip = w != null ? $"{w.City}: {w.ConditionPt}\nSensação {w.FeelsLikeC:0}°C · Umidade {w.Humidity}% · Vento {w.WindKmh:0} km/h" : "Clima";

        if (style == "line")
        {
            var line = new StackPanel { Width = 140, Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, ToolTip = tip };
            line.Children.Add(new TextBlock { Text = w?.IconGlyph ?? "⛅", FontSize = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
            line.Children.Add(new TextBlock { Text = w != null ? $"{temp:0}{unit}" : "--°", FontSize = 12.5, FontWeight = FontWeights.Bold, Foreground = Theme.TextPrimaryBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
            line.Children.Add(new TextBlock { Text = w?.City ?? "Clima", FontSize = 10, Foreground = Theme.TextMutedBrush, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 68, TextTrimming = TextTrimming.CharacterEllipsis });
            return line;
        }

        var row = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var fgMain = style == "sky" ? WpfBrushes.White : Theme.TextPrimaryBrush;
        var fgSub = style == "sky" ? new SolidColorBrush(WpfColor.FromArgb(215, 232, 240, 255)) : Theme.TextMutedBrush;

        row.Children.Add(new TextBlock { Text = w?.IconGlyph ?? "⛅", FontSize = 17, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
        var sp = new StackPanel { Width = 78, VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(new TextBlock { Text = w != null ? $"{temp:0}{unit}" : "--°", FontSize = 12.5, FontWeight = FontWeights.Bold, Foreground = style == "minimal" ? Theme.AccentABrush : fgMain });
        sp.Children.Add(new TextBlock { Text = w?.City ?? "Clima", FontSize = 9, Foreground = fgSub, Margin = new Thickness(0, -2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        row.Children.Add(sp);

        if (style == "sky")
        {
            bool day = w?.IsDay ?? (DateTime.Now.Hour is >= 6 and < 18);
            int hr = DateTime.Now.Hour;
            WpfColor c1 = !day ? WpfColor.FromArgb(215, 16, 24, 54) : (hr is >= 17 and <= 19 ? WpfColor.FromArgb(215, 192, 88, 66) : WpfColor.FromArgb(215, 28, 86, 152));
            WpfColor c2 = !day ? WpfColor.FromArgb(215, 38, 28, 76) : (hr is >= 17 and <= 19 ? WpfColor.FromArgb(215, 68, 34, 82) : WpfColor.FromArgb(215, 18, 44, 86));
            return new Border
            {
                Width = 120, Height = 36, CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 2, 7, 2),
                Background = new LinearGradientBrush(c1, c2, new System.Windows.Point(0, 0), new System.Windows.Point(1, 1)),
                BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Colors.White, 65)), BorderThickness = new Thickness(0.8),
                VerticalAlignment = VerticalAlignment.Center, ToolTip = tip, Child = row
            };
        }

        row.Width = 114;
        row.ToolTip = tip;
        return row;
    }

    private UIElement BuildSlimSystemSection()
    {
        string style = (Cfg.SysStyle ?? "line").ToLowerInvariant();

        if (style == "bars")
        {
            // Sleek vertical mini equalizer meters fitting inside the slim bar height
            _sysBarsVertical = true;
            var row = new StackPanel { Width = 152, Height = 36, Orientation = WpfOrientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            void AddCol(string key, string lbl)
            {
                var col = new StackPanel { Width = 36, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var tr = new Grid { Width = 10, Height = 20, VerticalAlignment = VerticalAlignment.Bottom };
                tr.Children.Add(new Border { Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 130)), CornerRadius = new CornerRadius(3) });
                var fl = new Border { Background = Theme.AccentGradient(), CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Bottom, Height = 4 };
                tr.Children.Add(fl);
                var val = new TextBlock { Text = lbl, FontSize = 8, FontWeight = FontWeights.Bold, Foreground = Theme.TextMutedBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 1, 0, 0) };
                col.Children.Add(tr); col.Children.Add(val);
                row.Children.Add(col);
                _sysBars[key] = (val, fl);
            }
            if (Cfg.SysShowCpu) AddCol("cpu", "CPU");
            if (Cfg.SysShowRam) AddCol("ram", "RAM");
            if (Cfg.SysShowDisk) AddCol("disk", "SSD");
            if (Cfg.SysShowPing) AddCol("ping", "PNG");
            return row;
        }

        if (style == "card")
        {
            // Compact 2-bar horizontal meter card (CPU & RAM) fitting strictly within bar height
            _sysBarsVertical = false;
            var grid = new UniformGrid { Width = 168, Height = 34, Columns = 2, VerticalAlignment = VerticalAlignment.Center };
            void AddMiniBar(string key, string lbl)
            {
                var sp = new StackPanel { Margin = new Thickness(3, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center };
                var top = new DockPanel();
                var v = new TextBlock { Text = "--", FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Theme.TextPrimaryBrush };
                DockPanel.SetDock(v, Dock.Right);
                top.Children.Add(v);
                top.Children.Add(new TextBlock { Text = lbl, FontSize = 9, Foreground = Theme.TextMutedBrush });
                sp.Children.Add(top);
                var tr = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 125)), Margin = new Thickness(0, 2, 0, 0) };
                var fl = new Border { Height = 4, Width = 6, HorizontalAlignment = System.Windows.HorizontalAlignment.Left, CornerRadius = new CornerRadius(2), Background = Theme.AccentGradient() };
                tr.Child = fl; sp.Children.Add(tr);
                grid.Children.Add(sp);
                _sysBars[key] = (v, fl);
            }
            if (Cfg.SysShowCpu) AddMiniBar("cpu", "CPU");
            if (Cfg.SysShowRam) AddMiniBar("ram", "RAM");
            if (_sysBars.Count < 2 && Cfg.SysShowDisk) AddMiniBar("disk", "SSD");
            if (_sysBars.Count < 2 && Cfg.SysShowPing) AddMiniBar("ping", "PING");
            return grid;
        }

        _sysCompactTxt = new TextBlock
        {
            Width = 168,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas, Segoe UI"),
            FontSize = 11, FontWeight = FontWeights.SemiBold,
            Foreground = Theme.TextPrimaryBrush,
            VerticalAlignment = VerticalAlignment.Center
        };
        return _sysCompactTxt;
    }

    private UIElement BuildSlimCalendarButton()
    {
        string style = (Cfg.CalendarStyle ?? "month").ToLowerInvariant();
        var today = DateTime.Today;

        if (style == "day")
        {
            // Sleek mini tear-off day badge fitting within bar height
            var badge = new Border
            {
                Width = 34, Height = 34, CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Surface, 190)),
                BorderBrush = Theme.AccentABrush, BorderThickness = new Thickness(1)
            };
            var sp = new StackPanel();
            sp.Children.Add(new Border
            {
                Background = Theme.AccentGradient(), CornerRadius = new CornerRadius(7, 7, 0, 0), Padding = new Thickness(0, 1, 0, 1),
                Child = new TextBlock { Text = today.ToString("MMM", PtBr).ToUpperInvariant()[..3], FontSize = 7.5, FontWeight = FontWeights.Bold, Foreground = Theme.OnAccentBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center }
            });
            sp.Children.Add(new TextBlock { Text = today.Day.ToString("00"), FontSize = 13, FontWeight = FontWeights.ExtraBold, Foreground = Theme.TextPrimaryBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, -1, 0, 0) });
            badge.Child = sp;

            _calPopBtn = new WpfButton { Content = badge, Background = WpfBrushes.Transparent, BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand, ToolTip = "Abrir Calendário Mensal" };
            var tpl = new ControlTemplate(typeof(WpfButton));
            tpl.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
            _calPopBtn.Template = tpl;
            _calPopBtn.Click += (_, _) =>
            {
                if (_calPopup == null) return;
                _calPopup.Placement = DockEdge == "bottom" ? PlacementMode.Top : PlacementMode.Bottom;
                _calPopup.IsOpen = !_calPopup.IsOpen;
            };
            _calPopup = MakeGlassPopup(_calPopBtn, BuildCalendarCell(), 240);
            return _calPopBtn;
        }

        string label = style == "line" ? $"{today.ToString("ddd", PtBr).ToUpperInvariant()} · {today:dd MMM}" : $"📅 {today:dd MMM}";
        _calPopBtn = MakeTinyBtn(label, "Abrir Calendário Mensal", () =>
        {
            if (_calPopup == null) return;
            _calPopup.Placement = DockEdge == "bottom" ? PlacementMode.Top : PlacementMode.Bottom;
            _calPopup.IsOpen = !_calPopup.IsOpen;
        });
        _calPopBtn.Height = 30;
        _calPopBtn.Padding = new Thickness(8, 0, 8, 0);
        _calPopup = MakeGlassPopup(_calPopBtn, BuildCalendarCell(), 240);
        return _calPopBtn;
    }

    private UIElement BuildSlimNotesButton()
    {
        int pending = NotesStore.Items.Count(i => !i.Done);
        _notesPopBtn = MakeTinyBtn($"📝 {pending}", "Abrir Notas & Tarefas", () =>
        {
            if (_notesPopup == null) return;
            _notesPopup.Placement = DockEdge == "bottom" ? PlacementMode.Top : PlacementMode.Bottom;
            _notesPopup.IsOpen = !_notesPopup.IsOpen;
        });
        _notesPopBtn.Height = 30;
        _notesPopBtn.Padding = new Thickness(8, 0, 8, 0);
        _notesPopup = MakeGlassPopup(_notesPopBtn, BuildNotesCell(), 255);
        return _notesPopBtn;
    }

    private UIElement BuildSlimClockSection()
    {
        var ff = new System.Windows.Media.FontFamily(string.IsNullOrWhiteSpace(Cfg.ClockFont) ? "Segoe UI" : Cfg.ClockFont);
        string style = (Cfg.ClockStyle ?? "grand").ToLowerInvariant();

        if (style == "split")
        {
            var row = new StackPanel { Width = 92, Height = 34, Orientation = WpfOrientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Cursor = System.Windows.Input.Cursors.Hand };
            row.MouseLeftButtonUp += (_, _) => SystemTrayService.OpenNotificationCenter();
            _clockTime = new TextBlock { FontFamily = ff, FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Theme.TextPrimaryBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
            _clockTimeSub = new TextBlock { FontFamily = ff, FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
            var p1 = new Border { Width = 34, Padding = new Thickness(4, 3, 4, 3), CornerRadius = new CornerRadius(7), Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 175)), BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 130)), BorderThickness = new Thickness(1), Child = _clockTime };
            var p2 = new Border { Width = 34, Padding = new Thickness(4, 3, 4, 3), CornerRadius = new CornerRadius(7), Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 175)), BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Theme.AccentA, 130)), BorderThickness = new Thickness(1), Child = _clockTimeSub };
            row.Children.Add(p1);
            row.Children.Add(new TextBlock { Text = ":", FontFamily = ff, FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush, Margin = new Thickness(3, 0, 3, 1), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(p2);
            return row;
        }

        if (style == "ring")
        {
            var pill = new Border
            {
                Width = 78, Height = 34, CornerRadius = new CornerRadius(99),
                BorderBrush = Theme.AccentGradient(), BorderThickness = new Thickness(1.6),
                Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 135)),
                Cursor = System.Windows.Input.Cursors.Hand, VerticalAlignment = VerticalAlignment.Center
            };
            pill.MouseLeftButtonUp += (_, _) => SystemTrayService.OpenNotificationCenter();
            _clockTime = new TextBlock { FontFamily = ff, FontSize = 13.5, FontWeight = FontWeights.Bold, Foreground = Theme.TextPrimaryBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            pill.Child = _clockTime;
            return pill;
        }

        var cb = new StackPanel { Width = Cfg.ClockShowSeconds ? 80 : 68, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 2, 0), Cursor = System.Windows.Input.Cursors.Hand };
        cb.MouseLeftButtonUp += (_, _) => SystemTrayService.OpenNotificationCenter();
        _clockTime = new TextBlock
        {
            FontFamily = ff,
            FontSize = style == "minimal" ? 14.5 : 15,
            FontWeight = style == "minimal" ? FontWeights.Light : FontWeights.Bold,
            Foreground = Theme.TextPrimaryBrush,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center
        };
        cb.Children.Add(_clockTime);
        if (Cfg.ClockShowDate)
        {
            _clockDate = new TextBlock
            {
                FontSize = 9,
                FontWeight = style == "grand" ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = style == "minimal" ? Theme.AccentABrush : Theme.TextMutedBrush,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Margin = new Thickness(0, -1, 0, 0)
            };
            cb.Children.Add(_clockDate);
        }
        return cb;
    }

    private UIElement BuildSlimTrayAndControlsSection()
    {
        var row = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        // System Tray controls
        if (Cfg.FrameIncludeTaskbar && Cfg.TaskbarWidgetShowTray)
        {
            _trayChevronBtn = MakeTrayGlyph("⌃", "Ícones da Bandeja", ToggleTrayPopup);
            row.Children.Add(_trayChevronBtn);
            _trayInlinePanel = new StackPanel { Width = 122, Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _ = new AppleDockAnimator(_trayInlinePanel, maxScale: 1.24, liftPx: 3.5, sigmaPx: 38.0, liftDownward: DockEdge == "top");
            row.Children.Add(_trayInlinePanel);

            _netBtn = MakeTrayGlyph("🌐", "Rede — Win+A", SystemTrayService.OpenQuickSettings);
            row.Children.Add(_netBtn);

            _volBtn = MakeTrayGlyph("🔊", "Volume — Clique: Mutar · Scroll: Ajustar", () => { SystemTrayService.ToggleMute(); UpdateTraySystemIcons(); });
            _volBtn.MouseWheel += (_, e) => { SystemTrayService.StepMasterVolume(e.Delta > 0 ? 0.04f : -0.04f); UpdateTraySystemIcons(); e.Handled = true; };
            _volBtn.MouseRightButtonUp += (_, e) => { SystemTrayService.OpenQuickSettings(); e.Handled = true; };
            row.Children.Add(_volBtn);

            _batBtn = MakeTrayGlyph("🔋", "Bateria", SystemTrayService.OpenQuickSettings);
            _batBtn.Visibility = Visibility.Collapsed;
            row.Children.Add(_batBtn);

            row.Children.Add(MakeTrayGlyph("🔔", "Notificações (Win+N)", SystemTrayService.OpenNotificationCenter));
            BuildTrayPopup();
        }

        // Quick Edit + Edge switch + Show Desktop
        row.Children.Add(MakeTinyBtn(_editMode ? "✓" : "✎", "Organizar ordem das divisões", () => { _editMode = !_editMode; RebuildContent(); }, _editMode));
        row.Children.Add(MakeTinyBtn("⇄", "Mudar borda (Topo / Baixo / Esquerda / Direita)", CycleDockEdge));
        row.Children.Add(MakeTrayGlyph("▭", "Mostrar Área de Trabalho (Win+D)", TaskbarStylerService.ToggleShowDesktop));
        return row;
    }

    // =========================================================================
    // MODE B: VERTICAL EDGE SIDEBAR PANEL (LEFT / RIGHT APPBAR)
    // =========================================================================
    private UIElement BuildVerticalEdgePanel()
    {
        CardBorder.CornerRadius = DockEdge == "left" ? new CornerRadius(0, 16, 16, 0) : new CornerRadius(16, 0, 0, 16);
        CardBorder.Padding = new Thickness(10, 10, 10, 10);
        CardBorder.BorderThickness = DockEdge == "left" ? new Thickness(0, 0, 1.2, 0) : new Thickness(1.2, 0, 0, 0);

        var dock = new DockPanel();

        // Top Header: Start + Hub + Edge cycle + Organize
        var topHdr = new DockPanel { Margin = new Thickness(2, 0, 2, 8) };
        DockPanel.SetDock(topHdr, Dock.Top);

        var rightHdr = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(rightHdr, Dock.Right);
        rightHdr.Children.Add(MakeTinyBtn(_editMode ? "✓" : "✎", "Reordenar divisões", () => { _editMode = !_editMode; RebuildContent(); }, _editMode));
        rightHdr.Children.Add(MakeTinyBtn("⇄", "Trocar borda (Topo / Baixo / Esquerda / Direita)", CycleDockEdge));
        topHdr.Children.Add(rightHdr);

        var leftHdr = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        leftHdr.Children.Add(MakeSquareBtn("⊞", "Menu Iniciar (Win)", TaskbarStylerService.ToggleStartMenu, accent: true, sz: 30));
        leftHdr.Children.Add(MakeSquareBtn("V", "Abrir Velora Hub", () => OpenHubAction?.Invoke(), accent: false, sz: 30));
        leftHdr.Children.Add(new TextBlock { Text = "VELORA", FontSize = 11.5, FontWeight = FontWeights.Bold, Foreground = Theme.TextMutedBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) });
        topHdr.Children.Add(leftHdr);
        dock.Children.Add(topHdr);

        // Bottom pinned System Tray Footer
        if (Cfg.FrameIncludeTaskbar && Cfg.TaskbarWidgetShowTray)
        {
            var trayFooter = new Border
            {
                Margin = new Thickness(0, 8, 0, 0),
                Padding = new Thickness(8, 6, 8, 6),
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 130)),
                BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 120)),
                BorderThickness = new Thickness(1)
            };
            DockPanel.SetDock(trayFooter, Dock.Bottom);

            var fStack = new StackPanel();
            var fRow1 = new DockPanel();
            var deskBtn = MakeTrayGlyph("▭", "Mostrar Área de Trabalho (Win+D)", TaskbarStylerService.ToggleShowDesktop);
            DockPanel.SetDock(deskBtn, Dock.Right);
            fRow1.Children.Add(deskBtn);

            var sysIcons = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _trayChevronBtn = MakeTrayGlyph("⌃", "Todos os ícones da bandeja", ToggleTrayPopup);
            sysIcons.Children.Add(_trayChevronBtn);
            _netBtn = MakeTrayGlyph("🌐", "Rede — Win+A", SystemTrayService.OpenQuickSettings);
            sysIcons.Children.Add(_netBtn);
            _volBtn = MakeTrayGlyph("🔊", "Volume — Clique: Mutar · Scroll: Ajustar", () => { SystemTrayService.ToggleMute(); UpdateTraySystemIcons(); });
            _volBtn.MouseWheel += (_, e) => { SystemTrayService.StepMasterVolume(e.Delta > 0 ? 0.04f : -0.04f); UpdateTraySystemIcons(); e.Handled = true; };
            sysIcons.Children.Add(_volBtn);
            _batBtn = MakeTrayGlyph("🔋", "Bateria", SystemTrayService.OpenQuickSettings);
            _batBtn.Visibility = Visibility.Collapsed;
            sysIcons.Children.Add(_batBtn);
            sysIcons.Children.Add(MakeTrayGlyph("🔔", "Notificações (Win+N)", SystemTrayService.OpenNotificationCenter));
            fRow1.Children.Add(sysIcons);
            fStack.Children.Add(fRow1);

            _trayInlinePanel = new StackPanel { Orientation = WpfOrientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            fStack.Children.Add(_trayInlinePanel);
            BuildTrayPopup();

            trayFooter.Child = fStack;
            dock.Children.Add(trayFooter);
        }

        // Scrollable Bento vertical stack of all enabled divisions
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var stack = new StackPanel();
        double gap = Math.Clamp(Cfg.FrameGap, 4, 18);

        foreach (var slot in Cfg.FrameSlots.Where(s => IsSlotEnabled(s.Id)))
        {
            UIElement inner = BuildBentoCell(slot.Id, wide: false);
            var cell = WrapVerticalCell(slot, inner, gap);
            stack.Children.Add(cell);
        }

        scroll.Content = stack;
        dock.Children.Add(scroll);
        return dock;
    }

    private Border WrapVerticalCell(FrameSlotItem slot, UIElement inner, double gap)
    {
        string divStyle = (Cfg.FrameDividerStyle ?? "cards").ToLowerInvariant();
        var cell = new Border
        {
            Margin = new Thickness(0, 0, 0, gap),
            Padding = new Thickness(10, 9, 10, 9),
            CornerRadius = new CornerRadius(divStyle == "lines" ? 0 : 14),
            Background = divStyle == "cards"
                ? new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 128))
                : (divStyle == "seamless" ? new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 58)) : WpfBrushes.Transparent),
            BorderBrush = divStyle == "lines"
                ? new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 140))
                : new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, divStyle == "cards" ? (byte)125 : (byte)0)),
            BorderThickness = divStyle == "lines" ? new Thickness(0, 0, 0, 1) : new Thickness(divStyle == "cards" ? 1 : 0)
        };

        if (_editMode && slot.Id != "taskbar")
        {
            var sp = new StackPanel();
            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
            var btns = new StackPanel { Orientation = WpfOrientation.Horizontal };
            DockPanel.SetDock(btns, Dock.Right);
            btns.Children.Add(MakeTinyBtn("▲", "Subir", () => MoveSlot(slot.Id, -1)));
            btns.Children.Add(MakeTinyBtn("▼", "Descer", () => MoveSlot(slot.Id, +1)));
            bar.Children.Add(btns);
            bar.Children.Add(new TextBlock { Text = SlotName(slot.Id).ToUpperInvariant(), FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush });
            sp.Children.Add(bar);
            sp.Children.Add(inner);
            cell.Child = sp;
            cell.BorderBrush = Theme.AccentABrush;
            cell.BorderThickness = new Thickness(1.2);
        }
        else
        {
            cell.Child = inner;
        }
        return cell;
    }

    // =========================================================================
    // MODE C: FLOATING BENTO GRID (1 / 2 / 3 COLS OR STRIP)
    // =========================================================================
    private UIElement BuildFloatingBentoGrid()
    {
        CardBorder.CornerRadius = new CornerRadius(22);
        CardBorder.Padding = new Thickness(14, 12, 14, 14);

        string layout = (Cfg.FrameLayout ?? "bento2").ToLowerInvariant();
        int cols = layout switch { "sidebar" => 1, "bento3" => 3, "strip" => 6, _ => 2 };
        var activeSlots = Cfg.FrameSlots.Where(s => IsSlotEnabled(s.Id)).ToList();
        if (layout == "strip") cols = Math.Max(1, activeSlots.Count);

        double maxScreenW = Math.Max(420, (SystemParameters.WorkArea.Width - 60) / Math.Clamp(Cfg.FrameScale, 0.55, 2.2));
        double frameW = Math.Clamp(Cfg.FrameWidth, layout == "sidebar" ? 270 : 380, maxScreenW);
        double gap = Math.Clamp(Cfg.FrameGap, 2, 22);

        var outer = new Grid();
        var root = new StackPanel { Width = frameW };

        var hdr = new DockPanel { Margin = new Thickness(2, 0, 2, 10) };
        var tools = new StackPanel { Orientation = WpfOrientation.Horizontal };
        DockPanel.SetDock(tools, Dock.Right);
        tools.Children.Add(MakeTinyBtn(_editMode ? "✓ Pronto" : "✎ Organizar", "Editar ordem e largura", () => { _editMode = !_editMode; RebuildContent(); }, _editMode));
        tools.Children.Add(MakeTinyBtn("⇄ Fixar Borda", "Fixar no Topo / Baixo / Esquerda / Direita (AppBar)", CycleDockEdge));
        tools.Children.Add(MakeTinyBtn("⚙", "Velora Hub", () => OpenHubAction?.Invoke()));
        hdr.Children.Add(tools);
        hdr.Children.Add(new TextBlock { Text = "VELORA · MOLDURA FLUTUANTE", FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush, VerticalAlignment = VerticalAlignment.Center });
        root.Children.Add(hdr);

        var bento = new Grid();
        for (int c = 0; c < cols; c++) bento.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var occ = new List<bool[]>();
        var placed = new List<(FrameSlotItem Slot, int R, int C, int Span)>();
        bool CanPlace(int r, int c, int sp)
        {
            while (occ.Count <= r) occ.Add(new bool[cols]);
            if (c + sp > cols) return false;
            for (int k = 0; k < sp; k++) if (occ[r][c + k]) return false;
            return true;
        }
        foreach (var slot in activeSlots)
        {
            int sp = layout == "strip" ? 1 : Math.Clamp(slot.Span, 1, cols);
            bool ok = false;
            for (int r = 0; !ok; r++)
                for (int c = 0; c <= cols - sp; c++)
                    if (CanPlace(r, c, sp))
                    {
                        for (int k = 0; k < sp; k++) occ[r][c + k] = true;
                        placed.Add((slot, r, c, sp));
                        ok = true; break;
                    }
        }
        for (int r = 0; r < occ.Count; r++)
        {
            bento.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (!_editMode && cols > 1)
            {
                var rowItems = placed.Select((p, i) => (p, i)).Where(x => x.p.R == r).ToList();
                if (rowItems.Count == 1 && rowItems[0].p.C == 0 && rowItems[0].p.Span < cols)
                {
                    var (p, i) = rowItems[0];
                    placed[i] = (p.Slot, p.R, 0, cols);
                }
            }
        }

        foreach (var (slot, r, c, sp) in placed)
        {
            var cell = WrapVerticalCell(slot, BuildBentoCell(slot.Id, sp >= 2), gap);
            cell.Margin = new Thickness(c == 0 ? 0 : gap / 2, r == 0 ? 0 : gap / 2, c + sp >= cols ? 0 : gap / 2, r + 1 >= occ.Count ? 0 : gap / 2);
            Grid.SetRow(cell, r); Grid.SetColumn(cell, c); Grid.SetColumnSpan(cell, sp);
            bento.Children.Add(cell);
        }
        root.Children.Add(bento);
        outer.Children.Add(root);

        // Right-edge resize handle
        var grip = new Border
        {
            Width = 10, Background = WpfBrushes.Transparent, HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Margin = new Thickness(0, 0, -12, 0), Cursor = System.Windows.Input.Cursors.SizeWE
        };
        grip.MouseLeftButtonDown += (_, e) => { _resizing = true; _resizeStartX = PointToScreen(e.GetPosition(this)).X; _resizeStartW = Cfg.FrameWidth; grip.CaptureMouse(); e.Handled = true; };
        grip.MouseMove += (_, e) =>
        {
            if (!_resizing) return;
            double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            double dx = (PointToScreen(e.GetPosition(this)).X - _resizeStartX) / dpi;
            double newW = Math.Clamp(_resizeStartW + dx / Math.Clamp(Cfg.FrameScale, 0.55, 2.2), 270, maxScreenW);
            if (Math.Abs(newW - Cfg.FrameWidth) >= 6) { Cfg.FrameWidth = Math.Round(newW); root.Width = Cfg.FrameWidth; }
            e.Handled = true;
        };
        grip.MouseLeftButtonUp += (_, e) => { if (!_resizing) return; _resizing = false; grip.ReleaseMouseCapture(); Cfg.Save(); RebuildContent(); e.Handled = true; };
        outer.Children.Add(grip);
        return outer;
    }

    // ==================== CELL BUILDERS (VERTICAL & FLOATING) ====================
    private UIElement BuildBentoCell(string id, bool wide) => id switch
    {
        "taskbar" => BuildTaskbarBlockCell(),
        "files" => BuildFilesBlockCell(),
        "clock" => BuildClockCell(wide),
        "weather" => BuildWeatherCell(),
        "system" => BuildSystemCell(),
        "player" => BuildPlayerCell(),
        "calendar" => BuildCalendarCell(),
        "notes" => BuildNotesCell(),
        _ => new TextBlock { Text = id }
    };

    private UIElement BuildTaskbarBlockCell()
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = "APLICATIVOS ABERTOS", FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush, Margin = new Thickness(0, 0, 0, 6) });
        var wp = new WrapPanel();
        _runningAppsPanel = wp;
        sp.Children.Add(wp);
        return sp;
    }

    private UIElement BuildFilesBlockCell()
    {
        var groups = LoadFileGroups(out var all);
        if (_expandedFileGroup != null && !groups.Any(g => g.Key == _expandedFileGroup))
            _expandedFileGroup = null;

        var sp = new StackPanel();
        var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var modeBtn = MakeTinyBtn(Cfg.FolderGroupBy == "extension" ? ".EXT" : "CAT", "Alternar Categoria / Extensão", () =>
        {
            Cfg.FolderGroupBy = Cfg.FolderGroupBy == "category" ? "extension" : "category";
            _expandedFileGroup = null;
            Cfg.Save();
            RebuildContent();
        });
        DockPanel.SetDock(modeBtn, Dock.Right);
        hdr.Children.Add(modeBtn);
        hdr.Children.Add(new TextBlock { Text = $"📁 ARQUIVOS DESKTOP ({all.Count})", FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush, VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(hdr);

        if (groups.Count == 0)
        {
            sp.Children.Add(new TextBlock { Text = "Nenhum arquivo encontrado.", FontSize = 11, Foreground = Theme.TextMutedBrush });
            return sp;
        }

        // Clean list of categories (Icon + Description + Count); clicking any category expands inline showing ALL its files!
        foreach (var g in groups)
        {
            bool isOpen = _expandedFileGroup == g.Key;
            string glyph = CategoryGlyph(g.Key);
            string shortName = ShortCategoryName(g.Key, g.Label);
            string gk = g.Key;

            var rowContent = new DockPanel { LastChildFill = true };
            var rightSide = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(rightSide, Dock.Right);
            rightSide.Children.Add(new Border
            {
                Padding = new Thickness(6, 1, 6, 1), CornerRadius = new CornerRadius(99), Margin = new Thickness(0, 0, 6, 0),
                Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.AccentA, isOpen ? (byte)70 : (byte)36)),
                Child = new TextBlock { Text = g.Items.Count.ToString(), FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush }
            });
            rightSide.Children.Add(new TextBlock { Text = isOpen ? "▾" : "▸", FontSize = 11, Foreground = Theme.TextMutedBrush, VerticalAlignment = VerticalAlignment.Center });
            rowContent.Children.Add(rightSide);

            var leftSide = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            leftSide.Children.Add(new TextBlock { Text = glyph, FontSize = 14, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            leftSide.Children.Add(new TextBlock { Text = shortName, FontSize = 11.5, FontWeight = isOpen ? FontWeights.Bold : FontWeights.SemiBold, Foreground = Theme.TextPrimaryBrush, VerticalAlignment = VerticalAlignment.Center });
            rowContent.Children.Add(leftSide);

            var rowBtn = new WpfButton
            {
                Content = rowContent,
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
                Padding = new Thickness(9, 6, 9, 6),
                Margin = new Thickness(0, 2, 0, 2),
                Background = isOpen
                    ? new SolidColorBrush(ThemePalette.WithAlpha(Theme.AccentA, 38))
                    : new SolidColorBrush(ThemePalette.WithAlpha(Theme.Surface, 125)),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            ApplyRoundedTpl(rowBtn, 10, isOpen ? Theme.AccentA : Theme.Border, 1);
            rowBtn.Click += (_, _) =>
            {
                _expandedFileGroup = isOpen ? null : gk;
                RebuildContent();
            };
            sp.Children.Add(rowBtn);

            if (isOpen)
            {
                var expandedBox = new Border
                {
                    Margin = new Thickness(0, 2, 0, 6),
                    Padding = new Thickness(6, 6, 6, 6),
                    CornerRadius = new CornerRadius(10),
                    Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 140)),
                    BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Theme.AccentA, 110)),
                    BorderThickness = new Thickness(1)
                };
                var wrap = new WrapPanel();
                foreach (var entry in g.Items)
                    wrap.Children.Add(MakeSlimFileTile(entry, showLabel: true));
                expandedBox.Child = wrap;
                sp.Children.Add(expandedBox);
            }
        }
        return sp;
    }

    private UIElement BuildClockCell(bool wide)
    {
        var ff = new System.Windows.Media.FontFamily(string.IsNullOrWhiteSpace(Cfg.ClockFont) ? "Segoe UI" : Cfg.ClockFont);
        var sp = new StackPanel { Height = 72, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = wide ? System.Windows.HorizontalAlignment.Center : System.Windows.HorizontalAlignment.Left };
        _clockTime = new TextBlock { FontFamily = ff, FontSize = wide ? 44 : 34, FontWeight = FontWeights.Bold, Foreground = Theme.TextPrimaryBrush };
        _clockDate = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Theme.AccentABrush, Margin = new Thickness(0, -2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        sp.Children.Add(_clockTime);
        if (Cfg.ClockShowDate) sp.Children.Add(_clockDate);
        return sp;
    }

    private UIElement BuildWeatherCell()
    {
        var w = _weather.Current;
        double temp = w == null ? 0 : (Cfg.WeatherFahrenheit ? w.TempC * 9 / 5 + 32 : w.TempC);
        var sp = new StackPanel { Height = 76, VerticalAlignment = VerticalAlignment.Center };
        var top = new DockPanel();
        var ico = new TextBlock { Text = w?.IconGlyph ?? "⛅", FontSize = 26, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(ico, Dock.Right);
        top.Children.Add(ico);
        var left = new StackPanel();
        left.Children.Add(new TextBlock { Text = (w?.City ?? "CLIMA").ToUpperInvariant(), FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush, TextTrimming = TextTrimming.CharacterEllipsis });
        left.Children.Add(new TextBlock { Text = w != null ? $"{temp:0}{(Cfg.WeatherFahrenheit ? "°F" : "°C")}" : "--°", FontSize = 24, FontWeight = FontWeights.Bold, Foreground = Theme.TextPrimaryBrush });
        top.Children.Add(left);
        sp.Children.Add(top);
        sp.Children.Add(new TextBlock { Text = w?.ConditionPt ?? "Carregando...", FontSize = 10.5, Foreground = Theme.TextMutedBrush, TextTrimming = TextTrimming.CharacterEllipsis });
        return sp;
    }

    private UIElement BuildSystemCell()
    {
        var sp = new StackPanel { Height = 122 };
        sp.Children.Add(new TextBlock { Text = "SISTEMA", FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush, Margin = new Thickness(0, 0, 0, 5) });
        void AddM(string key, string label)
        {
            var blk = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
            var r = new DockPanel();
            var v = new TextBlock { Text = "--", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Theme.TextPrimaryBrush };
            DockPanel.SetDock(v, Dock.Right);
            r.Children.Add(v);
            r.Children.Add(new TextBlock { Text = label, FontSize = 10, Foreground = Theme.TextMutedBrush });
            blk.Children.Add(r);
            var tr = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 120)), Margin = new Thickness(0, 2, 0, 0) };
            var fl = new Border { Height = 4, Width = 8, HorizontalAlignment = System.Windows.HorizontalAlignment.Left, CornerRadius = new CornerRadius(2), Background = Theme.AccentGradient() };
            tr.Child = fl; blk.Children.Add(tr);
            sp.Children.Add(blk);
            _sysBars[key] = (v, fl);
        }
        if (Cfg.SysShowCpu) AddM("cpu", "CPU");
        if (Cfg.SysShowRam) AddM("ram", "RAM");
        if (Cfg.SysShowDisk) AddM("disk", "Disco");
        if (Cfg.SysShowPing) AddM("ping", "Ping");
        return sp;
    }

    private UIElement BuildPlayerCell()
    {
        var outer = new StackPanel { Height = 58, VerticalAlignment = VerticalAlignment.Center };
        var row = new DockPanel();
        var ctrls = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        DockPanel.SetDock(ctrls, Dock.Right);
        ctrls.Children.Add(MakeRoundCtrl("⏮", () => { if (UsingExternal) _ = _sysMedia.PreviousAsync(); else _media.Prev(); }, false, 22));
        _playerPlayBtn = MakeRoundCtrl("▶", () => { if (UsingExternal) _ = _sysMedia.TogglePlayPauseAsync(); else _media.TogglePlayPause(); }, true, 28);
        ctrls.Children.Add(_playerPlayBtn);
        ctrls.Children.Add(MakeRoundCtrl("⏭", () => { if (UsingExternal) _ = _sysMedia.NextAsync(); else _media.Next(); }, false, 22));
        row.Children.Add(ctrls);

        var disc = new Grid { Width = 38, Height = 38, Margin = new Thickness(0, 0, 8, 0) };
        _vinylRot = new RotateTransform(0, 19, 19);
        disc.RenderTransform = _vinylRot;
        disc.Children.Add(new Ellipse { Width = 38, Height = 38, Fill = Theme.AccentGradient() });
        _playerCoverBrush = new ImageBrush { Stretch = Stretch.UniformToFill };
        disc.Children.Add(new Ellipse { Width = 34, Height = 34, Fill = _playerCoverBrush });
        disc.Children.Add(new Ellipse { Width = 5, Height = 5, Fill = Theme.BgBrush });
        DockPanel.SetDock(disc, Dock.Left);
        row.Children.Add(disc);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _playerBadge = new TextBlock { Text = "● PLAYER", FontSize = 8.5, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush };
        _playerTitle = new TextBlock { Text = "Player", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = Theme.TextPrimaryBrush, TextTrimming = TextTrimming.CharacterEllipsis };
        _playerSub = new TextBlock { Text = "Spotify / Rádio", FontSize = 9.5, Foreground = Theme.TextMutedBrush, TextTrimming = TextTrimming.CharacterEllipsis };
        info.Children.Add(_playerBadge); info.Children.Add(_playerTitle); info.Children.Add(_playerSub);
        row.Children.Add(info);
        outer.Children.Add(row);

        _playerProgTrack = new Border { Height = 3, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 100)), Margin = new Thickness(0, 7, 0, 0), Opacity = 0 };
        _playerProgFill = new Border { Height = 3, Width = 0, HorizontalAlignment = System.Windows.HorizontalAlignment.Left, CornerRadius = new CornerRadius(2), Background = Theme.AccentGradient() };
        _playerProgTrack.Child = _playerProgFill;
        outer.Children.Add(_playerProgTrack);
        return outer;
    }

    private UIElement BuildCalendarCell()
    {
        var today = DateTime.Today;
        var sp = new StackPanel { Height = 166 };
        var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
        var nav = new StackPanel { Orientation = WpfOrientation.Horizontal };
        DockPanel.SetDock(nav, Dock.Right);
        nav.Children.Add(MakeTinyBtn("‹", "Mês anterior", () => { _calMonth = _calMonth.AddMonths(-1); RebuildContent(); }));
        nav.Children.Add(MakeTinyBtn("›", "Próximo mês", () => { _calMonth = _calMonth.AddMonths(1); RebuildContent(); }));
        hdr.Children.Add(nav);
        string m = _calMonth.ToString("MMM yyyy", PtBr);
        hdr.Children.Add(new TextBlock { Text = (char.ToUpper(m[0]) + m[1..]).ToUpperInvariant(), FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush, VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(hdr);

        var grid = new UniformGrid { Columns = 7 };
        foreach (var d in new[] { "D", "S", "T", "Q", "Q", "S", "S" })
            grid.Children.Add(new TextBlock { Text = d, FontSize = 9, FontWeight = FontWeights.Bold, Foreground = Theme.TextMutedBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 3) });

        int fd = (int)_calMonth.DayOfWeek;
        int days = DateTime.DaysInMonth(_calMonth.Year, _calMonth.Month);
        for (int i = 0; i < fd; i++) grid.Children.Add(new Border());
        for (int day = 1; day <= days; day++)
        {
            bool isT = _calMonth.Year == today.Year && _calMonth.Month == today.Month && day == today.Day;
            grid.Children.Add(new Border
            {
                Width = 22, Height = 20, CornerRadius = new CornerRadius(6),
                Background = isT ? Theme.AccentGradient() : WpfBrushes.Transparent,
                Child = new TextBlock { Text = day.ToString(), FontSize = 10, FontWeight = isT ? FontWeights.Bold : FontWeights.Normal, Foreground = isT ? Theme.OnAccentBrush : Theme.TextPrimaryBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            });
        }
        sp.Children.Add(grid);
        return sp;
    }

    private UIElement BuildNotesCell()
    {
        var root = new DockPanel { Height = 166 };
        var hdr = new TextBlock { Text = "NOTAS & TAREFAS", FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush, Margin = new Thickness(0, 0, 0, 5) };
        DockPanel.SetDock(hdr, Dock.Top);
        root.Children.Add(hdr);

        var box = new Border { Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Surface, 120)), BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 130)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 5, 0, 0) };
        DockPanel.SetDock(box, Dock.Bottom);
        var tb = new WpfTextBox { Background = WpfBrushes.Transparent, Foreground = Theme.TextPrimaryBrush, CaretBrush = Theme.AccentABrush, BorderThickness = new Thickness(0), FontSize = 10.5 };
        var ph = new TextBlock { Text = "+ Nova nota...", Foreground = Theme.TextMutedBrush, FontSize = 10.5, IsHitTestVisible = false };
        tb.TextChanged += (_, _) => ph.Visibility = string.IsNullOrEmpty(tb.Text) ? Visibility.Visible : Visibility.Collapsed;
        tb.KeyDown += (_, e) => { if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(tb.Text)) { NotesStore.Add(tb.Text); tb.Clear(); } };
        var g = new Grid(); g.Children.Add(ph); g.Children.Add(tb); box.Child = g;
        root.Children.Add(box);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var list = new StackPanel();
        foreach (var item in NotesStore.Items)
        {
            var r = new DockPanel { Margin = new Thickness(0, 1.5, 0, 2) };
            string id = item.Id;
            var chk = new WpfButton { Content = item.Done ? "✓" : "", Width = 16, Height = 16, Margin = new Thickness(0, 1, 6, 0), Background = item.Done ? Theme.AccentABrush : new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 95)), Foreground = Theme.OnAccentBrush, BorderThickness = new Thickness(0), FontSize = 9.5, Cursor = System.Windows.Input.Cursors.Hand };
            chk.Click += (_, _) => NotesStore.Toggle(id);
            var del = new WpfButton { Content = "×", Width = 16, Height = 16, Background = WpfBrushes.Transparent, Foreground = Theme.TextMutedBrush, BorderThickness = new Thickness(0), FontSize = 11, Cursor = System.Windows.Input.Cursors.Hand };
            del.Click += (_, _) => NotesStore.Remove(id);
            DockPanel.SetDock(del, Dock.Right);
            r.Children.Add(chk); r.Children.Add(del);
            r.Children.Add(new TextBlock { Text = item.Text, FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = item.Done ? Theme.TextMutedBrush : Theme.TextPrimaryBrush, TextDecorations = item.Done ? TextDecorations.Strikethrough : null });
            list.Children.Add(r);
        }
        scroll.Content = list;
        root.Children.Add(scroll);
        return root;
    }

    // ==================== LIVE RUNNING APPS, FILES & TRAY ====================
    private UIElement MakeSlimFileTile(DesktopEntry entry, bool showLabel = false)
    {
        var bmp = ShellIconService.GetIcon(entry.FullPath);
        double icoSz = showLabel ? 26 : 24;
        var wrap = new Border
        {
            Width = icoSz + 10, Height = icoSz + 10, CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 85)),
            BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Colors.White, 24)),
            BorderThickness = new Thickness(1)
        };
        if (bmp != null)
        {
            var img = new WpfImage { Source = bmp, Width = icoSz, Height = icoSz, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            wrap.Child = img;
        }
        else wrap.Child = new TextBlock { Text = entry.IsDirectory ? "📁" : "📄", FontSize = 16, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

        UIElement content = wrap;
        if (showLabel)
        {
            var sp = new StackPanel { Width = 54 };
            sp.Children.Add(wrap);
            string lbl = entry.DisplayName.Length > 8 ? entry.DisplayName[..7] + "…" : entry.DisplayName;
            sp.Children.Add(new TextBlock { Text = lbl, FontSize = 9, Foreground = Theme.TextPrimaryBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) });
            content = sp;
        }

        var btn = new WpfButton
        {
            Content = content, Margin = new Thickness(2, 0, 2, 0), Background = WpfBrushes.Transparent, BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = $"{entry.Name}\n{entry.CategoryLabel} ({entry.Extension})"
        };
        var tpl = new ControlTemplate(typeof(WpfButton));
        tpl.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
        btn.Template = tpl;
        btn.MouseEnter += (_, _) => { wrap.BorderBrush = Theme.AccentABrush; wrap.Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.AccentA, 50)); };
        btn.MouseLeave += (_, _) => { wrap.BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Colors.White, 24)); wrap.Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 85)); };
        string full = entry.FullPath;
        btn.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(full) { UseShellExecute = true }); } catch { } };
        return btn;
    }

    private void RefreshRunningApps()
    {
        if (_runningAppsPanel == null) return;
        var wins = TaskbarStylerService.EnumerateTaskbarWindows();
        string sig = string.Join("|", Cfg.TaskbarPinnedPaths) + "||" + string.Join("|", wins.Select(w => $"{w.Hwnd}:{(w.IsForeground ? 1 : 0)}:{(w.IsMinimized ? 1 : 0)}"));
        if (sig == _lastWindowSig) return;
        _lastWindowSig = sig;

        _runningAppsPanel.Children.Clear();
        var openExes = new HashSet<string>(wins.Where(w => !string.IsNullOrEmpty(w.ExePath)).Select(w => w.ExePath), StringComparer.OrdinalIgnoreCase);

        foreach (var pinned in Cfg.TaskbarPinnedPaths.ToList())
        {
            if (!File.Exists(pinned) || openExes.Contains(pinned)) continue;
            var icon = ShellIconService.GetIcon(pinned);
            var btn = MakeAppIconBtn(icon, System.IO.Path.GetFileNameWithoutExtension(pinned), false, false);
            string p = pinned;
            btn.Click += (_, _) =>
            {
                AppleDockAnimator.TriggerClickBounce(btn, downward: DockEdge == "top");
                try { Process.Start(new ProcessStartInfo(p) { UseShellExecute = true }); } catch { }
            };
            _runningAppsPanel.Children.Add(btn);
        }

        foreach (var w in wins)
        {
            var btn = MakeAppIconBtn(w.Icon, w.Title, true, w.IsForeground);
            var captured = w;
            btn.Click += (_, _) =>
            {
                AppleDockAnimator.TriggerClickBounce(btn, downward: DockEdge == "top");
                TaskbarStylerService.FocusOrMinimize(captured.Hwnd, captured.IsForeground, captured.IsMinimized);
                _lastWindowSig = "";
            };
            var cm = new ContextMenu();
            var mClose = new MenuItem { Header = "Fechar janela" };
            mClose.Click += (_, _) => TaskbarStylerService.CloseWindow(captured.Hwnd);
            cm.Items.Add(mClose);
            btn.ContextMenu = cm;
            _runningAppsPanel.Children.Add(btn);
        }
    }

    private WpfButton MakeAppIconBtn(ImageSource? icon, string tip, bool running, bool active)
    {
        var wrap = new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(9),
            Background = active ? new SolidColorBrush(ThemePalette.WithAlpha(Theme.AccentA, 58)) : new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, running ? (byte)90 : (byte)50)),
            BorderBrush = active ? Theme.AccentABrush : new SolidColorBrush(ThemePalette.WithAlpha(Colors.White, 28)),
            BorderThickness = new Thickness(active ? 1.3 : 1)
        };
        if (icon != null)
        {
            var img = new WpfImage { Source = icon, Width = 20, Height = 20, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            wrap.Child = img;
        }
        else wrap.Child = new TextBlock { Text = "◻", FontSize = 14, Foreground = Theme.TextPrimaryBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

        var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        col.Children.Add(wrap);
        col.Children.Add(new Border
        {
            Width = active ? 14 : (running ? 4 : 0), Height = 2.5, CornerRadius = new CornerRadius(2),
            Background = active ? Theme.AccentABrush : Theme.TextMutedBrush,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0)
        });

        var btn = new WpfButton { Content = col, Margin = new Thickness(2, 0, 2, 0), Background = WpfBrushes.Transparent, BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand, ToolTip = tip };
        var tpl = new ControlTemplate(typeof(WpfButton));
        tpl.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
        btn.Template = tpl;
        return btn;
    }

    private void BuildTrayPopup()
    {
        var sp = new StackPanel();
        _trayPopupHdr = new TextBlock { Text = "BANDEJA DO SISTEMA", FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush, Margin = new Thickness(2, 0, 2, 6) };
        sp.Children.Add(_trayPopupHdr);
        _trayPopupGrid = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        sp.Children.Add(_trayPopupGrid);
        var f = new StackPanel { Orientation = WpfOrientation.Horizontal };
        f.Children.Add(MakeTinyBtn("⚙ Wi-Fi/Som", "Win+A", () => { if (_trayPopup != null) _trayPopup.IsOpen = false; SystemTrayService.OpenQuickSettings(); }));
        f.Children.Add(MakeTinyBtn("🔔 Notif.", "Win+N", () => { if (_trayPopup != null) _trayPopup.IsOpen = false; SystemTrayService.OpenNotificationCenter(); }));
        sp.Children.Add(f);

        _trayPopup = MakeGlassPopup(_trayChevronBtn, sp, 250);
    }

    private void ToggleTrayPopup()
    {
        if (_trayPopup == null) return;
        _trayPopup.Placement = DockEdge == "bottom" || IsVerticalEdge ? PlacementMode.Top : PlacementMode.Bottom;
        RefreshTrayAppsAsync(force: true);
        _trayPopup.IsOpen = !_trayPopup.IsOpen;
    }

    private void RefreshTrayAppsAsync(bool force = false)
    {
        if (!Cfg.FrameIncludeTaskbar || !Cfg.TaskbarWidgetShowTray) return;
        _ = Task.Run(() =>
        {
            var items = SystemTrayService.GetRunningTrayApps();
            string sig = string.Join("|", items.Select(i => $"{i.ExePath}:{i.Name}:{i.IsPromoted}:{i.NativeIcon?.UpdatedAt.Ticks}"));
            if (!force && sig == _lastTraySig) return;
            _lastTraySig = sig;
            _trayApps = items;
            Dispatcher.BeginInvoke(RenderTrayApps);
        });
    }

    private void RenderTrayApps()
    {
        if (_trayInlinePanel != null)
        {
            _trayInlinePanel.Children.Clear();
            foreach (var app in _trayApps.Take(4))
                _trayInlinePanel.Children.Add(MakeTrayAppBtn(app));
        }
        if (_trayPopupHdr != null) _trayPopupHdr.Text = $"BANDEJA DO SISTEMA ({_trayApps.Count})";
        if (_trayPopupGrid != null)
        {
            _trayPopupGrid.Children.Clear();
            foreach (var app in _trayApps) _trayPopupGrid.Children.Add(MakeTrayAppBtn(app));
        }
    }

    private WpfButton MakeTrayAppBtn(TrayAppItem app)
    {
        var wrap = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(7), Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 85)), BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 75)), BorderThickness = new Thickness(1) };
        if (app.Icon != null)
        {
            var img = new WpfImage { Source = app.Icon, Width = 18, Height = 18, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            wrap.Child = img;
        }
        else
        {
            string initial = string.IsNullOrWhiteSpace(app.Name) ? "•" : app.Name.Trim()[0].ToString().ToUpperInvariant();
            wrap.Child = new TextBlock { Text = initial, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }
        var btn = new WpfButton { Content = wrap, Margin = new Thickness(1.5), Background = WpfBrushes.Transparent, BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand, ToolTip = $"{app.Name}\nClique: Abrir · Direito: Menu nativo do app" };
        var tpl = new ControlTemplate(typeof(WpfButton));
        tpl.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
        btn.Template = tpl;
        btn.ContextMenuOpening += (_, e) => e.Handled = true;
        btn.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            var screenPt = btn.PointToScreen(e.GetPosition(btn));
            if (_trayPopup != null) _trayPopup.IsOpen = false;
            SystemTrayService.DispatchNativeTrayClickAsync(app, rightClick: true, (int)screenPt.X, (int)screenPt.Y, OpenHubAction, fallbackApp =>
            {
                var fb = SystemTrayService.BuildMinimalFallbackMenu(fallbackApp, OpenHubAction);
                fb.IsOpen = true;
            });
        };
        btn.Click += (_, _) =>
        {
            AppleDockAnimator.TriggerClickBounce(btn, downward: DockEdge == "top");
            var screenPt = btn.PointToScreen(new System.Windows.Point(btn.ActualWidth / 2, btn.ActualHeight / 2));
            if (_trayPopup != null) _trayPopup.IsOpen = false;
            SystemTrayService.DispatchNativeTrayClickAsync(app, rightClick: false, (int)screenPt.X, (int)screenPt.Y, OpenHubAction);
        };
        return btn;
    }

    private void UpdateTraySystemIcons()
    {
        if (!Cfg.FrameIncludeTaskbar || !Cfg.TaskbarWidgetShowTray) return;
        var st = SystemTrayService.ReadSystemStatus();
        if (_netBtn != null)
        {
            _netBtn.Content = !st.NetConnected ? "⚠" : (st.IsWifi ? "📶" : "🌐");
            _netBtn.ToolTip = st.NetConnected ? $"{st.NetName} · Win+A" : "Sem rede";
        }
        if (_volBtn != null)
        {
            _volBtn.Content = st.IsMuted || st.VolumePercent == 0 ? "🔇" : (st.VolumePercent < 45 ? "🔉" : "🔊");
            _volBtn.ToolTip = $"Volume: {(st.IsMuted ? "Mudo" : $"{st.VolumePercent}%")}\nClique: Mutar · Scroll: Ajustar";
        }
        if (_batBtn != null)
        {
            _batBtn.Visibility = st.HasBattery ? Visibility.Visible : Visibility.Collapsed;
            _batBtn.Content = st.IsCharging ? "⚡" : "🔋";
            _batBtn.ToolTip = $"Bateria: {st.BatteryPercent}%";
        }
    }

    // ==================== LIVE TICK & HELPERS ====================
    private bool UsingExternal => !_media.IsPlaying && !_media.IsLoading && _sysMedia.Current.HasSession;
    private bool IsPlayingMedia => UsingExternal ? _sysMedia.Current.IsPlaying : _media.IsPlaying;

    public override void Tick()
    {
        if (!IsVisible) return;

        if (_clockTime != null)
        {
            var now = DateTime.Now;
            string hh = Cfg.Clock24Hour ? now.ToString("HH") : now.ToString("hh");
            if (_clockTimeSub != null)
            {
                _clockTime.Text = hh;
                _clockTimeSub.Text = now.ToString("mm");
            }
            else
            {
                _clockTime.Text = Cfg.ClockShowSeconds ? $"{hh}:{now:mm}:{now:ss}" : $"{hh}:{now:mm}";
            }
            if (_clockDate != null)
                _clockDate.Text = IsHorizontalEdge ? now.ToString("dd/MM/yyyy") : now.ToString("dddd, dd MMM", PtBr);
        }

        var s = _sysMon.Current;
        if (_sysCompactTxt != null)
        {
            var parts = new List<string>();
            if (Cfg.SysShowCpu) parts.Add($"CPU {s.CpuPercent:0}%");
            if (Cfg.SysShowRam) parts.Add($"RAM {s.RamPercent:0}%");
            if (Cfg.SysShowPing && s.PingMs >= 0) parts.Add($"{s.PingMs}ms");
            _sysCompactTxt.Text = string.Join(" · ", parts);
        }

        if (_sysBars.Count > 0)
        {
            void Upd(string k, string t, double pct)
            {
                if (!_sysBars.TryGetValue(k, out var r)) return;
                if (_sysBarsVertical)
                {
                    r.Bar.Height = Math.Clamp(pct / 100.0, 0.12, 1.0) * 20.0;
                    r.Val.ToolTip = $"{k.ToUpperInvariant()}: {t}";
                }
                else
                {
                    r.Val.Text = t;
                    double tw = r.Bar.Parent is FrameworkElement p && p.ActualWidth > 16 ? p.ActualWidth : (IsHorizontalEdge ? 74 : 160);
                    r.Bar.Width = Math.Clamp(pct / 100.0, 0.06, 1.0) * tw;
                }
            }
            Upd("cpu", $"{s.CpuPercent:0}%", s.CpuPercent);
            Upd("ram", IsHorizontalEdge ? $"{s.RamPercent:0}%" : $"{s.RamUsedGb:0.0}/{s.RamTotalGb:0}G", s.RamPercent);
            Upd("disk", $"{s.DiskPercent:0}%", s.DiskPercent);
            Upd("ping", s.PingMs >= 0 ? $"{s.PingMs}ms" : "--", s.PingMs >= 0 ? Math.Min(100, s.PingMs) : 5);
        }

        RefreshRunningApps();
        if (Cfg.FrameIncludeTaskbar && Cfg.TaskbarWidgetShowTray)
        {
            UpdateTraySystemIcons();
            if (++_tickCount % 3 == 0) RefreshTrayAppsAsync();
        }
    }

    private void SyncPlayerCell()
    {
        if (!IsVisible || _playerTitle == null) return;
        TimeSpan pos, dur;
        if (UsingExternal)
        {
            var ext = _sysMedia.Current;
            if (_playerBadge != null) _playerBadge.Text = $"● {ext.SourceApp.ToUpperInvariant()}";
            _playerTitle.Text = string.IsNullOrWhiteSpace(ext.Title) ? ext.SourceApp : ext.Title;
            if (_playerSub != null) _playerSub.Text = !string.IsNullOrWhiteSpace(ext.Artist) ? ext.Artist : (ext.IsPlaying ? "Tocando" : "Pausado");
            if (_playerPlayBtn != null) _playerPlayBtn.Content = ext.IsPlaying ? "⏸" : "▶";
            if (_playerCoverBrush != null) _playerCoverBrush.ImageSource = ext.CoverArt;
            pos = ext.Position; dur = ext.Duration;
        }
        else
        {
            if (_playerBadge != null) _playerBadge.Text = _media.IsLocalMode ? "● LOCAL" : "● RÁDIO";
            _playerTitle.Text = _media.CurrentTitle;
            if (_playerSub != null) _playerSub.Text = _media.IsLoading ? "Conectando..." : _media.CurrentSubtitle;
            if (_playerPlayBtn != null) _playerPlayBtn.Content = _media.IsPlaying ? "⏸" : "▶";
            if (_playerCoverBrush != null) _playerCoverBrush.ImageSource = null;
            pos = _media.Position; dur = _media.Duration;
        }
        if (_playerProgTrack != null && _playerProgFill != null)
        {
            if (dur.TotalSeconds > 1)
            {
                _playerProgTrack.Opacity = 1;
                double tw = _playerProgTrack.ActualWidth > 20 ? _playerProgTrack.ActualWidth : 180;
                _playerProgFill.Width = Math.Clamp(pos.TotalSeconds / dur.TotalSeconds, 0, 1) * tw;
            }
            else _playerProgTrack.Opacity = 0;
        }
    }

    public void StepSpin()
    {
        if (_vinylRot != null && IsPlayingMedia && IsVisible)
        {
            _vinylAngle = (_vinylAngle + 2.4) % 360;
            _vinylRot.Angle = _vinylAngle;
        }
    }

    private void CycleDockEdge()
    {
        Cfg.FrameDockEdge = DockEdge switch
        {
            "top" => "bottom",
            "bottom" => "left",
            "left" => "right",
            "right" => "top",
            _ => "top"
        };
        Cfg.Save();
        ApplyConfig(Theme);
    }

    private void MoveSlot(string id, int dir)
    {
        if (id == "taskbar") return; // Taskbar stays immutably centered
        var activeIds = Cfg.FrameSlots.Where(s => s.Id == "taskbar" || IsSlotEnabled(s.Id)).Select(s => s.Id).ToList();
        int p = activeIds.IndexOf(id);
        int t = p + dir;
        if (p < 0 || t < 0 || t >= activeIds.Count) return;
        int i1 = Cfg.FrameSlots.FindIndex(s => s.Id == id);
        int i2 = Cfg.FrameSlots.FindIndex(s => s.Id == activeIds[t]);
        if (i1 >= 0 && i2 >= 0)
        {
            (Cfg.FrameSlots[i1], Cfg.FrameSlots[i2]) = (Cfg.FrameSlots[i2], Cfg.FrameSlots[i1]);
            Cfg.Save();
            RebuildContent();
        }
    }

    private Popup MakeGlassPopup(UIElement? target, UIElement child, double width) => new()
    {
        PlacementTarget = target,
        Placement = DockEdge == "bottom" ? PlacementMode.Top : PlacementMode.Bottom,
        VerticalOffset = DockEdge == "bottom" ? -6 : 6,
        StaysOpen = false,
        AllowsTransparency = true,
        PopupAnimation = PopupAnimation.Fade,
        Child = new Border
        {
            Width = width,
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(12, 10, 12, 12),
            Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Surface, 245)),
            BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 200)),
            BorderThickness = new Thickness(1.2),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 20, ShadowDepth = 4, Opacity = 0.5 },
            Child = child
        }
    };

    private Border MakeVerticalDivider() => new()
    {
        Width = 1, Margin = new Thickness(4, 6, 4, 6),
        Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 140))
    };

    private UIElement MakeMiniGroupSep(string label)
    {
        string shortL = label.Split(' ')[0].ToUpperInvariant();
        if (shortL.Length > 6) shortL = shortL[..6];
        var sp = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0) };
        sp.Children.Add(new Border { Width = 1, Height = 20, Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 160)), Margin = new Thickness(0, 0, 4, 0) });
        sp.Children.Add(new TextBlock { Text = shortL, FontSize = 8, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush, VerticalAlignment = VerticalAlignment.Center });
        return sp;
    }

    private static void OnHorizontalWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is ScrollViewer sv) { sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta * 0.85); e.Handled = true; }
    }

    private WpfButton MakeSquareBtn(string glyph, string tip, Action onClick, bool accent, double sz)
    {
        var btn = new WpfButton
        {
            Content = glyph, Width = sz, Height = sz, Margin = new Thickness(2, 0, 2, 0),
            FontSize = 14, FontWeight = FontWeights.Bold, ToolTip = tip,
            Background = accent ? Theme.AccentGradient() : new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 130)),
            Foreground = accent ? Theme.OnAccentBrush : Theme.TextPrimaryBrush,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        ApplyRoundedTpl(btn, 9, accent ? Theme.AccentA : Theme.Border, 1);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private WpfButton MakeTrayGlyph(string glyph, string tip, Action onClick)
    {
        var btn = new WpfButton
        {
            Content = glyph, Width = 26, Height = 26, Margin = new Thickness(1.5, 0, 1.5, 0),
            FontSize = 12.5, ToolTip = tip,
            Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 85)),
            Foreground = Theme.TextPrimaryBrush, Cursor = System.Windows.Input.Cursors.Hand
        };
        ApplyRoundedTpl(btn, 7, Theme.Border, 0.8);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private WpfButton MakeTinyBtn(string text, string tip, Action onClick, bool highlight = false)
    {
        var btn = new WpfButton
        {
            Content = text, MinWidth = 22, Height = 22, Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(2, 0, 2, 0),
            FontSize = 10, FontWeight = FontWeights.Bold, ToolTip = tip,
            Background = highlight ? Theme.AccentGradient() : new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 95)),
            Foreground = highlight ? Theme.OnAccentBrush : Theme.TextPrimaryBrush,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        ApplyRoundedTpl(btn, 6);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private WpfButton MakeRoundCtrl(string glyph, Action onClick, bool primary, double sz)
    {
        var btn = new WpfButton
        {
            Content = glyph, Width = sz, Height = sz, Margin = new Thickness(1.5, 0, 1.5, 0),
            Background = primary ? Theme.AccentGradient() : new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 90)),
            Foreground = primary ? Theme.OnAccentBrush : Theme.TextPrimaryBrush,
            FontSize = primary ? 11.5 : 9.5, Cursor = System.Windows.Input.Cursors.Hand
        };
        ApplyRoundedTpl(btn, 99);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static void ApplyRoundedTpl(WpfButton btn, double radius, WpfColor? border = null, double bw = 0)
    {
        var tpl = new ControlTemplate(typeof(WpfButton));
        var fe = new FrameworkElementFactory(typeof(Border));
        fe.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        fe.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        fe.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
        if (border.HasValue && bw > 0)
        {
            fe.SetValue(Border.BorderBrushProperty, new SolidColorBrush(border.Value));
            fe.SetValue(Border.BorderThicknessProperty, new Thickness(bw));
        }
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        fe.AppendChild(cp);
        tpl.VisualTree = fe;
        btn.Template = tpl;
    }
}
