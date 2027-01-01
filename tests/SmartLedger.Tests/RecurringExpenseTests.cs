using System.Net;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Tests;

public class RecurringExpenseTests
{
    private static async Task<T> DoAsync<T>(TestBooks b, Func<RecurringExpenseService, LedgerDb, Task<T>> work)
    {
        await using var db = b.Open();
        var ledger = new LedgerService(db);
        return await work(new RecurringExpenseService(db, ledger, new SpendingService(db, ledger)), db);
    }
    private static Task DoAsync(TestBooks b, Func<RecurringExpenseService, Task> work) => DoAsync(b, async (r, _) => { await work(r); return 0; });
    private static Task<int> SaveAsync(TestBooks b, RecurringExpenseInput input, int? id = null) => DoAsync(b, (r, _) => r.SaveAsync(id, input, "t"));
    private static Task<int> RunAsync(TestBooks b, string today) => DoAsync(b, (r, _) => r.RunAsync(DateOnly.Parse(today)));
    private static Task<RecurringExpense> LoadAsync(TestBooks b, int id) => DoAsync(b, (_, db) => RecurringExpenseService.Query(db).AsNoTracking().SingleAsync(r => r.Id == id));
    private static async Task<string?> NextAsync(TestBooks b, int id) => RecurringExpenseService.NextOf(await LoadAsync(b, id))?.ToString("yyyy-MM-dd");
    private static async Task<string[]> SpentAsync(TestBooks b) => await DoAsync(b, async (_, db) => (await db.Expenses.Include(e => e.Transaction).Where(e => !e.Transaction.IsVoid).OrderBy(e => e.Transaction.Date).ThenBy(e => e.Id).ToListAsync()).Select(e => $"{e.Transaction.Date:yyyy-MM-dd} {Money.FromCents(e.Cents)}").ToArray());
    private static RecurringExpenseInput Rent(TestBooks b, bool wait, string first = "2027-01-01", decimal amount = 1500, int? vendor = null, Every every = Every.Month, string name = "Office rent", string from = "Checking", int version = 0, bool active = true, string? last = null) =>
        new(name, vendor, b.Id(from), "Rent for {Month}", wait, every, DateOnly.Parse(first), last is null ? null : DateOnly.Parse(last), active, [new(b.Id("Rent"), "{Month}", amount)], version);
    private static async Task<int> VendorAsync(TestBooks b, string name) { await using var db = b.Open(); var v = new Vendor { Name = name }; db.Vendors.Add(v); await db.SaveChangesAsync(); return v.Id; }
    private static async Task<int> SpendAsync(TestBooks b, string date, decimal amount, int? vendor = null, string from = "Checking", bool refund = false)
    {
        await using var db = b.Open();
        return await new SpendingService(db, new LedgerService(db)).CreateAsync(new ExpenseInput(DateOnly.Parse(date), vendor, b.Id(from), refund, "", "", [new(b.Id("Rent"), "", amount)]), "t");
    }
    private static async Task<T> BankAsync<T>(TestBooks b, Func<BankService, Task<T>> work)
    {
        await using var db = b.Open();
        var ledger = new LedgerService(db);
        return await work(new BankService(db, ledger, new SpendingService(db, ledger), new PaymentService(db, ledger)));
    }
    private static Task ImportAsync(TestBooks b, params string[] rows) => BankAsync(b, s => s.ImportAsync(b.Id("Checking"), new("f.csv", "Date,Description,Amount\n" + string.Join("\n", rows), null, true), "t"));
    private static Task<List<BankLineInfo>> LinesAsync(TestBooks b, BankLineStatus status = BankLineStatus.ToReview) => BankAsync(b, s => s.LinesAsync(b.Id("Checking"), status));
    private static Task AddAsync(TestBooks b, int line) => BankAsync(b, async s => { await s.AddExpectedAsync(line, "t"); return 0; });
    private static async Task AssertSoundAsync(TestBooks b)
    {
        await using var db = b.Open();
        var report = await new ReportService(db).VerifyAsync();
        Assert.True(report.Passed, string.Join("; ", report.Checks.Where(c => !c.Passed).Select(c => c.Detail)));
    }

    [Theory]
    [InlineData(1500, 1500, 0, Every.Month, false, 50)]
    [InlineData(1500, 1500, 10, Every.Month, false, 40)]
    [InlineData(1500, 1500, 11, Every.Month, false, 0)] // too far from its date
    [InlineData(1500, 1600, 0, Every.Month, false, 0)] // another amount needs the right name
    [InlineData(1500, 1600, -2, Every.Month, true, 38)]
    [InlineData(1500, 3000, 0, Every.Month, true, 40)]
    [InlineData(1500, 3001, 0, Every.Month, true, 0)]
    [InlineData(1500, 750, 0, Every.Month, true, 40)]
    [InlineData(1500, 749, 0, Every.Month, true, 0)]
    [InlineData(20, 20, 3, Every.Week, true, 67)]
    [InlineData(20, 20, 4, Every.Week, true, 0)] // closer to next week's
    public void A_charge_fits_by_amount_name_and_date(long expected, long actual, int days, Every every, bool named, int fit) =>
        Assert.Equal(fit, ExpectedCharges.Fit(expected, actual, new(2027, 3, 1), new DateOnly(2027, 3, 1).AddDays(days), every, named));

    [Fact]
    public async Task The_same_amount_paid_to_someone_else_is_not_it()
    {
        await using var b = await TestBooks.CreateAsync();
        var (landlord, other) = (await VendorAsync(b, "Lakeside"), await VendorAsync(b, "Someone Else"));
        var id = await SaveAsync(b, Rent(b, true, vendor: landlord));
        await SpendAsync(b, "2027-01-01", 1500, other);
        Assert.Equal("2027-01-01", await NextAsync(b, id));
        await SpendAsync(b, "2027-01-02", 1500, landlord);
        Assert.Equal("2027-02-01", await NextAsync(b, id));
    }

    [Fact]
    public async Task Recorded_for_you_once_for_each_date()
    {
        await using var b = await TestBooks.CreateAsync();
        var id = await SaveAsync(b, Rent(b, false, "2027-01-31"));
        Assert.Equal(0, await RunAsync(b, "2027-01-30"));
        Assert.Equal(3, await RunAsync(b, "2027-03-31")); // the PC was off for two months
        Assert.Equal(0, await RunAsync(b, "2027-03-31"));
        Assert.Equal(["2027-01-31 1500", "2027-02-28 1500", "2027-03-31 1500"], await SpentAsync(b));
        Assert.Equal("2027-04-30", await NextAsync(b, id));
        var balances = await b.BalancesAsync("2027-12-31");
        Assert.Equal((-4500m, 4500m), (balances["Checking"], balances["Rent"]));
        await using (var db = b.Open()) Assert.Equal(["Rent for January 2027", "Rent for February 2027", "Rent for March 2027"], await db.Transactions.OrderBy(t => t.Date).Select(t => t.Memo).ToListAsync());
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task One_you_entered_yourself_isnt_recorded_again()
    {
        await using var b = await TestBooks.CreateAsync();
        var landlord = await VendorAsync(b, "Landlord");
        await SpendAsync(b, "2027-01-02", 1500, landlord); // before the schedule existed
        var id = await SaveAsync(b, Rent(b, false, vendor: landlord));
        await SpendAsync(b, "2027-01-30", 1500, landlord); // February's, paid early
        await SpendAsync(b, "2027-02-20", 1500, landlord); // nowhere near a date, so it's something else
        await SpendAsync(b, "2027-03-01", 1400, landlord); // a different amount is not plainly the same thing
        await SpendAsync(b, "2027-04-01", 1500, landlord, refund: true);
        Assert.Equal(2, await RunAsync(b, "2027-04-01"));
        Assert.Equal(["2027-01-01", "2027-02-01", "2027-03-01", "2027-04-01"], (await LoadAsync(b, id)).Runs.OrderBy(r => r.Date).Select(r => r.Date.ToString("yyyy-MM-dd")));
        Assert.Equal(["2027-01-02 1500", "2027-01-30 1500", "2027-02-20 1500", "2027-03-01 1400", "2027-03-01 1500", "2027-04-01 1500", "2027-04-01 1500"], (await SpentAsync(b)).Order());
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task Waiting_adds_nothing_until_the_charge_arrives()
    {
        await using var b = await TestBooks.CreateAsync();
        var tag = await DoAsync(b, (_, db) => new TagService(db, new(db)).SaveAsync(null, new("Office"), "t"));
        var rent = Rent(b, true);
        var id = await SaveAsync(b, rent with { Lines = [rent.Lines[0] with { TagId = tag }] });
        Assert.Equal(0, await RunAsync(b, "2027-03-31"));
        Assert.Empty(await SpentAsync(b));
        await ImportAsync(b, "01/04/2027,ACH 8841,-1500.00", "01/05/2027,COFFEE,-4.50");
        var lines = await LinesAsync(b);
        Assert.Equal([SuggestionKind.None, SuggestionKind.Recurring], lines.Select(l => l.Suggestion));
        var expected = lines[1].Expected!;
        Assert.Equal(("Office rent", new DateOnly(2027, 1, 1), 1500m, true, "Rent for January 2027"), (expected.Name, expected.Date, expected.Expected, expected.CanRecord, expected.Memo));
        await AddAsync(b, lines[1].Id);
        Assert.Equal(["2027-01-04 1500"], await SpentAsync(b));
        Assert.Equal(tag, await DoAsync(b, (_, db) => db.Set<ExpenseLine>().Select(l => l.TagId).SingleAsync()));
        Assert.Equal("2027-02-01", await NextAsync(b, id));
        Assert.Equal(BankLineStatus.Matched, Assert.Single(await LinesAsync(b, BankLineStatus.Matched)).Status);
        await AssertSoundAsync(b);
        // Undoing the line puts the date back to waiting.
        await BankAsync(b, async s => { await s.UndoAsync(lines[1].Id, "t", null); return 0; });
        Assert.Equal("2027-01-01", await NextAsync(b, id));
        Assert.Equal(SuggestionKind.Recurring, (await LinesAsync(b)).Single(l => l.Id == lines[1].Id).Suggestion);
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task A_new_price_is_recorded_as_charged_and_then_asked_about()
    {
        await using var b = await TestBooks.CreateAsync();
        var id = await SaveAsync(b, Rent(b, true, amount: 20, name: "Zoom", vendor: await VendorAsync(b, "Zoom")));
        await ImportAsync(b, "01/01/2027,ZOOM.US 888,-22.50", "02/01/2027,ZOOM.US 888,-22.50", "03/01/2027,ZOOM.US 888,-99.00", "03/02/2027,NETFLIX,-22.50");
        var lines = (await LinesAsync(b)).OrderBy(l => l.Date).ToList();
        Assert.Equal([SuggestionKind.Recurring, SuggestionKind.Recurring, SuggestionKind.None, SuggestionKind.None], lines.Select(l => l.Suggestion));
        // A changed price isn't accepted in bulk.
        Assert.Equal(0, (await BankAsync(b, s => s.AcceptAsync(b.Id("Checking"), [.. lines.Select(l => l.Id)], "t"))).Done);
        await AddAsync(b, lines[0].Id);
        Assert.Equal(["2027-01-01 22.5"], await SpentAsync(b));
        Assert.Equal(2250, RecurringExpenseService.ChangeOf(await LoadAsync(b, id)));
        await DoAsync(b, r => r.SettleAmountAsync(id, true, "t"));
        var after = await LoadAsync(b, id);
        Assert.Equal((2250L, (long?)null, 2), (after.Cents, RecurringExpenseService.ChangeOf(after), after.Version));
        await Assert.ThrowsAsync<StaleRecordException>(() => DoAsync(b, r => r.SettleAmountAsync(id, true, "t")));
        // Now it's the amount that's expected.
        Assert.Equal(1, (await BankAsync(b, s => s.AcceptAsync(b.Id("Checking"), [lines[1].Id], "t"))).Done);
        Assert.Null(RecurringExpenseService.ChangeOf(await LoadAsync(b, id)));
        await SpendAsync(b, "2027-03-01", 21, (await LoadAsync(b, id)).VendorId);
        Assert.Equal(2100, RecurringExpenseService.ChangeOf(await LoadAsync(b, id)));
        await DoAsync(b, r => r.SettleAmountAsync(id, false, "t"));
        after = await LoadAsync(b, id);
        Assert.Equal((2250L, (long?)null), (after.Cents, RecurringExpenseService.ChangeOf(after)));
    }

    [Fact]
    public async Task A_split_cost_with_a_new_price_must_be_split_by_hand()
    {
        await using var b = await TestBooks.CreateAsync();
        var phone = await VendorAsync(b, "Verizon");
        var id = await SaveAsync(b, Rent(b, true, name: "Phone", vendor: phone) with { Lines = [new(b.Id("Rent"), "", 60), new(b.Id("Shareholder Distributions"), "", 40)] });
        await ImportAsync(b, "01/01/2027,VERIZON,-110.00", "02/01/2027,VERIZON,-100.00");
        var lines = (await LinesAsync(b)).OrderBy(l => l.Date).ToList();
        Assert.Equal([false, true], lines.Select(l => l.Expected!.CanRecord));
        Assert.Contains("split", (await Assert.ThrowsAsync<LedgerException>(() => AddAsync(b, lines[0].Id))).Message);
        // Even under another vendor, saying it's the expected one ties it to its date.
        await BankAsync(b, s => s.AddAsync(lines[0].Id, new(null, "", [new(b.Id("Rent"), "", 70), new(b.Id("Shareholder Distributions"), "", 40)], IsExpected: true), "t"));
        await AddAsync(b, lines[1].Id);
        Assert.Equal("2027-03-01", await NextAsync(b, id));
        var balances = await b.BalancesAsync("2027-12-31");
        Assert.Equal((130m, 80m), (balances["Rent"], balances["Shareholder Distributions"]));
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task Two_charges_never_claim_the_same_date()
    {
        await using var b = await TestBooks.CreateAsync();
        await SaveAsync(b, Rent(b, true, "2027-01-05", 50, name: "Parking"));
        await ImportAsync(b, "01/05/2027,GARAGE,-50.00", "01/06/2027,GARAGE,-50.00");
        var lines = (await LinesAsync(b)).OrderBy(l => l.Date).ToList();
        Assert.Equal([SuggestionKind.Recurring, SuggestionKind.None], lines.Select(l => l.Suggestion));
        await Assert.ThrowsAsync<LedgerException>(() => AddAsync(b, lines[1].Id));
        // An entry already in the books comes first, so it's matched and not added twice.
        await SpendAsync(b, "2027-01-05", 50);
        Assert.Equal(SuggestionKind.Match, (await LinesAsync(b)).Single(l => l.Id == lines[0].Id).Suggestion);
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task An_automatic_rule_goes_first_and_still_settles_the_date()
    {
        await using var b = await TestBooks.CreateAsync();
        var id = await SaveAsync(b, Rent(b, true));
        await BankAsync(b, async s => { await s.SaveRuleAsync("landlord", false, null, b.Id("Rent"), "t", true); return 0; });
        await ImportAsync(b, "01/02/2027,LANDLORD LLC,-1500.00");
        Assert.Equal(["2027-01-02 1500"], await SpentAsync(b));
        Assert.Equal("2027-02-01", await NextAsync(b, id));
    }

    [Fact]
    public async Task Warns_when_the_bank_disagrees_with_one_already_recorded()
    {
        await using var b = await TestBooks.CreateAsync();
        await SaveAsync(b, Rent(b, false, vendor: await VendorAsync(b, "Landlord")));
        await RunAsync(b, "2027-01-01");
        await ImportAsync(b, "01/02/2027,LANDLORD LLC,-1550.00", "01/02/2027,COFFEE,-1550.00");
        var lines = await LinesAsync(b);
        Assert.Contains("already recorded on Jan 1 as 1,500.00", lines.Single(l => l.Description == "LANDLORD LLC").Warning.Replace("$", ""));
        Assert.Equal("", lines.Single(l => l.Description == "COFFEE").Warning);
    }

    [Fact]
    public async Task Voiding_frees_a_date_that_waits_but_never_records_one_again()
    {
        await using var b = await TestBooks.CreateAsync();
        async Task VoidAsync(int expense) { await using var db = b.Open(); var version = await db.Transactions.Where(t => t.Id == expense).Select(t => t.Version).SingleAsync(); await new SpendingService(db, new LedgerService(db)).VoidAsync(expense, version, "t", null); }
        var made = await SaveAsync(b, Rent(b, false));
        await RunAsync(b, "2027-01-01");
        await VoidAsync((await LoadAsync(b, made)).Runs.Single().ExpenseId!.Value);
        Assert.Equal(0, await RunAsync(b, "2027-01-31"));
        Assert.Empty(await SpentAsync(b));
        var waits = await SaveAsync(b, Rent(b, true, name: "Parking", amount: 50));
        await VoidAsync(await SpendAsync(b, "2027-01-01", 50));
        Assert.Equal("2027-01-01", await NextAsync(b, waits));
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task Skipping_pausing_and_ending()
    {
        await using var b = await TestBooks.CreateAsync();
        var id = await SaveAsync(b, Rent(b, true, last: "2027-03-01"));
        await Assert.ThrowsAsync<StaleRecordException>(() => DoAsync(b, r => r.SkipAsync(id, new(2027, 2, 1), "t")));
        await DoAsync(b, r => r.SkipAsync(id, new(2027, 1, 1), "t"));
        Assert.Equal("2027-02-01", await NextAsync(b, id));
        await SaveAsync(b, Rent(b, true, last: "2027-03-01", version: 1, active: false), id);
        await ImportAsync(b, "02/01/2027,LANDLORD,-1500.00");
        Assert.Equal(SuggestionKind.None, Assert.Single(await LinesAsync(b)).Suggestion); // paused, so nothing is expected
        await SaveAsync(b, Rent(b, true, last: "2027-03-01", version: 2), id);
        await DoAsync(b, r => r.SkipAsync(id, new(2027, 2, 1), "t"));
        await SpendAsync(b, "2027-03-01", 1500);
        Assert.Null(await NextAsync(b, id));
        await DoAsync(b, r => r.DeleteAsync(id, "t"));
        Assert.Equal(["2027-03-01 1500"], await SpentAsync(b)); // what's in the books stays
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task A_closed_month_is_explained_and_tried_again()
    {
        await using var b = await TestBooks.CreateAsync();
        var id = await SaveAsync(b, Rent(b, false));
        await using (var db = b.Open()) { (await db.Company.SingleAsync()).ClosingDate = new(2027, 1, 31); await db.SaveChangesAsync(); }
        Assert.Equal(0, await RunAsync(b, "2027-02-01"));
        Assert.NotEqual("", (await LoadAsync(b, id)).Problem);
        Assert.Equal([TaskKind.ExpenseStuck], await KindsAsync(b, new(2027, 2, 1)));
        await using (var db = b.Open()) { (await db.Company.SingleAsync()).ClosingDate = null; await db.SaveChangesAsync(); }
        Assert.Equal(2, await RunAsync(b, "2027-02-01"));
        Assert.Equal("", (await LoadAsync(b, id)).Problem);
        Assert.Empty(await KindsAsync(b, new(2027, 2, 1)));
    }

    private static async Task<List<TaskKind>> KindsAsync(TestBooks b, DateOnly today)
    {
        await using var db = b.Open();
        return [.. (await new ReportService(db).OverviewAsync(today)).Tasks.Select(t => t.Kind).Where(k => k is TaskKind.ExpenseLate or TaskKind.ExpenseChanged or TaskKind.ExpenseStuck)];
    }

    [Fact]
    public async Task A_missing_charge_shows_on_home_and_at_month_end()
    {
        await using var b = await TestBooks.CreateAsync();
        async Task<(int Count, decimal Amount)?> MonthAsync(int month) { await using var db = b.Open(); var t = (await new ReportService(db).MonthEndAsync(2027, month)).Tasks.SingleOrDefault(t => t.Kind == TaskKind.ExpenseLate); return t is null ? null : (t.Count, t.Amount); }
        Assert.Null(await MonthAsync(1)); // not mentioned to someone who has none
        await SaveAsync(b, Rent(b, true, "2027-01-28"));
        Assert.Empty(await KindsAsync(b, new(2027, 2, 4)));
        Assert.Equal([TaskKind.ExpenseLate], await KindsAsync(b, new(2027, 2, 5)));
        Assert.Equal((1, 1500m), await MonthAsync(1));
        await SpendAsync(b, "2027-02-02", 1500);
        Assert.Empty(await KindsAsync(b, new(2027, 2, 5)));
        Assert.Equal((0, 0m), await MonthAsync(1));
    }

    [Fact]
    public async Task Refuses_what_a_real_expense_would_refuse()
    {
        await using var b = await TestBooks.CreateAsync();
        await SaveAsync(b, Rent(b, true));
        var good = Rent(b, true, name: "Two");
        foreach (var bad in new[]
        {
            good with { Name = "OFFICE RENT" }, good with { Name = " " }, good with { LastDate = new(2026, 1, 1) }, good with { Every = (Every)9 }, good with { Lines = [] }, good with { AccountId = b.Id("Rent") }, good with { VendorId = 99 },
            good with { Memo = "{month}" }, good with { Lines = [new(b.Id("Rent"), "", 0)] }, good with { Lines = [new(b.Id("Rent"), "", 1.005m)] }, good with { Lines = [new(b.Id("Checking"), "", 5)] }, good with { FirstDate = new(2099, 1, 1) },
        }) await Assert.ThrowsAnyAsync<LedgerException>(() => SaveAsync(b, bad));
        await Assert.ThrowsAsync<StaleRecordException>(() => SaveAsync(b, good, 1));
        Assert.Equal(1, await DoAsync(b, (_, db) => db.RecurringExpenses.CountAsync()));
    }

    [Fact]
    public async Task Verify_books_notices_a_date_tied_to_something_else()
    {
        await using var b = await TestBooks.CreateAsync();
        var id = await SaveAsync(b, Rent(b, false));
        await RunAsync(b, "2027-01-01");
        await using var db = b.Open();
        await db.Transactions.ExecuteUpdateAsync(u => u.SetProperty(t => t.Type, TransactionType.Journal));
        Assert.Contains((await new ReportService(db).VerifyAsync()).Checks, c => !c.Passed && c.Name.StartsWith("Recurring expenses"));
    }

    [Fact]
    public async Task One_already_due_is_recorded_as_soon_as_it_is_saved()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var accounts = (await owner.GetAsync("/api/accounts")).EnumerateArray().ToDictionary(a => a.GetProperty("name").GetString()!, a => a.GetProperty("id").GetInt32());
        var today = DateTime.Today.ToString("yyyy-MM-dd");
        var body = new { name = "Office rent", vendorId = (int?)null, accountId = accounts["Checking"], memo = "", waitForBank = false, every = "Month", firstDate = today, lastDate = (string?)null, isActive = true, lines = new[] { new { accountId = accounts["Rent"], description = "", amount = 1500, projectId = (int?)null } }, version = 0 };
        var saved = await owner.PostAsync("/api/recurring-expenses", body);
        var made = Assert.Single(saved.GetProperty("made").EnumerateArray());
        Assert.Equal((today, 1500m), (made.GetProperty("paidOn").GetString(), made.GetProperty("amount").GetDecimal()));
        Assert.Single((await owner.GetAsync("/api/recurring-expenses")).EnumerateArray());
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Delete, $"/api/recurring-expenses/{saved.GetProperty("summary").GetProperty("id").GetInt32()}", null);
        Assert.Single((await owner.GetAsync("/api/expenses")).EnumerateArray());
    }
}
