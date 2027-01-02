using System.Text.Json;
using Codec.Models;
using Codec.Services.Importing;
using Codec.Services.Steam;
using QRCoder;

namespace Codec.Host;

internal sealed partial class Session
{
    private const int MaxBackgroundSyncFailures = 3;

    private readonly SemaphoreSlim _steamTurn = new(1, 1);
    private volatile CancellationTokenSource? _steamCancellation;
    private volatile bool _steamProgressEnded;

    /// <summary>
    /// Whether the sync may take a game for the one with its number on Steam. An Epic game only stands in for it while it is
    /// installed and Steam has no entry of its own.
    /// </summary>
    private bool CountsForSteam(Game game) =>
        !game.IsEpicLaunchTarget || (game.IsInstalled && !_games.Any(other => other.IsSteamLaunchTarget && other.SteamID == game.SteamID));

    private bool IsSteamConnected => !string.IsNullOrWhiteSpace(_settings.SteamAccountName) && _services.SteamLibrary.HasStoredToken;

    private void ReportSteam(string state, bool background, string? message = null, int done = 0, int total = 0) =>
        _wire.Send("steam", writer =>
        {
            writer.WriteString("state", state);
            writer.WriteBoolean("background", background);
            if (message != null)
                writer.WriteString("message", message);
            writer.WriteNumber("done", done);
            writer.WriteNumber("total", total);
        });

    /// <summary>The sign-in code as rows of dark modules, so the app draws it in its own colours.</summary>
    private void ReportSteamCode(string address)
    {
        using var generator = new QRCodeGenerator();
        using QRCodeData data = generator.CreateQrCode(address, QRCodeGenerator.ECCLevel.L);
        _wire.Send("steam-code", writer =>
        {
            writer.WriteStartArray("rows");
            foreach (System.Collections.BitArray row in data.ModuleMatrix.Skip(4).SkipLast(4))
                writer.WriteStringValue(string.Concat(row.Cast<bool>().Skip(4).SkipLast(4).Select(dark => dark ? '1' : '0')));
            writer.WriteEndArray();
        });
    }

    private async Task SyncSteamAsync(bool useCode, bool background)
    {
        // What the player asks for makes the work that runs give way; the sync does all of it again.
        if (!background)
            _steamCancellation?.Cancel();
        if (!await _steamTurn.WaitAsync(background ? 0 : Timeout.Infinite))
            return;
        bool signOut = false;
        var cancellation = new CancellationTokenSource();
        _steamCancellation = cancellation;
        _steamProgressEnded = false;
        IDisposable pause = _artworkPause.Hold();
        ReportSteam(useCode ? "code" : "syncing", background);
        try
        {
            List<Game> library = [];
            bool scanActive = false;
            SteamSyncResult result = await _services.SteamLibrary.SyncAsync(
                () =>
                {
                    library = Copies(CountsForSteam);
                    scanActive = IsImporting;
                    return Task.FromResult<IReadOnlyList<Game>>(library);
                },
                _settings.SteamAccountName,
                useCode,
                (game, ct) => EnrichSteamGameAsync(game, library, ct),
                AddSteamGamesAsync,
                updates =>
                {
                    Change(() => updates.Select(update =>
                    {
                        Game? game = _games.Find(item => item.Id == update.GameId);
                        if (game != null)
                            update.ApplyTo(game);
                        return game;
                    }).OfType<Game>());
                    return Task.CompletedTask;
                },
                ApplyAchievementsAsync,
                _settings.SteamAchievementsRetryAfterUtc,
                (account, id) =>
                {
                    _settings.SteamAccountName = account;
                    _settings.SteamId64 = id;
                    ReportSettings();
                    ReportSteam("syncing", background);
                    return Task.CompletedTask;
                },
                progress =>
                {
                    if (!_steamProgressEnded)
                        ReportSteam(progress.Phase == SteamSyncPhase.Achievements ? "achievements" : "syncing", background, null, progress.ProcessedCount, progress.TotalCount);
                },
                cancellation.Token,
                game => scanActive && game.IsInstalled && !game.IsFullyImported);

            cancellation.Token.ThrowIfCancellationRequested();
            _steamProgressEnded = true;
            _settings.SteamAccountName = result.AccountName;
            _settings.SteamId64 = result.SteamId64;
            _settings.SteamAchievementsRetryAfterUtc = result.AchievementRetryAfterUtc;
            _settings.LastSteamSyncUtc = DateTime.UtcNow;
            _settings.SteamBackgroundSyncFailures = 0;
            ReportSettings();
            ReportSteam("done", background);
        }
        catch (Exception error)
        {
            _steamProgressEnded = true;
            bool cancelled = error is OperationCanceledException;
            if (!cancelled)
            {
                _wire.Send("fault", writer =>
                {
                    writer.WriteString("step", "Steam");
                    writer.WriteString("error", error.ToString());
                });
            }
            string? advice = cancelled ? null
                : error is HttpRequestException or IOException or TimeoutException or System.Net.WebSockets.WebSocketException
                    ? "Check your connection, then sync again in Options."
                    : "Try again in Options. If it fails again, disconnect Steam and connect it again.";
            ReportSteam(cancelled ? "cancelled" : "stopped", background, advice);
            if (background && !(cancelled && cancellation.IsCancellationRequested))
            {
                signOut = ++_settings.SteamBackgroundSyncFailures >= MaxBackgroundSyncFailures;
                ReportSettings();
            }
        }
        finally
        {
            _steamCancellation = null;
            pause.Dispose();
            _steamTurn.Release();
        }

        if (signOut)
        {
            await DisconnectSteamAsync();
            ReportSteam("sign-in-needed", background);
        }
    }

    private async Task DisconnectSteamAsync()
    {
        _steamCancellation?.Cancel();
        await _services.SteamLibrary.DeleteTokenAsync();
        _settings.SteamAccountName = null;
        _settings.LastSteamSyncUtc = null;
        _settings.SteamId64 = null;
        _settings.SteamAchievementsRetryAfterUtc = null;
        _settings.SteamBackgroundSyncFailures = 0;
        ReportSettings();
        ReportSteam("off", background: false);
    }

    private async Task RefreshAchievementsAsync()
    {
        if (!IsSteamConnected || _settings.SteamId64 is not ulong account || !await _steamTurn.WaitAsync(0))
            return;
        var cancellation = new CancellationTokenSource();
        _steamCancellation = cancellation;
        try
        {
            SteamAchievementRefreshResult result = await _services.SteamLibrary.RefreshAchievementsAsync(
                Copies(CountsForSteam), account, _settings.SteamAchievementsRetryAfterUtc, ApplyAchievementsAsync,
                cancellationToken: cancellation.Token);
            if (_settings.SteamId64 != account)
                return;
            _settings.SteamAchievementsRetryAfterUtc = result.RetryAfterUtc;
            ReportSettings();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        finally
        {
            _steamCancellation = null;
            _steamTurn.Release();
        }
    }

    private Task ApplyAchievementsAsync(IReadOnlyList<SteamAchievementUpdate> updates)
    {
        Change(() => updates.Select(update =>
        {
            Game? game = _games.Find(item => item.SteamID == update.AppId && CountsForSteam(item));
            if (game != null)
                update.ApplyTo(game);
            return game;
        }).OfType<Game>());
        return Task.CompletedTask;
    }

    private Task AddSteamGamesAsync(IReadOnlyList<SteamEnrichedGame> found)
    {
        Change(() => found.Select(item =>
        {
            Game fresh = item.Game;
            // The copy may be older than what is installed by now.
            void Merge(Game current)
            {
                fresh.IsInstalled = current.IsInstalled;
                fresh.FolderLocation = current.FolderLocation;
                current.MergeFetchedMetadataFrom(fresh);
            }
            if (_games.Find(game => game.Id == fresh.Id) is { } existing)
            {
                Merge(existing);
                return existing;
            }
            if (fresh.SteamID is int appId && _games.Find(game => game.SteamID == appId && CountsForSteam(game)) is { } scanned)
            {
                if (fresh.IsFullyImported)
                {
                    Merge(scanned);
                }
                else
                {
                    scanned.IsSteamOwned = true;
                    scanned.SteamAppType = fresh.SteamAppType ?? scanned.SteamAppType;
                }
                return scanned;
            }
            if (!item.IsNew)
                return null;
            _games.Add(fresh);
            return fresh;
        }).OfType<Game>());
        return Task.CompletedTask;
    }

    private async Task<Game?> EnrichSteamGameAsync(Game game, IReadOnlyCollection<Game> library, CancellationToken cancellationToken)
    {
        var request = new GameImportRequest(
            game.Executable, game.FolderLocation, game.Name, game.ImportedFrom, game.SteamID, MetadataLookupName: game.MetadataLookupName);
        GameImportResult result = await _services.GameImportPipeline.ImportAsync(
            request, library.Where(item => item.Id != game.Id).ToList(), cancellationToken);
        if (result is not { Status: GameImportResultStatus.Added, Game: { } enriched })
            return null;
        enriched.Id = game.Id;
        enriched.DateAdded = game.DateAdded;
        enriched.IsFavorite = game.IsFavorite;
        enriched.IsSteamOwned = true;
        enriched.IsInstalled = game.IsInstalled;
        enriched.SteamAppType = game.SteamAppType;
        enriched.SteamAchievementsUnlocked = game.SteamAchievementsUnlocked;
        enriched.SteamAchievementsTotal = game.SteamAchievementsTotal;
        enriched.SteamAchievementsLastCheckedUtc = game.SteamAchievementsLastCheckedUtc;
        enriched.LastPlayedUtc = game.LastPlayedUtc;
        return enriched is { IsFullyImported: true, DisplayedAssetsReady: true } ? enriched : null;
    }
}
