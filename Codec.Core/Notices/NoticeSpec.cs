namespace Codec.Notices;

/// <summary>What a notice is about, which decides its icon and colour and nothing else.</summary>
public enum NoticeKind
{
    /// <summary>Work in flight: a scan, an import, a Steam sync, an update check.</summary>
    Busy,

    /// <summary>An update coming down.</summary>
    Download,

    /// <summary>An update downloaded and waiting for a restart.</summary>
    UpdateReady,

    /// <summary>Something finished the way it should.</summary>
    Done,

    /// <summary>Worth knowing, neither good nor bad.</summary>
    Info,

    /// <summary>Sundown works, but not fully.</summary>
    Warning,

    /// <summary>Something failed.</summary>
    Error,
}

/// <summary>What a count on a notice stands for. The view picks the icon and the spoken label.</summary>
public enum NoticeCountKind
{
    Added,
    Processing,
}

/// <summary>One icon-and-number pair on a notice's second line.</summary>
public sealed record NoticeCount(NoticeCountKind Kind, int Value)
{
    /// <summary>The pairs an import shows: games added so far, and games still being processed (hidden at 0).</summary>
    public static IReadOnlyList<NoticeCount> ForImport(int added, int processing) =>
        processing > 0
            ? [new(NoticeCountKind.Added, added), new(NoticeCountKind.Processing, processing)]
            : [new(NoticeCountKind.Added, added)];
}

/// <summary>One row of an opened notice: what it is about, and one plain line on why.</summary>
public sealed record NoticeDetailItem(string Name, string Reason);

/// <summary>
/// One active notice as the view model sees it right now. The board turns a list of these,
/// most important first, into the cards on screen.
/// </summary>
public sealed record NoticeSpec
{
    public required string Id { get; init; }

    public required NoticeKind Kind { get; init; }

    public required string Text { get; init; }

    /// <summary>The quieter second line. Empty for nearly every notice.</summary>
    public string Detail { get; init; } = string.Empty;

    public bool IsBusy { get; init; }

    /// <summary>0 to 100 while busy, or null when there is no honest percentage.</summary>
    public double? Progress { get; init; }

    public string? ActionText { get; init; }

    public bool IsDismissible { get; init; }

    public bool AutoHides { get; init; }

    /// <summary>
    /// Rows the card can be opened to show, below its text. Empty for nearly every notice;
    /// a card with rows stays collapsed until the player opens it.
    /// </summary>
    public IReadOnlyList<NoticeDetailItem> Items { get; init; } = [];

    /// <summary>Icon-and-number pairs on the second line, for live tallies. Empty for nearly every notice.</summary>
    public IReadOnlyList<NoticeCount> Counts { get; init; } = [];

    /// <summary>In progress: no close button, stays until the work ends.</summary>
    public static NoticeSpec Working(string id, string text, double? progress = null, NoticeKind kind = NoticeKind.Busy, IReadOnlyList<NoticeCount>? counts = null) => new()
    {
        Id = id,
        Kind = kind,
        Text = text,
        IsBusy = true,
        Progress = progress,
        Counts = counts ?? [],
    };

    /// <summary>Finished: hides by itself, and can be closed sooner.</summary>
    public static NoticeSpec Result(string id, NoticeKind kind, string text, string? detail = null) => new()
    {
        Id = id,
        Kind = kind,
        Text = text,
        Detail = detail ?? string.Empty,
        IsDismissible = true,
        AutoHides = true,
    };

    /// <summary>Needs to be seen: stays until the player closes it.</summary>
    public static NoticeSpec Standing(string id, NoticeKind kind, string text, string? detail = null) => new()
    {
        Id = id,
        Kind = kind,
        Text = text,
        Detail = detail ?? string.Empty,
        IsDismissible = true,
    };

    /// <summary>Waits for its action: no close button, stays until the state behind it changes.</summary>
    public static NoticeSpec Awaiting(string id, NoticeKind kind, string text, string actionText) => new()
    {
        Id = id,
        Kind = kind,
        Text = text,
        ActionText = actionText,
    };
}
