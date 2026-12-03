using System.Collections.ObjectModel;

namespace Codec.Notices;

/// <summary>Runs an action once after a delay. Disposing the handle cancels it.</summary>
public interface INoticeScheduler
{
    IDisposable Schedule(TimeSpan delay, Action action);
}

/// <summary>
/// Turns the notices that are active right now into the cards on screen.
///
/// The view model hands over every active notice, most important first, whenever anything
/// behind them moves. The board shows the most important few, keeps the rest waiting, hides
/// finished ones after a while, and holds a leaving card in the list long enough for its exit
/// to play. Closing a card goes back to the view model through <c>dismiss</c>, which clears
/// the one flag behind it; the next <see cref="Update"/> then takes the card away.
/// </summary>
public sealed class NoticeBoard
{
    public const int DefaultCapacity = 3;
    public static readonly TimeSpan DefaultAutoHideDelay = TimeSpan.FromSeconds(4);

    /// <summary>At or above the card's exit transition, or the card vanishes mid-exit.</summary>
    public static readonly TimeSpan DefaultLeaveDelay = TimeSpan.FromMilliseconds(260);

    private readonly INoticeScheduler _scheduler;
    private readonly Action<string> _dismiss;
    private readonly int _capacity;
    private readonly TimeSpan _autoHideDelay;
    private readonly TimeSpan _leaveDelay;
    private readonly Dictionary<NoticeItem, IDisposable> _hideTimers = new();
    private readonly Dictionary<NoticeItem, IDisposable> _leaveTimers = new();

    public NoticeBoard(
        INoticeScheduler scheduler,
        Action<string> dismiss,
        int capacity = DefaultCapacity,
        TimeSpan? autoHideDelay = null,
        TimeSpan? leaveDelay = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);

        _scheduler = scheduler;
        _dismiss = dismiss;
        _capacity = capacity;
        _autoHideDelay = autoHideDelay ?? DefaultAutoHideDelay;
        _leaveDelay = leaveDelay ?? DefaultLeaveDelay;
    }

    /// <summary>
    /// The cards in the order they arrived, oldest first, including any still playing their
    /// exit. The view stacks them from the corner outward, so the newest sits furthest out.
    /// </summary>
    public ObservableCollection<NoticeItem> Items { get; } = new();

    /// <summary>The cards that are up and not leaving.</summary>
    public IEnumerable<NoticeItem> Shown => Items.Where(item => item.IsShown);

    /// <param name="active">Every active notice, most important first.</param>
    public void Update(IReadOnlyList<NoticeSpec> active)
    {
        var shown = new List<NoticeSpec>(_capacity);
        var shownIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (NoticeSpec spec in active)
        {
            if (shown.Count == _capacity)
                break;
            if (shownIds.Add(spec.Id))
                shown.Add(spec);
        }

        foreach (NoticeItem item in Items.ToList())
        {
            if (item.IsShown && !shownIds.Contains(item.Id))
                Leave(item);
        }

        foreach (NoticeSpec spec in shown)
        {
            NoticeItem? item = Items.FirstOrDefault(candidate => candidate.Id == spec.Id);
            if (item == null)
            {
                item = new NoticeItem(spec.Id);
                item.Apply(spec);
                item.IsShown = true;
                Items.Add(item);
                StartAutoHide(item);
                continue;
            }

            bool returning = !item.IsShown;
            if (returning)
            {
                Cancel(_leaveTimers, item);
                item.IsShown = true;
            }

            bool changed = item.Apply(spec);
            if (!item.AutoHides)
                Cancel(_hideTimers, item);
            else if (returning || changed || !_hideTimers.ContainsKey(item))
                StartAutoHide(item);
        }
    }

    /// <summary>Closes one notice: the close button, and the auto-hide when it runs out.</summary>
    public void Dismiss(string id) => _dismiss(id);

    /// <summary>
    /// Gives a finished notice its full time again, for when the same thing happens twice in a
    /// row and the card already on screen would otherwise leave on the first one's clock.
    /// </summary>
    public void Renew(string id)
    {
        NoticeItem? item = Items.FirstOrDefault(candidate => candidate.Id == id && candidate.IsShown);
        if (item is { AutoHides: true })
            StartAutoHide(item);
    }

    private void StartAutoHide(NoticeItem item)
    {
        Cancel(_hideTimers, item);
        if (!item.AutoHides)
            return;

        IDisposable? timer = null;
        timer = _scheduler.Schedule(_autoHideDelay, () =>
        {
            // A newer clock owns the card now; this one was cancelled too late to stop.
            if (!_hideTimers.TryGetValue(item, out IDisposable? current) || !ReferenceEquals(current, timer))
                return;

            _hideTimers.Remove(item);
            if (item.IsShown)
                Dismiss(item.Id);
        });
        _hideTimers[item] = timer;
    }

    private void Leave(NoticeItem item)
    {
        Cancel(_hideTimers, item);
        item.IsShown = false;

        IDisposable? timer = null;
        timer = _scheduler.Schedule(_leaveDelay, () =>
        {
            if (!_leaveTimers.TryGetValue(item, out IDisposable? current) || !ReferenceEquals(current, timer))
                return;

            _leaveTimers.Remove(item);
            if (!item.IsShown)
                Items.Remove(item);
        });
        _leaveTimers[item] = timer;
    }

    private static void Cancel(Dictionary<NoticeItem, IDisposable> timers, NoticeItem item)
    {
        if (timers.Remove(item, out IDisposable? timer))
            timer.Dispose();
    }
}
