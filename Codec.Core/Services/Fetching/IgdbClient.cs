using Codec.Services.Scanning;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Codec.Services.Fetching
{
    /// <summary>
    /// A question to IGDB without the value it is about. Questions that differ only in that value
    /// go out as one, and every asker gets the rows that carry its value.
    /// </summary>
    /// <param name="MostValues">How many values one request may ask about, so that the answer fits on a page.</param>
    /// <param name="IsUrgent">Which game it is goes before everything there is to say about it.</param>
    internal abstract record IgdbQuestion(string Endpoint, string Fields, int MostValues, bool IsUrgent)
    {
        public const int PageSize = 500;

        /// <summary>True when IGDB does not take the question together with others.</summary>
        public virtual bool StandsAlone => false;

        public abstract string Body(IReadOnlyList<string> values);

        public abstract bool Concerns(JsonElement row, string value);

        protected static string Quote(string value) =>
            $"\"{value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
    }

    /// <summary>The rows whose key is the value, or whose key lists it.</summary>
    internal sealed record IgdbKeyQuestion(string Endpoint, string Fields, string Key, int MostValues, bool IsUrgent = false)
        : IgdbQuestion(Endpoint, Fields, MostValues, IsUrgent)
    {
        public string? Filter { get; init; }
        public string? Sort { get; init; }
        public bool IsText { get; init; }
        public bool IsList { get; init; }

        public override string Body(IReadOnlyList<string> values)
        {
            string written = string.Join(", ", IsText ? values.Select(Quote) : values);
            string where = values.Count > 1 || IsList ? $"{Key} = ({written})" : $"{Key} = {written}";
            if (Filter != null)
                where += $" & {Filter}";
            string sort = Sort is null ? string.Empty : $" sort {Sort};";
            return $"fields {Fields}; where {where};{sort} limit {PageSize};";
        }

        public override bool Concerns(JsonElement row, string value)
        {
            if (!row.TryGetProperty(Key, out JsonElement key))
                return false;

            return key.ValueKind == JsonValueKind.Array
                ? key.EnumerateArray().Any(entry => Is(entry, value))
                : Is(key, value);
        }

        private static bool Is(JsonElement key, string value) => key.ValueKind switch
        {
            JsonValueKind.String => key.ValueEquals(value),
            JsonValueKind.Number => key.GetRawText() == value,
            JsonValueKind.Object => key.TryGetProperty("id", out JsonElement id) && Is(id, value),
            _ => false
        };
    }

    /// <summary>
    /// The games that bear a title, and those whose short name is made from the same words. IGDB
    /// drops the punctuation from a short name, as Windows does from a folder: a folder "Need for
    /// Speed Rivals" is the game "Need for Speed: Rivals".
    /// </summary>
    internal sealed record IgdbTitleQuestion(string Fields, int MostValues) : IgdbQuestion("games", Fields, MostValues, IsUrgent: true)
    {
        // Games that would share a short name get it numbered: resident-evil, resident-evil--1.
        private const int MostNamesakes = 8;

        public override string Body(IReadOnlyList<string> values)
        {
            string where = string.Join(" | ", values.Select(title => $"name ~ {Quote(title)}"));
            string[] shortNames = values.Select(ShortName)
                .Where(name => name.Length > 0)
                .Distinct()
                .SelectMany(name => Enumerable.Range(0, MostNamesakes).Select(number => number == 0 ? Quote(name) : Quote($"{name}--{number}")))
                .ToArray();
            if (shortNames.Length > 0)
                where += $" | slug = ({string.Join(", ", shortNames)})";
            return $"fields {Fields}; where {where}; limit {PageSize};";
        }

        public override bool Concerns(JsonElement row, string value) =>
            HasTitle(row, value) ||
            (row.TryGetProperty("slug", out JsonElement slug) && slug.ValueKind == JsonValueKind.String &&
             Regex.Replace(slug.GetString()!, @"--\d+$", string.Empty) == ShortName(value));

        public static bool HasTitle(JsonElement row, string title) =>
            row.TryGetProperty("name", out JsonElement name) && name.ValueKind == JsonValueKind.String &&
            string.Equals(name.GetString(), title, StringComparison.OrdinalIgnoreCase);

        private static string ShortName(string title) =>
            Regex.Replace(title.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
    }

    /// <summary>IGDB's own search, for a title no game bears.</summary>
    internal sealed record IgdbSearchQuestion(string Fields) : IgdbQuestion("games", Fields, MostValues: 1, IsUrgent: true)
    {
        public override bool StandsAlone => true;

        public override string Body(IReadOnlyList<string> values) => $"search {Quote(values[0])}; fields {Fields}; limit 10;";

        public override bool Concerns(JsonElement row, string value) => true;
    }

    /// <summary>
    /// Asks IGDB with as few requests as it can. What is asked for within a moment shares a request:
    /// the same question about many games becomes one question, and different ones travel together.
    /// </summary>
    internal sealed class IgdbClient
    {
        private const string ProxyBase = "https://codec-api-proxy.vercel.app/api/igdb/";
        private const int MostQuestionsPerRequest = 10;
        private const int MostRequestsInFlight = 4;
        private const int MostStartsPerSecond = 4;
        private static readonly TimeSpan CollectionWindow = TimeSpan.FromMilliseconds(25);
        private static readonly TimeSpan LongestCollection = TimeSpan.FromMilliseconds(100);
        private static readonly TimeSpan[] RateLimitBackoffs =
        {
            TimeSpan.FromMilliseconds(250),
            TimeSpan.FromMilliseconds(500),
            TimeSpan.FromSeconds(1)
        };

        private readonly HttpClient _http;
        private readonly ScanResourceLimiter? _resourceLimiter;
        private readonly List<PendingQuestion> _pending = new();
        private int _asked;
        private readonly SemaphoreSlim _dispatcherGate = new(1, 1);
        private readonly SemaphoreSlim _inFlight = new(MostRequestsInFlight, MostRequestsInFlight);
        private readonly object _startGate = new();
        private readonly DateTime[] _lastStarts = new DateTime[MostStartsPerSecond];
        private int _oldestStart;

        public IgdbClient(HttpClient http, ScanResourceLimiter? resourceLimiter)
        {
            _http = http ?? throw new ArgumentNullException(nameof(http));
            _resourceLimiter = resourceLimiter;
        }

        public Task<IReadOnlyList<JsonElement>> AskAsync(IgdbQuestion question, int value) =>
            AskAsync(question, value.ToString(System.Globalization.CultureInfo.InvariantCulture));

        /// <summary>The rows that carry the value. Throws when IGDB could not be asked.</summary>
        public async Task<IReadOnlyList<JsonElement>> AskAsync(IgdbQuestion question, string value)
        {
            var pending = new PendingQuestion(question, value);
            lock (_pending)
            {
                _pending.Add(pending);
                _asked++;
            }

            _ = DispatchAsync();
            return await pending.Rows.Task.ConfigureAwait(false);
        }

        private bool HasPending
        {
            get { lock (_pending) return _pending.Count > 0; }
        }

        private int Asked
        {
            get { lock (_pending) return _asked; }
        }

        private async Task DispatchAsync()
        {
            if (!await _dispatcherGate.WaitAsync(0).ConfigureAwait(false))
                return;

            try
            {
                while (HasPending)
                {
                    await CollectAsync().ConfigureAwait(false);
                    await _inFlight.WaitAsync().ConfigureAwait(false);
                    // The batch is taken when its turn to start has come, so it holds everything asked for until then.
                    await WaitForStartAsync(CancellationToken.None).ConfigureAwait(false);
                    _ = SendBatchAsync(TakeBatch());
                }
            }
            finally
            {
                _dispatcherGate.Release();
                if (HasPending)
                    _ = DispatchAsync();
            }
        }

        // Waits until a moment has passed without a new question.
        private async Task CollectAsync()
        {
            long began = Stopwatch.GetTimestamp();
            int asked;
            do
            {
                asked = Asked;
                await Task.Delay(CollectionWindow).ConfigureAwait(false);
            }
            while (asked != Asked && Stopwatch.GetElapsedTime(began) < LongestCollection);
        }

        private List<List<PendingQuestion>> TakeBatch()
        {
            var batch = new List<List<PendingQuestion>>();
            lock (_pending)
            {
                bool urgent = _pending.Any(pending => pending.Question.IsUrgent);
                var questions =
                    from pending in _pending
                    where pending.Question.IsUrgent == urgent
                    group pending by pending.Question into askers
                    orderby askers.Key.StandsAlone
                    from values in askers.Select(asker => asker.Value).Distinct().Chunk(askers.Key.MostValues)
                    select askers.Where(asker => values.Contains(asker.Value)).ToList();
                foreach (List<PendingQuestion> question in questions)
                {
                    if (batch.Count == MostQuestionsPerRequest || (batch.Count > 0 && question[0].Question.StandsAlone))
                        break;

                    batch.Add(question);
                    if (question[0].Question.StandsAlone)
                        break;
                }

                foreach (PendingQuestion taken in batch.SelectMany(group => group))
                    _pending.Remove(taken);
            }

            return batch;
        }

        private async Task SendBatchAsync(List<List<PendingQuestion>> batch)
        {
            try
            {
                if (batch.Count > 0)
                    await AnswerAsync(batch).ConfigureAwait(false);
            }
            finally
            {
                _inFlight.Release();
            }
        }

        private async Task AnswerAsync(IReadOnlyList<List<PendingQuestion>> groups)
        {
            try
            {
                if (groups.Count == 1)
                {
                    JsonElement rows = await SendAsync(groups[0][0].Question.Endpoint, BodyOf(groups[0])).ConfigureAwait(false);
                    await HandOutAsync(groups[0], rows).ConfigureAwait(false);
                    return;
                }

                string body = string.Join("\n", groups.Select((group, index) =>
                    $"query {group[0].Question.Endpoint} \"q{index}\" {{\n{BodyOf(group)}\n}};"));
                JsonElement answer = await SendAsync("multiquery", body).ConfigureAwait(false);
                await Task.WhenAll(groups.Select((group, index) => HandOutAsync(group, ResultOf(answer, $"q{index}")))).ConfigureAwait(false);
            }
            catch (HttpRequestException ex) when (
                ex.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge &&
                (groups.Count > 1 || ValuesOf(groups[0]).Count > 1))
            {
                // One question IGDB does not take must not cost the others their answer.
                await AnswerInPartsAsync(groups).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                foreach (PendingQuestion pending in groups.SelectMany(group => group))
                    pending.Rows.TrySetException(ex);
            }
        }

        private async Task AnswerInPartsAsync(IReadOnlyList<List<PendingQuestion>> groups)
        {
            IEnumerable<List<PendingQuestion>> parts = groups;
            if (groups.Count == 1)
            {
                List<string> values = ValuesOf(groups[0]);
                HashSet<string> first = values.Take(values.Count / 2).ToHashSet();
                parts = groups[0].GroupBy(pending => first.Contains(pending.Value)).Select(half => half.ToList());
            }

            foreach (List<PendingQuestion> part in parts)
            {
                await WaitForStartAsync(CancellationToken.None).ConfigureAwait(false);
                await AnswerAsync([part]).ConfigureAwait(false);
            }
        }

        private async Task HandOutAsync(List<PendingQuestion> group, JsonElement answer)
        {
            if (answer.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException("IGDB did not answer with a list.");

            List<JsonElement> rows = answer.EnumerateArray().Where(row => row.ValueKind == JsonValueKind.Object).ToList();
            bool aboutOne = ValuesOf(group).Count == 1;
            if (!aboutOne && rows.Count >= IgdbQuestion.PageSize)
            {
                await AnswerInPartsAsync([group]).ConfigureAwait(false);
                return;
            }

            foreach (PendingQuestion pending in group)
                pending.Rows.TrySetResult(aboutOne ? rows : rows.Where(row => pending.Question.Concerns(row, pending.Value)).ToList());
        }

        private static string BodyOf(List<PendingQuestion> group) => group[0].Question.Body(ValuesOf(group));

        private static List<string> ValuesOf(List<PendingQuestion> group) => group.Select(pending => pending.Value).Distinct().ToList();

        private static JsonElement ResultOf(JsonElement answer, string name)
        {
            foreach (JsonElement part in answer.EnumerateArray())
            {
                if (part.TryGetProperty("name", out JsonElement partName) && partName.ValueEquals(name) &&
                    part.TryGetProperty("result", out JsonElement result))
                {
                    return result;
                }
            }

            return default;
        }

        /// <summary>IGDB allows four requests within a second: the fifth waits until the first is a second old.</summary>
        private async Task WaitForStartAsync(CancellationToken cancellationToken)
        {
            TimeSpan wait;
            lock (_startGate)
            {
                DateTime now = DateTime.UtcNow;
                DateTime start = _lastStarts[_oldestStart].AddSeconds(1);
                if (start < now)
                    start = now;
                _lastStarts[_oldestStart] = start;
                _oldestStart = (_oldestStart + 1) % _lastStarts.Length;
                wait = start - now;
            }

            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
        }

        private Task<JsonElement> SendAsync(string endpoint, string body)
        {
            async Task<JsonElement> PostAsync(CancellationToken cancellationToken)
            {
                for (int attempt = 0; ; attempt++)
                {
                    if (attempt > 0)
                    {
                        await Task.Delay(RateLimitBackoffs[attempt - 1], cancellationToken).ConfigureAwait(false);
                        await WaitForStartAsync(cancellationToken).ConfigureAwait(false);
                    }

                    using var content = new StringContent(body, Encoding.UTF8, "text/plain");
                    using HttpResponseMessage response = await _http.PostAsync(ProxyBase + endpoint, content, cancellationToken).ConfigureAwait(false);
                    if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt < RateLimitBackoffs.Length)
                    {
                        Debug.WriteLine($"[IGDB] 429; retry {attempt + 1}/{RateLimitBackoffs.Length} in {RateLimitBackoffs[attempt].TotalMilliseconds:0}ms");
                        continue;
                    }

                    byte[] answer = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                    {
                        Debug.WriteLine($"[IGDB] {(int)response.StatusCode} from {endpoint}: {Encoding.UTF8.GetString(answer)}");
                        throw new HttpRequestException(
                            $"IGDB answered {(int)response.StatusCode} ({response.ReasonPhrase}): {Encoding.UTF8.GetString(answer)}", null, response.StatusCode);
                    }

                    using JsonDocument document = JsonDocument.Parse(answer);
                    return document.RootElement.Clone();
                }
            }

            return _resourceLimiter is null
                ? PostAsync(CancellationToken.None)
                : _resourceLimiter.RunNetworkAsync(PostAsync);
        }

        private sealed class PendingQuestion(IgdbQuestion question, string value)
        {
            public IgdbQuestion Question { get; } = question;
            public string Value { get; } = value;
            public TaskCompletionSource<IReadOnlyList<JsonElement>> Rows { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }
}
