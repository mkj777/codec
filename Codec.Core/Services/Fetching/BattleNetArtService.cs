using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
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
            return await Task.Run(() => assets.CacheFile(folder, name, file.Path, kind switch { "cover" => Narrow, "logo" => Trim, _ => null }), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or ExternalException)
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

    /// <summary>Battle.net's covers are 3:4, those of the library 2:3 like Steam's, so the sides go.</summary>
    private static void Narrow(string source, string destination)
    {
        using var cover = new Bitmap(source);
        int width = Math.Min(cover.Width, cover.Height * 2 / 3);
        using Bitmap cut = cover.Clone(new Rectangle((cover.Width - width) / 2, 0, width, cover.Height), PixelFormat.Format24bppRgb);
        // The format of the source stays, which is what the name of the copy says.
        cut.Save(destination, cover.RawFormat);
    }

    /// <summary>Battle.net's logos stand in the middle of a large empty picture.</summary>
    private static void Trim(string source, string destination)
    {
        using var logo = new Bitmap(source);
        var whole = new Rectangle(0, 0, logo.Width, logo.Height);
        var pixels = new int[logo.Width * logo.Height];
        BitmapData data = logo.LockBits(whole, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        }
        finally
        {
            logo.UnlockBits(data);
        }

        int left = logo.Width, top = logo.Height, right = -1, bottom = -1;
        for (int i = 0; i < pixels.Length; i++)
        {
            if ((uint)pixels[i] >> 24 <= 8)
                continue;
            (int x, int y) = (i % logo.Width, i / logo.Width);
            (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
        }

        using Bitmap cut = logo.Clone(right < 0 ? whole : Rectangle.FromLTRB(left, top, right + 1, bottom + 1), PixelFormat.Format32bppArgb);
        cut.Save(destination, ImageFormat.Png);
    }
}
