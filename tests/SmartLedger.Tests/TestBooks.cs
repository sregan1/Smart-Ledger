using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Tests;

/// <summary>Real books in a throwaway folder.  Each test gets its own, so tests can run side by side.</summary>
public sealed class TestBooks : IAsyncDisposable
{
    public DataPaths Paths { get; } = new(Path.Combine(Path.GetTempPath(), "SmartLedger.Tests", Guid.NewGuid().ToString("N")));
    public BackupService Backups { get; }
    private Dictionary<string, int> accounts = [];

    private TestBooks() => Backups = new(Paths, new BooksGate());

    /// <summary>Building empty books takes seconds on a busy PC, so it's done once per build and copied.  The upgrade tests still run every step.</summary>
    private static readonly Lazy<Task<byte[]>> Blank = new(async () =>
    {
        // The name changes with every build of the data project, so an old copy is never used.
        var saved = Path.Combine(AppContext.BaseDirectory, $"blank-{typeof(LedgerDb).Assembly.ManifestModule.ModuleVersionId:N}.books");
        if (File.Exists(saved)) return await File.ReadAllBytesAsync(saved);
        var paths = new DataPaths(Path.Combine(Path.GetTempPath(), "SmartLedger.Tests", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(paths.Root);
        await new BackupService(paths, new BooksGate()).PrepareBooksAsync();
        SqliteConnection.ClearPool(new SqliteConnection(DataPaths.ConnectionString(paths.Books)));
        var bytes = await File.ReadAllBytesAsync(paths.Books);
        Directory.Delete(paths.Root, recursive: true);
        // Moved into place whole, because other test runs may be looking for it.
        var temporary = Path.Combine(AppContext.BaseDirectory, $"{Guid.NewGuid():N}.tmp");
        await File.WriteAllBytesAsync(temporary, bytes);
        try { File.Move(temporary, saved, overwrite: true); }
        // Another run got there first and is reading it.  Its copy is just as good.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException && File.Exists(saved)) { File.Delete(temporary); }
        return bytes;
    });
    public static async Task CopyBlankAsync(string file) => await File.WriteAllBytesAsync(file, await Blank.Value);

    /// <summary>Throwaway books don't need to survive a power cut.</summary>
    private sealed class Fast : Microsoft.EntityFrameworkCore.Diagnostics.DbConnectionInterceptor
    {
        public override async Task ConnectionOpenedAsync(System.Data.Common.DbConnection connection, Microsoft.EntityFrameworkCore.Diagnostics.ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA synchronous = OFF";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    public static async Task<TestBooks> CreateAsync(int fiscalYearStartMonth = 1)
    {
        var books = new TestBooks();
        Directory.CreateDirectory(books.Paths.Root);
        await CopyBlankAsync(books.Paths.Books);
        await books.Backups.PrepareBooksAsync();
        await using var db = books.Open();
        db.Company.Add(new CompanySettings { Name = "Test", BooksBegin = new(2026, 1, 1), FiscalYearStartMonth = fiscalYearStartMonth });
        db.Accounts.AddRange(ChartOfAccounts.SCorporationServices.Select(t => new Account { Number = t.Number, Name = t.Name, Type = t.Type, Role = t.Role, TaxLine = t.Tax }));
        await db.SaveChangesAsync();
        books.accounts = await db.Accounts.ToDictionaryAsync(a => a.Name, a => a.Id);
        return books;
    }

    /// <summary>A new connection each time, so checks read what was saved, not what's in memory.</summary>
    public LedgerDb Open() => new(new DbContextOptionsBuilder<LedgerDb>().UseSqlite(DataPaths.ConnectionString(Paths.Books)).AddInterceptors(new Fast()).Options);

    public int Id(string account) => accounts[account];

    /// <summary>Positive amounts are debits.</summary>
    public EntryDraft Entry(string date, params (string Account, decimal Amount)[] lines) => new(TransactionType.Journal, DateOnly.Parse(date), "", "",
        [.. lines.Select(l => new PostingLine(Id(l.Account), Money.ToCents(l.Amount)))]);

    public async Task<LedgerTransaction> PostAsync(EntryDraft entry, string? reason = null)
    {
        await using var db = Open();
        return await new LedgerService(db).PostAsync(entry, "tester", reason);
    }

    public async Task<LedgerTransaction> UpdateAsync(LedgerTransaction old, EntryDraft entry, string? reason = null)
    {
        await using var db = Open();
        return await new LedgerService(db).UpdateAsync(old.Id, old.Version, entry, "tester", reason);
    }

    public async Task<LedgerTransaction> VoidAsync(LedgerTransaction old, string? reason = null)
    {
        await using var db = Open();
        return await new LedgerService(db).VoidAsync(old.Id, old.Version, TransactionType.Journal, "tester", reason);
    }

    public async Task CloseThroughAsync(string? date)
    {
        await using var db = Open();
        (await db.Company.SingleAsync()).ClosingDate = date is null ? null : DateOnly.Parse(date);
        await db.SaveChangesAsync();
    }

    /// <summary>Balances by account name.  Debits are positive.</summary>
    public async Task<Dictionary<string, decimal>> BalancesAsync(string asOf, bool? cash = null)
    {
        await using var db = Open();
        var report = await new ReportService(db).TrialBalanceAsync(DateOnly.Parse(asOf), cash);
        Assert.Equal(report.TotalDebit, report.TotalCredit);
        return report.Rows.ToDictionary(r => r.Name, r => r.Debit - r.Credit);
    }

    public async Task<List<AuditEntry>> AuditAsync()
    {
        await using var db = Open();
        return await db.Audit.OrderBy(a => a.Id).ToListAsync();
    }

    public ValueTask DisposeAsync()
    {
        using (var connection = new SqliteConnection(DataPaths.ConnectionString(Paths.Books))) SqliteConnection.ClearPool(connection);
        Directory.Delete(Paths.Root, recursive: true);
        return ValueTask.CompletedTask;
    }
}
