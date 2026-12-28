using System.Windows;
using System.Windows.Media;

namespace Kadraj;

/// <summary>
/// The line of a slider, filled from zero to the value: an adjustment that goes both ways shows
/// at a glance which way it was moved.
/// </summary>
public sealed class LevelBar : FrameworkElement
{
    const double Thumb = 16, Thickness = 4;

    static DependencyProperty Register(string name, Type type, object? value) => DependencyProperty.Register(
        name, type, typeof(LevelBar), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ValueProperty = Register(nameof(Value), typeof(double), 0d);
    public static readonly DependencyProperty MinimumProperty = Register(nameof(Minimum), typeof(double), 0d);
    public static readonly DependencyProperty MaximumProperty = Register(nameof(Maximum), typeof(double), 1d);
    public static readonly DependencyProperty LineProperty = Register(nameof(Line), typeof(Brush), null);
    public static readonly DependencyProperty FillProperty = Register(nameof(Fill), typeof(Brush), null);

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public Brush? Line { get => (Brush?)GetValue(LineProperty); set => SetValue(LineProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    /// <summary>Start and end of the filled part, on a line that the thumb's centre travels along.</summary>
    internal static (double From, double To) Filled(double value, double minimum, double maximum, double width)
    {
        double travel = Math.Max(0, width - Thumb), range = maximum - minimum;
        if (range <= 0) return (Thumb / 2, Thumb / 2);
        double At(double v) => Thumb / 2 + (Math.Clamp(v, minimum, maximum) - minimum) / range * travel;
        double zero = minimum < 0 ? At(0) : 0, at = At(value);
        return (Math.Min(zero, at), Math.Max(zero, at));
    }

    protected override void OnRender(DrawingContext dc)
    {
        double top = (ActualHeight - Thickness) / 2;
        dc.DrawRoundedRectangle(Line, null, new Rect(0, top, ActualWidth, Thickness), 2, 2);
        var (from, to) = Filled(Value, Minimum, Maximum, ActualWidth);
        if (to > from) dc.DrawRoundedRectangle(Fill, null, new Rect(from, top, to - from, Thickness), 2, 2);
        if (Minimum < 0) // a small mark where "unchanged" is
            dc.DrawRectangle(Line, null, new Rect(ActualWidth / 2 - 1, top - 3, 2, Thickness + 6));
    }
}
