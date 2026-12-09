using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AppDesk;

internal static class InterfaceMotion
{
    internal static bool Enabled => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
    private static readonly CubicEase EaseOut = new() { EasingMode = EasingMode.EaseOut };

    public static void Reveal(FrameworkElement element, int milliseconds = 210, int delay = 0, double distance = 8)
    {
        if (element.RenderTransform is not TranslateTransform position || position.IsFrozen)
        {
            if (!Enabled) return;
            position = new TranslateTransform();
            element.RenderTransform = position;
        }

        element.BeginAnimation(UIElement.OpacityProperty, Enabled ? Entrance(0.52, 1, milliseconds, delay) : null);
        position.BeginAnimation(TranslateTransform.YProperty, Enabled ? Entrance(distance, 0, milliseconds, delay) : null);
    }

    public static void FadeIn(UIElement element, int milliseconds = 150)
    {
        element.BeginAnimation(UIElement.OpacityProperty, Enabled ? Transition(0.5, 1, milliseconds) : null);
    }

    public static void Pulse(Brush brush, bool active)
    {
        var animation = active
            ? new DoubleAnimation(0.14, 0.56, TimeSpan.FromMilliseconds(950))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = EaseOut
            }
            : null;
        brush.BeginAnimation(Brush.OpacityProperty, animation);
    }

    public static void Scale(ScaleTransform scale, double size)
    {
        var from = scale.ScaleX;
        var fromY = scale.ScaleY;
        if (!Enabled) size = 1;
        scale.ScaleX = size;
        scale.ScaleY = size;

        var duration = size < 1 ? 90 : 150;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, Enabled ? Transition(from, size, duration) : null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, Enabled ? Transition(fromY, size, duration) : null);
    }

    internal static void ResetReveal(FrameworkElement element)
    {
        element.BeginAnimation(UIElement.OpacityProperty, null);
        if (element.RenderTransform is TranslateTransform { IsFrozen: false } position)
            position.BeginAnimation(TranslateTransform.YProperty, null);
    }

    private static AnimationTimeline Entrance(double from, double to, int milliseconds, int delay)
    {
        if (delay == 0) return Transition(from, to, milliseconds);

        return new DoubleAnimationUsingKeyFrames
        {
            FillBehavior = FillBehavior.Stop,
            KeyFrames =
            {
                new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)),
                new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay))),
                new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay + milliseconds)), EaseOut)
            }
        };
    }

    private static DoubleAnimation Transition(double from, double to, int milliseconds) =>
        new(from, to, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = EaseOut,
            FillBehavior = FillBehavior.Stop
        };
}

public sealed class TileButton : Button
{
    private readonly ScaleTransform scale = new(1, 1);

    public TileButton()
    {
        RenderTransform = scale;
        RenderTransformOrigin = new Point(0.5, 0.5);
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (scale is not null && (e.Property == IsPressedProperty || e.Property == IsMouseOverProperty))
            InterfaceMotion.Scale(scale, IsPressed ? 0.976 : IsMouseOver ? 1.024 : 1);
    }
}
