using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Tests;

/// <summary>
/// The same books must give the same figures on every computer.  Each report on the practice company is compared with a
/// saved copy, word for word and cent for cent.  When a change to a report is meant, set SMARTLEDGER_FIGURES to "save",
/// run this, and look over what changed in SameEverywhere.txt before keeping it.
/// </summary>
public sealed class SameEverywhereTests
{
    private const string Password = "four quiet words here";
    private static string Saved => Path.Combine(AppContext.BaseDirectory, "SameEverywhere.txt");
    // GitHub's Windows and Mac computers leave backups here for each other.
    private static string? Swap => Environment.GetEnvironmentVariable("SMARTLEDGER_SWAP") is { Length: > 0 } folder ? folder : null;

    private static async Task<string> FiguresAsync(DataPaths paths)
    {
        await using var db = new LedgerDb(new DbContextOptionsBuilder<LedgerDb>().UseSqlite($"Data Source={paths.Books};Pooling=False").Options);
        var reports = new ReportService(db);
        var all = new StringBuilder();
        foreach (var kind in Enum.GetValues<ReportKind>())
            foreach (var (from, to) in new[] { (new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)), (new DateOnly(2027, 1, 1), new DateOnly(2027, 4, 10)) })
                foreach (var cash in new[] { true, false })
                {
                    all.Append($"== {kind}, {from:yyyy-MM-dd} to {to:yyyy-MM-dd}, {(cash ? "cash" : "accrual")}\n");
                    var report = await reports.CreateAsync(kind, new(to, from, cash, Detail: true));
                    all.Append(string.Join(" | ", report.TextColumns.Concat(report.Columns.Select(c => c.Label)))).Append('\n');
                    foreach (var row in report.Rows) all.Append(string.Join(" | ", row.Texts.Concat(row.Values.Select(v => v?.ToString("0.00##", System.Globalization.CultureInfo.InvariantCulture) ?? "-")))).Append('\n');
                }
        var health = await reports.VerifyAsync();
        return all.Append($"== The books balance: {health.Passed}\n").ToString();
    }

    private static async Task<DataPaths> FolderAsync()
    {
        var paths = new DataPaths(Path.Combine(Path.GetTempPath(), "SmartLedger.Tests", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(paths.Root);
        await new BackupService(paths, new BooksGate()).PrepareBooksAsync();
        return paths;
    }

    private static void Done(DataPaths paths)
    {
        using (var connection = new SqliteConnection(DataPaths.ConnectionString(paths.Books))) SqliteConnection.ClearPool(connection);
        Directory.Delete(paths.Root, recursive: true);
    }

    [Fact]
    public async Task Every_report_has_the_same_figures_on_every_computer()
    {
        var paths = await FolderAsync();
        var backups = new BackupService(paths, new BooksGate());
        await new PracticeCompany(paths, backups).StartOverAsync(new(2027, 4, 10));
        var figures = await FiguresAsync(paths);
        if (Environment.GetEnvironmentVariable("SMARTLEDGER_FIGURES") == "save") await File.WriteAllTextAsync(Saved, figures);
        Assert.Equal((await File.ReadAllTextAsync(Saved)).ReplaceLineEndings("\n"), figures);

        if (Swap is { } swap)
        {
            var here = Directory.CreateDirectory(Path.Combine(swap, $"from-{(OperatingSystem.IsWindows() ? "windows" : "mac")}-{System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}".ToLowerInvariant()));
            var made = backups.Create(BackupKind.Manual);
            await backups.CopyAsync(made, here.FullName, null);
            await backups.CopyAsync(made, here.FullName, Password);
        }
        Done(paths);
    }

    [Fact]
    public async Task Backups_from_other_computers_open_with_nothing_changed()
    {
        var found = Swap is { } swap && Directory.Exists(swap) ? Directory.GetFiles(swap, "*.slbackup", SearchOption.AllDirectories) : [];
        Assert.SkipWhen(found.Length == 0, "Only GitHub has backups from other computers.");
        foreach (var file in found)
        {
            var paths = await FolderAsync();
            await new BackupService(paths, new BooksGate()).RestoreAsync(file, "t", file.Contains(".locked.") ? Password : null);
            Assert.Equal((await File.ReadAllTextAsync(Saved)).ReplaceLineEndings("\n"), await FiguresAsync(paths));
            Done(paths);
        }
    }
}
