using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;
using Shop = SmartLedger.Tests.PaymentTests.Shop;

namespace SmartLedger.Tests;

public class TagTests
{
    private static async Task<T> DoAsync<T>(Shop s, Func<LedgerDb, LedgerService, Task<T>> work) { await using var db = s.Books.Open(); return await work(db, new LedgerService(db)); }
    private static Task<int> TagAsync(Shop s, string name, int? id = null, bool isActive = true) => DoAsync(s, (db, l) => new TagService(db, l).SaveAsync(id, new(name, isActive), "t"));
    private static Task<List<TagInfo>> TagsAsync(Shop s) => DoAsync(s, (db, l) => new TagService(db, l).ListAsync());
    private static Task DeleteAsync(Shop s, int id) => DoAsync(s, async (db, l) => { await new TagService(db, l).DeleteAsync(id, "t"); return 0; });
    private static Task<LedgerException> RefusedAsync(Func<Task> work) => Assert.ThrowsAnyAsync<LedgerException>(work);
    private static async Task<Report> ReportAsync(Shop s, bool cash, int? tag = null, ReportCompare compare = ReportCompare.None, ReportKind kind = ReportKind.ProfitAndLoss, int? account = null, string from = "2027-03-01", string to = "2027-03-31")
    {
        await using var db = s.Books.Open();
        return await new ReportService(db).CreateAsync(kind, new(DateOnly.Parse(to), DateOnly.Parse(from), cash, compare, account, TagId: tag));
    }
    private static decimal?[] Row(Report r, string label) => [.. r.Rows.Last(x => x.Texts[0] == label).Values];
    private static SalesLineInput Line(Shop s, decimal amount, int? tag, string account = "Consulting Income") => new(null, "Work", 1, amount, s.Books.Id(account), false, TagId: tag);
    private static SalesInput Sale(Shop s, string date, params SalesLineInput[] lines) => new(s.Acme, "", DateOnly.Parse(date), DateOnly.Parse(date), "", "", "", 0, lines);
    private static ExpenseInput Spend(Shop s, string date, params (string Account, decimal Amount, int? Tag)[] lines) => new(DateOnly.Parse(date), null, s.Books.Id("Checking"), false, "", "", [.. lines.Select(l => new ExpenseLineInput(s.Books.Id(l.Account), "", l.Amount, TagId: l.Tag))]);

    private sealed record Setup(int Training, int Advice, int Invoice, int Expense, int Bill);

    /// <summary>Worked out by hand.  The invoice is a quarter paid, and the bill three tenths.</summary>
    private static async Task<Setup> FillAsync(Shop s)
    {
        var (t, a) = (await TagAsync(s, " Training "), await TagAsync(s, "Advice"));
        // A line of zero isn't posted, so the lines after it sit one place earlier in the ledger.
        var invoice = await s.SellAsync(x => x.CreateAsync(TransactionType.Invoice, Sale(s, "2027-03-01", Line(s, 0, null), Line(s, 300, t), Line(s, 600, a), Line(s, 100, null)), "t"));
        await s.PayAsync(s.Money("2027-03-20", 250, "Checking", (invoice, 250)));
        var expense = await DoAsync(s, (db, l) => new SpendingService(db, l).CreateAsync(Spend(s, "2027-03-05", ("Computer and Software", 40, t), ("Office Supplies", 60, null)), "t"));
        var bill = await DoAsync(s, async (db, l) =>
        {
            var vendor = new Vendor { Name = "Landlord" };
            db.Vendors.Add(vendor);
            await db.SaveChangesAsync();
            var bills = new BillService(db, l);
            var id = await bills.CreateAsync(new(vendor.Id, false, "", new(2027, 3, 6), new(2027, 4, 6), "", [new(s.Books.Id("Rent"), "", 200, TagId: a), new(s.Books.Id("Rent"), "", 100, TagId: t)]), "t");
            await bills.PayAsync(new(new(2027, 3, 25), s.Books.Id("Checking"), "", "", [new(id, 90)]), "t");
            return id;
        });
        await DoAsync(s, (_, l) => l.PostAsync(new(TransactionType.Journal, new(2027, 3, 10), "", "", [new(s.Books.Id("Computer and Software"), 2000, null, a), new(s.Books.Id("Checking"), -2000)]), "t"));
        return new(t, a, invoice, expense, bill);
    }

    [Fact]
    public async Task Each_tag_gets_its_own_share_on_both_bases()
    {
        await using var s = await Shop.OpenAsync();
        var x = await FillAsync(s);
        var billed = await ReportAsync(s, false, compare: ReportCompare.ByTag);
        Assert.Equal(["Advice", "Training", "No tag", "Total"], billed.Columns.Select(c => c.Label));
        Assert.Equal([x.Advice, x.Training, 0, null], billed.Columns.Select(c => c.TagId));
        Assert.Equal([600, 300, 100, 1000], Row(billed, "Consulting Income"));
        Assert.Equal([200, 100, 0, 300], Row(billed, "Rent"));
        Assert.Equal([20, 40, 0, 60], Row(billed, "Computer and Software"));
        Assert.Equal([380, 160, 40, 580], Row(billed, "Net income (profit)"));
        var paid = await ReportAsync(s, true, compare: ReportCompare.ByTag);
        Assert.Equal([150, 75, 25, 250], Row(paid, "Consulting Income"));
        Assert.Equal([60, 30, 0, 90], Row(paid, "Rent"));
        Assert.Equal([70, 5, -35, 40], Row(paid, "Net income (profit)"));
        // One tag alone is the same as its column, and the whole is the same as without tags.
        foreach (var (cash, all) in new[] { (false, billed), (true, paid) })
        {
            foreach (var (tag, i) in new[] { (x.Advice, 0), (x.Training, 1), (0, 2) }) Assert.Equal(Row(all, "Net income (profit)")[i], Row(await ReportAsync(s, cash, tag), "Net income (profit)")[0]);
            Assert.Equal(Row(all, "Net income (profit)")[3], Row(await ReportAsync(s, cash), "Net income (profit)")[0]);
        }
        Assert.Equal("Profit & Loss, Training", (await ReportAsync(s, true, x.Training)).Title);
        await s.CheckAsync();
    }

    [Fact]
    public async Task The_entries_behind_a_tag_add_up_to_it()
    {
        await using var s = await Shop.OpenAsync();
        var x = await FillAsync(s);
        foreach (var (cash, tag, total) in new[] { (true, x.Training, 30m), (false, x.Training, 100m), (true, x.Advice, 60m), (false, x.Advice, 200m) })
            Assert.Equal(total, (await ReportAsync(s, cash, tag, kind: ReportKind.GeneralLedger, account: s.Books.Id("Rent"))).Rows.Last().Values[0]);
        // The bank has no tags, so its ledger would be mostly missing.
        Assert.Empty((await ReportAsync(s, true, x.Training, kind: ReportKind.GeneralLedger, account: s.Books.Id("Checking"))).Rows);
        // Other reports leave tags alone.
        Assert.Equal("Cash Flow", (await ReportAsync(s, true, x.Training, kind: ReportKind.CashFlow)).Title);
        Assert.Equal(Row(await ReportAsync(s, true, kind: ReportKind.CashFlow), "Net income (profit)"), Row(await ReportAsync(s, true, x.Training, ReportCompare.ByTag, ReportKind.CashFlow), "Net income (profit)"));
    }

    [Fact]
    public async Task A_tag_can_change_and_only_the_split_moves()
    {
        await using var s = await Shop.OpenAsync();
        var x = await FillAsync(s);
        await s.SellAsync(async v => { var number = await s.Books.Open().Transactions.Where(t => t.Id == x.Invoice).Select(t => t.Number).SingleAsync(); return await v.UpdateAsync(TransactionType.Invoice, x.Invoice, Sale(s, "2027-03-01", Line(s, 300, x.Advice), Line(s, 600, x.Advice), Line(s, 100, null)) with { Number = number, Version = 1 }, "t"); });
        await DoAsync(s, (db, l) => new SpendingService(db, l).UpdateAsync(x.Expense, Spend(s, "2027-03-05", ("Computer and Software", 40, null), ("Office Supplies", 60, x.Training)) with { Version = 1 }, "t"));
        Assert.Equal([680, -160, 60, 580], Row(await ReportAsync(s, false, compare: ReportCompare.ByTag), "Net income (profit)"));
        await s.SellAsync(async v => { await v.VoidAsync(TransactionType.Invoice, x.Invoice, 2, "t", null); return 0; });
        Assert.Equal([-220, -160, -40, -420], Row(await ReportAsync(s, false, compare: ReportCompare.ByTag), "Net income (profit)"));
        await s.CheckAsync();
    }

    [Fact]
    public async Task A_credit_memo_lowers_the_tag_it_names()
    {
        await using var s = await Shop.OpenAsync();
        var (t, a) = (await TagAsync(s, "Training"), await TagAsync(s, "Advice"));
        var invoice = await s.SellAsync(x => x.CreateAsync(TransactionType.Invoice, Sale(s, "2027-03-01", Line(s, 100, t), Line(s, 200, a)), "t"));
        var credit = await s.SellAsync(x => x.CreateAsync(TransactionType.CreditMemo, Sale(s, "2027-03-02", Line(s, 60, t)), "t"));
        await s.SellAsync(async x => { await x.ApplyCreditAsync(credit, invoice, 60, new(2027, 3, 3), "t", null); return 0; });
        Assert.Equal([200, 40, 240], Row(await ReportAsync(s, false, compare: ReportCompare.ByTag), "Consulting Income"));
        // On the cash basis, 60 of the invoice counts (20 and 40), less the credit.
        Assert.Equal([40, -40, 0], Row(await ReportAsync(s, true, compare: ReportCompare.ByTag), "Consulting Income"));
        await s.CheckAsync();
    }

    [Fact]
    public async Task Tags_are_kept_in_order()
    {
        await using var s = await Shop.OpenAsync();
        var x = await FillAsync(s);
        var spare = await TagAsync(s, "Spare");
        Assert.Equal([("Advice", true), ("Spare", false), ("Training", true)], (await TagsAsync(s)).Select(t => (t.Name, t.InUse)));
        foreach (var name in new[] { "", " ", "training", "No tag", "total", new string('x', 41) }) await RefusedAsync(() => TagAsync(s, name));
        await TagAsync(s, "Teaching", x.Training, false);
        Assert.Equal("Teaching", (await ReportAsync(s, false, compare: ReportCompare.ByTag)).Columns[1].Label); // hidden, but its money still shows
        Assert.Contains("in use", (await RefusedAsync(() => DeleteAsync(s, x.Training))).Message);
        await DeleteAsync(s, spare);
        await RefusedAsync(() => s.SellAsync(v => v.CreateAsync(TransactionType.Invoice, Sale(s, "2027-03-01", Line(s, 5, spare)), "t")));
        await RefusedAsync(() => ReportAsync(s, false, spare));
        // A saved report or a project holds on to its tag too.
        var (held, mine) = (await TagAsync(s, "Held"), await TagAsync(s, "Mine"));
        await DoAsync(s, (db, _) => new SavedReportService(db, new(db)).SaveAsync(null, new("R", ReportKind.ProfitAndLoss, ReportDates.ThisYear, null, null, true, ReportCompare.None, false, null, [], TagId: held), "t"));
        await DoAsync(s, (db, l) => new ProjectService(db, l).SaveAsync(null, new(s.Acme, "P", ProjectBilling.Hourly, 100, null, null, null, "", true, mine), "t"));
        await RefusedAsync(() => DeleteAsync(s, held));
        await RefusedAsync(() => DeleteAsync(s, mine));
        var saved = (await DoAsync(s, (db, _) => new SavedReportService(db, new(db)).ListAsync(new(2027, 5, 1)))).Single();
        Assert.Equal(held, saved.TagId);
        var (_, set) = await DoAsync(s, async (db, _) =>
        {
            var reports = new SavedReportService(db, new(db));
            await reports.SaveSetAsync(null, new("Month end", [saved.Id]), "t");
            return await reports.RunSetAsync((await reports.SetsAsync()).Single().Id, new(2027, 5, 1));
        });
        Assert.DoesNotContain(set.Single().Rows, r => r.Texts[0] == "Consulting Income"); // nothing has that tag
    }

    [Fact]
    public async Task Billing_a_project_uses_its_tag()
    {
        await using var s = await Shop.OpenAsync();
        var tag = await TagAsync(s, "Training");
        var lines = await DoAsync(s, async (db, l) =>
        {
            var project = await new ProjectService(db, l).SaveAsync(null, new(s.Acme, "Course", ProjectBilling.Fixed, null, 500, null, null, "", true, tag), "t");
            return await new BillingService(db).DraftAsync(new(s.Acme, BillingDetail.Service, [], [], [new(project, null, 50)], []), new(2027, 3, 1));
        });
        Assert.Equal((250, tag), (lines.Single().Rate, lines.Single().TagId));
    }

    [Fact]
    public async Task Repeating_entries_keep_their_tags()
    {
        await using var s = await Shop.OpenAsync();
        var tag = await TagAsync(s, "Training");
        var today = DateOnly.FromDateTime(DateTime.Today);
        await DoAsync(s, async (db, l) =>
        {
            var recurring = new RecurringService(db, l, new SalesService(db, l));
            await recurring.SaveAsync(null, new(Every.Year, null, true, Sale(s, today.ToString("yyyy-MM-dd"), Line(s, 100, tag)) with { Number = "Yearly" }), "t");
            await recurring.RunAsync(today);
            var costs = new RecurringExpenseService(db, l, new SpendingService(db, l));
            await costs.SaveAsync(null, new("Tool", null, s.Books.Id("Checking"), "", false, Every.Year, today, null, true, [new(s.Books.Id("Computer and Software"), "", 30, TagId: tag)]), "t");
            await costs.RunAsync(today);
            return 0;
        });
        var day = today.ToString("yyyy-MM-dd");
        Assert.Equal(70, Row(await ReportAsync(s, false, tag, from: day, to: day), "Net income (profit)")[0]);
        await s.CheckAsync();
    }

    [Theory]
    [InlineData("UPDATE Lines SET TagId = NULL WHERE LineNumber = 3 AND TransactionId = {0}", "Invoice")]
    [InlineData("UPDATE ExpenseLine SET TagId = NULL WHERE ExpenseId = {0}", "Expense")]
    [InlineData("UPDATE BillLines SET TagId = NULL WHERE BillId = {0}", "Bill")]
    public async Task Verify_Books_notices_a_tag_that_differs(string sql, string which)
    {
        await using var s = await Shop.OpenAsync();
        var x = await FillAsync(s);
        await using var db = s.Books.Open();
        await db.Database.ExecuteSqlRawAsync(sql, which == "Invoice" ? x.Invoice : which == "Expense" ? x.Expense : x.Bill);
        Assert.Contains((await new ReportService(db).VerifyAsync()).Checks, c => !c.Passed && c.Name.StartsWith("Tags"));
    }

    [Fact]
    public async Task Any_mix_of_entries_still_adds_up()
    {
        await using var s = await Shop.OpenAsync();
        var random = new Random(6);
        int?[] tags = [null, await TagAsync(s, "A"), await TagAsync(s, "B"), await TagAsync(s, "C")];
        int? Any() => tags[random.Next(tags.Length)];
        decimal Amount() => random.Next(1, 90_000) / 100m;
        for (var i = 0; i < 40; i++)
        {
            var day = new DateOnly(2027, 1, 1).AddDays(random.Next(300));
            var lines = Enumerable.Range(0, random.Next(1, 6)).Select(_ => Line(s, random.Next(6) == 0 ? 0 : Amount(), Any())).Append(Line(s, 1, Any())).ToArray();
            if (random.Next(2) == 0) { await DoAsync(s, (db, l) => new SpendingService(db, l).CreateAsync(Spend(s, day.ToString("yyyy-MM-dd"), [.. lines.Select(l => ("Office Supplies", l.Rate + 0.01m, l.TagId))]), "t")); continue; }
            var invoice = await s.SellAsync(x => x.CreateAsync(TransactionType.Invoice, Sale(s, day.ToString("yyyy-MM-dd"), lines), "t"));
            var total = lines.Sum(l => l.Rate);
            for (var left = total; left > 0 && random.Next(4) > 0;)
            {
                var part = Math.Min(left, decimal.Round(total / random.Next(1, 4), 2));
                await s.PayAsync(s.Money(day.AddDays(random.Next(60)).ToString("yyyy-MM-dd"), part, "Checking", (invoice, part)));
                left -= part;
            }
        }
        foreach (var cash in new[] { true, false })
        {
            var r = await ReportAsync(s, cash, compare: ReportCompare.ByTag, from: "2027-01-01", to: "2027-12-31");
            Assert.Equal(5, r.Columns.Count);
            Assert.All(r.Rows.Where(x => x.Values[^1] is not null), x => Assert.Equal(x.Values[^1], x.Values.SkipLast(1).Sum()));
            Assert.Equal(Row(r, "Net income (profit)")[^1], Row(await ReportAsync(s, cash, from: "2027-01-01", to: "2027-12-31"), "Net income (profit)")[0]);
        }
        await s.CheckAsync();
    }
}
