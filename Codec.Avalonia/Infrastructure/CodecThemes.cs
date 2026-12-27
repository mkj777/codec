using Avalonia;
using Avalonia.Styling;

namespace Codec.Infrastructure;

/// <summary>
/// Codec's designs. A design changes colours only: each one is a file of colour tokens under
/// Styles/Themes, picked through the application's theme variant.
/// </summary>
public static class CodecThemes
{
    public const string CodecName = "Codec";
    public const string ClassicName = "Classic";

    /// <summary>The neutral grey design. Codec itself is the base Dark variant.</summary>
    public static readonly ThemeVariant Classic = new(ClassicName, ThemeVariant.Dark);

    /// <summary>The names offered to the user, in menu order; index 0 is the default.</summary>
    public static readonly string[] Names = { CodecName, ClassicName };

    public static ThemeVariant VariantFor(string? name)
        => string.Equals(name, ClassicName, StringComparison.OrdinalIgnoreCase) ? Classic : ThemeVariant.Dark;

    public static void Apply(string? name)
    {
        if (Application.Current is { } app)
            app.RequestedThemeVariant = VariantFor(name);
    }
}
