using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Velora.Core;
using Velora.Services;
using Velora.UI;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfButton = System.Windows.Controls.Button;
using WpfColor = System.Windows.Media.Color;
using WpfImage = System.Windows.Controls.Image;
using WpfOrientation = System.Windows.Controls.Orientation;

namespace Velora.Widgets;

/// <summary>
/// Floating Island Taskbar Widget: Start Menu, Pinned Apps, Live Running Windows (real icons + active indicator + focus/minimize),
/// Mini Spotify/Media status, Mini CPU/RAM telemetry, Full System Tray (live tray apps + overflow popup + Wi-Fi + Volume wheel + Battery + Notifications),
/// Clock/Date, and Show Desktop.
/// </summary>
public sealed class TaskbarWidget : WidgetShellWindow
{
    private readonly SysMonitorService _sysMon;
    private readonly SystemMediaSessionService _sysMedia;
    private StackPanel? _appsPanel;
    private StackPanel? _trayInlinePanel;
    private WpfButton? _trayChevronBtn;
    private WpfButton? _netBtn;
    private WpfButton? _volBtn;
    private WpfButton? _batBtn;
    private Popup? _trayPopup;
    private WrapPanel? _trayPopupGrid;
    private TextBlock? _trayPopupHeader;

    private TextBlock? _clockTxt;
    private TextBlock? _dateTxt;
    private TextBlock? _sysTxt;
    private WpfButton? _mediaPill;

    private string _lastWindowSig = "";
    private string _lastTraySig = "";
    private List<TrayAppItem> _trayApps = new();
    private int _tickCount;

    public Action? OpenHubAction { get; set; }

    public TaskbarWidget(AppConfig cfg, ThemePalette theme, SysMonitorService sysMon, SystemMediaSessionService sysMedia)
        : base(cfg, theme)
    {
        _sysMon = sysMon;
        _sysMedia = sysMedia;
        _sysMedia.Changed += () => Dispatcher.Invoke(UpdateStatusPills);
        NativeTrayHostService.IconsChanged += () => Dispatcher.BeginInvoke(() => { if (IsVisible) RefreshTrayAppsAsync(force: true); });
        NativeTrayHostService.IconsChanged += () => Dispatcher.BeginInvoke(() => { if (IsVisible) RefreshTrayAppsAsync(force: true); });
        ApplyConfig(theme);
    }

    protected override (double X, double Y) GetPositionFraction() => (Cfg.TaskbarWidgetX, Cfg.TaskbarWidgetY);
    protected override void SetPositionFraction(double x, double y) { Cfg.TaskbarWidgetX = x; Cfg.TaskbarWidgetY = y; }
    protected override double GetWidgetScale() => Cfg.TaskbarWidgetScale;
    protected override bool IsWidgetEnabled() => Cfg.TaskbarWidgetEnabled;
    protected override void SetWidgetEnabled(bool enabled) => Cfg.TaskbarWidgetEnabled = enabled;

    public override void ApplyConfig(ThemePalette theme)
    {
        base.ApplyConfig(theme);
        if (IsWidgetEnabled())
        {
            Topmost = Cfg.TaskbarWidgetTopmost;
            Win32Interop.SetTopmost(this, Cfg.TaskbarWidgetTopmost);
            SnapIfConfigured();
        }
    }

    private void SnapIfConfigured()
    {
        string dock = (Cfg.TaskbarWidgetDock ?? "bottom").ToLowerInvariant();
        if (dock == "free") return;

        UpdateLayout();
        double sw = SystemParameters.PrimaryScreenWidth;
        double sh = SystemParameters.PrimaryScreenHeight;
        double w = ActualWidth > 50 ? ActualWidth : 680;
        double h = ActualHeight > 20 ? ActualHeight : 72;

        Left = Math.Max(0, (sw - w) / 2);
        Top = dock == "top" ? 6 : Math.Max(0, sh - h - (Cfg.TaskbarHideNative ? 8 : 52));
    }

    protected override void RebuildContent()
    {
        CardBorder.CornerRadius = new CornerRadius(24);
        CardBorder.Padding = new Thickness(12, 7, 12, 7);

        var row = new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        // 1. Start Menu + Velora Hub buttons
        row.Children.Add(MakeIslandBtn("⊞", "Menu Iniciar (Win)", () => TaskbarStylerService.ToggleStartMenu(), accent: true));
        row.Children.Add(MakeIslandBtn("V", "Abrir Velora Hub", () => OpenHubAction?.Invoke(), accent: false));
        row.Children.Add(MakeSeparator());

        // 2. Live Running Windows + Pinned Apps (fixed-width scrollable strip with authentic Apple macOS Dock wave!)
        bool isTopDock = string.Equals(Cfg.TaskbarWidgetDock, "top", StringComparison.OrdinalIgnoreCase);
        var appsScroll = new ScrollViewer
        {
            Width = 340,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalAlignment = VerticalAlignment.Center
        };
        appsScroll.PreviewMouseWheel += (s, e) =>
        {
            if (s is ScrollViewer sv) { sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta * 0.85); e.Handled = true; }
        };
        _appsPanel = new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 4, 2, 2)
        };
        _ = new AppleDockAnimator(_appsPanel, maxScale: 1.40, liftPx: 8.0, sigmaPx: 58.0, liftDownward: isTopDock);
        appsScroll.Content = _appsPanel;
        row.Children.Add(appsScroll);
        row.Children.Add(MakeSeparator());

        // 3. Optional Mini Spotify/Media Pill (fixed width so song title changes never resize bar)
        if (Cfg.TaskbarWidgetShowMedia)
        {
            _mediaPill = new WpfButton
            {
                Width = 148,
                Height = 30,
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(2, 0, 4, 0),
                Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 130)),
                Foreground = Theme.TextPrimaryBrush,
                FontSize = 11,
                Cursor = System.Windows.Input.Cursors.Hand,
                Opacity = 0.55,
                Content = "♫ Mídia"
            };
            ApplyRounded(_mediaPill, 99, Theme.AccentA, 1);
            _mediaPill.Click += (_, _) => _ = _sysMedia.TogglePlayPauseAsync();
            row.Children.Add(_mediaPill);
        }
        else _mediaPill = null;

        // 4. Optional Mini CPU/RAM telemetry (fixed width)
        if (Cfg.TaskbarWidgetShowSystem)
        {
            _sysTxt = new TextBlock
            {
                Width = 146,
                TextAlignment = TextAlignment.Center,
                FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas, Segoe UI"),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.TextMutedBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 6, 0)
            };
            row.Children.Add(_sysTxt);
        }
        else _sysTxt = null;

        // 5. System Tray Section (Overflow ^ + Live Tray App Icons + Network + Volume + Battery + Notifications)
        if (Cfg.TaskbarWidgetShowTray)
        {
            _trayChevronBtn = MakeTrayGlyphBtn("⌃", "Ícones ocultos da bandeja", ToggleTrayPopup);
            row.Children.Add(_trayChevronBtn);

            _trayInlinePanel = new StackPanel
            {
                Width = 155,
                Orientation = WpfOrientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 2, 0)
            };
            _ = new AppleDockAnimator(_trayInlinePanel, maxScale: 1.25, liftPx: 4.5, sigmaPx: 40.0, liftDownward: isTopDock);
            row.Children.Add(_trayInlinePanel);

            _netBtn = MakeTrayGlyphBtn("🌐", "Rede — clique para Configurações Rápidas (Win+A)", SystemTrayService.OpenQuickSettings);
            row.Children.Add(_netBtn);

            _volBtn = MakeTrayGlyphBtn("🔊", "Volume — clique para mutar · scroll ajusta volume", () =>
            {
                SystemTrayService.ToggleMute();
                UpdateTraySystemIcons();
            });
            _volBtn.MouseWheel += (_, e) =>
            {
                SystemTrayService.StepMasterVolume(e.Delta > 0 ? 0.04f : -0.04f);
                UpdateTraySystemIcons();
                e.Handled = true;
            };
            _volBtn.MouseRightButtonUp += (_, e) =>
            {
                SystemTrayService.OpenQuickSettings();
                e.Handled = true;
            };
            row.Children.Add(_volBtn);

            _batBtn = MakeTrayGlyphBtn("🔋", "Bateria", SystemTrayService.OpenQuickSettings);
            _batBtn.Visibility = Visibility.Collapsed;
            row.Children.Add(_batBtn);

            var notifBtn = MakeTrayGlyphBtn("🔔", "Notificações e Calendário (Win+N)", SystemTrayService.OpenNotificationCenter);
            row.Children.Add(notifBtn);

            BuildTrayPopup();
            row.Children.Add(MakeSeparator());
        }
        else
        {
            _trayChevronBtn = null;
            _trayInlinePanel = null;
            _netBtn = null;
            _volBtn = null;
            _batBtn = null;
            _trayPopup = null;
        }

        // 6. Clock + Date + Show Desktop (fixed clock width)
        var clockBox = new StackPanel { Width = 50, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 6, 0), Cursor = System.Windows.Input.Cursors.Hand };
        clockBox.MouseLeftButtonUp += (_, _) => SystemTrayService.OpenNotificationCenter();
        _clockTxt = new TextBlock { FontSize = 13.5, FontWeight = FontWeights.Bold, Foreground = Theme.TextPrimaryBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
        _dateTxt = new TextBlock { FontSize = 9.5, Foreground = Theme.TextMutedBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0, -1, 0, 0) };
        clockBox.Children.Add(_clockTxt);
        clockBox.Children.Add(_dateTxt);
        row.Children.Add(clockBox);

        row.Children.Add(MakeIslandBtn("▭", "Mostrar Área de Trabalho (Win+D)", () => TaskbarStylerService.ToggleShowDesktop(), accent: false));

        ContentHost.Child = row;
        _lastWindowSig = "";
        _lastTraySig = "";
        RefreshRunningApps();
        RefreshTrayAppsAsync();
        UpdateStatusPills();
        UpdateTraySystemIcons();
        SnapIfConfigured();
    }

    private void BuildTrayPopup()
    {
        var popBorder = new Border
        {
            Width = 264,
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(12, 10, 12, 12),
            Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Surface, 244)),
            BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 200)),
            BorderThickness = new Thickness(1.2),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 22, ShadowDepth = 4, Opacity = 0.55 }
        };

        var root = new StackPanel();
        var hdr = new DockPanel { Margin = new Thickness(2, 0, 2, 8) };
        var refBtn = MakeTrayGlyphBtn("↻", "Atualizar bandeja", () => RefreshTrayAppsAsync(force: true));
        DockPanel.SetDock(refBtn, Dock.Right);
        hdr.Children.Add(refBtn);

        _trayPopupHeader = new TextBlock
        {
            Text = "BANDEJA DO SISTEMA",
            FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush,
            VerticalAlignment = VerticalAlignment.Center
        };
        hdr.Children.Add(_trayPopupHeader);
        root.Children.Add(hdr);

        _trayPopupGrid = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        root.Children.Add(_trayPopupGrid);

        // Quick action footer inside tray popup
        var footer = new StackPanel { Orientation = WpfOrientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
        var btnQuick = MakeMiniPillBtn("⚙ Wi-Fi / Som", () => { if (_trayPopup != null) _trayPopup.IsOpen = false; SystemTrayService.OpenQuickSettings(); });
        var btnNotif = MakeMiniPillBtn("🔔 Notificações", () => { if (_trayPopup != null) _trayPopup.IsOpen = false; SystemTrayService.OpenNotificationCenter(); });
        footer.Children.Add(btnQuick);
        footer.Children.Add(btnNotif);
        root.Children.Add(footer);

        popBorder.Child = root;

        _trayPopup = new Popup
        {
            PlacementTarget = _trayChevronBtn,
            Placement = PlacementMode.Bottom,
            VerticalOffset = 8,
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.Fade,
            Child = popBorder
        };
    }

    private void ToggleTrayPopup()
    {
        if (_trayPopup == null) return;
        // Open upwards if widget is in bottom half of screen, downwards if in top half
        double screenMid = SystemParameters.PrimaryScreenHeight / 2;
        _trayPopup.Placement = Top > screenMid ? PlacementMode.Top : PlacementMode.Bottom;
        _trayPopup.VerticalOffset = Top > screenMid ? -8 : 8;
        RefreshTrayAppsAsync(force: true);
        _trayPopup.IsOpen = !_trayPopup.IsOpen;
    }

    public override void Tick()
    {
        if (!IsVisible) return;
        RefreshRunningApps();
        UpdateStatusPills();
        if (Cfg.TaskbarWidgetShowTray)
        {
            UpdateTraySystemIcons();
            if (++_tickCount % 3 == 0) RefreshTrayAppsAsync();
        }
    }

    private void RefreshTrayAppsAsync(bool force = false)
    {
        if (!Cfg.TaskbarWidgetShowTray) return;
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
            // Show up to 5 active tray apps inline (promoted first, then active background apps)
            foreach (var app in _trayApps.Take(5))
                _trayInlinePanel.Children.Add(MakeTrayAppButton(app, compact: true));
        }

        if (_trayPopupHeader != null)
            _trayPopupHeader.Text = $"BANDEJA DO SISTEMA ({_trayApps.Count})";

        if (_trayPopupGrid != null)
        {
            _trayPopupGrid.Children.Clear();
            if (_trayApps.Count == 0)
            {
                _trayPopupGrid.Children.Add(new TextBlock
                {
                    Text = "Nenhum app em segundo plano detectado.",
                    FontSize = 11, Foreground = Theme.TextMutedBrush, Margin = new Thickness(4, 6, 4, 6)
                });
            }
            else
            {
                foreach (var app in _trayApps)
                    _trayPopupGrid.Children.Add(MakeTrayAppButton(app, compact: false));
            }
        }
        SnapIfConfigured();
    }

    private WpfButton MakeTrayAppButton(TrayAppItem app, bool compact)
    {
        double boxSz = compact ? 28 : 42;
        double icoSz = compact ? 16 : 22;

        var wrap = new Border
        {
            Width = boxSz, Height = boxSz,
            CornerRadius = new CornerRadius(compact ? 8 : 11),
            Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, compact ? (byte)75 : (byte)135)),
            BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, compact ? (byte)60 : (byte)115)),
            BorderThickness = new Thickness(1)
        };

        if (app.Icon != null)
        {
            var img = new WpfImage { Source = app.Icon, Width = icoSz, Height = icoSz, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            wrap.Child = img;
        }
        else
        {
            string initial = string.IsNullOrWhiteSpace(app.Name) ? "•" : app.Name.Trim()[0].ToString().ToUpperInvariant();
            wrap.Child = new TextBlock { Text = initial, FontSize = compact ? 11 : 14, FontWeight = FontWeights.Bold, Foreground = Theme.AccentABrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }

        UIElement content = wrap;
        if (!compact)
        {
            var sp = new StackPanel { Width = 54, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
            sp.Children.Add(wrap);
            string lbl = app.Name.Length > 8 ? app.Name[..7] + "…" : app.Name;
            sp.Children.Add(new TextBlock
            {
                Text = lbl, FontSize = 9.5, Foreground = Theme.TextPrimaryBrush,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0)
            });
            content = sp;
        }

        var btn = new WpfButton
        {
            Content = content,
            Margin = new Thickness(compact ? 1.5 : 3),
            Background = WpfBrushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = $"{app.Name}\nClique: Abrir · Direito: Menu nativo do app"
        };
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

        btn.MouseEnter += (_, _) =>
        {
            wrap.BorderBrush = Theme.AccentABrush;
            wrap.Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.AccentA, 48));
        };
        btn.MouseLeave += (_, _) =>
        {
            wrap.BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, compact ? (byte)60 : (byte)115));
            wrap.Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, compact ? (byte)75 : (byte)135));
        };
        btn.Click += (_, _) =>
        {
            bool down = string.Equals(Cfg.TaskbarWidgetDock, "top", StringComparison.OrdinalIgnoreCase);
            AppleDockAnimator.TriggerClickBounce(btn, downward: down);
            var screenPt = btn.PointToScreen(new System.Windows.Point(btn.ActualWidth / 2, btn.ActualHeight / 2));
            if (_trayPopup != null) _trayPopup.IsOpen = false;
            SystemTrayService.DispatchNativeTrayClickAsync(app, rightClick: false, (int)screenPt.X, (int)screenPt.Y, OpenHubAction);
        };
        return btn;
    }

    private void UpdateTraySystemIcons()
    {
        if (!Cfg.TaskbarWidgetShowTray) return;
        var st = SystemTrayService.ReadSystemStatus();

        if (_netBtn != null)
        {
            _netBtn.Content = !st.NetConnected ? "⚠" : (st.IsWifi ? "📶" : "🌐");
            _netBtn.ToolTip = st.NetConnected
                ? $"{st.NetName} (Conectado)\nClique para Configurações Rápidas (Win+A)"
                : "Sem conexão de rede\nClique para Configurações Rápidas";
        }

        if (_volBtn != null)
        {
            _volBtn.Content = st.IsMuted || st.VolumePercent == 0 ? "🔇" : (st.VolumePercent < 45 ? "🔉" : "🔊");
            _volBtn.ToolTip = st.HasAudioEndpoint
                ? $"Volume: {(st.IsMuted ? "Mudo" : $"{st.VolumePercent}%")}\nClique: Mutar · Scroll: Ajustar · Direito: Win+A"
                : "Áudio do Windows";
        }

        if (_batBtn != null)
        {
            if (st.HasBattery)
            {
                _batBtn.Visibility = Visibility.Visible;
                _batBtn.Content = st.IsCharging ? "⚡" : "🔋";
                _batBtn.ToolTip = $"Bateria: {st.BatteryPercent}%{(st.IsCharging ? " (Carregando)" : "")}";
            }
            else
            {
                _batBtn.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void UpdateStatusPills()
    {
        if (!IsVisible) return;
        var now = DateTime.Now;
        if (_clockTxt != null) _clockTxt.Text = now.ToString("HH:mm");
        if (_dateTxt != null) _dateTxt.Text = now.ToString("dd/MM");

        if (_sysTxt != null)
        {
            var s = _sysMon.Current;
            _sysTxt.Text = $"CPU {s.CpuPercent:0}% · RAM {s.RamPercent:0}%";
        }

        if (_mediaPill != null)
        {
            var m = _sysMedia.Current;
            if (m.HasSession && !string.IsNullOrWhiteSpace(m.Title))
            {
                string t = m.Title.Length > 15 ? m.Title[..14] + "…" : m.Title;
                _mediaPill.Content = $"{(m.IsPlaying ? "♫" : "⏸")} {t}";
                _mediaPill.ToolTip = $"{m.Title} — {m.Artist} ({m.SourceApp})\nClique para Play/Pause";
                _mediaPill.Opacity = 1.0;
            }
            else
            {
                _mediaPill.Content = "♫ Mídia";
                _mediaPill.ToolTip = "Nenhuma mídia ativa";
                _mediaPill.Opacity = 0.55;
            }
        }
    }

    private void RefreshRunningApps()
    {
        if (_appsPanel == null) return;
        var wins = TaskbarStylerService.EnumerateTaskbarWindows();

        string sig = string.Join("|", Cfg.TaskbarPinnedPaths) + "||" +
                     string.Join("|", wins.Select(w => $"{w.Hwnd}:{(w.IsForeground ? 1 : 0)}:{(w.IsMinimized ? 1 : 0)}"));
        if (sig == _lastWindowSig) return;
        _lastWindowSig = sig;

        _appsPanel.Children.Clear();

        var openExes = new HashSet<string>(wins.Where(w => !string.IsNullOrEmpty(w.ExePath)).Select(w => w.ExePath), StringComparer.OrdinalIgnoreCase);
        foreach (var pinned in Cfg.TaskbarPinnedPaths.ToList())
        {
            if (!File.Exists(pinned) || openExes.Contains(pinned)) continue;
            _appsPanel.Children.Add(MakePinnedAppButton(pinned));
        }

        foreach (var w in wins.Take(16))
            _appsPanel.Children.Add(MakeRunningAppButton(w));

        if (wins.Count == 0 && Cfg.TaskbarPinnedPaths.Count == 0)
        {
            _appsPanel.Children.Add(new TextBlock
            {
                Text = "Nenhum app aberto",
                FontSize = 11, Foreground = Theme.TextMutedBrush,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0)
            });
        }

        SnapIfConfigured();
    }

    private UIElement MakePinnedAppButton(string exePath)
    {
        var icon = ShellIconService.GetIcon(exePath);
        string name = Path.GetFileNameWithoutExtension(exePath);
        var btn = BuildAppChip(icon, name, isRunning: false, isActive: false, isPinned: true);
        btn.Click += (_, _) =>
        {
            AppleDockAnimator.TriggerClickBounce(btn, downward: string.Equals(Cfg.TaskbarWidgetDock, "top", StringComparison.OrdinalIgnoreCase));
            try { Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true }); } catch { }
        };
        var cm = new ContextMenu();
        var mUnpin = new MenuItem { Header = $"Desafixar {name}" };
        mUnpin.Click += (_, _) =>
        {
            Cfg.TaskbarPinnedPaths.RemoveAll(p => string.Equals(p, exePath, StringComparison.OrdinalIgnoreCase));
            Cfg.Save();
            _lastWindowSig = "";
            RefreshRunningApps();
        };
        cm.Items.Add(mUnpin);
        btn.ContextMenu = cm;
        return btn;
    }

    private UIElement MakeRunningAppButton(RunningWindowInfo w)
    {
        bool isPinned = !string.IsNullOrEmpty(w.ExePath) &&
                        Cfg.TaskbarPinnedPaths.Any(p => string.Equals(p, w.ExePath, StringComparison.OrdinalIgnoreCase));
        var btn = BuildAppChip(w.Icon, w.Title, isRunning: true, isActive: w.IsForeground, isPinned: isPinned);
        btn.Click += (_, _) =>
        {
            AppleDockAnimator.TriggerClickBounce(btn, downward: string.Equals(Cfg.TaskbarWidgetDock, "top", StringComparison.OrdinalIgnoreCase));
            TaskbarStylerService.FocusOrMinimize(w.Hwnd, w.IsForeground, w.IsMinimized);
            _lastWindowSig = "";
        };

        var cm = new ContextMenu();
        var mFocus = new MenuItem { Header = w.IsMinimized ? "Restaurar" : "Focar janela" };
        mFocus.Click += (_, _) => TaskbarStylerService.FocusOrMinimize(w.Hwnd, false, true);
        var mMin = new MenuItem { Header = "Minimizar" };
        mMin.Click += (_, _) => TaskbarStylerService.MinimizeWindow(w.Hwnd);
        cm.Items.Add(mFocus);
        cm.Items.Add(mMin);

        if (!string.IsNullOrEmpty(w.ExePath) && File.Exists(w.ExePath))
        {
            var mPin = new MenuItem { Header = isPinned ? "Desafixar da Barra" : "Fixar na Barra" };
            mPin.Click += (_, _) =>
            {
                if (isPinned) Cfg.TaskbarPinnedPaths.RemoveAll(p => string.Equals(p, w.ExePath, StringComparison.OrdinalIgnoreCase));
                else Cfg.TaskbarPinnedPaths.Add(w.ExePath);
                Cfg.Save();
                _lastWindowSig = "";
                RefreshRunningApps();
            };
            cm.Items.Add(mPin);
        }

        cm.Items.Add(new Separator());
        var mClose = new MenuItem { Header = "Fechar aplicativo" };
        mClose.Click += (_, _) => TaskbarStylerService.CloseWindow(w.Hwnd);
        cm.Items.Add(mClose);
        btn.ContextMenu = cm;
        return btn;
    }

    private WpfButton BuildAppChip(ImageSource? icon, string tooltip, bool isRunning, bool isActive, bool isPinned)
    {
        var wrap = new Border
        {
            Width = 38, Height = 38, CornerRadius = new CornerRadius(11),
            Background = isActive
                ? new SolidColorBrush(ThemePalette.WithAlpha(Theme.AccentA, 58))
                : new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, isRunning ? (byte)95 : (byte)55)),
            BorderBrush = isActive
                ? Theme.AccentABrush
                : new SolidColorBrush(ThemePalette.WithAlpha(Colors.White, isRunning ? (byte)36 : (byte)18)),
            BorderThickness = new Thickness(isActive ? 1.3 : 1)
        };

        if (icon != null)
        {
            var img = new WpfImage { Source = icon, Width = 24, Height = 24, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            wrap.Child = img;
        }
        else
        {
            wrap.Child = new TextBlock { Text = "◻", FontSize = 15, Foreground = Theme.TextPrimaryBrush, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }

        var indicator = new Border
        {
            Width = isActive ? 16 : (isRunning ? 5 : 0),
            Height = 3,
            CornerRadius = new CornerRadius(2),
            Background = isActive ? Theme.AccentABrush : Theme.TextMutedBrush,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Margin = new Thickness(0, 3, 0, 0)
        };

        var col = new StackPanel();
        col.Children.Add(wrap);
        col.Children.Add(indicator);

        var btn = new WpfButton
        {
            Content = col,
            Margin = new Thickness(3, 0, 3, 0),
            Background = WpfBrushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = isPinned ? $"{tooltip} (Fixado)" : tooltip
        };
        var tpl = new ControlTemplate(typeof(WpfButton));
        tpl.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
        btn.Template = tpl;

        btn.MouseEnter += (_, _) =>
        {
            wrap.Effect = new DropShadowEffect { Color = Theme.AccentA, BlurRadius = 12, ShadowDepth = 0, Opacity = 0.50 };
        };
        btn.MouseLeave += (_, _) =>
        {
            wrap.Effect = null;
        };
        return btn;
    }

    private WpfButton MakeIslandBtn(string glyph, string tip, Action onClick, bool accent)
    {
        var btn = new WpfButton
        {
            Content = glyph,
            Width = 36, Height = 36,
            Margin = new Thickness(2, 0, 2, 0),
            FontSize = 15, FontWeight = FontWeights.Bold,
            ToolTip = tip,
            Background = accent ? Theme.AccentGradient() : new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 130)),
            Foreground = accent ? Theme.OnAccentBrush : Theme.TextPrimaryBrush,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        ApplyRounded(btn, 11, accent ? Theme.AccentA : Theme.Border, 1);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private WpfButton MakeTrayGlyphBtn(string glyph, string tip, Action onClick)
    {
        var btn = new WpfButton
        {
            Content = glyph,
            Width = 28, Height = 28,
            Margin = new Thickness(1.5, 0, 1.5, 0),
            FontSize = 13,
            ToolTip = tip,
            Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 85)),
            Foreground = Theme.TextPrimaryBrush,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        ApplyRounded(btn, 8, Theme.Border, 0.8);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private WpfButton MakeMiniPillBtn(string text, Action onClick)
    {
        var btn = new WpfButton
        {
            Content = text,
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(3, 0, 3, 0),
            FontSize = 10.5, FontWeight = FontWeights.SemiBold,
            Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, 150)),
            Foreground = Theme.TextPrimaryBrush,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        ApplyRounded(btn, 99, Theme.Border, 1);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private Border MakeSeparator() => new()
    {
        Width = 1, Height = 26,
        Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 150)),
        Margin = new Thickness(6, 0, 6, 0),
        VerticalAlignment = VerticalAlignment.Center
    };

    private static void ApplyRounded(WpfButton btn, double radius, WpfColor? border = null, double bw = 0)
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
