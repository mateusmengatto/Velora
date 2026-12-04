using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Velora.Core;
using Velora.Services;
using WpfButton = System.Windows.Controls.Button;

namespace Velora.Widgets;

public sealed class PlayerWidget : WidgetShellWindow
{
    private readonly MediaRadioService _media;
    private readonly SystemMediaSessionService _sysMedia;
    private RotateTransform? _vinylRot;
    private TextBlock? _sourceBadge;
    private TextBlock? _titleTxt;
    private TextBlock? _subTxt;
    private WpfButton? _playBtn;
    private ImageBrush? _coverBrush;
    private Border? _progressFill;
    private Border? _progressTrack;
    private double _angle;

    public PlayerWidget(AppConfig cfg, ThemePalette theme, MediaRadioService media, SystemMediaSessionService sysMedia)
        : base(cfg, theme)
    {
        _media = media;
        _sysMedia = sysMedia;
        _media.StateChanged += () => Dispatcher.Invoke(SyncState);
        _sysMedia.Changed += () => Dispatcher.Invoke(SyncState);
        MouseWheel += OnWheelVolume;
        ApplyConfig(theme);
    }

    private bool UsingExternalSession =>
        !_media.IsPlaying && !_media.IsLoading && _sysMedia.Current.HasSession;

    private bool IsCurrentlyPlaying =>
        UsingExternalSession ? _sysMedia.Current.IsPlaying : _media.IsPlaying;

    protected override (double X, double Y) GetPositionFraction() => (Cfg.PlayerX, Cfg.PlayerY);
    protected override void SetPositionFraction(double x, double y) { Cfg.PlayerX = x; Cfg.PlayerY = y; }
    protected override double GetWidgetScale() => Cfg.PlayerScale;
    protected override bool IsWidgetEnabled() => Cfg.PlayerEnabled;
    protected override void SetWidgetEnabled(bool enabled) => Cfg.PlayerEnabled = enabled;

    private void OnWheelVolume(object sender, MouseWheelEventArgs e)
    {
        if (UsingExternalSession) return;
        Cfg.RadioVolume = Math.Clamp(Cfg.RadioVolume + (e.Delta > 0 ? 0.05 : -0.05), 0, 1);
        _media.SetVolume(Cfg.RadioVolume, Cfg.AudioMuted);
        Cfg.Save();
    }

    protected override void RebuildContent()
    {
        _vinylRot = null;
        _coverBrush = null;
        _progressFill = null;
        _progressTrack = null;

        bool isCompact = Cfg.PlayerStyle == "compact";
        var outer = new StackPanel { Width = isCompact ? 268 : 344, Height = isCompact ? 56 : 68, VerticalAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        if (Cfg.PlayerStyle == "card")
        {
            var coverBox = new Border
            {
                Width = 52, Height = 52, CornerRadius = new CornerRadius(11),
                Margin = new Thickness(0, 0, 12, 0),
                BorderBrush = Theme.AccentGradient(),
                BorderThickness = new Thickness(1.2),
                Background = Theme.AccentGradient()
            };
            _coverBrush = new ImageBrush { Stretch = Stretch.UniformToFill };
            var coverOverlay = new Border { CornerRadius = new CornerRadius(10), Background = _coverBrush };
            coverBox.Child = coverOverlay;
            row.Children.Add(coverBox);
        }
        else if (Cfg.PlayerStyle != "compact")
        {
            // Vinyl style with live album art in the center/disc
            var discGrid = new Grid { Width = 54, Height = 54, Margin = new Thickness(0, 0, 12, 0) };
            _vinylRot = new RotateTransform(0, 27, 27);
            discGrid.RenderTransform = _vinylRot;

            discGrid.Children.Add(new Ellipse
            {
                Width = 54, Height = 54,
                Fill = new RadialGradientBrush(
                    System.Windows.Media.Color.FromRgb(42, 46, 58),
                    System.Windows.Media.Color.FromRgb(14, 15, 20)),
                Stroke = Theme.AccentGradient(),
                StrokeThickness = 1.6
            });
            discGrid.Children.Add(new Ellipse
            {
                Width = 42, Height = 42,
                Stroke = new SolidColorBrush(ThemePalette.WithAlpha(Colors.White, 28)),
                StrokeThickness = 1
            });

            _coverBrush = new ImageBrush { Stretch = Stretch.UniformToFill };
            // Fallback accent center + album art circle on top
            discGrid.Children.Add(new Ellipse { Width = 28, Height = 28, Fill = Theme.AccentGradient() });
            discGrid.Children.Add(new Ellipse { Width = 28, Height = 28, Fill = _coverBrush });
            discGrid.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = Theme.BgBrush });
            row.Children.Add(discGrid);
        }

        var info = new StackPanel { Width = Cfg.PlayerStyle == "compact" ? 150 : 172, VerticalAlignment = VerticalAlignment.Center };
        _sourceBadge = new TextBlock
        {
            Text = "VELORA",
            FontSize = 9, FontWeight = FontWeights.Bold,
            Foreground = Theme.AccentABrush,
            Margin = new Thickness(0, 0, 0, 1)
        };
        _titleTxt = new TextBlock
        {
            Text = "Velora Player",
            FontSize = 13, FontWeight = FontWeights.Bold,
            Foreground = Theme.TextPrimaryBrush,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        _subTxt = new TextBlock
        {
            Text = "Aguardando Spotify ou Rádio",
            FontSize = 10.5,
            Foreground = Theme.TextMutedBrush,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 1, 0, 0)
        };
        info.Children.Add(_sourceBadge);
        info.Children.Add(_titleTxt);
        info.Children.Add(_subTxt);
        row.Children.Add(info);

        var controls = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        var prevBtn = MakeCtrlBtn("⏮", OnPrevClick, primary: false);
        _playBtn = MakeCtrlBtn("▶", OnPlayPauseClick, primary: true);
        var nextBtn = MakeCtrlBtn("⏭", OnNextClick, primary: false);
        controls.Children.Add(prevBtn);
        controls.Children.Add(_playBtn);
        controls.Children.Add(nextBtn);
        row.Children.Add(controls);

        outer.Children.Add(row);

        // Subtle live progress bar (always reserves slot via Opacity so height NEVER jumps)
        _progressTrack = new Border
        {
            Height = 3,
            CornerRadius = new CornerRadius(2),
            Background = new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 100)),
            Margin = new Thickness(0, 8, 0, 0),
            Opacity = 0
        };
        _progressFill = new Border
        {
            Height = 3, Width = 0,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            CornerRadius = new CornerRadius(2),
            Background = Theme.AccentGradient()
        };
        _progressTrack.Child = _progressFill;
        outer.Children.Add(_progressTrack);

        ContentHost.Child = outer;
        SyncState();
    }

    private void OnPlayPauseClick()
    {
        if (UsingExternalSession) _ = _sysMedia.TogglePlayPauseAsync();
        else _media.TogglePlayPause();
    }

    private void OnNextClick()
    {
        if (UsingExternalSession) _ = _sysMedia.NextAsync();
        else _media.Next();
    }

    private void OnPrevClick()
    {
        if (UsingExternalSession) _ = _sysMedia.PreviousAsync();
        else _media.Prev();
    }

    private WpfButton MakeCtrlBtn(string glyph, Action onClick, bool primary)
    {
        var btn = new WpfButton
        {
            Content = glyph,
            Width = primary ? 32 : 26,
            Height = primary ? 32 : 26,
            Margin = new Thickness(3, 0, 3, 0),
            Background = primary ? Theme.AccentGradient() : new SolidColorBrush(ThemePalette.WithAlpha(Theme.Border, 90)),
            Foreground = primary ? Theme.OnAccentBrush : Theme.TextPrimaryBrush,
            BorderThickness = new Thickness(0),
            FontSize = primary ? 13 : 11,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        var tpl = new ControlTemplate(typeof(WpfButton));
        var fe = new FrameworkElementFactory(typeof(Border));
        fe.SetValue(Border.CornerRadiusProperty, new CornerRadius(99));
        fe.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        fe.AppendChild(cp);
        tpl.VisualTree = fe;
        btn.Template = tpl;
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void SyncState()
    {
        if (UsingExternalSession)
        {
            var ext = _sysMedia.Current;
            if (_sourceBadge != null) _sourceBadge.Text = $"● {ext.SourceApp.ToUpperInvariant()}";
            if (_titleTxt != null) _titleTxt.Text = string.IsNullOrWhiteSpace(ext.Title) ? ext.SourceApp : ext.Title;
            if (_subTxt != null)
            {
                string sub = !string.IsNullOrWhiteSpace(ext.Artist)
                    ? ext.Artist
                    : (!string.IsNullOrWhiteSpace(ext.Album) ? ext.Album : (ext.IsPlaying ? "Tocando agora" : "Pausado"));
                _subTxt.Text = sub;
            }
            if (_playBtn != null) _playBtn.Content = ext.IsPlaying ? "⏸" : "▶";
            if (_coverBrush != null) _coverBrush.ImageSource = ext.CoverArt;

            UpdateProgress(ext.Position, ext.Duration);
            return;
        }

        if (_sourceBadge != null)
            _sourceBadge.Text = _media.IsLocalMode ? "● MÚSICA LOCAL" : "● VELORA RÁDIO";
        if (_titleTxt != null) _titleTxt.Text = _media.CurrentTitle;
        if (_subTxt != null) _subTxt.Text = _media.IsLoading ? "Conectando stream..." : _media.CurrentSubtitle;
        if (_playBtn != null) _playBtn.Content = _media.IsPlaying ? "⏸" : "▶";
        if (_coverBrush != null) _coverBrush.ImageSource = null;

        UpdateProgress(_media.Position, _media.Duration);
    }

    private void UpdateProgress(TimeSpan pos, TimeSpan dur)
    {
        if (_progressTrack == null || _progressFill == null) return;
        if (dur.TotalSeconds > 1)
        {
            _progressTrack.Opacity = 1;
            double frac = Math.Clamp(pos.TotalSeconds / dur.TotalSeconds, 0, 1);
            double trackW = Math.Max(180, _progressTrack.ActualWidth > 10 ? _progressTrack.ActualWidth : 344);
            _progressFill.Width = frac * trackW;
        }
        else
        {
            _progressTrack.Opacity = 0;
        }
    }

    public void StepSpin()
    {
        if (_vinylRot != null && IsCurrentlyPlaying && IsVisible)
        {
            _angle = (_angle + 2.4) % 360;
            _vinylRot.Angle = _angle;
        }
    }
}
