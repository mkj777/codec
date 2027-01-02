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
        private long _lastUnanswered = long.MinValue;
        private bool _isShutOut;

        /// <summary>How many questions the store takes right now. After it shut the PC out, a single one tries again.</summary>
        public int Room
        {
            get
            {
                lock (_gate)
                {
                    long now = _clock();
                    Forget(now);
                    return now < _shutUntil ? 0 : _isShutOut ? 1 : most - _asked.Count;
                }
            }
        }

        /// <summary>True when the store shut the PC out and has not answered since.</summary>
        public bool IsShutOut
        {
            get { lock (_gate) return _isShutOut; }
        }

        /// <summary>True when a question stayed open since that moment of <see cref="Environment.TickCount64"/>.</summary>
        public bool LeftOpenSince(long moment)
        {
            lock (_gate)
                return _lastUnanswered >= moment;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri is not { Host: "store.steampowered.com", AbsolutePath: "/api/appdetails" })
                return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

            lock (_gate)
            {
                long now = _clock();
                Forget(now);
                if (now < _shutUntil || _asked.Count >= most)
                {
                    _lastUnanswered = now;
                    return new HttpResponseMessage(HttpStatusCode.TooManyRequests) { RequestMessage = request };
                }
                _asked.Enqueue(now);
            }

            HttpResponseMessage answer = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            lock (_gate)
            {
                if (answer.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                {
                    _lastUnanswered = _clock();
                    _shutUntil = _lastUnanswered + WindowMs;
                    _isShutOut = true;
                }
                else if (_clock() >= _shutUntil)
                {
                    _isShutOut = false;
                }
            }
            return answer;
        }

        private void Forget(long now)
        {
            while (_asked.TryPeek(out long first) && first <= now - WindowMs)
                _asked.Dequeue();
        }
    }
}
