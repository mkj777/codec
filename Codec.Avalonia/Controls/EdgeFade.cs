using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Codec.Controls;

/// <summary>
/// Dissolves a control's bottom edge over a fixed distance instead of cutting it off.
///
/// A gradient brush measures its stops as fractions of the control, so a mask written in XAML
/// would fade over more pixels in a taller window. This one is anchored in pixels to the
/// bottom edge and follows the control's height, so the fade stays the same at any size.
/// </summary>
public static class EdgeFade
{
    /// <summary>How many pixels above the bottom edge the fade begins. Zero turns it off.</summary>
    public static readonly AttachedProperty<double> BottomProperty =
        AvaloniaProperty.RegisterAttached<Control, double>("Bottom", typeof(EdgeFade));

    static EdgeFade()
    {
        BottomProperty.Changed.AddClassHandler<Control, double>((control, e) =>
        {
            control.SizeChanged -= OnSizeChanged;
            if (e.NewValue.GetValueOrDefault() > 0)
            {
                control.SizeChanged += OnSizeChanged;
                Apply(control);
            }
            else
            {
                control.OpacityMask = null;
            }
        });
    }

    public static void SetBottom(Control target, double value) => target.SetValue(BottomProperty, value);

    public static double GetBottom(Control target) => target.GetValue(BottomProperty);

    private static void OnSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (sender is Control control)
            Apply(control);
    }

    private static void Apply(Control control)
    {
        double height = control.Bounds.Height;
        if (height <= 0)
            return;

        double fade = Math.Min(GetBottom(control), height);

        // The gradient pads beyond its start point, so everything above the fade stays opaque.
        if (control.OpacityMask is not LinearGradientBrush mask)
        {
            mask = new LinearGradientBrush();
            foreach ((double offset, double opacity) in EasedStops)
                mask.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(opacity * 255), 0, 0, 0), offset));

            control.OpacityMask = mask;
        }

        // The fade is finished a little above the edge. Where the control is clipped there is
        // then nothing left to cut, so a bright icon cannot leave a faint line at the boundary.
        double end = height - Math.Min(ClearAtEdge, fade / 2);

        mask.StartPoint = new RelativePoint(0, height - fade, RelativeUnit.Absolute);
        mask.EndPoint = new RelativePoint(0, end, RelativeUnit.Absolute);
    }

    private const double ClearAtEdge = 2;

    /// <summary>
    /// A straight ramp still has two or three percent left on its last pixel row, and on a dark
    /// surface that reads as a hard edge under the fade. These stops follow a smoothstep curve,
    /// so the fade leaves full opacity gently and arrives at nothing with no slope.
    /// </summary>
    private static readonly (double Offset, double Opacity)[] EasedStops =
    [
        (0, 1),
        (0.125, 0.957),
        (0.25, 0.844),
        (0.375, 0.684),
        (0.5, 0.5),
        (0.625, 0.316),
        (0.75, 0.156),
        (0.875, 0.043),
        (1, 0),
    ];
}
