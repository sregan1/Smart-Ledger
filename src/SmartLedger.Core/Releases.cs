using System.Text.RegularExpressions;

namespace SmartLedger.Core;

/// <summary>Reads what a release says about itself.  It comes from the internet, so only plain numbers and plain words are kept.</summary>
public static partial class Releases
{
    private const int MostNotes = 12, LongestNote = 240;

    [GeneratedRegex(@"^v?(\d{1,4})\.(\d{1,4})\.(\d{1,4})$")]
    private static partial Regex Tag();
    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex Link();
    [GeneratedRegex(@"<[^>]*>|\*\*|__|`")]
    private static partial Regex Markup();

    /// <summary>Null when it isn't a version of the form 1.2.3.</summary>
    public static Version? Parse(string? tag) => Tag().Match(tag ?? "") is { Success: true } m ? new(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)) : null;

    public static bool IsNewer(string? tag, string current) => Parse(tag) is { } latest && Parse(current) is { } mine && latest > mine;

    /// <summary>The bulleted lines, without their formatting.</summary>
    public static IReadOnlyList<string> Notes(string? body) =>
        [.. (body ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("- ", StringComparison.Ordinal) || l.StartsWith("* ", StringComparison.Ordinal))
            .Select(l => Markup().Replace(Link().Replace(l[2..], "$1"), "").Trim()).Where(l => l != "").Take(MostNotes).Select(l => l.Length > LongestNote ? l[..LongestNote] + "…" : l)];
}
