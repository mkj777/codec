using Codec.Helpers;
using Codec.Models;
using Codec.Services.Fetching;
using Codec.Services.Logging;
using Codec.Services.Resolving;
using Codec.Services.Scanning;
using Codec.Services;
using Codec.Services.Storage;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Codec.Services.Importing
{
    public sealed class GameImportPipeline : IGameImportPipeline
    {
        private readonly GameNameService _gameName;
        private readonly GameDetailsService _gameDetails;
        private readonly SteamDetailsService _steamDetails;
        private readonly RawgDetailsService _rawgDetails;
        private readonly IgdbService _igdb;
        private readonly HltbService _hltb;
        private readonly DisplayedAssetService _displayedAssets;
        private readonly ScanResourceLimiter? _resourceLimiter;
        private readonly GameIconService? _icons;
        private readonly Func<long, bool>? _wasServerSilentSince;
        private readonly MetadataLadder _ladder;

        /// <param name="wasServerSilentSince">Tells whether Sundown's server left a question unanswered since that moment.</param>
        public GameImportPipeline(
            GameNameService gameName,
            GameDetailsService gameDetails,
            SteamDetailsService steamDetails,
            RawgDetailsService rawgDetails,
            IgdbService igdb,
            HltbService hltb,
            DisplayedAssetService displayedAssets,
            ScanResourceLimiter? resourceLimiter = null,
            GameIconService? icons = null,
            Func<long, bool>? wasServerSilentSince = null)
        {
            _gameName = gameName;
            _gameDetails = gameDetails;
            _steamDetails = steamDetails;
            _rawgDetails = rawgDetails;
            _igdb = igdb;
            _hltb = hltb;
            _displayedAssets = displayedAssets;
            _resourceLimiter = resourceLimiter;
            _icons = icons;
            _wasServerSilentSince = wasServerSilentSince;
            _ladder = new MetadataLadder(
                _steamDetails.PopulateFromSteamAsync,
                _hltb.PopulateAsync,
                _igdb.FindIgdbIdBySteamIdAsync,
                _igdb.PopulateFromIgdbAsync,
                _rawgDetails.PopulateAsync);
        }

        public async Task<GameImportResult> ImportAsync(GameImportRequest request, IReadOnlyCollection<Game> librarySnapshot, CancellationToken cancellationToken = default)
        {
            GameImportResult found = await IdentifyAsync(request, librarySnapshot, withCover: false, cancellationToken).ConfigureAwait(false);
            return found.Game is { } game
                ? await CompleteAsync(game, cancellationToken).ConfigureAwait(false)
                : found;
        }

        /// <summary>
        /// Finds out which game it is and gets its cover, which is all it takes to stand on the
        /// shelf. <see cref="CompleteAsync"/> brings the rest.
        /// </summary>
        public Task<GameImportResult> IdentifyAsync(GameImportRequest request, IReadOnlyCollection<Game> librarySnapshot, CancellationToken cancellationToken = default) =>
            IdentifyAsync(request, librarySnapshot, withCover: true, cancellationToken);

        private async Task<GameImportResult> IdentifyAsync(GameImportRequest request, IReadOnlyCollection<Game> librarySnapshot, bool withCover, CancellationToken cancellationToken)
        {
            long begun = Environment.TickCount64;
            string normalizedImportSource = PlatformSourceNames.NormalizeImportSource(request.ImportSource);
            bool isEpicGame = !string.IsNullOrWhiteSpace(request.EpicAppId);
            bool isNamedByLauncher = isEpicGame || normalizedImportSource == PlatformSourceNames.BattleNet;
            if (isEpicGame && EpicGameDuplicateHelper.IsDuplicateGame(request.EpicAppId!, request.FolderLocation, librarySnapshot))
            {
                request.LogBatch?.Flush("⤼ DUPLICATE", $"epic id {request.EpicAppId} or its folder already in library");
                return GameImportResult.Duplicate($"A game with Epic ID {request.EpicAppId} already exists in your library.");
            }
            // Ids found by name say which game it is, not that it is the same copy.
            librarySnapshot = LibraryImportCoordinator.Comparable(isEpicGame, normalizedImportSource == PlatformSourceNames.Steam, librarySnapshot);
            var batch = request.LogBatch ?? new ScanLogBatch(request.NameHint, normalizedImportSource);

            batch.Log($"PIPELINE ENTRY exe='{request.ExecutablePath}' lnk='{request.LaunchScriptPath}' steam={request.SteamAppId} epic={request.EpicAppId} rawg={request.RawgId} metadata='{request.MetadataLookupName ?? "-"}'");
            cancellationToken.ThrowIfCancellationRequested();

            bool hasLaunchScript = !string.IsNullOrWhiteSpace(request.LaunchScriptPath)
                && File.Exists(request.LaunchScriptPath);

            // Steam and Riot launcher games do not require a directly detected exe.
            bool isRiotSource = string.Equals(normalizedImportSource, PlatformSourceNames.RiotGames, StringComparison.OrdinalIgnoreCase);
            bool allowsMissingExecutable = AllowsMissingExecutable(request, hasLaunchScript);

            string normalizedExePath = string.Empty;
            if (!string.IsNullOrWhiteSpace(request.ExecutablePath))
            {
                try
                {
                    normalizedExePath = Path.GetFullPath(request.ExecutablePath);
                }
                catch
                {
                    if (!allowsMissingExecutable)
                    {
                        batch.Flush("✗ INVALID", $"bad path: '{request.ExecutablePath}'");
                        return GameImportResult.Invalid("The selected executable path is invalid.", ImportIssueReason.FilesMissing);
                    }
                    batch.Log($"PIPELINE WARN (bad exe path ignored due to launcher target): '{request.ExecutablePath}'");
                    normalizedExePath = string.Empty;
                }
            }
            else if (!allowsMissingExecutable)
            {
                batch.Flush("✗ INVALID", $"empty exe (name='{request.NameHint}')");
                return GameImportResult.Invalid("No executable was selected.", ImportIssueReason.FilesMissing);
            }

            if (!string.IsNullOrEmpty(normalizedExePath) && !File.Exists(normalizedExePath))
            {
                if (!allowsMissingExecutable)
                {
                    batch.Flush("✗ INVALID", $"exe missing: '{normalizedExePath}'");
                    return GameImportResult.Invalid("The selected executable no longer exists.", ImportIssueReason.FilesMissing);
                }
                batch.Log($"PIPELINE WARN (exe missing, launcher target will be used): '{normalizedExePath}'");
                normalizedExePath = string.Empty;
            }

            if (!string.IsNullOrEmpty(normalizedExePath) && GameContentHeuristics.PathMatchesUtility(normalizedExePath))
            {
                if (!allowsMissingExecutable)
                {
                    batch.Flush("✗ INVALID", $"utility path: '{normalizedExePath}'");
                    return GameImportResult.Invalid("Sundown rejected this executable because it looks like a launcher or utility.");
                }
                batch.Log($"PIPELINE WARN (utility exe ignored due to launcher target): '{normalizedExePath}'");
                normalizedExePath = string.Empty;
            }

            if (!string.IsNullOrEmpty(normalizedExePath)
                && librarySnapshot.Any(g => string.Equals(g.Executable, normalizedExePath, StringComparison.OrdinalIgnoreCase)))
            {
                batch.Flush("⤼ DUPLICATE", $"exe already in library: '{normalizedExePath}'");
                return GameImportResult.Duplicate("This executable is already in your library.");
            }

            string folderLocation = !string.IsNullOrWhiteSpace(request.FolderLocation)
                ? request.FolderLocation
                : (!string.IsNullOrEmpty(normalizedExePath) ? Path.GetDirectoryName(normalizedExePath) ?? string.Empty : string.Empty);

            if (RiotGameDuplicateHelper.IsDuplicateGame(normalizedImportSource, folderLocation, request.LaunchScriptPath, librarySnapshot))
            {
                batch.Flush("⤼ DUPLICATE", $"Riot target already in library: folder='{folderLocation}' lnk='{request.LaunchScriptPath}'");
                return GameImportResult.Duplicate("This Riot game is already in your library.");
            }

            string detectedName = string.IsNullOrWhiteSpace(request.NameHint)
                ? (!string.IsNullOrEmpty(normalizedExePath)
                    ? _gameName.GetBestName(normalizedExePath) ?? Path.GetFileNameWithoutExtension(normalizedExePath)
                    : string.Empty)
                : request.NameHint.Trim();

            if (string.IsNullOrWhiteSpace(detectedName) && !string.IsNullOrEmpty(normalizedExePath))
            {
                detectedName = Path.GetFileNameWithoutExtension(normalizedExePath);
            }

            detectedName = GameNameCleaner.RemoveTrailingDomainTag(detectedName);

            // Normalize ASCII trademark notation to unicode for display/storage
            detectedName = Regex.Replace(detectedName, @"\(TM\)", "™", RegexOptions.IgnoreCase);
            detectedName = Regex.Replace(detectedName, @"\(R\)", "®", RegexOptions.IgnoreCase);
            string metadataLookupName = GameNameCleaner.GetMetadataLookupName(detectedName, request.MetadataLookupName);
            bool usesAlternateMetadataLookupName =
                !string.IsNullOrWhiteSpace(metadataLookupName) &&
                !string.Equals(GameNameCleaner.RemoveTrailingDomainTag(detectedName), metadataLookupName, StringComparison.OrdinalIgnoreCase);

            if (GameContentHeuristics.NameMatchesUtility(detectedName))
            {
                batch.Flush("✗ INVALID", $"utility name: '{detectedName}'");
                return GameImportResult.Invalid($"Sundown rejected '{detectedName}' because it looks like a launcher or utility.");
            }

            try
            {
                int? steamId = request.SteamAppId;
                int? steamMetadataAppId = null;
                int? rawgId = request.RawgId;
                int? igdbId = request.IgdbId;
                bool needsCopyrightValidation = !steamId.HasValue && !igdbId.HasValue && !rawgId.HasValue && !isRiotSource && !isNamedByLauncher;
                var executableCopyright = needsCopyrightValidation && !string.IsNullOrEmpty(normalizedExePath)
                    ? _gameName.TryGetExeCopyrightInfo(normalizedExePath)
                    : GameNameService.ExeCopyrightInfo.Empty;
                if (needsCopyrightValidation)
                {
                    LogExecutableCopyright(batch, normalizedExePath, executableCopyright);
                }
                IReadOnlySet<int> executableCopyrightYears = executableCopyright.Years;

                bool isSteamLauncherSource = string.Equals(normalizedImportSource, PlatformSourceNames.Steam, StringComparison.OrdinalIgnoreCase);
                bool isSteamFriendPass = isSteamLauncherSource && steamId.HasValue && usesAlternateMetadataLookupName;
                int launchSteamId = steamId.GetValueOrDefault();
                string metadataValidationName = string.IsNullOrWhiteSpace(metadataLookupName)
                    ? detectedName
                    : metadataLookupName;

                if (isSteamFriendPass)
                {
                    try
                    {
                        var resolvedBaseSteam = await _gameName.FindGameIdsByNameAsync(metadataValidationName, cancellationToken).ConfigureAwait(false);
                        if (resolvedBaseSteam.steamId.HasValue && resolvedBaseSteam.steamId.Value != launchSteamId)
                        {
                            steamMetadataAppId = resolvedBaseSteam.steamId.Value;
                            if (!string.IsNullOrWhiteSpace(resolvedBaseSteam.steamName))
                            {
                                metadataLookupName = resolvedBaseSteam.steamName;
                                metadataValidationName = resolvedBaseSteam.steamName;
                            }
                            batch.Log($"PIPELINE FRIEND-PASS metadata steam={steamMetadataAppId} name='{metadataValidationName}' launchSteam={launchSteamId}");
                        }
                        else
                        {
                            batch.Log($"PIPELINE FRIEND-PASS metadata steam unresolved for '{metadataValidationName}'");
                        }
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        batch.Log($"PIPELINE FRIEND-PASS steam metadata lookup failed: {ex.Message}");
                    }
                }

                // Non-Steam path: IGDB is the primary authority. If EXE copyright years exist,
                // they are compared only against IGDB release years. Riot vouches for its games and
                // their covers need no id, so those only wait for IGDB when they are to be completed.
                bool canAskIgdbLater = withCover && isRiotSource;
                if (!steamId.HasValue && !igdbId.HasValue && !rawgId.HasValue && !string.IsNullOrWhiteSpace(detectedName) && !canAskIgdbLater)
                {
                    try
                    {
                        var (foundIgdbId, igdbReleaseYear) = await _igdb.FindIgdbMatchByNameAsync(metadataValidationName, executableCopyrightYears).ConfigureAwait(false);
                        igdbId = foundIgdbId;
                        if (igdbId.HasValue && executableCopyrightYears.Count > 0 && igdbReleaseYear.HasValue)
                        {
                            batch.Log($"PIPELINE IGDB-YEAR exe©{string.Join("/", executableCopyrightYears.Order())} igdb={igdbReleaseYear}");
                        }
                        else if (!igdbId.HasValue && executableCopyrightYears.Count > 0 && !isRiotSource)
                        {
                            batch.Flush("✗ INVALID", $"no IGDB release-year match (exe©{string.Join("/", executableCopyrightYears.Order())})");
                            return GameImportResult.Invalid($"Sundown rejected '{detectedName}' because its executable copyright year did not match an IGDB release year.");
                        }
                    }
                    catch (Exception ex)
                    {
                        batch.Log($"PIPELINE IGDB-VALIDATE FAILED: {ex.Message}");
                    }
                }

                if (isSteamFriendPass && !steamMetadataAppId.HasValue && !igdbId.HasValue && !rawgId.HasValue && !string.IsNullOrWhiteSpace(metadataValidationName))
                {
                    try
                    {
                        var (foundIgdbId, igdbReleaseYear) = await _igdb.FindIgdbMatchByNameAsync(metadataValidationName, executableCopyrightYears).ConfigureAwait(false);
                        igdbId = foundIgdbId;
                        if (igdbId.HasValue && executableCopyrightYears.Count > 0 && igdbReleaseYear.HasValue)
                        {
                            batch.Log($"PIPELINE FRIEND-PASS IGDB-YEAR exe©{string.Join("/", executableCopyrightYears.Order())} igdb={igdbReleaseYear}");
                        }

                        if (igdbId.HasValue)
                        {
                            int? igdbSteamId = await _igdb.FindSteamIdByIgdbIdAsync(igdbId.Value).ConfigureAwait(false);
                            if (igdbSteamId.HasValue && igdbSteamId.Value != launchSteamId)
                            {
                                steamMetadataAppId = igdbSteamId.Value;
                                batch.Log($"PIPELINE FRIEND-PASS IGDB-STEAM igdb={igdbId} -> metadataSteam={steamMetadataAppId}");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        batch.Log($"PIPELINE FRIEND-PASS IGDB lookup failed: {ex.Message}");
                    }

                    if (!igdbId.HasValue && executableCopyrightYears.Count == 0)
                    {
                        rawgId = await _gameDetails.ValidateGameAsync(metadataValidationName, cancellationToken).ConfigureAwait(false);
                    }
                }

                if (!steamId.HasValue && igdbId.HasValue && !isRiotSource)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    steamId = await _igdb.FindSteamIdByIgdbIdAsync(igdbId.Value).ConfigureAwait(false);
                    if (steamId.HasValue)
                    {
                        batch.Log($"PIPELINE IGDB-STEAM igdb={igdbId} -> steam={steamId}");
                        var igdbSteamCheck = await _gameName.TrySteamAppMatchLocalGameAsync(steamId.Value, detectedName, normalizedExePath, cancellationToken).ConfigureAwait(false);
                        if (igdbSteamCheck.Outcome == GameNameService.SteamAppMatchOutcome.Mismatched)
                        {
                            batch.Log($"PIPELINE DROP-IGDB-STEAM-ID igdb={igdbId} steam={steamId} reason=name-mismatch local='{detectedName}' steamName='{igdbSteamCheck.SteamName ?? "(not found)"}'");
                            steamId = null;
                        }
                        else if (igdbSteamCheck.LookupFailed)
                        {
                            // Steam could not be asked; that is no evidence against the IGDB mapping.
                            batch.Log($"PIPELINE STEAM-NAME-CHECK FAILED igdb={igdbId} steam={steamId} (kept)");
                        }

                        if (steamId.HasValue && librarySnapshot.Any(g => g.SteamID == steamId.Value))
                        {
                            batch.Flush("⤼ DUPLICATE", $"igdb-derived steam id {steamId} already in library");
                            return GameImportResult.Duplicate($"A game with Steam ID {steamId.Value} already exists in your library.");
                        }
                    }
                }

                // Steam search is a fallback only when IGDB could not resolve and no local copyright
                // year exists to validate against IGDB.
                if (!steamId.HasValue && !isRiotSource && !rawgId.HasValue && !igdbId.HasValue && executableCopyrightYears.Count == 0)
                {
                    var resolvedIds = await _gameName.FindGameIdsAsync(normalizedExePath, nameHint: metadataValidationName, cancellationToken: cancellationToken).ConfigureAwait(false);
                    steamId ??= resolvedIds.steamId;
                    if (!string.IsNullOrWhiteSpace(resolvedIds.steamName) && !isNamedByLauncher)
                        detectedName = resolvedIds.steamName;
                }

                if (steamId.HasValue && !isSteamLauncherSource)
                {
                    var steamCheck = await _gameName.TrySteamAppMatchLocalGameAsync(steamId.Value, detectedName, normalizedExePath, cancellationToken).ConfigureAwait(false);
                    if (steamCheck.Outcome == GameNameService.SteamAppMatchOutcome.Mismatched)
                    {
                        batch.Log($"PIPELINE DROP-STEAM-ID source='{request.ImportSource}' steam={steamId} reason=name-mismatch local='{detectedName}' steamName='{steamCheck.SteamName ?? "(not found)"}'");
                        steamId = null;
                        rawgId = null;
                        igdbId = null;
                    }
                    else if (steamCheck.LookupFailed)
                    {
                        // Only a definite mismatch drops ids; a failed check keeps them.
                        batch.Log($"PIPELINE STEAM-NAME-CHECK FAILED source='{request.ImportSource}' steam={steamId} (kept ids)");
                    }
                }

                if (!steamId.HasValue && !igdbId.HasValue && !rawgId.HasValue && !isRiotSource && executableCopyrightYears.Count == 0)
                {
                    rawgId = await _gameDetails.ValidateGameAsync(metadataValidationName, cancellationToken).ConfigureAwait(false);
                }

                if (steamId.HasValue && librarySnapshot.Any(g => g.SteamID == steamId.Value))
                {
                    batch.Flush("⤼ DUPLICATE", $"steam id {steamId} already in library");
                    return GameImportResult.Duplicate($"A game with Steam ID {steamId.Value} already exists in your library.");
                }

                if (!isSteamFriendPass && rawgId.HasValue && librarySnapshot.Any(g => g.RawgID == rawgId.Value))
                {
                    batch.Flush("⤼ DUPLICATE", $"rawg id {rawgId} already in library");
                    return GameImportResult.Duplicate($"A game with RAWG ID {rawgId.Value} already exists in your library.");
                }

                if (!isSteamFriendPass && igdbId.HasValue && librarySnapshot.Any(g => g.IgdbId == igdbId.Value))
                {
                    batch.Flush("⤼ DUPLICATE", $"igdb id {igdbId} already in library");
                    return GameImportResult.Duplicate($"A game with IGDB ID {igdbId.Value} already exists in your library.");
                }

                var game = new Game
                {
                    Name = detectedName,
                    Executable = normalizedExePath,
                    FolderLocation = folderLocation,
                    ImportedFrom = normalizedImportSource,
                    SteamID = steamId,
                    SteamMetadataAppId = steamMetadataAppId,
                    EpicAppId = string.IsNullOrWhiteSpace(request.EpicAppId) ? null : request.EpicAppId,
                    RawgID = rawgId,
                    IgdbId = igdbId,
                    MetadataLookupName = usesAlternateMetadataLookupName ? metadataLookupName : null,
                    LacksDetails = request.IsLookupOpen || WasServerSilentSince(begun),
                    LaunchScript = hasLaunchScript
                        ? request.LaunchScriptPath
                        : null
                };

                if (withCover &&
                    !await _displayedAssets.EnsureCoverAsync(game, cancellationToken).ConfigureAwait(false) &&
                    !IsFromLauncher(game))
                {
                    batch.Flush("✗ FAILED", "no cover");
                    return MissingArtwork(game);
                }

                batch.Flush("✓ ADDED", $"steam={game.SteamID} epic={game.EpicAppId} igdb={game.IgdbId} rawg={game.RawgID} lnk={game.LaunchScript}");
                return GameImportResult.Added(game, $"{game.Name} was added to your library.") with { DetailsFollow = true };
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                batch.Flush("– CANCELLED", "import cancelled");
                throw;
            }
            catch (Exception ex)
            {
                batch.Log($"PIPELINE EXCEPTION {ex.GetType().Name}: {ex.Message}");
                batch.Log(ex.StackTrace ?? string.Empty);
                batch.Flush("✗ FAILED", $"exception: {ex.GetType().Name}: {ex.Message}");
                return GameImportResult.Failed("Sundown could not finish importing this game.", ClassifyFailure(ex));
            }
        }

        /// <summary>Gets a game its cover and nothing else, for one that a launcher vouches for.</summary>
        public Task<bool> EnsureCoverAsync(Game game, CancellationToken cancellationToken = default) =>
            _displayedAssets.EnsureCoverAsync(game, cancellationToken);

        /// <summary>
        /// Loads everything there is to know about a game that was identified, and all of its art.
        /// What it found is on the game even when the result says that something is still missing.
        /// </summary>
        public async Task<GameImportResult> CompleteAsync(Game game, CancellationToken cancellationToken = default)
        {
            var batch = new ScanLogBatch(game.Name, game.ImportedFrom);
            long begun = Environment.TickCount64;
            try
            {
                Task<long>? folderSizeTask = Directory.Exists(game.FolderLocation)
                    ? CalculateFolderSizeAsync(game.FolderLocation, cancellationToken)
                    : null;

                if (game is { SteamID: null, IgdbId: null, RawgID: null } &&
                    string.Equals(game.ImportedFrom, PlatformSourceNames.RiotGames, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        game.IgdbId = (await _igdb.FindIgdbMatchByNameAsync(game.EffectiveMetadataLookupName).ConfigureAwait(false)).Id;
                    }
                    catch (Exception ex)
                    {
                        batch.Log($"COMPLETE IGDB lookup failed: {ex.Message}");
                    }
                }
                else if (game is { SteamID: null, IgdbId: null, LacksDetails: true } ||
                    game is { IsSteamLaunchTarget: true, UsesAlternateMetadataLookupName: true, SteamMetadataAppId: null })
                {
                    await IdentifyLaterAsync(game, cancellationToken).ConfigureAwait(false);
                }

                bool steamAnswered = await _ladder.PopulateAsync(game, cancellationToken).ConfigureAwait(false);

                if (folderSizeTask != null)
                {
                    try
                    {
                        game.FolderSize = await folderSizeTask.ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        batch.Log($"COMPLETE folder size lookup failed: {ex.Message}");
                    }
                }

                FinalizeFallbackLinks(game);

                cancellationToken.ThrowIfCancellationRequested();
                var displayedAssets = await _displayedAssets.EnsureDisplayedAssetsAsync(game, cancellationToken: cancellationToken).ConfigureAwait(false);
                ApplyDisplayedAssetHydration(game, displayedAssets);
                FinalizeFallbackLinks(game);

                if (!displayedAssets.AreRequiredAssetsReady && !IsFromLauncher(game))
                {
                    batch.Flush("✗ INCOMPLETE", $"assets not ready (cover={displayedAssets.IsCoverCached} hero={displayedAssets.IsHeroCached}/{displayedAssets.HasHeroSource} logo={displayedAssets.IsLogoCached}/{displayedAssets.HasLogoSource})");
                    return MissingArtwork(game);
                }

                await ResolveIconAsync(game, batch, cancellationToken).ConfigureAwait(false);

                game.IsFullyImported = true;
                game.LacksDetails = !steamAnswered || WasServerSilentSince(begun);
                batch.Flush("✓ COMPLETE", $"steam={game.SteamID} epic={game.EpicAppId} igdb={game.IgdbId} rawg={game.RawgID}");
                return GameImportResult.Added(game, $"{game.Name} was added to your library.");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                batch.Flush("– CANCELLED", "details cancelled");
                throw;
            }
            catch (Exception ex)
            {
                batch.Log(ex.StackTrace ?? string.Empty);
                batch.Flush("✗ INCOMPLETE", $"exception: {ex.GetType().Name}: {ex.Message}");
                return GameImportResult.Failed("Sundown could not finish importing this game.", ClassifyFailure(ex));
            }
        }

        private bool WasServerSilentSince(long moment) => _wasServerSilentSince?.Invoke(moment) == true;

        /// <summary>
        /// Finds out which game it is that a launcher or only RAWG vouched for while IGDB could not be asked, and which one
        /// stands behind a friend's pass on Steam.
        /// </summary>
        private async Task IdentifyLaterAsync(Game game, CancellationToken cancellationToken)
        {
            var request = new GameImportRequest(
                game.Executable, game.FolderLocation, game.Name, game.ImportedFrom,
                game.SteamID, LaunchScriptPath: game.LaunchScript, EpicAppId: game.EpicAppId, MetadataLookupName: game.MetadataLookupName);
            GameImportResult found = await IdentifyAsync(request, [], withCover: false, cancellationToken).ConfigureAwait(false);
            if (found.Game is { } known && (known.SteamID ?? known.IgdbId ?? known.RawgID) is not null)
            {
                (game.SteamID, game.SteamMetadataAppId, game.IgdbId, game.RawgID) = (known.SteamID, known.SteamMetadataAppId, known.IgdbId, known.RawgID);
                game.MetadataLookupName = known.MetadataLookupName ?? game.MetadataLookupName;
            }
        }

        private static GameImportResult MissingArtwork(Game game) =>
            GameImportResult.Failed($"Sundown could not finish downloading the required artwork for {game.Name}.", ImportIssueReason.ArtworkMissing);

        /// <summary>A launcher vouches for its games, so one of those counts even without its art.</summary>
        private static bool IsFromLauncher(Game game) =>
            !string.Equals(game.ImportedFrom, PlatformSourceNames.HeuristicScan, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(game.ImportedFrom, PlatformSourceNames.Manual, StringComparison.OrdinalIgnoreCase);

        /// <summary>The player-facing reason for an import that threw; the log keeps the exception.</summary>
        internal static ImportIssueReason ClassifyFailure(Exception ex) => ex switch
        {
            System.Net.Http.HttpRequestException or TimeoutException or TaskCanceledException => ImportIssueReason.CouldNotCheckOnline,
            IOException or UnauthorizedAccessException => ImportIssueReason.Unreadable,
            _ => ImportIssueReason.Unexpected,
        };

        // An icon is a nicety: a game without one is still added, and the backfill tries again.
        private Task ResolveIconAsync(Game game, ScanLogBatch batch, CancellationToken cancellationToken)
            => _icons == null
                ? Task.CompletedTask
                : ResolveIconAsync(game, _icons.ResolveAsync, batch.Log, cancellationToken);

        /// <summary>
        /// The icon step on its own. The game reads as waiting for its icon for exactly as long
        /// as the lookup runs, and never past it, whatever the lookup ends in.
        /// </summary>
        internal static async Task ResolveIconAsync(
            Game game,
            Func<Game, CancellationToken, Task<GameIconService.IconResult>> resolve,
            Action<string> log,
            CancellationToken cancellationToken)
        {
            game.IsIconLookupPending = true;
            try
            {
                var icon = await resolve(game, cancellationToken).ConfigureAwait(false);
                if (icon.Outcome == GameIconService.IconOutcome.Found)
                {
                    game.LibraryIconCache = icon.Path;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                log($"PIPELINE icon lookup failed: {ex.Message}");
            }
            finally
            {
                game.IsIconLookupPending = false;
            }
        }

        private Task<long> CalculateFolderSizeAsync(string folderLocation, CancellationToken cancellationToken) =>
            _resourceLimiter is null
                ? FolderSizeService.CalculateAsync(folderLocation, cancellationToken)
                : _resourceLimiter.RunFolderSizeAsync(
                    ct => FolderSizeService.CalculateAsync(folderLocation, ct),
                    cancellationToken);

        private static void FinalizeFallbackLinks(Game game)
        {
            if (game.RawgID.HasValue && string.IsNullOrWhiteSpace(game.RawgUrl))
            {
                game.RawgUrl = !string.IsNullOrWhiteSpace(game.RawgSlug)
                    ? $"https://rawg.io/games/{game.RawgSlug}"
                    : $"https://rawg.io/games/{game.RawgID.Value}";
            }
        }

        private static void ApplyDisplayedAssetHydration(Game game, DisplayedAssetService.DisplayedAssetHydrationResult hydration)
        {
            game.GridDbId = hydration.GridDbId ?? game.GridDbId;
            game.LibraryCapsuleCache = hydration.CapsuleCachePath;
            game.HasHeroAssetSource = hydration.HasHeroSource;
            game.LibraryHeroUrl = hydration.HeroUrl;
            game.LibraryHeroCache = hydration.HeroCachePath;
            game.HasLogoAssetSource = hydration.HasLogoSource;
            game.LibraryLogoUrl = hydration.LogoUrl;
            game.LibraryLogoCache = hydration.LogoCachePath;
        }

        internal static bool AllowsMissingExecutable(GameImportRequest request, bool hasLaunchScript) =>
            request.SteamAppId.HasValue ||
            !string.IsNullOrWhiteSpace(request.EpicAppId) ||
            hasLaunchScript ||
            request.ImportSource == PlatformSourceNames.BattleNet ||
            string.Equals(PlatformSourceNames.NormalizeImportSource(request.ImportSource), PlatformSourceNames.RiotGames, StringComparison.OrdinalIgnoreCase);

        private static void LogExecutableCopyright(ScanLogBatch batch, string executablePath, GameNameService.ExeCopyrightInfo copyright)
        {
            string exeName = string.IsNullOrWhiteSpace(executablePath)
                ? "-"
                : Path.GetFileName(executablePath);
            string years = copyright.Years.Count > 0
                ? string.Join("/", copyright.Years.Order())
                : "-";
            string text = string.IsNullOrWhiteSpace(copyright.Text)
                ? "-"
                : TruncateForDebug(copyright.Text!, 260);

            batch.Log($"PIPELINE EXE-COPYRIGHT exe='{exeName}' source={copyright.Source} years={years} text=\"{text}\"");
        }

        private static string TruncateForDebug(string value, int maxLength)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
            {
                return value;
            }

            return value.Substring(0, maxLength).TrimEnd() + "...";
        }
    }
}
