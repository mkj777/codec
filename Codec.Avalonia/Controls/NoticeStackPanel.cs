using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;

namespace Codec.Controls;

/// <summary>
/// Stacks the notice cards upward from its bottom right corner, first child at the bottom.
///
/// It fills the height it is given and arranges from the bottom, so a card arriving on top
/// moves nothing. When a card below leaves, the ones above glide down into its place instead
/// of jumping: each card that changes position is drawn at its old place first and then
/// eased to the new one.
/// </summary>
public sealed class NoticeStackPanel : Panel
{
    private static readonly TimeSpan SlideDuration = TimeSpan.FromMilliseconds(220);
    private static readonly Easing SlideEasing = new SplineEasing(0.2, 0.7, 0.2, 1);

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<NoticeStackPanel, double>(nameof(Spacing));

    private readonly Dictionary<Control, double> _lastTops = new();

    static NoticeStackPanel()
    {
        AffectsMeasure<NoticeStackPanel>(SpacingProperty);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var childAvailable = new Size(availableSize.Width, double.PositiveInfinity);
        double width = 0;
        double height = 0;
        int shown = 0;

        foreach (Control child in Children)
        {
            child.Measure(childAvailable);
            Size desired = child.DesiredSize;
            if (desired.Height <= 0)
                continue;

            width = Math.Max(width, desired.Width);
            height += desired.Height;
            shown++;
        }

        if (shown > 1)
            height += Spacing * (shown - 1);

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double bottom = finalSize.Height;
        var seen = new HashSet<Control>();

        foreach (Control child in Children)
        {
            Size desired = child.DesiredSize;
            if (desired.Height <= 0)
            {
                child.Arrange(new Rect(finalSize.Width - desired.Width, bottom, desired.Width, 0));
                continue;
            }

            double top = bottom - desired.Height;
            child.Arrange(new Rect(finalSize.Width - desired.Width, top, desired.Width, desired.Height));
            Slide(child, top);
            seen.Add(child);
            bottom = top - Spacing;
        }

        // A card that collapsed or left starts fresh if it ever comes back.
        foreach (Control stale in _lastTops.Keys.Where(control => !seen.Contains(control)).ToList())
            _lastTops.Remove(stale);

        return finalSize;
    }

    private void Slide(Control child, double top)
    {
        bool known = _lastTops.TryGetValue(child, out double previousTop);
        _lastTops[child] = top;
        if (!known || Math.Abs(previousTop - top) < 0.5)
            return;

        if (child.RenderTransform is not TranslateTransform transform)
        {
            transform = new TranslateTransform();
            child.RenderTransform = transform;
        }

        // Where the card is drawn right now, mid-glide included, relative to its new slot.
        double from = previousTop + transform.Y - top;

        transform.Transitions = null;
        transform.Y = from;
        transform.Transitions =
        [
            new DoubleTransition
            {
                Property = TranslateTransform.YProperty,
                Duration = SlideDuration,
                Easing = SlideEasing,
            },
        ];
        transform.Y = 0;
    }
}
