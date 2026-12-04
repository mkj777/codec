using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.VisualTree;

namespace Codec.Controls;

/// <summary>
/// The favourite mark on a shelf card: a horizontal ribbon that comes out of the card's left
/// edge and ends in a swallowtail. Off, it is a small outlined stub. On, it is filled and runs
/// a quarter of the way across the card. Hovered while off, the stub slides out a little and fills, as a
/// preview of the full ribbon.
///
/// The growth is drawn here rather than left to a transition, because a transition cannot
/// tell a toggle from a recycle. The shelf reuses cards as it scrolls and re-sorts, and a
/// reused card must show its new game's state at once. Only the game whose ribbon was just
/// clicked animates, wherever its card lands after the shelf re-sorts. The hover preview is
/// drawn here for the same reason. At rest the ribbon renders once and costs nothing per frame.
/// </summary>
public sealed class FavoriteRibbon : Control
{
    private const double StubLength = 20;
    private const double HoverLength = 34;
    private const double StubHeight = 14;
    private const double FullHeight = 20;
    /// <summary>
    /// On the narrowest card the shelf makes (189 px) this is about 47 px, still well past the
    /// hover preview, so turning a favourite on always reads as a step beyond the preview.
    /// </summary>
    private const double FullWidthFraction = 0.25;
    private const double NotchFraction = 0.35;
    private const double RestingOpacity = 0.62;

    /// <summary>
    /// The stub is small to see but not to hit. The target also covers the hover preview's full
    /// length, so the preview sliding out never moves the edge the pointer is resting on.
    /// </summary>
    private const double MinimumHitLength = 36;
    private const double HitFloor = MinimumHitLength > HoverLength ? MinimumHitLength : HoverLength;

    private static readonly TimeSpan GrowDuration = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan ShrinkDuration = TimeSpan.FromMilliseconds(220);
    private static readonly TimeSpan HoverDuration = TimeSpan.FromMilliseconds(150);

    /// <summary>How long after a click the clicked game still counts as just toggled.</summary>
    private const long ToggleWindowMilliseconds = 600;

    private static readonly IEasing FallbackEasing = new SplineEasing(0.2, 0.7, 0.2, 1);
    private static readonly IBrush ShadowBrush = new ImmutableSolidColorBrush(Color.FromArgb(0x59, 0, 0, 0));

    private static object? s_toggledItem;
    private static long s_toggledAt;

    public static readonly StyledProperty<bool> IsOnProperty =
        AvaloniaProperty.Register<FavoriteRibbon, bool>(nameof(IsOn));

    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<FavoriteRibbon, IBrush?>(nameof(Fill));

    public static readonly StyledProperty<IBrush?> ScrimProperty =
        AvaloniaProperty.Register<FavoriteRibbon, IBrush?>(nameof(Scrim));

    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<FavoriteRibbon, IBrush?>(nameof(Stroke));

    public static readonly StyledProperty<double> StrokeThicknessProperty =
        AvaloniaProperty.Register<FavoriteRibbon, double>(nameof(StrokeThickness), 1.25);

    private Button? _host;

    /// <summary>Off to on: 0 is the stub, 1 the full favourite.</summary>
    private Tween _progress;

    /// <summary>The hover preview, 0 at rest and 1 under the pointer.</summary>
    private Tween _hover;

    private bool _frameRequested;

    static FavoriteRibbon()
    {
        AffectsRender<FavoriteRibbon>(FillProperty, ScrimProperty, StrokeProperty, StrokeThicknessProperty);
    }

    public bool IsOn
    {
        get => GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    /// <summary>The body of a favourite.</summary>
    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    /// <summary>The dark body of the stub, which keeps the outline readable on bright art.</summary>
    public IBrush? Scrim
    {
        get => GetValue(ScrimProperty);
        set => SetValue(ScrimProperty, value);
    }

    public IBrush? Stroke
    {
        get => GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public double StrokeThickness
    {
        get => GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _host = this.FindAncestorOfType<Button>();
        _host?.AddHandler(Button.ClickEvent, OnHostClick, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _host?.RemoveHandler(Button.ClickEvent, OnHostClick);
        _host = null;
        // A frame asked of the old top level may never come; the next one is asked afresh.
        _frameRequested = false;
        Settle();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsOnProperty)
        {
            double target = change.GetNewValue<bool>() ? 1 : 0;
            if (WasJustToggled(DataContext) && TopLevel.GetTopLevel(this) != null)
                Animate(ref _progress, target, target > _progress.Value ? GrowDuration : ShrinkDuration);
            else
                Snap(ref _progress, target);
        }
        else if (change.Property == IsPointerOverProperty)
        {
            Animate(ref _hover, change.GetNewValue<bool>() ? 1 : 0, HoverDuration);
        }
        else if (change.Property == DataContextProperty)
        {
            // A card handed to another game drops whatever it was animating for the last one.
            Settle();
        }
    }

    /// <summary>
    /// The button raises Click before it runs its command, so the game is marked before its
    /// favourite flag changes.
    /// </summary>
    private void OnHostClick(object? sender, RoutedEventArgs e)
    {
        s_toggledItem = DataContext;
        s_toggledAt = Environment.TickCount64;
    }

    private static bool WasJustToggled(object? item) =>
        item != null &&
        ReferenceEquals(item, s_toggledItem) &&
        Environment.TickCount64 - s_toggledAt <= ToggleWindowMilliseconds;

    /// <summary>Both values land where they belong now, with nothing left running.</summary>
    private void Settle()
    {
        Snap(ref _progress, IsOn ? 1 : 0);
        Snap(ref _hover, IsPointerOver ? 1 : 0);
    }

    private void Snap(ref Tween tween, double target)
    {
        bool changed = tween.Value != target;
        tween.Snap(target);
        if (changed)
            InvalidateVisual();
    }

    /// <summary>Starts from wherever the value is now, so a reversal or a click mid-hover never jumps.</summary>
    private void Animate(ref Tween tween, double target, TimeSpan duration)
    {
        if (TopLevel.GetTopLevel(this) == null)
        {
            Snap(ref tween, target);
            return;
        }

        if (!tween.IsActive && tween.Value == target)
            return;

        tween.Start(target, duration);
        RequestFrame();
    }

    private void RequestFrame()
    {
        if (_frameRequested)
            return;

        if (TopLevel.GetTopLevel(this) is { } topLevel)
        {
            _frameRequested = true;
            topLevel.RequestAnimationFrame(OnFrame);
        }
        else
        {
            Settle();
        }
    }

    private void OnFrame(TimeSpan now)
    {
        _frameRequested = false;
        if (!_progress.IsActive && !_hover.IsActive)
            return;

        IEasing easing = Easing();
        _progress.Step(now, easing);
        _hover.Step(now, easing);
        InvalidateVisual();

        if (_progress.IsActive || _hover.IsActive)
            RequestFrame();
    }

    private IEasing Easing() =>
        this.TryFindResource("CodecEase", out object? resource) && resource is IEasing easing
            ? easing
            : FallbackEasing;

    public override void Render(DrawingContext context)
    {
        double width = Bounds.Width;
        double height = Bounds.Height;
        if (width <= 0 || height <= 0)
            return;

        double p = _progress.Value;
        double h = _hover.Value;

        // The hover preview is where the off state starts from, so a click mid-hover grows on
        // from the preview's shape, and on a favourite the preview has nothing left to add.
        double restLength = StubLength + (HoverLength - StubLength) * h;
        double fullLength = Math.Max(restLength, width * FullWidthFraction);
        double length = restLength + (fullLength - restLength) * p;
        double ribbonHeight = StubHeight + (FullHeight - StubHeight) * p;
        double top = Math.Round((height - ribbonHeight) / 2);
        double filled = 1 - (1 - h) * (1 - p);

        // Transparent still takes the pointer, so the stub's target is wider and taller than
        // the stub itself, and the rest of the strip is left to the card underneath.
        context.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, Math.Max(length, HitFloor), height));

        Geometry body = CreateBody(length, top, ribbonHeight, closed: true);
        Geometry outline = CreateBody(length, top, ribbonHeight, closed: false);

        using (context.PushOpacity(RestingOpacity + (1 - RestingOpacity) * filled))
        {
            if (p > 0)
            {
                using (context.PushOpacity(p))
                using (context.PushTransform(Matrix.CreateTranslation(0, 1.5)))
                    context.DrawGeometry(ShadowBrush, null, body);
            }

            if (filled < 1 && Scrim != null)
            {
                using (context.PushOpacity(1 - filled))
                    context.DrawGeometry(Scrim, null, body);
            }

            if (filled > 0 && Fill != null)
            {
                using (context.PushOpacity(filled))
                    context.DrawGeometry(Fill, null, body);
            }

            // The left end is never outlined: the ribbon comes out of the card's edge.
            if (Stroke != null && StrokeThickness > 0)
                context.DrawGeometry(null, new Pen(Stroke, StrokeThickness, lineJoin: PenLineJoin.Miter), outline);
        }
    }

    private static Geometry CreateBody(double length, double top, double height, bool closed)
    {
        double notch = height * NotchFraction;
        double bottom = top + height;

        var geometry = new StreamGeometry();
        using (StreamGeometryContext path = geometry.Open())
        {
            path.BeginFigure(new Point(0, top), closed);
            path.LineTo(new Point(length, top));
            path.LineTo(new Point(length - notch, top + height / 2));
            path.LineTo(new Point(length, bottom));
            path.LineTo(new Point(0, bottom));
            path.EndFigure(closed);
        }

        return geometry;
    }

    /// <summary>One eased value on its way from where it was to where it is going.</summary>
    private struct Tween
    {
        private double _from;
        private double _to;
        private TimeSpan _duration;
        private TimeSpan? _startedAt;

        public double Value { get; private set; }

        public bool IsActive { get; private set; }

        public void Snap(double value)
        {
            Value = value;
            IsActive = false;
            _startedAt = null;
        }

        public void Start(double target, TimeSpan duration)
        {
            _from = Value;
            _to = target;
            _duration = duration;
            _startedAt = null;
            IsActive = true;
        }

        public void Step(TimeSpan now, IEasing easing)
        {
            if (!IsActive)
                return;

            _startedAt ??= now;
            double t = _duration > TimeSpan.Zero
                ? Math.Clamp((now - _startedAt.Value).TotalMilliseconds / _duration.TotalMilliseconds, 0, 1)
                : 1;
            Value = _from + (_to - _from) * easing.Ease(t);
            if (t >= 1)
                IsActive = false;
        }
    }
}
