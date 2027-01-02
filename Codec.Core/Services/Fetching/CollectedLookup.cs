using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Codec.Services.Fetching
{
    /// <summary>
    /// Puts questions about single apps together into few large ones, and asks those one after the other. Whoever asks
    /// while an answer is still on its way is part of the next one.
    /// </summary>
    /// <param name="ask">Null when nobody answered. An app that is missing in the answer is not known.</param>
    internal sealed class CollectedLookup<T>(Func<IReadOnlyList<uint>, Task<IReadOnlyDictionary<uint, T>?>> ask, int most, TimeSpan window)
        where T : class
    {
        private readonly object _gate = new();
        private readonly Dictionary<uint, TaskCompletionSource<(T? Answer, bool Failed)>> _waiting = [];
        private bool _isAsking;

        public Task<(T? Answer, bool Failed)> AskAsync(uint id)
        {
            lock (_gate)
            {
                if (!_waiting.TryGetValue(id, out var question))
                    _waiting[id] = question = new(TaskCreationOptions.RunContinuationsAsynchronously);
                if (!_isAsking)
                {
                    _isAsking = true;
                    _ = Task.Run(AskAllAsync);
                }
                return question.Task;
            }
        }

        private async Task AskAllAsync()
        {
            while (true)
            {
                await Task.Delay(window).ConfigureAwait(false);
                List<KeyValuePair<uint, TaskCompletionSource<(T? Answer, bool Failed)>>> asked;
                lock (_gate)
                {
                    asked = _waiting.Take(most).ToList();
                    if (asked.Count == 0)
                    {
                        _isAsking = false;
                        return;
                    }
                    foreach (var question in asked)
                        _waiting.Remove(question.Key);
                }

                IReadOnlyDictionary<uint, T>? answer = null;
                try
                {
                    answer = await ask(asked.Select(question => question.Key).ToList()).ConfigureAwait(false);
                }
                catch (Exception)
                {
                }
                foreach (var (id, question) in asked)
                    question.SetResult((answer?.GetValueOrDefault(id), answer == null));
            }
        }
    }
}
