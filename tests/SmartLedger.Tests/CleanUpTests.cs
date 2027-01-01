using System.Net;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;
using Shop = SmartLedger.Tests.PaymentTests.Shop;

namespace SmartLedger.Tests;

public class CleanUpTests
{
    private static readonly DateOnly Today = new(2028, 3, 1);
    private static async Task<T> DoAsync<T>(Shop s, Func<LedgerDb, CleanUpService, Task<T>> work) { await using var db = s.Books.Open(); return await work(db, new CleanUpService(db, new LedgerService(db))); }
    private static Task<CleanUpList> ListAsync(Shop s, DateOnly? today = null) => DoAsync(s, (_, x) => x.GetAsync(today ?? Today));
    private static async Task<(int Id, decimal Amount)[]> OfAsync(Shop s, CleanUpKind kind, DateOnly? today = null) => [.. (await ListAsync(s, today)).Groups.SingleOrDefault(g => g.Kind == kind)?.Items.Select(i => (i.Id, i.Amount)) ?? []];
    private static Task MarkAsync(Shop s, CleanUpKind kind, int id, decimal amount, bool fine = true, DateOnly? today = null) => DoAsync(s, async (_, x) => { await x.MarkAsync(new(kind, id, amount, fine), today ?? Today, "t"); return 0; });
    private static Task ImportedAsync(Shop s, params int[] ids) => DoAsync(s, async (db, _) => { var import = new HistoryImport(); db.ImportedEntries.AddRange(ids.Select(i => new ImportedEntry { Id = i, Key = $"k{i}", Import = import })); return await db.SaveChangesAsync(); });
    private static Task<int> SpendAsync(Shop s, string date, string account, decimal amount, int? vendor = null, bool refund = false) => DoAsync(s, (db, _) => new SpendingService(db, new(db)).CreateAsync(new ExpenseInput(DateOnly.Parse(date), vendor, s.Books.Id("Checking"), refund, "", "", [new(s.Books.Id(account), "", amount)]), "t"));
    private static Task<int> VendorAsync(Shop s) => DoAsync(s, async (db, _) => { var v = new Vendor { Name = "Airline" }; db.Vendors.Add(v); await db.SaveChangesAsync(); return v.Id; });

    [Fact]
    public async Task Clean_books_have_nothing_to_look_at()
    {
        await using var s = await Shop.OpenAsync();
        var a = await s.InvoiceAsync("2028-01-10", 500);
        await s.PayAsync(s.Money("2028-01-20", 500, "Checking", (a, 500)));
        await SpendAsync(s, "2028-01-21", "Rent", 100);
        var list = await ListAsync(s);
        Assert.Equal((0, 0, 0), (list.Count, list.Groups.Count, list.Fine.Count));
    }

    [Fact]
    public async Task Old_unpaid_invoices_are_listed_until_they_are_paid_or_written_off()
    {
        await using var s = await Shop.OpenAsync();
        var (old, edge, paid) = (await s.InvoiceAsync("2026-02-28", 500), await s.InvoiceAsync("2027-03-01", 70), await s.InvoiceAsync("2026-02-28", 90));
        await s.PayAsync(s.Money("2026-04-01", 90, "Checking", (paid, 90)));
        await s.PayAsync(s.Money("2026-04-01", 100, "Checking", (old, 100)));
        Assert.Equal([(old, 400m)], await OfAsync(s, CleanUpKind.OldUnpaid)); // due a year ago today isn't more than a year
        Assert.Equal([(edge, 70m), (old, 400m)], await OfAsync(s, CleanUpKind.OldUnpaid, Today.AddDays(1)));
        await DoAsync(s, (db, _) => new UncollectedService(db, new(db)).WriteOffAsync(old, new(new(2026, 12, 1), 400, ""), "t"));
        Assert.Empty((await ListAsync(s)).Groups); // the write-off isn't unused credit either
    }

    [Fact]
    public async Task Unused_credit_and_checks_left_in_the_drawer_are_listed_once_they_are_old()
    {
        await using var s = await Shop.OpenAsync();
        var a = await s.InvoiceAsync("2027-12-01", 500);
        var extra = await s.PayAsync(s.Money("2027-12-31", 550, "Checking", (a, 500)));
        var memo = await s.InvoiceAsync("2027-12-31", 30, type: TransactionType.CreditMemo);
        var check = await s.PayAsync(s.Money("2027-12-31", 20, "Undeposited Funds"));
        var banked = await s.PayAsync(s.Money("2027-12-31", 25, "Undeposited Funds"));
        await s.DepositAsync(s.ToBank("2028-01-02", banked));
        Assert.Empty((await ListAsync(s, new(2028, 2, 29))).Groups); // 60 days
        Assert.Equal([(extra, 50m), (memo, 30m), (banked, 25m), (check, 20m)], await OfAsync(s, CleanUpKind.UnusedCredit));
        Assert.Equal([(check, 20m)], await OfAsync(s, CleanUpKind.NeverDeposited));
        var b = await s.InvoiceAsync("2028-02-01", 50);
        await s.SellAsync(async x => { await x.ApplyCreditAsync(extra, b, 50, new(2028, 2, 1), "t", null); return 0; });
        Assert.DoesNotContain((extra, 50m), await OfAsync(s, CleanUpKind.UnusedCredit));
    }

    [Fact]
    public async Task Look_alikes_are_listed_only_when_one_came_from_the_old_books()
    {
        await using var s = await Shop.OpenAsync();
        var vendor = await VendorAsync(s);
        int[] same = [await SpendAsync(s, "2025-02-01", "Travel", 40, vendor), await SpendAsync(s, "2025-02-01", "Meals", 40, vendor), await SpendAsync(s, "2025-02-01", "Travel", 40, vendor)];
        foreach (var (date, amount, who, refund) in new[] { ("2025-02-02", 40m, (int?)vendor, false), ("2025-02-01", 41m, vendor, false), ("2025-02-01", 40m, null, false), ("2025-02-01", 40m, null, false), ("2025-02-01", 40m, vendor, true) }) await SpendAsync(s, date, "Travel", amount, who, refund);
        Assert.Empty(await OfAsync(s, CleanUpKind.LooksTwice)); // you typed them in yourself
        await ImportedAsync(s, same[1]);
        var found = (await ListAsync(s)).Groups.Single(g => g.Kind == CleanUpKind.LooksTwice);
        Assert.Equal([(same[1], (int?)same[0]), (same[2], same[0])], found.Items.Select(i => (i.Id, i.OtherId)).Order());
        // The same goes for payments, and a void one is no copy of anything.
        var (first, second) = (await s.PayAsync(s.Money("2026-02-01", 15, "Checking")), await s.PayAsync(s.Money("2026-02-01", 15, "Checking")));
        await ImportedAsync(s, second);
        Assert.Contains((second, 15m), await OfAsync(s, CleanUpKind.LooksTwice));
        await DoAsync(s, async (db, _) => { await new PaymentService(db, new(db)).VoidAsync(first, 1, "t", null); return 0; });
        Assert.DoesNotContain((second, 15m), await OfAsync(s, CleanUpKind.LooksTwice));
        await DoAsync(s, async (db, _) => { foreach (var id in same[1..]) await new SpendingService(db, new(db)).VoidAsync(id, 1, "t", null); return 0; });
        Assert.Empty(await OfAsync(s, CleanUpKind.LooksTwice));
    }

    [Fact]
    public async Task Entries_and_accounts_that_look_wrong_are_listed()
    {
        await using var s = await Shop.OpenAsync();
        await s.PostAsyncTo("2028-02-01", ("Checking", 500), ("Common Stock", -500));
        var vague = await SpendAsync(s, "2028-02-01", "Uncategorized Expense", 12.34m);
        await SpendAsync(s, "2028-02-01", "Rent", 100);
        await SpendAsync(s, "2028-02-02", "Rent", 130, refund: true);
        var list = await ListAsync(s);
        Assert.Equal([CleanUpKind.NoCategory, CleanUpKind.CostBelowZero], list.Groups.Select(g => g.Kind));
        Assert.Equal([(vague, 12.34m)], await OfAsync(s, CleanUpKind.NoCategory));
        Assert.Equal([(s.Books.Id("Rent"), 30m)], await OfAsync(s, CleanUpKind.CostBelowZero));
        await s.PostAsyncTo("2028-02-03", ("Consulting Income", 5), ("Checking", -5));
        await SpendAsync(s, "2028-02-04", "Travel", 600);
        Assert.Equal([(s.Books.Id("Consulting Income"), 5m)], await OfAsync(s, CleanUpKind.IncomeBelowZero));
        Assert.Equal([(s.Books.Id("Checking"), 87.34m)], await OfAsync(s, CleanUpKind.BankBelowZero));
        // The account that stands in for the old bank is never a real balance.
        await DoAsync(s, async (db, _) => { (await db.Accounts.SingleAsync(a => a.Name == "Checking")).Role = SystemRole.OldBooks; return await db.SaveChangesAsync(); });
        Assert.Empty(await OfAsync(s, CleanUpKind.BankBelowZero));
    }

    [Fact]
    public async Task Marked_as_fine_it_stays_away_until_the_amount_changes()
    {
        await using var s = await Shop.OpenAsync();
        var (a, b) = (await s.InvoiceAsync("2026-02-01", 500), await s.InvoiceAsync("2026-02-01", 60));
        var before = await s.Books.BalancesAsync("2028-12-31");
        await Assert.ThrowsAsync<StaleRecordException>(() => MarkAsync(s, CleanUpKind.OldUnpaid, a, 499)); // not the amount that's listed
        await Assert.ThrowsAsync<StaleRecordException>(() => MarkAsync(s, CleanUpKind.LooksTwice, a, 500)); // not on that list
        await MarkAsync(s, CleanUpKind.OldUnpaid, a, 500);
        await MarkAsync(s, CleanUpKind.OldUnpaid, a, 500); // twice does no harm
        var list = await ListAsync(s);
        Assert.Equal((1, b, a), (list.Count, list.Groups.Single().Items.Single().Id, list.Fine.Single().Items.Single().Id));
        Assert.Equal(before, await s.Books.BalancesAsync("2028-12-31")); // the books don't change
        await s.PayAsync(s.Money("2026-04-01", 100, "Checking", (a, 100)));
        Assert.Equal([(a, 400m), (b, 60m)], await OfAsync(s, CleanUpKind.OldUnpaid));
        await MarkAsync(s, CleanUpKind.OldUnpaid, a, 400);
        Assert.Equal(1, (await ListAsync(s)).Count);
        await MarkAsync(s, CleanUpKind.OldUnpaid, a, 400, fine: false);
        Assert.Equal(2, (await ListAsync(s)).Count);
        Assert.Equal(["Marked as fine", "Marked as fine", "Marked as fine", "Listed again"], (await s.Books.AuditAsync()).Where(x => x.EntityType == "CleanUp").Select(x => x.Action));
    }

    [Fact]
    public async Task Home_mentions_it_only_after_a_move()
    {
        await using var s = await Shop.OpenAsync();
        var old = await s.InvoiceAsync("2026-02-01", 500);
        async Task<BookTask?> TaskAsync() => await DoAsync(s, async (db, _) => (await new ReportService(db).OverviewAsync(Today)).Tasks.SingleOrDefault(t => t.Kind == TaskKind.CleanUp));
        Assert.Null(await TaskAsync());
        await ImportedAsync(s, old);
        Assert.Equal(1, (await TaskAsync())?.Count);
        await MarkAsync(s, CleanUpKind.OldUnpaid, old, 500);
        Assert.Null(await TaskAsync());
    }

    [Fact]
    public async Task The_page_can_be_read_and_marked()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var (_, id) = await PayLinkTests.InvoiceAsync(owner, date: DateTime.Today.AddYears(-2).ToString("yyyy-MM-dd"));
        var group = (await owner.GetAsync("/api/clean-up")).GetProperty("groups")[0];
        Assert.Equal(("OldUnpaid", 1, 200m, id, "Invoice"), (group.GetProperty("kind").GetString(), group.GetProperty("count").GetInt32(), group.GetProperty("amount").GetDecimal(), group.GetProperty("items")[0].GetProperty("id").GetInt32(), group.GetProperty("items")[0].GetProperty("type").GetString()));
        Assert.Equal(0, (await owner.ExpectAsync(HttpStatusCode.OK, HttpMethod.Put, "/api/clean-up", new { kind = "OldUnpaid", id, amount = 200m, isFine = true })).GetProperty("count").GetInt32());
    }
}

internal static class CleanUpShop
{
    public static Task<LedgerTransaction> PostAsyncTo(this Shop s, string date, params (string, decimal)[] lines) => s.Books.PostAsync(s.Books.Entry(date, lines));
}
