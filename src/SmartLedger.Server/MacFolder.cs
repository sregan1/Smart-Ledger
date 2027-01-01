using SmartLedger.Core;

namespace SmartLedger.Server;

/// <summary>The Mac's own window for choosing where backup copies go.</summary>
public static class MacFolder
{
    public const string Question = "POSIX path of (choose folder with prompt \"Choose where to keep copies of your backups, such as a folder in iCloud Drive or on a USB drive.  A folder for them is made inside it.\")";
    private const string Own = "Smart Ledger backups";

    /// <summary>Always its own folder, so the copies don't mix with other things.</summary>
    public static string Within(string chosen)
    {
        var folder = chosen.Length > 1 ? chosen.TrimEnd('/') : chosen;
        return folder.EndsWith("/" + Own, StringComparison.Ordinal) ? folder : $"{folder.TrimEnd('/')}/{Own}";
    }

    /// <summary>Empty when you cancel.</summary>
    public static async Task<string> PickAsync()
    {
        if (!OperatingSystem.IsMacOS()) throw new LedgerException("That window is only for Macs.");
        var (code, text, errors) = await Task.Run(() => MacTools.Run("/usr/bin/osascript", ["-e", "activate", "-e", Question], TimeSpan.FromMinutes(10)));
        if (code == 0) return Within(text.TrimEnd('\r', '\n'));
        // The Mac's number for "the user canceled".
        if (errors.Contains("-128", StringComparison.Ordinal)) return "";
        throw new LedgerException("The folder window couldn't be opened.  Type the folder's name instead.");
    }
}
