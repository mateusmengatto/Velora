using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Velora.Core;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;

namespace Velora.Widgets;

public abstract class WidgetShellWindow : Window
{
    protected readonly AppConfig Cfg;
    protected ThemePalette Theme;
    protected readonly Border OuterBorder;
    protected readonly Border CardBorder;
    protected readonly Border ContentHost;
    protected readonly ScaleTransform ScaleTf = new(1, 1);

    protected virtual bool AllowDragMove => true;

    public event Action? OpenHubRequested;
    public event Action? ConfigChanged;

    protected abstract (double X, double Y) GetPositionFraction();
    protected abstract void SetPositionFraction(double x, double y);
    protected abstract double GetWidgetScale();
    protected abstract bool IsWidgetEnabled();
    protected abstract void SetWidgetEnabled(bool enabled);
    protected virtual bool SupportsCardSurface => true;

    private bool _dragging;
    private WpfPoint _dragStartScreen;
    private double _dragOrigLeft, _dragOrigTop;

    protected WidgetShellWindow(AppConfig cfg, ThemePalette theme)
    {
        Cfg = cfg;
        Theme = theme;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Topmost = cfg.AlwaysOnTopWidgets;

        ContentHost = new Border();
        CardBorder = new Border
        {
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(16, 14, 16, 14),
            Child = ContentHost,
            LayoutTransform = ScaleTf
        };

        OuterBorder = new Border
        {
            Padding = new Thickness(14),
            Background = System.Windows.Media.Brushes.Transparent,
            Child = CardBorder
        };
        Content = OuterBorder;

        SourceInitialized += (_, _) =>
        {
            Win32Interop.MakeToolWindow(this, clickThrough: false, noActivate: false);
            if (!Cfg.AlwaysOnTopWidgets) Win32Interop.SendToBottom(this);
        };

        Activated += (_, _) =>
        {
            if (!Cfg.AlwaysOnTopWidgets) Win32Interop.SendToBottom(this);
        };

        MouseLeftButtonDown += OnDragDown;
        MouseMove += OnDragMove;
        MouseLeftButtonUp += OnDragUp;
        ContextMenu = BuildContextMenu();
    }

    private ContextMenu BuildContextMenu()
    {
        var cm = new ContextMenu();
        var miHub = new MenuItem { Header = "Abrir Velora Hub" };
        miHub.Click += (_, _) => OpenHubRequested?.Invoke();
        var miLock = new MenuItem { Header = "Alternar trava de posição" };
        miLock.Click += (_, _) =>
        {
            Cfg.WidgetsLocked = !Cfg.WidgetsLocked;
            Cfg.Save();
            ConfigChanged?.Invoke();
        };
        var miHide = new MenuItem { Header = "Ocultar este widget" };
        miHide.Click += (_, _) =>
        {
            SetWidgetEnabled(false);
            Cfg.Save();
            Hide();
            ConfigChanged?.Invoke();
        };
        cm.Items.Add(miHub);
        cm.Items.Add(miLock);
        cm.Items.Add(new Separator());
        cm.Items.Add(miHide);
        return cm;
    }

    private void OnDragDown(object sender, MouseButtonEventArgs e)
    {
        if (Cfg.WidgetsLocked || !AllowDragMove) return;
        // Let interactive controls (buttons, textboxes, checkboxes) handle clicks normally
        if (e.OriginalSource is DependencyObject dep && IsInteractiveElement(dep)) return;

        _dragging = true;
        _dragStartScreen = PointToScreen(e.GetPosition(this));
        _dragOrigLeft = Left;
        _dragOrigTop = Top;
        CaptureMouse();
        Cursor = System.Windows.Input.Cursors.SizeAll;
    }

    private void OnDragMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_dragging) return;
        var cur = PointToScreen(e.GetPosition(this));
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        Left = _dragOrigLeft + (cur.X - _dragStartScreen.X) / dpi;
        Top = _dragOrigTop + (cur.Y - _dragStartScreen.Y) / dpi;
    }

    private void OnDragUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();
        Cursor = System.Windows.Input.Cursors.Arrow;

        var wa = SystemParameters.WorkArea;
        double fx = Math.Clamp((Left - wa.Left) / Math.Max(1, wa.Width), 0.0, 0.96);
        double fy = Math.Clamp((Top - wa.Top) / Math.Max(1, wa.Height), 0.0, 0.94);
        SetPositionFraction(fx, fy);
        Cfg.Save();
    }

    private static bool IsInteractiveElement(DependencyObject dep)
    {
        while (dep != null)
        {
            if (dep is System.Windows.Controls.Primitives.ButtonBase or System.Windows.Controls.TextBox or System.Windows.Controls.Primitives.Selector)
                return true;
            dep = VisualTreeHelper.GetParent(dep);
        }
        return false;
    }

    public virtual void ApplyConfig(ThemePalette theme)
    {
        Theme = theme;
        double sc = Math.Clamp(GetWidgetScale(), 0.55, 2.2);
        ScaleTf.ScaleX = sc;
        ScaleTf.ScaleY = sc;
        Topmost = Cfg.AlwaysOnTopWidgets;

        ApplySurfaceChrome();
        RebuildContent();

        if (IsWidgetEnabled())
        {
            if (!IsVisible) Show();
            PositionFromFraction();
            if (!Cfg.AlwaysOnTopWidgets) Win32Interop.SendToBottom(this);
        }
        else
        {
            if (IsVisible) Hide();
        }
    }

    protected virtual void ApplySurfaceChrome()
    {
        string style = Cfg.SurfaceStyle.ToLowerInvariant();
        byte bgAlpha = (byte)Math.Clamp(Math.Round(Cfg.GlobalOpacity * 255), 50, 250);

        if (!SupportsCardSurface || style == "minimal")
        {
            CardBorder.Background = System.Windows.Media.Brushes.Transparent;
            CardBorder.BorderBrush = System.Windows.Media.Brushes.Transparent;
            CardBorder.BorderThickness = new Thickness(0);
            CardBorder.Effect = null;
            return;
        }

        if (style == "neon")
        {
            CardBorder.Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Bg, Math.Min((byte)235, bgAlpha)));
            CardBorder.BorderBrush = Theme.AccentGradient();
            CardBorder.BorderThickness = new Thickness(1.6);
            CardBorder.Effect = Cfg.WidgetShadows
                ? new DropShadowEffect { Color = Theme.AccentA, BlurRadius = 22, ShadowDepth = 0, Opacity = 0.55 }
                : null;
            return;
        }

        if (style == "solid")
        {
            CardBorder.Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Surface, 245));
            CardBorder.BorderBrush = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 220));
            CardBorder.BorderThickness = new Thickness(1);
            CardBorder.Effect = Cfg.WidgetShadows
                ? new DropShadowEffect { Color = Colors.Black, BlurRadius = 20, ShadowDepth = 4, Opacity = 0.42 }
                : null;
            return;
        }

        // Default: frosted glass look (gradient glass + specular top rim)
        var topC = ThemePalette.WithAlpha(ThemePalette.Mix(Theme.Surface, Colors.White, Theme.IsLight ? 0.25 : 0.08), (byte)(bgAlpha * 0.86));
        var botC = ThemePalette.WithAlpha(Theme.Bg, (byte)(bgAlpha * 0.78));
        CardBorder.Background = new LinearGradientBrush(topC, botC, new WpfPoint(0, 0), new WpfPoint(1, 1));
        CardBorder.BorderBrush = new LinearGradientBrush(
            ThemePalette.WithAlpha(Colors.White, Theme.IsLight ? (byte)150 : (byte)65),
            ThemePalette.WithAlpha(Theme.Border, 120),
            new WpfPoint(0, 0), new WpfPoint(0, 1));
        CardBorder.BorderThickness = new Thickness(1.1);
        CardBorder.Effect = Cfg.WidgetShadows
            ? new DropShadowEffect { Color = Colors.Black, BlurRadius = 24, ShadowDepth = 6, Opacity = 0.40 }
            : null;
    }

    public void PositionFromFraction()
    {
        var wa = SystemParameters.WorkArea;
        var (fx, fy) = GetPositionFraction();
        Left = wa.Left + fx * wa.Width;
        Top = wa.Top + fy * wa.Height;
    }

    protected abstract void RebuildContent();
    public virtual void Tick() { }
}
