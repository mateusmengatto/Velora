using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Velora.UI;

/// <summary>
/// Authentic Apple macOS Dock physics: continuous Gaussian neighbor wave magnification on MouseMove,
/// smooth spring interpolation back to rest (zero CPU when idle), and elastic click bounce!
/// </summary>
public sealed class AppleDockAnimator
{
    private readonly System.Windows.Controls.Panel _panel;
    private readonly double _maxScale;
    private readonly double _liftPx;
    private readonly double _sigmaPx;
    private readonly bool _liftDownward;

    private bool _hovering;
    private double _mouseX;
    private bool _animating;
    private readonly Dictionary<FrameworkElement, (double Scale, double Lift)> _state = new();

    public AppleDockAnimator(
        System.Windows.Controls.Panel panel,
        double maxScale = 1.36,
        double liftPx = 7.0,
        double sigmaPx = 56.0,
        bool liftDownward = false)
    {
        _panel = panel;
        _maxScale = maxScale;
        _liftPx = liftPx;
        _sigmaPx = sigmaPx;
        _liftDownward = liftDownward;

        _panel.Background ??= System.Windows.Media.Brushes.Transparent;
        _panel.MouseEnter += OnEnter;
        _panel.MouseMove += OnMove;
        _panel.MouseLeave += OnLeave;
        _panel.Unloaded += (_, _) => StopLoop();
    }

    private void OnEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _hovering = true;
        _mouseX = e.GetPosition(_panel).X;
        StartLoop();
    }

    private void OnMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _hovering = true;
        _mouseX = e.GetPosition(_panel).X;
        StartLoop();
    }

    private void OnLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _hovering = false;
        StartLoop();
    }

    private void StartLoop()
    {
        if (_animating) return;
        _animating = true;
        CompositionTarget.Rendering += OnRenderStep;
    }

    private void StopLoop()
    {
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= OnRenderStep;
    }

    private void OnRenderStep(object? sender, EventArgs e)
    {
        bool anyMoving = false;
        var children = _panel.Children;
        int count = children.Count;

        for (int i = 0; i < count; i++)
        {
            if (children[i] is not FrameworkElement fe) continue;
            if (fe.ActualWidth <= 0) continue;

            double targetScale = 1.0;
            double targetLift = 0.0;

            if (_hovering)
            {
                var pt = fe.TranslatePoint(new System.Windows.Point(fe.ActualWidth / 2.0, 0), _panel);
                double dx = _mouseX - pt.X;
                double weight = Math.Exp(-(dx * dx) / (2.0 * _sigmaPx * _sigmaPx));
                if (weight > 0.02)
                {
                    targetScale = 1.0 + (_maxScale - 1.0) * weight;
                    targetLift = (_liftDownward ? 1.0 : -1.0) * _liftPx * weight;
                }
            }

            if (!_state.TryGetValue(fe, out var cur))
                cur = (1.0, 0.0);

            // Critically damped silky spring lerp (~60fps)
            double nextScale = cur.Scale + (targetScale - cur.Scale) * 0.28;
            double nextLift = cur.Lift + (targetLift - cur.Lift) * 0.28;

            if (Math.Abs(nextScale - targetScale) > 0.002 || Math.Abs(nextLift - targetLift) > 0.08)
                anyMoving = true;
            else
            {
                nextScale = targetScale;
                nextLift = targetLift;
            }

            _state[fe] = (nextScale, nextLift);
            ApplyTransform(fe, nextScale, nextLift);
            System.Windows.Controls.Panel.SetZIndex(fe, nextScale > 1.08 ? (int)(nextScale * 100) : 0);
        }

        if (!_hovering && !anyMoving)
        {
            _state.Clear();
            StopLoop();
        }
    }

    private void ApplyTransform(FrameworkElement fe, double scale, double lift)
    {
        fe.RenderTransformOrigin = new System.Windows.Point(0.5, _liftDownward ? 0.15 : 0.85);
        if (fe.RenderTransform is TransformGroup tg &&
            tg.Children.Count == 2 &&
            tg.Children[0] is ScaleTransform st &&
            tg.Children[1] is TranslateTransform tt)
        {
            st.ScaleX = scale;
            st.ScaleY = scale;
            tt.Y = lift;
            return;
        }

        var group = new TransformGroup();
        group.Children.Add(new ScaleTransform(scale, scale));
        group.Children.Add(new TranslateTransform(0, lift));
        fe.RenderTransform = group;
    }

    /// <summary>
    /// Signature Apple macOS Dock elastic bounce when clicking/launching an app icon.
    /// </summary>
    public static void TriggerClickBounce(FrameworkElement visual, bool downward = false)
    {
        double dir = downward ? 1.0 : -1.0;
        var tt = new TranslateTransform(0, 0);
        if (visual.RenderTransform is TransformGroup tg)
        {
            var existing = tg.Children.OfType<TranslateTransform>().FirstOrDefault();
            if (existing != null) tt = existing;
            else tg.Children.Add(tt);
        }
        else if (visual.RenderTransform is TranslateTransform existingTt)
        {
            tt = existingTt;
        }
        else
        {
            visual.RenderTransform = tt;
        }

        var kf = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(460) };
        kf.KeyFrames.Add(new EasingDoubleKeyFrame(dir * 10, KeyTime.FromPercent(0.24), new CubicEase { EasingMode = EasingMode.EaseOut }));
        kf.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(0.54), new CubicEase { EasingMode = EasingMode.EaseIn }));
        kf.KeyFrames.Add(new EasingDoubleKeyFrame(dir * 5, KeyTime.FromPercent(0.76), new CubicEase { EasingMode = EasingMode.EaseOut }));
        kf.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(1.0), new CubicEase { EasingMode = EasingMode.EaseIn }));
        tt.BeginAnimation(TranslateTransform.YProperty, kf);
    }
}
