using Codec.Models;
using Codec.Services.Scanning.Scanners;
using static Codec.Services.Fetching.GameAssetService;

namespace Codec.Services.Fetching;

/// <summary>Cover, hero and logo that Epic's catalog names for its games. The launcher keeps the addresses on the disk.</summary>
public sealed class EpicArtService(GameAssetService assets, Func<IReadOnlyList<string>>? catalogs = null)
{
    private readonly SemaphoreSlim _turn = new(1, 1);
    private IReadOnlyDictionary<string, EpicArt> _art = new Dictionary<string, EpicArt>();
    private string? _read;

    /// <summary>Null when Epic names no such picture for this game.</summary>
    /// <param name="kind">"cover", "hero" or "logo".</param>
    public async Task<AssetFetchResult?> FindAsync(Game game, string kind, CancellationToken cancellationToken = default)
    {
        if (!game.IsEpicLaunchTarget || kind == "icon")
            return null;
        IReadOnlyDictionary<string, EpicArt> all = await ReadAsync(cancellationToken).ConfigureAwait(false);
        if (!(game.EpicItemId is { } item && all.TryGetValue(item, out EpicArt? art)) && !all.TryGetValue(game.EpicAppId!, out art))
            return null;

        // Epic's originals are several times as large as what is shown, and its server sizes them.
        var (folder, address, size) = kind switch
        {
            "cover" => ("Capsules", art.Cover, "?resize=1&h=900"),
            "hero" => ("Heroes", art.Hero, "?resize=1&w=1920"),
            _ => ("Logos", art.Logo, string.Empty),
        };
        if (address == null)
            return null;
        AssetFetchResult found = await assets.CacheImageWithOutcomeAsync(folder, $"epic_{game.EpicAppId}_{kind}", address + size, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (found.Path != null)
            MarkAsCurrent(found.Path);
        return found;
    }

    // Read again only when a launcher wrote its catalog anew.
    private async Task<IReadOnlyDictionary<string, EpicArt>> ReadAsync(CancellationToken cancellationToken)
    {
        await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            IReadOnlyList<string> files = catalogs?.Invoke() ?? EpicLauncherFiles.Catalogs();
            string state = string.Join('|', files.Select(file => $"{file}:{File.GetLastWriteTimeUtc(file).Ticks}"));
            if (state != _read)
            {
                _art = await EpicLauncherFiles.ReadArtAsync(files, cancellationToken).ConfigureAwait(false);
                _read = state;
            }
            return _art;
        }
        finally
        {
            _turn.Release();
        }
    }

    // Another picture has another address, so a file that is already here never gets old.
    private static void MarkAsCurrent(string path)
    {
        try
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
