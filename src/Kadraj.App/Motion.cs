using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Kadraj;

/// <summary>Short, quiet movement. Everything is instant when animations are switched off in Windows.</summary>
public static class Motion
{
    static bool On => SystemParameters.ClientAreaAnimation;

    public static Duration Quick { get; } = Ms(130);
    public static Duration Slide { get; } = Ms(220);

    static Duration Ms(int ms) => new(TimeSpan.FromMilliseconds(On ? ms : 0));

    static readonly CubicEase Out = new() { EasingMode = EasingMode.EaseOut };

    public static void Glide(TranslateTransform target, double x) =>
        target.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(x, Slide) { EasingFunction = Out });

    /// <summary>A panel that just became visible fades in and settles from slightly below.</summary>
    public static void Enter(FrameworkElement panel)
    {
        if (!On) return;
        var move = new TranslateTransform();
        panel.RenderTransform = move;
        panel.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, Quick) { FillBehavior = FillBehavior.Stop });
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, Slide) { EasingFunction = Out, FillBehavior = FillBehavior.Stop });
    }
}
