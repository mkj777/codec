namespace Codec.Host;

/// <summary>Lets so many work at once, and of those that wait always the one with the lowest rank.</summary>
internal sealed class Turns<TRank>(int places)
{
    // Those that come together are all there before the first of them is chosen.
    private static readonly TimeSpan Gathers = TimeSpan.FromMilliseconds(30);

    private readonly PriorityQueue<TaskCompletionSource, TRank> _waiting = new();
    private readonly object _gate = new();
    private int _free = places;
    private bool _isGathering;

    public Task WaitAsync(TRank rank)
    {
        var turn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            _waiting.Enqueue(turn, rank);
            if (!_isGathering && _free > 0)
            {
                _isGathering = true;
                _ = BeginAsync();
            }
        }
        return turn.Task;
    }

    public void Release()
    {
        lock (_gate)
        {
            _free++;
            if (!_isGathering)
                Serve();
        }
    }

    private async Task BeginAsync()
    {
        await Task.Delay(Gathers).ConfigureAwait(false);
        lock (_gate)
        {
            _isGathering = false;
            Serve();
        }
    }

    private void Serve()
    {
        while (_free > 0 && _waiting.TryDequeue(out TaskCompletionSource? turn, out _))
        {
            _free--;
            turn.SetResult();
        }
    }
}
