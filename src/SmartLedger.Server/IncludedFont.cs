using PdfSharp.Fonts;

namespace SmartLedger.Server;

/// <summary>
/// Liberation Sans, for computers other than Windows PCs.  Its letters are exactly as wide as Arial's, so a PDF
/// breaks its lines in the same places.  Every font name leads here, including the one MigraDoc uses for its own errors.
/// </summary>
internal sealed class IncludedFont : IFontResolver
{
    public FontResolverInfo ResolveTypeface(string familyName, bool isBold, bool isItalic) =>
        new((isBold, isItalic) switch { (true, true) => "BoldItalic", (true, false) => "Bold", (false, true) => "Italic", _ => "Regular" });

    public byte[] GetFont(string faceName)
    {
        using var file = typeof(IncludedFont).Assembly.GetManifestResourceStream($"LiberationSans-{faceName}.ttf") ?? throw new InvalidOperationException($"The {faceName} font is missing.");
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        return bytes;
    }
}
