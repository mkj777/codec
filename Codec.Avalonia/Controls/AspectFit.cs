using Avalonia;
using Avalonia.Controls;

namespace Codec.Controls;

/// <summary>
/// Gives its child the largest box of a fixed shape that fits, centred in the space it has.
/// A skeleton for a picture whose size is not known yet takes the shape the picture most likely
/// has, so the picture lands in roughly the same place.
/// </summary>
public sealed class AspectFit : Decorator
{
    /// <summary>Width over height. 16:9 unless told otherwise.</summary>
    public static readonly StyledProperty<double> RatioProperty =
        AvaloniaProperty.Register<AspectFit, double>(nameof(Ratio), 16d / 9d);

    static AspectFit()
    {
        AffectsMeasure<AspectFit>(RatioProperty);
    }

    public double Ratio
    {
        get => GetValue(RatioProperty);
        set => SetValue(RatioProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        Size box = Fit(availableSize);
        Child?.Measure(box);
        return box;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Size box = Fit(finalSize);
        Child?.Arrange(new Rect(
            (finalSize.Width - box.Width) / 2,
            (finalSize.Height - box.Height) / 2,
            box.Width,
            box.Height));
        return finalSize;
    }

    private Size Fit(Size available)
    {
        double ratio = Ratio > 0 && double.IsFinite(Ratio) ? Ratio : 16d / 9d;
        double width = available.Width;
        double height = available.Height;

        // Unbounded on one side, the other side decides; unbounded on both, there is no box.
        if (double.IsInfinity(width) && double.IsInfinity(height))
            return default;
        if (double.IsInfinity(width))
            return new Size(height * ratio, height);
        if (double.IsInfinity(height))
            return new Size(width, width / ratio);

        return width / height > ratio
            ? new Size(height * ratio, height)
            : new Size(width, width / ratio);
    }
}
