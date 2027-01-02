using Codec.Models;
using Codec.Helpers;
using Codec.Services.Logging;
using Codec.Services.Scanning;
using Codec.Services.Scanning.Scanners;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace Codec.Services.Importing
{
    public sealed class LibraryImportCoordinator : IDisposable
    {
        private readonly IGameImportPipeline _pipeline;
        private readonly Func<Task<IReadOnlyCollection<Game>>> _librarySnapshotProvider;
        private readonly Func<Game, Task> _commitImportedGameAsync;
        private readonly Func<CancellationToken, Task>? _postScanMaintenanceAsync;
        private readonly IGameScanSource _scanner;
        private sealed record ImportWorkItem(GameImportRequest Request, CancellationToken CancellationToken);

        private readonly Channel<ImportWorkItem> _queue;
        private readonly HashSet<string> _reservedExecutables = new(StringComparer.OrdinalIgnoreCase);
        private readonly object _stateGate = new();
        private readonly CancellationTokenSource _disposeCts = new();
        private readonly SemaphoreSlim _commitGate = new(1, 1);
        private readonly ScanConcurrencyOptions _concurrency;
        private readonly List<Task> _workerTasks = new();

        private CancellationTokenSource _scanCts = new();
        private volatile bool _drainQueue;
        private Stopwatch? _clickStopwatch;

        private bool _isScanRunning;
        private bool _isFinalizingScan;
        private bool _scanNeedsFinalization;
        private int _queuedCount;
        private int _processingCount;
        private int _addedCount;
        private int _skippedCount;
        private int _failedCount;
        private int _lastCompletedSessionTotal;
        private TaskCompletionSource<bool> _idleTcs = CreateCompletedIdleSource();

        // How the session's scan ended, read once the session is idle. A manual-only session
        // has no scan and reports ScanOutcome.None.
        private bool _sessionHadScan;
        private bool _scanStopped;
        private bool _scanCancelled;
        private bool _scanSourceFailed;

        // What the session found but could not add, for the player. Reset with the counters.
        private readonly List<ImportIssue> _issues = new();

        public string? DetectedSteamClientPath => _scanner.DetectedSteamClientPath;
        public string? DetectedEpicLauncherPath => _scanner.DetectedEpicLauncherPath;

        public event EventHandler<GameImportStatusSnapshot>? StatusChanged;
        public event EventHandler<ImportNotification>? NotificationRaised;

        public LibraryImportCoordinator(
            IGameImportPipeline pipeline,
            IGameScanSource scanner,
            Func<Task<IReadOnlyCollection<Game>>> librarySnapshotProvider,
            Func<Game, Task> commitImportedGameAsync,
            Func<CancellationToken, Task>? postScanMaintenanceAsync = null,
            ScanConcurrencyOptions? concurrency = null)
        {
            _pipeline = pipeline;
            _scanner = scanner;
            _librarySnapshotProvider = librarySnapshotProvider;
            _commitImportedGameAsync = commitImportedGameAsync;
            _postScanMaintenanceAsync = postScanMaintenanceAsync;
            _concurrency = concurrency ?? ScanConcurrencyOptions.CreateAdaptive();
            _queue = Channel.CreateBounded<ImportWorkItem>(new BoundedChannelOptions(_concurrency.ImportQueueCapacity)
            {
                SingleReader = false,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.Wait
            });

            for (int i = 0; i < _concurrency.ImportWorkers; i++)
            {
                _workerTasks.Add(ProcessQueueAsync(i));
            }
        }

        public async Task StartScanAsync()
        {
            _clickStopwatch = Stopwatch.StartNew();

            lock (_stateGate)
            {
                if (IsBusy_NoLock())
                {
                    RaiseNotification(new ImportNotification(
                        "Library Import",
                        "A scan is already running in the background.",
                        ImportNotificationSeverity.Warning));
                    return;
                }

                _drainQueue = false;
                ResetSessionCountsIfIdle_NoLock();
                _idleTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _isScanRunning = true;
                _scanNeedsFinalization = true;
                _sessionHadScan = true;
            }

            ScanLogFile.BeginSession();

            PublishStatus();
            RaiseNotification(new ImportNotification(
                "Library Import",
                "Scanning for games in the background.",
                ImportNotificationSeverity.Informational));

            _ = RunScanAsync();
            await Task.CompletedTask;
        }

        public void Cancel()
        {
            _drainQueue = true;

            CancellationTokenSource old;
            lock (_stateGate)
            {
                old = _scanCts;
                _scanCts = new CancellationTokenSource();
            }

            // Not disposed: a manual add or a starting scan may have just read its token, and a
            // cancelled source holds nothing that needs releasing.
            old.Cancel();

            PublishStatus();
        }

        public async Task CancelAndDrainAsync()
        {
            Cancel();
            await WaitForIdleAsync().ConfigureAwait(false);
        }

        public Task WaitForIdleAsync()
        {
            lock (_stateGate)
            {
                if (!IsBusy_NoLock())
                {
                    return Task.CompletedTask;
                }

                return _idleTcs.Task;
            }
        }

        private async Task RunScanAsync()
        {
            var clickSw = _clickStopwatch;
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_scanCts.Token, _disposeCts.Token);
            try
            {
                await Task.Run(async () =>
                {
                    await foreach (var candidate in _scanner.ScanIncrementallyAsync(
                        linkedCts.Token,
                        clickStopwatch: clickSw,
                        sourceFailed: MarkScanSourceFailed,
                        candidateFailed: RecordIssue).ConfigureAwait(false))
                    {
                        try
                        {
                            await TryEnqueueScanCandidateAsync(candidate, linkedCts.Token).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException || !linkedCts.IsCancellationRequested)
                        {
                            // One candidate that cannot be queued is that candidate's problem,
                            // not the end of the scan for every game after it.
                            candidate.LogBatch?.Flush("✗ FAILED", $"enqueue error: {ex.GetType().Name}: {ex.Message}");
                            GameScanner.LogSession($"Could not queue '{candidate.GameName}': {ex.Message}");
                            lock (_stateGate)
                            {
                                _failedCount++;
                            }

                            RecordIssue(new ImportIssue(DisplayName(candidate.GameName, candidate.FolderLocation, candidate.ExecutablePath), ImportIssueReason.Unexpected));
                            PublishStatus();
                        }
                    }
                }).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                lock (_stateGate)
                {
                    _scanCancelled = true;
                }
            }
            catch (Exception ex)
            {
                lock (_stateGate)
                {
                    _scanStopped = true;
                }

                GameScanner.LogSession($"Background scan failed: {ex.Message}");
                RaiseNotification(new ImportNotification(
                    "Library Import",
                    "The background scan stopped because of an error.",
                    ImportNotificationSeverity.Error,
                    AutoHide: false));
            }
            finally
            {
                lock (_stateGate)
                {
                    _isScanRunning = false;
                }

                PublishStatus();
                TryFinalizeScanIfIdle();
            }
        }

        public async Task<ImportEnqueueResult> EnqueueManualExecutableAsync(string executablePath)
        {
            if (string.IsNullOrWhiteSpace(executablePath))
            {
                return new ImportEnqueueResult(ImportEnqueueResultStatus.Invalid, "No executable was selected.");
            }

            string normalizedPath;
            try
            {
                normalizedPath = Path.GetFullPath(executablePath);
            }
            catch
            {
                return new ImportEnqueueResult(ImportEnqueueResultStatus.Invalid, "The selected executable path is invalid.");
            }

            if (!File.Exists(normalizedPath))
            {
                return new ImportEnqueueResult(ImportEnqueueResultStatus.Missing, "The selected executable no longer exists.");
            }

            var librarySnapshot = await _librarySnapshotProvider().ConfigureAwait(false);
            if (librarySnapshot.Any(g => string.Equals(g.Executable, normalizedPath, StringComparison.OrdinalIgnoreCase)))
            {
                return new ImportEnqueueResult(ImportEnqueueResultStatus.Duplicate, "This executable is already in your library.");
            }

            lock (_stateGate)
            {
                _drainQueue = false;
                ResetSessionCountsIfIdle_NoLock();
                // Only a fresh session gets a fresh idle signal; replacing it mid-scan would strand
                // anyone already waiting for the scan to end.
                if (!IsBusy_NoLock())
                {
                    _idleTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                }
                if (!_reservedExecutables.Add(normalizedPath))
                {
                    return new ImportEnqueueResult(ImportEnqueueResultStatus.Duplicate, "This executable is already queued for import.");
                }

                _queuedCount++;
            }

            GameCandidate? game = await Task.Run(() => HeuristicScanner.FindGameOf(normalizedPath)).ConfigureAwait(false);
            string folder = game?.FolderPath ?? Path.GetDirectoryName(normalizedPath) ?? string.Empty;
            string nameHint = game?.Name ?? Path.GetFileNameWithoutExtension(normalizedPath);
            var manualBatch = new ScanLogBatch(nameHint, PlatformSourceNames.Manual);
            var request = new GameImportRequest(
                normalizedPath,
                folder,
                nameHint,
                PlatformSourceNames.Manual,
                IsManual: true,
                LogBatch: manualBatch);
            try
            {
                await _queue.Writer.WriteAsync(
                    new ImportWorkItem(request, _scanCts.Token),
                    _disposeCts.Token).ConfigureAwait(false);
            }
            catch
            {
                RollBackQueuedReservation(normalizedPath);
                throw;
            }

            PublishStatus();
            return new ImportEnqueueResult(ImportEnqueueResultStatus.Accepted, "Game queued for background import.");
        }

        /// <summary>
        /// A launcher owns its install folder, so an executable anywhere beneath it belongs to
        /// that game. The heuristic scan otherwise finds a second binary of the same game
        /// (Fortnite's shipping client beside its launcher) and tries to add it again.
        /// </summary>
        private static bool IsInsideLauncherInstall(string executablePath, IEnumerable<Game> library)
        {
            string exe;
            try
            {
                exe = Path.GetFullPath(executablePath);
            }
            catch (Exception)
            {
                return false;
            }

            foreach (Game game in library)
            {
                // Only real launcher installs own their folder; a heuristic or manual game can
                // carry a metadata SteamID while its folder is just its executable's directory.
                if ((!game.IsSteamLaunchTarget && !game.IsEpicLaunchTarget) ||
                    string.IsNullOrWhiteSpace(game.FolderLocation))
                {
                    continue;
                }

                try
                {
                    string root = Path.GetFullPath(game.FolderLocation).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                        + Path.DirectorySeparatorChar;
                    if (exe.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch (Exception)
                {
                    // A malformed stored path simply cannot match.
                }
            }

            return false;
        }

        private async Task TryEnqueueScanCandidateAsync(ValidatedScanCandidate candidate, CancellationToken cancellationToken)
        {
            if (_drainQueue)
            {
                candidate.LogBatch?.Flush("– SKIPPED", "scan cancelled / draining queue");
                return;
            }

            var batch = candidate.LogBatch;
            batch?.Log($"ENQUEUE source={candidate.ImportSource} exe={candidate.ExecutablePath} lnk={candidate.LaunchScriptPath} epic={candidate.EpicAppId} metadata='{candidate.MetadataLookupName ?? "-"}'");
            bool isEpicGame = !string.IsNullOrWhiteSpace(candidate.EpicAppId);
            var wholeLibrary = await _librarySnapshotProvider().ConfigureAwait(false);
            var librarySnapshot = Comparable(isEpicGame, candidate.ImportSource == PlatformSourceNames.Steam, wholeLibrary);

            bool hasExe = !string.IsNullOrWhiteSpace(candidate.ExecutablePath);
            string reservationKey = GetReservationKey(candidate);

            if (hasExe && librarySnapshot.Any(g => string.Equals(g.Executable, candidate.ExecutablePath, StringComparison.OrdinalIgnoreCase)))
            {
                batch?.Flush("✗ DENIED", "already in library (exe match)");
                IncrementSkipped();
                return;
            }

            if (hasExe && IsInsideLauncherInstall(candidate.ExecutablePath, librarySnapshot))
            {
                batch?.Flush("✗ DENIED", "inside the install folder of a game already in library");
                IncrementSkipped();
                return;
            }

            if (candidate.SteamAppId.HasValue && librarySnapshot.Any(g => g.SteamID == candidate.SteamAppId.Value))
            {
                batch?.Flush("✗ DENIED", $"steam id {candidate.SteamAppId} already in library");
                IncrementSkipped();
                return;
            }

            if (isEpicGame && EpicGameDuplicateHelper.IsDuplicateGame(candidate.EpicAppId!, candidate.FolderLocation, wholeLibrary))
            {
                batch?.Flush("✗ DENIED", $"epic id {candidate.EpicAppId} or its folder already in library");
                IncrementSkipped();
                return;
            }

            if (RiotGameDuplicateHelper.IsDuplicateGame(candidate.ImportSource, candidate.FolderLocation, candidate.LaunchScriptPath, librarySnapshot))
            {
                batch?.Flush("✗ DENIED", $"Riot target already in library: folder='{candidate.FolderLocation}' lnk='{candidate.LaunchScriptPath}'");
                IncrementSkipped();
                return;
            }

            lock (_stateGate)
            {
                ResetSessionCountsIfIdle_NoLock();
                if (!_reservedExecutables.Add(reservationKey))
                {
                    batch?.Flush("✗ DENIED", $"already reserved (key={reservationKey})");
                    _skippedCount++;
                    PublishStatus_NoLock();
                    return;
                }

                _queuedCount++;
            }

            var request = new GameImportRequest(
                candidate.ExecutablePath,
                candidate.FolderLocation,
                candidate.GameName,
                candidate.ImportSource,
                candidate.SteamAppId,
                candidate.RawgId,
                IsManual: false,
                candidate.LaunchScriptPath,
                candidate.IgdbId,
                candidate.EpicAppId,
                LogBatch: batch,
                MetadataLookupName: candidate.MetadataLookupName,
                IsLookupOpen: candidate.IsLookupOpen);
            try
            {
                await _queue.Writer.WriteAsync(
                    new ImportWorkItem(request, cancellationToken),
                    cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                RollBackQueuedReservation(reservationKey);
                throw;
            }

            PublishStatus();
        }

        private async Task ProcessQueueAsync(int workerId)
        {
            try
            {
                await foreach (var item in _queue.Reader.ReadAllAsync(_disposeCts.Token).ConfigureAwait(false))
                {
                    GameImportRequest request = item.Request;
                    lock (_stateGate)
                    {
                        _queuedCount = Math.Max(0, _queuedCount - 1);
                        _processingCount++;
                    }

                    if (_drainQueue || item.CancellationToken.IsCancellationRequested)
                    {
                        lock (_stateGate)
                        {
                            _processingCount = Math.Max(0, _processingCount - 1);
                            _reservedExecutables.Remove(GetReservationKey(request));
                        }

                        PublishStatus();
                        // The last drained item may be what the cancelled scan waits on to finalize.
                        TryFinalizeScanIfIdle();
                        continue;
                    }

                    try
                    {
                        PublishStatus();
                        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(item.CancellationToken, _disposeCts.Token);
                        var librarySnapshot = await _librarySnapshotProvider().ConfigureAwait(false);
                        var result = await _pipeline.ImportAsync(request, librarySnapshot, linkedCts.Token).ConfigureAwait(false);
                        string fileName = Path.GetFileNameWithoutExtension(request.ExecutablePath);
                        if (request.IsManual && result.Status == GameImportResultStatus.Invalid && !fileName.Equals(request.NameHint, StringComparison.OrdinalIgnoreCase))
                        {
                            request = request with { NameHint = fileName, LogBatch = new ScanLogBatch(fileName, PlatformSourceNames.Manual) };
                            result = await _pipeline.ImportAsync(request, librarySnapshot, linkedCts.Token).ConfigureAwait(false);
                        }

                        switch (result.Status)
                        {
                            // A launcher's game counts even without its full artwork.
                            case GameImportResultStatus.Added when result.Game is { } game &&
                                (result.DetailsFollow || (game.IsFullyImported && (game.DisplayedAssetsReady || !request.IsManual))):
                                bool committed = await CommitOrSkipAsync(game, linkedCts.Token).ConfigureAwait(false);

                                if (request.IsManual && committed)
                                {
                                    RaiseNotification(new ImportNotification(
                                        "Library Import",
                                        result.Message,
                                        ImportNotificationSeverity.Success));
                                }
                                else if (request.IsManual)
                                {
                                    // The final identity check found it already on the shelf;
                                    // without this a manual add ended in silence.
                                    RaiseNotification(new ImportNotification(
                                        "Library Import",
                                        result.Message,
                                        ImportNotificationSeverity.Warning,
                                        IsManual: true,
                                        ResultStatus: GameImportResultStatus.Duplicate));
                                }
                                break;
                            case GameImportResultStatus.Added:
                                lock (_stateGate)
                                {
                                    _failedCount++;
                                }

                                RecordIssue(request, ImportIssueReason.ArtworkMissing);

                                RaiseNotification(new ImportNotification(
                                    "Library Import",
                                    request.IsManual
                                        ? "Sundown finished the metadata pass but the game is still missing required artwork, so it was not added."
                                        : $"Sundown skipped '{request.NameHint}' because required artwork was not ready.",
                                    ImportNotificationSeverity.Error,
                                    IsManual: request.IsManual,
                                    ResultStatus: GameImportResultStatus.Failed));
                                break;
                            case GameImportResultStatus.Duplicate:
                            case GameImportResultStatus.Invalid:
                                lock (_stateGate)
                                {
                                    _skippedCount++;
                                }

                                // A duplicate or something that is not a game is no problem to
                                // report; a game whose files went missing is.
                                if (result.Status == GameImportResultStatus.Invalid && result.Issue is { } invalidIssue)
                                    RecordIssue(request, invalidIssue);

                                if (request.IsManual)
                                {
                                    RaiseNotification(new ImportNotification(
                                        "Library Import",
                                        result.Message,
                                        ImportNotificationSeverity.Warning,
                                        IsManual: true,
                                        ResultStatus: result.Status));
                                }
                                break;
                            default:
                                lock (_stateGate)
                                {
                                    _failedCount++;
                                }

                                RecordIssue(request, result.Issue ?? ImportIssueReason.Unexpected);

                                RaiseNotification(new ImportNotification(
                                    "Library Import",
                                    request.IsManual ? result.Message : $"Sundown could not finish importing '{request.NameHint}'.",
                                    ImportNotificationSeverity.Error,
                                    IsManual: request.IsManual,
                                    ResultStatus: GameImportResultStatus.Failed));
                                break;
                        }
                    }
                    catch (OperationCanceledException) when (item.CancellationToken.IsCancellationRequested || _disposeCts.IsCancellationRequested)
                    {
                        request.LogBatch?.Flush("– CANCELLED", $"worker {workerId} cancelled");
                    }
                    catch (Exception ex)
                    {
                        GameScanner.LogSession($"Commit failed for '{request.ExecutablePath}': {ex.Message}");
                        lock (_stateGate)
                        {
                            _failedCount++;
                        }

                        RecordIssue(request, ImportIssueReason.Unexpected);

                        RaiseNotification(new ImportNotification(
                            "Library Import",
                            $"Sundown could not finish committing '{request.NameHint}'.",
                            ImportNotificationSeverity.Error,
                            IsManual: request.IsManual,
                            ResultStatus: GameImportResultStatus.Failed));
                    }
                    finally
                    {
                        lock (_stateGate)
                        {
                            _processingCount = Math.Max(0, _processingCount - 1);
                            _reservedExecutables.Remove(GetReservationKey(request));
                        }

                        PublishStatus();
                        TryFinalizeScanIfIdle();
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // shutdown
            }
        }

        private async Task<bool> CommitOrSkipAsync(Game game, CancellationToken cancellationToken)
        {
            await _commitGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var latestLibrary = await _librarySnapshotProvider().ConfigureAwait(false);
                if (IsAnyTheSameGame(game, latestLibrary))
                {
                    lock (_stateGate) { _skippedCount++; }
                    return false;
                }

                await _commitImportedGameAsync(game).ConfigureAwait(false);
                lock (_stateGate) { _addedCount++; }
                return true;
            }
            finally
            {
                _commitGate.Release();
            }
        }

        /// <summary>
        /// The games one from a launcher is compared with by more than its own id. An Epic game and a Steam game are never
        /// the same entry, and a game that is only owned on Epic is no copy at all.
        /// </summary>
        internal static IReadOnlyCollection<Game> Comparable(bool isEpicGame, bool isSteamGame, IEnumerable<Game> library) =>
            isEpicGame ? [] : library.Where(game => !EpicGameDuplicateHelper.IsOnlyOwned(game) && !(isSteamGame && game.IsEpicLaunchTarget)).ToList();

        internal static bool IsAnyTheSameGame(Game candidate, IEnumerable<Game> library)
        {
            if (candidate.IsEpicLaunchTarget)
                return EpicGameDuplicateHelper.IsDuplicateGame(candidate.EpicAppId!, candidate.FolderLocation, library);
            library = Comparable(false, candidate.IsSteamLaunchTarget, library);
            bool allowSharedMetadataIdentity = candidate.IsSteamLaunchTarget && candidate.UsesAlternateMetadataLookupName;
            return library.Any(existing =>
                (!string.IsNullOrWhiteSpace(candidate.Executable) &&
                 string.Equals(existing.Executable, candidate.Executable, StringComparison.OrdinalIgnoreCase)) ||
                (candidate.SteamID.HasValue && existing.SteamID == candidate.SteamID) ||
                RiotGameDuplicateHelper.IsDuplicateGame(candidate.ImportedFrom, candidate.FolderLocation, candidate.LaunchScript, new[] { existing }) ||
                (!allowSharedMetadataIdentity && !existing.IsMovedInstallOf(candidate) &&
                 candidate.IgdbId.HasValue && existing.IgdbId == candidate.IgdbId) ||
                (!allowSharedMetadataIdentity && !existing.IsMovedInstallOf(candidate) &&
                 candidate.RawgID.HasValue && existing.RawgID == candidate.RawgID));
        }

        private static string GetReservationKey(GameImportRequest request)
        {
            if (request.SteamAppId.HasValue)
                return $"steam:{request.SteamAppId.Value}";
            if (!string.IsNullOrWhiteSpace(request.EpicAppId))
                return $"epic:{request.EpicAppId}";
            if (RiotGameDuplicateHelper.IsRiotSource(request.ImportSource) && RiotGameDuplicateHelper.TryGetPathKey(request.LaunchScriptPath, out var riotLaunchTarget))
                return $"launch:{riotLaunchTarget}";
            if (RiotGameDuplicateHelper.IsRiotSource(request.ImportSource) && RiotGameDuplicateHelper.TryGetPathKey(request.FolderLocation, out var riotFolderPath))
                return $"folder:{riotFolderPath}";
            if (!string.IsNullOrWhiteSpace(request.ExecutablePath))
                return request.ExecutablePath;
            return $"name:{request.NameHint}";
        }

        private static string GetReservationKey(ValidatedScanCandidate candidate)
        {
            if (candidate.SteamAppId.HasValue)
                return $"steam:{candidate.SteamAppId.Value}";
            if (!string.IsNullOrWhiteSpace(candidate.EpicAppId))
                return $"epic:{candidate.EpicAppId}";
            if (RiotGameDuplicateHelper.IsRiotSource(candidate.ImportSource) && RiotGameDuplicateHelper.TryGetPathKey(candidate.LaunchScriptPath, out var riotLaunchTarget))
                return $"launch:{riotLaunchTarget}";
            if (RiotGameDuplicateHelper.IsRiotSource(candidate.ImportSource) && RiotGameDuplicateHelper.TryGetPathKey(candidate.FolderLocation, out var riotFolderPath))
                return $"folder:{riotFolderPath}";
            if (!string.IsNullOrWhiteSpace(candidate.ExecutablePath))
                return candidate.ExecutablePath;
            return $"name:{candidate.GameName}";
        }

        private void IncrementSkipped()
        {
            lock (_stateGate)
            {
                _skippedCount++;
            }

            PublishStatus();
        }

        private void TryFinalizeScanIfIdle()
        {
            bool runMaintenance = false;
            lock (_stateGate)
            {
                if (_isScanRunning || _isFinalizingScan || _queuedCount > 0 || _processingCount > 0)
                {
                    return;
                }

                if (_scanNeedsFinalization)
                {
                    _scanNeedsFinalization = false;
                    _isFinalizingScan = true;
                    runMaintenance = true;
                }
            }

            if (!runMaintenance)
            {
                RaiseCompletionNotificationIfIdle();
                return;
            }

            PublishStatus();
            _ = FinalizeScanAsync();
        }

        private async Task FinalizeScanAsync()
        {
            try
            {
                if (!_drainQueue && _postScanMaintenanceAsync != null)
                {
                    await _postScanMaintenanceAsync(_disposeCts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (_disposeCts.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Post-scan metadata completion failed: {ex.Message}");
            }
            finally
            {
                lock (_stateGate)
                {
                    _isFinalizingScan = false;
                }

                PublishStatus();
                RaiseCompletionNotificationIfIdle();
            }
        }

        private void RaiseCompletionNotificationIfIdle()
        {
            GameImportStatusSnapshot snapshot = GetSnapshot();
            if (snapshot.IsActive)
            {
                return;
            }

            _idleTcs.TrySetResult(true);

            if (snapshot.AddedCount <= 0 && snapshot.SkippedCount <= 0 && snapshot.FailedCount <= 0)
            {
                if (ScanLogFile.IsSessionActive)
                {
                    ScanLogFile.WriteSummary($"Import results:    {snapshot.AddedCount} added, {snapshot.SkippedCount} skipped, {snapshot.FailedCount} failed");

                    var activeSw = _clickStopwatch;
                    if (activeSw != null && activeSw.IsRunning)
                    {
                        activeSw.Stop();
                        ScanLogFile.WriteSummary($"Total time:       {activeSw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)}s (scan + pipeline)");
                    }

                    ScanLogFile.EndSession();
                }

                return;
            }

            int sessionTotal = snapshot.AddedCount + snapshot.SkippedCount + snapshot.FailedCount;
            lock (_stateGate)
            {
                if (_lastCompletedSessionTotal == sessionTotal)
                {
                    return;
                }

                _lastCompletedSessionTotal = sessionTotal;
            }

            ScanLogFile.WriteSummary($"Import results:    {snapshot.AddedCount} added, {snapshot.SkippedCount} skipped, {snapshot.FailedCount} failed");

            var sw = _clickStopwatch;
            if (sw != null && sw.IsRunning)
            {
                sw.Stop();
                ScanLogFile.WriteSummary($"Total time:       {sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)}s (scan + pipeline)");
            }

            ScanLogFile.EndSession();

            RaiseNotification(new ImportNotification(
                "Library Import",
                $"Background import finished: {snapshot.AddedCount} added, {snapshot.SkippedCount} skipped, {snapshot.FailedCount} failed.",
                snapshot.FailedCount > 0 ? ImportNotificationSeverity.Warning : ImportNotificationSeverity.Success));
        }

        /// <summary>
        /// A scan that has ended but not yet been finalized still counts as busy. Without that,
        /// the moment between the last item and finalization published an idle snapshot, and the
        /// view announced the scan's end twice, the first time before its outcome was known.
        /// </summary>
        private bool IsBusy_NoLock() =>
            _isScanRunning || _isFinalizingScan || _scanNeedsFinalization || _queuedCount > 0 || _processingCount > 0;

        private void ResetSessionCountsIfIdle_NoLock()
        {
            if (IsBusy_NoLock())
            {
                return;
            }

            _addedCount = 0;
            _skippedCount = 0;
            _failedCount = 0;
            _lastCompletedSessionTotal = 0;
            _sessionHadScan = false;
            _scanStopped = false;
            _scanCancelled = false;
            _scanSourceFailed = false;
            _issues.Clear();
        }

        private void MarkScanSourceFailed(string source)
        {
            lock (_stateGate)
            {
                // Marks the scan incomplete, but adds no row: the list names games that were
                // found, and a launcher that could not be read found none.
                _scanSourceFailed = true;
            }

            GameScanner.LogSession($"  Source could not be checked: {source}");
        }

        private void RecordIssue(GameImportRequest request, ImportIssueReason reason)
            => RecordIssue(new ImportIssue(DisplayName(request.NameHint, request.FolderLocation, request.ExecutablePath), reason));

        private void RecordIssue(ImportIssue issue)
        {
            lock (_stateGate)
            {
                _issues.Add(issue);
            }
        }

        /// <summary>The best name a person would recognise: the game's, else its folder's, else its file's.</summary>
        internal static string DisplayName(string? name, string? folder, string? executable)
        {
            if (!string.IsNullOrWhiteSpace(name))
                return name.Trim();

            string folderName = Path.GetFileName(folder?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) ?? string.Empty);
            if (!string.IsNullOrWhiteSpace(folderName))
                return folderName;

            string fileName = Path.GetFileNameWithoutExtension(executable ?? string.Empty);
            return string.IsNullOrWhiteSpace(fileName) ? "Unknown game" : fileName;
        }

        private ScanOutcome GetScanOutcome_NoLock()
        {
            if (!_sessionHadScan || IsBusy_NoLock())
                return ScanOutcome.None;
            if (_scanCancelled || _drainQueue)
                return ScanOutcome.Cancelled;
            if (_scanStopped)
                return ScanOutcome.Stopped;
            if (_scanSourceFailed || _failedCount > 0 || _issues.Count > 0)
                return ScanOutcome.Incomplete;

            return ScanOutcome.Completed;
        }

        private GameImportStatusSnapshot GetSnapshot()
        {
            lock (_stateGate)
            {
                string mode = _isFinalizingScan
                    ? "Checking game details"
                    : _isScanRunning ? "Scanning and adding games in the background" : "Adding games in the background";
                string message = $"{mode}: {_addedCount} added, {_processingCount} processing, {_queuedCount} queued";

                return new GameImportStatusSnapshot(
                    IsActive: IsBusy_NoLock(),
                    IsScanning: _isScanRunning || _isFinalizingScan ||
                        (_scanNeedsFinalization && _queuedCount == 0 && _processingCount == 0),
                    Message: message,
                    QueuedCount: _queuedCount,
                    ProcessingCount: _processingCount,
                    AddedCount: _addedCount,
                    SkippedCount: _skippedCount,
                    FailedCount: _failedCount,
                    Outcome: GetScanOutcome_NoLock(),
                    Issues: _issues.ToArray());
            }
        }

        private void PublishStatus()
        {
            StatusChanged?.Invoke(this, GetSnapshot());
        }

        private void PublishStatus_NoLock()
        {
            StatusChanged?.Invoke(this, GetSnapshot());
        }

        private void RaiseNotification(ImportNotification notification)
        {
            NotificationRaised?.Invoke(this, notification);
        }

        private void RollBackQueuedReservation(string reservationKey)
        {
            lock (_stateGate)
            {
                _queuedCount = Math.Max(0, _queuedCount - 1);
                _reservedExecutables.Remove(reservationKey);
            }

            PublishStatus();
            TryFinalizeScanIfIdle();
        }

        private static TaskCompletionSource<bool> CreateCompletedIdleSource()
        {
            var source = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            source.SetResult(true);
            return source;
        }

        public void Dispose()
        {
            _disposeCts.Cancel();
            _scanCts.Cancel();
            _queue.Writer.TryComplete();
            _disposeCts.Dispose();
            _scanCts.Dispose();
        }
    }
}
