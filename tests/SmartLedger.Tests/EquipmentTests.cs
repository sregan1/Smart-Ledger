using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Tests;

public class EquipmentTests
{
    private static readonly DateOnly Later = new(2040, 1, 1);
    private static async Task<T> DoAsync<T>(TestBooks b, Func<EquipmentService, LedgerDb, Task<T>> work)
    {
        await using var db = b.Open();
        return await work(new EquipmentService(db, new LedgerService(db)), db);
    }
    private static async Task DoAsync(TestBooks b, Func<EquipmentService, Task> work) => await DoAsync(b, async (s, _) => { await work(s); return 0; });
    private static Task<LedgerTransaction> BuyAsync(TestBooks b, string date, decimal amount) => b.PostAsync(b.Entry(date, ("Furniture and Equipment", amount), ("Checking", -amount)));
    private static EquipmentInput Item(TestBooks b, int source, string date, decimal cost, int? life = 5, decimal end = 0, decimal earlier = 0, int version = 0) => new("Laptop", DateOnly.Parse(date), cost, source, b.Id("Furniture and Equipment"), b.Id("Accumulated Depreciation"), b.Id("Depreciation"), life, end, earlier, "", version);
    private static Task<int> SaveAsync(TestBooks b, EquipmentInput input, int? id = null) => DoAsync(b, (s, _) => s.SaveAsync(id, input, "t"));
    private static async Task<int> AddAsync(TestBooks b, string date, decimal cost, int? life = 5, decimal end = 0) => await SaveAsync(b, Item(b, (await BuyAsync(b, date, cost)).Id, date, cost, life, end));
    private static Task<WriteOffYear> YearAsync(TestBooks b, int year) => DoAsync(b, (s, _) => s.YearAsync(year, Later));
    private static async Task RecordAsync(TestBooks b, int year, params (int Id, decimal Amount)[] amounts)
    {
        var sheet = await YearAsync(b, year);
        await DoAsync(b, s => s.SaveYearAsync(year, new(amounts.Length > 0 ? [.. amounts.Select(a => new WriteOffAmount(a.Id, a.Amount))] : [.. sheet.Rows.Select(r => new WriteOffAmount(r.EquipmentId, r.Amount))], sheet.Version), "t", Later));
    }
    private static async Task<Equipment> GetAsync(TestBooks b, int id) => await DoAsync(b, async (_, db) => (await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(EquipmentService.Query(db))).Single(e => e.Id == id));
    private static async Task SellAsync(TestBooks b, int id, string date, decimal received)
    {
        var version = (await GetAsync(b, id)).Version;
        await DoAsync(b, s => s.DisposeAsync(id, new(DateOnly.Parse(date), received, received > 0 ? b.Id("Checking") : null, null, version), "t"));
    }
    private static async Task<IReadOnlyList<string>> ProblemsAsync(TestBooks b)
    {
        await using var db = b.Open();
        return [.. (await new ReportService(db).VerifyAsync()).Checks.Where(c => !c.Passed).Select(c => c.Detail)];
    }
    private static async Task<bool> PassedAsync(TestBooks b)
    {
        await using var db = b.Open();
        return (await new ReportService(db).VerifyAsync()).Passed;
    }
    private static async Task AssertSoundAsync(TestBooks b) => Assert.Empty(await ProblemsAsync(b));

    [Fact]
    public void Straight_line_counts_the_month_it_was_bought()
    {
        // $3,000 over 5 years, bought in October: 3 of 60 months, 12 a year, then the last 9.
        var (left, bought, amounts) = (300000L, new DateOnly(2027, 10, 20), new List<long>());
        for (var year = 2026; year <= 2034; year++)
        {
            var now = WriteOffs.Suggest(left, bought, 5, new(year, 12, 31));
            amounts.Add(now);
            left -= now;
        }
        Assert.Equal([0, 15000, 60000, 60000, 60000, 60000, 45000, 0, 0], amounts);
        Assert.Equal(0, left);
        // A year that ends in June: bought in the last month of it, so one month of 36.
        Assert.Equal(10000, WriteOffs.Suggest(360000, new(2027, 6, 30), 3, new(2027, 6, 30)));
        Assert.Equal(0, WriteOffs.Suggest(360000, new(2027, 7, 1), 3, new(2027, 6, 30)));
        // Its years are over, so whatever's left goes.
        // Half of 66.67 is 33.335, which rounds up.
        Assert.Equal(3334, WriteOffs.Suggest(6667, new(2026, 1, 1), 3, new(2027, 12, 31)));
        Assert.Equal(777, WriteOffs.Suggest(777, new(2010, 1, 1), 5, new(2027, 12, 31)));
        Assert.Equal(0, WriteOffs.Suggest(-5, new(2027, 1, 1), 5, new(2027, 12, 31)));
    }

    [Fact]
    public void Every_cost_and_life_comes_out_exactly()
    {
        foreach (var cost in new[] { 1L, 99, 100001, 333333, 1234567 })
            foreach (var life in new[] { 1, 3, 5, 7, 39 })
                for (var month = 1; month <= 12; month++)
                {
                    var left = cost;
                    for (var year = 2027; year <= 2027 + life; year++)
                    {
                        var now = WriteOffs.Suggest(left, new(2027, month, 15), life, new(year, 12, 31));
                        Assert.InRange(now, 0, left);
                        left -= now;
                    }
                    Assert.Equal(0, left);
                }
    }

    [Fact]
    public async Task A_purchase_waits_to_be_listed_until_all_of_it_is()
    {
        await using var b = await TestBooks.CreateAsync();
        var buy = await BuyAsync(b, "2027-03-05", 3000);
        var waiting = Assert.Single(await DoAsync(b, (_, db) => EquipmentService.UnlistedAsync(db)));
        Assert.Equal((buy.Id, 3000m, 0m), (waiting.SourceId, waiting.Amount, waiting.Earlier));
        var id = await SaveAsync(b, Item(b, buy.Id, "2027-03-05", 1800));
        Assert.Equal(1200, Assert.Single(await DoAsync(b, (_, db) => EquipmentService.UnlistedAsync(db))).Amount);
        Assert.Contains(await ProblemsAsync(b), p => p.Contains("$1,800.00") && p.Contains("$3,000.00"));
        await Assert.ThrowsAsync<LedgerException>(() => SaveAsync(b, Item(b, buy.Id, "2027-03-05", 1200.01m)));
        await SaveAsync(b, Item(b, buy.Id, "2027-03-05", 1200));
        await Assert.ThrowsAsync<LedgerException>(() => SaveAsync(b, Item(b, buy.Id, "2027-03-05", 1800.01m, version: 1), id));
        Assert.Empty(await DoAsync(b, (_, db) => EquipmentService.UnlistedAsync(db)));
        await AssertSoundAsync(b);
        // Listing it never touches the ledger.
        Assert.Equal(3000, (await b.BalancesAsync("2027-12-31"))["Furniture and Equipment"]);
    }

    [Fact]
    public async Task Old_equipment_brings_what_was_already_written_off()
    {
        await using var b = await TestBooks.CreateAsync();
        var old = await b.PostAsync(b.Entry("2025-12-31", ("Furniture and Equipment", 4200), ("Accumulated Depreciation", -1400), ("Opening Balance Equity", -2800)) with { Type = TransactionType.OpeningBalance });
        Assert.Equal((4200m, 1400m), (await DoAsync(b, (_, db) => EquipmentService.UnlistedAsync(db))) is [var u] ? (u.Amount, u.Earlier) : default);
        await SaveAsync(b, Item(b, old.Id, "2024-01-10", 4200, life: 6, earlier: 1400));
        await AssertSoundAsync(b);
        // $2,800 over the 4 years that are left.
        Assert.Equal(700, Assert.Single((await YearAsync(b, 2026)).Rows).Suggested);
    }

    [Fact]
    public async Task A_year_is_one_entry_that_can_be_changed_and_voided()
    {
        await using var b = await TestBooks.CreateAsync();
        var (a, c) = (await AddAsync(b, "2027-01-04", 3000), await AddAsync(b, "2027-07-01", 1000, life: null));
        Assert.Equal([600m, null], (await YearAsync(b, 2027)).Rows.Select(r => r.Suggested));
        await RecordAsync(b, 2027, (a, 600), (c, 1000));
        var balances = await b.BalancesAsync("2027-12-31");
        Assert.Equal((1600m, -1600m), (balances["Depreciation"], balances["Accumulated Depreciation"]));
        Assert.False((await b.BalancesAsync("2027-12-30")).ContainsKey("Depreciation"));
        await AssertSoundAsync(b);

        await RecordAsync(b, 2027, (a, 3000), (c, 250.50m));
        Assert.Equal(3250.50m, (await b.BalancesAsync("2027-12-31"))["Depreciation"]);
        Assert.Equal((0m, 749.50m), (Money.FromCents((await GetAsync(b, a)).Left), Money.FromCents((await GetAsync(b, c)).Left)));
        // Fully written off, so next year has only the other one.
        Assert.Equal([c], (await YearAsync(b, 2028)).Rows.Select(r => r.EquipmentId));
        await AssertSoundAsync(b);

        await DoAsync(b, async s => await s.VoidYearAsync(2027, (await s.YearAsync(2027, Later)).Version, "t", null));
        Assert.False((await b.BalancesAsync("2027-12-31")).ContainsKey("Depreciation"));
        Assert.Equal(300000, (await GetAsync(b, a)).Left);
        await RecordAsync(b, 2027, (a, 600));
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task Refuses_amounts_that_cant_be_right()
    {
        await using var b = await TestBooks.CreateAsync();
        var (a, late) = (await AddAsync(b, "2027-01-04", 3000), await AddAsync(b, "2028-02-01", 500));
        foreach (var bad in new (int, decimal)[][] { [(a, 3000.01m)], [(a, -1)], [(a, 0)], [(late, 1)], [(a, 1), (a, 1)], [(999, 1)], [(a, 1.001m)] }) await Assert.ThrowsAnyAsync<LedgerException>(() => RecordAsync(b, 2027, bad));
        await Assert.ThrowsAsync<LedgerException>(() => DoAsync(b, s => s.SaveYearAsync(2027, new([new(a, 1)]), "t", new(2027, 12, 30))));
        await RecordAsync(b, 2027, (a, 600));
        await Assert.ThrowsAsync<StaleRecordException>(() => DoAsync(b, s => s.SaveYearAsync(2027, new([new(a, 1)]), "t", Later)));
        // What's written off here holds the cost and the accounts in place.
        var source = (await GetAsync(b, a)).SourceId;
        foreach (var bad in new[] { Item(b, source, "2027-01-04", 599, version: 1), Item(b, source, "2027-01-04", 3000, earlier: 2400.01m, version: 1), Item(b, source, "2027-01-04", 3000, version: 1) with { CostAccountId = b.Id("Rent") } }) await Assert.ThrowsAsync<LedgerException>(() => SaveAsync(b, bad, a));
        await Assert.ThrowsAsync<LedgerException>(() => DoAsync(b, s => s.DeleteAsync(a, "t")));
        await DoAsync(b, s => s.DeleteAsync(late, "t"));
        var good = Item(b, source, "2027-01-04", 3000, version: 1);
        foreach (var bad in new[] { good with { Name = " " }, good with { LifeYears = 0 }, good with { EndValue = 3001 }, good with { Earlier = -1 }, good with { Cost = 0 }, good with { AssetAccountId = b.Id("Accumulated Depreciation") }, good with { WriteOffAccountId = b.Id("Furniture and Equipment") }, good with { CostAccountId = b.Id("Checking") } }) await Assert.ThrowsAsync<LedgerException>(() => SaveAsync(b, bad, a));
        await Assert.ThrowsAsync<StaleRecordException>(() => SaveAsync(b, good with { Version = 9 }, a));
    }

    [Theory]
    // $3,000 with $600 written off leaves $2,400.
    [InlineData(2500, 100)]
    [InlineData(2400, 0)]
    [InlineData(400, -2000)]
    [InlineData(0, -2400)]
    public async Task Selling_takes_it_off_the_books_with_the_right_gain(decimal received, decimal gain)
    {
        await using var b = await TestBooks.CreateAsync();
        var id = await AddAsync(b, "2027-01-04", 3000);
        await RecordAsync(b, 2027);
        await using (var look = b.Open()) Assert.True((await look.Transactions.SingleAsync(t => t.Type == TransactionType.WriteOff)).IsAdjusting);
        await SellAsync(b, id, "2028-04-10", received);
        var balances = await b.BalancesAsync("2028-12-31");
        Assert.Equal((-3000 + received, -gain), (balances["Checking"], balances.GetValueOrDefault("Gain or Loss on Equipment")));
        Assert.False(balances.ContainsKey("Furniture and Equipment") || balances.ContainsKey("Accumulated Depreciation"));
        await AssertSoundAsync(b);
        Assert.Empty((await YearAsync(b, 2028)).Rows);
        Assert.True(Assert.Single((await YearAsync(b, 2027)).Rows).IsLocked);

        // What was written off before the sale can't move while it's sold.
        await Assert.ThrowsAsync<LedgerException>(() => RecordAsync(b, 2027, (id, 500)));
        await Assert.ThrowsAsync<LedgerException>(() => DoAsync(b, async s => await s.VoidYearAsync(2027, (await s.YearAsync(2027, Later)).Version, "t", null)));
        await Assert.ThrowsAsync<LedgerException>(() => SellAsync(b, id, "2028-05-10", 1));

        await DoAsync(b, async s => await s.UndoDisposalAsync(id, (await GetAsync(b, id)).Version, "t", null));
        balances = await b.BalancesAsync("2028-12-31");
        Assert.Equal((3000m, -600m, -3000m), (balances["Furniture and Equipment"], balances["Accumulated Depreciation"], balances["Checking"]));
        await SellAsync(b, id, "2028-06-01", received);
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task Refuses_a_sale_that_doesnt_fit()
    {
        await using var b = await TestBooks.CreateAsync();
        var id = await AddAsync(b, "2027-01-04", 3000);
        await Assert.ThrowsAsync<LedgerException>(() => SellAsync(b, id, "2027-01-03", 10));
        await RecordAsync(b, 2027);
        await Assert.ThrowsAsync<LedgerException>(() => SellAsync(b, id, "2027-12-31", 10));
        await Assert.ThrowsAsync<LedgerException>(() => SellAsync(b, id, "2028-01-31", -1));
        await Assert.ThrowsAsync<LedgerException>(() => DoAsync(b, s => s.DisposeAsync(id, new(new(2028, 1, 31), 10, b.Id("Credit Card"), null, 1), "t")));
        await b.CloseThroughAsync("2028-02-28");
        await Assert.ThrowsAsync<ClosedPeriodException>(() => SellAsync(b, id, "2028-01-31", 10));
        Assert.False((await GetAsync(b, id)).IsGone);
    }

    [Fact]
    public async Task Cash_flow_keeps_a_sale_apart_from_depreciation()
    {
        await using var b = await TestBooks.CreateAsync();
        var (sold, kept) = (await AddAsync(b, "2027-01-04", 3000), await AddAsync(b, "2027-01-04", 1000));
        await RecordAsync(b, 2027);
        await SellAsync(b, sold, "2028-04-10", 2500);
        await RecordAsync(b, 2028);
        await using var db = b.Open();
        var report = await new ReportService(db).CreateAsync(ReportKind.CashFlow, new(new(2028, 12, 31), new(2028, 1, 1)));
        decimal? Row(string label) => report.Rows.SingleOrDefault(r => r.Texts[^1] == label)?.Values[0];
        // Only the thing still owned was written off in 2028; the sale brought in exactly what was received.
        Assert.Equal((-100m, 200m, -100m, 2500m, 2500m, 2500m), (Row("Net income (profit)"), Row("Depreciation, which uses no cash"), Row("Gain or loss on equipment, which is counted below"), Row("Equipment sold"), Row("Cash from equipment"), Row("Change in cash")));
    }

    [Fact]
    public async Task Home_mentions_whats_missing()
    {
        await using var b = await TestBooks.CreateAsync();
        async Task<List<BookTask>> TasksAsync(string on, bool isHome = true)
        {
            await using var db = b.Open();
            var (day, reports) = (DateOnly.Parse(on), new ReportService(db));
            return [.. (isHome ? (await reports.OverviewAsync(day)).Tasks : (await reports.MonthEndAsync(day.Year, day.Month)).Tasks).Where(t => t.Kind is TaskKind.Equipment or TaskKind.WriteOff && t.Count > 0)];
        }
        var buy = await BuyAsync(b, "2027-03-05", 3000);
        // Someone who keeps no list is told once, for the month it was bought.
        Assert.Empty(await TasksAsync("2028-01-15"));
        Assert.Equal(TaskKind.Equipment, Assert.Single(await TasksAsync("2027-03-31", false)).Kind);
        await SaveAsync(b, Item(b, buy.Id, "2027-03-05", 2000));
        Assert.Equal(1000, Assert.Single(await TasksAsync("2027-12-30")).Amount);
        await SaveAsync(b, Item(b, buy.Id, "2027-03-05", 1000, life: null));
        Assert.Empty(await TasksAsync("2027-12-30"));
        // 10 of 60 months of $2,000; the other waits for the accountant.
        var due = Assert.Single(await TasksAsync("2028-01-15"));
        Assert.Equal((TaskKind.WriteOff, 2, 333.33m, "2027"), (due.Kind, due.Count, due.Amount, due.Names[0]));
        await RecordAsync(b, 2027);
        Assert.Empty(await TasksAsync("2028-01-15"));
    }

    [Fact]
    public async Task Verify_notices_when_the_list_and_the_ledger_part()
    {
        await using var b = await TestBooks.CreateAsync();
        var id = await AddAsync(b, "2027-01-04", 3000);
        await RecordAsync(b, 2027);
        await using (var db = b.Open()) { db.WriteOffs.Single().Cents--; await db.SaveChangesAsync(); }
        Assert.Contains("1 don't agree with their entries.", await ProblemsAsync(b));
        Assert.False(await PassedAsync(b));
        await using (var db = b.Open()) { db.WriteOffs.Single().Cents++; await db.SaveChangesAsync(); }
        await AssertSoundAsync(b);
        // Depreciation by journal entry leaves the list behind.
        await b.PostAsync(b.Entry("2028-12-31", ("Depreciation", 50), ("Accumulated Depreciation", -50)));
        Assert.Contains("$650.00", Assert.Single(await ProblemsAsync(b)));
        // That's a reminder, so it never stands in the way of a backup or a restore.
        Assert.True(await PassedAsync(b));
        await b.Backups.RestoreAsync(b.Backups.PathOf(b.Backups.Create(BackupKind.Manual).Name), "t");
        Assert.Contains("$650.00", Assert.Single(await ProblemsAsync(b)));
    }
}
