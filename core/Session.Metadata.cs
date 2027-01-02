using System.Collections.Concurrent;
using Codec.Models;
using Codec.Services.Fetching;
using Codec.Services.Storage;

namespace Codec.Host;

internal sealed partial class Session
{
    private static readonly TimeSpan ArtworkLifetime = TimeSpan.FromDays(7);
    private static readonly TimeSpan StoreFactsLifetime = TimeSpan.FromHours(20);

    private Task ForEachAsync<T>(IEnumerable<T> items, Func<T, CancellationToken, ValueTask> work, CancellationToken cancellationToken = default) =>
        Parallel.ForEachAsync(items, new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = _services.ScanConcurrency.BackgroundWorkers }, work);

    private async Task CompleteMetadataAsync(CancellationToken cancellationToken)
    {
        List<Game> incomplete = Read(() => _games
            .Where(game => !game.IsHidden)
            .Where(game => !game.IsIgdbTaxonomyChecked || (game.SteamID.HasValue && game.ControllerSupport == ControllerSupportLevel.Unknown))
            .Select(game => game.CreateHydrationSnapshot())
            .ToList());
        var updates = new ConcurrentQueue<(Guid Id, Action<Game> Apply)>();
        await ForEachAsync(incomplete, async (copy, ct) =>
        {
            try
            {
                await CompleteMetadataAsync(copy, apply => updates.Enqueue((copy.Id, apply)), ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
            }
        }, cancellationToken);
        Change(() => updates.Select(update =>
        {
            Game? game = _games.Find(item => item.Id == update.Id);
            if (game != null)
                update.Apply(game);
            return game;
        }).OfType<Game>().Distinct());
    }

    private async Task CompleteMetadataAsync(Game copy, Action<Action<Game>> apply, CancellationToken cancellationToken)
    {
        if (copy is { SteamID: int appId, UsesAlternateMetadataLookupName: true, SteamMetadataAppId: null })
        {
            var match = await _services.GameName.FindGameIdsByNameAsync(copy.EffectiveMetadataLookupName, cancellationToken);
            if (match.steamId is int other && other != appId)
            {
                copy.SteamMetadataAppId = other;
                if (!string.IsNullOrWhiteSpace(match.steamName))
                    copy.MetadataLookupName = match.steamName;
                apply(game =>
                {
                    game.SteamMetadataAppId = copy.SteamMetadataAppId;
                    game.MetadataLookupName = copy.MetadataLookupName;
                });
            }
        }

        if (!copy.IsIgdbTaxonomyChecked)
        {
            if (!copy.IgdbId.HasValue)
            {
                bool failed = false;
                if (copy.EffectiveSteamMetadataAppId is int steamId)
                {
                    var lookup = await _services.Igdb.LookupIgdbIdBySteamIdAsync(steamId);
                    failed = lookup.LookupFailed;
                    copy.IgdbId = lookup.IgdbId;
                }
                if (!copy.IgdbId.HasValue && !failed)
                    copy.IgdbId = (await _services.Igdb.FindIgdbMatchByNameAsync(copy.EffectiveMetadataLookupName)).Id;
                if (copy.IgdbId.HasValue)
                    apply(game => game.IgdbId = copy.IgdbId);
            }
            if (copy.IgdbId.HasValue && await _services.Igdb.PopulateTaxonomyFromIgdbAsync(copy))
            {
                apply(game =>
                {
                    game.Genres = [.. copy.Genres ?? []];
                    game.Themes = [.. copy.Themes ?? []];
                    game.GameModes = [.. copy.GameModes ?? []];
                });
            }
        }

        if (copy.EffectiveSteamMetadataAppId.HasValue && copy.ControllerSupport == ControllerSupportLevel.Unknown &&
            await _services.SteamDetails.PopulateControllerMetadataAsync(copy))
        {
            apply(game =>
            {
                game.ControllerSupport = copy.ControllerSupport;
                game.IsControllerRecommended = copy.IsControllerRecommended;
            });
        }
    }

    /// <summary>Brings prices and reviews up to date, at most once a day.</summary>
    private async Task RefreshStoreFactsAsync()
    {
        string marker = Path.Combine(AppDataPaths.Root, "Cache", "store-refreshed");
        if (DateTime.UtcNow - File.GetLastWriteTimeUtc(marker) < StoreFactsLifetime)
            return;
        List<(Guid Id, int SteamId)> games = Read(() => _games
            .Where(game => !game.IsHidden && game.EffectiveSteamMetadataAppId.HasValue)
            .Select(game => (game.Id, game.EffectiveSteamMetadataAppId!.Value))
            .ToList());
        if (games.Count == 0)
            return;
        IReadOnlyDictionary<int, SteamStoreItem> items = await _services.SteamStore.GetAsync(games.Select(game => game.SteamId));
        Change(() => games.Select(entry =>
        {
            Game? game = _games.Find(item => item.Id == entry.Id);
            if (game != null)
                items.GetValueOrDefault(entry.SteamId)?.ApplyTo(game);
            return game;
        }).OfType<Game>());
        Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
        await File.WriteAllBytesAsync(marker, []);
    }

    private async Task BackfillIconsAsync(Func<Game, bool> isMeant)
    {
        await _imports.WaitForIdleAsync();
        await _services.GameIcons.BackfillAsync(
            Read(() => _games.Where(game => !game.IsHidden && isMeant(game)).Select(game => game.CreateHydrationSnapshot()).ToList()),
            _services.ScanConcurrency.BackgroundWorkers,
            _artworkPause.WaitAsync,
            CancellationToken.None,
            (id, path) =>
            {
                if (path != null)
                {
                    Change(() =>
                    {
                        if (_games.Find(item => item.Id == id) is not { } game)
                            return [];
                        game.LibraryIconCache = path;
                        return [game];
                    });
                }
                return Task.CompletedTask;
            });
    }

    /// <summary>Downloads every cover anew, on the player's request.</summary>
    private async Task RefreshCoversAsync()
    {
        List<Game> games = Read(() => _games.Where(game => !game.IsHidden).Select(game => game.CreateHydrationSnapshot()).ToList());
        int done = 0;
        void Progress() => _wire.Send("covers", writer =>
        {
            writer.WriteNumber("done", done);
            writer.WriteNumber("total", games.Count);
        });
        Progress();
        foreach (Game copy in games)
        {
            string? cover;
            int? gridDbId = null;
            if (await _services.OfficialArt.FindCoverAsync(copy) is { } official)
            {
                cover = official;
            }
            else if (copy.SteamID is int appId)
            {
                cover = await _services.DisplayedAssets.DownloadSteamCoverAsync(appId, force: true);
                await Task.Delay(75);
            }
            else
            {
                var found = await _services.GridDb.ResolveGridAssetsAsync(
                    copy.EffectiveMetadataLookupName, copy.GridDbId, copy.LibraryCapsuleCache, forceCoverDownload: true);
                cover = found.CoverCachePath;
                gridDbId = found.GridDbId;
                await Task.Delay(75);
            }
            if (!string.IsNullOrWhiteSpace(cover))
            {
                Change(() =>
                {
                    if (_games.Find(item => item.Id == copy.Id) is not { } game)
                        return [];
                    game.LibraryCapsuleCache = cover;
                    game.GridDbId = gridDbId ?? game.GridDbId;
                    return [game];
                });
            }
            done++;
            Progress();
        }
    }

    private async Task RefreshStaleArtworkAsync()
    {
        await _imports.WaitForIdleAsync();
        DateTime oldest = DateTime.UtcNow - ArtworkLifetime;
        List<Guid> stale = Read(() => _games.Where(game => !game.IsHidden && NeedsArtwork(game, oldest)).Select(game => game.Id).ToList());
        await RefreshArtworkAsync(stale, force: true);
        await TakeOfficialArtAsync();
    }

    /// <summary>A game whose launcher or Sundown's server has a cover now still shows the one a database had for it.</summary>
    private Task TakeOfficialArtAsync() =>
        ForEachAsync(Read(() => _games.Where(game => !game.IsHidden && game.SteamID == null).Select(game => game.Id).ToList()), async (id, _) =>
        {
            if (Read(() => _games.Find(item => item.Id == id)?.CreateHydrationSnapshot()) is { } copy &&
                await _services.OfficialArt.FindCoverAsync(copy) is { } cover &&
                !string.Equals(cover, copy.LibraryCapsuleCache, StringComparison.OrdinalIgnoreCase))
            {
                await RefreshArtworkAsync([id], force: false);
            }
        });

    /// <param name="force">Asks for pictures that are already here as well.</param>
    private Task RefreshArtworkAsync(IEnumerable<Guid> games, bool force) =>
        ForEachAsync(games, async (id, _) =>
        {
            await _artworkPause.WaitAsync();
            if (Read(() => _games.Find(item => item.Id == id)?.CreateHydrationSnapshot()) is not { } copy)
                return;
            try
            {
                var found = await _services.DisplayedAssets.EnsureDisplayedAssetsAsync(copy, force);
                Change(() =>
                {
                    if (_games.Find(item => item.Id == id) is not { } game)
                        return [];
                    game.GridDbId = found.GridDbId ?? game.GridDbId;
                    game.LibraryCapsuleCache = found.CapsuleCachePath;
                    game.HasHeroAssetSource = found.HasHeroSource;
                    game.LibraryHeroUrl = found.HeroUrl;
                    game.LibraryHeroCache = found.HeroCachePath;
                    game.HasLogoAssetSource = found.HasLogoSource;
                    game.LibraryLogoUrl = found.LogoUrl;
                    game.LibraryLogoCache = found.LogoCachePath;
                    if (found.AreRequiredAssetsReady)
                        game.IsFullyImported = true;
                    return [game];
                });
            }
            catch (Exception)
            {
            }
        });

    /// <summary>True when the library names a picture whose file is gone, as those that 0.8.0 kept in its own folder are.</summary>
    private static bool HasLostArtwork(Game game) =>
        new[] { game.LibraryCapsuleCache, game.LibraryHeroCache, game.LibraryLogoCache }
            .Any(path => !string.IsNullOrWhiteSpace(path) && !File.Exists(FileOf(path)));

    private static bool NeedsArtwork(Game game, DateTime oldest) =>
        HasLostArtwork(game) ||
        IsMissingOrOld(game.LibraryCapsuleCache, oldest) ||
        ((game.HasHeroAssetSource || !string.IsNullOrWhiteSpace(game.LibraryHeroUrl)) && IsMissingOrOld(game.LibraryHeroCache, oldest)) ||
        ((game.HasLogoAssetSource || !string.IsNullOrWhiteSpace(game.LibraryLogoUrl)) && IsMissingOrOld(game.LibraryLogoCache, oldest));

    private static bool IsMissingOrOld(string? path, DateTime oldest)
    {
        if (string.IsNullOrWhiteSpace(path))
            return true;
        string file = FileOf(path);
        return !File.Exists(file) || File.GetLastWriteTimeUtc(file) < oldest;
    }

    private static string FileOf(string path) =>
        Uri.TryCreate(path, UriKind.Absolute, out Uri? address) && address.IsFile ? address.LocalPath : path;
}
