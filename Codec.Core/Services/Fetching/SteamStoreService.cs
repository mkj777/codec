using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Codec.Models;
using Codec.Services.Scanning;

namespace Codec.Services.Fetching
{
    public sealed record SteamStoreItem(
        bool IsFree,
        int? PriceCents,
        int? OriginalPriceCents,
        int DiscountPercent,
        int ReviewCount,
        int PercentPositive,
        string? ReviewLabel)
    {
        public string? Name { get; init; }

        /// <summary>False for everything Steam lists beside a game: demos, tools, the sales page of a series.</summary>
        public bool IsGame { get; init; }

        public DateTime? ReleaseDate { get; init; }
        public int? ReleaseYear => ReleaseDate?.Year;
        public string? Description { get; init; }
        public string? Publisher { get; init; }
        public string? Developer { get; init; }
        public string? AgeRating { get; init; }
        public ControllerSupportLevel ControllerSupport { get; init; }

        /// <summary>Screenshots, then trailers.</summary>
        public IReadOnlyList<string>? Media { get; init; }

        /// <summary>Where the store keeps the cover, relative to the app's own folder.</summary>
        public string? CoverPath { get; init; }

        /// <summary>Writes what the store tells about the game itself. What it does not name stays as it was.</summary>
        public void DescribeTo(Game game)
        {
            game.Description = Description ?? game.Description;
            game.Publisher = Publisher ?? game.Publisher;
            game.Developer = Developer ?? game.Developer;
            game.ReleaseDate ??= ReleaseDate;
            game.AgeRating = AgeRating ?? game.AgeRating;
            game.ControllerSupport = ControllerSupport;
            if (Media is { Count: > 0 })
                game.Media = [.. Media];
        }

        /// <summary>Writes price and reviews to the game. What Steam does not name stays as it was.</summary>
        public void ApplyTo(Game game)
        {
            if (IsFree)
            {
                game.Price = "Free";
                game.PriceDiscount = null;
            }
            else if (PriceCents is int price)
            {
                game.Price = FormatPrice(price);
                game.PriceDiscount = DiscountPercent > 0 && OriginalPriceCents is int original
                    ? $" ({DiscountPercent}% off {FormatPrice(original)})"
                    : null;
            }

            if (ReviewCount > 0)
            {
                game.SteamRating = PercentPositive;
                game.SteamReviewSummary = $"{PercentPositive}% {ReviewLabel}".Trim();
                game.SteamReviewTotal = ReviewCount;
            }
        }

        // The price is persisted, so it must not pick up the machine's decimal separator.
        private static string FormatPrice(int cents) =>
            "$" + (cents / 100.0).ToString("0.00", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Asks Steam's store for games: name, cover, description, pictures, price and reviews. One request answers for many
    /// games, so games that are asked for shortly after one another share it.
    /// </summary>
    public sealed class SteamStoreService
    {
        private const string Endpoint = "https://api.steampowered.com/IStoreBrowseService/GetItems/v1/?input_json=";
        private const int MostPerRequest = 50;
        private static readonly TimeSpan CollectionWindow = TimeSpan.FromMilliseconds(25);
        private static readonly TimeSpan AnswerLifetime = TimeSpan.FromMinutes(10);

        private readonly HttpClient _http;
        private readonly ScanResourceLimiter? _resourceLimiter;
        private readonly object _gate = new();
        private readonly ConcurrentDictionary<int, (DateTime AskedUtc, SteamStoreItem? Item)> _answers = new();
        private HashSet<int>? _collecting;
        private Task<IReadOnlyDictionary<int, SteamStoreItem>>? _answer;

        public SteamStoreService(ScanResourceLimiter? resourceLimiter = null, HttpClient? http = null)
        {
            _resourceLimiter = resourceLimiter;
            _http = http ?? Connections.Open();
        }

        /// <summary>Null both when the store has no such app and when it could not be asked.</summary>
        public async Task<SteamStoreItem?> GetAsync(int steamId) => (await LookupAsync(steamId).ConfigureAwait(false)).Item;

        /// <summary>Tells "the store has no such app" apart from "the store could not be asked".</summary>
        public async Task<(SteamStoreItem? Item, bool Failed)> LookupAsync(int steamId)
        {
            if (_answers.TryGetValue(steamId, out var known) && DateTime.UtcNow - known.AskedUtc < AnswerLifetime)
            {
                return (known.Item, false);
            }

            Task<IReadOnlyDictionary<int, SteamStoreItem>> answer;
            lock (_gate)
            {
                if (_collecting is null || _collecting.Count >= MostPerRequest)
                {
                    _collecting = [];
                    _answer = CollectAsync(_collecting);
                }

                _collecting.Add(steamId);
                answer = _answer!;
            }

            try
            {
                SteamStoreItem? item = (await answer.ConfigureAwait(false)).GetValueOrDefault(steamId);
                _answers[steamId] = (DateTime.UtcNow, item);
                return (item, false);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                return (null, true);
            }
        }

        /// <summary>
        /// Of the apps listed for one game, the game itself. Others are demos, editions and the
        /// sales pages of its series; the one most players reviewed is the one they mean.
        /// </summary>
        public async Task<int?> PickGameAsync(IReadOnlyList<int> steamIds)
        {
            SteamStoreItem?[] items = await Task.WhenAll(steamIds.Select(GetAsync)).ConfigureAwait(false);
            return steamIds.Zip(items)
                .Where(app => app.Second?.IsGame == true)
                .OrderByDescending(app => app.Second!.ReviewCount)
                .Select(app => (int?)app.First)
                .FirstOrDefault();
        }

        public async Task<IReadOnlyDictionary<int, SteamStoreItem>> GetAsync(IEnumerable<int> steamIds)
        {
            var items = new Dictionary<int, SteamStoreItem>();
            foreach (int[] part in steamIds.Distinct().Chunk(MostPerRequest))
            {
                foreach (var (id, item) in await FetchAsync(part).ConfigureAwait(false))
                {
                    items[id] = item;
                }
            }

            return items;
        }

        private async Task<IReadOnlyDictionary<int, SteamStoreItem>> CollectAsync(HashSet<int> ids)
        {
            await Task.Delay(CollectionWindow).ConfigureAwait(false);
            int[] wanted;
            lock (_gate)
            {
                if (ReferenceEquals(_collecting, ids))
                {
                    _collecting = null;
                }

                wanted = [.. ids];
            }

            return await FetchAsync(wanted).ConfigureAwait(false);
        }

        private async Task<IReadOnlyDictionary<int, SteamStoreItem>> FetchAsync(IReadOnlyCollection<int> ids)
        {
            string games = string.Join(',', ids.Select(id => $"{{\"appid\":{id}}}"));
            string url = Endpoint + Uri.EscapeDataString(
                $"{{\"ids\":[{games}],\"context\":{{\"language\":\"english\",\"country_code\":\"US\"}},\"data_request\":{{\"include_reviews\":true,\"include_assets\":true,\"include_release\":true,\"include_basic_info\":true,\"include_screenshots\":true,\"include_trailers\":true,\"include_ratings\":true}}}}");
            string json = _resourceLimiter is null
                ? await _http.GetStringAsync(url).ConfigureAwait(false)
                : await _resourceLimiter.RunNetworkAsync(ct => _http.GetStringAsync(url, ct)).ConfigureAwait(false);

            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("response", out var response) ||
                !response.TryGetProperty("store_items", out var nodes))
            {
                throw new JsonException("Steam's store answered without items.");
            }

            var items = new Dictionary<int, SteamStoreItem>();
            foreach (var node in nodes.EnumerateArray())
            {
                if (Number(node, "success") == 1 && Number(node, "appid") is int id)
                {
                    items[id] = Read(node);
                }
            }

            return items;
        }

        private static SteamStoreItem Read(JsonElement node)
        {
            node.TryGetProperty("best_purchase_option", out var offer);
            JsonElement reviews = default;
            if (node.TryGetProperty("reviews", out var all))
            {
                all.TryGetProperty("summary_filtered", out reviews);
            }

            node.TryGetProperty("release", out var release);
            node.TryGetProperty("assets", out var assets);
            node.TryGetProperty("basic_info", out var about);
            node.TryGetProperty("game_rating", out var rating);

            return new SteamStoreItem(
                IsFree: node.TryGetProperty("is_free", out var free) && free.ValueKind == JsonValueKind.True,
                PriceCents: Number(offer, "final_price_in_cents"),
                OriginalPriceCents: Number(offer, "original_price_in_cents"),
                DiscountPercent: Number(offer, "discount_pct") ?? 0,
                ReviewCount: Number(reviews, "review_count") ?? 0,
                PercentPositive: Number(reviews, "percent_positive") ?? 0,
                ReviewLabel: Text(reviews, "review_score_label"))
            {
                Name = Text(node, "name")?.Trim(),
                IsGame = Number(node, "type") is null or 0,
                ReleaseDate = Number(release, "original_release_date") is int first and > 0 ? DateTimeOffset.FromUnixTimeSeconds(first).UtcDateTime
                    : Number(release, "steam_release_date") is int released and > 0 ? DateTimeOffset.FromUnixTimeSeconds(released).UtcDateTime
                    : null,
                CoverPath = CoverOf(assets),
                Description = Text(about, "short_description"),
                Publisher = Items(about, "publishers").Select(company => Text(company, "name")).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)),
                Developer = Items(about, "developers").Select(company => Text(company, "name")).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)),
                AgeRating = Number(rating, "agency") == Esrb && Text(rating, "rating") is { Length: > 0 } letter ? SteamDetailsService.MapEsrbRating(letter) : null,
                ControllerSupport = SupportOf(node),
                Media = MediaOf(node)
            };
        }

        private const int Esrb = 1;
        private const int FullControllerSupport = 28;
        private const int PartialControllerSupport = 18;

        private static ControllerSupportLevel SupportOf(JsonElement node)
        {
            node.TryGetProperty("categories", out var categories);
            int[] ids = [.. Items(categories, "controller_categoryids").Where(id => id.ValueKind == JsonValueKind.Number).Select(id => id.GetInt32())];
            return ids.Contains(FullControllerSupport) ? ControllerSupportLevel.Full
                : ids.Contains(PartialControllerSupport) ? ControllerSupportLevel.Partial
                : ControllerSupportLevel.NotListed;
        }

        private static List<string>? MediaOf(JsonElement node)
        {
            node.TryGetProperty("screenshots", out var screenshots);
            node.TryGetProperty("trailers", out var trailers);
            List<string> media =
            [
                .. Items(screenshots, "all_ages_screenshots").Concat(Items(screenshots, "mature_content_screenshots"))
                    .Select(shot => Text(shot, "filename")).OfType<string>().Select(ScreenshotUrl),
                .. Items(trailers, "highlights")
                    .Select(trailer => Items(trailer, "adaptive_trailers").Select(stream => Text(stream, "cdn_path")).FirstOrDefault(path => path?.EndsWith(".mpd", StringComparison.Ordinal) == true))
                    .OfType<string>().Select(path => $"https://video.akamai.steamstatic.com/store_trailers/{path}")
            ];
            return media.Count == 0 ? null : media;
        }

        /// <summary>The store names the picture as it was handed in; the size that its pages show lies beside it.</summary>
        private static string ScreenshotUrl(string file)
        {
            string path = file.Split('?')[0];
            return "https://shared.akamai.steamstatic.com/store_item_assets/" +
                (path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ? $"{path[..^4]}.1920x1080.jpg" : path);
        }

        private static IEnumerable<JsonElement> Items(JsonElement node, string name) =>
            node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray()
                : [];

        /// <summary>For a game without a library cover the store names Steam's own stand-in; its wide picture is the real one.</summary>
        private static string? CoverOf(JsonElement assets)
        {
            string? cover = Text(assets, "library_capsule_2x") ?? Text(assets, "library_capsule");
            return cover == "portrait.png" ? Text(assets, "main_capsule") ?? Text(assets, "header") : cover;
        }

        private static string? Text(JsonElement node, string name) =>
            node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;

        // Steam writes 64-bit numbers as text.
        private static int? Number(JsonElement node, string name)
        {
            if (node.ValueKind != JsonValueKind.Object || !node.TryGetProperty(name, out var value))
            {
                return null;
            }

            return value.ValueKind switch
            {
                JsonValueKind.Number when value.TryGetInt32(out int number) => number,
                JsonValueKind.String when int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) => number,
                _ => null
            };
        }
    }
}
