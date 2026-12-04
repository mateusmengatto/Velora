using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Velora.Core;
using Velora.Services;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfButton = System.Windows.Controls.Button;
using WpfCheckBox = System.Windows.Controls.CheckBox;
using WpfColor = System.Windows.Media.Color;
using WpfComboBox = System.Windows.Controls.ComboBox;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfPoint = System.Windows.Point;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace Velora.UI;

public sealed class MainHubWindow : Window
{
    private readonly AppConfig _cfg;
    private readonly MediaRadioService _media;
    private readonly SystemMediaSessionService _sysMedia;
    private readonly AmbientSoundService _ambient;
    private readonly WeatherService _weather;
    private readonly Action _applyAll;
    private readonly Action _restoreDesktop;

    private ThemePalette _theme;
    private string _activeTab = "themes";

    private readonly Border _shellBorder;
    private readonly StackPanel _navStack;
    private readonly ScrollViewer _contentScroll;
    private readonly TextBlock _pageTitle;
    private readonly TextBlock _pageSubtitle;
    private readonly TextBlock _statusBadge;
    private readonly Border _titleBar;

    private static readonly (string Id, string Icon, string Label, string Subtitle)[] NavTabs =
    {
        ("themes",     "✦", "Temas & Estilo",   "Paletas, vidro acrílico e aparência global dos widgets"),
        ("widgets",    "◫", "Widgets",          "7 widgets interativos e arrastáveis para a área de trabalho"),
        ("effects",    "❄", "Efeitos Vivos",    "Partículas em tempo real, camadas VHS e Glitch no desktop"),
        ("visualizer", "〰", "Visualizador",    "Espectro de áudio FFT em tempo real via WASAPI loopback"),
        ("audio",      "♫", "Áudio & Rádio",    "Rádio online, músicas locais e mixer de sons ambientes"),
        ("wallpaper",  "🖼", "Wallpaper",       "Filtros ao vivo (frost, grain, saturação) e cor automática"),
        ("system",     "⚙", "Sistema & Cursor", "Skins de cursor, barra de tarefas, ícones e inicialização"),
        ("profiles",   "◈", "Perfis & Códigos", "Presets prontos, exportação .velora e códigos compartilháveis"),
    };

    public MainHubWindow(
        AppConfig cfg,
        ThemePalette theme,
        MediaRadioService media,
        SystemMediaSessionService sysMedia,
        AmbientSoundService ambient,
        WeatherService weather,
        Action applyAll,
        Action restoreDesktop)
    {
        _cfg = cfg;
        _theme = theme;
        _media = media;
        _sysMedia = sysMedia;
        _ambient = ambient;
        _weather = weather;
        _applyAll = applyAll;
        _restoreDesktop = restoreDesktop;

        Title = "Velora — Desktop Studio";
        Width = 980;
        Height = 650;
        MinWidth = 860;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = WpfBrushes.Transparent;
        ResizeMode = ResizeMode.CanResizeWithGrip;

        _shellBorder = new Border
        {
            CornerRadius = new CornerRadius(20),
            BorderThickness = new Thickness(1.2),
            Margin = new Thickness(12),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 28, ShadowDepth = 6, Opacity = 0.55 }
        };

        var rootGrid = new Grid();
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(222) });
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Left sidebar
        var sideBorder = new Border
        {
            CornerRadius = new CornerRadius(20, 0, 0, 20),
            Padding = new Thickness(14, 18, 14, 14)
        };
        var sideDock = new DockPanel();

        // Brand Header
        var brandRow = new StackPanel { Orientation = WpfOrientation.Horizontal, Margin = new Thickness(6, 0, 0, 18) };
        var logoBadge = new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(10),
            Child = new TextBlock { Text = "V", FontSize = 19, FontWeight = FontWeights.ExtraBold, Foreground = WpfBrushes.White, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        logoBadge.Tag = "accent-grad";
        var brandTxt = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        brandTxt.Children.Add(new TextBlock { Text = "VELORA", FontSize = 15, FontWeight = FontWeights.ExtraBold, Tag = "fg-primary" });
        brandTxt.Children.Add(new TextBlock { Text = "Desktop Studio v1.0", FontSize = 10, Tag = "fg-muted" });
        brandRow.Children.Add(logoBadge);
        brandRow.Children.Add(brandTxt);
        DockPanel.SetDock(brandRow, Dock.Top);
        sideDock.Children.Add(brandRow);

        // Quick footer controls in sidebar
        var sideFooter = new StackPanel { Margin = new Thickness(4, 10, 4, 0) };
        DockPanel.SetDock(sideFooter, Dock.Bottom);
        _statusBadge = new TextBlock { Text = "Pronto · 7 widgets", FontSize = 10.5, Margin = new Thickness(4, 0, 0, 8) };
        sideFooter.Children.Add(_statusBadge);
        var randBtn = MakeActionButton("🎲 Randomizar Setup", RandomizeSetup, primary: true);
        sideFooter.Children.Add(randBtn);
        sideDock.Children.Add(sideFooter);

        _navStack = new StackPanel();
        sideDock.Children.Add(_navStack);
        sideBorder.Child = sideDock;
        sideBorder.Tag = "sidebar";
        Grid.SetColumn(sideBorder, 0);
        rootGrid.Children.Add(sideBorder);

        // Right Main Area
        var rightDock = new DockPanel();

        // Custom Draggable TitleBar
        _titleBar = new Border { Padding = new Thickness(24, 16, 18, 12), Background = WpfBrushes.Transparent };
        _titleBar.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 1) DragMove(); };
        var tbDock = new DockPanel();

        var winBtns = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(winBtns, Dock.Right);
        winBtns.Children.Add(MakeTopGlyphBtn("🔇", "Silenciar / Ativar Áudio", () => { _cfg.AudioMuted = !_cfg.AudioMuted; Commit(); }));
        winBtns.Children.Add(MakeTopGlyphBtn("🔒", "Travar / Destravar Widgets", () => { _cfg.WidgetsLocked = !_cfg.WidgetsLocked; Commit(); }));
        winBtns.Children.Add(MakeTopGlyphBtn("—", "Minimizar para Bandeja", Hide));
        winBtns.Children.Add(MakeTopGlyphBtn("✕", "Ocultar para Bandeja", Hide));
        tbDock.Children.Add(winBtns);

        var titleStack = new StackPanel();
        _pageTitle = new TextBlock { FontSize = 21, FontWeight = FontWeights.Bold };
        _pageSubtitle = new TextBlock { FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
        titleStack.Children.Add(_pageTitle);
        titleStack.Children.Add(_pageSubtitle);
        tbDock.Children.Add(titleStack);
        _titleBar.Child = tbDock;
        DockPanel.SetDock(_titleBar, Dock.Top);
        rightDock.Children.Add(_titleBar);

        _contentScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(24, 4, 24, 22)
        };
        rightDock.Children.Add(_contentScroll);

        Grid.SetColumn(rightDock, 1);
        rootGrid.Children.Add(rightDock);

        _shellBorder.Child = rootGrid;
        Content = _shellBorder;

        Closing += (_, e) =>
        {
            e.Cancel = true;
            Hide();
        };

        _media.StateChanged += () => Dispatcher.Invoke(() => { if (_activeTab == "audio" && IsVisible) RenderCurrentTab(); });
        _sysMedia.Changed += () => Dispatcher.Invoke(() => { if (_activeTab == "audio" && IsVisible) RenderCurrentTab(); });

        ApplyThemeToHub(theme);
    }

    public void ApplyThemeToHub(ThemePalette theme)
    {
        _theme = theme;
        var bg1 = ThemePalette.WithAlpha(theme.Bg, 244);
        var bg2 = ThemePalette.WithAlpha(theme.Surface, 244);
        _shellBorder.Background = new LinearGradientBrush(bg1, bg2, new WpfPoint(0, 0), new WpfPoint(1, 1));
        _shellBorder.BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(theme.Border, 210));

        if (_shellBorder.Child is Grid g && g.Children[0] is Border sb)
        {
            sb.Background = new SolidColorBrush(ThemePalette.WithAlpha(ThemePalette.Mix(theme.Bg, Colors.Black, theme.IsLight ? 0.04 : 0.25), 235));
            sb.BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(theme.Border, 140));
            sb.BorderThickness = new Thickness(0, 0, 1, 0);
            ApplyTagColors(sb);
        }

        _pageTitle.Foreground = theme.TextPrimaryBrush;
        _pageSubtitle.Foreground = theme.TextMutedBrush;
        _statusBadge.Foreground = theme.TextMutedBrush;
        UpdateStatusSummary();

        RebuildNav();
        RenderCurrentTab();
    }

    private void ApplyTagColors(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement fe)
            {
                if (fe is Border b && Equals(fe.Tag, "accent-grad")) b.Background = _theme.AccentGradient();
                else if (fe is TextBlock tb && Equals(fe.Tag, "fg-primary")) tb.Foreground = _theme.TextPrimaryBrush;
                else if (fe is TextBlock tb2 && Equals(fe.Tag, "fg-muted")) tb2.Foreground = _theme.TextMutedBrush;
            }
            ApplyTagColors(child);
        }
    }

    private void UpdateStatusSummary()
    {
        int wCount = (_cfg.ClockEnabled ? 1 : 0) + (_cfg.SysEnabled ? 1 : 0) + (_cfg.WeatherEnabled ? 1 : 0)
                   + (_cfg.CalendarEnabled ? 1 : 0) + (_cfg.NotesEnabled ? 1 : 0) + (_cfg.PlayerEnabled ? 1 : 0)
                   + (_cfg.FolderEnabled ? 1 : 0);
        string fx = _cfg.FxEffect == "none" ? "FX off" : $"FX: {_cfg.FxEffect}";
        _statusBadge.Text = $"{wCount} widgets ativos · {fx}";
    }

    private void RebuildNav()
    {
        _navStack.Children.Clear();
        foreach (var tab in NavTabs)
        {
            bool active = tab.Id == _activeTab;
            var btn = new WpfButton
            {
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left,
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 2, 0, 2),
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand,
                Background = active
                    ? new SolidColorBrush(ThemePalette.WithAlpha(_theme.AccentA, 48))
                    : WpfBrushes.Transparent,
                Foreground = active ? _theme.AccentABrush : _theme.TextPrimaryBrush
            };

            var row = new StackPanel { Orientation = WpfOrientation.Horizontal };
            row.Children.Add(new TextBlock { Text = tab.Icon, Width = 22, FontSize = 14, Foreground = active ? _theme.AccentABrush : _theme.TextMutedBrush, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = tab.Label, FontSize = 13, FontWeight = active ? FontWeights.Bold : FontWeights.Medium, Foreground = active ? _theme.TextPrimaryBrush : _theme.TextMutedBrush, VerticalAlignment = VerticalAlignment.Center });
            btn.Content = row;
            ApplyRoundedButtonTemplate(btn, 10);

            string id = tab.Id;
            btn.Click += (_, _) => { _activeTab = id; RebuildNav(); RenderCurrentTab(); };
            _navStack.Children.Add(btn);
        }
    }

    private void RenderCurrentTab()
    {
        var meta = NavTabs.First(t => t.Id == _activeTab);
        _pageTitle.Text = $"{meta.Icon}  {meta.Label}";
        _pageSubtitle.Text = meta.Subtitle;

        UIElement body = _activeTab switch
        {
            "themes" => BuildThemesTab(),
            "widgets" => BuildWidgetsTab(),
            "effects" => BuildEffectsTab(),
            "visualizer" => BuildVisualizerTab(),
            "audio" => BuildAudioTab(),
            "wallpaper" => BuildWallpaperTab(),
            "system" => BuildSystemTab(),
            "profiles" => BuildProfilesTab(),
            _ => BuildThemesTab()
        };
        _contentScroll.Content = body;
    }

    // ==================== TAB 1: THEMES ====================
    private UIElement BuildThemesTab()
    {
        var root = new StackPanel();

        // Palette Grid
        var card1 = MakeSectionCard("Paletas Curadas", "Clique para aplicar instantaneamente no Hub, Widgets, Efeitos e Cursor");
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 5, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var pal in Themes.All)
        {
            bool sel = string.Equals(_cfg.ThemeName, pal.Name, StringComparison.OrdinalIgnoreCase);
            var tile = new WpfButton
            {
                Margin = new Thickness(4),
                Padding = new Thickness(10, 10, 10, 10),
                Background = new SolidColorBrush(pal.Surface),
                BorderBrush = sel ? new SolidColorBrush(pal.AccentA) : new SolidColorBrush(pal.Border),
                BorderThickness = new Thickness(sel ? 2.2 : 1),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            var sp = new StackPanel();
            var swatch = new Border
            {
                Height = 20, CornerRadius = new CornerRadius(6),
                Background = pal.AccentGradient(),
                Margin = new Thickness(0, 0, 0, 6)
            };
            sp.Children.Add(swatch);
            sp.Children.Add(new TextBlock { Text = pal.DisplayName, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = pal.TextPrimaryBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center });
            tile.Content = sp;
            ApplyRoundedButtonTemplate(tile, 12, sel ? pal.AccentA : pal.Border, sel ? 2.2 : 1);
            string name = pal.Name;
            tile.Click += (_, _) => { _cfg.ThemeName = name; Commit(); };
            grid.Children.Add(tile);
        }
        card1.Children.Add(grid);

        // Extract from wallpaper + Custom Hex
        var customRow = new StackPanel { Orientation = WpfOrientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        customRow.Children.Add(MakeActionButton("🎨 Extrair Tema do Wallpaper Atual", () =>
        {
            var (bg, ac) = WallpaperService.ExtractThemeColors(_cfg.WallpaperPath);
            _cfg.ThemeName = "Custom";
            _cfg.CustomBg = bg;
            _cfg.CustomAccent = ac;
            Commit();
        }, primary: true));

        var bgBox = MakeTextInput(_cfg.CustomBg, 86, "Fundo Hex");
        bgBox.Margin = new Thickness(12, 0, 6, 0);
        var acBox = MakeTextInput(_cfg.CustomAccent, 86, "Accent Hex");
        acBox.Margin = new Thickness(0, 0, 6, 0);
        var applyHex = MakeActionButton("Aplicar Custom", () =>
        {
            _cfg.ThemeName = "Custom";
            _cfg.CustomBg = bgBox.Text;
            _cfg.CustomAccent = acBox.Text;
            Commit();
        }, primary: false);
        customRow.Children.Add(bgBox);
        customRow.Children.Add(acBox);
        customRow.Children.Add(applyHex);
        card1.Children.Add(customRow);
        root.Children.Add(WrapCard(card1));

        // Surface & Global Look
        var card2 = MakeSectionCard("Estilo da Superfície & Comportamento", "Controla o visual dos cartões de todos os widgets no desktop");
        card2.Children.Add(MakeChipRow("Superfície", new[] { ("glass", "Glass / Vidro"), ("solid", "Sólido"), ("neon", "Neon Rim"), ("minimal", "Minimalista") }, _cfg.SurfaceStyle, v => { _cfg.SurfaceStyle = v; Commit(); }));
        card2.Children.Add(MakeSliderRow("Opacidade dos Widgets", _cfg.GlobalOpacity, 0.25, 1.0, v => $"{v * 100:0}%", v => { _cfg.GlobalOpacity = v; Commit(); }));
        card2.Children.Add(MakeToggleRow("Sombras suaves nos widgets", _cfg.WidgetShadows, v => { _cfg.WidgetShadows = v; Commit(); }));
        card2.Children.Add(MakeToggleRow("Travar posição dos widgets (evita arrastar sem querer)", _cfg.WidgetsLocked, v => { _cfg.WidgetsLocked = v; Commit(); }));
        card2.Children.Add(MakeToggleRow("Manter widgets sempre no topo (sobre janelas)", _cfg.AlwaysOnTopWidgets, v => { _cfg.AlwaysOnTopWidgets = v; Commit(); }));
        root.Children.Add(WrapCard(card2));

        return root;
    }

    // ==================== TAB 2: WIDGETS ====================
    private UIElement BuildWidgetsTab()
    {
        var root = new StackPanel();

        // 0. Unified Bento Frame / Edge AppBar Mode
        var wFrame = MakeSectionCard("⊞ Modo Moldura Unificada (Faixa Expandida / AppBar)", "Reúne Barra de Tarefas, Bandeja, Arquivos do Desktop e todos os Widgets dentro de uma única moldura com divisões — reservando espaço do Windows para nenhuma janela ficar por cima");
        wFrame.Children.Add(MakeToggleRow("Ativar Modo Moldura Unificada", _cfg.FrameModeEnabled, v => { _cfg.FrameModeEnabled = v; Commit(); }));
        wFrame.Children.Add(MakeChipRow("Posição na Tela", new[]
        {
            ("top", "▲ Topo (Faixa Fina)"),
            ("bottom", "▼ Baixo (Faixa Fina)"),
            ("left", "◀ Esquerda"),
            ("right", "▶ Direita"),
            ("floating", "⊞ Flutuante")
        }, _cfg.FrameDockEdge, v => { _cfg.FrameDockEdge = v; Commit(); }));

        var frameFlags = new WrapPanel { Margin = new Thickness(0, 4, 0, 6) };
        frameFlags.Children.Add(MakeInlineCheck("Reservar espaço na tela (janelas NÃO ficam por cima)", _cfg.FrameReserveWorkArea, v => { _cfg.FrameReserveWorkArea = v; Commit(); }));
        frameFlags.Children.Add(MakeInlineCheck("Incluir Barra de Tarefas & Bandeja", _cfg.FrameIncludeTaskbar, v => { _cfg.FrameIncludeTaskbar = v; Commit(); }));
        frameFlags.Children.Add(MakeInlineCheck("Incluir Arquivos do Desktop", _cfg.FrameIncludeFiles, v => { _cfg.FrameIncludeFiles = v; Commit(); }));
        frameFlags.Children.Add(MakeInlineCheck("Ocultar barra nativa do Windows", _cfg.TaskbarHideNative, v => { _cfg.TaskbarHideNative = v; Commit(); }));
        wFrame.Children.Add(frameFlags);

        wFrame.Children.Add(MakeChipRow("Estilo das Divisões", new[]
        {
            ("cards", "Cartões Separados"),
            ("lines", "Grade com Linhas"),
            ("seamless", "Vidro Suave")
        }, _cfg.FrameDividerStyle, v => { _cfg.FrameDividerStyle = v; Commit(); }));

        if (_cfg.FrameDockEdge is "top" or "bottom")
        {
            wFrame.Children.Add(MakeSliderRow("Altura da Faixa Fina (Topo / Baixo)", _cfg.FrameBarHeight, 46, 96, v => $"{v:0} px", v => { _cfg.FrameBarHeight = v; Commit(); }));
        }
        else if (_cfg.FrameDockEdge is "left" or "right")
        {
            wFrame.Children.Add(MakeSliderRow("Largura da Barra Lateral (Esquerda / Direita)", _cfg.FrameSideWidth, 185, 500, v => $"{v:0} px", v => { _cfg.FrameSideWidth = v; Commit(); }));
            wFrame.Children.Add(MakeSliderRow("Espaçamento entre Divisões", _cfg.FrameGap, 2, 18, v => $"{v:0} px", v => { _cfg.FrameGap = v; Commit(); }));
        }
        else
        {
            wFrame.Children.Add(MakeChipRow("Layout Flutuante", new[]
            {
                ("sidebar", "Lateral (1 Col)"),
                ("bento2", "Bento (2 Cols)"),
                ("bento3", "Ultrawide (3 Cols)"),
                ("strip", "Faixa Horizontal")
            }, _cfg.FrameLayout, v =>
            {
                _cfg.FrameLayout = v;
                _cfg.FrameWidth = v switch { "sidebar" => 310, "bento2" => 580, "bento3" => 860, "strip" => 1260, _ => 580 };
                Commit();
            }));
            double maxFrameW = Math.Max(600, SystemParameters.WorkArea.Width - 60);
            wFrame.Children.Add(MakeSliderRow("Largura da Moldura Flutuante", Math.Min(_cfg.FrameWidth, maxFrameW), 270, maxFrameW, v => $"{v:0} px", v => { _cfg.FrameWidth = v; Commit(); }));
            wFrame.Children.Add(MakeSliderRow("Espaçamento entre Divisões", _cfg.FrameGap, 2, 20, v => $"{v:0} px", v => { _cfg.FrameGap = v; Commit(); }));
            wFrame.Children.Add(MakeSliderRow("Escala", _cfg.FrameScale, 0.7, 1.5, v => $"{v:0.00}x", v => { _cfg.FrameScale = v; Commit(); }));
        }

        // Customizer list for slot order: Taskbar is immutable at center; other widgets move freely Left <-> Right around it!
        wFrame.Children.Add(new TextBlock { Text = "Ordem das Divisões (TaskBar fixa no centro; mova os outros widgets entre Esquerda e Direita):", FontSize = 11, Foreground = _theme.TextMutedBrush, Margin = new Thickness(0, 8, 0, 5) });
        var slotList = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        for (int i = 0; i < _cfg.FrameSlots.Count; i++)
        {
            int idx = i;
            var slot = _cfg.FrameSlots[i];
            bool isTaskbar = slot.Id == "taskbar";
            string lbl = slot.Id switch
            {
                "taskbar" => "🪟 Tarefas 🔒 CENTRO",
                "files" => "📁 Arquivos",
                "clock" => "⏱ Relógio",
                "weather" => "⛅ Clima",
                "system" => "⚡ Sistema",
                "player" => "🎵 Player",
                "calendar" => "📅 Calendário",
                "notes" => "📝 Notas",
                _ => slot.Id
            };
            var pill = new Border
            {
                Margin = new Thickness(0, 0, 6, 6),
                Padding = new Thickness(9, 4, isTaskbar ? 9 : 6, 4),
                CornerRadius = new CornerRadius(10),
                Background = isTaskbar
                    ? _theme.AccentGradient()
                    : new SolidColorBrush(ThemePalette.WithAlpha(_theme.Bg, 155)),
                BorderBrush = isTaskbar
                    ? _theme.AccentABrush
                    : new SolidColorBrush(ThemePalette.WithAlpha(_theme.Border, 145)),
                BorderThickness = new Thickness(1)
            };
            var pr = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            pr.Children.Add(new TextBlock
            {
                Text = lbl,
                FontSize = 11.5,
                FontWeight = isTaskbar ? FontWeights.ExtraBold : FontWeights.SemiBold,
                Foreground = isTaskbar ? _theme.OnAccentBrush : _theme.TextPrimaryBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, isTaskbar ? 0 : 6, 0)
            });

            if (!isTaskbar)
            {
                var bUp = MakeTopGlyphBtn("‹", "Mover para esquerda (ou cruzar para o lado esquerdo da TaskBar)", () =>
                {
                    if (idx > 0) { (_cfg.FrameSlots[idx], _cfg.FrameSlots[idx - 1]) = (_cfg.FrameSlots[idx - 1], _cfg.FrameSlots[idx]); Commit(); }
                });
                bUp.Width = 22; bUp.Height = 20; bUp.Margin = new Thickness(1, 0, 1, 0);
                var bDn = MakeTopGlyphBtn("›", "Mover para direita (ou cruzar para o lado direito da TaskBar)", () =>
                {
                    if (idx < _cfg.FrameSlots.Count - 1) { (_cfg.FrameSlots[idx], _cfg.FrameSlots[idx + 1]) = (_cfg.FrameSlots[idx + 1], _cfg.FrameSlots[idx]); Commit(); }
                });
                bDn.Width = 22; bDn.Height = 20; bDn.Margin = new Thickness(1, 0, 2, 0);
                pr.Children.Add(bUp); pr.Children.Add(bDn);

                if (_cfg.FrameDockEdge == "floating")
                {
                    var bSpan = MakeTopGlyphBtn(slot.Span >= 2 ? "2×" : "1×", "Alternar largura (1 ou 2 colunas)", () =>
                    {
                        slot.Span = slot.Span >= 2 ? 1 : 2;
                        Commit();
                    });
                    bSpan.Width = 26; bSpan.Height = 20; bSpan.Margin = new Thickness(1, 0, 0, 0);
                    if (slot.Span >= 2) { bSpan.Background = _theme.AccentGradient(); bSpan.Foreground = _theme.OnAccentBrush; }
                    pr.Children.Add(bSpan);
                }
            }

            pill.Child = pr;
            slotList.Children.Add(pill);
        }
        wFrame.Children.Add(slotList);

        var frameBtns = new StackPanel { Orientation = WpfOrientation.Horizontal };
        frameBtns.Children.Add(MakeActionButton("↺ Restaurar Ordem Automática", () =>
        {
            _cfg.FrameSlots = AppConfig.DefaultFrameSlots();
            Commit();
        }, false));
        wFrame.Children.Add(frameBtns);
        root.Children.Add(WrapCard(wFrame));

        // 1. Clock
        var w1 = MakeSectionCard("⏱ Relógio do Desktop", "Tipografia editorial ou anel radial");
        w1.Children.Add(MakeToggleRow("Ativar Relógio", _cfg.ClockEnabled, v => { _cfg.ClockEnabled = v; Commit(); }));
        w1.Children.Add(MakeChipRow("Estilo", new[] { ("grand", "Grand"), ("minimal", "Minimal"), ("split", "Split"), ("vertical", "Vertical"), ("ring", "Anel") }, _cfg.ClockStyle, v => { _cfg.ClockStyle = v; Commit(); }));
        w1.Children.Add(MakeChipRow("Fonte", new[] { ("Segoe UI", "Segoe"), ("Bahnschrift", "Bahnschrift"), ("Cascadia Mono", "Mono"), ("Georgia", "Serif"), ("Impact", "Bold") }, _cfg.ClockFont, v => { _cfg.ClockFont = v; Commit(); }));
        w1.Children.Add(MakeSliderRow("Escala", _cfg.ClockScale, 0.6, 2.0, v => $"{v:0.00}x", v => { _cfg.ClockScale = v; Commit(); }));
        var clockFlags = new StackPanel { Orientation = WpfOrientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        clockFlags.Children.Add(MakeInlineCheck("Formato 24h", _cfg.Clock24Hour, v => { _cfg.Clock24Hour = v; Commit(); }));
        clockFlags.Children.Add(MakeInlineCheck("Segundos", _cfg.ClockShowSeconds, v => { _cfg.ClockShowSeconds = v; Commit(); }));
        clockFlags.Children.Add(MakeInlineCheck("Mostrar Data", _cfg.ClockShowDate, v => { _cfg.ClockShowDate = v; Commit(); }));
        w1.Children.Add(clockFlags);
        root.Children.Add(WrapCard(w1));

        // 2. System Monitor
        var w2 = MakeSectionCard("⚡ Monitor de Sistema", "Telemetria em tempo real (CPU, RAM, Disco, Rede e Ping)");
        w2.Children.Add(MakeToggleRow("Ativar Monitor de Sistema", _cfg.SysEnabled, v => { _cfg.SysEnabled = v; Commit(); }));
        w2.Children.Add(MakeChipRow("Layout", new[] { ("card", "Cartão"), ("line", "Linha Compacta"), ("bars", "Barras Verticais") }, _cfg.SysStyle, v => { _cfg.SysStyle = v; Commit(); }));
        w2.Children.Add(MakeSliderRow("Escala", _cfg.SysScale, 0.6, 1.8, v => $"{v:0.00}x", v => { _cfg.SysScale = v; Commit(); }));
        var sysFlags = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        sysFlags.Children.Add(MakeInlineCheck("CPU", _cfg.SysShowCpu, v => { _cfg.SysShowCpu = v; Commit(); }));
        sysFlags.Children.Add(MakeInlineCheck("RAM", _cfg.SysShowRam, v => { _cfg.SysShowRam = v; Commit(); }));
        sysFlags.Children.Add(MakeInlineCheck("Disco", _cfg.SysShowDisk, v => { _cfg.SysShowDisk = v; Commit(); }));
        sysFlags.Children.Add(MakeInlineCheck("Rede", _cfg.SysShowNet, v => { _cfg.SysShowNet = v; Commit(); }));
        sysFlags.Children.Add(MakeInlineCheck("Ping", _cfg.SysShowPing, v => { _cfg.SysShowPing = v; Commit(); }));
        w2.Children.Add(sysFlags);
        root.Children.Add(WrapCard(w2));

        // 3. Weather
        var w3 = MakeSectionCard("⛅ Clima ao Vivo", "Previsão via Open-Meteo com gradiente de céu dinâmico");
        w3.Children.Add(MakeToggleRow("Ativar Clima", _cfg.WeatherEnabled, v => { _cfg.WeatherEnabled = v; Commit(); }));
        w3.Children.Add(MakeChipRow("Visual", new[] { ("sky", "Céu Dinâmico"), ("line", "Linha"), ("minimal", "Minimal") }, _cfg.WeatherStyle, v => { _cfg.WeatherStyle = v; Commit(); }));
        var cityRow = new StackPanel { Orientation = WpfOrientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var cityBox = MakeTextInput(_cfg.WeatherCity, 210, "Cidade (vazio = auto IP)");
        cityRow.Children.Add(cityBox);
        var btnCity = MakeActionButton("Atualizar Clima", () =>
        {
            _cfg.WeatherCity = cityBox.Text.Trim();
            _cfg.Save();
            _ = _weather.RefreshAsync(_cfg.WeatherCity);
        }, primary: true);
        btnCity.Margin = new Thickness(8, 0, 12, 0);
        cityRow.Children.Add(btnCity);
        cityRow.Children.Add(MakeInlineCheck("°F (Fahrenheit)", _cfg.WeatherFahrenheit, v => { _cfg.WeatherFahrenheit = v; Commit(); }));
        w3.Children.Add(cityRow);
        w3.Children.Add(MakeSliderRow("Escala", _cfg.WeatherScale, 0.6, 1.8, v => $"{v:0.00}x", v => { _cfg.WeatherScale = v; Commit(); }));
        root.Children.Add(WrapCard(w3));

        // 4. Calendar + Notes + Player
        var w4 = MakeSectionCard("📅 Calendário, Notas & Player", "Organize sua produtividade direto no papel de parede");
        w4.Children.Add(MakeToggleRow("Ativar Calendário", _cfg.CalendarEnabled, v => { _cfg.CalendarEnabled = v; Commit(); }));
        w4.Children.Add(MakeChipRow("Estilo Calendário", new[] { ("month", "Mês"), ("day", "Dia"), ("line", "Semana") }, _cfg.CalendarStyle, v => { _cfg.CalendarStyle = v; Commit(); }));
        w4.Children.Add(MakeToggleRow("Ativar Notas & Tarefas Interativas", _cfg.NotesEnabled, v => { _cfg.NotesEnabled = v; Commit(); }));
        w4.Children.Add(MakeToggleRow("Ativar Widget Player (Spotify / Vinil / Rádio)", _cfg.PlayerEnabled, v => { _cfg.PlayerEnabled = v; Commit(); }));
        w4.Children.Add(MakeChipRow("Estilo Player", new[] { ("vinyl", "Vinil Giratório"), ("card", "Cartão"), ("compact", "Compacto") }, _cfg.PlayerStyle, v => { _cfg.PlayerStyle = v; Commit(); }));
        root.Children.Add(WrapCard(w4));

        // 5. Desktop Folder Dock (macOS Style + File Type Grouping)
        var w5 = MakeSectionCard("📁 Visualizador de Desktop (Dock macOS & Agrupamento)", "Agrupa arquivos por tipo (.exe, .pdf, Pastas, Imagens...) em barra horizontal com ícones reais e rolagem");
        w5.Children.Add(MakeToggleRow("Ativar Dock / Visualizador de Desktop", _cfg.FolderEnabled, v => { _cfg.FolderEnabled = v; Commit(); }));
        w5.Children.Add(MakeChipRow("Visualização", new[]
        {
            ("dock", "Barra Dock (macOS)"),
            ("grouped", "Faixas por Tipo"),
            ("grid", "Grade Clássica")
        }, _cfg.FolderViewMode, v => { _cfg.FolderViewMode = v; Commit(); }));
        w5.Children.Add(MakeChipRow("Agrupamento de Arquivos", new[]
        {
            ("category", "Por Categoria (Apps, Pastas, PDF, Imagens...)"),
            ("extension", "Por Extensão (.exe, .lnk, .pdf, .png...)"),
            ("none", "Sem Agrupar")
        }, _cfg.FolderGroupBy, v => { _cfg.FolderGroupBy = v; Commit(); }));
        double maxDockW = Widgets.FolderWidget.MaxScreenDockWidth(_cfg.FolderScale);
        w5.Children.Add(MakeSliderRow("Largura da Barra Dock", Math.Min(_cfg.FolderDockWidth, maxDockW), 380, maxDockW, v => $"{v:0} px", v => { _cfg.FolderDockWidth = v; Commit(); }));
        var widthQuickRow = new StackPanel { Orientation = WpfOrientation.Horizontal, Margin = new Thickness(0, 2, 0, 6) };
        widthQuickRow.Children.Add(MakeActionButton("↔ Expandir Tela Toda", () =>
        {
            _cfg.FolderDockWidth = Widgets.FolderWidget.MaxScreenDockWidth(_cfg.FolderScale);
            _cfg.FolderX = 0.0;
            Commit();
        }, primary: true));
        var compactW = MakeActionButton("Compacta (780 px)", () =>
        {
            _cfg.FolderDockWidth = 780;
            _cfg.FolderX = 0.27;
            Commit();
        }, primary: false);
        compactW.Margin = new Thickness(8, 0, 0, 0);
        widthQuickRow.Children.Add(compactW);
        w5.Children.Add(widthQuickRow);
        w5.Children.Add(MakeSliderRow("Escala dos Ícones", _cfg.FolderScale, 0.7, 1.5, v => $"{v:0.00}x", v => { _cfg.FolderScale = v; Commit(); }));
        var dockFlags = new WrapPanel { Margin = new Thickness(0, 6, 0, 6) };
        dockFlags.Children.Add(MakeInlineCheck("Mostrar nomes dos arquivos", _cfg.FolderShowLabels, v => { _cfg.FolderShowLabels = v; Commit(); }));
        dockFlags.Children.Add(MakeInlineCheck("Incluir ícones do Desktop Público", _cfg.FolderIncludePublicDesktop, v => { _cfg.FolderIncludePublicDesktop = v; Commit(); }));
        w5.Children.Add(dockFlags);

        var fldRow = new StackPanel { Orientation = WpfOrientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        fldRow.Children.Add(MakeActionButton("📁 Escolher Pasta", () =>
        {
            using var dlg = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = _cfg.FolderPath };
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                _cfg.FolderPath = dlg.SelectedPath;
                _cfg.FolderEnabled = true;
                Commit();
            }
        }, primary: false));
        var resetDesk = MakeActionButton("🖥 Usar Desktop", () =>
        {
            _cfg.FolderPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            _cfg.FolderEnabled = true;
            Commit();
        }, primary: false);
        resetDesk.Margin = new Thickness(8, 0, 0, 0);
        fldRow.Children.Add(resetDesk);
        fldRow.Children.Add(new TextBlock { Text = _cfg.FolderPath, Foreground = _theme.TextMutedBrush, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) });
        w5.Children.Add(fldRow);
        root.Children.Add(WrapCard(w5));

        return root;
    }

    // ==================== TAB 3: LIVE EFFECTS ====================
    private UIElement BuildEffectsTab()
    {
        var root = new StackPanel();

        var c1 = MakeSectionCard("❄ Partículas no Desktop (Click-Through)", "Camada transparente por trás das janelas que não interfere nos cliques");
        c1.Children.Add(MakeChipRow("Efeito Ativo", new[]
        {
            ("none", "Desligado"),
            ("rain", "🌧 Chuva"),
            ("snow", "❄ Neve"),
            ("sparks", "🔥 Faíscas"),
            ("sakura", "🌸 Sakura"),
            ("starfield", "✦ Estrelas")
        }, _cfg.FxEffect, v => { _cfg.FxEffect = v; Commit(); }));
        c1.Children.Add(MakeSliderRow("Densidade de partículas", _cfg.FxDensity, 0.1, 1.0, v => $"{v * 100:0}%", v => { _cfg.FxDensity = v; Commit(); }));
        c1.Children.Add(MakeSliderRow("Velocidade", _cfg.FxSpeed, 0.25, 2.5, v => $"{v:0.0}x", v => { _cfg.FxSpeed = v; Commit(); }));
        c1.Children.Add(MakeSliderRow("Vento lateral", _cfg.FxWind, -1.0, 1.0, v => $"{v:+0.0;-0.0;0}", v => { _cfg.FxWind = v; Commit(); }));
        root.Children.Add(WrapCard(c1));

        var c2 = MakeSectionCard("📼 Camadas Retrô (VHS & Cyber Glitch)", "Combináveis com qualquer efeito de partículas");
        c2.Children.Add(MakeToggleRow("Ativar VHS (Linhas CRT & Tracking)", _cfg.FxVhsEnabled, v => { _cfg.FxVhsEnabled = v; Commit(); }));
        c2.Children.Add(MakeSliderRow("Intensidade VHS", _cfg.FxVhsStrength, 0.1, 1.0, v => $"{v * 100:0}%", v => { _cfg.FxVhsStrength = v; Commit(); }));
        c2.Children.Add(MakeToggleRow("Ativar Glitch (Distorção RGB periódica)", _cfg.FxGlitchEnabled, v => { _cfg.FxGlitchEnabled = v; Commit(); }));
        c2.Children.Add(MakeSliderRow("Frequência/Força Glitch", _cfg.FxGlitchStrength, 0.1, 1.0, v => $"{v * 100:0}%", v => { _cfg.FxGlitchStrength = v; Commit(); }));
        root.Children.Add(WrapCard(c2));

        return root;
    }

    // ==================== TAB 4: VISUALIZER ====================
    private UIElement BuildVisualizerTab()
    {
        var root = new StackPanel();
        var c1 = MakeSectionCard("〰 Visualizador de Áudio FFT (WASAPI Loopback)", "Reage automaticamente a qualquer som tocando no Windows (Spotify, YouTube, Rádio, Jogos)");
        c1.Children.Add(MakeToggleRow("Ativar Visualizador no Desktop", _cfg.VisEnabled, v => { _cfg.VisEnabled = v; Commit(); }));
        c1.Children.Add(MakeChipRow("Modo", new[]
        {
            ("bars", "Barras EQ"),
            ("wave", "Onda Suave"),
            ("mirror", "Espelho"),
            ("ring", "Anel Radial"),
            ("dots", "Matriz de Pontos")
        }, _cfg.VisMode, v => { _cfg.VisMode = v; Commit(); }));
        c1.Children.Add(MakeChipRow("Paleta de Cor", new[]
        {
            ("theme", "Tema Atual"),
            ("duo", "Gradiente Duo"),
            ("rainbow", "Arco-Íris"),
            ("mono", "Monocromático")
        }, _cfg.VisColorMode, v => { _cfg.VisColorMode = v; Commit(); }));
        c1.Children.Add(MakeSliderRow("Sensibilidade FFT", _cfg.VisSensitivity, 0.4, 2.8, v => $"{v:0.0}x", v => { _cfg.VisSensitivity = v; Commit(); }));
        c1.Children.Add(MakeSliderRow("Tamanho do Visualizador", _cfg.VisScale, 0.6, 2.0, v => $"{v:0.00}x", v => { _cfg.VisScale = v; Commit(); }));
        root.Children.Add(WrapCard(c1));
        return root;
    }

    // ==================== TAB 5: AUDIO & RADIO ====================
    private UIElement BuildAudioTab()
    {
        var root = new StackPanel();

        // Synced External Media (Spotify / Chrome / Edge / Windows SMTC)
        var ext = _sysMedia.Current;
        string syncSub = ext.HasSession
            ? $"{ext.SourceApp} · {(ext.IsPlaying ? "Tocando agora" : "Pausado")} — sincronizado automaticamente com o widget Player"
            : "Abra o Spotify, YouTube ou qualquer player no Windows para sincronizar automaticamente";
        var cSync = MakeSectionCard("🎵 Sincronização com Spotify & Mídia do Windows (SMTC)", syncSub);
        if (ext.HasSession)
        {
            var syncRow = new DockPanel { Margin = new Thickness(0, 2, 0, 4) };
            if (ext.CoverArt != null)
            {
                var art = new Border
                {
                    Width = 48, Height = 48, CornerRadius = new CornerRadius(10), ClipToBounds = true,
                    Margin = new Thickness(0, 0, 12, 0),
                    Child = new System.Windows.Controls.Image { Source = ext.CoverArt, Stretch = Stretch.UniformToFill }
                };
                syncRow.Children.Add(art);
            }
            var extBtns = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(extBtns, Dock.Right);
            extBtns.Children.Add(MakeActionButton("⏮", () => _ = _sysMedia.PreviousAsync(), false));
            var pp = MakeActionButton(ext.IsPlaying ? "⏸ Pausar" : "▶ Continuar", () => _ = _sysMedia.TogglePlayPauseAsync(), true);
            pp.Margin = new Thickness(6, 0, 6, 0);
            extBtns.Children.Add(pp);
            extBtns.Children.Add(MakeActionButton("⏭", () => _ = _sysMedia.NextAsync(), false));
            syncRow.Children.Add(extBtns);

            var meta = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            meta.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(ext.Title) ? ext.SourceApp : ext.Title, FontSize = 13.5, FontWeight = FontWeights.Bold, Foreground = _theme.TextPrimaryBrush, TextTrimming = TextTrimming.CharacterEllipsis });
            meta.Children.Add(new TextBlock { Text = $"{ext.Artist}  ·  {ext.SourceApp}", FontSize = 11.5, Foreground = _theme.AccentABrush, TextTrimming = TextTrimming.CharacterEllipsis });
            syncRow.Children.Add(meta);
            cSync.Children.Add(syncRow);
        }
        root.Children.Add(WrapCard(cSync));

        // Radio + Local Music
        var c1 = MakeSectionCard("📻 Rádio Online & Música Local", $"Tocando agora: {_media.CurrentTitle} — {_media.CurrentSubtitle}");
        var ctrlRow = new StackPanel { Orientation = WpfOrientation.Horizontal, Margin = new Thickness(0, 4, 0, 10) };
        ctrlRow.Children.Add(MakeActionButton(_media.IsPlaying ? "⏸ Pausar" : "▶ Tocar", () => _media.TogglePlayPause(), primary: true));
        var btnPrev = MakeActionButton("⏮ Anterior", () => _media.Prev(), false); btnPrev.Margin = new Thickness(6, 0, 0, 0);
        var btnNext = MakeActionButton("⏭ Próxima", () => _media.Next(), false); btnNext.Margin = new Thickness(6, 0, 0, 0);
        var btnStop = MakeActionButton("⏹ Parar", () => _media.Stop(), false); btnStop.Margin = new Thickness(6, 0, 0, 0);
        var btnLocal = MakeActionButton("📂 Pasta de MP3 Local", () =>
        {
            using var dlg = new System.Windows.Forms.FolderBrowserDialog();
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                _cfg.LocalMusicFolder = dlg.SelectedPath;
                _cfg.Save();
                int count = _media.LoadLocalFolder(dlg.SelectedPath);
                if (count == 0) System.Windows.MessageBox.Show("Nenhum arquivo de áudio encontrado nesta pasta.", "Velora");
                RenderCurrentTab();
            }
        }, false);
        btnLocal.Margin = new Thickness(12, 0, 0, 0);
        ctrlRow.Children.Add(btnPrev); ctrlRow.Children.Add(btnNext); ctrlRow.Children.Add(btnStop); ctrlRow.Children.Add(btnLocal);
        c1.Children.Add(ctrlRow);

        var stGrid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4 };
        foreach (var st in MediaRadioService.Stations)
        {
            bool active = !_media.IsLocalMode && _media.ActiveStationId == st.Id && (_media.IsPlaying || _media.IsLoading);
            var btn = new WpfButton
            {
                Margin = new Thickness(4), Padding = new Thickness(10, 8, 10, 8),
                Background = active ? new SolidColorBrush(ThemePalette.WithAlpha(_theme.AccentA, 55)) : new SolidColorBrush(ThemePalette.WithAlpha(_theme.Bg, 150)),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = st.Name, FontSize = 11.5, FontWeight = FontWeights.Bold, Foreground = active ? _theme.AccentABrush : _theme.TextPrimaryBrush });
            sp.Children.Add(new TextBlock { Text = st.Genre, FontSize = 9.5, Foreground = _theme.TextMutedBrush });
            btn.Content = sp;
            ApplyRoundedButtonTemplate(btn, 10, active ? _theme.AccentA : _theme.Border, active ? 1.6 : 1);
            string id = st.Id;
            btn.Click += (_, _) => { _cfg.RadioStationId = id; _cfg.Save(); _media.PlayStation(id); };
            stGrid.Children.Add(btn);
        }
        c1.Children.Add(stGrid);
        c1.Children.Add(MakeSliderRow("Volume do Player / Rádio", _cfg.RadioVolume, 0, 1, v => $"{v * 100:0}%", v =>
        {
            _cfg.RadioVolume = v;
            _media.SetVolume(v, _cfg.AudioMuted);
            _cfg.Save();
        }));
        root.Children.Add(WrapCard(c1));

        // Ambient Soundscape Mixer
        var c2 = MakeSectionCard("🌧 Mixer de Sons Ambientes (Síntese DSP em Tempo Real)", "Combine múltiplos canais simultâneos para foco, relaxamento ou imersão");
        var mixPresets = new StackPanel { Orientation = WpfOrientation.Horizontal, Margin = new Thickness(0, 2, 0, 10) };
        void ApplyMix(params (string k, double v)[] set)
        {
            foreach (var k in _cfg.AmbientVolumes.Keys.ToList()) _cfg.AmbientVolumes[k] = 0;
            foreach (var (k, v) in set) _cfg.AmbientVolumes[k] = v;
            _cfg.AudioMuted = false;
            Commit();
        }
        mixPresets.Children.Add(MakeActionButton("🌧 Chuva & Lareira", () => ApplyMix(("rain", 0.65), ("fire", 0.55)), false));
        var m2 = MakeActionButton("🎧 Foco Profundo", () => ApplyMix(("brown", 0.50), ("focus", 0.35), ("rain", 0.25)), false); m2.Margin = new Thickness(6, 0, 0, 0);
        var m3 = MakeActionButton("🌊 Noite na Praia", () => ApplyMix(("ocean", 0.70), ("night", 0.45), ("wind", 0.20)), false); m3.Margin = new Thickness(6, 0, 0, 0);
        var m4 = MakeActionButton("🔇 Zerar Mixer", () => ApplyMix(), false); m4.Margin = new Thickness(6, 0, 0, 0);
        mixPresets.Children.Add(m2); mixPresets.Children.Add(m3); mixPresets.Children.Add(m4);
        c2.Children.Add(mixPresets);

        c2.Children.Add(MakeSliderRow("Volume Master dos Ambientes", _cfg.MasterSoundVolume, 0, 1, v => $"{v * 100:0}%", v =>
        {
            _cfg.MasterSoundVolume = v;
            _ambient.ApplyVolumes(_cfg.AmbientVolumes, _cfg.MasterSoundVolume, _cfg.AudioMuted);
            _cfg.Save();
        }));

        var chGrid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var ch in AmbientSoundService.Channels)
        {
            double cur = _cfg.AmbientVolumes.TryGetValue(ch.Id, out var val) ? val : 0;
            string cid = ch.Id;
            var sRow = MakeSliderRow($"{ch.Icon}  {ch.Label}", cur, 0, 1, v => $"{v * 100:0}%", v =>
            {
                _cfg.AmbientVolumes[cid] = v;
                _ambient.ApplyVolumes(_cfg.AmbientVolumes, _cfg.MasterSoundVolume, _cfg.AudioMuted);
                _cfg.Save();
            });
            sRow.Margin = new Thickness(4, 2, 12, 2);
            chGrid.Children.Add(sRow);
        }
        c2.Children.Add(chGrid);
        root.Children.Add(WrapCard(c2));

        return root;
    }

    // ==================== TAB 6: WALLPAPER ====================
    private UIElement BuildWallpaperTab()
    {
        var root = new StackPanel();
        string curWall = !string.IsNullOrWhiteSpace(_cfg.WallpaperPath) && File.Exists(_cfg.WallpaperPath)
            ? _cfg.WallpaperPath
            : WallpaperService.GetCurrentWallpaperPath();

        var c1 = MakeSectionCard("🖼 Gerenciador & Filtros de Wallpaper", string.IsNullOrWhiteSpace(curWall) ? "Nenhum wallpaper selecionado" : curWall);

        // Preview thumbnail
        if (!string.IsNullOrWhiteSpace(curWall) && File.Exists(curWall))
        {
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.UriSource = new Uri(curWall);
                bi.DecodePixelWidth = 520;
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.EndInit();
                var imgWrap = new Border
                {
                    Height = 165, CornerRadius = new CornerRadius(12), ClipToBounds = true,
                    Margin = new Thickness(0, 6, 0, 12),
                    Child = new System.Windows.Controls.Image { Source = bi, Stretch = Stretch.UniformToFill }
                };
                c1.Children.Add(imgWrap);
            }
            catch { }
        }

        var btnRow = new StackPanel { Orientation = WpfOrientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        btnRow.Children.Add(MakeActionButton("📂 Escolher Imagem...", () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Imagens|*.jpg;*.jpeg;*.png;*.bmp;*.webp"
            };
            if (dlg.ShowDialog() == true)
            {
                _cfg.WallpaperPath = dlg.FileName;
                WallpaperService.SetWallpaper(dlg.FileName);
                Commit();
            }
        }, primary: true));

        var btnExtract = MakeActionButton("🎨 Sincronizar Tema com Wallpaper", () =>
        {
            var (bg, ac) = WallpaperService.ExtractThemeColors(curWall);
            _cfg.ThemeName = "Custom"; _cfg.CustomBg = bg; _cfg.CustomAccent = ac;
            Commit();
        }, false);
        btnExtract.Margin = new Thickness(8, 0, 0, 0);
        btnRow.Children.Add(btnExtract);
        c1.Children.Add(btnRow);

        c1.Children.Add(MakeSliderRow("Desfoque Frost (Blur)", _cfg.WallBlur, 0, 1, v => $"{v * 100:0}%", v => { _cfg.WallBlur = v; _cfg.Save(); }));
        c1.Children.Add(MakeSliderRow("Saturação de Cor", _cfg.WallSaturation, 0, 2.0, v => $"{v * 100:0}%", v => { _cfg.WallSaturation = v; _cfg.Save(); }));
        c1.Children.Add(MakeSliderRow("Granulação (Film Grain)", _cfg.WallGrain, 0, 1, v => $"{v * 100:0}%", v => { _cfg.WallGrain = v; _cfg.Save(); }));
        c1.Children.Add(MakeToggleRow("Espelhar Horizontalmente", _cfg.WallMirror, v => { _cfg.WallMirror = v; _cfg.Save(); }));

        var applyRow = new StackPanel { Orientation = WpfOrientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        applyRow.Children.Add(MakeActionButton("✨ Aplicar Filtros no Desktop", () =>
        {
            if (string.IsNullOrWhiteSpace(_cfg.WallpaperPath)) _cfg.WallpaperPath = WallpaperService.GetCurrentWallpaperPath();
            WallpaperService.ApplyFiltersAndSet(_cfg.WallpaperPath, _cfg.WallBlur, _cfg.WallSaturation, _cfg.WallGrain, _cfg.WallMirror);
            Commit();
        }, primary: true));
        var resetWall = MakeActionButton("↺ Zerar Filtros", () =>
        {
            _cfg.WallBlur = 0; _cfg.WallSaturation = 1.0; _cfg.WallGrain = 0; _cfg.WallMirror = false;
            if (!string.IsNullOrWhiteSpace(_cfg.WallpaperPath) && File.Exists(_cfg.WallpaperPath))
                WallpaperService.SetWallpaper(_cfg.WallpaperPath);
            Commit();
        }, false);
        resetWall.Margin = new Thickness(8, 0, 0, 0);
        applyRow.Children.Add(resetWall);
        c1.Children.Add(applyRow);

        root.Children.Add(WrapCard(c1));
        return root;
    }

    // ==================== TAB 7: SYSTEM & CURSOR ====================
    private UIElement BuildSystemTab()
    {
        var root = new StackPanel();

        // NEW: Windows Taskbar as a Widget (Both Native Pill/Glass + Floating Island Replacement)
        var cBar = MakeSectionCard("🪟 Barra de Tarefas Estilo Widget", "Transforme a barra nativa do Windows em ilha/vidro OU use a Barra Flutuante do Velora (com restauração automática ao sair)");
        cBar.Children.Add(MakeChipRow("Estilo da Barra Nativa do Windows", new[]
        {
            ("default", "Padrão Windows"),
            ("transparent", "Transparente"),
            ("acrylic", "Acrílico (Tema)"),
            ("pill", "Ilha Arredondada (Widget)")
        }, _cfg.NativeTaskbarStyle, v =>
        {
            _cfg.NativeTaskbarStyle = v;
            Commit();
            TaskbarStylerService.ApplyNativeTaskbar(_cfg, _theme, force: true);
        }));
        if (_cfg.NativeTaskbarStyle == "pill")
        {
            cBar.Children.Add(MakeSliderRow("Largura da Ilha Nativa", _cfg.NativeTaskbarPillPercent, 0.38, 0.96, v => $"{v * 100:0}% da tela", v =>
            {
                _cfg.NativeTaskbarPillPercent = v;
                _cfg.Save();
                TaskbarStylerService.ApplyNativeTaskbar(_cfg, _theme, force: true);
            }));
        }

        cBar.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(ThemePalette.WithAlpha(_theme.Border, 100)), Margin = new Thickness(0, 10, 0, 10) });

        cBar.Children.Add(MakeToggleRow("Ativar Velora Taskbar Widget (Ilha Flutuante com Apps Abertos, Iniciar, Spotify e Relógio)", _cfg.TaskbarWidgetEnabled, v => { _cfg.TaskbarWidgetEnabled = v; Commit(); }));
        cBar.Children.Add(MakeChipRow("Posição da Barra Flutuante", new[]
        {
            ("bottom", "Rodapé Central"),
            ("top", "Topo Central"),
            ("free", "Livre (Arrastável)")
        }, _cfg.TaskbarWidgetDock, v => { _cfg.TaskbarWidgetDock = v; Commit(); }));
        cBar.Children.Add(MakeSliderRow("Escala da Barra Flutuante", _cfg.TaskbarWidgetScale, 0.75, 1.45, v => $"{v:0.00}x", v => { _cfg.TaskbarWidgetScale = v; Commit(); }));

        var tbFlags = new WrapPanel { Margin = new Thickness(0, 4, 0, 6) };
        tbFlags.Children.Add(MakeInlineCheck("Sempre no topo (sobre janelas)", _cfg.TaskbarWidgetTopmost, v => { _cfg.TaskbarWidgetTopmost = v; Commit(); }));
        tbFlags.Children.Add(MakeInlineCheck("Ocultar barra nativa enquanto ativa", _cfg.TaskbarHideNative, v => { _cfg.TaskbarHideNative = v; Commit(); }));
        tbFlags.Children.Add(MakeInlineCheck("Ícones da Bandeja (Tray)", _cfg.TaskbarWidgetShowTray, v => { _cfg.TaskbarWidgetShowTray = v; Commit(); }));
        tbFlags.Children.Add(MakeInlineCheck("Mini Spotify/Mídia", _cfg.TaskbarWidgetShowMedia, v => { _cfg.TaskbarWidgetShowMedia = v; Commit(); }));
        tbFlags.Children.Add(MakeInlineCheck("Mini CPU/RAM", _cfg.TaskbarWidgetShowSystem, v => { _cfg.TaskbarWidgetShowSystem = v; Commit(); }));
        cBar.Children.Add(tbFlags);

        var restoreBarBtn = MakeActionButton("↺ Restaurar Barra Nativa do Windows", () =>
        {
            _cfg.NativeTaskbarStyle = "default";
            _cfg.TaskbarHideNative = false;
            TaskbarStylerService.RestoreNativeTaskbar();
            Commit();
        }, false);
        cBar.Children.Add(restoreBarBtn);
        root.Children.Add(WrapCard(cBar));

        var c1 = MakeSectionCard("🖱 Skins de Cursor do Windows", "Renderização procedural vetorial com restauração garantida ao fechar o Velora");
        c1.Children.Add(MakeToggleRow("Ativar Cursor Personalizado", _cfg.CursorEnabled, v => { _cfg.CursorEnabled = v; Commit(); }));
        c1.Children.Add(MakeChipRow("Formato", new[]
        {
            ("arrow", "Seta Sleek"),
            ("comet", "Cometa"),
            ("shard", "Cristal"),
            ("halo", "Halo Ring"),
            ("neon", "Neon Outline"),
            ("pixel3d", "Pixel Retrô")
        }, _cfg.CursorShape, v => { _cfg.CursorShape = v; Commit(); }));
        c1.Children.Add(MakeSliderRow("Escala do Cursor", _cfg.CursorScale, 0.75, 1.75, v => $"{v:0.00}x", v => { _cfg.CursorScale = v; Commit(); }));
        var curBtns = new StackPanel { Orientation = WpfOrientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        curBtns.Children.Add(MakeActionButton("↺ Restaurar Cursor Padrão do Windows", () =>
        {
            _cfg.CursorEnabled = false;
            CursorSkinService.RestoreSystemCursors();
            Commit();
        }, false));
        c1.Children.Add(curBtns);
        root.Children.Add(WrapCard(c1));

        var c2 = MakeSectionCard("🖥 Controles do Desktop & Windows", "Integração direta com Shell32, DefView e Registro do Windows");
        c2.Children.Add(MakeToggleRow("Ocultar Ícones da Área de Trabalho (Desktop limpo)", _cfg.HideDesktopIcons, v =>
        {
            _cfg.HideDesktopIcons = v;
            SystemControls.SetDesktopIconsHidden(v);
            _cfg.Save();
        }));
        c2.Children.Add(MakeToggleRow("Auto-Ocultar Barra de Tarefas", _cfg.TaskbarAutoHide, v =>
        {
            _cfg.TaskbarAutoHide = v;
            SystemControls.SetTaskbarAutoHide(v);
            _cfg.Save();
        }));
        c2.Children.Add(MakeToggleRow("Modo Escuro do Windows", SystemControls.GetWindowsDarkMode(), v => SystemControls.SetWindowsDarkMode(v)));
        c2.Children.Add(MakeToggleRow("Transparência Nativa do Windows", SystemControls.GetWindowsTransparency(), v => SystemControls.SetWindowsTransparency(v)));
        c2.Children.Add(MakeToggleRow("Iniciar Velora automaticamente com o Windows", _cfg.AutostartEnabled, v =>
        {
            _cfg.AutostartEnabled = v;
            SystemControls.SetAutostart(v);
            _cfg.Save();
        }));

        var rst = MakeActionButton("🛡 Restaurar Ícones, Barra de Tarefas e Cursor", () =>
        {
            _restoreDesktop();
            RenderCurrentTab();
        }, false);
        rst.Margin = new Thickness(0, 10, 0, 0);
        c2.Children.Add(rst);
        root.Children.Add(WrapCard(c2));

        return root;
    }

    // ==================== TAB 8: PROFILES & CODES ====================
    private UIElement BuildProfilesTab()
    {
        var root = new StackPanel();

        var c1 = MakeSectionCard("✨ Presets Prontos (1 Clique)", "Aplique um setup completo de tema, widgets, efeitos e visualizador");
        var pGrid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var pr in BuiltinPresets.All)
        {
            var card = new Border
            {
                Margin = new Thickness(4), Padding = new Thickness(12),
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(ThemePalette.WithAlpha(_theme.Bg, 155)),
                BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(_theme.Border, 140)),
                BorderThickness = new Thickness(1)
            };
            var dp = new DockPanel();
            var dot = new Border { Width = 10, Height = 36, CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(ThemePalette.Parse(pr.AccentHex)), Margin = new Thickness(0, 0, 10, 0) };
            dp.Children.Add(dot);
            var btn = MakeActionButton("Aplicar", () => { pr.Apply(_cfg); Commit(); }, primary: true);
            btn.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(btn, Dock.Right);
            dp.Children.Add(btn);
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock { Text = pr.Name, FontSize = 13, FontWeight = FontWeights.Bold, Foreground = _theme.TextPrimaryBrush });
            info.Children.Add(new TextBlock { Text = pr.Description, FontSize = 10.5, Foreground = _theme.TextMutedBrush, TextWrapping = TextWrapping.Wrap });
            dp.Children.Add(info);
            card.Child = dp;
            pGrid.Children.Add(card);
        }
        c1.Children.Add(pGrid);
        root.Children.Add(WrapCard(c1));

        var c2 = MakeSectionCard("🔗 Código Compartilhável (Gzip + Crockford Base32) & Arquivo .velora", "Compartilhe seu setup inteiro com amigos ou faça backup");
        string currentCode = ProfileCode.ExportCode(_cfg);
        var codeBox = new WpfTextBox
        {
            Text = currentCode,
            Height = 82, TextWrapping = TextWrapping.Wrap, AcceptsReturn = false,
            Background = new SolidColorBrush(ThemePalette.WithAlpha(_theme.Bg, 185)),
            Foreground = _theme.AccentABrush,
            BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(_theme.Border, 160)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10),
            FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11,
            Margin = new Thickness(0, 6, 0, 10)
        };
        c2.Children.Add(codeBox);

        var row = new WrapPanel();
        row.Children.Add(MakeActionButton("📋 Copiar Código", () =>
        {
            System.Windows.Clipboard.SetText(ProfileCode.ExportCode(_cfg));
            System.Windows.MessageBox.Show("Código VELORA1 copiado para a área de transferência!", "Velora");
        }, primary: true));

        var btnImp = MakeActionButton("📥 Importar Código Acima", () =>
        {
            if (ProfileCode.TryImportCode(codeBox.Text, out var loaded, out var err) && loaded != null)
            {
                CopyConfigInto(loaded, _cfg);
                Commit();
                System.Windows.MessageBox.Show("Perfil importado e aplicado com sucesso!", "Velora");
            }
            else System.Windows.MessageBox.Show(err, "Erro ao importar");
        }, false);
        btnImp.Margin = new Thickness(8, 0, 0, 0);

        var btnSaveFile = MakeActionButton("💾 Exportar .velora", () =>
        {
            var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Perfil Velora|*.velora", FileName = $"MeuSetup_{_cfg.ThemeName}.velora" };
            if (dlg.ShowDialog() == true)
            {
                ProfileCode.SaveToFile(dlg.FileName, _cfg, Path.GetFileNameWithoutExtension(dlg.FileName));
                System.Windows.MessageBox.Show("Arquivo .velora salvo!", "Velora");
            }
        }, false);
        btnSaveFile.Margin = new Thickness(8, 0, 0, 0);

        var btnLoadFile = MakeActionButton("📂 Abrir .velora", () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Perfil Velora|*.velora" };
            if (dlg.ShowDialog() == true)
            {
                if (ProfileCode.TryLoadFromFile(dlg.FileName, out var loaded, out var err) && loaded != null)
                {
                    CopyConfigInto(loaded, _cfg);
                    Commit();
                }
                else System.Windows.MessageBox.Show(err, "Erro ao abrir arquivo");
            }
        }, false);
        btnLoadFile.Margin = new Thickness(8, 0, 0, 0);

        row.Children.Add(btnImp); row.Children.Add(btnSaveFile); row.Children.Add(btnLoadFile);
        c2.Children.Add(row);
        root.Children.Add(WrapCard(c2));

        return root;
    }

    private void RandomizeSetup()
    {
        var rng = Random.Shared;
        _cfg.ThemeName = Themes.All[rng.Next(Themes.All.Count)].Name;
        _cfg.SurfaceStyle = new[] { "glass", "solid", "neon" }[rng.Next(3)];
        _cfg.ClockStyle = new[] { "grand", "minimal", "split", "vertical", "ring" }[rng.Next(5)];
        _cfg.SysStyle = new[] { "card", "line", "bars" }[rng.Next(3)];
        _cfg.WeatherStyle = new[] { "sky", "line", "minimal" }[rng.Next(3)];
        _cfg.FxEffect = new[] { "none", "rain", "snow", "sparks", "sakura", "starfield" }[rng.Next(6)];
        _cfg.VisMode = new[] { "bars", "wave", "mirror", "ring", "dots" }[rng.Next(5)];
        Commit();
    }

    private static void CopyConfigInto(AppConfig src, AppConfig dst)
    {
        foreach (var p in typeof(AppConfig).GetProperties())
            if (p.CanRead && p.CanWrite)
                p.SetValue(dst, p.GetValue(src));
        dst.EnsureDefaults();
    }

    private void Commit()
    {
        _cfg.Save();
        _applyAll();
    }

    // ==================== UI COMPONENT BUILDERS ====================
    private StackPanel MakeSectionCard(string title, string subtitle)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.Bold, Foreground = _theme.TextPrimaryBrush });
        sp.Children.Add(new TextBlock { Text = subtitle, FontSize = 11, Foreground = _theme.TextMutedBrush, Margin = new Thickness(0, 1, 0, 10) });
        return sp;
    }

    private Border WrapCard(UIElement child) => new()
    {
        Background = new SolidColorBrush(ThemePalette.WithAlpha(_theme.Surface, 180)),
        BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(_theme.Border, 145)),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(14),
        Padding = new Thickness(16, 14, 16, 14),
        Margin = new Thickness(0, 0, 0, 14),
        Child = child
    };

    private UIElement MakeToggleRow(string label, bool value, Action<bool> onChanged)
    {
        var dp = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
        var btn = new WpfButton
        {
            Width = 44, Height = 24, Cursor = System.Windows.Input.Cursors.Hand,
            Background = value ? _theme.AccentABrush : new SolidColorBrush(ThemePalette.WithAlpha(_theme.Border, 150))
        };
        var knob = new Border
        {
            Width = 18, Height = 18, CornerRadius = new CornerRadius(99),
            Background = new SolidColorBrush(value ? _theme.OnAccent : Colors.White),
            HorizontalAlignment = value ? System.Windows.HorizontalAlignment.Right : System.Windows.HorizontalAlignment.Left,
            Margin = new Thickness(3, 0, 3, 0)
        };
        btn.Content = knob;
        ApplyRoundedButtonTemplate(btn, 99);
        btn.Click += (_, _) => onChanged(!value);
        DockPanel.SetDock(btn, Dock.Right);
        dp.Children.Add(btn);
        dp.Children.Add(new TextBlock { Text = label, FontSize = 12.5, Foreground = _theme.TextPrimaryBrush, VerticalAlignment = VerticalAlignment.Center });
        return dp;
    }

    private UIElement MakeChipRow(string label, (string val, string text)[] options, string current, Action<string> onSelect)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 6, 0, 6) };
        sp.Children.Add(new TextBlock { Text = label, FontSize = 11.5, Foreground = _theme.TextMutedBrush, Margin = new Thickness(0, 0, 0, 5) });
        var wp = new WrapPanel();
        foreach (var (val, text) in options)
        {
            bool sel = string.Equals(val, current, StringComparison.OrdinalIgnoreCase);
            var btn = new WpfButton
            {
                Content = text,
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(0, 0, 6, 6),
                FontSize = 11.5,
                FontWeight = sel ? FontWeights.Bold : FontWeights.Normal,
                Background = sel ? _theme.AccentGradient() : new SolidColorBrush(ThemePalette.WithAlpha(_theme.Bg, 140)),
                Foreground = sel ? _theme.OnAccentBrush : _theme.TextPrimaryBrush,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            ApplyRoundedButtonTemplate(btn, 99, sel ? _theme.AccentA : _theme.Border, 1);
            string captured = val;
            btn.Click += (_, _) => onSelect(captured);
            wp.Children.Add(btn);
        }
        sp.Children.Add(wp);
        return sp;
    }

    private StackPanel MakeSliderRow(string label, double value, double min, double max, Func<double, string> fmt, Action<double> onChanged)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
        var top = new DockPanel();
        var valTxt = new TextBlock { Text = fmt(value), FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = _theme.AccentABrush };
        DockPanel.SetDock(valTxt, Dock.Right);
        top.Children.Add(valTxt);
        top.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = _theme.TextPrimaryBrush });
        sp.Children.Add(top);

        var slider = new Slider
        {
            Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max),
            Margin = new Thickness(0, 3, 0, 0),
            IsMoveToPointEnabled = true
        };
        slider.ValueChanged += (_, e) =>
        {
            valTxt.Text = fmt(e.NewValue);
            onChanged(e.NewValue);
        };
        sp.Children.Add(slider);
        return sp;
    }

    private WpfCheckBox MakeInlineCheck(string label, bool isChecked, Action<bool> onChanged)
    {
        var cb = new WpfCheckBox
        {
            Content = label, IsChecked = isChecked,
            Foreground = _theme.TextPrimaryBrush, FontSize = 12,
            Margin = new Thickness(0, 0, 14, 4),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        cb.Click += (_, _) => onChanged(cb.IsChecked == true);
        return cb;
    }

    private WpfTextBox MakeTextInput(string value, double width, string tooltip) => new()
    {
        Text = value, Width = width, Height = 30, ToolTip = tooltip,
        Background = new SolidColorBrush(ThemePalette.WithAlpha(_theme.Bg, 175)),
        Foreground = _theme.TextPrimaryBrush,
        CaretBrush = _theme.AccentABrush,
        BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(_theme.Border, 165)),
        BorderThickness = new Thickness(1),
        Padding = new Thickness(8, 4, 8, 4),
        VerticalContentAlignment = VerticalAlignment.Center,
        FontSize = 12
    };

    private WpfButton MakeActionButton(string text, Action onClick, bool primary)
    {
        var btn = new WpfButton
        {
            Content = text,
            Padding = new Thickness(14, 7, 14, 7),
            FontSize = 12,
            FontWeight = primary ? FontWeights.Bold : FontWeights.Medium,
            Background = primary ? _theme.AccentGradient() : new SolidColorBrush(ThemePalette.WithAlpha(_theme.Bg, 165)),
            Foreground = primary ? _theme.OnAccentBrush : _theme.TextPrimaryBrush,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        ApplyRoundedButtonTemplate(btn, 10, primary ? _theme.AccentA : _theme.Border, 1);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private WpfButton MakeTopGlyphBtn(string glyph, string tip, Action onClick)
    {
        var btn = new WpfButton
        {
            Content = glyph, Width = 32, Height = 28, Margin = new Thickness(4, 0, 0, 0),
            ToolTip = tip, FontSize = 12,
            Background = new SolidColorBrush(ThemePalette.WithAlpha(_theme.Border, 75)),
            Foreground = _theme.TextPrimaryBrush,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        ApplyRoundedButtonTemplate(btn, 8);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static void ApplyRoundedButtonTemplate(WpfButton btn, double radius, WpfColor? border = null, double borderW = 0)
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
        cp.SetValue(HorizontalAlignmentProperty, new TemplateBindingExtension(HorizontalContentAlignmentProperty));
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        fe.AppendChild(cp);
        tpl.VisualTree = fe;
        btn.Template = tpl;
    }
}
