using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>Where files live on disk.</summary>
public class DataPaths(string root)
{
    public string Root { get; } = Path.GetFullPath(root);
    public string Books => Path.Combine(Root, "company.db");
    public string App => Path.Combine(Root, "app.db");
    public string Keys => Path.Combine(Root, "keys");
    public string Backups => Path.Combine(Root, "backups");

    public static string ConnectionString(string file) => new SqliteConnectionStringBuilder { DataSource = file, ForeignKeys = true }.ToString();
}

/// <summary>Lets normal requests run together, but gives a restore the books to itself.</summary>
public class BooksGate
{
    private const int Slots = 1000;
    private readonly SemaphoreSlim slots = new(Slots, Slots);
    private readonly SemaphoreSlim exclusive = new(1, 1);

    public async Task<IDisposable> ShareAsync(CancellationToken cancel = default)
    {
        // Waiting here while a restore is pending keeps new requests from starving it.
        await exclusive.WaitAsync(cancel);
        try { await slots.WaitAsync(cancel); }
        finally { exclusive.Release(); }
        return new Releaser(() => slots.Release());
    }

    public async Task<IDisposable> LockAsync()
    {
        await exclusive.WaitAsync();
        for (var i = 0; i < Slots; i++) await slots.WaitAsync();
        return new Releaser(() => { slots.Release(Slots); exclusive.Release(); });
    }

    private sealed class Releaser(Action release) : IDisposable
    {
        private Action? release = release;
        public void Dispose() => Interlocked.Exchange(ref release, null)?.Invoke();
    }
}

public enum BackupKind { Automatic, Manual, BeforeRestore, BeforeUpdate, BeforeImport }

public record BackupFile(string Name, BackupKind Kind, DateTime CreatedAt, long SizeBytes);

/// <summary>A backup is a single SQLite file holding the complete books.</summary>
public partial class BackupService(DataPaths paths, BooksGate gate)
{
    /// <summary>"SLDG".  Marks a file as belonging to Smart Ledger.</summary>
    private const int ApplicationId = 0x534C4447;
    private const string Extension = ".slbackup";
    private const string StampFormat = "yyyyMMdd-HHmmssfff";

    [GeneratedRegex(@"^SmartLedger-(\d{8}-\d{9})-(Automatic|Manual|BeforeRestore|BeforeUpdate|BeforeImport)\.slbackup$")]
    private static partial Regex NamePattern();

    /// <summary>Creates or upgrades the books, taking a backup before any upgrade.</summary>
    public async Task PrepareBooksAsync()
    {
        if (File.Exists(paths.Books))
        {
            await using var check = Open(paths.Books);
            if ((await check.Database.GetAppliedMigrationsAsync()).Any())
            {
                RejectNewerVersion(await check.Database.GetAppliedMigrationsAsync(), check);
                if ((await check.Database.GetPendingMigrationsAsync()).Any()) Create(BackupKind.BeforeUpdate);
            }
        }
        await UpgradeAsync(paths.Books);
    }

    public List<BackupFile> List() => Directory.Exists(paths.Backups)
        ? [.. new DirectoryInfo(paths.Backups).GetFiles("*" + Extension).Select(f => Describe(f)).OfType<BackupFile>().OrderByDescending(b => b.CreatedAt)]
        : [];

    /// <summary>Full path of a listed backup.  The strict name check keeps callers inside the backup folder.</summary>
    public string PathOf(string name)
    {
        var path = Path.Combine(paths.Backups, name);
        if (!NamePattern().IsMatch(name) || !File.Exists(path)) throw new RecordNotFoundException("backup");
        return path;
    }

    public BackupFile Create(BackupKind kind)
    {
        Directory.CreateDirectory(paths.Backups);
        var final = Path.Combine(paths.Backups, $"SmartLedger-{DateTime.UtcNow.ToString(StampFormat, CultureInfo.InvariantCulture)}-{kind}{Extension}");
        var partial = final + ".partial";
        try
        {
            using (var source = Connect(paths.Books, SqliteOpenMode.ReadOnly))
            using (var target = Connect(partial, SqliteOpenMode.ReadWriteCreate))
            {
                // Wait for another part of the program to finish, instead of failing at once.
                Scalar(source, "PRAGMA busy_timeout = 15000");
                source.BackupDatabase(target);
                // One self-contained file, with no side files to lose.
                Scalar(target, "PRAGMA journal_mode = DELETE");
                if (Scalar(target, "PRAGMA integrity_check") is not "ok")
                    throw new LedgerException("The backup didn't pass its health check, so it wasn't kept.  Try again.");
            }
            File.Move(partial, final);
        }
        finally { File.Delete(partial); }

        Prune(BackupKind.Automatic, 30);
        Prune(BackupKind.BeforeRestore, 10);
        Prune(BackupKind.BeforeUpdate, 10);
        Prune(BackupKind.BeforeImport, 10);
        return Describe(new FileInfo(final))!;
    }

    /// <summary>
    /// Replaces the books with a backup.  All checks and upgrades happen on a copy first, and the
    /// current books are backed up, so a bad file can't cause harm.
    /// </summary>
    public async Task<BooksReport> RestoreAsync(string sourceFile, string user, string? password = null)
    {
        var staged = Path.Combine(paths.Root, $"restore-{Guid.NewGuid():N}.db");
        try
        {
            if (BackupLock.IsLocked(sourceFile))
            {
                await using var from = File.OpenRead(sourceFile);
                await using var to = File.Create(staged);
                BackupLock.Unlock(from, to, password);
            }
            else File.Copy(sourceFile, staged);
            CheckIsBackup(staged);
            await UpgradeAsync(staged);

            BooksReport report;
            await using (var db = Open(staged))
            {
                report = await new ReportService(db).VerifyAsync();
                if (!report.Passed)
                    throw new LedgerException("That backup has problems, so your current books were left alone.  " +
                        string.Join("  ", report.Checks.Where(c => !c.Passed).Select(c => c.Detail)));
                if (!await db.Company.AnyAsync()) throw new LedgerException("That backup doesn't contain a company.");
                db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = user, Action = "Restored", EntityType = "Books", Summary = "Books restored from a backup" });
                await db.SaveChangesAsync();
            }

            using (await gate.LockAsync())
            {
                Create(BackupKind.BeforeRestore);
                using var source = Connect(staged, SqliteOpenMode.ReadOnly);
                using var live = Connect(paths.Books, SqliteOpenMode.ReadWrite);
                // SQLite does this as one transaction: a crash leaves the old books intact.
                source.BackupDatabase(live);
            }
            return report;
        }
        finally
        {
            foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" }) File.Delete(staged + suffix);
        }
    }

    private static void CheckIsBackup(string file)
    {
        const string notOurs = "That file isn't a Smart Ledger backup.  Choose a file ending in .slbackup.";
        try
        {
            using var db = Connect(file, SqliteOpenMode.ReadOnly);
            if (Scalar(db, "PRAGMA application_id") is not long id || id != ApplicationId) throw new LedgerException(notOurs);
            // We never create these.  In a tampered file they could run during a restore.
            if (Scalar(db, "SELECT COUNT(*) FROM sqlite_master WHERE type IN ('trigger', 'view')") is not 0L) throw new LedgerException(notOurs);
            if (Scalar(db, "PRAGMA integrity_check") is not "ok") throw new LedgerException("That backup is damaged.  Choose a different one.");
        }
        catch (SqliteException) { throw new LedgerException(notOurs); }
    }

    private static async Task UpgradeAsync(string file)
    {
        await using var db = Open(file);
        RejectNewerVersion(await db.Database.GetAppliedMigrationsAsync(), db);
        await db.Database.MigrateAsync();
        await db.Database.ExecuteSqlRawAsync($"PRAGMA application_id = {ApplicationId}");
    }

    private static void RejectNewerVersion(IEnumerable<string> applied, LedgerDb db)
    {
        if (applied.Except(db.Database.GetMigrations()).Any())
            throw new LedgerException("These books were saved by a newer version of Smart Ledger.  Update Smart Ledger, then try again.");
    }

    private void Prune(BackupKind kind, int keep)
    {
        foreach (var old in List().Where(b => b.Kind == kind).Skip(keep)) File.Delete(Path.Combine(paths.Backups, old.Name));
    }

    private static BackupFile? Describe(FileInfo file, long? size = null)
    {
        var match = NamePattern().Match(file.Name);
        if (!match.Success || !DateTime.TryParseExact(match.Groups[1].Value, StampFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at)) return null;
        return new(file.Name, Enum.Parse<BackupKind>(match.Groups[2].Value), at, size ?? file.Length);
    }

    // Pooling is off for these so that files are released as soon as we finish with them.
    private static SqliteConnection Connect(string file, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Mode = mode, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    private static LedgerDb Open(string file) => new(new DbContextOptionsBuilder<LedgerDb>()
        .UseSqlite(new SqliteConnectionStringBuilder { DataSource = file, ForeignKeys = true, Pooling = false }.ToString()).Options);

    private static object? Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }
}
