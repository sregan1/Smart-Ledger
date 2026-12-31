using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Tests;

public class LedgerTests
{
    /// <summary>A small consulting firm's year, with every total worked out by hand.</summary>
    [Fact]
    public async Task Two_years_of_sample_books_match_hand_worked_totals()
    {
        await using var b = await TestBooks.CreateAsync();
        await b.PostAsync(b.Entry("2026-01-02", ("Checking", 10_000m), ("Common Stock", -10_000m)));
        await b.PostAsync(b.Entry("2026-03-15", ("Checking", 24_500.50m), ("Consulting Income", -24_500.50m)));
        await b.PostAsync(b.Entry("2026-04-01", ("Computer and Software", 1_299.99m), ("Credit Card", -1_299.99m)));
        await b.PostAsync(b.Entry("2026-04-20", ("Credit Card", 1_299.99m), ("Checking", -1_299.99m)));
        // Payroll: $6,000 gross, $459 employer tax, $4,500 paid out, $1,959 still owed.
        await b.PostAsync(b.Entry("2026-12-31", ("Officer Compensation", 6_000m), ("Payroll Taxes", 459m), ("Checking", -4_500m), ("Payroll Liabilities", -1_959m)));
        await b.PostAsync(b.Entry("2027-01-15", ("Payroll Liabilities", 1_959m), ("Checking", -1_959m)));
        await b.PostAsync(b.Entry("2027-02-01", ("Shareholder Distributions", 5_000m), ("Checking", -5_000m)));
        await b.PostAsync(b.Entry("2027-02-10", ("Checking", 8_000m), ("Consulting Income", -8_000m)));

        Assert.Equal(new Dictionary<string, decimal>
        {
            ["Checking"] = 28_700.51m, ["Payroll Liabilities"] = -1_959m, ["Common Stock"] = -10_000m, ["Consulting Income"] = -24_500.50m,
            ["Officer Compensation"] = 6_000m, ["Payroll Taxes"] = 459m, ["Computer and Software"] = 1_299.99m,
        }, await b.BalancesAsync("2026-12-31"));

        // 2026 profit: 24,500.50 - 6,000 - 459 - 1,299.99 = 16,741.51.
        Assert.Equal(new Dictionary<string, decimal>
        {
            ["Checking"] = 29_741.51m, ["Common Stock"] = -10_000m, ["Shareholder Distributions"] = 5_000m,
            ["Retained Earnings"] = -16_741.51m, ["Consulting Income"] = -8_000m,
        }, await b.BalancesAsync("2027-02-28"));
    }

    [Fact]
    public async Task Profit_moves_to_retained_earnings_on_the_first_day_of_the_year_and_not_before()
    {
        await using var b = await TestBooks.CreateAsync();
        await b.PostAsync(b.Entry("2026-12-31", ("Checking", 100m), ("Consulting Income", -100m)));
        Assert.Equal(-100m, (await b.BalancesAsync("2026-12-31"))["Consulting Income"]);
        var next = await b.BalancesAsync("2027-01-01");
        Assert.Equal(-100m, next["Retained Earnings"]);
        Assert.False(next.ContainsKey("Consulting Income"));
    }

    [Fact]
    public async Task Respects_a_fiscal_year_that_starts_in_july()
    {
        await using var b = await TestBooks.CreateAsync(fiscalYearStartMonth: 7);
        await b.PostAsync(b.Entry("2026-06-30", ("Checking", 100m), ("Consulting Income", -100m)));
        Assert.Equal(-100m, (await b.BalancesAsync("2026-06-30"))["Consulting Income"]);
        Assert.Equal(-100m, (await b.BalancesAsync("2026-07-01"))["Retained Earnings"]);
        await b.PostAsync(b.Entry("2026-07-01", ("Checking", 7m), ("Consulting Income", -7m)));
        Assert.Equal(-7m, (await b.BalancesAsync("2027-06-30"))["Consulting Income"]);
    }

    [Fact]
    public async Task Rejected_entries_leave_nothing_behind()
    {
        await using var b = await TestBooks.CreateAsync();
        await Assert.ThrowsAsync<LedgerException>(() => b.PostAsync(b.Entry("2026-01-01", ("Checking", 5m), ("Meals", -4m))));
        await Assert.ThrowsAsync<LedgerException>(() => b.PostAsync(b.Entry("2026-01-01", ("Accounts Receivable", 5m), ("Meals", -5m))));
        await Assert.ThrowsAsync<LedgerException>(() => b.PostAsync(b.Entry("1960-01-01", ("Checking", 5m), ("Meals", -5m))));
        await using var db = b.Open();
        Assert.Equal((0, 0, 0), (await db.Transactions.CountAsync(), await db.Lines.CountAsync(), await db.Audit.CountAsync()));
    }

    [Fact]
    public async Task Preview_matches_the_saved_entry_and_saves_nothing()
    {
        await using var b = await TestBooks.CreateAsync();
        await using var db = b.Open();
        var effect = await new LedgerService(db).PreviewAsync(b.Entry("2026-01-01", ("Meals", 12.34m), ("Credit Card", -12.34m)));
        Assert.Equal(["Spending in Meals goes up $12.34", "What you owe on Credit Card goes up $12.34"], effect.Select(e => e.Explanation));
        Assert.Equal((12.34m, 0m, 0m, 12.34m), (effect[0].Debit, effect[0].Credit, effect[1].Debit, effect[1].Credit));
        Assert.Equal(0, await db.Transactions.CountAsync());
    }

    [Fact]
    public async Task Editing_replaces_amounts_and_keeps_the_original_in_history()
    {
        await using var b = await TestBooks.CreateAsync();
        var entry = await b.PostAsync(b.Entry("2026-05-01", ("Meals", 10m), ("Checking", -10m)));
        await b.UpdateAsync(entry, b.Entry("2026-05-02", ("Travel", 30m), ("Rent", 5m), ("Checking", -35m)));
        Assert.Equal(new Dictionary<string, decimal> { ["Checking"] = -35m, ["Travel"] = 30m, ["Rent"] = 5m }, await b.BalancesAsync("2026-12-31"));

        var change = Assert.Single(await b.AuditAsync(), a => a.Action == "Changed");
        Assert.Contains("2026-05-01", change.BeforeJson);
        Assert.Contains("-1000", change.BeforeJson);
        Assert.Contains("-3500", change.AfterJson);
    }

    [Fact]
    public async Task Voiding_removes_the_effect_but_keeps_the_record()
    {
        await using var b = await TestBooks.CreateAsync();
        var entry = await b.PostAsync(b.Entry("2026-05-01", ("Meals", 10m), ("Checking", -10m)));
        var voided = await b.VoidAsync(entry);
        Assert.Empty(await b.BalancesAsync("2026-12-31"));
        await using var db = b.Open();
        Assert.Equal(2, await db.Lines.CountAsync());
        await Assert.ThrowsAsync<LedgerException>(() => b.VoidAsync(voided));
        await Assert.ThrowsAsync<LedgerException>(() => b.UpdateAsync(voided, b.Entry("2026-05-01", ("Meals", 1m), ("Checking", -1m))));
    }

    [Fact]
    public async Task An_out_of_date_edit_is_refused()
    {
        await using var b = await TestBooks.CreateAsync();
        var entry = await b.PostAsync(b.Entry("2026-05-01", ("Meals", 10m), ("Checking", -10m)));
        await b.UpdateAsync(entry, b.Entry("2026-05-01", ("Meals", 20m), ("Checking", -20m)));
        // "entry" still holds version 1.
        await Assert.ThrowsAsync<StaleRecordException>(() => b.UpdateAsync(entry, b.Entry("2026-05-01", ("Meals", 99m), ("Checking", -99m))));
        await Assert.ThrowsAsync<StaleRecordException>(() => b.VoidAsync(entry));
        Assert.Equal(20m, (await b.BalancesAsync("2026-12-31"))["Meals"]);
    }

    [Fact]
    public async Task Closed_periods_cannot_change_without_a_reason()
    {
        await using var b = await TestBooks.CreateAsync();
        var old = await b.PostAsync(b.Entry("2026-12-31", ("Meals", 10m), ("Checking", -10m)));
        var open = await b.PostAsync(b.Entry("2027-01-01", ("Meals", 1m), ("Checking", -1m)));
        await b.CloseThroughAsync("2026-12-31");
        var inside = b.Entry("2026-12-31", ("Meals", 5m), ("Checking", -5m));
        var outside = b.Entry("2027-01-01", ("Meals", 5m), ("Checking", -5m));

        await Assert.ThrowsAsync<ClosedPeriodException>(() => b.PostAsync(inside));
        await Assert.ThrowsAsync<ClosedPeriodException>(() => b.PostAsync(inside, "   "));
        await Assert.ThrowsAsync<ClosedPeriodException>(() => b.VoidAsync(old));
        await Assert.ThrowsAsync<ClosedPeriodException>(() => b.UpdateAsync(old, outside)); // moving out
        await Assert.ThrowsAsync<ClosedPeriodException>(() => b.UpdateAsync(open, inside)); // moving in
        Assert.Equal(10m, (await b.BalancesAsync("2026-12-31"))["Meals"]);

        await b.PostAsync(outside); // the day after closing is open
        await b.VoidAsync(old, "Accountant's correction");
        var logged = Assert.Single(await b.AuditAsync(), a => a.OverrideReason is not null);
        Assert.Equal(("Voided", "Accountant's correction"), (logged.Action, logged.OverrideReason));
    }

    [Fact]
    public async Task Inactive_accounts_refuse_new_entries_but_old_entries_stay_editable()
    {
        await using var b = await TestBooks.CreateAsync();
        var entry = await b.PostAsync(b.Entry("2026-05-01", ("Rent", 10m), ("Checking", -10m)));
        await using (var db = b.Open())
        {
            (await db.Accounts.SingleAsync(a => a.Name == "Rent")).IsActive = false;
            await db.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<LedgerException>(() => b.PostAsync(b.Entry("2026-06-01", ("Rent", 10m), ("Checking", -10m))));
        await b.UpdateAsync(entry, b.Entry("2026-05-01", ("Rent", 12m), ("Checking", -12m)));
        Assert.Equal(12m, (await b.BalancesAsync("2026-12-31"))["Rent"]);
    }

    /// <summary>
    /// Hundreds of random posts, edits, and voids, compared with a separate, much simpler
    /// calculation.  The two must agree on every balance.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Random_activity_matches_an_independent_calculation(int seed)
    {
        await using var b = await TestBooks.CreateAsync();
        var random = new Random(seed);
        string[] names = ["Checking", "Credit Card", "Consulting Income", "Meals", "Subcontractors", "Interest Income", "Common Stock", "Retained Earnings"];
        string[] profitAndLoss = ["Consulting Income", "Meals", "Subcontractors", "Interest Income"];
        var expected = new List<(LedgerTransaction Saved, EntryDraft Entry, (string Name, decimal Amount)[] Lines)>();

        (EntryDraft, (string, decimal)[]) Make()
        {
            var lines = Enumerable.Range(0, random.Next(1, 5)).Select(_ => (names[random.Next(names.Length)], random.Next(1, 1_000_000) / 100m * (random.Next(2) * 2 - 1))).ToList();
            var sum = lines.Sum(l => l.Item2);
            if (sum == 0) { lines.Add(("Meals", 1m)); sum = 1m; }
            lines.Add((names[random.Next(names.Length)], -sum));
            var date = new DateOnly(2025, 1, 1).AddDays(random.Next(365 * 3));
            return (b.Entry(date.ToString("yyyy-MM-dd"), [.. lines]), [.. lines]);
        }

        for (var n = 0; n < 150; n++)
        {
            var pick = expected.Count == 0 ? 0 : random.Next(10);
            if (pick < 6) { var (e, l) = Make(); expected.Add((await b.PostAsync(e), e, l)); }
            else
            {
                var i = random.Next(expected.Count);
                if (pick < 9) { var (e, l) = Make(); expected[i] = (await b.UpdateAsync(expected[i].Saved, e), e, l); }
                else { await b.VoidAsync(expected[i].Saved); expected.RemoveAt(i); }
            }
        }

        foreach (var asOf in new[] { "2025-06-30", "2025-12-31", "2026-01-01", "2026-12-31", "2027-12-31" })
        {
            var end = DateOnly.Parse(asOf);
            var want = names.ToDictionary(n => n, _ => 0m);
            foreach (var (_, entry, lines) in expected.Where(x => x.Entry.Date <= end))
                foreach (var (name, amount) in lines)
                    want[profitAndLoss.Contains(name) && entry.Date.Year < end.Year ? "Retained Earnings" : name] += amount;
            Assert.Equal(want.Where(w => w.Value != 0).OrderBy(w => w.Key), (await b.BalancesAsync(asOf)).OrderBy(w => w.Key));
        }
        await using var db = b.Open();
        Assert.True((await new ReportService(db).VerifyAsync()).Passed);
    }
}

public class VerifyAndBackupTests
{
    [Theory]
    [InlineData("UPDATE Lines SET Cents = Cents + 1 WHERE Id = 1", "Every entry balances")]
    [InlineData("DELETE FROM Lines WHERE Id = 1", "Every entry balances")]
    [InlineData("PRAGMA foreign_keys = OFF; UPDATE Lines SET AccountId = 9999 WHERE Id = 1", "Nothing is missing")]
    [InlineData("UPDATE Accounts SET Role = 'None' WHERE Role = 'RetainedEarnings'", "Required accounts exist")]
    public async Task Verify_books_notices_damage(string damage, string check)
    {
        await using var b = await TestBooks.CreateAsync();
        await b.PostAsync(b.Entry("2026-05-01", ("Meals", 10m), ("Checking", -10m)));
        await using var db = b.Open();
        Assert.True((await new ReportService(db).VerifyAsync()).Passed);
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync(damage);
        var report = await new ReportService(db).VerifyAsync();
        Assert.False(report.Passed);
        Assert.Contains(report.Checks, c => c.Name == check && !c.Passed);
    }

    [Fact]
    public async Task Restore_brings_back_the_books_and_can_itself_be_undone()
    {
        await using var b = await TestBooks.CreateAsync();
        await b.PostAsync(b.Entry("2026-05-01", ("Meals", 10m), ("Checking", -10m)));
        var backup = b.Backups.Create(BackupKind.Manual);
        await b.PostAsync(b.Entry("2026-05-02", ("Meals", 7m), ("Checking", -7m)));

        await b.Backups.RestoreAsync(b.Backups.PathOf(backup.Name), "tester");
        Assert.Equal(10m, (await b.BalancesAsync("2026-12-31"))["Meals"]);
        Assert.Contains(await b.AuditAsync(), a => a.Action == "Restored");

        var undo = b.Backups.List().Single(x => x.Kind == BackupKind.BeforeRestore);
        await b.Backups.RestoreAsync(b.Backups.PathOf(undo.Name), "tester");
        Assert.Equal(17m, (await b.BalancesAsync("2026-12-31"))["Meals"]);
    }

    [Theory]
    [InlineData("UPDATE Lines SET Cents = Cents + 1 WHERE Id = 1", "don't balance")]
    [InlineData("CREATE TRIGGER t AFTER INSERT ON Audit BEGIN SELECT 1; END", "isn't a Smart Ledger backup")]
    [InlineData("PRAGMA application_id = 0", "isn't a Smart Ledger backup")]
    [InlineData("INSERT INTO __EFMigrationsHistory VALUES ('29990101_Future', '99')", "newer version")]
    public async Task Bad_backups_are_refused_and_the_books_are_untouched(string tamper, string message)
    {
        await using var b = await TestBooks.CreateAsync();
        await b.PostAsync(b.Entry("2026-05-01", ("Meals", 10m), ("Checking", -10m)));
        var file = b.Backups.PathOf(b.Backups.Create(BackupKind.Manual).Name);
        await using (var bad = new LedgerDb(new DbContextOptionsBuilder<LedgerDb>().UseSqlite($"Data Source={file};Pooling=False").Options))
            await bad.Database.ExecuteSqlRawAsync(tamper);

        Assert.Contains(message, (await Assert.ThrowsAsync<LedgerException>(() => b.Backups.RestoreAsync(file, "tester"))).Message);
        Assert.Equal(10m, (await b.BalancesAsync("2026-12-31"))["Meals"]);
        Assert.DoesNotContain(Directory.GetFiles(b.Paths.Root), f => Path.GetFileName(f).StartsWith("restore-"));
    }

    [Theory]
    [InlineData("company.db")]
    [InlineData("../company.db")]
    [InlineData("..\\app.db")]
    public async Task Backup_names_cannot_reach_other_files(string name)
    {
        await using var b = await TestBooks.CreateAsync();
        Assert.Throws<RecordNotFoundException>(() => b.Backups.PathOf(name));
    }

    [Fact]
    public async Task Old_daily_backups_are_trimmed_but_manual_ones_are_kept()
    {
        await using var b = await TestBooks.CreateAsync();
        var manual = b.Backups.Create(BackupKind.Manual);
        // Stand-ins for older daily files; only the names matter here.
        for (var day = 1; day <= 31; day++) File.Copy(b.Backups.PathOf(manual.Name), Path.Combine(b.Paths.Backups, $"SmartLedger-202001{day:00}-000000000-Automatic.slbackup"));
        b.Backups.Create(BackupKind.Automatic);
        var left = b.Backups.List();
        Assert.Equal(30, left.Count(x => x.Kind == BackupKind.Automatic));
        Assert.DoesNotContain(left, x => x.Name.Contains("20200101") || x.Name.Contains("20200102"));
        Assert.Contains(left, x => x.Name == manual.Name);
    }
}
