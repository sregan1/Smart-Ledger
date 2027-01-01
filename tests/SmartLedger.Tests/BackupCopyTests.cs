using System.Net;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Tests;

/// <summary>Second copies of backups: checked, optionally locked, and never trusted until they've been read back.</summary>
public sealed class BackupCopyTests : IDisposable
{
    private readonly List<string> folders = [];
    public void Dispose() { foreach (var f in folders.Where(Directory.Exists)) Directory.Delete(f, true); }

    private const string Password = "four quiet words here";
    private string Folder(TestBooks b) { var f = b.Paths.Root + "-copies"; Directory.CreateDirectory(f); folders.Add(f); return f; }

    private static byte[] Lock(byte[] data, string password = Password) { using MemoryStream from = new(data), to = new(); BackupLock.Lock(from, to, password); return to.ToArray(); }
    private static byte[] Unlock(byte[] data, string? password = Password) { using MemoryStream from = new(data), to = new(); BackupLock.Unlock(from, to, password); return to.ToArray(); }

    [Theory] // around the size of one piece, where mistakes would hide
    [InlineData(0)] [InlineData(1)] [InlineData(1024 * 1024 - 1)] [InlineData(1024 * 1024)] [InlineData(1024 * 1024 + 1)] [InlineData(2 * 1024 * 1024)] [InlineData(2_500_000)]
    public void Locking_and_unlocking_gives_back_every_byte(int size)
    {
        var data = new byte[size];
        new Random(size).NextBytes(data);
        var locked = Lock(data);
        Assert.Equal(data, Unlock(locked));
        if (size > 100) Assert.Equal(-1, locked.AsSpan().IndexOf(data.AsSpan(0, 40)));
    }

    [Fact]
    public void A_locked_file_opens_only_with_its_password_and_only_whole()
    {
        var data = new byte[2_200_000];
        new Random(1).NextBytes(data);
        var locked = Lock(data);
        Assert.NotEqual(locked, Lock(data)); // the same books never lock the same way twice
        Assert.Contains("locked", Assert.Throws<LockedBackupException>(() => Unlock(locked, null)).Message);
        Assert.Contains("doesn't open", Assert.Throws<LockedBackupException>(() => Unlock(locked, Password + "!")).Message);

        void Damaged(byte[] bytes) => Assert.Contains("damaged", Assert.ThrowsAny<LedgerException>(() => Unlock(bytes)).Message);
        const int header = 28 + 16, piece = 1024 * 1024 + 16;
        foreach (var at in new[] { header, header + piece + 5, locked.Length - 1 }) { var bad = locked.ToArray(); bad[at] ^= 1; Damaged(bad); }
        Damaged(locked[..^1]);
        Damaged(locked[..(header + piece)]); // cut off exactly between two pieces
        Damaged(locked[..(header + 2 * piece)]);
        Damaged(locked[..20]);
        Damaged([.. locked[..header], .. locked[(header + piece)..(header + 2 * piece)], .. locked[header..(header + piece)], .. locked[(header + 2 * piece)..]]); // swapped
        var slow = locked.ToArray(); BitConverter.TryWriteBytes(slow.AsSpan(8), int.MaxValue); Damaged(slow); // can't be made to run for hours
    }

    [Theory]
    [InlineData(null)]
    [InlineData(Password)]
    public async Task A_copy_is_complete_and_restores(string? password)
    {
        await using var b = await TestBooks.CreateAsync();
        var folder = Folder(b);
        await b.PostAsync(b.Entry("2026-03-01", ("Checking", 50m), ("Consulting Income", -50m)));
        var made = b.Backups.Create(BackupKind.Automatic);
        await b.Backups.CopyAsync(made, folder, password);
        var copy = Assert.Single(Directory.GetFiles(folder));
        Assert.Equal((password is not null, password is not null), (BackupLock.IsLocked(copy), copy.EndsWith(".locked.slbackup", StringComparison.Ordinal)));
        Assert.Empty(Directory.GetFiles(b.Paths.Root, "check-*"));

        await b.PostAsync(b.Entry("2026-03-02", ("Checking", 9m), ("Consulting Income", -9m)));
        if (password is not null) await Assert.ThrowsAsync<LockedBackupException>(() => b.Backups.RestoreAsync(copy, "t", "not the password"));
        Assert.Equal(59m, (await b.BalancesAsync("2026-12-31", false))["Checking"]); // a refused restore changes nothing
        await b.Backups.RestoreAsync(copy, "t", password);
        Assert.Equal(50m, (await b.BalancesAsync("2026-12-31", false))["Checking"]);
    }

    [Fact]
    public async Task A_bad_backup_never_becomes_a_copy()
    {
        await using var b = await TestBooks.CreateAsync();
        var folder = Folder(b);
        var made = b.Backups.Create(BackupKind.Automatic);
        await using (var stream = File.Open(b.Backups.PathOf(made.Name), FileMode.Open)) { stream.Position = 5000; stream.Write(new byte[9000]); }
        await Assert.ThrowsAnyAsync<LedgerException>(() => b.Backups.CopyAsync(made, folder, null));
        Assert.Empty(Directory.GetFiles(folder));

        // Healthy as a file, but the entries inside don't balance.
        await b.PostAsync(b.Entry("2026-03-01", ("Checking", 50m), ("Consulting Income", -50m)));
        await using (var db = b.Open()) await db.Database.ExecuteSqlRawAsync("UPDATE Lines SET Cents = Cents + 1 WHERE Id = (SELECT MAX(Id) FROM Lines)");
        Assert.Contains("didn't pass", (await Assert.ThrowsAsync<LedgerException>(() => b.Backups.CopyAsync(b.Backups.Create(BackupKind.Automatic), folder, null))).Message);
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public async Task Folders_that_cannot_help_are_refused()
    {
        await using var b = await TestBooks.CreateAsync();
        var made = b.Backups.Create(BackupKind.Automatic);
        foreach (var bad in new[] { "", "  ", "backups", @"..\x", @"\\server\share", @"C:relative", b.Paths.Root, b.Paths.Backups, Path.Combine(b.Paths.Root.ToUpperInvariant(), "deep") }) Assert.Throws<LedgerException>(() => b.Backups.CheckFolder(bad));
        Assert.Equal(b.Paths.Root + "-copies", b.Backups.CheckFolder($" \"{b.Paths.Root}-copies{Path.DirectorySeparatorChar}\" "));
        if (OperatingSystem.IsWindows()) Assert.Throws<LedgerException>(() => b.Backups.CheckFolder("//server/share"));
        var gone = b.Paths.Root + "-gone";
        Assert.Contains("isn't there", (await Assert.ThrowsAsync<LedgerException>(() => b.Backups.CopyAsync(made, gone, null))).Message);
        Assert.False(Directory.Exists(gone));
    }

    [Fact]
    public async Task Old_copies_are_thinned_and_other_files_are_left_alone()
    {
        await using var b = await TestBooks.CreateAsync();
        var folder = Folder(b);
        var other = new[] { "Taxes.pdf", "SmartLedger-notes.slbackup", "SmartLedger-20200101-000000000-Automatic.slbackup.bak" };
        foreach (var name in other) await File.WriteAllTextAsync(Path.Combine(folder, name), "mine");
        for (var day = new DateTime(2025, 1, 1); day <= new DateTime(2026, 6, 30); day = day.AddDays(1)) await File.WriteAllTextAsync(Path.Combine(folder, $"SmartLedger-{day:yyyyMMdd}-120000000-Automatic{(day.Day % 2 == 0 ? ".locked" : "")}.slbackup"), "");
        await b.Backups.CopyAsync(b.Backups.Create(BackupKind.Automatic), folder, null);
        var left = Directory.GetFiles(folder).Select(f => Path.GetFileName(f)!).ToList();
        Assert.All(other, name => Assert.Contains(name, left));
        var ours = left.Except(other).Select(n => n[12..20]).Order().ToList();
        // The new one, 29 days of June 2026, and the last day of each of the 10 months before.  This month and June are two of the 12.
        Assert.Equal(40, ours.Count);
        Assert.Equal(["20250831", "20250930", "20251031", "20251130", "20251231", "20260131", "20260228", "20260331", "20260430", "20260531", "20260602"], ours.Take(11));
    }

    [Fact]
    public async Task The_page_sets_it_up_and_says_when_copies_stop()
    {
        await using var server = new TestServer();
        var client = await server.SetUpAsync();
        var folder = server.Root + "-copies";
        folders.Add(folder);
        async Task<System.Text.Json.JsonElement> Get(string url) => await client.GetAsync(url);
        bool HasTask(System.Text.Json.JsonElement e) => e.GetProperty("tasks").EnumerateArray().Any(t => t.GetProperty("kind").GetString() == "BackupCopy" && t.GetProperty("count").GetInt32() > 0);
        Assert.Equal("", (await Get("/api/backup-copy")).GetProperty("folder").GetString());
        Assert.False(HasTask(await Get("/api/overview"))); // Home doesn't nag.  The month-end checklist asks.
        Assert.True(HasTask(await Get("/api/month-end/2027/1")));

        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(HttpMethod.Put, "/api/backup-copy", new { folder, isLocked = true, password = "short" })).StatusCode);
        Assert.False(Directory.Exists(folder));
        await client.ExpectAsync(HttpStatusCode.OK, HttpMethod.Put, "/api/backup-copy", new { folder, isLocked = true, password = Password });
        var info = await Get("/api/backup-copy");
        Assert.True(info.GetProperty("isLocked").GetBoolean() && !info.GetProperty("needsPassword").GetBoolean() && !info.GetProperty("isLate").GetBoolean());
        Assert.DoesNotContain(Password, info.GetRawText());
        Assert.EndsWith("Z", info.GetProperty("lastGoodAt").GetString()); // or the browser shows the wrong hour
        Assert.Single(Directory.GetFiles(folder));
        Assert.False(HasTask(await Get("/api/month-end/2027/1")));

        await client.PostAsync("/api/backups");
        Assert.Equal(2, Directory.GetFiles(folder).Length);
        Assert.All(Directory.GetFiles(folder), f => Assert.True(BackupLock.IsLocked(f)));

        // The drive is unplugged.  The backup itself still works.
        Directory.Delete(folder, true);
        await client.PostAsync("/api/backups");
        info = await Get("/api/backup-copy");
        Assert.Contains("isn't there", info.GetProperty("lastError").GetString());
        Assert.False(Directory.Exists(folder));
        Assert.False(HasTask(await Get("/api/overview")));
        using (var app = new Microsoft.Data.Sqlite.SqliteConnection(DataPaths.ConnectionString(Path.Combine(server.Root, "app.db"))))
        {
            app.Open();
            using var command = app.CreateCommand();
            command.CommandText = "UPDATE BackupCopy SET LastGoodAt = '2026-01-01 00:00:00'";
            Assert.Equal(1, command.ExecuteNonQuery());
        }
        Assert.True(HasTask(await Get("/api/overview")));

        // Plugged in again.
        Directory.CreateDirectory(folder);
        await client.PostAsync("/api/backup-copy/run");
        info = await Get("/api/backup-copy");
        Assert.Equal(("", false), (info.GetProperty("lastError").GetString(), info.GetProperty("isLate").GetBoolean()));
        Assert.Single(Directory.GetFiles(folder));
        await client.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Delete, "/api/backup-copy");
        await client.PostAsync("/api/backups");
        Assert.Single(Directory.GetFiles(folder));
    }
}
