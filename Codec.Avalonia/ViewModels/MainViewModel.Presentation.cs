using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Codec.Models;
using Codec.Infrastructure;
using Codec.Notices;
using Codec.Services.Importing;
using System.Collections.ObjectModel;

namespace Codec.ViewModels;

/// <summary>
/// Codec v2 presentation state: the library tabs, the notices, the
/// first-run scan screen, and the details disclosure. Nothing here reaches past
/// the view layer.
/// </summary>
public partial class MainViewModel
{
    private const int RecentGameCount = 12;

    // -----------------------------------------------------------------------------
    // Library tabs
    // -----------------------------------------------------------------------------

    [ObservableProperty]
    private int _libraryTab = 1; // Installed, every launch; the tab is not remembered.

    partial void OnLibraryTabChanged(int value)
    {
        _recentGames = null;
        RefreshSidebarFilteredGames();
        RefreshDisplayedGames();
        OnPropertyChanged(nameof(IsEmptyViewVisible));
        OnPropertyChanged(nameof(EmptyViewText));
    }

    private HashSet<Game>? _recentGames;

    /// <summary>
    /// Recent is the twelve most recently played games, and only games that have been played:
    /// LastPlayedUtc is set by a launch from Codec and by Steam's own play history. A game with
    /// neither is not recent, however new it is to the library, so a fresh scan shows none.
    /// </summary>
    private bool IsRecentGame(Game game)
    {
        _recentGames ??= Games
            .Where(candidate => IsReadyForLibrary(candidate) && candidate.LastPlayedUtc.HasValue)
            .OrderByDescending(candidate => candidate.LastPlayedUtc)
            .Take(RecentGameCount)
            .ToHashSet();

        return _recentGames.Contains(game);
    }

    // -----------------------------------------------------------------------------
    // Sidebar rest state
    // -----------------------------------------------------------------------------

    /// <summary>
    /// True while any modal owns the screen. The notices stay visible over
    /// them so background work still reports itself, but stop taking clicks:
    /// the Restart action must not answer a question the user has not.
    /// </summary>
    public bool IsAnyModalOpen =>
        IsSettingsVisible ||
        IsOnboardingVisible ||
        IsCloseChoiceVisible ||
        IsMediaOverlayOpen ||
        IsFranchiseOverlayOpen ||
        IsGameSettingsOpen ||
        IsResetting;

    /// <summary>
    /// The empty state and the cold-start loading panel are both centred in the
    /// same cell, and both conditions hold at launch. Loading wins.
    /// </summary>
    public bool IsEmptyLibraryVisible => IsEmptyLibrary && !IsInitialLoading;

    /// <summary>
    /// Set while onboarding drives the first scan, so <c>ScanGamesAsync</c> leaves
    /// the onboarding surface up instead of hiding the scan step it is showing.
    /// </summary>
    public bool IsOnboardingScanActive { get; set; }

    /// <summary>
    /// True while the onboarding surface owns the screen.
    ///
    /// Onboarding ends when the player says so, not when data lands. A scan or a Steam sync
    /// started from inside the flow will produce games, and every path that reacts to a game
    /// arriving used to dismiss onboarding on the spot, dropping the player into the library
    /// mid-scan and then snapping back to the closing step once the scan reported itself done.
    /// </summary>
    public bool IsOnboardingOwningScreen => IsOnboardingVisible && !HasCompletedOnboarding;

    /// <summary>
    /// The reference's count is a single line. Two lines let a taller block push
    /// the view tabs down, so the size joins the count rather than stacking.
    /// </summary>
    public string LibrarySummaryText => $"{LibraryGameCount} {LibraryGameLabel}, {LibraryTotalSizeText}";

    /// <summary>
    /// The Installed or Recent view with nothing in it, while the library itself has games.
    /// A search that finds nothing does not count.
    /// </summary>
    public bool IsEmptyViewVisible =>
        LibraryTab is 1 or 2 && !IsEmptyLibrary && !IsInitialLoading &&
        DisplayedGames.Count == 0 && string.IsNullOrEmpty(_appliedSearchText) &&
        string.IsNullOrEmpty(SelectedImportFilter);

    public string EmptyViewText => LibraryTab == 1
        ? "None installed! Wow, do you even need me?"
        : "No recents.";

    public bool IsSidebarEmpty => SidebarFilteredGames.Count == 0;

    public string SidebarEmptyMessage => HasGames ? "Nothing found" : "No games yet";

    private void NotifySidebarEmptyChanged()
    {
        OnPropertyChanged(nameof(IsSidebarEmpty));
        OnPropertyChanged(nameof(SidebarEmptyMessage));
    }

    // -----------------------------------------------------------------------------
    // First-run scan, shown as the closing step of onboarding
    // -----------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScanScreenTitle))]
    [NotifyPropertyChangedFor(nameof(IsScanScreenBusy))]
    private bool _isScanScreenComplete;

    public string ScanScreenTitle => !IsScanScreenComplete
        ? "Finding your games"
        : LastScanOutcome == ScanOutcome.Stopped ? "The scan failed." : "Your shelf is ready.";

    public bool IsScanScreenBusy => !IsScanScreenComplete;

    /// <summary>What the first-run scan is doing right now, in a few words.</summary>
    public string OnboardingScanActivity => IsScanning
        ? "Looking for games"
        : ImportRemainingCount > 0 ? "Adding games" : "Finishing up";

    public string OnboardingAddedText => AddedCount == 1 ? "1 game added" : $"{AddedCount} games added";

    // -----------------------------------------------------------------------------
    // Loading
    // -----------------------------------------------------------------------------

    private bool _isLoadingIndeterminateRequested = true;

    /// <summary>
    /// The cold-start hairline only sweeps while the loading panel is up. Cover passes
    /// later in the session still set it, and without the gate the hidden hairline kept
    /// animating after the initial load ended.
    /// </summary>
    public bool IsLoadingIndeterminate
    {
        get => _isLoadingIndeterminateRequested && IsInitialLoading;
        set
        {
            if (_isLoadingIndeterminateRequested == value)
                return;

            _isLoadingIndeterminateRequested = value;
            OnPropertyChanged();
        }
    }

    [ObservableProperty] private double _loadingProgress;

    partial void OnIsInitialLoadingChanged(bool value)
    {
        if (value)
            return;

        _isLoadingIndeterminateRequested = true;
        LoadingProgress = 0;
        OnPropertyChanged(nameof(IsLoadingIndeterminate));
    }

    // -----------------------------------------------------------------------------
    // Startup storage
    // -----------------------------------------------------------------------------

    [ObservableProperty] private bool _isLibraryRestoredVisible;
    [ObservableProperty] private bool _isLibraryUnreadableVisible;
    [ObservableProperty] private bool _isSteamSignInNeededVisible;

    private const string LibraryRestoredText = "Library restored from backup";
    private const string LibraryUnreadableText = "Library could not be read";
    private const string SteamSignInNeededText = "Steam needs a new sign-in";

    // -----------------------------------------------------------------------------
    // One-off results
    // -----------------------------------------------------------------------------

    [ObservableProperty] private bool _isActionResultVisible;
    [ObservableProperty] private string _actionResultTitle = string.Empty;
    [ObservableProperty] private string _actionResultDetail = string.Empty;
    [ObservableProperty] private bool _isActionResultFailure;

    /// <summary>
    /// Reports the outcome of something the player asked for and that has nowhere else to
    /// land. v2 has no dialogs, so a notice carries it: the title is the line, the detail is
    /// the quieter second one beneath it. A failure stays until it is closed; anything else
    /// hides by itself like every finished notice.
    /// </summary>
    internal void ShowActionResult(string title, string? detail, bool failed)
    {
        ActionResultTitle = title;
        ActionResultDetail = detail ?? string.Empty;
        IsActionResultFailure = failed;
        IsActionResultVisible = true;
        _noticeBoard.Renew(NoticeIds.ActionResult);
    }

    // -----------------------------------------------------------------------------
    // Notices
    // -----------------------------------------------------------------------------
    // Every flag below is one notice. They stack in the bottom right corner, the most
    // important few at a time; the rest wait their turn.

    private static class NoticeIds
    {
        public const string Update = "update";
        public const string SteamSync = "steam-sync";
        public const string Import = "import";
        public const string ScanProgress = "scan-progress";
        public const string ResetError = "reset-error";
        public const string LibraryUnreadable = "library-unreadable";
        public const string SteamSignIn = "steam-sign-in";
        public const string LibraryRestored = "library-restored";
        public const string ActionResult = "action-result";
        public const string GameMissing = "game-missing";
        public const string GameNotAdded = "game-not-added";
        public const string GameAddFailed = "game-add-failed";
        public const string GameAlreadyAdded = "game-already-added";
        public const string ScanResult = "scan-result";
        public const string Admin = "admin";
    }

    private const string AdminWarningTitle = "Running as Administrator";
    private const string AdminWarningDetail = "Some features may not work correctly.";

    private NoticeBoard _noticeBoard = null!;

    /// <summary>The cards on screen, oldest first, including any still leaving.</summary>
    public ObservableCollection<NoticeItem> Notices => _noticeBoard.Items;

    /// <summary>
    /// The active notices, most important first: the order the single pill used to pick its
    /// one line by. The update states share one card, so checking, downloading and ready
    /// follow each other in place instead of swapping cards.
    /// </summary>
    private List<NoticeSpec> BuildNotices()
    {
        var notices = new List<NoticeSpec>();

        if (IsUpdateErrorVisible)
            notices.Add(NoticeSpec.Standing(NoticeIds.Update, NoticeKind.Error, "Update failed", "Check your connection, then check again in Settings."));
        else if (IsUpdateBannerVisible)
            notices.Add(NoticeSpec.Awaiting(NoticeIds.Update, NoticeKind.UpdateReady, "Update ready", "Restart"));
        else if (IsUpdateDownloadingVisible)
            notices.Add(NoticeSpec.Working(
                NoticeIds.Update,
                WithPercent("Downloading update", UpdateDownloadProgress),
                UpdateDownloadProgress,
                NoticeKind.Download));
        else if (IsUpdateCheckingVisible)
            notices.Add(NoticeSpec.Working(NoticeIds.Update, "Checking for updates"));

        if (IsSteamSyncProgressVisible && SteamSyncEnd == SteamSyncEnd.Stopped)
            notices.Add(NoticeSpec.Standing(NoticeIds.SteamSync, NoticeKind.Error, SteamSyncProgressTitle, SteamSyncProgressMessage));
        else if (IsSteamSyncProgressVisible && SteamSyncEnd == SteamSyncEnd.Cancelled)
            notices.Add(NoticeSpec.Result(NoticeIds.SteamSync, NoticeKind.Info, SteamSyncProgressTitle, SteamSyncProgressMessage));
        else if (IsSteamSyncProgressVisible)
        {
            double? progress = IsSteamSyncProgressIndeterminate || SteamSyncProgressMaximum <= 0
                ? null
                : (double)SteamSyncProgressValue / SteamSyncProgressMaximum * 100d;
            string text = IsSteamSyncProgressIndeterminate
                ? SteamSyncProgressTitle
                : WithPercent(SteamSyncProgressTitle, progress ?? 0d);
            notices.Add(NoticeSpec.Working(NoticeIds.SteamSync, text, progress));
        }

        if (IsImportStatusVisible)
            notices.Add(NoticeSpec.Working(
                NoticeIds.Import, ImportStatusMessage, _importProgress,
                counts: NoticeCount.ForImport(AddedCount, ImportRemainingCount)));

        if (IsScanProgressVisible)
        {
            double? progress = ScanProgressIsIndeterminate
                ? null
                : ScanProgressMaximum > ScanProgressMinimum
                    ? (ScanProgressValue - ScanProgressMinimum) / (ScanProgressMaximum - ScanProgressMinimum) * 100d
                    : 0d;
            notices.Add(NoticeSpec.Working(NoticeIds.ScanProgress, ScanProgressMessage, progress));
        }

        if (IsResetErrorVisible)
            notices.Add(NoticeSpec.Standing(NoticeIds.ResetError, NoticeKind.Error, ResetErrorMessage));
        if (IsLibraryUnreadableVisible)
            notices.Add(NoticeSpec.Standing(NoticeIds.LibraryUnreadable, NoticeKind.Error, LibraryUnreadableText, "The file was set aside, not deleted. Restart Codec to try again."));
        if (IsSteamSignInNeededVisible)
            notices.Add(NoticeSpec.Standing(NoticeIds.SteamSignIn, NoticeKind.Warning, SteamSignInNeededText));
        if (IsLibraryRestoredVisible)
            notices.Add(NoticeSpec.Standing(NoticeIds.LibraryRestored, NoticeKind.Info, LibraryRestoredText));

        if (IsActionResultVisible)
        {
            notices.Add(IsActionResultFailure
                ? NoticeSpec.Standing(NoticeIds.ActionResult, NoticeKind.Error, ActionResultTitle, ActionResultDetail)
                : NoticeSpec.Result(NoticeIds.ActionResult, NoticeKind.Done, ActionResultTitle, ActionResultDetail));
        }

        // A manual add answers straight away, so these keep hiding by themselves as they did.
        if (IsGameMissingToastVisible)
            notices.Add(NoticeSpec.Result(NoticeIds.GameMissing, NoticeKind.Error, "That file no longer exists", "Pick it again from its folder."));
        if (IsGameNotAddedToastVisible)
            notices.Add(NoticeSpec.Result(NoticeIds.GameNotAdded, NoticeKind.Error, "That file is not a game", "Choose the game's own .exe, not an installer."));
        if (IsGameAddFailedToastVisible)
            notices.Add(NoticeSpec.Result(NoticeIds.GameAddFailed, NoticeKind.Error, GameAddFailedText, "Try again in a moment."));
        if (IsGameAlreadyAddedToastVisible)
            notices.Add(NoticeSpec.Result(NoticeIds.GameAlreadyAdded, NoticeKind.Done, "Already in your library"));

        if (IsScanCompleteVisible)
        {
            // A stopped scan waits to be closed, as the coordinator's failure always asked
            // (AutoHide: false), and so does one the player started that left games behind,
            // since it carries the list of them. Everything else clears on its own.
            notices.Add(ScanResultText switch
            {
                ScanFailedText => ScanResultNotice.WithProblems(
                    NoticeSpec.Standing(NoticeIds.ScanResult, NoticeKind.Error, ScanResultText, "Scan again. Games already found were kept."), ScanProblems),
                ScanIncompleteText => ScanResultNotice.WithProblems(
                    NoticeSpec.Result(NoticeIds.ScanResult, NoticeKind.Warning, ScanResultText), ScanProblems),
                _ => NoticeSpec.Result(NoticeIds.ScanResult, NoticeKind.Done, ScanResultText,
                    ScanResultNotice.AddedText(ScanCompleteAddedCount)),
            });
        }

        if (IsUpdateNoUpdateVisible)
            notices.Add(NoticeSpec.Result(NoticeIds.Update, NoticeKind.Done, "Codec is up to date"));
        else if (IsUpdateDevModeVisible)
            notices.Add(NoticeSpec.Result(NoticeIds.Update, NoticeKind.Info, "Dev mode"));

        if (IsAdminWarningVisible)
            notices.Add(NoticeSpec.Standing(NoticeIds.Admin, NoticeKind.Warning, AdminWarningTitle, AdminWarningDetail));

        return notices;
    }

    /// <summary>Clears the one flag behind a notice, and nothing else.</summary>
    private void ClearNotice(string id)
    {
        switch (id)
        {
            case NoticeIds.Update:
                // Checking, downloading and ready are never closed; the update service moves them on.
                IsUpdateErrorVisible = false;
                IsUpdateNoUpdateVisible = false;
                IsUpdateDevModeVisible = false;
                break;
            case NoticeIds.ResetError: IsResetErrorVisible = false; break;
            case NoticeIds.LibraryUnreadable: IsLibraryUnreadableVisible = false; break;
            case NoticeIds.SteamSync: IsSteamSyncProgressVisible = false; break;
            case NoticeIds.SteamSignIn: IsSteamSignInNeededVisible = false; break;
            case NoticeIds.LibraryRestored: IsLibraryRestoredVisible = false; break;
            case NoticeIds.ActionResult: IsActionResultVisible = false; break;
            case NoticeIds.GameMissing: IsGameMissingToastVisible = false; break;
            case NoticeIds.GameNotAdded: IsGameNotAddedToastVisible = false; break;
            case NoticeIds.GameAddFailed: IsGameAddFailedToastVisible = false; break;
            case NoticeIds.GameAlreadyAdded: IsGameAlreadyAddedToastVisible = false; break;
            case NoticeIds.ScanResult: IsScanCompleteVisible = false; break;
            case NoticeIds.Admin: IsAdminWarningVisible = false; break;
        }
    }

    [RelayCommand]
    private void DismissNotice(NoticeItem? notice)
    {
        if (notice is { IsDismissible: true })
            _noticeBoard.Dismiss(notice.Id);
    }

    /// <summary>Appends a percentage without ever exposing a raw count.</summary>
    internal static string WithPercent(string activity, double percent)
        => $"{activity}, {Math.Clamp(Math.Round(percent), 0, 100):0}%";

    /// <summary>
    /// The notices are derived from a dozen independent flags, so they are rebuilt whenever
    /// any of them moves.
    /// </summary>
    private static readonly HashSet<string> NoticeTriggers =
    [
        nameof(IsUpdateErrorVisible),
        nameof(IsUpdateBannerVisible),
        nameof(IsUpdateDownloadingVisible),
        nameof(UpdateDownloadProgress),
        nameof(IsUpdateCheckingVisible),
        nameof(IsUpdateNoUpdateVisible),
        nameof(IsUpdateDevModeVisible),
        nameof(IsGameMissingToastVisible),
        nameof(IsSteamSyncProgressVisible),
        nameof(IsSteamSyncProgressIndeterminate),
        nameof(SteamSyncEnd),
        nameof(SteamSyncProgressMessage),
        nameof(SteamSyncProgressTitle),
        nameof(SteamSyncProgressValue),
        nameof(SteamSyncProgressMaximum),
        nameof(IsImportStatusVisible),
        nameof(ImportStatusMessage),
        nameof(AddedCount),
        nameof(ImportRemainingCount),
        nameof(IsScanProgressVisible),
        nameof(ScanProgressMessage),
        nameof(ScanProgressIsIndeterminate),
        nameof(ScanProgressValue),
        nameof(ScanProgressMaximum),
        nameof(ScanProgressMinimum),
        nameof(IsResetErrorVisible),
        nameof(ResetErrorMessage),
        nameof(IsLibraryUnreadableVisible),
        nameof(IsSteamSignInNeededVisible),
        nameof(IsLibraryRestoredVisible),
        nameof(IsActionResultVisible),
        nameof(ActionResultTitle),
        nameof(ActionResultDetail),
        nameof(IsActionResultFailure),
        nameof(IsGameNotAddedToastVisible),
        nameof(IsGameAddFailedToastVisible),
        nameof(IsGameAlreadyAddedToastVisible),
        nameof(IsScanCompleteVisible),
        nameof(ScanResultText),
        nameof(ScanCompleteAddedCount),
        nameof(ScanProblems),
        nameof(IsAdminWarningVisible),
    ];

    private static readonly HashSet<string> ModalTriggers =
    [
        nameof(IsSettingsVisible),
        nameof(IsOnboardingVisible),
        nameof(IsCloseChoiceVisible),
        nameof(IsMediaOverlayOpen),
        nameof(IsFranchiseOverlayOpen),
        nameof(IsGameSettingsOpen),
        nameof(IsResetting),
    ];

    private void InitializeNoticeTracking()
    {
        _noticeBoard = new NoticeBoard(new DispatcherNoticeScheduler(_uiDispatcher), ClearNotice);

        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == null)
                return;

            if (NoticeTriggers.Contains(e.PropertyName))
                RefreshNotices();

            if (ModalTriggers.Contains(e.PropertyName))
                OnPropertyChanged(nameof(IsAnyModalOpen));
        };

        RefreshNotices();
    }

    private void RefreshNotices() => _noticeBoard.Update(BuildNotices());

    /// <summary>Restarts a finished notice's clock when the same thing happens again.</summary>
    private void RenewNotice(string id) => _noticeBoard.Renew(id);

    /// <summary>Runs the board's clocks on the UI thread, where the flags they clear live.</summary>
    private sealed class DispatcherNoticeScheduler(IUiDispatcher dispatcher) : INoticeScheduler
    {
        public IDisposable Schedule(TimeSpan delay, Action action)
        {
            var cancellation = new CancellationTokenSource();
            _ = RunAsync(delay, action, cancellation.Token);
            return new CancelOnDispose(cancellation);
        }

        /// <summary>Disposing stops the pending notice action, which CancellationTokenSource.Dispose alone does not.</summary>
        private sealed class CancelOnDispose(CancellationTokenSource source) : IDisposable
        {
            public void Dispose()
            {
                try { source.Cancel(); }
                catch (ObjectDisposedException) { }
                source.Dispose();
            }
        }

        private async Task RunAsync(TimeSpan delay, Action action, CancellationToken token)
        {
            try
            {
                await Task.Delay(delay, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            dispatcher.Post(() =>
            {
                if (!token.IsCancellationRequested)
                    action();
            });
        }
    }
}
