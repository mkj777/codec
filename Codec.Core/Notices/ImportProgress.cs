using Codec.Services.Importing;

namespace Codec.Notices;

/// <summary>The one line an import notice shows and the share done, or null while that is not known.</summary>
public sealed record ImportActivity(string Text, double? Percent);

/// <summary>
/// Turns the import's counts into one activity and one percentage. The share never moves back
/// while a scan keeps discovering games, and tops out at 99 until the work has ended.
/// </summary>
public sealed class ImportProgress
{
    private double? _percent;

    public ImportActivity Update(GameImportStatusSnapshot snapshot)
    {
        if (!snapshot.IsActive)
        {
            _percent = null;
            return new ImportActivity(string.Empty, null);
        }

        int done = snapshot.AddedCount + snapshot.SkippedCount + snapshot.FailedCount;
        int total = done + snapshot.QueuedCount + snapshot.ProcessingCount;
        if (total <= 0)
            return new ImportActivity(snapshot.IsScanning ? "Looking for games" : "Adding games", _percent);

        _percent = Math.Max(_percent ?? 0d, Math.Min(99d, (double)done / total * 100d));
        return new ImportActivity("Adding games", _percent);
    }
}
