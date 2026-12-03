using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using Avalonia.Threading;
using SkiaSharp;

namespace Codec.Media;

/// <summary>Where a <see cref="CodecImage"/> is with its picture.</summary>
public enum CodecImageState
{
    /// <summary>No source, or the control is out of the tree.</summary>
    Empty,

    /// <summary>A source is set and nothing is on screen for it yet.</summary>
    Loading,

    /// <summary>A picture is on screen.</summary>
    Ready,

    /// <summary>The source could not be read or decoded. Nothing will arrive for it.</summary>
    Failed,
}

[PseudoClasses(":loading", ":ready", ":failed")]
public sealed class CodecImage : Control
{
    private static readonly HttpClient Http = new();

    /// <summary>
    /// SWITCH: how long arriving art fades in over its skeleton. TimeSpan.Zero makes every
    /// handover an instant swap.
    /// </summary>
    public static readonly TimeSpan ArtFadeDuration = TimeSpan.FromMilliseconds(140);

    /// <summary>
    /// Art that lands this soon after it was asked for is drawn at once. A fade there would only
    /// draw attention to a wait nobody saw.
    /// </summary>
    private static readonly TimeSpan FastLoad = TimeSpan.FromMilliseconds(50);

    private static readonly SplineEasing FadeEasing = new(0.2, 0.7, 0.2, 1);

    /// <summary>How bright grayscale art is drawn, against 1 for the art as it is.</summary>
    private const double GrayscaleBrightness = 0.6;

    /// <summary>Alpha at or under this counts as empty when trimming a margin: soft glow edges do not hold the box open.</summary>
    private const byte VisibleAlpha = 12;

    /// <summary>The cards' own hover pace, so the colour returns with the growth and the ring.</summary>
    private static readonly TimeSpan GrayscaleDuration = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// A grey with no saturation, drawn over the art in the Saturation blend mode, takes the
    /// colour out and leaves the luminosity. The blend's strength is the pixel's alpha, since an
    /// opacity pushed around the draw may become a layer of its own with nothing in it to blend
    /// against. A few steps are plenty for a fade this short, and each is made once.
    /// </summary>
    private const int GrayscaleSteps = 32;
    private static readonly WriteableBitmap?[] GrayscaleWashes = new WriteableBitmap?[GrayscaleSteps + 1];
    private static readonly IBrush RestingDimBrush = new ImmutableSolidColorBrush(Colors.Black, 1 - GrayscaleBrightness);

    private CodecImageState _state;
    private double _grayFrom;
    private double _grayTo;
    private long _grayStartedAt;
    private long _fadeStartedAt;
    private bool _frameRequested;
    private bool _loadingUpgrade;

    /// <summary>
    /// Room for the hover growth the styles apply after the decode: covers grow to 1.055 and
    /// media tiles to 1.04. A bitmap decoded for the resting size would be upscaled under them.
    /// </summary>
    private const double HoverHeadroom = 1.06;

    /// <summary>A resize re-columns the shelf on every frame; one re-decode once it settles is enough.</summary>
    private static readonly TimeSpan UpgradeDelay = TimeSpan.FromMilliseconds(150);

    private CancellationTokenSource? _loadCancellation;
    private LoadedImage? _loaded;
    private long _loadVersion;
    private Size? _lastAvailableSize;
    private TaskCompletionSource? _layoutSignal;
    private IDisposable? _pendingUpgrade;
    private TopLevel? _topLevel;

    public static readonly StyledProperty<string?> SourceProperty =
        AvaloniaProperty.Register<CodecImage, string?>(nameof(Source));

    public static readonly StyledProperty<Stretch> StretchProperty =
        AvaloniaProperty.Register<CodecImage, Stretch>(nameof(Stretch), Stretch.Uniform);

    public static readonly StyledProperty<Bitmap?> PlaceholderProperty =
        AvaloniaProperty.Register<CodecImage, Bitmap?>(nameof(Placeholder));

    /// <summary>
    /// Where the crop is anchored vertically, matching CSS background-position.
    /// 0.5 centres; 0.22 keeps the upper part of an overflowing image in view.
    /// </summary>
    public static readonly StyledProperty<double> VerticalBiasProperty =
        AvaloniaProperty.Register<CodecImage, double>(nameof(VerticalBias), 0.5);

    /// <summary>
    /// Landscape artwork shown whole rather than cropped. Steam falls back to
    /// capsule_616x353 and then header.jpg at 460x215 when a title has no
    /// 600x900 capsule, and cropping those to a 2:3 card cuts the logo out.
    /// The detection lives here because this control already holds the decoded
    /// bitmap and therefore its real dimensions.
    /// </summary>
    public static readonly StyledProperty<bool> LetterboxWideArtProperty =
        AvaloniaProperty.Register<CodecImage, bool>(nameof(LetterboxWideArt));

    /// <summary>
    /// Ask for the size the artwork actually needs instead of filling whatever it is given.
    /// A cover fills a card and wants the default; a logo has to end where the picture ends,
    /// or aligning it left leaves it floating in the middle of an invisible full-width box.
    /// Off by default so no existing use changes size.
    /// </summary>
    public static readonly StyledProperty<bool> IntrinsicSizeProperty =
        AvaloniaProperty.Register<CodecImage, bool>(nameof(IntrinsicSize));

    /// <summary>
    /// Leave out the transparent margin around the picture, so art is sized by what can be seen.
    /// A 720x720 logo with its lettering in a thin band would otherwise be fitted as a square.
    /// Meant for logos together with <see cref="IntrinsicSize"/>.
    /// </summary>
    public static readonly StyledProperty<bool> TrimTransparentMarginProperty =
        AvaloniaProperty.Register<CodecImage, bool>(nameof(TrimTransparentMargin));

    /// <summary>
    /// Drop the picture on screen the moment the source changes instead of when the new one has
    /// decoded. A recycled list row would otherwise show the previous item's image meanwhile.
    /// Off by default: a cover refreshed in place should not blink.
    /// </summary>
    public static readonly StyledProperty<bool> ClearOnSourceChangeProperty =
        AvaloniaProperty.Register<CodecImage, bool>(nameof(ClearOnSourceChange));

    /// <summary>
    /// Drop the picture when the control is handed a different item, which is what a recycled
    /// container in a virtualised list gets. Unlike <see cref="ClearOnSourceChange"/> it leaves
    /// a refresh of the same item's art alone, so a cover redownloaded in place does not blink.
    /// </summary>
    public static readonly StyledProperty<bool> ClearOnRebindProperty =
        AvaloniaProperty.Register<CodecImage, bool>(nameof(ClearOnRebind));

    /// <summary>
    /// Fills the control's box while its picture is on the way: the skeleton. Null draws
    /// nothing, which suits art that already sits on a tile of its own.
    /// </summary>
    public static readonly StyledProperty<IBrush?> SkeletonBrushProperty =
        AvaloniaProperty.Register<CodecImage, IBrush?>(nameof(SkeletonBrush));

    /// <summary>The skeleton wears the corners of whatever it stands in for.</summary>
    public static readonly StyledProperty<CornerRadius> SkeletonCornerRadiusProperty =
        AvaloniaProperty.Register<CodecImage, CornerRadius>(nameof(SkeletonCornerRadius));

    /// <summary>
    /// Draws the art in black and white and darker. A change lands at once, so a recycled card
    /// shows its new game's state from the first frame.
    /// </summary>
    public static readonly StyledProperty<bool> GrayscaleProperty =
        AvaloniaProperty.Register<CodecImage, bool>(nameof(Grayscale));

    /// <summary>Lifts <see cref="Grayscale"/> while set, easing the colour in and out. Hover sets it.</summary>
    public static readonly StyledProperty<bool> RevealColorProperty =
        AvaloniaProperty.Register<CodecImage, bool>(nameof(RevealColor));

    public static readonly DirectProperty<CodecImage, CodecImageState> StateProperty =
        AvaloniaProperty.RegisterDirect<CodecImage, CodecImageState>(nameof(State), o => o.State);

    public static readonly DirectProperty<CodecImage, bool> IsLoadingProperty =
        AvaloniaProperty.RegisterDirect<CodecImage, bool>(nameof(IsLoading), o => o.IsLoading);

    public static readonly DirectProperty<CodecImage, bool> IsReadyProperty =
        AvaloniaProperty.RegisterDirect<CodecImage, bool>(nameof(IsReady), o => o.IsReady);

    public static readonly DirectProperty<CodecImage, bool> IsFailedProperty =
        AvaloniaProperty.RegisterDirect<CodecImage, bool>(nameof(IsFailed), o => o.IsFailed);

    public bool Grayscale
    {
        get => GetValue(GrayscaleProperty);
        set => SetValue(GrayscaleProperty, value);
    }

    public bool RevealColor
    {
        get => GetValue(RevealColorProperty);
        set => SetValue(RevealColorProperty, value);
    }

    public bool ClearOnRebind
    {
        get => GetValue(ClearOnRebindProperty);
        set => SetValue(ClearOnRebindProperty, value);
    }

    public IBrush? SkeletonBrush
    {
        get => GetValue(SkeletonBrushProperty);
        set => SetValue(SkeletonBrushProperty, value);
    }

    public CornerRadius SkeletonCornerRadius
    {
        get => GetValue(SkeletonCornerRadiusProperty);
        set => SetValue(SkeletonCornerRadiusProperty, value);
    }

    /// <summary>Where the control is with its picture. Mirrored by :loading, :ready and :failed.</summary>
    public CodecImageState State => _state;

    public bool IsLoading => _state == CodecImageState.Loading;

    public bool IsReady => _state == CodecImageState.Ready;

    public bool IsFailed => _state == CodecImageState.Failed;

    public string? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public Stretch Stretch
    {
        get => GetValue(StretchProperty);
        set => SetValue(StretchProperty, value);
    }

    public Bitmap? Placeholder
    {
        get => GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public double VerticalBias
    {
        get => GetValue(VerticalBiasProperty);
        set => SetValue(VerticalBiasProperty, value);
    }

    public bool LetterboxWideArt
    {
        get => GetValue(LetterboxWideArtProperty);
        set => SetValue(LetterboxWideArtProperty, value);
    }

    public bool IntrinsicSize
    {
        get => GetValue(IntrinsicSizeProperty);
        set => SetValue(IntrinsicSizeProperty, value);
    }

    public bool TrimTransparentMargin
    {
        get => GetValue(TrimTransparentMarginProperty);
        set => SetValue(TrimTransparentMarginProperty, value);
    }

    public bool ClearOnSourceChange
    {
        get => GetValue(ClearOnSourceChangeProperty);
        set => SetValue(ClearOnSourceChangeProperty, value);
    }

    static CodecImage()
    {
        AffectsRender<CodecImage>(
            StretchProperty, PlaceholderProperty, VerticalBiasProperty, LetterboxWideArtProperty,
            SkeletonBrushProperty, SkeletonCornerRadiusProperty);
        SourceProperty.Changed.AddClassHandler<CodecImage>((control, _) =>
        {
            if (control.ClearOnSourceChange)
                control.ReplaceBitmap(null);
            control.BeginLoad();
        });
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _lastAvailableSize = availableSize;
        if (IntrinsicSize)
            OnLayoutChanged();

        if (!IntrinsicSize)
            return base.MeasureOverride(availableSize);

        // Layout runs on the artwork's own size, never on the size it was decoded at, so a
        // smaller decode cannot move anything.
        Size? natural = _loaded?.NaturalSize ?? Placeholder?.Size;
        if (natural is not { Width: > 0, Height: > 0 } image)
            return default;

        return FitIntrinsic(image, availableSize);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        Bitmap? image = _loaded?.Bitmap ?? Placeholder;
        double art = image == null ? 0 : ArtProgress();

        // The skeleton stands in while nothing is there, and gives way as the art fades in.
        // It never stays under finished art: an icon with transparency would show it through.
        if (SkeletonBrush is { } skeleton && (image == null ? _state == CodecImageState.Loading : art < 1))
        {
            RoundedRect box = new(new Rect(Bounds.Size), SkeletonCornerRadius);
            if (image == null)
            {
                context.DrawRectangle(skeleton, null, box);
            }
            else
            {
                using (context.PushOpacity(1 - art))
                    context.DrawRectangle(skeleton, null, box);
            }
        }

        if (image == null)
            return;

        Size natural = _loaded?.NaturalSize ?? image.Size;
        ContentCrop crop = _loaded?.Crop ?? ContentCrop.Full;
        Rect source = new(
            image.Size.Width * crop.Left,
            image.Size.Height * crop.Top,
            image.Size.Width * crop.Width,
            image.Size.Height * crop.Height);
        Rect destination = CalculateDestination(natural, Bounds.Size, EffectiveStretch(natural), VerticalBias);
        double gray = GrayscaleProgress();
        if (art >= 1)
        {
            context.DrawImage(image, source, destination);
        }
        else
        {
            using (context.PushOpacity(art))
                context.DrawImage(image, source, destination);
        }

        if (gray > 0)
            DrawGrayscale(context, destination.Intersect(new Rect(Bounds.Size)), gray, art);

        if (art < 1 || _grayStartedAt != 0)
            RequestFadeFrame();
    }

    /// <summary>
    /// Takes the colour out of what is already drawn in <paramref name="area"/> and darkens it.
    /// Two flat draws over the art: nothing is decoded or kept per image.
    /// </summary>
    private static void DrawGrayscale(DrawingContext context, Rect area, double gray, double art)
    {
        if (area.Width <= 0 || area.Height <= 0)
            return;

        if (GrayscaleWash(gray) is { } wash)
        {
            using (context.PushRenderOptions(new RenderOptions { BitmapBlendingMode = BitmapBlendingMode.Saturation }))
                context.DrawImage(wash, new Rect(wash.Size), area);
        }

        // The dim follows the art in as it fades, so the skeleton under it is not darkened first.
        double dim = gray * art;
        IBrush brush = dim >= 1
            ? RestingDimBrush
            : new ImmutableSolidColorBrush(Colors.Black, (1 - GrayscaleBrightness) * dim);
        context.DrawRectangle(brush, null, area);
    }

    private static WriteableBitmap? GrayscaleWash(double strength)
    {
        int step = (int)Math.Round(Math.Clamp(strength, 0, 1) * GrayscaleSteps);
        if (step == 0)
            return null;

        if (GrayscaleWashes[step] is { } cached)
            return cached;

        var wash = new WriteableBitmap(new PixelSize(1, 1), new Vector(96, 96), PixelFormats.Bgra8888, AlphaFormat.Premul);
        using (ILockedFramebuffer buffer = wash.Lock())
        {
            // Premultiplied mid grey: any grey works, only its zero saturation is used.
            byte alpha = (byte)Math.Round(255d * step / GrayscaleSteps);
            byte value = (byte)(alpha / 2);
            Marshal.WriteInt32(buffer.Address, alpha << 24 | value << 16 | value << 8 | value);
        }

        GrayscaleWashes[step] = wash;
        return wash;
    }

    /// <summary>How grey the art is drawn, 0 to 1, eased while the hover reveal runs.</summary>
    private double GrayscaleProgress()
    {
        if (_grayStartedAt == 0)
            return _grayTo;

        double elapsed = Stopwatch.GetElapsedTime(_grayStartedAt).TotalMilliseconds;
        double total = GrayscaleDuration.TotalMilliseconds;
        if (elapsed >= total)
        {
            _grayStartedAt = 0;
            return _grayTo;
        }

        return _grayFrom + (_grayTo - _grayFrom) * FadeEasing.Ease(elapsed / total);
    }

    private double GrayscaleTarget => Grayscale && !RevealColor ? 1 : 0;

    /// <summary>Lands on the current state at once: a new game, a new install state, or a detach.</summary>
    private void SnapGrayscale()
    {
        double target = GrayscaleTarget;
        if (_grayStartedAt == 0 && _grayTo == target)
            return;

        _grayStartedAt = 0;
        _grayFrom = _grayTo = target;
        InvalidateVisual();
    }

    /// <summary>Eases toward the current state from wherever the art is now, so a quick in and out never jumps.</summary>
    private void AnimateGrayscale()
    {
        double current = GrayscaleProgress();
        double target = GrayscaleTarget;
        if (current == target)
        {
            _grayStartedAt = 0;
            _grayFrom = _grayTo = target;
            return;
        }

        if (VisualRoot == null)
        {
            SnapGrayscale();
            return;
        }

        _grayFrom = current;
        _grayTo = target;
        _grayStartedAt = Stopwatch.GetTimestamp();
        InvalidateVisual();
    }

    /// <summary>How far arriving art has faded in, 0 to 1. 1 once there is no fade running.</summary>
    private double ArtProgress()
    {
        if (_fadeStartedAt == 0)
            return 1;

        double elapsed = Stopwatch.GetElapsedTime(_fadeStartedAt).TotalMilliseconds;
        double total = ArtFadeDuration.TotalMilliseconds;
        if (total <= 0 || elapsed >= total)
        {
            _fadeStartedAt = 0;
            return 1;
        }

        return FadeEasing.Ease(elapsed / total);
    }

    /// <summary>The fade is a few frames long and asks for each one; nothing runs after it.</summary>
    private void RequestFadeFrame()
    {
        if (_frameRequested || TopLevel.GetTopLevel(this) is not { } topLevel)
            return;

        _frameRequested = true;
        topLevel.RequestAnimationFrame(_ =>
        {
            _frameRequested = false;
            InvalidateVisual();
        });
    }

    private void SetState(CodecImageState state)
    {
        if (_state == state)
            return;

        bool wasLoading = IsLoading, wasReady = IsReady, wasFailed = IsFailed;
        CodecImageState previous = _state;
        _state = state;
        RaisePropertyChanged(StateProperty, previous, state);
        RaisePropertyChanged(IsLoadingProperty, wasLoading, IsLoading);
        RaisePropertyChanged(IsReadyProperty, wasReady, IsReady);
        RaisePropertyChanged(IsFailedProperty, wasFailed, IsFailed);
        PseudoClasses.Set(":loading", IsLoading);
        PseudoClasses.Set(":ready", IsReady);
        PseudoClasses.Set(":failed", IsFailed);
        InvalidateVisual();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == BoundsProperty)
        {
            OnLayoutChanged();
        }
        else if (change.Property == GrayscaleProperty)
        {
            SnapGrayscale();
        }
        else if (change.Property == RevealColorProperty)
        {
            AnimateGrayscale();
        }
        else if (change.Property == DataContextProperty)
        {
            // A reveal running for the last item is not this one's.
            SnapGrayscale();
            if (ClearOnRebind)
                OnRebound();
        }
    }

    /// <summary>
    /// A recycled container has been handed another item. Its picture belongs to the old one, so
    /// it goes now rather than when the new art has decoded. The Source binding may update before
    /// or after this, so a load already under way is left to land, and one is started otherwise.
    /// </summary>
    private void OnRebound()
    {
        if (_loaded == null)
            return;

        CancelUpgrade();
        // A sharper copy of the old item's art would land as if it were the new one's.
        if (_loadingUpgrade)
            CancelLoad();

        ReplaceBitmap(null);
        _fadeStartedAt = 0;
        if (string.IsNullOrWhiteSpace(Source))
        {
            SetState(CodecImageState.Empty);
            return;
        }

        SetState(CodecImageState.Loading);
        Dispatcher.UIThread.Post(() =>
        {
            if (_loaded == null && _loadCancellation == null && VisualRoot != null)
                BeginLoad();
        }, DispatcherPriority.Background);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel != null)
            _topLevel.ScalingChanged += TopLevel_ScalingChanged;

        // Detaching released the bitmap; a control that comes back needs it again.
        if (_loaded == null && _loadCancellation == null && !string.IsNullOrWhiteSpace(Source))
            BeginLoad();
        else
            CheckResolution();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_topLevel != null)
        {
            _topLevel.ScalingChanged -= TopLevel_ScalingChanged;
            _topLevel = null;
        }

        CancelUpgrade();
        CancelLoad();
        ReplaceBitmap(null);
        _fadeStartedAt = 0;
        SnapGrayscale();
        SetState(CodecImageState.Empty);
        base.OnDetachedFromVisualTree(e);
    }

    private void TopLevel_ScalingChanged(object? sender, EventArgs e) => OnLayoutChanged();

    /// <summary>
    /// A size or scaling change either lets a waiting load go ahead or, when the picture on
    /// screen is now too small for its box, asks for a sharper one.
    /// </summary>
    private void OnLayoutChanged()
    {
        TaskCompletionSource? waiting = _layoutSignal;
        if (waiting != null)
        {
            _layoutSignal = null;
            waiting.TrySetResult();
        }

        CheckResolution();
    }

    private void CheckResolution()
    {
        if (_loaded is not { IsFullSize: false } loaded || _loadCancellation != null)
            return;

        int? needed = DecodeWidthFor(loaded.SourcePixels, loaded.Crop);
        // A few pixels of slack, so a box that settles a sub-pixel larger is not a new decode.
        if (needed is { } width && (width == 0 || width > loaded.Bitmap.PixelSize.Width + 4))
            ScheduleUpgrade();
    }

    private void ScheduleUpgrade()
    {
        CancelUpgrade();
        _pendingUpgrade = DispatcherTimer.RunOnce(() =>
        {
            _pendingUpgrade = null;
            if (_loaded != null && _loadCancellation == null)
                BeginLoad(upgrade: true);
        }, UpgradeDelay, DispatcherPriority.Background);
    }

    private void CancelUpgrade()
    {
        _pendingUpgrade?.Dispose();
        _pendingUpgrade = null;
    }

    private void BeginLoad(bool upgrade = false)
    {
        CancelUpgrade();
        CancelLoad();
        long version = Interlocked.Increment(ref _loadVersion);
        string? source = Source;
        if (string.IsNullOrWhiteSpace(source))
        {
            ReplaceBitmap(null);
            _fadeStartedAt = 0;
            SetState(CodecImageState.Empty);
            return;
        }

        // Art replacing art on screen swaps in place; only art arriving into an empty box,
        // where the skeleton or tile has been showing, is eligible to fade.
        bool intoEmptyBox = !upgrade && _loaded == null;
        if (intoEmptyBox)
            SetState(CodecImageState.Loading);

        _loadingUpgrade = upgrade;
        _loadCancellation = new CancellationTokenSource();
        _ = LoadAsync(source, version, upgrade, intoEmptyBox, Stopwatch.GetTimestamp(), _loadCancellation.Token);
    }

    private async Task LoadAsync(
        string source,
        long version,
        bool upgrade,
        bool intoEmptyBox,
        long requestedAt,
        CancellationToken cancellationToken)
    {
        Bitmap? bitmap = null;
        try
        {
            bool trim = TrimTransparentMargin;
            ImageHeader header = await Task.Run(() => ReadHeaderAsync(source, trim, cancellationToken), cancellationToken);

            // The decode size comes from the arranged box, so it waits for layout. Background
            // priority runs after the layout pass that usually follows a new Source.
            int decodeWidth;
            while (true)
            {
                LayoutAnswer answer = await Dispatcher.UIThread.InvokeAsync(
                    () => AskLayout(header.PixelSize, header.Crop, version, cancellationToken),
                    DispatcherPriority.Background);

                if (answer.Stale)
                    return;

                if (answer.Wait is { } wait)
                {
                    await wait.WaitAsync(cancellationToken);
                    continue;
                }

                decodeWidth = answer.DecodeWidth;
                break;
            }

            bitmap = await Task.Run(() => Decode(source, header.Bytes, decodeWidth), cancellationToken);

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (version == _loadVersion && !cancellationToken.IsCancellationRequested)
                {
                    // Layout keeps working in the artwork's own units whatever size it was
                    // decoded at, which is what the full decode reported as its Size.
                    Bitmap decoded = bitmap!;
                    double unit = decoded.PixelSize.Width > 0 ? decoded.Size.Width / decoded.PixelSize.Width : 1;
                    PixelSize pixels = header.PixelSize is { Width: > 0, Height: > 0 } known ? known : decoded.PixelSize;
                    Size natural = new(pixels.Width * unit * header.Crop.Width, pixels.Height * unit * header.Crop.Height);
                    bool fullSize = decoded.PixelSize.Width >= pixels.Width;

                    _loadCancellation?.Dispose();
                    _loadCancellation = null;
                    _loadingUpgrade = false;
                    ReplaceBitmap(new LoadedImage(decoded, natural, pixels, fullSize, header.Crop));
                    bitmap = null;

                    // Only art that kept an empty box waiting fades in; anything quicker, and
                    // anything replacing art already on screen, is drawn at once.
                    bool fade = intoEmptyBox &&
                                ArtFadeDuration > TimeSpan.Zero &&
                                Stopwatch.GetElapsedTime(requestedAt) > FastLoad;
                    _fadeStartedAt = fade ? Stopwatch.GetTimestamp() : 0;
                    SetState(CodecImageState.Ready);

                    // The box may have grown while this decode was running.
                    CheckResolution();
                }
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (version == _loadVersion)
                {
                    _loadCancellation?.Dispose();
                    _loadCancellation = null;
                    _loadingUpgrade = false;

                    // A sharper copy that cannot be had is no reason to drop the one on screen.
                    if (!upgrade)
                    {
                        ReplaceBitmap(null);
                        _fadeStartedAt = 0;
                        SetState(CodecImageState.Failed);
                    }
                }
            });
        }
        finally
        {
            bitmap?.Dispose();
        }
    }

    private LayoutAnswer AskLayout(PixelSize sourcePixels, ContentCrop crop, long version, CancellationToken cancellationToken)
    {
        if (version != _loadVersion || cancellationToken.IsCancellationRequested)
            return LayoutAnswer.StaleAnswer;

        if (DecodeWidthFor(sourcePixels, crop) is { } width)
            return new LayoutAnswer(false, width, null);

        _layoutSignal ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return new LayoutAnswer(false, 0, _layoutSignal.Task);
    }

    /// <summary>
    /// The pixel width worth decoding: 0 for the whole image, or null while layout has not
    /// said how large the image will be drawn.
    /// </summary>
    private int? DecodeWidthFor(PixelSize sourcePixels, ContentCrop crop)
    {
        if (sourcePixels.Width <= 0 || sourcePixels.Height <= 0)
            return 0;

        Size natural = new(sourcePixels.Width * crop.Width, sourcePixels.Height * crop.Height);
        Size box;
        if (IntrinsicSize)
        {
            // A zero side is a box layout has not sized yet, not an unconstrained one; the
            // hero's height is bound to the scroller, which starts at nothing.
            if (_lastAvailableSize is not { Width: > 0, Height: > 0 } available)
                return null;

            box = FitIntrinsic(natural, available);
        }
        else
        {
            if (Bounds.Width <= 0 || Bounds.Height <= 0)
                return null;

            box = Bounds.Size;
        }

        Rect destination = CalculateDestination(natural, box, EffectiveStretch(natural), VerticalBias);
        double drawScale = Math.Max(destination.Width / natural.Width, destination.Height / natural.Height);
        double renderScaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        double width = Math.Ceiling(sourcePixels.Width * drawScale * renderScaling * HoverHeadroom);

        if (double.IsNaN(width) || double.IsInfinity(width) || width >= sourcePixels.Width)
            return 0;

        return Math.Max(1, (int)width);
    }

    private Stretch EffectiveStretch(Size natural)
        => LetterboxWideArt && natural.Width > natural.Height
            ? Stretch.Uniform
            : Stretch;

    private static Size FitIntrinsic(Size natural, Size availableSize)
    {
        double widthRatio = availableSize.Width / natural.Width;
        double heightRatio = availableSize.Height / natural.Height;
        double scale = Math.Min(widthRatio, heightRatio);

        // Unconstrained in both directions means the natural size is the answer.
        if (double.IsInfinity(scale) || double.IsNaN(scale) || scale <= 0)
            scale = 1;

        return new Size(natural.Width * scale, natural.Height * scale);
    }

    /// <summary>
    /// Reads only the image header, so the decode can be sized before any pixels exist.
    /// Remote images are fetched once here and decoded from the same bytes.
    /// </summary>
    private static async Task<ImageHeader> ReadHeaderAsync(string source, bool trim, CancellationToken cancellationToken)
    {
        if (TryGetRemoteUri(source, out Uri? uri))
        {
            byte[] bytes = await Http.GetByteArrayAsync(uri, cancellationToken);
            using SKData data = SKData.CreateCopy(bytes);
            using SKCodec? remoteCodec = SKCodec.Create(data);
            return new ImageHeader(ToPixelSize(remoteCodec), bytes, trim ? FindContent(data) : ContentCrop.Full);
        }

        cancellationToken.ThrowIfCancellationRequested();
        string path = GetLocalPath(source);
        using SKCodec? codec = SKCodec.Create(path);
        ContentCrop crop = ContentCrop.Full;
        if (trim)
        {
            using SKData data = SKData.Create(path);
            crop = FindContent(data);
        }

        return new ImageHeader(ToPixelSize(codec), null, crop);
    }

    /// <summary>
    /// The part of the picture that is not transparent, as fractions of its size. A picture with
    /// no alpha, or nothing visible, or nothing to trim, comes back whole.
    /// </summary>
    private static ContentCrop FindContent(SKData? data)
    {
        if (data == null)
            return ContentCrop.Full;

        using SKBitmap? bitmap = SKBitmap.Decode(data);
        if (bitmap == null || bitmap.Width <= 0 || bitmap.Height <= 0 || bitmap.AlphaType == SKAlphaType.Opaque)
            return ContentCrop.Full;

        using SKBitmap alpha = new();
        if (!bitmap.ExtractAlpha(alpha))
            return ContentCrop.Full;

        int width = alpha.Width, height = alpha.Height;
        ReadOnlySpan<byte> pixels = alpha.GetPixelSpan();
        int stride = alpha.RowBytes;
        int left = width, top = height, right = -1, bottom = -1;
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<byte> row = pixels.Slice(y * stride, width);
            for (int x = 0; x < width; x++)
            {
                if (row[x] <= VisibleAlpha)
                    continue;

                if (x < left) left = x;
                if (x > right) right = x;
                if (y < top) top = y;
                bottom = y;
            }
        }

        if (right < left || bottom < top)
            return ContentCrop.Full;

        return new ContentCrop(
            (double)left / width,
            (double)top / height,
            (double)(right + 1) / width,
            (double)(bottom + 1) / height);
    }

    private static PixelSize ToPixelSize(SKCodec? codec)
        => codec == null ? default : new PixelSize(codec.Info.Width, codec.Info.Height);

    private static Bitmap Decode(string source, byte[]? bytes, int decodeWidth)
    {
        using Stream stream = bytes != null
            ? new MemoryStream(bytes, writable: false)
            : new FileStream(GetLocalPath(source), FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 81920);

        return decodeWidth > 0
            ? Bitmap.DecodeToWidth(stream, decodeWidth, BitmapInterpolationMode.HighQuality)
            : new Bitmap(stream);
    }

    private static bool TryGetRemoteUri(string source, out Uri? uri)
        => Uri.TryCreate(source, UriKind.Absolute, out uri) &&
           (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static string GetLocalPath(string source)
        => Uri.TryCreate(source, UriKind.Absolute, out Uri? uri) && uri.IsFile
            ? uri.LocalPath
            : source;

    private void CancelLoad()
    {
        _loadingUpgrade = false;
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _loadCancellation = null;

        TaskCompletionSource? waiting = _layoutSignal;
        _layoutSignal = null;
        waiting?.TrySetCanceled();
    }

    private void ReplaceBitmap(LoadedImage? image)
    {
        LoadedImage? previous = _loaded;
        _loaded = image;
        previous?.Bitmap.Dispose();

        if (IntrinsicSize)
            InvalidateMeasure();

        InvalidateVisual();
    }

    private static Rect CalculateDestination(Size source, Size target, Stretch stretch, double verticalBias)
    {
        if (stretch == Stretch.Fill)
            return new Rect(target);

        double scaleX = target.Width / source.Width;
        double scaleY = target.Height / source.Height;
        double scale = stretch == Stretch.UniformToFill
            ? Math.Max(scaleX, scaleY)
            : Math.Min(scaleX, scaleY);

        if (stretch == Stretch.None)
            scale = 1;

        Size size = new(source.Width * scale, source.Height * scale);
        double bias = double.IsNaN(verticalBias) ? 0.5 : Math.Clamp(verticalBias, 0, 1);
        return new Rect(
            (target.Width - size.Width) / 2,
            (target.Height - size.Height) * bias,
            size.Width,
            size.Height);
    }

    /// <summary>A decoded bitmap together with the size of the artwork it was decoded from.</summary>
    private sealed record LoadedImage(Bitmap Bitmap, Size NaturalSize, PixelSize SourcePixels, bool IsFullSize, ContentCrop Crop);

    /// <summary>The visible part of a picture, as fractions of its width and height.</summary>
    private readonly record struct ContentCrop(double Left, double Top, double Right, double Bottom)
    {
        public static ContentCrop Full => new(0, 0, 1, 1);

        public double Width => Right - Left;

        public double Height => Bottom - Top;
    }

    private readonly record struct ImageHeader(PixelSize PixelSize, byte[]? Bytes, ContentCrop Crop);

    private readonly record struct LayoutAnswer(bool Stale, int DecodeWidth, Task? Wait)
    {
        public static LayoutAnswer StaleAnswer => new(true, 0, null);
    }
}
