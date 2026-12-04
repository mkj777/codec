using CommunityToolkit.Mvvm.ComponentModel;
using Codec.Models;
using Codec.Helpers;
using Codec.Notices;
using Codec.Services.Importing;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Codec.Services.Storage;

namespace Codec.ViewModels
{
    public partial class MainViewModel
    {
        internal const string ScanCompleteText = "Library updated";
        internal const string ScanIncompleteText = "Scan incomplete";
        internal const string ScanFailedText = "Scan failed";
        internal const string GameAddFailedText = "Could not add that game";

        private bool _wasImportActive;

        /// <summary>The line the pill shows once a scan has ended.</summary>
        [ObservableProperty] private string _scanResultText = ScanCompleteText;

        /// <summary>
        /// The games the last scan the player started found but could not add. Always empty
        /// after the quiet scan at app start.
        /// </summary>
        [ObservableProperty] private IReadOnlyList<NoticeDetailItem> _scanProblems = [];

        /// <summary>A manual add that failed for a reason other than the file.</summary>
        [ObservableProperty] private bool _isGameAddFailedToastVisible;

        private ScanOutcome _lastScanOutcome;

        /// <summary>
        /// How the most recent scan ended, so a view can tell a finished scan from a stopped one.
        /// A session that only imported by hand leaves it as it was.
        /// </summary>
        public ScanOutcome LastScanOutcome
        {
            get => _lastScanOutcome;
            private set
            {
                // The onboarding title reads this, and the result can land after the scan
                // step has already marked itself complete.
                if (SetProperty(ref _lastScanOutcome, value))
                    OnPropertyChanged(nameof(ScanScreenTitle));
            }
        }

        /// <summary>
        /// Raised on the UI thread for each game the first-run scan adds while onboarding owns
        /// the screen, so its scan step can show the game arriving. Never raised otherwise.
        /// </summary>
        public event EventHandler<Game>? OnboardingGameAdded;

        /// <summary>
        /// What the scan checks its finds against. A Steam sync records owned games before it
        /// has fetched anything for them, and those bare records are left out: counting them
        /// made the scan skip installed Steam games and leave them to the sync, which reaches
        /// them only minutes later. The scan imports them instead, and the commit folds its
        /// result into the record (<see cref="FindSameGameForCommit"/>).
        /// </summary>
        private Task<IReadOnlyCollection<Game>> GetLibrarySnapshotAsync()
            => RunOnUiThreadAsync<IReadOnlyCollection<Game>>(
                () => Games.Where(game => !IsPendingSteamRecord(game)).ToList());

        private static bool IsPendingSteamRecord(Game game)
            => game.IsSteamOwned && !game.IsFullyImported && !game.IsHidden;

        /// <summary>
        /// The game already on the shelf that a scanned one is, checked in the same UI turn as
        /// the commit. A Steam sync publishes on the UI thread too, between the coordinator's
        /// own duplicate check and this commit, so only here is the answer final.
        /// </summary>
        private Game? FindSameGameForCommit(Game scanned)
        {
            foreach (Game existing in Games)
            {
                if (scanned.SteamID is int appId && existing.SteamID == appId)
                    return existing;

                if (IsPendingSteamRecord(existing) &&
                    !string.IsNullOrWhiteSpace(scanned.Executable) &&
                    string.Equals(existing.Executable, scanned.Executable, StringComparison.OrdinalIgnoreCase))
                {
                    return existing;
                }
            }

            return null;
        }

        private async Task CommitImportedGameAsync(Game game)
        {
            var snapshot = await RunOnUiThreadAsync(() =>
            {
                if (RiotGameDuplicateHelper.IsDuplicateGame(game.ImportedFrom, game.FolderLocation, game.LaunchScript, Games))
                {
                    return DeduplicateRiotGamesInMemory();
                }

                Game? existing = FindSameGameForCommit(game);
                Game added;
                if (existing != null)
                {
                    // The scan's import completes the record the sync left. Merging takes the
                    // scan's own view of ownership, so the sync's is put back on top.
                    bool wasSteamOwned = existing.IsSteamOwned;
                    existing.MergeFetchedMetadataFrom(game);
                    existing.IsSteamOwned |= wasSteamOwned;
                    added = existing;

                    // No collection change announces a merge, and the record may already have
                    // had its cover, so no property the shelf listens for flips either.
                    ScheduleLibraryChange();
                }
                else
                {
                    InsertGameSorted(game);
                    added = game;
                }

                if (IsOnboardingScanActive && IsOnboardingOwningScreen && !added.IsHidden)
                {
                    // Posted, so whatever the view does with it can never fail the commit.
                    _uiDispatcher.Post(() => OnboardingGameAdded?.Invoke(this, added));
                }

                // Onboarding is running its own scan step. Hiding it the moment the first
                // game lands drops the player into the library mid-scan, and the step that
                // reports the scan finished then pulls them back out of it.
                if (!IsOnboardingOwningScreen)
                    IsOnboardingVisible = false;
                return DeduplicateRiotGamesInMemory();
            });

            // Not awaited: the write is queued, later saves win, and exit flushes the queue.
            // Waiting held the coordinator's single commit slot for a disk write, and a Steam
            // sync saving the library at the same time made every scanned game wait for it.
            _ = _services.LibraryStorage.SaveAsync(snapshot);
        }

        private List<Game> DeduplicateRiotGamesInMemory()
        {
            var deduplicated = RiotGameDuplicateHelper.DeduplicateByIdentity(Games);
            if (deduplicated.Count == Games.Count)
            {
                return deduplicated;
            }

            // One Reset through the normal handler: it re-tracks every game and refreshes the
            // shelf and the empty state. Detaching the handler around Clear and Add left the
            // games added in between untracked, so their later changes never reached the shelf.
            Games.ReplaceAll(GetSortedGames(deduplicated).ToList());
            return Games.ToList();
        }

        // Share of the import done, 0 to 99, or null while nothing is known yet. Set before the
        // message below, whose change rebuilds the notice that reads it.
        private double? _importProgress;

        /// <summary>
        /// The import notice's title: one activity and one percentage, like the other progress
        /// notices. The share never moves back while the session discovers more games.
        /// </summary>
        private string DescribeImport(GameImportStatusSnapshot snapshot)
        {
            if (!snapshot.IsActive)
            {
                _importProgress = null;
                return string.Empty;
            }

            int done = snapshot.AddedCount + snapshot.SkippedCount + snapshot.FailedCount;
            int total = done + snapshot.QueuedCount + snapshot.ProcessingCount;
            if (total <= 0)
                return "Adding games";

            double percent = Math.Min(99d, (double)done / total * 100d);
            _importProgress = Math.Max(_importProgress ?? 0d, percent);
            return WithPercent("Adding games", _importProgress.Value);
        }

        private void ImportCoordinator_StatusChanged(object? sender, GameImportStatusSnapshot snapshot)
        {
            ObserveFault(RunOnUiThreadAsync(() =>
            {
                bool wasActive = _wasImportActive;
                _wasImportActive = snapshot.IsActive;

                // A new session retires the last one's result, including a "Scan failed" that
                // waits to be dismissed.
                if (snapshot.IsActive && !wasActive)
                    IsScanCompleteVisible = false;

                IsScanning = snapshot.IsScanning;
                IsImportActive = snapshot.IsActive;
                IsImportStatusVisible = snapshot.IsActive && !_isBackgroundStartupScan;
                AddedCount = snapshot.AddedCount;
                ImportRemainingCount = snapshot.QueuedCount + snapshot.ProcessingCount;
                if (!IsOnboardingOwningScreen)
                {
                    IsOnboardingVisible = Games.Count == 0
                        && !snapshot.IsActive
                        && CanOfferOnboarding;
                }

                ImportStatusMessage = DescribeImport(snapshot);
                if (!snapshot.IsActive)
                {
                    bool wasBackgroundStartupScan = _isBackgroundStartupScan;
                    _isBackgroundStartupScan = false;
                    bool settingsChanged = false;
                    string? detectedSteam = _importCoordinator.DetectedSteamClientPath;
                    if (!string.IsNullOrEmpty(detectedSteam) && detectedSteam != _appSettings.SteamClientPath)
                    {
                        _appSettings.SteamClientPath = detectedSteam;
                        settingsChanged = true;
                    }

                    string? detectedEpic = _importCoordinator.DetectedEpicLauncherPath;
                    if (!string.IsNullOrEmpty(detectedEpic) && detectedEpic != _appSettings.EpicLauncherPath)
                    {
                        _appSettings.EpicLauncherPath = detectedEpic;
                        settingsChanged = true;
                    }

                    if (settingsChanged)
                    {
                        ObserveFault(_services.AppSettings.SaveAsync(_appSettings), "Saving detected launcher paths");
                    }

                    if (wasActive)
                    {
                        ShowScanResult(snapshot, wasBackgroundStartupScan);
                    }
                }
            }), "Applying import status");
        }

        /// <summary>
        /// One line for how the scan ended. A clean or incomplete startup scan stays quiet unless
        /// it added something, as before; a stopped one always speaks, because silence there
        /// reads as "nothing to find" and the shelf may now be out of date.
        /// </summary>
        private void ShowScanResult(GameImportStatusSnapshot snapshot, bool wasBackgroundStartupScan)
        {
            // Recorded before either quiet exit below: a cancelled or silent startup scan still ended.
            if (snapshot.Outcome != ScanOutcome.None)
                LastScanOutcome = snapshot.Outcome;

            string? text = snapshot.Outcome switch
            {
                ScanOutcome.Cancelled => null,
                ScanOutcome.Stopped => ScanFailedText,
                ScanOutcome.Incomplete => ScanIncompleteText,
                // Completed, and None for a session that only imported manually: today's line.
                _ => ScanCompleteText,
            };

            if (text == null)
                return;

            bool isStopped = snapshot.Outcome == ScanOutcome.Stopped;
            if (!isStopped && wasBackgroundStartupScan && snapshot.AddedCount <= 0)
                return;

            // How long the line stays is the notice's call: a stopped scan waits to be closed,
            // anything else hides by itself.
            ScanCompleteAddedCount = snapshot.AddedCount;
            ScanProblems = isStopped || snapshot.Outcome == ScanOutcome.Incomplete
                ? ScanResultNotice.ProblemsToShow(snapshot.Issues, startedByUser: !wasBackgroundStartupScan)
                : [];
            ScanResultText = text;
            IsScanCompleteVisible = true;
            RenewNotice(NoticeIds.ScanResult);
        }

        private void ImportCoordinator_NotificationRaised(object? sender, ImportNotification notification)
        {
            if (!notification.IsManual || notification.Severity == ImportNotificationSeverity.Success)
                return;

            ObserveFault(RunOnUiThreadAsync(() =>
            {
                switch (notification.ResultStatus)
                {
                    case GameImportResultStatus.Duplicate:
                        IsGameAlreadyAddedToastVisible = true;
                        RenewNotice(NoticeIds.GameAlreadyAdded);
                        break;
                    case GameImportResultStatus.Invalid:
                        IsGameNotAddedToastVisible = true;
                        RenewNotice(NoticeIds.GameNotAdded);
                        break;
                    default:
                        // Network, artwork or commit trouble: the file was fine, so do not
                        // say it is not a game.
                        IsGameAddFailedToastVisible = true;
                        RenewNotice(NoticeIds.GameAddFailed);
                        break;
                }
            }), "Showing an import notice");
        }

        /// <summary>
        /// For a task nobody awaits. Left alone, its fault only reaches the crash log if the
        /// finalizer happens to see it before the app exits; this writes it down when it happens.
        /// </summary>
        private static void ObserveFault(Task task, string context)
        {
            task.ContinueWith(
                static (faulted, state) => LogBackgroundFault((string)state!, faulted.Exception!),
                context,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        private static void LogBackgroundFault(string context, Exception error)
        {
            Debug.WriteLine($"[Background] {context} failed: {error}");
            try
            {
                // Same file and shape as the crash log Program keeps for unobserved tasks.
                string dir = AppDataPaths.Root;
                Directory.CreateDirectory(dir);
                File.AppendAllText(
                    Path.Combine(dir, "crash.log"),
                    $"{DateTime.Now:u} [background: {context}] {error}{Environment.NewLine}{Environment.NewLine}");
            }
            catch (Exception writeFailure)
            {
                Debug.WriteLine($"Could not write the crash log: {writeFailure.Message}");
            }
        }

        private Task RunOnUiThreadAsync(Action action)
        {
            return _uiDispatcher.InvokeAsync(action);
        }

        private Task<T> RunOnUiThreadAsync<T>(Func<T> action)
        {
            return _uiDispatcher.InvokeAsync(action);
        }
    }
}
