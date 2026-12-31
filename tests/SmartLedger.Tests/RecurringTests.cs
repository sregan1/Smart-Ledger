using System.Net;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;
using Shop = SmartLedger.Tests.PaymentTests.Shop;

namespace SmartLedger.Tests;

public class RecurringTests
{
    private static async Task<T> DoAsync<T>(Shop s, Func<RecurringService, Task<T>> work)
    {
        await using var db = s.Books.Open();
        var ledger = new LedgerService(db);
        return await work(new RecurringService(db, ledger, new SalesService(db, ledger)));
    }
    private static Task DoAsync(Shop s, Func<RecurringService, Task> work) => DoAsync(s, async r => { await work(r); return 0; });
    private static Task<int> RunAsync(Shop s, string today) => DoAsync(s, r => r.RunAsync(DateOnly.Parse(today)));
    private static Task<LedgerException> RefusedAsync(Func<Task> work) => Assert.ThrowsAnyAsync<LedgerException>(work);

    private static RecurringInput Input(Shop s, string first, Every every = Every.Month, string? last = null, bool active = true, string text = "Support, {Month}", decimal rate = 2000, string name = "Support", int dueDays = 30, int version = 0, int? project = null) =>
        new(every, last is null ? null : DateOnly.Parse(last), active, new(s.Acme, name, DateOnly.Parse(first), DateOnly.Parse(first).AddDays(dueDays), "Net 30", "Acme Inc", "Thanks for {Year}", 0, [new(null, text, 1, rate, s.Books.Id("Consulting Income"), false, project)], version));
    private static Task<int> AddAsync(Shop s, RecurringInput input) => DoAsync(s, r => r.SaveAsync(null, input, "t"));
    private static async Task<List<SalesDocument>> MadeAsync(Shop s) { await using var db = s.Books.Open(); return await db.Sales.AsNoTracking().Include(x => x.Lines).Include(x => x.Transaction).OrderBy(x => x.Transaction.Date).ThenBy(x => x.Id).ToListAsync(); }
    private static async Task<string[]> DatesAsync(Shop s) => [.. (await MadeAsync(s)).Select(x => x.Transaction.Date.ToString("yyyy-MM-dd"))];
    private static async Task<RecurringInvoice> LoadAsync(Shop s, int id) { await using var db = s.Books.Open(); return await db.Recurring.AsNoTracking().Include(r => r.Runs).SingleAsync(r => r.Id == id); }

    [Theory]
    [InlineData("2027-01-31", Every.Month, "2027-01-31 2027-02-28 2027-03-31 2027-04-30 2027-05-31")]
    [InlineData("2027-11-30", Every.Month, "2027-11-30 2027-12-30 2028-01-30 2028-02-29 2028-03-30")] // a leap year
    [InlineData("2028-02-29", Every.Year, "2028-02-29 2029-02-28 2030-02-28 2031-02-28 2032-02-29")]
    [InlineData("2027-08-31", Every.Quarter, "2027-08-31 2027-11-30 2028-02-29 2028-05-31 2028-08-31")]
    [InlineData("2027-12-25", Every.Week, "2027-12-25 2028-01-01 2028-01-08 2028-01-15 2028-01-22")]
    public void Dates_clamp_to_short_months_and_come_back(string first, Every every, string expected) =>
        Assert.Equal(expected.Split(' '), Schedules.Dates(DateOnly.Parse(first), every, null, DateOnly.Parse(first), DateOnly.Parse("2040-01-01")).Take(5).Select(d => d.ToString("yyyy-MM-dd")));

    [Fact]
    public void Dates_respect_both_ends()
    {
        DateOnly D(string d) => DateOnly.Parse(d);
        Assert.Equal([D("2027-02-01"), D("2027-03-01")], Schedules.Dates(D("2027-01-01"), Every.Month, D("2027-03-01"), D("2027-01-02"), D("2027-12-31")));
        Assert.Empty(Schedules.Dates(D("2027-01-01"), Every.Month, null, D("2026-01-01"), D("2026-12-31")));
        Assert.Equal([D("2027-01-01")], Schedules.Dates(D("2027-01-01"), Every.Month, null, D("2026-01-01"), D("2027-01-01")));
    }

    [Fact]
    public void Words_are_filled_in_for_each_date()
    {
        Assert.Equal("March 2027, February 2027, Q1 2027, 2027, {x", Schedules.Fill("{Month}, {LastMonth}, {Quarter}, {Year}, {x", new(2027, 3, 31)));
        Assert.Equal("December 2026", Schedules.Fill("{LastMonth}", new(2027, 1, 1)));
        Assert.Equal("Q4 2027", Schedules.Fill("{Quarter}", new(2027, 10, 1)));
        Assert.Contains("{month}", Assert.Throws<LedgerException>(() => Schedules.Check("For {month}")).Message);
    }

    [Fact]
    public async Task Each_date_makes_one_invoice_however_often_it_runs()
    {
        await using var s = await Shop.OpenAsync();
        var id = await AddAsync(s, Input(s, "2027-01-31"));
        Assert.Equal(0, await RunAsync(s, "2027-01-30"));
        Assert.Equal(1, await RunAsync(s, "2027-01-31"));
        Assert.Equal(0, await RunAsync(s, "2027-01-31"));
        Assert.Equal(0, await RunAsync(s, "2027-02-27"));
        Assert.Equal(1, await RunAsync(s, "2027-02-28"));
        var made = await MadeAsync(s);
        Assert.Equal([("Support, January 2027", "2027-03-02", "Thanks for 2027"), ("Support, February 2027", "2027-03-30", "Thanks for 2027")], made.Select(m => (m.Lines[0].Description, m.DueDate.ToString("yyyy-MM-dd"), m.Message)));
        Assert.All(made, m => Assert.Null(m.SentAt)); // never emailed by itself
        // It counts on the accrual basis right away, and on the cash basis only when paid.
        Assert.Equal(4000m, (await s.Books.BalancesAsync("2027-02-28", cash: false))["Accounts Receivable"]);
        Assert.Empty(await s.Books.BalancesAsync("2027-02-28", cash: true));
        Assert.Contains(await s.Books.AuditAsync(), a => a.User == "Smart Ledger" && a.Summary.Contains("1001"));
        await s.CheckAsync();
        Assert.Equal(new DateOnly(2027, 3, 31), RecurringService.NextOf(await LoadAsync(s, id)));
    }

    [Fact]
    public async Task A_pc_that_was_off_for_two_months_catches_up_in_order()
    {
        await using var s = await Shop.OpenAsync();
        await AddAsync(s, Input(s, "2027-01-15"));
        await AddAsync(s, Input(s, "2027-01-04", Every.Week, "2027-01-20", name: "Weekly"));
        Assert.Equal(6, await RunAsync(s, "2027-03-20"));
        Assert.Equal(["2027-01-04", "2027-01-11", "2027-01-15", "2027-01-18", "2027-02-15", "2027-03-15"], await DatesAsync(s));
        Assert.Equal(["1001", "1002", "1003", "1004", "1005", "1006"], (await MadeAsync(s)).Select(m => m.Transaction.Number));
        await s.CheckAsync();
    }

    [Fact]
    public async Task Running_twice_at_once_still_makes_one()
    {
        await using var s = await Shop.OpenAsync();
        await AddAsync(s, Input(s, "2027-01-01"));
        var made = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => RunAsync(s, "2027-04-01"))));
        Assert.Equal(["2027-01-01", "2027-02-01", "2027-03-01", "2027-04-01"], await DatesAsync(s));
        Assert.Equal(4, made.Sum());
        await s.CheckAsync();
    }

    [Fact]
    public async Task A_locked_month_makes_nothing_says_why_and_catches_up_once_unlocked()
    {
        await using var s = await Shop.OpenAsync();
        var id = await AddAsync(s, Input(s, "2027-01-15"));
        await AddAsync(s, Input(s, "2027-02-01", name: "Other", rate: 50));
        await s.Books.CloseThroughAsync("2027-01-31");
        Assert.Equal(1, await RunAsync(s, "2027-02-20")); // the other customer's isn't held up
        Assert.Equal(["2027-02-01"], await DatesAsync(s));
        Assert.Contains("closed", (await LoadAsync(s, id)).Problem, StringComparison.OrdinalIgnoreCase);
        await using (var db = s.Books.Open())
        {
            var task = (await new ReportService(db).OverviewAsync(new(2027, 2, 20))).Tasks.Single(t => t.Kind == TaskKind.RecurringStuck);
            Assert.StartsWith("Support: ", Assert.Single(task.Names));
        }
        await s.Books.CloseThroughAsync(null);
        Assert.Equal(2, await RunAsync(s, "2027-02-20"));
        Assert.Equal(["2027-01-15", "2027-02-01", "2027-02-15"], await DatesAsync(s));
        Assert.Equal("", (await LoadAsync(s, id)).Problem);
        await s.CheckAsync();
    }

    [Fact]
    public async Task A_date_can_be_skipped_but_only_the_next_one()
    {
        await using var s = await Shop.OpenAsync();
        var id = await AddAsync(s, Input(s, "2027-01-15"));
        await RefusedAsync(() => DoAsync(s, r => r.SkipAsync(id, new(2027, 2, 15), "t")));
        await DoAsync(s, r => r.SkipAsync(id, new(2027, 1, 15), "t"));
        await RunAsync(s, "2027-02-20");
        Assert.Equal(["2027-02-15"], await DatesAsync(s));
    }

    [Fact]
    public async Task A_voided_invoice_is_not_made_again()
    {
        await using var s = await Shop.OpenAsync();
        await AddAsync(s, Input(s, "2027-01-15"));
        await RunAsync(s, "2027-01-15");
        await s.SellAsync(x => x.VoidAsync(TransactionType.Invoice, 1, 1, "t", null));
        Assert.Equal(0, await RunAsync(s, "2027-02-01"));
        await s.CheckAsync();
    }

    [Fact]
    public async Task Changing_the_schedule_never_fills_in_the_past()
    {
        await using var s = await Shop.OpenAsync();
        var id = await AddAsync(s, Input(s, "2027-01-15"));
        await RunAsync(s, "2027-03-20");
        await DoAsync(s, r => r.SaveAsync(id, Input(s, "2027-01-01", rate: 2500, version: 1), "t")); // now on the first
        await RunAsync(s, "2027-04-10");
        Assert.Equal(["2027-01-15", "2027-02-15", "2027-03-15", "2027-04-01"], await DatesAsync(s));
        Assert.Equal([200000, 200000, 200000, 250000], (await MadeAsync(s)).Select(m => m.TotalCents)); // earlier ones keep their price
        await Assert.ThrowsAsync<StaleRecordException>(() => DoAsync(s, r => r.SaveAsync(id, Input(s, "2027-01-01", version: 1), "t")));
    }

    [Fact]
    public async Task A_pause_leaves_a_gap()
    {
        await using var s = await Shop.OpenAsync();
        var past = DateOnly.FromDateTime(DateTime.Today).AddMonths(-3);
        var id = await AddAsync(s, Input(s, past.ToString("yyyy-MM-dd"), active: false));
        Assert.Equal(0, await RunAsync(s, DateTime.Today.ToString("yyyy-MM-dd")));
        await DoAsync(s, r => r.SaveAsync(id, Input(s, past.ToString("yyyy-MM-dd"), version: 1), "t"));
        var next = RecurringService.NextOf(await LoadAsync(s, id));
        Assert.True(next >= DateOnly.FromDateTime(DateTime.Today), $"{next}");
    }

    [Fact]
    public async Task It_stops_at_the_last_date_and_can_be_deleted()
    {
        await using var s = await Shop.OpenAsync();
        var id = await AddAsync(s, Input(s, "2027-01-31", last: "2027-02-28"));
        await RunAsync(s, "2028-01-01");
        Assert.Equal(["2027-01-31", "2027-02-28"], await DatesAsync(s));
        Assert.Null(RecurringService.NextOf(await LoadAsync(s, id)));
        await DoAsync(s, r => r.DeleteAsync(id, "t"));
        Assert.Equal(2, (await DatesAsync(s)).Length); // the invoices stay
        await s.CheckAsync();
    }

    [Fact]
    public async Task Mistakes_are_caught_when_it_is_saved()
    {
        await using var s = await Shop.OpenAsync();
        var project = await ProjectTests.ProjectAsync(s, customer: s.Globex);
        await AddAsync(s, Input(s, "2027-01-31"));
        var good = Input(s, "2027-01-31", name: "Two");
        foreach (var bad in new[]
        {
            Input(s, "2027-01-31", name: "support"), Input(s, "2027-01-31", name: " "), Input(s, "2027-01-31", name: "a", last: "2027-01-30"), Input(s, "2027-01-31", name: "a", text: "{Mnth}"), Input(s, "2027-01-31", name: "a", rate: 0),
            Input(s, "2027-01-31", name: "a", project: project), Input(s, "2027-01-31", name: "a", dueDays: -1), good with { Every = (Every)9 }, good with { Invoice = good.Invoice with { Message = "{Bad}" } },
            good with { Invoice = good.Invoice with { Lines = [good.Invoice.Lines[0] with { TimeIds = [1] }] } }, good with { Invoice = good.Invoice with { CustomerId = 99 } },
        }) await RefusedAsync(() => AddAsync(s, bad));
        await AddAsync(s, good);
        Assert.Empty(await DatesAsync(s));
    }

    [Fact]
    public async Task New_ones_show_on_home_until_they_are_sent()
    {
        await using var s = await Shop.OpenAsync();
        await AddAsync(s, Input(s, "2027-01-15"));
        await s.InvoiceAsync("2027-01-10", 100);
        await RunAsync(s, "2027-01-15");
        async Task<List<BookTask>> Tasks() { await using var db = s.Books.Open(); return [.. (await new ReportService(db).OverviewAsync(new(2027, 1, 20))).Tasks.Where(t => t.Kind is TaskKind.RecurringNew or TaskKind.NotSent)]; }
        Assert.Equal([(TaskKind.RecurringNew, 1, 2000m), (TaskKind.NotSent, 1, 100m)], (await Tasks()).Select(t => (t.Kind, t.Count, t.Amount)));
        await s.SellAsync(async x => { await x.MarkSentAsync(2, true, "t"); return 0; });
        Assert.Equal([TaskKind.NotSent], (await Tasks()).Select(t => t.Kind));
    }

    [Fact]
    public async Task One_that_is_already_due_is_made_as_soon_as_it_is_saved()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var customer = await owner.PostAsync("/api/customers", new { name = "Globex", companyName = "", contactName = "", email = "", phone = "", billingAddress = "", notes = "", termId = (int?)null, isActive = true });
        var today = DateTime.Today.ToString("yyyy-MM-dd");
        object Body(string date) => new { every = "Month", lastDate = (string?)null, isActive = true, invoice = new { customerId = customer.GetProperty("id").GetInt32(), number = "Support", date, dueDate = date, termName = "", billTo = "", message = "", taxPercent = 0m, lines = new object[] { new { serviceId = (int?)null, description = "Support, {Month}", quantity = 1m, rate = 500m, accountId = owner.AccountAsync("Consulting Income").Result, taxable = false } } } };
        var saved = await owner.PostAsync("/api/recurring", Body(today));
        var made = Assert.Single(saved.GetProperty("made").EnumerateArray());
        Assert.Equal((today, "1001", 500m), (made.GetProperty("date").GetString(), made.GetProperty("number").GetString(), made.GetProperty("total").GetDecimal()));
        Assert.Equal(0, (await owner.PostAsync("/api/recurring/run", new { })).GetProperty("made").GetInt32());
        Assert.Equal(["2027-01-31", "2027-02-28", "2027-03-31", "2027-04-30"], (await owner.GetAsync("/api/recurring/dates?first=2027-01-31&every=Month")).EnumerateArray().Select(d => d.GetString()));
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Delete, $"/api/recurring/{saved.GetProperty("summary").GetProperty("id").GetInt32()}", null);
    }
}
