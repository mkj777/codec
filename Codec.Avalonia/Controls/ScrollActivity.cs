using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Codec.Controls;

/// <summary>
/// Puts <c>scrolling</c> on a <see cref="ScrollViewer"/> while its offset moves and for a moment
/// after, so its bars show while something is actually scrolling and hide again at rest.
///
/// Avalonia's own auto-hide only answers the pointer over the bar; a wheel turned over the
/// content never reaches it. Every viewer in the app gets this, including the ones inside other
/// controls' templates, because it hangs off the class rather than off each instance.
/// </summary>
public static class ScrollActivity
{
    public const string ScrollingClass = "scrolling";

    /// <summary>How long the bars stay after the last movement. Provisional.</summary>
    public static readonly TimeSpan HideDelay = TimeSpan.FromSeconds(1);

    private static readonly ConditionalWeakTable<ScrollViewer, DispatcherTimer> Timers = new();
    private static bool _registered;

    public static void Register()
    {
        if (_registered)
            return;

        _registered = true;
        ScrollViewer.ScrollChangedEvent.AddClassHandler<ScrollViewer>(OnScrollChanged);
    }

    private static void OnScrollChanged(ScrollViewer viewer, ScrollChangedEventArgs e)
    {
        // The event bubbles, so an outer viewer hears an inner one; and a change of extent or
        // viewport alone, such as content arriving, is not the reader scrolling.
        if (!ReferenceEquals(e.Source, viewer) ||
            (Math.Abs(e.OffsetDelta.X) < 0.5 && Math.Abs(e.OffsetDelta.Y) < 0.5))
        {
            return;
        }

        viewer.Classes.Add(ScrollingClass);

        DispatcherTimer timer = Timers.GetValue(viewer, static owner =>
        {
            var created = new DispatcherTimer { Interval = HideDelay };
            created.Tick += (_, _) =>
            {
                created.Stop();
                owner.Classes.Remove(ScrollingClass);
            };
            return created;
        });

        timer.Stop();
        timer.Start();
    }
}
