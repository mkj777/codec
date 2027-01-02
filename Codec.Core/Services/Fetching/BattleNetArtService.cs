using System.Diagnostics;
using Codec.Models;
using Codec.Services.Scanning.Scanners;

namespace Codec.Services.Fetching;

/// <summary>Cover, logo and icon that Battle.net keeps on the disk for its own games.</summary>
public sealed class BattleNetArtService(GameAssetService assets, Func<string>? catalog = null)
{
    private readonly SemaphoreSlim _turn = new(1, 1);
    private IReadOnlyDictionary<string, BattleNetArt>? _art;

    /// <summary>The copy in the asset cache, or null when Battle.net has no such picture here.</summary>
    /// <param name="kind">"cover", "logo" or "icon".</param>
    public async Task<string?> FindAsync(Game game, string kind, CancellationToken cancellationToken = default)
    {
        if (!game.IsBattleNetLaunchTarget)
            return null;
        BattleNetArt? art = await ReadAsync(game.BattleNetUid!, cancellationToken).ConfigureAwait(false);
        var (folder, file) = kind switch
        {
            "cover" => ("Capsules", art?.Cover),
            "logo" => ("Logos", art?.Logo),
            "icon" => ("Icons", art?.Icon),
            _ => (string.Empty, null),
        };
        if (file == null || !File.Exists(file.Path))
            return null;

        try
        {
            string name = $"battlenet_{game.BattleNetUid}_{kind}_{Path.GetFileName(file.Path)[..12]}{file.Extension}";
            return await Task.Run(() => assets.CacheFile(folder, name, file.Path), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"[Art] Battle.net's picture could not be copied: {ex.Message}");
            return null;
        }
    }

    // The catalog is thousands of files, so it is read again only for a game it did not name.
    private async Task<BattleNetArt?> ReadAsync(string uid, CancellationToken cancellationToken)
    {
        await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_art?.ContainsKey(uid) != true)
            {
                var read = new Dictionary<string, BattleNetArt>(
                    await BattleNetFiles.ReadArtAsync(catalog?.Invoke() ?? BattleNetFiles.Catalog, cancellationToken).ConfigureAwait(false),
                    StringComparer.OrdinalIgnoreCase);
                read.TryAdd(uid, new BattleNetArt(null, null, null));
                foreach (var earlier in _art ?? new Dictionary<string, BattleNetArt>())
                    read.TryAdd(earlier.Key, earlier.Value);
                _art = read;
            }
            return _art.GetValueOrDefault(uid);
        }
        finally
        {
            _turn.Release();
        }
    }
}
