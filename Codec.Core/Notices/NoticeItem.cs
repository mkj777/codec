using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Codec.Notices;

/// <summary>
/// One card on screen. It lives as long as its notice stays among the shown ones, and is
/// updated in place, so a percentage moving does not rebuild the card.
/// </summary>
public sealed partial class NoticeItem : ObservableObject
{
    internal NoticeItem(string id) => Id = id;

    public string Id { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsError))]
    [NotifyPropertyChangedFor(nameof(IsSpinning))]
    private NoticeKind _kind;

    [ObservableProperty] private string _text = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    private string _detail = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSpinning))]
    private bool _isBusy;

    [ObservableProperty] private bool _isIndeterminate;
    [ObservableProperty] private double _progress;

    /// <summary>
    /// Set once the card has been busy and never cleared, so a card whose work ends keeps
    /// the room its progress line took and does not shrink under the cards above it.
    /// </summary>
    [ObservableProperty] private bool _hasProgressTrack;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAction))]
    private string? _actionText;

    [ObservableProperty] private bool _isDismissible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasItems))]
    private IReadOnlyList<NoticeDetailItem> _items = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCounts))]
    private IReadOnlyList<NoticeCount> _counts = [];

    public bool HasCounts => Counts.Count > 0;

    /// <summary>Whether the card shows its rows. Only the player opens it.</summary>
    [ObservableProperty] private bool _isExpanded;

    public bool HasItems => Items.Count > 0;

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = HasItems && !IsExpanded;

    /// <summary>False while the card plays its exit, just before it leaves the list.</summary>
    [ObservableProperty] private bool _isShown;

    public bool HasDetail => Detail.Length > 0;

    public bool HasAction => !string.IsNullOrEmpty(ActionText);

    public bool IsError => Kind == NoticeKind.Error;

    public bool IsSpinning => IsBusy && Kind == NoticeKind.Busy;

    internal bool AutoHides { get; private set; }

    /// <summary>Copies the spec in and says whether what the card reads changed.</summary>
    internal bool Apply(NoticeSpec spec)
    {
        bool itemsChanged = !Items.SequenceEqual(spec.Items);
        bool countsChanged = !Counts.SequenceEqual(spec.Counts);
        bool contentChanged = Kind != spec.Kind || Text != spec.Text || Detail != spec.Detail || itemsChanged || countsChanged;

        Kind = spec.Kind;
        Text = spec.Text;
        Detail = spec.Detail;
        IsBusy = spec.IsBusy;
        IsIndeterminate = spec.IsBusy && spec.Progress is null;
        Progress = Math.Clamp(spec.Progress ?? 0d, 0d, 100d);
        if (spec.IsBusy)
            HasProgressTrack = true;
        ActionText = spec.ActionText;
        IsDismissible = spec.IsDismissible && !spec.IsBusy;
        AutoHides = spec.AutoHides && !spec.IsBusy;

        if (countsChanged)
            Counts = spec.Counts;

        // Swapped only when the rows differ, so an open list is not rebuilt under the pointer.
        if (itemsChanged)
            Items = spec.Items;
        if (!HasItems)
            IsExpanded = false;

        return contentChanged;
    }
}
