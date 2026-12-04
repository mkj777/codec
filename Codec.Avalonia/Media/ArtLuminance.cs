using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Codec.Media;

/// <summary>
/// Measures how bright two parts of a picture are in one decode: the top band, which the
/// window's caption strip sits on, and the bottom-right corner, which the details gear sits
/// on. The results set how strong the details page's top scrim and corner glow have to be for
/// the icons to stay readable. Sampled once per source, off the UI thread, and cached.
/// </summary>
public static class ArtLuminance
{
    /// <summary>Average luminance (0 to 1) of the top band and of the bottom-right corner.</summary>
    public readonly record struct Regions(double Top, double Corner);

    // The scrim covers about 14 percent of the art band's height, so that is the band sampled.
    private const double BandFraction = 0.14;

    // The glow is about 160 px across on a band roughly 1400 x 540 px, and the art is cropped to
    // the band, so this is an approximation: the right 12 percent and bottom 30 percent.
    private const double CornerWidthFraction = 0.12;
    private const double CornerHeightFraction = 0.30;
    private const int SampleWidth = 64;

    private static readonly ConcurrentDictionary<string, Regions> Cache = new();
    private static readonly ConcurrentDictionary<string, Task<Regions?>> Pending = new();

    /// <summary>Returns the cached luminances immediately, or null when none are known yet.</summary>
    public static Regions? Peek(string? source)
        => !string.IsNullOrWhiteSpace(source) && Cache.TryGetValue(source, out Regions cached)
            ? cached
            : null;

    /// <summary>The measured luminances, or null when the picture could not be read yet.</summary>
    public static Task<Regions?> GetAsync(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
            return Task.FromResult<Regions?>(null);

        if (Cache.TryGetValue(source, out Regions cached))
            return Task.FromResult<Regions?>(cached);

        return Pending.GetOrAdd(source, SampleAsync);
    }

    private static async Task<Regions?> SampleAsync(string source)
    {
        try
        {
            Regions value = await Task.Run(() => Sample(source));
            Cache[source] = value;
            return value;
        }
        catch
        {
            // Not cached: artwork that is still downloading is measured again next time.
            return null;
        }
        finally
        {
            Pending.TryRemove(source, out _);
        }
    }

    private static Regions Sample(string source)
    {
        using Stream stream = ArtColorService.OpenStream(source);
        using Bitmap small = Bitmap.DecodeToWidth(stream, SampleWidth, BitmapInterpolationMode.LowQuality);

        PixelSize size = small.PixelSize;
        if (size.Width <= 0 || size.Height <= 0)
            throw new InvalidDataException("Empty picture.");

        using WriteableBitmap target = new(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        byte[] pixels;
        int rowBytes;

        using (ILockedFramebuffer framebuffer = target.Lock())
        {
            small.CopyPixels(framebuffer);
            rowBytes = framebuffer.RowBytes;
            pixels = new byte[rowBytes * size.Height];
            Marshal.Copy(framebuffer.Address, pixels, 0, pixels.Length);
        }

        int rows = Math.Max(1, (int)Math.Round(size.Height * BandFraction));
        int cornerRows = Math.Max(1, (int)Math.Round(size.Height * CornerHeightFraction));
        int cornerColumns = Math.Max(1, (int)Math.Round(size.Width * CornerWidthFraction));

        double top = Average(pixels, rowBytes, 0, size.Width, 0, rows);
        double corner = Average(pixels, rowBytes, size.Width - cornerColumns, size.Width, size.Height - cornerRows, size.Height);
        return new Regions(top, corner);
    }

    private static double Average(byte[] pixels, int rowBytes, int x0, int x1, int y0, int y1)
    {
        double sum = 0;
        for (int y = y0; y < y1; y++)
        {
            int row = y * rowBytes;
            for (int x = x0; x < x1; x++)
            {
                int i = row + (x * 4);
                double alpha = pixels[i + 3] / 255d;
                // Transparent pixels show the canvas, which is the scrim's own colour: dark.
                sum += alpha * ((0.2126 * pixels[i + 2]) + (0.7152 * pixels[i + 1]) + (0.0722 * pixels[i])) / 255d;
            }
        }

        return sum / ((y1 - y0) * (x1 - x0));
    }
}
