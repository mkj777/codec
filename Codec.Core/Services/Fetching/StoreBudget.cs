using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Codec.Services.Fetching
{
    /// <summary>
    /// Steam's store describes one game per question and shuts out a PC that asks more than about 200 times in five
    /// minutes. Questions beyond that are answered with "too many" here, and never leave the PC.
    /// </summary>
    internal sealed class StoreBudget(HttpMessageHandler network, int most = 180, Func<long>? clock = null) : DelegatingHandler(network)
    {
        internal const int WindowMs = 5 * 60_000;

        private readonly Func<long> _clock = clock ?? (() => Environment.TickCount64);
        private readonly object _gate = new();
        private readonly Queue<long> _asked = new();
        private long _shutUntil = long.MinValue;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri is not { Host: "store.steampowered.com", AbsolutePath: "/api/appdetails" })
                return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

            lock (_gate)
            {
                long now = _clock();
                while (_asked.TryPeek(out long first) && first <= now - WindowMs)
                    _asked.Dequeue();
                if (now < _shutUntil || _asked.Count >= most)
                    return new HttpResponseMessage(HttpStatusCode.TooManyRequests) { RequestMessage = request };
                _asked.Enqueue(now);
            }

            HttpResponseMessage answer = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (answer.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                lock (_gate)
                    _shutUntil = _clock() + WindowMs;
            }
            return answer;
        }
    }
}
