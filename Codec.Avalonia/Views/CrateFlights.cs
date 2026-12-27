using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Codec.Media;
using Codec.Models;

namespace Codec.Views;

/// <summary>
/// Covers dropping into the crate on the first-run scan step, one per game the scan adds.
///
/// Cheap by construction: a fixed pool of small flyers that are reused, never created per game;
/// placement through render transforms only, so nothing re-runs layout; one frame callback that
/// is cached and only asked for while something is moving; and a short waiting line. A scan adds
/// games far faster than they can be watched, so once the line is full a game only counts.
/// </summary>
internal sealed class CrateFlights
{
    /// <summary>Covers in the air at once.</summary>
    private const int MaxFlyers = 3;

    /// <summary>Games waiting for a free flyer. Anything past this is counted, not shown.</summary>
    private const int MaxWaiting = 4;

    private const double FlightMs = 720;

    /// <summary>Keeps two launches from leaving the same spot in the same instant.</summary>
    private const double LaunchSpacingMs = 160;

    private const double SettleDownMs = 90;
    private const double SettleBackMs = 260;
    private const double SettleDepth = 3;

    /// <summary>When a cover has reached the mouth and the crate takes its weight.</summary>
    private const double SettleAt = 0.8;

    private const double CoverWidth = 52;
    private const double CoverHeight = 78;
    private const double LandedScale = 0.6;

    // The motion language's own curves (Styles/Motion.axaml): the sweep for travel, CodecEase
    // for the settle. Neither overshoots, so nothing bounces.
    private static readonly SplineEasing TravelEasing = new(0.5, 0, 0.5, 1);
    private static readonly SplineEasing SettleEasing = new(0.2, 0.7, 0.2, 1);

    private readonly Control _stage;
    private readonly TranslateTransform _backShift = new();
    private readonly TranslateTransform _frontShift = new();
    private readonly Flyer[] _flyers = new Flyer[MaxFlyers];
    private readonly Queue<string> _waiting = new(MaxWaiting);
    private readonly Action<TimeSpan> _onFrame;

    private bool _frameRequested;
    private double _lastLaunchMs = double.NegativeInfinity;
    private double _settleStartMs = double.NaN;
    private int _launchCount;

    public CrateFlights(Control stage, Canvas layer, Control crateBack, Control crateFront)
    {
        _stage = stage;
        _onFrame = OnFrame;
        crateBack.RenderTransform = _backShift;
        crateFront.RenderTransform = _frontShift;

        for (int index = 0; index < MaxFlyers; index++)
        {
            var flyer = new Flyer();
            _flyers[index] = flyer;
            layer.Children.Add(flyer.Root);
        }
    }

    /// <summary>Off unless the scan step is on screen; games arriving then are only counted.</summary>
    public bool IsEnabled { get; set; }

    public void Add(Game game)
    {
        // A game whose cover is not on disk would fly in as the placeholder.
        if (!IsEnabled || _waiting.Count >= MaxWaiting || !game.IsLibraryCoverReady)
            return;

        _waiting.Enqueue(game.LibraryCapsule);
        RequestFrame();
    }

    /// <summary>Lands everything at once: nothing is left in the air when the step closes.</summary>
    public void Reset()
    {
        _waiting.Clear();
        foreach (Flyer flyer in _flyers)
            flyer.Stop();

        _settleStartMs = double.NaN;
        _backShift.Y = 0;
        _frontShift.Y = 0;
    }

    private void RequestFrame()
    {
        if (_frameRequested || TopLevel.GetTopLevel(_stage) is not { } topLevel)
            return;

        _frameRequested = true;
        topLevel.RequestAnimationFrame(_onFrame);
    }

    private void OnFrame(TimeSpan time)
    {
        _frameRequested = false;
        double now = time.TotalMilliseconds;
        bool busy = false;

        if (_waiting.Count > 0 && now - _lastLaunchMs >= LaunchSpacingMs && FindIdle() is { } idle)
        {
            Launch(idle, _waiting.Dequeue(), now);
            _lastLaunchMs = now;
        }

        busy |= _waiting.Count > 0;

        foreach (Flyer flyer in _flyers)
        {
            if (!flyer.IsActive)
                continue;

            double t = (now - flyer.StartMs) / FlightMs;
            if (t >= 1)
            {
                flyer.Stop();
                continue;
            }

            Place(flyer, Math.Max(0, t));
            busy = true;

            if (!flyer.HasLanded && t >= SettleAt)
            {
                flyer.HasLanded = true;
                _settleStartMs = now;
            }
        }

        busy |= Settle(now);

        if (busy)
            RequestFrame();
    }

    private Flyer? FindIdle()
    {
        foreach (Flyer flyer in _flyers)
        {
            if (!flyer.IsActive)
                return flyer;
        }

        return null;
    }

    private void Launch(Flyer flyer, string cover, double now)
    {
        double width = _stage.Bounds.Width;
        double height = _stage.Bounds.Height;
        double centre = width / 2;

        // Alternate sides, with a little spread, so a run of games does not trace one line.
        int side = _launchCount % 2 == 0 ? -1 : 1;
        double spread = (_launchCount * 37 % 21) - 10;
        _launchCount++;

        flyer.StartX = centre + side * (62 + spread);
        flyer.StartY = 40;
        flyer.EndX = centre + side * 6;
        // The front of the crate is its last 70 px; the cover ends just inside the mouth.
        flyer.EndY = height - 70 + 20;
        flyer.ControlX = flyer.StartX + (flyer.EndX - flyer.StartX) * 0.7;
        flyer.ControlY = flyer.StartY - 28;
        flyer.StartAngle = side * 8;
        flyer.StartMs = now;
        flyer.HasLanded = false;
        flyer.IsActive = true;
        flyer.Image.Source = cover;
        Place(flyer, 0);
    }

    private static void Place(Flyer flyer, double t)
    {
        double p = TravelEasing.Ease(t);
        double inverse = 1 - p;

        // A quadratic curve: lifted a little at the start, then down into the crate.
        double x = inverse * inverse * flyer.StartX + 2 * inverse * p * flyer.ControlX + p * p * flyer.EndX;
        double y = inverse * inverse * flyer.StartY + 2 * inverse * p * flyer.ControlY + p * p * flyer.EndY;
        double scale = 1 + (LandedScale - 1) * p;

        flyer.Shift.X = x - CoverWidth / 2;
        flyer.Shift.Y = y - CoverHeight / 2;
        flyer.Scale.ScaleX = scale;
        flyer.Scale.ScaleY = scale;
        flyer.Turn.Angle = flyer.StartAngle * inverse;
        flyer.Root.Opacity = t < 0.12 ? t / 0.12 : t > 0.82 ? (1 - t) / 0.18 : 1;
    }

    /// <summary>The crate gives a little under each cover and comes back. Returns whether it is moving.</summary>
    private bool Settle(double now)
    {
        if (double.IsNaN(_settleStartMs))
            return false;

        double elapsed = now - _settleStartMs;
        double depth;
        if (elapsed < SettleDownMs)
        {
            depth = SettleDepth * SettleEasing.Ease(elapsed / SettleDownMs);
        }
        else if (elapsed < SettleDownMs + SettleBackMs)
        {
            depth = SettleDepth * (1 - SettleEasing.Ease((elapsed - SettleDownMs) / SettleBackMs));
        }
        else
        {
            _settleStartMs = double.NaN;
            depth = 0;
        }

        _backShift.Y = depth;
        _frontShift.Y = depth;
        return !double.IsNaN(_settleStartMs);
    }

    private sealed class Flyer
    {
        public Flyer()
        {
            Image = new CodecImage
            {
                Stretch = Stretch.UniformToFill,
                LetterboxWideArt = true,
                // A reused flyer must not show the last game's cover while the next one decodes.
                ClearOnSourceChange = true,
            };

            Root = new Border
            {
                Width = CoverWidth,
                Height = CoverHeight,
                CornerRadius = new CornerRadius(4),
                ClipToBounds = true,
                Opacity = 0,
                IsHitTestVisible = false,
                Child = Image,
                RenderTransform = new TransformGroup { Children = { Scale, Turn, Shift } },
            };
        }

        public Border Root { get; }
        public CodecImage Image { get; }
        public ScaleTransform Scale { get; } = new();
        public RotateTransform Turn { get; } = new();
        public TranslateTransform Shift { get; } = new();

        public bool IsActive { get; set; }
        public bool HasLanded { get; set; }
        public double StartMs { get; set; }
        public double StartX { get; set; }
        public double StartY { get; set; }
        public double ControlX { get; set; }
        public double ControlY { get; set; }
        public double EndX { get; set; }
        public double EndY { get; set; }
        public double StartAngle { get; set; }

        public void Stop()
        {
            IsActive = false;
            Root.Opacity = 0;
        }
    }
}
