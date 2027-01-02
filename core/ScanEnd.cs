using Codec.Services.Importing;

namespace Codec.Host;

/// <summary>
/// Keeps a search the player waits for going until the games they own but have not installed stand on the shelf as well.
/// Those come from the launchers' own lists, after the search of the PC is over.
/// </summary>
internal sealed class ScanEnd
{
    private readonly object _gate = new();
    private bool _isHeld;
    private GameImportStatusSnapshot? _end;

    public void Hold()
    {
        lock (_gate)
            _isHeld = true;
    }

    /// <summary>What to tell about the search. Its end waits, unless the search was stopped.</summary>
    public GameImportStatusSnapshot Tell(GameImportStatusSnapshot status)
    {
        lock (_gate)
        {
            if (!_isHeld || status is not { IsActive: false, Outcome: ScanOutcome.Completed or ScanOutcome.Incomplete })
                return status;
            _end = status;
            return status with { IsActive = true, IsScanning = true };
        }
    }

    /// <summary>Counts the games that arrive meanwhile. Null when no search waits for them.</summary>
    public GameImportStatusSnapshot? Arrive(int left, int added)
    {
        lock (_gate)
        {
            if (_end == null)
                return null;
            _end = _end with { AddedCount = _end.AddedCount + added };
            return _end with { IsActive = true, IsScanning = left == 0, QueuedCount = left };
        }
    }

    /// <summary>The end that waited, or null when there was none.</summary>
    public GameImportStatusSnapshot? Release()
    {
        lock (_gate)
        {
            (GameImportStatusSnapshot? end, _end, _isHeld) = (_end, null, false);
            return end;
        }
    }
}
