using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Codec.Models;
using Codec.Services.Storage;
using Codec.Services.Scanning;

namespace Codec.Services.Fetching
{
    public class SteamDetailsService
    {
        private static readonly Regex HtmlTagRegex = new("<[^>]+>", RegexOptions.Compiled);
        private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);
        private static readonly Regex NegativeControllerRecommendationRegex = new(
            @"\b(?:controller|gamepad)\b.{0,32}\bnot\s+recommended\b",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly Regex ControllerFirstRecommendationRegex = new(
            @"\b(?:controller|gamepad)\b.{0,32}\b(?:recommended|preferred)\b",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly Regex RecommendationFirstControllerRegex = new(
            @"\b(?:recommended|preferred)\b.{0,32}\b(?:controller|gamepad)\b",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private static readonly Regex BestWithControllerRegex = new(
            @"\bbest\s+(?:played|experienced)\s+with\s+(?:a\s+)?(?:controller|gamepad)\b",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        private readonly HttpClient _http;
        private readonly MetadataCache _cache;
        private readonly ISteamAssetSource _pictures;
        private readonly SteamStoreService _store;
        private readonly ScanResourceLimiter? _resourceLimiter;

        public SteamDetailsService(MetadataCache cache, SteamKitService steamKit, ScanResourceLimiter? resourceLimiter = null, SteamStoreService? store = null)
            : this(cache, (ISteamAssetSource)steamKit, resourceLimiter, store)
        {
        }

        /// <param name="httpHandler">Stands in for the network in tests.</param>
        internal SteamDetailsService(MetadataCache cache, ISteamAssetSource pictures, ScanResourceLimiter? resourceLimiter = null, SteamStoreService? store = null, HttpMessageHandler? httpHandler = null)
        {
            _http = Connections.Open(httpHandler);
            _cache = cache;
            _pictures = pictures;
            _resourceLimiter = resourceLimiter;
            _store = store ?? new SteamStoreService(resourceLimiter);
        }

        private async Task<string?> ResolveAssetUrlAsync(string primaryUrl, string fallbackUrl)
        {
            async Task<bool> IsReachableAsync(string url)
            {
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Head, url);
                    using var response = _resourceLimiter is null
                        ? await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false)
                        : await _resourceLimiter.RunNetworkAsync(ct => _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)).ConfigureAwait(false);
                    if (response.IsSuccessStatusCode)
                    {
                        return true;
                    }

                    // Some CDN paths return a 404 HTML body with a 200 OK. Detect simple HTML 404 content.
                    if ((int)response.StatusCode == 404)
                    {
                        return false;
                    }

                    // Fallback: try a lightweight GET to validate actual body is not an HTML 404.
                    using var getResponse = _resourceLimiter is null
                        ? await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false)
                        : await _resourceLimiter.RunNetworkAsync(ct => _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct)).ConfigureAwait(false);
                    if (!getResponse.IsSuccessStatusCode)
                    {
                        return false;
                    }

                    if (getResponse.Content.Headers.ContentType?.MediaType?.Contains("html", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        return false;
                    }

                    return true;
                }
                catch
                {
                    return false;
                }
            }

            if (await IsReachableAsync(primaryUrl).ConfigureAwait(false))
            {
                return primaryUrl;
            }

            if (await IsReachableAsync(fallbackUrl).ConfigureAwait(false))
            {
                return fallbackUrl;
            }

            return null;
        }

        /// <summary>False when Steam could not be asked for the details, so that they are asked for again.</summary>
        public async Task<bool> PopulateFromSteamAsync(Game game)
        {
            int? steamMetadataId = game.EffectiveSteamMetadataAppId;
            if (!steamMetadataId.HasValue)
            {
                return true;
            }

            int steamId = steamMetadataId.Value;
            Task<bool> pictures = PopulatePicturesAsync(game, steamId);
            (SteamStoreItem? item, _) = await _store.LookupAsync(steamId).ConfigureAwait(false);
            item?.DescribeTo(game);
            bool isDescribed = item?.Description != null;
            // One question for one game, of which the store takes few. It knows a little more than the answer for many.
            if (!isDescribed || game.IsInstalled)
            {
                isDescribed = await PopulateDetailsAsync(game, steamId).ConfigureAwait(false);
            }

            item?.ApplyTo(game);
            return await pictures.ConfigureAwait(false) && isDescribed;
        }

        /// <summary>Hero and logo. Steam answers for many games at once here.</summary>
        private async Task<bool> PopulatePicturesAsync(Game game, int steamId)
        {
            (SteamLibraryAssets? pictures, bool lookupFailed) = await _pictures.LookupLibraryAssetsAsync((uint)steamId).ConfigureAwait(false);

            string old = $"https://cdn.akamai.steamstatic.com/steam/apps/{steamId}";
            game.LibraryHeroUrl = !string.IsNullOrEmpty(pictures?.HeroUrl)
                ? pictures.HeroUrl
                : ChooseAssetUrl(await ResolveAssetUrlAsync($"{old}/library_hero.jpg", $"{old}/library_hero_2x.jpg").ConfigureAwait(false), game.LibraryHeroUrl, $"{old}/library_hero.jpg");
            game.LibraryLogoUrl = !string.IsNullOrEmpty(pictures?.LogoUrl)
                ? pictures.LogoUrl
                : ChooseAssetUrl(await ResolveAssetUrlAsync($"{old}/logo.png", $"{old}/logo_2x.png").ConfigureAwait(false), game.LibraryLogoUrl, $"{old}/logo.png");
            return !lookupFailed;
        }

        private async Task<bool> PopulateDetailsAsync(Game game, int steamId)
        {
            void AddRating(JsonElement root, string key, string label, List<string> ratingList)
            {
                if (root.TryGetProperty(key, out var r) && r.ValueKind == JsonValueKind.Object)
                {
                    if (r.TryGetProperty("rating", out var ratingVal) && ratingVal.ValueKind == JsonValueKind.String)
                    {
                        var val = ratingVal.GetString();
                        if (!string.IsNullOrWhiteSpace(val))
                        {
                            if (label.Equals("ESRB", StringComparison.OrdinalIgnoreCase))
                            {
                                ratingList.Add(MapEsrbRating(val));
                            }
                            else
                            {
                                ratingList.Add($"{label} {val}");
                            }
                        }
                    }
                }
            }

            try
            {
                var url = $"https://store.steampowered.com/api/appdetails?appids={steamId}&l=english";
                var json = await _cache.GetOrFetchAsync("steam", url, TimeSpan.FromDays(1));
                using var doc = JsonDocument.Parse(json);

                // A store that is too busy answers with "null".
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    _cache.Forget("steam", url);
                    return false;
                }

                if (!doc.RootElement.TryGetProperty(steamId.ToString(), out var appNode))
                {
                    return true;
                }

                if (appNode.TryGetProperty("success", out var successNode) && successNode.ValueKind == JsonValueKind.False)
                {
                    return true;
                }

                if (!appNode.TryGetProperty("data", out var data))
                {
                    return true;
                }

                // Description
                if (data.TryGetProperty("short_description", out var desc) && desc.ValueKind == JsonValueKind.String)
                {
                    game.Description = desc.GetString();
                }

                // Publisher / Developer
                if (data.TryGetProperty("publishers", out var pubs) && pubs.ValueKind == JsonValueKind.Array)
                {
                    game.Publisher = pubs.EnumerateArray().Select(e => e.GetString()).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? game.Publisher;
                }
                if (data.TryGetProperty("developers", out var devs) && devs.ValueKind == JsonValueKind.Array)
                {
                    game.Developer = devs.EnumerateArray().Select(e => e.GetString()).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? game.Developer;
                }

                // Genres
                if (data.TryGetProperty("genres", out var genresNode) && genresNode.ValueKind == JsonValueKind.Array)
                {
                    var genres = genresNode.EnumerateArray()
                        .Select(g => g.TryGetProperty("description", out var descNode) ? descNode.GetString() : null)
                        .Where(s => !string.IsNullOrWhiteSpace(s))
                        .Select(s => s!)
                        .ToList();
                    if (genres.Count > 0) game.Genres = genres;
                }

                // Categories (disabled per request)

                var controllerMetadata = ParseControllerMetadata(data);
                game.ControllerSupport = controllerMetadata.Support;
                game.IsControllerRecommended = controllerMetadata.IsRecommended;

                // Release date fallback: only set when missing (RAWG preferred)
                if (!game.ReleaseDate.HasValue && data.TryGetProperty("release_date", out var releaseNode) && releaseNode.ValueKind == JsonValueKind.Object)
                {
                    bool comingSoon = releaseNode.TryGetProperty("coming_soon", out var soonNode) && soonNode.ValueKind == JsonValueKind.True;
                    if (!comingSoon && releaseNode.TryGetProperty("date", out var dateNode) && dateNode.ValueKind == JsonValueKind.String)
                    {
                        var dateText = dateNode.GetString();
                        if (!string.IsNullOrWhiteSpace(dateText) && DateTime.TryParse(dateText, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var parsed))
                        {
                            game.ReleaseDate = parsed;
                        }
                    }
                }

                // Age rating
                var ratings = new List<string>();
                if (data.TryGetProperty("ratings", out var ratingsNode) && ratingsNode.ValueKind == JsonValueKind.Object)
                {
                    AddRating(ratingsNode, "esrb", "ESRB", ratings);
                    AddRating(ratingsNode, "pegi", "PEGI", ratings);
                    AddRating(ratingsNode, "usk", "USK", ratings);
                }
                if (ratings.Count > 0)
                {
                    game.AgeRating = string.Join(", ", ratings);
                }

                // Media (screenshots + movies)
                var media = new List<string>();
                if (data.TryGetProperty("screenshots", out var shotsNode) && shotsNode.ValueKind == JsonValueKind.Array)
                {
                    foreach (var shot in shotsNode.EnumerateArray())
                    {
                        if (shot.TryGetProperty("path_full", out var full) && full.ValueKind == JsonValueKind.String)
                        {
                            media.Add(full.GetString()!);
                        }
                    }
                }
                if (data.TryGetProperty("movies", out var moviesNode) && moviesNode.ValueKind == JsonValueKind.Array)
                {
                    foreach (var movie in moviesNode.EnumerateArray())
                    {
                        // Prefer mp4 480p; fallback to dash_av1 if mp4 missing
                        if (movie.TryGetProperty("mp4", out var mp4Obj) && mp4Obj.ValueKind == JsonValueKind.Object)
                        {
                            if (mp4Obj.TryGetProperty("480", out var mp4Url) && mp4Url.ValueKind == JsonValueKind.String)
                            {
                                media.Add(mp4Url.GetString()!);
                                continue;
                            }
                        }

                        if (movie.TryGetProperty("dash_av1", out var dash) && dash.ValueKind == JsonValueKind.String)
                        {
                            media.Add(dash.GetString()!);
                        }
                    }
                }
                if (media.Count > 0)
                {
                    game.Media = media;
                }

                // Links
                if (data.TryGetProperty("website", out var site) && site.ValueKind == JsonValueKind.String)
                {
                    game.OfficialWebsiteUrl = site.GetString();
                }
                game.SteamPageUrl = $"https://store.steampowered.com/app/{steamId}";
            }
            catch (Exception ex) when (IsNoAnswer(ex))
            {
                return false;
            }
            catch
            {
                // Ignore fetch errors; leave existing data
            }

            return true;
        }

        /// <summary>Unreachable, too slow, too busy or broken for the moment.</summary>
        private static bool IsNoAnswer(Exception ex) =>
            ex is OperationCanceledException ||
            ex is HttpRequestException failed &&
            (failed.StatusCode is not { } status || status is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden || (int)status >= 500);

        public async Task<bool> PopulateControllerMetadataAsync(Game game)
        {
            int? steamMetadataId = game.EffectiveSteamMetadataAppId;
            if (!steamMetadataId.HasValue)
            {
                return false;
            }

            try
            {
                int steamId = steamMetadataId.Value;
                string url = $"https://store.steampowered.com/api/appdetails?appids={steamId}&l=english";
                string json = await _cache.GetOrFetchAsync("steam", url, TimeSpan.FromDays(1)).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);

                if (!doc.RootElement.TryGetProperty(steamId.ToString(), out var appNode) ||
                    (appNode.TryGetProperty("success", out var successNode) && successNode.ValueKind == JsonValueKind.False) ||
                    !appNode.TryGetProperty("data", out var data))
                {
                    return false;
                }

                var controllerMetadata = ParseControllerMetadata(data);
                game.ControllerSupport = controllerMetadata.Support;
                game.IsControllerRecommended = controllerMetadata.IsRecommended;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// A probe that failed proves nothing about the URL already stored, so that one stays;
        /// the unchecked primary is only a guess for a game that has nothing yet.
        /// </summary>
        internal static string ChooseAssetUrl(string? resolvedUrl, string? existingUrl, string primaryUrl)
        {
            if (!string.IsNullOrWhiteSpace(resolvedUrl))
            {
                return resolvedUrl;
            }

            return string.IsNullOrWhiteSpace(existingUrl) ? primaryUrl : existingUrl;
        }

        internal static (ControllerSupportLevel Support, bool IsRecommended) ParseControllerMetadata(JsonElement data)
        {
            ControllerSupportLevel support = ControllerSupportLevel.NotListed;

            if (data.TryGetProperty("controller_support", out var supportNode) && supportNode.ValueKind == JsonValueKind.String)
            {
                support = supportNode.GetString()?.Trim().ToLowerInvariant() switch
                {
                    "full" => ControllerSupportLevel.Full,
                    "partial" => ControllerSupportLevel.Partial,
                    _ => support
                };
            }

            if (data.TryGetProperty("categories", out var categoriesNode) && categoriesNode.ValueKind == JsonValueKind.Array)
            {
                foreach (var category in categoriesNode.EnumerateArray())
                {
                    if (!category.TryGetProperty("description", out var descriptionNode) || descriptionNode.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }

                    string description = descriptionNode.GetString() ?? string.Empty;
                    if (description.Equals("Full controller support", StringComparison.OrdinalIgnoreCase))
                    {
                        support = ControllerSupportLevel.Full;
                        break;
                    }

                    if (support != ControllerSupportLevel.Full &&
                        description.Equals("Partial Controller Support", StringComparison.OrdinalIgnoreCase))
                    {
                        support = ControllerSupportLevel.Partial;
                    }
                }
            }

            string requirements = GetWindowsRequirementsText(data);
            bool recommended = !NegativeControllerRecommendationRegex.IsMatch(requirements) &&
                               (ControllerFirstRecommendationRegex.IsMatch(requirements) ||
                                RecommendationFirstControllerRegex.IsMatch(requirements) ||
                                BestWithControllerRegex.IsMatch(requirements));

            return (support, recommended);
        }

        private static string GetWindowsRequirementsText(JsonElement data)
        {
            if (!data.TryGetProperty("pc_requirements", out var requirementsNode) ||
                requirementsNode.ValueKind != JsonValueKind.Object)
            {
                return string.Empty;
            }

            var parts = new List<string>(2);
            foreach (string key in new[] { "minimum", "recommended" })
            {
                if (requirementsNode.TryGetProperty(key, out var valueNode) && valueNode.ValueKind == JsonValueKind.String)
                {
                    parts.Add(valueNode.GetString() ?? string.Empty);
                }
            }

            string decoded = WebUtility.HtmlDecode(HtmlTagRegex.Replace(string.Join(" ", parts), " "));
            return WhitespaceRegex.Replace(decoded, " ").Trim();
        }

        internal static string MapEsrbRating(string rating)
        {
            string normalized = rating.Trim();
            string upper = normalized.ToUpperInvariant();

            return upper switch
            {
                "TEEN" => "ESRB 13+",
                "T" => "ESRB 13+",

                "MATURE" => "ESRB 17+",
                "M" => "ESRB 17+",
                "MATURE 17+" => "ESRB 17+",

                "ADULTS ONLY" => "ESRB 18+",
                "AO" => "ESRB 18+",

                "EVERYONE" => "ESRB Everyone",
                "E" => "ESRB Everyone",

                "EVERYONE 10+" => "ESRB 10+",
                "E10+" => "ESRB 10+",
                "E10" => "ESRB 10+",
                "E 10+" => "ESRB 10+",

                _ => string.IsNullOrWhiteSpace(normalized) ? "Not Rated" : $"ESRB {normalized}"
            };
        }
    }
}
