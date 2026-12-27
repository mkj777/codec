using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Codec.Views;

public sealed partial class FranchiseTimelineControl : UserControl
{
    private const double WheelStep = 64;

    public FranchiseTimelineControl()
    {
        InitializeComponent();
        // Tunnel: a timeline is a row, so the wheel has to turn into sideways travel before the
        // scroll viewer sees it as a vertical delta it cannot use.
        Timeline.AddHandler(PointerWheelChangedEvent, Timeline_PointerWheelChanged, RoutingStrategies.Tunnel);
    }

    private void Timeline_PointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        bool canScrollDown = Timeline.Extent.Height > Timeline.Viewport.Height + 0.5;
        if (canScrollDown || e.Delta.Y == 0) return;

        double max = Math.Max(0, Timeline.Extent.Width - Timeline.Viewport.Width);
        double x = Math.Clamp(Timeline.Offset.X - e.Delta.Y * WheelStep, 0, max);
        Timeline.Offset = new Vector(x, Timeline.Offset.Y);
        e.Handled = true;
    }
}
