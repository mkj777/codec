using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Codec.Models;
using Codec.Services;
using Codec.Services.Scanning;

namespace Codec.Services.Fetching
{
    public class IgdbService
    {
        private const string SteamSource = "external_game_source = 1";
        private const string IdentityFields =
            "id, name, slug, first_release_date, release_dates.date, game_type.type, " +
            "external_games.uid, external_games.name, external_games.external_game_source";
        private const string DetailFields =
            "name, slug, summary, storyline, first_release_date, game_type.type, parent_game, " +
            "version_parent.id, version_parent.name, version_parent.first_release_date, version_parent.collections.name, " +
            "release_dates.date, url, cover.image_id, artworks.image_id, screenshots.image_id, videos.video_id, videos.name, " +
            "genres.name, game_modes.name, platforms.name, collections.id, collections.name, themes.name, " +
            "involved_companies.company.name, involved_companies.developer, involved_companies.publisher, " +
            "age_ratings.organization.name, age_ratings.rating_category.rating, websites.url, websites.type.type, " +
            "aggregated_rating, aggregated_rating_count, total_rating, total_rating_count";
        private const string CollectionFields =
            "id, name, first_release_date, game_type, game_type.type, version_parent.first_release_date, " +
            "cover.image_id, platforms.name, collections";
        private const int MostCollectionGames = 200;

        private static readonly IgdbTitleQuestion GamesByTitle = new(IdentityFields, MostValues: 20);
        private static readonly IgdbSearchQuestion GameSearch = new(IdentityFields);
        private static readonly IgdbKeyQuestion AnyGame = new("games", "id", "id", 1, IsUrgent: true);
        private static readonly IgdbKeyQuestion SteamAppsOfGame = new("external_games", "game, name, uid", "game", 100, IsUrgent: true) { Filter = SteamSource };
        private static readonly IgdbKeyQuestion GameOfSteamApp = new("external_games", "game, name, uid", "uid", 200) { Filter = SteamSource, IsText = true };
        private static readonly IgdbKeyQuestion GameDetails = new("games", DetailFields, "id", 20);
        private static readonly IgdbKeyQuestion ParentById = new("games", "name, first_release_date", "id", 200);
        private static readonly IgdbKeyQuestion ParentByName = new("games", "name, first_release_date", "name", 50) { IsText = true };
        private static readonly IgdbKeyQuestion CollectionGames = new("games", CollectionFields, "collections", 6) { IsList = true, Sort = "first_release_date asc" };
        private static readonly IgdbKeyQuestion TimeToBeat = new("game_time_to_beats", "completely, count, game_id, hastily, normally", "game_id", 200);
        private static readonly IgdbKeyQuestion Icon = new("artworks", "image_id, game", "game", 100) { Filter = "artwork_type = 12" };

        // IGDB counts logos, covers and icons as artworks too. These kinds make a background, the best one first:
        // key art without a logo, artwork, key art with a logo, historical artwork, concept art.
        private static readonly int[] BackgroundKinds = [2, 1, 3, 15, 4];
        private static readonly IgdbKeyQuestion Background = new("artworks", "image_id, game, width, height, artwork_type", "game", 8)
        {
            Filter = $"artwork_type = ({string.Join(", ", BackgroundKinds)})"
        };

        private static readonly Regex TrademarkRegex = new(@"\(TM\)|\(R\)|™|®|©", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private readonly IgdbClient _igdb;
        private readonly Func<IReadOnlyList<int>, Task<int?>>? _pickSteamApp;
        private readonly ConcurrentDictionary<int, IReadOnlyList<SteamApp>> _steamAppsByGame = new();

        private sealed record SteamApp(int Id, string? Name);

        public IgdbService()
            : this(Connections.Open(), null)
        {
        }

        /// <param name="pickSteamApp">Chooses the game itself when IGDB lists several Steam apps for it.</param>
        public IgdbService(HttpClient http, ScanResourceLimiter? resourceLimiter = null, Func<IReadOnlyList<int>, Task<int?>>? pickSteamApp = null)
        {
            _igdb = new IgdbClient(http, resourceLimiter);
            _pickSteamApp = pickSteamApp;
        }

        /// <summary>Opens the connection to IGDB, so the first game to be looked up does not wait for it.</summary>
        public async Task WarmUpAsync()
        {
            try
            {
                await _igdb.AskAsync(AnyGame, 1).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[IGDB] not reachable: {ex.Message}");
            }
        }

        public Task<(int? Id, int? ReleaseYear)> FindIgdbMatchByNameAsync(string name)
            => FindIgdbMatchByNameAsync(name, allowedReleaseYears: null);

        public Task<(int? Id, int? ReleaseYear)> FindIgdbMatchByNameAsync(string name, IReadOnlySet<int>? allowedReleaseYears)
            => FindIgdbMatchByNameAsync(name, Task.FromResult(allowedReleaseYears));

        /// <summary>The game that bears the name. Throws when IGDB could not be asked, which is no verdict on the name.</summary>
        /// <param name="allowedYears">Only needed to choose from the answer, so IGDB is asked without waiting for them.</param>
        public async Task<(int? Id, int? ReleaseYear)> FindIgdbMatchByNameAsync(string name, Task<IReadOnlySet<int>?> allowedYears)
        {
            if (string.IsNullOrWhiteSpace(name))
                return (null, null);

            // The search benefits from a split camel case ("Sim City" finds SimCity), but the
            // exact title has to carry the name as IGDB spells it or it matches nothing.
            string title = NormalizeIgdbSearchName(name, splitCamelCase: false);
            name = NormalizeIgdbSearchName(name);
            string shortName = StripRemasterSuffix(name);
            string shortTitle = StripRemasterSuffix(title);
            bool hasSuffix = !string.IsNullOrWhiteSpace(shortName) && !shortName.Equals(name, StringComparison.OrdinalIgnoreCase);

            // Asked along with the title, where they cost no request of their own, in case it finds nothing.
            string? otherTitle = WithOtherNumeral(title);
            var titleRows = _igdb.AskAsync(GamesByTitle, title);
            var otherTitleRows = otherTitle != null ? _igdb.AskAsync(GamesByTitle, otherTitle) : null;
            var shortTitleRows = hasSuffix ? _igdb.AskAsync(GamesByTitle, shortTitle) : null;
            IReadOnlySet<int>? allowedReleaseYears = await allowedYears.ConfigureAwait(false);

            var candidates = FindBearers(await titleRows.ConfigureAwait(false), title, name, allowedReleaseYears);
            if (candidates.Count == 0 && otherTitleRows != null)
                candidates = FindBearers(await otherTitleRows.ConfigureAwait(false), otherTitle!, otherTitle!, allowedReleaseYears);
            // A search takes a request of its own, so it only runs when no game bears the title.
            if (candidates.Count == 0)
                candidates = ParseNameCandidates(await _igdb.AskAsync(GameSearch, name).ConfigureAwait(false), name, allowedReleaseYears);

            int bestScore = candidates.Count > 0 ? candidates.Max(c => c.NameScore) : 0;
            if (bestScore < 60 && shortTitleRows != null)
            {
                Debug.WriteLine($"[IGDB] '{name}' found nothing close (score={bestScore}); trying '{shortName}'");
                var fallback = FindBearers(await shortTitleRows.ConfigureAwait(false), shortTitle, name, allowedReleaseYears);
                if (fallback.Count == 0)
                    fallback = ParseNameCandidates(await _igdb.AskAsync(GameSearch, shortName).ConfigureAwait(false), name, allowedReleaseYears);
                if (fallback.Count > 0 && fallback.Max(c => c.NameScore) > bestScore)
                    candidates = fallback;
            }

            if (candidates.Count == 0)
            {
                Debug.WriteLine($"[IGDB] no game for '{name}' in {FormatYears(allowedReleaseYears)}");
                return (null, null);
            }

            IgdbNameCandidate best = candidates
                .OrderByDescending(c => c.NameScore)
                .ThenByDescending(c => GameTypeRank(c.GameType))
                .ThenBy(c => SteamNameContainsYear(c.SteamName))
                .ThenByDescending(c => c.ReleaseYear ?? 0)
                .ThenByDescending(c => c.HasSteamApp)
                .ThenBy(c => c.SearchOrder)
                .First();

            Debug.WriteLine($"[IGDB] '{name}' is id={best.Id} name='{best.Name}' year={best.ReleaseYear?.ToString() ?? "?"} type='{best.GameType ?? "-"}' steam={best.HasSteamApp} score={best.NameScore}");
            return (best.Id, best.ReleaseYear);
        }

        /// <summary>The games with exactly this title or, when there is none, with the same words in it.</summary>
        private List<IgdbNameCandidate> FindBearers(IReadOnlyList<JsonElement> rows, string title, string scoringName, IReadOnlySet<int>? allowedReleaseYears)
        {
            var candidates = ParseNameCandidates(rows.Where(row => IgdbTitleQuestion.HasTitle(row, title)), scoringName, allowedReleaseYears);
            return candidates.Count > 0
                ? candidates
                : ParseNameCandidates(rows, scoringName, allowedReleaseYears).Where(candidate => candidate.NameScore == 100).ToList();
        }

        private static readonly string[] Numerals =
        [
            "", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X",
            "XI", "XII", "XIII", "XIV", "XV", "XVI", "XVII", "XVIII", "XIX", "XX"
        ];

        /// <summary>
        /// The title with its number written the other way, "Slay the Spire II" for "Slay the Spire 2".
        /// Null without a number; a single letter is none, since "Mega Man X" is not "Mega Man 10".
        /// </summary>
        internal static string? WithOtherNumeral(string title)
        {
            string[] words = title.Split(' ');
            for (int i = words.Length - 1; i > 0; i--)
            {
                string? other =
                    int.TryParse(words[i], out int number) && number is >= 2 and <= 20 ? Numerals[number] :
                    words[i].Length > 1 && Array.IndexOf(Numerals, words[i]) is > 1 and int value ? value.ToString(CultureInfo.InvariantCulture) :
                    null;
                if (other is null)
                    continue;

                words[i] = other;
                return string.Join(' ', words);
            }

            return null;
        }

        private List<IgdbNameCandidate> ParseNameCandidates(
            IEnumerable<JsonElement> rows,
            string scoringName,
            IReadOnlySet<int>? allowedReleaseYears)
        {
            var candidates = new List<IgdbNameCandidate>();
            foreach (JsonElement item in rows)
            {
                if (TryGetInt(item, "id") is not int id)
                    continue;

                int? releaseYear = null;
                if (item.TryGetProperty("first_release_date", out var tsProp) && tsProp.ValueKind == JsonValueKind.Number)
                    releaseYear = DateTimeOffset.FromUnixTimeSeconds(tsProp.GetInt64()).Year;

                var candidateYears = new HashSet<int>();
                if (releaseYear.HasValue) candidateYears.Add(releaseYear.Value);
                if (item.TryGetProperty("release_dates", out var rdArr) && rdArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var rd in rdArr.EnumerateArray())
                    {
                        if (rd.ValueKind == JsonValueKind.Object &&
                            rd.TryGetProperty("date", out var dProp) &&
                            dProp.ValueKind == JsonValueKind.Number &&
                            dProp.TryGetInt64(out long dSecs) && dSecs > 0)
                        {
                            candidateYears.Add(DateTimeOffset.FromUnixTimeSeconds(dSecs).Year);
                        }
                    }
                }

                string? foundName = GetString(item, "name");
                if (!ReleaseYearMatches(allowedReleaseYears, candidateYears))
                {
                    Debug.WriteLine($"[IGDB] rejected id={id} name='{foundName}' years={FormatYears(candidateYears)} allowed={FormatYears(allowedReleaseYears)} for '{scoringName}'");
                    continue;
                }

                string? gameType = null;
                if (item.TryGetProperty("game_type", out var gtProp) && gtProp.ValueKind == JsonValueKind.Object)
                    gameType = NormalizeGameType(GetString(gtProp, "type"));

                IReadOnlyList<SteamApp> steamApps = [];
                if (item.TryGetProperty("external_games", out var external) && external.ValueKind == JsonValueKind.Array)
                    steamApps = SteamAppsIn(external.EnumerateArray().Where(entry => TryGetInt(entry, "external_game_source") == 1));
                _steamAppsByGame[id] = steamApps;

                candidates.Add(new IgdbNameCandidate(
                    id,
                    foundName ?? string.Empty,
                    releaseYear,
                    CalculateIgdbNameScore(scoringName, foundName),
                    candidates.Count,
                    steamApps.Count > 0,
                    steamApps.Count > 0 ? steamApps[0].Name : null,
                    gameType));
            }

            return candidates;
        }

        private static List<SteamApp> SteamAppsIn(IEnumerable<JsonElement> entries)
        {
            var apps = new List<SteamApp>();
            foreach (JsonElement entry in entries)
            {
                if (TryGetSteamUid(entry) is int id and > 0)
                    apps.Add(new SteamApp(id, GetString(entry, "name")));
            }

            return apps;
        }

        private static readonly Regex SteamNameYearRegex =
            new(@"\b(19[7-9]\d|20\d{2})\b", RegexOptions.Compiled);

        private static bool SteamNameContainsYear(string? steamName)
            => !string.IsNullOrWhiteSpace(steamName) && SteamNameYearRegex.IsMatch(steamName);

        private sealed record IgdbNameCandidate(
            int Id,
            string Name,
            int? ReleaseYear,
            int NameScore,
            int SearchOrder,
            bool HasSteamApp,
            string? SteamName,
            string? GameType);

        private static int GameTypeRank(string? gameType) => NormalizeGameType(gameType) switch
        {
            "main_game" or "remake" or "remaster" => 3,
            "port" or "expanded_game" or "standalone_expansion" => 2,
            "bundle" or "pack" or "dlc_addon" or "expansion" or "mod"
                or "episode" or "season" or "update" or "fork" => 1,
            _ => 0
        };

        private static string? NormalizeGameType(string? gameType)
        {
            if (string.IsNullOrWhiteSpace(gameType))
            {
                return null;
            }

            string normalized = Regex.Replace(gameType.Trim().ToLowerInvariant(), @"[^a-z0-9]+", "_").Trim('_');
            return normalized switch
            {
                "dlc_add_on" => "dlc_addon",
                _ => normalized
            };
        }

        public enum IgdbLookupOutcome
        {
            Found,
            NotFound,
            Failed
        }

        public sealed record IgdbIdLookupResult(IgdbLookupOutcome Outcome, int? IgdbId)
        {
            public bool LookupFailed => Outcome == IgdbLookupOutcome.Failed;
        }

        /// <summary>Null both when IGDB has no such game and when it could not be asked.</summary>
        public async Task<int?> FindIgdbIdBySteamIdAsync(int steamId)
            => (await LookupIgdbIdBySteamIdAsync(steamId).ConfigureAwait(false)).IgdbId;

        /// <summary>
        /// Tells "IGDB has no such game" apart from "IGDB could not be asked", so a caller can
        /// avoid falling back to a weaker match on the strength of a failed request.
        /// </summary>
        public async Task<IgdbIdLookupResult> LookupIgdbIdBySteamIdAsync(int steamId)
        {
            try
            {
                var rows = await _igdb.AskAsync(GameOfSteamApp, steamId).ConfigureAwait(false);
                int? igdbId = rows.Count > 0 ? TryGetInt(rows[0], "game") : null;
                Debug.WriteLine($"[IGDB] steam={steamId} -> igdb={igdbId?.ToString() ?? "-"}");
                return new IgdbIdLookupResult(igdbId.HasValue ? IgdbLookupOutcome.Found : IgdbLookupOutcome.NotFound, igdbId);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[IGDB] steam={steamId} could not be looked up: {ex.Message}");
                return new IgdbIdLookupResult(IgdbLookupOutcome.Failed, null);
            }
        }

        public async Task<int?> FindSteamIdByIgdbIdAsync(int igdbId)
        {
            if (igdbId <= 0)
                return null;

            if (!_steamAppsByGame.TryGetValue(igdbId, out var apps))
            {
                try
                {
                    apps = SteamAppsIn(await _igdb.AskAsync(SteamAppsOfGame, igdbId).ConfigureAwait(false));
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[IGDB] igdb={igdbId} could not be looked up: {ex.Message}");
                    return null;
                }

                _steamAppsByGame[igdbId] = apps;
            }

            if (apps.Count == 0)
                return null;

            // IGDB also lists demos and the sales pages of a series under a game.
            return apps.Count > 1 && _pickSteamApp != null
                ? await _pickSteamApp(apps.Select(app => app.Id).ToList()).ConfigureAwait(false) ?? apps[0].Id
                : apps[0].Id;
        }

        private static int? TryGetSteamUid(JsonElement entry)
        {
            string? uid = GetString(entry, "uid");
            return int.TryParse(uid, out int parsedUid)
                ? parsedUid
                : TryGetInt(entry, "uid");
        }

        private static int CalculateIgdbNameScore(string query, string? candidateName)
        {
            string normalizedQuery = NormalizeIgdbLookupName(query);
            string normalizedCandidate = NormalizeIgdbLookupName(candidateName);
            if (string.IsNullOrWhiteSpace(normalizedQuery) || string.IsNullOrWhiteSpace(normalizedCandidate))
            {
                return 0;
            }

            if (string.Equals(normalizedQuery, normalizedCandidate, StringComparison.OrdinalIgnoreCase))
            {
                return 100;
            }

            var queryTokens = TokenizeIgdbName(normalizedQuery);
            var candidateTokens = TokenizeIgdbName(normalizedCandidate);
            if (queryTokens.Count == 0 || candidateTokens.Count == 0)
            {
                return 0;
            }

            int overlap = queryTokens.Intersect(candidateTokens, StringComparer.OrdinalIgnoreCase).Count();
            if (overlap == 0)
            {
                return 0;
            }

            if (overlap == queryTokens.Count)
            {
                int extraTokens = Math.Max(0, candidateTokens.Count - queryTokens.Count);
                return Math.Max(60, 85 - extraTokens * 5);
            }

            int union = queryTokens.Union(candidateTokens, StringComparer.OrdinalIgnoreCase).Count();
            return union == 0 ? 0 : (int)Math.Round(overlap / (double)union * 60);
        }

        internal static string NormalizeIgdbLookupName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return string.Empty;
            }

            string normalized = GameNameCleaner.RemoveTrailingDomainTag(name);
            normalized = TrademarkRegex.Replace(normalized, " ");
            normalized = Regex.Replace(normalized, @"(?<=[a-z])(?=[A-Z])", " ");
            normalized = Regex.Replace(normalized, @"\b(tm|r)\b", " ", RegexOptions.IgnoreCase);
            normalized = Regex.Replace(normalized, @"[^\p{L}\p{N}]+", " ");
            return Regex.Replace(normalized, @"\s+", " ").Trim().ToLowerInvariant();
        }

        private static string NormalizeIgdbSearchName(string name, bool splitCamelCase = true)
        {
            string normalized = GameNameCleaner.RemoveTrailingDomainTag(name);
            normalized = TrademarkRegex.Replace(normalized, " ");
            normalized = Regex.Replace(normalized, @"(?<=[a-z])TM\b", " ");
            if (splitCamelCase)
                normalized = Regex.Replace(normalized, @"(?<=[a-z])(?=[A-Z])", " ");
            normalized = Regex.Replace(normalized, @"\b(tm|r)\b", " ", RegexOptions.IgnoreCase);
            return Regex.Replace(normalized, @"\s+", " ").Trim();
        }

        private static IReadOnlySet<string> TokenizeIgdbName(string normalizedName)
            => normalizedName
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

        public async Task PopulateFromIgdbAsync(Game game)
        {
            if (game == null || !game.IgdbId.HasValue)
            {
                Debug.WriteLine("[IGDB] PopulateFromIgdbAsync: skipped, game null or no IgdbId");
                return;
            }

            int igdbId = game.IgdbId.Value;
            Debug.WriteLine($"[IGDB] ── PopulateFromIgdbAsync START igdbId={igdbId} name='{game.Name}' ──");

            var gameTask = FetchGameAsync(igdbId);
            var timeTask = FetchFirstAsync(TimeToBeat, igdbId);

            await Task.WhenAll(gameTask, timeTask).ConfigureAwait(false);

            Debug.WriteLine($"[IGDB] ApplyGameDetails igdbId={igdbId}");
            ApplyGameDetails(game, gameTask.Result);
            Debug.WriteLine($"[IGDB] After ApplyGameDetails: releaseDate={game.ReleaseDate:yyyy-MM-dd} franchise='{game.FranchiseName}' franchiseId={game.IgdbFranchiseId}");

            Debug.WriteLine($"[IGDB] ApplyVersionMetadata igdbId={igdbId}");
            await ApplyVersionMetadataAsync(game, gameTask.Result).ConfigureAwait(false);
            Debug.WriteLine($"[IGDB] After ApplyVersionMetadata: category='{game.IgdbCategoryName}' isRemake={game.IsRemakeOrRemaster} parentId={game.IgdbVersionParentId} originalName='{game.OriginalGameName}' originalDate={game.OriginalReleaseDate:yyyy-MM-dd}");

            ApplyTimeToBeat(game, timeTask.Result);

            if (game.IgdbFranchiseId.HasValue)
            {
                Debug.WriteLine($"[IGDB] FetchAndStoreFranchiseGames franchiseId={game.IgdbFranchiseId.Value}");
                await FetchAndStoreFranchiseGamesAsync(game, game.IgdbFranchiseId.Value).ConfigureAwait(false);
                Debug.WriteLine($"[IGDB] After FetchFranchiseGames: count={game.FranchiseGames?.Count ?? 0}");
            }
            else
            {
                Debug.WriteLine($"[IGDB] No franchiseId on game, skipping franchise games fetch");
            }

            // Artworks: only if Steam didn't provide a hero (non-Steam path)
            if (!game.SteamID.HasValue && (string.IsNullOrWhiteSpace(game.LibraryHeroUrl) || IsPlaceholder(game.LibraryHeroUrl)))
            {
                string? artworkUrl = await FindBackgroundAsync(igdbId).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(artworkUrl))
                {
                    game.LibraryHeroUrl = artworkUrl;
                    Debug.WriteLine($"[IGDB] Artwork set: {artworkUrl}");
                }
                else
                {
                    Debug.WriteLine($"[IGDB] No artwork found for igdbId={igdbId}");
                }
            }

            Debug.WriteLine($"[IGDB] ── PopulateFromIgdbAsync END igdbId={igdbId} ──");
        }

        public async Task<bool> PopulateTaxonomyFromIgdbAsync(Game game)
        {
            if (game == null || !game.IgdbId.HasValue)
            {
                return false;
            }

            JsonElement? result = await FetchGameAsync(game.IgdbId.Value).ConfigureAwait(false);
            if (result is not JsonElement root || root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            ApplyTaxonomy(game, root);
            return true;
        }

        private Task<JsonElement?> FetchGameAsync(int igdbId) => FetchFirstAsync(GameDetails, igdbId);

        /// <summary>The rows about the id, none when IGDB could not be asked.</summary>
        private async Task<IReadOnlyList<JsonElement>> FetchAsync(IgdbQuestion question, int id)
        {
            try
            {
                return await _igdb.AskAsync(question, id).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[IGDB] {question.Endpoint} for id={id} could not be fetched: {ex.Message}");
                return [];
            }
        }

        private async Task<JsonElement?> FetchFirstAsync(IgdbQuestion question, int id)
        {
            var rows = await FetchAsync(question, id).ConfigureAwait(false);
            return rows.Count > 0 ? rows[0] : null;
        }

        private async Task<string?> FindBackgroundAsync(int igdbId)
        {
            var artworks = await FetchAsync(Background, igdbId).ConfigureAwait(false);
            string? imageId = artworks
                .OrderByDescending(row => TryGetInt(row, "width") > TryGetInt(row, "height"))
                .ThenBy(row => Array.IndexOf(BackgroundKinds, TryGetInt(row, "artwork_type") ?? 0))
                .Select(row => GetString(row, "image_id"))
                .FirstOrDefault(id => !string.IsNullOrWhiteSpace(id));
            return imageId == null ? null : BuildImageUrl(imageId, "t_1080p");
        }

        /// <summary>
        /// The game's icon, which IGDB keeps as an artwork of its own kind. Few games have one.
        /// The URL asks for png so a transparent icon stays transparent; t_thumb_2x is 180 px.
        /// </summary>
        public async Task<IgdbIconLookup> FindIconUrlAsync(int igdbId)
        {
            try
            {
                var rows = await _igdb.AskAsync(Icon, igdbId).ConfigureAwait(false);
                string? imageId = rows.Count > 0 ? GetString(rows[0], "image_id") : null;
                return new IgdbIconLookup(
                    string.IsNullOrWhiteSpace(imageId) ? null : $"https://images.igdb.com/igdb/image/upload/t_thumb_2x/{imageId}.png",
                    LookupFailed: false);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[IGDB] icon for id={igdbId} could not be looked up: {ex.Message}");
                return new IgdbIconLookup(null, LookupFailed: true);
            }
        }

        public sealed record IgdbIconLookup(string? Url, bool LookupFailed);

        private void ApplyGameDetails(Game game, JsonElement? element)
        {
            if (element is not JsonElement root || root.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            // Slug + URL
            string? slug = GetString(root, "slug");
            string? igdbUrl = GetString(root, "url");

            if (!string.IsNullOrWhiteSpace(igdbUrl))
            {
                game.IgdbUrl = igdbUrl;
            }
            else if (!string.IsNullOrWhiteSpace(slug))
            {
                game.IgdbUrl = $"https://www.igdb.com/games/{slug}";
            }

            // Release date: earliest across all platform dates + first_release_date
            {
                long? earliest = null;

                if (root.TryGetProperty("first_release_date", out var frdNode) && frdNode.TryGetInt64(out long frdSecs))
                    earliest = frdSecs;

                if (root.TryGetProperty("release_dates", out var rdArray) && rdArray.ValueKind == JsonValueKind.Array)
                {
                    foreach (var rd in rdArray.EnumerateArray())
                    {
                        if (rd.TryGetProperty("date", out var dateNode) && dateNode.TryGetInt64(out long dateSecs) && dateSecs > 0)
                        {
                            if (earliest == null || dateSecs < earliest)
                                earliest = dateSecs;
                        }
                    }
                }

                if (earliest.HasValue)
                {
                    game.ReleaseDate = DateTimeOffset.FromUnixTimeSeconds(earliest.Value).UtcDateTime;
                }
            }

            // Summary → Description (Steam owns this if already set)
            string? summary = GetString(root, "summary") ?? GetString(root, "storyline");
            if (!string.IsNullOrWhiteSpace(summary) && ShouldOverwrite(game.Description, game.SteamID))
            {
                game.Description = TruncateWithEllipsis(summary, 250);
            }

            ApplyTaxonomy(game, root);

            // Platforms
            var platforms = GetNameList(root, "platforms");
            if (platforms.Count > 0 && (game.Platforms == null || game.Platforms.Count == 0 || !game.SteamID.HasValue))
            {
                game.Platforms = platforms;
            }

            // Collection (first entry wins), stored on the same FranchiseName/IgdbFranchiseId fields
            if (root.TryGetProperty("collections", out var collectionsNode) && collectionsNode.ValueKind == JsonValueKind.Array)
            {
                var firstCollection = collectionsNode.EnumerateArray().FirstOrDefault();
                if (firstCollection.ValueKind == JsonValueKind.Object)
                {
                    game.FranchiseName = GetString(firstCollection, "name");
                    game.IgdbFranchiseId = TryGetInt(firstCollection, "id");
                }
            }

            // Developer / Publisher
            if (root.TryGetProperty("involved_companies", out var companies) && companies.ValueKind == JsonValueKind.Array)
            {
                string? dev = null;
                string? pub = null;
                foreach (var c in companies.EnumerateArray())
                {
                    string? cname = c.TryGetProperty("company", out var co) && co.ValueKind == JsonValueKind.Object
                        ? GetString(co, "name")
                        : null;
                    if (string.IsNullOrWhiteSpace(cname)) continue;

                    bool isDev = c.TryGetProperty("developer", out var dp) && dp.ValueKind == JsonValueKind.True;
                    bool isPub = c.TryGetProperty("publisher", out var pp) && pp.ValueKind == JsonValueKind.True;

                    if (isDev && dev == null) dev = cname;
                    if (isPub && pub == null) pub = cname;
                }

                if (!string.IsNullOrWhiteSpace(dev) && ShouldOverwrite(game.Developer, game.SteamID))
                {
                    game.Developer = dev;
                }
                if (!string.IsNullOrWhiteSpace(pub) && ShouldOverwrite(game.Publisher, game.SteamID))
                {
                    game.Publisher = pub;
                }
            }

            if (ShouldOverwrite(game.OfficialWebsiteUrl, game.SteamID) &&
                root.TryGetProperty("websites", out var websites) && websites.ValueKind == JsonValueKind.Array)
            {
                foreach (var website in websites.EnumerateArray())
                {
                    string? type = website.TryGetProperty("type", out var typeNode) && typeNode.ValueKind == JsonValueKind.Object
                        ? GetString(typeNode, "type")
                        : null;
                    string? url = GetString(website, "url");
                    if (type?.Equals("Official Website", StringComparison.OrdinalIgnoreCase) == true && !string.IsNullOrWhiteSpace(url))
                    {
                        game.OfficialWebsiteUrl = url;
                        break;
                    }
                }
            }

            if (ShouldOverwrite(game.AgeRating, game.SteamID) &&
                root.TryGetProperty("age_ratings", out var ageRatings) && ageRatings.ValueKind == JsonValueKind.Array)
            {
                string? selected = null;
                int selectedRank = int.MaxValue;
                foreach (var ageRating in ageRatings.EnumerateArray())
                {
                    string? organization = ageRating.TryGetProperty("organization", out var organizationNode) && organizationNode.ValueKind == JsonValueKind.Object
                        ? GetString(organizationNode, "name")
                        : null;
                    string? rating = ageRating.TryGetProperty("rating_category", out var ratingNode) && ratingNode.ValueKind == JsonValueKind.Object
                        ? GetString(ratingNode, "rating")
                        : null;
                    int rank = organization?.ToUpperInvariant() switch
                    {
                        "ESRB" => 0,
                        "PEGI" => 1,
                        _ => int.MaxValue
                    };

                    if (rank < selectedRank && !string.IsNullOrWhiteSpace(rating))
                    {
                        selected = $"{organization} {rating}";
                        selectedRank = rank;
                    }
                }

                if (selected != null)
                {
                    game.AgeRating = selected;
                }
            }

            // Media: videos (YouTube) + screenshots, only if Steam didn't supply any
            if (game.Media == null || game.Media.Count == 0)
            {
                var media = new List<string>();
                if (root.TryGetProperty("videos", out var videosNode) && videosNode.ValueKind == JsonValueKind.Array)
                {
                    foreach (var v in videosNode.EnumerateArray())
                    {
                        string? vid = GetString(v, "video_id");
                        if (!string.IsNullOrWhiteSpace(vid))
                        {
                            media.Add($"https://www.youtube.com/watch?v={vid}");
                        }
                    }
                }
                if (root.TryGetProperty("screenshots", out var shotsNode) && shotsNode.ValueKind == JsonValueKind.Array)
                {
                    foreach (var s in shotsNode.EnumerateArray())
                    {
                        string? imageId = GetString(s, "image_id");
                        if (!string.IsNullOrWhiteSpace(imageId))
                        {
                            media.Add(BuildImageUrl(imageId, "t_1080p"));
                        }
                    }
                }
                if (media.Count > 0)
                {
                    game.Media = media;
                }
            }
        }

        private static void ApplyTimeToBeat(Game game, JsonElement? element)
        {
            if (element is not JsonElement root || root.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            int? normally = TryGetInt(root, "normally");
            int? completely = TryGetInt(root, "completely");

            // Only fill in values not already provided by HLTB
            if (!game.TimeToCompleteMainStory.HasValue && normally.HasValue && normally.Value > 0)
            {
                game.TimeToCompleteMainStory = normally.Value;
            }
            if (!game.TimeToCompleteCompletionist.HasValue && completely.HasValue && completely.Value > 0)
            {
                game.TimeToCompleteCompletionist = completely.Value;
            }
        }

        private async Task ApplyVersionMetadataAsync(Game game, JsonElement? element)
        {
            if (element is not JsonElement root || root.ValueKind != JsonValueKind.Object)
            {
                Debug.WriteLine("[IGDB] ApplyVersionMetadataAsync: no element, skipping");
                return;
            }

            // game_type is a relation object: { "type": "Remaster" }.
            string? gameTypeStr = null;
            if (root.TryGetProperty("game_type", out var gameTypeNode) && gameTypeNode.ValueKind == JsonValueKind.Object)
            {
                gameTypeStr = NormalizeGameType(GetString(gameTypeNode, "type"));
                Debug.WriteLine($"[IGDB] ApplyVersionMetadataAsync: game_type.type='{gameTypeStr}'");
            }
            else
            {
                Debug.WriteLine($"[IGDB] ApplyVersionMetadataAsync: game_type absent or not object (kind={gameTypeNode.ValueKind})");
            }

            game.IgdbCategory = MapGameTypeToCategory(gameTypeStr);
            game.IgdbCategoryName = FormatGameTypeName(gameTypeStr);

            bool isRemakeOrRemaster = gameTypeStr == "remake" || gameTypeStr == "remaster";
            Debug.WriteLine($"[IGDB] ApplyVersionMetadataAsync: isRemakeOrRemaster={isRemakeOrRemaster} category={game.IgdbCategory} categoryName='{game.IgdbCategoryName}'");

            if (!isRemakeOrRemaster)
            {
                game.OriginalReleaseDate = null;
                game.OriginalGameName = null;
                game.IgdbVersionParentId = null;
                return;
            }

            // version_parent comes back as expanded object, plain int, JSON null, or absent
            bool parentPresent = root.TryGetProperty("version_parent", out var parentNode);
            Debug.WriteLine($"[IGDB] ApplyVersionMetadataAsync: version_parent present={parentPresent} kind={parentNode.ValueKind}");

            if (parentPresent && parentNode.ValueKind == JsonValueKind.Object)
            {
                game.IgdbVersionParentId = TryGetInt(parentNode, "id");
                string? parentName = GetString(parentNode, "name");
                DateTime? parentDate = TryGetUnixDate(parentNode, "first_release_date");
                if (parentName != null) game.OriginalGameName = parentName;
                if (parentDate.HasValue) game.OriginalReleaseDate = parentDate;
                Debug.WriteLine($"[IGDB] ApplyVersionMetadataAsync: version_parent inline → name='{parentName}' date={parentDate:yyyy-MM-dd} parentId={game.IgdbVersionParentId}");
            }
            else if (parentPresent && parentNode.ValueKind == JsonValueKind.Number && parentNode.TryGetInt32(out int parentId))
            {
                game.IgdbVersionParentId = parentId;
                Debug.WriteLine($"[IGDB] ApplyVersionMetadataAsync: version_parent is plain int={parentId}, fetching separately");
                await FetchAndApplyVersionParentAsync(game, parentId).ConfigureAwait(false);
            }
            else if (root.TryGetProperty("parent_game", out var pgNode) && pgNode.ValueKind == JsonValueKind.Number && pgNode.TryGetInt32(out int parentGameId))
            {
                game.IgdbVersionParentId = parentGameId;
                Debug.WriteLine($"[IGDB] ApplyVersionMetadataAsync: parent_game={parentGameId}, fetching");
                await FetchAndApplyVersionParentAsync(game, parentGameId).ConfigureAwait(false);
            }
            else
            {
                Debug.WriteLine($"[IGDB] ApplyVersionMetadataAsync: no version_parent, no parent_game, trying name fallback");
                string? igdbName = GetString(root, "name");
                if (!string.IsNullOrWhiteSpace(igdbName))
                {
                    await FetchParentByNameFallbackAsync(game, igdbName).ConfigureAwait(false);
                }
                else
                {
                    Debug.WriteLine("[IGDB] ApplyVersionMetadataAsync: no IGDB name to strip, giving up");
                }
            }
        }

        private async Task FetchParentByNameFallbackAsync(Game game, string igdbName)
        {
            string stripped = StripRemasterSuffix(igdbName);
            if (string.IsNullOrWhiteSpace(stripped) || stripped.Equals(igdbName, StringComparison.OrdinalIgnoreCase))
                return;

            await ApplyParentAsync(game, _igdb.AskAsync(ParentByName, stripped)).ConfigureAwait(false);
        }

        private static string StripRemasterSuffix(string name)
        {
            // Longer/more specific patterns first to avoid partial matches
            string[] suffixes =
            {
                ": HD Remaster", ": Remastered Edition", ": Remastered", ": Remaster",
                ": Remake", ": HD Edition", ": HD",
                " - HD Remaster", " - Remastered Edition", " - Remastered", " - Remaster",
                " - Remake", " - HD Edition", " - HD",
                " HD Remaster", " Remastered Edition", " Remastered", " Remaster",
                " Remake", " HD Edition",
                " Anniversary Edition", " Definitive Edition", " Complete Edition",
                " Director's Cut", " (Remastered)", " (HD)"
            };
            foreach (string suffix in suffixes)
            {
                if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    // The last two are the en dash and the em dash, kept as escapes so the
                    // source stays free of them.
                    return name[..^suffix.Length].Trim(' ', '-', ':', '\u2013', '\u2014');
                }
            }
            return name;
        }

        private Task FetchAndApplyVersionParentAsync(Game game, int parentId) =>
            ApplyParentAsync(game, _igdb.AskAsync(ParentById, parentId));

        private static async Task ApplyParentAsync(Game game, Task<IReadOnlyList<JsonElement>> parents)
        {
            try
            {
                var rows = await parents.ConfigureAwait(false);
                if (rows.Count == 0)
                    return;

                if (GetString(rows[0], "name") is string name) game.OriginalGameName = name;
                if (TryGetUnixDate(rows[0], "first_release_date") is DateTime date) game.OriginalReleaseDate = date;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[IGDB] the original of '{game.Name}' could not be fetched: {ex.Message}");
            }
        }

        private async Task FetchAndStoreFranchiseGamesAsync(Game game, int franchiseId)
        {
            try
            {
                var rows = await _igdb.AskAsync(CollectionGames, franchiseId).ConfigureAwait(false);
                if (rows.Count == 0)
                    return;

                var entries = new List<FranchiseGameRef>();
                foreach (var item in rows.Take(MostCollectionGames))
                {
                    string? entryName = GetString(item, "name");
                    if (string.IsNullOrWhiteSpace(entryName)) continue;

                    int? entryId = TryGetInt(item, "id");
                    if (!entryId.HasValue) continue;

                    DateTime? releaseDate = TryGetUnixDate(item, "first_release_date");

                    int? gameTypeId = null;
                    string? gameTypeStr = null;
                    if (item.TryGetProperty("game_type", out var gtNode))
                    {
                        if (gtNode.ValueKind == JsonValueKind.Object)
                        {
                            gameTypeId = TryGetInt(gtNode, "id");
                            gameTypeStr = NormalizeGameType(GetString(gtNode, "type"));
                        }
                        else if (gtNode.ValueKind == JsonValueKind.Number && gtNode.TryGetInt32(out int gtInt))
                        {
                            gameTypeId = gtInt;
                        }
                    }

                    DateTime? originalDate = null;
                    if (item.TryGetProperty("version_parent", out var vpNode) && vpNode.ValueKind == JsonValueKind.Object)
                        originalDate = TryGetUnixDate(vpNode, "first_release_date");

                    string? coverImageId = null;
                    if (item.TryGetProperty("cover", out var coverNode) && coverNode.ValueKind == JsonValueKind.Object)
                        coverImageId = GetString(coverNode, "image_id");

                    var entryPlatforms = GetNameList(item, "platforms");

                    entries.Add(new FranchiseGameRef(
                        IgdbId: entryId.Value,
                        Name: entryName,
                        ReleaseDate: releaseDate,
                        OriginalReleaseDate: originalDate,
                        CategoryName: FormatGameTypeName(gameTypeStr),
                        CoverUrl: coverImageId != null ? BuildImageUrl(coverImageId, "t_cover_big") : null,
                        IgdbCategory: gameTypeId ?? MapGameTypeToCategory(gameTypeStr),
                        Platforms: entryPlatforms.Count > 0 ? entryPlatforms : null
                    ));
                }

                game.FranchiseGames = entries.Count > 0 ? entries : null;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[IGDB] the games of collection {franchiseId} could not be fetched: {ex.Message}");
            }
        }

        private static string BuildImageUrl(string imageId, string size)
            => $"https://images.igdb.com/igdb/image/upload/{size}/{imageId}.jpg";

        private static string? GetString(JsonElement element, string property)
        {
            if (element.TryGetProperty(property, out var prop) && prop.ValueKind == JsonValueKind.String)
            {
                return prop.GetString();
            }
            return null;
        }

        private static int? TryGetInt(JsonElement element, string property)
        {
            if (element.TryGetProperty(property, out var prop))
            {
                if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var val))
                {
                    return val;
                }
                if (prop.ValueKind == JsonValueKind.String && int.TryParse(prop.GetString(), out var parsed))
                {
                    return parsed;
                }
            }
            return null;
        }

        private static DateTime? TryGetUnixDate(JsonElement element, string property)
        {
            if (element.TryGetProperty(property, out var prop) &&
                prop.ValueKind == JsonValueKind.Number &&
                prop.TryGetInt64(out long seconds) &&
                seconds > 0)
            {
                return DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
            }

            return null;
        }

        private static bool ReleaseYearMatches(IReadOnlySet<int>? allowedReleaseYears, IReadOnlySet<int> candidateYears)
        {
            if (allowedReleaseYears is null || allowedReleaseYears.Count == 0)
            {
                return true;
            }

            if (candidateYears.Count == 0)
            {
                return false;
            }

            return candidateYears.Any(cy => allowedReleaseYears.Any(ay => Math.Abs(cy - ay) <= 1));
        }

        private static string FormatYears(IReadOnlySet<int>? years)
        {
            if (years is null || years.Count == 0)
            {
                return "?";
            }

            return string.Join("/", years.Order());
        }

        private static string? FormatGameTypeName(string? gameType)
        {
            string? normalized = NormalizeGameType(gameType);
            return normalized switch
            {
                "main_game" => "Main Game",
                "dlc_addon" => "DLC/Add-on",
                "expansion" => "Expansion",
                "bundle" => "Bundle",
                "standalone_expansion" => "Standalone Expansion",
                "mod" => "Mod",
                "episode" => "Episode",
                "season" => "Season",
                "remake" => "Remake",
                "remaster" => "Remaster",
                "expanded_game" => "Expanded Game",
                "port" => "Port",
                "fork" => "Fork",
                "pack" => "Pack",
                "update" => "Update",
                _ => gameType
            };
        }

        private static int? MapGameTypeToCategory(string? gameType) => NormalizeGameType(gameType) switch
        {
            "main_game" => 0,
            "dlc_addon" => 1,
            "expansion" => 2,
            "bundle" => 3,
            "standalone_expansion" => 4,
            "mod" => 5,
            "episode" => 6,
            "season" => 7,
            "remake" => 8,
            "remaster" => 9,
            "expanded_game" => 10,
            "port" => 11,
            "fork" => 12,
            "pack" => 13,
            "update" => 14,
            _ => null
        };

        private static void ApplyTaxonomy(Game game, JsonElement root)
        {
            game.Genres = GetNameList(root, "genres");
            game.Themes = GetNameList(root, "themes");
            game.GameModes = GetNameList(root, "game_modes");
        }

        private static List<string> GetNameList(JsonElement root, string arrayProperty)
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (root.TryGetProperty(arrayProperty, out var array) && array.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in array.EnumerateArray())
                {
                    string? name = GetString(item, "name");
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        string normalized = name.Trim();
                        if (seen.Add(normalized))
                        {
                            list.Add(normalized);
                        }
                    }
                }
            }
            return list;
        }

        private static bool ShouldOverwrite(string? existing, int? steamId)
        {
            if (!steamId.HasValue)
            {
                return true;
            }
            return string.IsNullOrWhiteSpace(existing);
        }

        private static bool IsPlaceholder(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return true;
            return url.Contains("placehold.co", StringComparison.OrdinalIgnoreCase);
        }

        private static string TruncateWithEllipsis(string value, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length <= maxLength)
            {
                return value;
            }
            if (maxLength <= 3)
            {
                return new string('.', Math.Max(0, maxLength));
            }
            return value.Substring(0, maxLength).TrimEnd() + "...";
        }
    }
}
