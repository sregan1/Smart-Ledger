namespace SmartLedger.Core;

public static class FileNames
{
    /// <summary>The name without its folders.  It may come from another kind of computer, so both kinds of slash count.</summary>
    public static string Last(string path) => path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
}
