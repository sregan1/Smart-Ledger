using System.IO.Compression;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Tests;

/// <summary>
/// Opens books made by every version ever published, and compares every total with what that version itself said.
/// Each file in OldVersions is a .zip with that version's practice company, and the totals its own reports showed.
/// See CONTRIBUTING.md for adding one after a release.
/// </summary>
public class OldVersionTests
{
    private record Totals(Dictionary<string, Dictionary<string, long>> Trial, Dictionary<string, long> NetIncome, Dictionary<string, long> TotalAssets, Dictionary<string, long[]> Invoices);

    private static string Folder => Path.Combine(AppContext.BaseDirectory, "OldVersions");
    public static TheoryData<string> Versions => [.. Directory.GetFiles(Folder, "*.oldbooks").Select(f => Path.GetFileNameWithoutExtension(f)).Order()];

    [Fact]
    public void Every_published_version_is_here() => Assert.Subset(Versions.Select(v => v.Data).ToHashSet(), new HashSet<string> { "0.1.0", "0.3.0", "0.4.0", "0.4.1", "0.8.0" });

    [Theory, MemberData(nameof(Versions))]
    public async Task Books_from_an_older_version_keep_every_total(string version)
    {
        var folder = Path.Combine(Path.GetTempPath(), "SmartLedger.Tests", Guid.NewGuid().ToString("N"));
        ZipFile.ExtractToDirectory(Path.Combine(Folder, version + ".oldbooks"), folder);
        var was = JsonSerializer.Deserialize<Totals>(await File.ReadAllTextAsync(Path.Combine(folder, "totals.json")), JsonSerializerOptions.Web)!;
        var paths = new DataPaths(folder);
        var old = Path.Combine(folder, "old.slbackup");
        File.Copy(paths.Books, old);

        // The way an update opens them, with a backup first.
        var backups = new BackupService(paths, new BooksGate());
        await backups.PrepareBooksAsync();
        await CompareAsync(paths.Books, was);

        // The way they come back from a backup that version made, onto books that are now different.
        await using (var db = Open(paths.Books)) await db.Database.ExecuteSqlRawAsync("UPDATE Company SET Name = 'Something else'");
        await backups.RestoreAsync(old, "t");
        await CompareAsync(paths.Books, was);

        using (var connection = new SqliteConnection(DataPaths.ConnectionString(paths.Books))) SqliteConnection.ClearPool(connection);
        Directory.Delete(folder, recursive: true);
    }

    private static LedgerDb Open(string file) => new(new DbContextOptionsBuilder<LedgerDb>().UseSqlite($"Data Source={file};Pooling=False").Options);

    private static async Task CompareAsync(string file, Totals was)
    {
        await using var db = Open(file);
        var reports = new ReportService(db);
        Assert.Equal("Harbor Lane Consulting (practice)", (await db.Company.SingleAsync()).Name);
        // Books from before the question was asked follow the only form there was.
        Assert.Equal(BusinessKind.SCorporation, (await db.Company.SingleAsync()).Kind);

        var compared = 0;
        foreach (var (key, accounts) in was.Trial)
        {
            var (day, cash) = (DateOnly.Parse(key[..10]), key.EndsWith("cash"));
            var now = (await reports.TrialBalanceAsync(day, cash)).Rows.Select(r => (r.Name, Cents: Cents(r.Debit - r.Credit))).Where(r => r.Cents != 0);
            Assert.Equal(accounts.Select(a => (a.Key, a.Value)).Order(), now.Order());
            compared += accounts.Count;
        }
        Assert.True(compared > 150, $"Only {compared} balances were compared.");

        foreach (var cash in new[] { true, false })
        {
            var basis = cash ? "cash" : "accrual";
            Assert.Equal(was.NetIncome[basis], await LastAsync(ReportKind.ProfitAndLoss, "Net income"));
            Assert.Equal(was.TotalAssets[basis], await LastAsync(ReportKind.BalanceSheet, "Total assets"));

            async Task<long> LastAsync(ReportKind kind, string label) =>
                Cents((await reports.CreateAsync(kind, new(new(2026, 12, 31), new(2026, 1, 1), cash))).Rows.Last(r => r.Texts.Any(t => t.StartsWith(label, StringComparison.OrdinalIgnoreCase))).Values[^1]!.Value);
        }

        var invoices = (await Server.SalesApi.ListAsync(db, TransactionType.Invoice, null)).ToDictionary(i => i.Number, i => new[] { Cents(i.Total), Cents(i.Balance) });
        Assert.Equal(was.Invoices.OrderBy(i => i.Key), invoices.OrderBy(i => i.Key));

        var health = await reports.VerifyAsync();
        Assert.True(health.Passed, string.Join("  ", health.Checks.Where(c => !c.Passed).Select(c => c.Detail)));
    }

    private static long Cents(decimal amount) => (long)Math.Round(amount * 100);
}
