using Codec.Helpers;
using Codec.Models;
using Codec.Services.Fetching;
using Codec.Services.Importing;

namespace Codec.Host;

internal sealed partial class Session
{
    private readonly SemaphoreSlim _completing;
    private readonly HashSet<Task> _completions = [];
    private readonly TaskCompletionSource _scanBegan = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _isWarm;
    private bool _scanIsBackground;
    private readonly object _scanStart = new();
    private bool _isCatchingUpWithStore;
    private volatile bool _importActive;

    private readonly SemaphoreSlim _arrivalTurn = new(1, 1);
    /// <summary>Games that a launcher only knows as owned and that are new in the library.</summary>
    private readonly List<Guid> _arriving = [];
    private readonly ScanEnd _scanEnd = new();

    private bool IsImporting => _importActive || Read(() => _completions.Count > 0);

    /// <summary>
    /// Lets the coordinator add a game as soon as it is clear which one it is and its cover is there.
    /// The details follow in <see cref="CompleteAsync"/> and hold no other game up.
    /// </summary>
    private sealed class FirstStage(Session session, GameImportPipeline pipeline) : IGameImportPipeline
    {
        public async Task<GameImportResult> ImportAsync(GameImportRequest request, IReadOnlyCollection<Game> librarySnapshot, CancellationToken cancellationToken = default)
        {
            GameImportResult result = await pipeline.IdentifyAsync(request, librarySnapshot, cancellationToken);
            return result.Game is { } game && await session.IsAnotherLaunchersGameAsync(game)
                ? GameImportResult.Duplicate("This game is already in your library.")
                : result;
        }
    }

    /// <summary>
    /// A Steam game has no IGDB id yet when it is identified. It is asked for here when the shelf could already hold the
    /// same game from another launcher, which would otherwise take it off again after every scan.
    /// </summary>
    private async Task<bool> IsAnotherLaunchersGameAsync(Game found)
    {
        if (found is not { SteamID: int appId, SteamMetadataAppId: null, IgdbId: null, ImportedFrom: PlatformSourceNames.Steam } ||
            !Read(() => _games.All(game => game.SteamID != appId || game.IsEpicLaunchTarget) && _games.Any(game => game.IsFullyImported && game.IgdbId != null && !game.IsSteamLaunchTarget && !game.IsEpicLaunchTarget)))
        {
            return false;
        }
        found.IgdbId = await _services.Igdb.FindIgdbIdBySteamIdAsync(appId);
        return Read(() => LibraryImportCoordinator.IsAnyTheSameGame(found, _games.Where(game => game.IsFullyImported)));
    }

    /// <summary>Gets everything ready for the first scan while the greeting is on screen, then waits for the scan.</summary>
    private Task PrepareAsync()
    {
        WarmUp();
        return Task.WhenAny(_scanBegan.Task, Task.Delay(TimeSpan.FromMinutes(5)));
    }

    /// <summary>Opens the connections before the first game needs them.</summary>
    private void WarmUp()
    {
        if (Interlocked.Exchange(ref _isWarm, true))
            return;
        _ = _services.Igdb.WarmUpAsync();
        _ = _services.OfficialArt.WarmUpAsync();
        _ = _services.SteamKit.EnsureConnectedAsync();
    }

    private async Task ScanAsync(bool background)
    {
        using IDisposable pause = _artworkPause.Hold();
        _hasScanned = true;
        _scanBegan.TrySetResult();
        if (Read(() => _games.Count == 0))
            WarmUp();
        if (!background)
            CodecServer.AskAgain();
        // First, so that the scan does not add a game again that the library has as a plain folder.
        await SyncLaunchersAsync(adds: false);
        List<Guid> unfinished = Unfinished();
        if (!background)
            _scanEnd.Hold();
        try
        {
            Task started;
            lock (_scanStart)
            {
                // Work that already runs stays in front; only the player's own click may bring it there.
                if (!_importActive || !background)
                    _scanIsBackground = background;
                started = _imports.StartScanAsync();
            }
            await started;
            await _imports.WaitForIdleAsync();
            await SyncLaunchersAsync(adds: true);
        }
        finally
        {
            if (!background && _scanEnd.Release() is { } end)
                ReportImport(end);
        }
        await RefreshInstallStatesAsync();
        await Task.WhenAll(Read(() => _completions.ToArray()));
        // First, because it finds out more about a game nobody could name than its title does.
        await CompleteAsync(unfinished);
        await CompleteMetadataAsync(CancellationToken.None);
    }

    /// <summary>
    /// Steam's store describes only so many games in five minutes, and a whole account has more. The rest follows as
    /// soon as the store takes questions again. Shut out three times in a row, it is left alone until the next start.
    /// </summary>
    private async Task CatchUpWithStoreAsync()
    {
        try
        {
            var asked = new HashSet<Guid>();
            int refusals = 0;
            while (refusals < 3)
            {
                List<Guid> open = Unfinished().FindAll(id => !asked.Contains(id));
                if (open.Count == 0)
                    return;
                while (Connections.Store.Room == 0)
                    await Task.Delay(TimeSpan.FromSeconds(5));
                long begun = Environment.TickCount64;
                open = open[..Math.Min(open.Count, Connections.Store.Room)];
                await Task.WhenAll(open.Select(CompleteAsync));
                refusals = Connections.Store.IsShutOut ? refusals + 1 : 0;
                if (!Connections.Store.LeftOpenSince(begun))
                    asked.UnionWith(open);
            }
        }
        finally
        {
            Volatile.Write(ref _isCatchingUpWithStore, false);
        }
    }

    /// <summary>Asks again for what Sundown's server or a database was too busy to answer.</summary>
    private async Task CatchUpAsync(bool scan)
    {
        CodecServer.AskAgain();
        await (scan ? ScanAsync(background: true) : CompleteAsync(Unfinished()));
    }

    /// <summary>
    /// Gets new games of the launchers their covers before anything else of them, since a game stands on the shelf only
    /// with one. The details follow.
    /// </summary>
    private async Task BringInAsync()
    {
        await _arrivalTurn.WaitAsync();
        try
        {
            List<Guid> arriving = Read(() =>
            {
                List<Guid> all = [.. _arriving];
                _arriving.Clear();
                return all;
            });
            ReportArrivals(arriving.Count, added: 0);
            int left = arriving.Count;
            await Parallel.ForEachAsync(arriving, new ParallelOptions { MaxDegreeOfParallelism = _services.ScanConcurrency.ValidationWorkers }, async (id, _) =>
            {
                bool hasCover = await GetCoverAsync(id);
                ReportArrivals(Interlocked.Decrement(ref left), hasCover ? 1 : 0);
            });
            foreach (Guid id in arriving)
                Complete(id, isAwaited: false);
        }
        finally
        {
            _arrivalTurn.Release();
        }
    }

    private async Task<bool> GetCoverAsync(Guid id)
    {
        if (Read(() => _games.Find(item => item.Id == id)?.CreateHydrationSnapshot()) is not { } found)
            return false;
        try
        {
            if (!await _services.GameImportPipeline.EnsureCoverAsync(found))
                return false;
        }
        catch (Exception)
        {
            // The details ask for it again.
            return false;
        }
        Change(() =>
        {
            if (_games.Find(item => item.Id == id) is not { } game)
                return [];
            (game.LibraryCapsuleCache, game.GridDbId) = (found.LibraryCapsuleCache, found.GridDbId);
            return [game];
        });
        return true;
    }

    private void ReportArrivals(int left, int added)
    {
        if (_scanEnd.Arrive(left, added) is { } status)
            SendImport(status);
    }

    private void ReportImport(GameImportStatusSnapshot snapshot)
    {
        snapshot = _scanEnd.Tell(snapshot);
        _importActive = snapshot.IsActive;
        if (!snapshot.IsActive)
        {
            if (!string.IsNullOrEmpty(_imports.DetectedSteamClientPath))
                _settings.SteamClientPath = _imports.DetectedSteamClientPath;
            if (!string.IsNullOrEmpty(_imports.DetectedEpicLauncherPath))
                _settings.EpicLauncherPath = _imports.DetectedEpicLauncherPath;
            ReportSettings();
        }
        SendImport(snapshot);
        if (!snapshot.IsActive)
            _scanIsBackground = false;
    }

    private void SendImport(GameImportStatusSnapshot snapshot)
    {
        _wire.Send("import", writer =>
        {
            writer.WriteBoolean("active", snapshot.IsActive);
            writer.WriteBoolean("scanning", snapshot.IsScanning);
            writer.WriteBoolean("background", _scanIsBackground);
            writer.WriteString("message", snapshot.Message);
            writer.WriteNumber("queued", snapshot.QueuedCount);
            writer.WriteNumber("processing", snapshot.ProcessingCount);
            writer.WriteNumber("added", snapshot.AddedCount);
            writer.WriteNumber("skipped", snapshot.SkippedCount);
            writer.WriteNumber("failed", snapshot.FailedCount);
            writer.WriteString("outcome", snapshot.Outcome.ToString());
            bool comesBack = Connections.Shared.LeftOpenSince(_began);
            writer.WriteStartArray("issues");
            foreach (ImportIssue issue in snapshot.Issues)
            {
                writer.WriteStartObject();
                writer.WriteString("name", issue.Name);
                writer.WriteString("reason", comesBack ? issue.ReasonTextWithRetry : issue.ReasonText);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        });
    }

    private void ReportAdd(string status) => _wire.Send("add", writer => writer.WriteString("status", status));

    private async Task AddAsync(string path)
    {
        ImportEnqueueResult result = await _imports.EnqueueManualExecutableAsync(path);
        if (!result.IsAccepted)
            ReportAdd(result.Status.ToString());
        await _imports.WaitForIdleAsync();
    }

    /// <summary>A game of the Steam account that is not installed. It stands for no copy on this PC, so it keeps no other game out.</summary>
    private static bool IsOnlyOnSteam(Game game) => game.IsSteamLaunchTarget && !game.IsInstalled;

    private Game? FindSameGame(Game scanned)
    {
        foreach (Game existing in _games)
        {
            if (EpicGameDuplicateHelper.IsSameId(existing, scanned.EpicAppId))
                return existing;
            bool isOfOneLauncher = !existing.IsEpicLaunchTarget && !scanned.IsEpicLaunchTarget;
            if ((isOfOneLauncher && scanned.SteamID is int appId && existing.SteamID == appId) || existing.IsMovedInstallOf(scanned))
                return existing;
        }
        return null;
    }

    private Task CommitAsync(Game game)
    {
        Change(() =>
        {
            if (RiotGameDuplicateHelper.IsDuplicateGame(game.ImportedFrom, game.FolderLocation, game.LaunchScript, _games))
                return DropRiotDuplicates();

            if (FindSameGame(game) is { } existing)
            {
                (bool isOwned, bool isFamily) = (existing.IsSteamOwned, existing.IsSteamFamily);
                bool moved = existing.IsMovedInstallOf(game);
                existing.MergeFetchedMetadataFrom(game);
                if (moved)
                    existing.MoveInstallTo(game);
                (existing.IsSteamOwned, existing.IsSteamFamily) = (isOwned, isFamily);
                Complete(existing.Id, isAwaited: !_scanIsBackground);
                return [existing, .. DropRiotDuplicates()];
            }
            _games.Add(game);
            Complete(game.Id, isAwaited: !_scanIsBackground);
            return [game, .. DropRiotDuplicates()];
        });
        return Task.CompletedTask;
    }

    private void Complete(Guid id, bool isAwaited)
    {
        ReportDetails(id, loading: true);
        lock (_gate)
        {
            Task completion = Start("details", () => CompleteAsync(id), isAwaited);
            _completions.Add(completion);
            _ = completion.ContinueWith(done => Read(() => _completions.Remove(done)), TaskScheduler.Default);
        }
    }

    /// <summary>
    /// Loads what is still missing on a game that already stands on the shelf. It waits a moment for
    /// the others to get there, since games completed together share their requests.
    /// </summary>
    private async Task CompleteAsync(Guid id)
    {
        await Task.WhenAny(_imports.WaitForIdleAsync(), Task.Delay(TimeSpan.FromSeconds(5)));
        await _completing.WaitAsync();
        try
        {
            if (Read(() => _games.Find(item => item.Id == id)?.CreateHydrationSnapshot()) is not { } found)
                return;
            long begun = Environment.TickCount64;
            await _services.GameImportPipeline.CompleteAsync(found);
            if (found.LacksDetails && Connections.Store.LeftOpenSince(begun) && !Interlocked.Exchange(ref _isCatchingUpWithStore, true))
                _ = Start("catching up with the store", () => _services.ScanResources.RunAsBackgroundAsync(CatchUpWithStoreAsync), isAwaited: false);
            Change(() =>
            {
                if (_games.Find(item => item.Id == id) is not { } game)
                    return [];
                // Only now it can turn out that another launcher already brought the same game.
                if (!game.IsSteamOwned && !game.IsSteamFamily && !game.IsEpicLaunchTarget && found.IsFullyImported &&
                    LibraryImportCoordinator.IsAnyTheSameGame(found, _games.Where(other => other != game && other.IsFullyImported && !other.IsEpicLaunchTarget && !IsOnlyOnSteam(other))))
                {
                    Remove(game);
                    return [];
                }
                (found.IsInstalled, found.IsSteamOwned, found.IsSteamFamily) = (game.IsInstalled, game.IsSteamOwned, game.IsSteamFamily);
                (found.Executable, found.FolderLocation) = (game.Executable, game.FolderLocation);
                game.MergeFetchedMetadataFrom(found);
                return [game];
            });
        }
        finally
        {
            _completing.Release();
            ReportDetails(id, loading: false);
        }
    }

    private void ReportDetails(Guid id, bool loading) => _wire.Send("details", writer =>
    {
        writer.WriteString("id", id);
        writer.WriteBoolean("loading", loading);
    });

    /// <summary>Games whose details could not be loaded so far, because the app was closed or a server did not answer.</summary>
    private List<Guid> Unfinished() => Read(() => _games
        .Where(game => (!game.IsFullyImported || game.LacksDetails) && !game.IsHidden)
        .Select(game => game.Id)
        .ToList());

    private async Task CompleteAsync(List<Guid> games)
    {
        foreach (Guid id in games)
            Complete(id, isAwaited: false);
        await Task.WhenAll(Read(() => _completions.ToArray()));
    }

    private void Remove(Game game)
    {
        _games.Remove(game);
        _sent.Remove(game.Id);
        _wire.Send("gone", writer => writer.WriteString("id", game.Id));
    }

    private IEnumerable<Game> DropRiotDuplicates()
    {
        List<Game> kept = RiotGameDuplicateHelper.DeduplicateByIdentity(_games);
        if (kept.Count == _games.Count)
            return [];
        foreach (Game gone in _games.Except(kept).ToList())
            Remove(gone);
        return kept.Where(game => game.IsRiotLaunchTarget);
    }
}
