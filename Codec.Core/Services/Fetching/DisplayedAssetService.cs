using Codec.Models;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Codec.Services.Fetching
{
    public sealed class DisplayedAssetService
    {
        public sealed record DisplayedAssetHydrationResult(
            int? GridDbId,
            string? CapsuleCachePath,
            bool HasHeroSource,
            string? HeroUrl,
            string? HeroCachePath,
            bool HasLogoSource,
            string? LogoUrl,
            string? LogoCachePath)
        {
            public bool IsCoverCached => HasLocalAsset(CapsuleCachePath);
            public bool IsHeroCached => HasLocalAsset(HeroCachePath);
            public bool IsLogoCached => HasLocalAsset(LogoCachePath);
            public bool AreRequiredAssetsReady => IsCoverCached && (!HasHeroSource || IsHeroCached) && (!HasLogoSource || IsLogoCached);

            private static bool HasLocalAsset(string? path)
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    return false;
                }

                try
                {
                    if (Uri.TryCreate(path, UriKind.Absolute, out var parsed) && parsed.IsFile)
                    {
                        return System.IO.File.Exists(parsed.LocalPath);
                    }

                    return System.IO.File.Exists(path);
                }
                catch
                {
                    return false;
                }
            }
        }

        private readonly GameAssetService _gameAssets;
        private readonly GridDbService _gridDb;
        private readonly RawgDetailsService _rawgDetails;
        private readonly SteamStoreService? _store;
        private readonly Func<string?>? _steamRoot;
        private readonly OfficialArtService? _officialArt;

        public DisplayedAssetService(
            GameAssetService gameAssets,
            GridDbService gridDb,
            RawgDetailsService rawgDetails,
            SteamStoreService? store = null,
            Func<string?>? steamRoot = null,
            OfficialArtService? officialArt = null)
        {
            _gameAssets = gameAssets;
            _gridDb = gridDb;
            _rawgDetails = rawgDetails;
            _store = store;
            _steamRoot = steamRoot;
            _officialArt = officialArt;
        }

        /// <summary>
        /// Gets a game that was just found its cover, from the nearest place that has one.
        /// <see cref="EnsureDisplayedAssetsAsync"/> brings the current one later, with all other art.
        /// </summary>
        public async Task<bool> EnsureCoverAsync(Game game, CancellationToken cancellationToken = default)
        {
            if (_officialArt != null && await _officialArt.FindCoverAsync(game, cancellationToken).ConfigureAwait(false) is { } official)
            {
                game.LibraryCapsuleCache = official;
            }
            else if (game.SteamID is int appId)
            {
                game.LibraryCapsuleCache =
                    _gameAssets.FindLocalSteamCover(appId, _steamRoot?.Invoke()) ??
                    await DownloadSteamCoverAsync(appId, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var found = await _gridDb.ResolveGridAssetsAsync(
                    game.EffectiveMetadataLookupName, game.GridDbId, game.LibraryCapsuleCache, cancellationToken: cancellationToken).ConfigureAwait(false);
                game.GridDbId = found.GridDbId;
                game.LibraryCapsuleCache = found.CoverCachePath;
            }

            return HasLocalFile(game.LibraryCapsuleCache);
        }

        public async Task<string?> DownloadSteamCoverAsync(int appId, bool force = false, CancellationToken cancellationToken = default)
        {
            var item = _store == null ? null : await _store.GetAsync(appId).ConfigureAwait(false);
            return await _gameAssets.DownloadSteamLibraryCoverAsync(appId, force, item?.CoverPath, cancellationToken).ConfigureAwait(false);
        }

        public async Task<DisplayedAssetHydrationResult> EnsureDisplayedAssetsAsync(Game game, bool force = false, CancellationToken cancellationToken = default)
        {
            if (game == null)
            {
                return new DisplayedAssetHydrationResult(null, null, false, null, null, false, null, null);
            }

            string?[] official = _officialArt is null ? new string?[3] : await Task.WhenAll(
                _officialArt.FindCoverAsync(game, cancellationToken),
                _officialArt.FindHeroAsync(game, cancellationToken),
                _officialArt.FindLogoAsync(game, cancellationToken)).ConfigureAwait(false);
            if (official is [{ } officialCover, { } officialHero, { } officialLogo])
            {
                foreach (var (earlier, current) in new[] { (game.LibraryCapsuleCache, officialCover), (game.LibraryHeroCache, officialHero), (game.LibraryLogoCache, officialLogo) })
                {
                    if (!string.Equals(earlier, current, StringComparison.OrdinalIgnoreCase))
                    {
                        _gameAssets.DeleteCachedAsset(earlier);
                    }
                }

                return new DisplayedAssetHydrationResult(null, officialCover, true, null, officialHero, true, null, officialLogo);
            }

            string? capsuleCachePath = game.LibraryCapsuleCache;
            int? gridDbId = game.GridDbId;
            int? steamMetadataId = game.EffectiveSteamMetadataAppId;

            if (game.SteamID.HasValue)
            {
                var coverPath = await DownloadSteamCoverAsync(game.SteamID.Value, force, cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(coverPath))
                {
                    capsuleCachePath = coverPath;
                }
            }
            else if (official[0] == null)
            {
                var gridResult = await _gridDb.ResolveGridAssetsAsync(game.EffectiveMetadataLookupName, game.GridDbId, game.LibraryCapsuleCache, forceCoverDownload: force, cancellationToken: cancellationToken).ConfigureAwait(false);
                gridDbId = gridResult.GridDbId;
                capsuleCachePath = gridResult.CoverCachePath;
            }

            bool hasLogoSource = !string.IsNullOrWhiteSpace(game.LibraryLogoUrl);
            string? logoCachePath = game.LibraryLogoCache;
            bool logoLookupFailed = false;
            if (official[2] == null && !string.IsNullOrWhiteSpace(game.LibraryLogoUrl))
            {
                var logo = await _gameAssets.CacheImageWithOutcomeAsync("Logos", BuildAssetKey(game, "library_logo"), game.LibraryLogoUrl, force, cancellationToken).ConfigureAwait(false);
                logoLookupFailed = logo.Outcome == GameAssetService.AssetFetchOutcome.Failed;
                if (!string.IsNullOrWhiteSpace(logo.Path))
                {
                    logoCachePath = logo.Path;
                }
            }

            bool hasHeroSource = !string.IsNullOrWhiteSpace(game.LibraryHeroUrl);
            string? heroCachePath = game.LibraryHeroCache;
            bool needsSteamHeroFallback = false;
            bool preferSteamHeaderImage = false;

            if (official[1] != null)
            {
                heroCachePath = official[1];
            }
            else if (!string.IsNullOrWhiteSpace(game.LibraryHeroUrl))
            {
                var hero = await _gameAssets.CacheImageWithOutcomeAsync("Heroes", BuildAssetKey(game, "library_hero"), game.LibraryHeroUrl, force, cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(hero.Path))
                {
                    heroCachePath = hero.Path;
                }
                else if (steamMetadataId.HasValue &&
                         (hero.Outcome != GameAssetService.AssetFetchOutcome.Failed || !HasLocalFile(heroCachePath)))
                {
                    // A failed download keeps the hero already on disk; only a missing one needs the fallback.
                    needsSteamHeroFallback = true;
                }
            }
            else if (steamMetadataId.HasValue)
            {
                needsSteamHeroFallback = true;
            }

            // Logo 404 fallback for Steam games: clear broken logo and let hero fall back to Steam headers / RAWG.
            // A failed download is not a 404; the logo source stays so a later pass retries it.
            if (steamMetadataId.HasValue && official[1] == null && official[2] == null && hasLogoSource && logoCachePath == null && !logoLookupFailed)
            {
                needsSteamHeroFallback = true;
                preferSteamHeaderImage = true;
                hasLogoSource = false;
                logoCachePath = null;
            }

            if (steamMetadataId.HasValue && needsSteamHeroFallback)
            {
                string? steamHeaderUrl = null;

                if (preferSteamHeaderImage)
                {
                    steamHeaderUrl = await _gameAssets.FetchSteamHeaderImageUrlAsync(steamMetadataId.Value, cancellationToken).ConfigureAwait(false);
                }

                if (string.IsNullOrWhiteSpace(steamHeaderUrl))
                {
                    steamHeaderUrl = await _gameAssets.ResolveSteamHeaderFallbackUrlAsync(steamMetadataId.Value, cancellationToken).ConfigureAwait(false);
                }

                if (!string.IsNullOrWhiteSpace(steamHeaderUrl))
                {
                    var fallbackPath = await _gameAssets.CacheImageAsync("Heroes", BuildAssetKey(game, "header"), steamHeaderUrl, force, cancellationToken).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(fallbackPath))
                    {
                        hasHeroSource = true;
                        heroCachePath = fallbackPath;
                    }
                }

                if (string.IsNullOrWhiteSpace(heroCachePath))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await _rawgDetails.TryPopulateRawgFromSearchAsync(game).ConfigureAwait(false);
                    if (game.RawgID.HasValue)
                    {
                        await _rawgDetails.PopulateAsync(game).ConfigureAwait(false);
                    }

                    if (!string.IsNullOrWhiteSpace(game.LibraryHeroUrl))
                    {
                        var rawgHeroPath = await _gameAssets.CacheImageAsync("Heroes", BuildAssetKey(game, "rawg_hero"), game.LibraryHeroUrl, force, cancellationToken).ConfigureAwait(false);
                        if (!string.IsNullOrWhiteSpace(rawgHeroPath))
                        {
                            hasHeroSource = true;
                            heroCachePath = rawgHeroPath;
                        }
                    }
                }
            }

            return new DisplayedAssetHydrationResult(
                gridDbId,
                official[0] ?? capsuleCachePath,
                hasHeroSource || official[1] != null,
                game.LibraryHeroUrl,
                official[1] ?? heroCachePath,
                hasLogoSource || official[2] != null,
                game.LibraryLogoUrl,
                official[2] ?? logoCachePath);
        }

        public DisplayedAssetHydrationResult Evaluate(Game game)
        {
            return new DisplayedAssetHydrationResult(
                game.GridDbId,
                game.LibraryCapsuleCache,
                game.HasHeroAssetSource || !string.IsNullOrWhiteSpace(game.LibraryHeroUrl),
                game.LibraryHeroUrl,
                game.LibraryHeroCache,
                game.HasLogoAssetSource || !string.IsNullOrWhiteSpace(game.LibraryLogoUrl),
                game.LibraryLogoUrl,
                game.LibraryLogoCache);
        }

        private static bool HasLocalFile(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            try
            {
                return Uri.TryCreate(path, UriKind.Absolute, out var parsed) && parsed.IsFile
                    ? File.Exists(parsed.LocalPath)
                    : File.Exists(path);
            }
            catch
            {
                return false;
            }
        }

        private static string BuildAssetKey(Game game, string suffix)
        {
            if (game.EffectiveSteamMetadataAppId.HasValue)
            {
                return $"steam_{game.EffectiveSteamMetadataAppId.Value}_{suffix}";
            }

            if (game.RawgID.HasValue)
            {
                return $"rawg_{game.RawgID.Value}_{suffix}";
            }

            string normalizedName = string.IsNullOrWhiteSpace(game.EffectiveMetadataLookupName)
                ? "game"
                : game.EffectiveMetadataLookupName.Replace(' ', '_').ToLowerInvariant();

            return $"{normalizedName}_{suffix}";
        }
    }
}
