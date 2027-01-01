using System.Globalization;
using System.Text.RegularExpressions;

namespace SmartLedger.Core;

/// <summary>How what you send to customers is laid out.</summary>
public enum DocumentLayout { Classic, Modern, Compact }

public readonly record struct Rgb(byte R, byte G, byte B);

/// <summary>Turns one color you choose into the few a document needs, so words can always be read.</summary>
public static partial class Looks
{
    private static readonly Rgb White = new(255, 255, 255), Dark = new(17, 24, 39);
    /// <summary>The contrast that accessibility rules ask for in ordinary text.</summary>
    public const double Enough = 4.5;

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex Hex();

    /// <summary>A color such as #047857, or blank for plain black and gray.</summary>
    public static string Check(string color)
    {
        color = color.Trim();
        return color == "" ? "" : Hex().IsMatch(color) ? color.ToLowerInvariant() : throw new LedgerException("That isn't a color.  Pick one, or type it like #047857.");
    }

    public static Rgb Parse(string color) => new(byte.Parse(color.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture), byte.Parse(color.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture), byte.Parse(color.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));

    public static double Contrast(Rgb a, Rgb b) { var (x, y) = (Light(a), Light(b)); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }

    /// <summary>The same color, darkened only as far as it must be to read on white paper.</summary>
    public static Rgb Ink(Rgb color)
    {
        for (var share = 0; share <= 100; share += 5) if (Mix(color, new(0, 0, 0), share) is var c && Contrast(c, White) >= Enough) return c;
        return new(0, 0, 0);
    }

    /// <summary>White or near-black, whichever reads better on the color.</summary>
    public static Rgb On(Rgb color) => Contrast(White, color) >= Enough || Contrast(White, color) >= Contrast(Dark, color) ? White : Dark;

    /// <summary>A faint version, for shading behind words.</summary>
    public static Rgb Tint(Rgb color) => Mix(color, White, 90);

    private static Rgb Mix(Rgb a, Rgb b, int percentOfB) => new(Part(a.R, b.R, percentOfB), Part(a.G, b.G, percentOfB), Part(a.B, b.B, percentOfB));
    private static byte Part(byte a, byte b, int percentOfB) => (byte)Math.Round((a * (100 - percentOfB) + b * percentOfB) / 100.0);
    private static double Light(Rgb c) => 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    private static double Channel(byte v) { var x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
}
