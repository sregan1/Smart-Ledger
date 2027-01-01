using System.Net;
using SmartLedger.Core;
using SmartLedger.Data;
using SmartLedger.Server;

namespace SmartLedger.Tests;

public class LoanTests
{
    private static readonly DateOnly Today = new(2027, 6, 30);
    private static DateOnly D(string text) => DateOnly.Parse(text);

    private static async Task<T> DoAsync<T>(TestBooks b, Func<LoanService, LedgerDb, Task<T>> work)
    {
        await using var db = b.Open();
        var ledger = new LedgerService(db);
        return await work(new LoanService(db, ledger, new(db, ledger)), db);
    }
    private static LoanInput Input(TestBooks b, decimal payment = 500, decimal rate = 6, LoanInterest by = LoanInterest.Monthly, string due = "2027-02-01", LoanStart? start = null, string name = "Van loan", int? account = null, int version = 0) =>
        new(name, account, b.Id("Interest Expense"), b.Id("Checking"), null, payment, rate, by, D(due), "", start, version);
    private static Task<int> AddAsync(TestBooks b, LoanInput input) => DoAsync(b, (s, _) => s.SaveAsync(null, input, "t"));
    private static Task<LoanInfo> GetAsync(TestBooks b, int id) => DoAsync(b, (s, _) => s.GetAsync(id, Today));
    private static Task<LoanSplit> SplitAsync(TestBooks b, int id, string date, decimal amount = 500) => DoAsync(b, (s, _) => s.SplitAsync(id, D(date), amount));
    private static Task<int> PayAsync(TestBooks b, int id, string date, decimal amount, decimal interest) => DoAsync(b, (s, _) => s.PayAsync(id, new(D(date), b.Id("Checking"), amount, interest, "", ""), "t"));
    private static async Task CompareAsync(TestBooks b, int id, string date, decimal owed) => await DoAsync(b, async (s, _) => { await s.CompareAsync(id, new(D(date), owed, (await s.GetAsync(id, Today)).Input.Version), "t", Today); return 0; });
    private static async Task SoundAsync(TestBooks b) { await using var db = b.Open(); Assert.DoesNotContain((await new ReportService(db).VerifyAsync()).Checks, c => !c.Passed); }
    /// <summary>Straight from the ledger.  A loan is below zero while money is owed.</summary>
    private static async Task<decimal> BalanceAsync(TestBooks b, string account) { await using var db = b.Open(); return Money.FromCents(db.Lines.Where(l => !l.Transaction.IsVoid && l.Account.Name == account).Sum(l => l.Cents)); }
    private static LoanStart Cash(TestBooks b, decimal amount = 10000, string date = "2027-01-01") => new(D(date), amount, b.Id("Checking"));

    [Theory]
    [InlineData(1000000, 6, LoanInterest.Monthly, 5, 5000)]      // $10,000 at 6%: $50 a month, whatever the days
    [InlineData(1000000, 6, LoanInterest.Daily, 31, 5096)]       // 10,000 × 0.06 × 31 / 365 = 50.9589
    [InlineData(1000000, 6, LoanInterest.Daily, 0, 0)]
    [InlineData(1234567, 6.875, LoanInterest.Monthly, 0, 7073)]  // 12,345.67 × 0.06875 / 12 = 70.7304
    [InlineData(18, 33.333, LoanInterest.Monthly, 0, 0)]
    [InlineData(180, 33.333, LoanInterest.Monthly, 0, 5)]        // 4.99995 cents
    [InlineData(1000000, 0, LoanInterest.Monthly, 30, 0)]
    [InlineData(-5000, 6, LoanInterest.Monthly, 30, 0)]
    public void Interest_is_worked_out_to_the_cent(long owed, decimal rate, LoanInterest by, int days, long expected) => Assert.Equal(expected, Loans.Interest(owed, rate, by, days));

    [Fact]
    public void The_payoff_date_and_the_interest_left_add_up()
    {
        // $1,000 at 12%, $400 a month: 10.00, 6.10, then 2.1610 rounded, so the last payment is 218.26.
        Assert.Equal(new LoanOutlook(3, new(2027, 3, 31), 21826, 1826), Loans.Outlook(100000, 12, LoanInterest.Monthly, 40000, new(2027, 1, 31)));
        // With no interest, it's just division.
        Assert.Equal(new LoanOutlook(4, new(2027, 5, 1), 10000, 0), Loans.Outlook(100000, 0, LoanInterest.Monthly, 30000, new(2027, 2, 1)));
        // The interest is $10 a month, so $10 never gets anywhere.
        Assert.Null(Loans.Outlook(100000, 12, LoanInterest.Monthly, 1000, new(2027, 1, 31)));
    }

    [Theory]
    [InlineData("2027-01-31", null, "2027-01-31")]
    [InlineData("2027-01-31", "2027-01-31", "2027-02-28")]
    [InlineData("2027-01-31", "2027-02-28", "2027-03-31")] // back to the 31st after February
    [InlineData("2027-02-01", "2027-01-25", "2027-03-01")] // a week early still counts for February
    [InlineData("2027-02-01", "2027-02-06", "2027-03-01")]
    [InlineData("2027-02-01", "2027-01-15", "2027-02-01")] // extra, not February's
    public void The_next_payment_follows_the_last_one(string first, string? paid, string expected) => Assert.Equal(D(expected), Loans.NextDue(D(first), paid is null ? null : D(paid)));

    [Fact]
    public async Task Each_payment_is_split_and_the_balance_is_the_ledgers()
    {
        await using var b = await TestBooks.CreateAsync();
        var id = await AddAsync(b, Input(b, start: Cash(b)));
        // Borrowing isn't income.
        Assert.Equal((-10000m, 10000m, 0m), (await BalanceAsync(b, "Van loan"), await BalanceAsync(b, "Checking"), await BalanceAsync(b, "Interest Expense")));
        var split = await SplitAsync(b, id, "2027-02-01");
        Assert.Equal(new LoanSplit(10000, 50, 450, 10050, null, null), split);
        await PayAsync(b, id, "2027-02-01", 500, split.Interest);
        // 9,550 at half a percent is 47.75.
        split = await SplitAsync(b, id, "2027-03-01");
        Assert.Equal((9550m, 47.75m, 452.25m), (split.Owed, split.Interest, split.Principal));
        await PayAsync(b, id, "2027-03-01", 500, split.Interest);
        Assert.Equal((-9097.75m, 9000m, 97.75m), (await BalanceAsync(b, "Van loan"), await BalanceAsync(b, "Checking"), await BalanceAsync(b, "Interest Expense")));
        var loan = await GetAsync(b, id);
        Assert.Equal((9097.75m, 97.75m, D("2027-04-01")), (loan.Summary.Owed, loan.InterestThisYear, loan.Summary.NextDue));
        Assert.Equal([10000m, 9550m, 9097.75m], loan.Entries.Select(e => e.Owed));
        Assert.Equal([false, true, true], loan.Entries.Select(e => e.IsPayment));
        Assert.DoesNotContain(loan.Entries, e => e.NeedsInterest);
        // A date in the past uses what was owed then.
        Assert.Equal(50m, (await SplitAsync(b, id, "2027-01-20")).Interest);
        await SoundAsync(b);

        // Only the interest is a cost, on both bases.
        foreach (var cash in new[] { true, false })
        {
            var all = await b.BalancesAsync("2027-12-31", cash);
            Assert.Equal((97.75m, -9097.75m), (all["Interest Expense"], all["Van loan"]));
        }
    }

    [Fact]
    public async Task Interest_by_the_day_counts_from_the_last_payment()
    {
        await using var b = await TestBooks.CreateAsync();
        var id = await AddAsync(b, Input(b, by: LoanInterest.Daily, start: Cash(b)));
        // 31 days, then 28.
        var split = await SplitAsync(b, id, "2027-02-01");
        Assert.Equal((50.96m, 31), (split.Interest, split.Days));
        await PayAsync(b, id, "2027-02-01", 500, 50.96m);
        Assert.Equal(43.96m, (await SplitAsync(b, id, "2027-03-01")).Interest); // 9,550.96 × 0.06 × 28 / 365 = 43.9606
    }

    [Fact]
    public async Task A_payment_cant_be_wrong_in_ways_that_can_be_seen()
    {
        await using var b = await TestBooks.CreateAsync();
        var id = await AddAsync(b, Input(b, start: Cash(b, 600, "2027-01-15")));
        async Task Refused(string date, decimal amount, decimal interest, string words) => Assert.Contains(words, (await Assert.ThrowsAsync<LedgerException>(() => PayAsync(b, id, date, amount, interest))).Message);
        await Refused("2027-02-01", 500, 501, "can't be more than the payment");
        await Refused("2027-02-01", 500, -1, "less than zero");
        await Refused("2027-02-01", 0, 0, "what you paid");
        await Refused("2027-02-01", 700, 3, "is too much");
        await Refused("2027-01-10", 500, 3, "when the loan started");
        // A payment dated earlier can't push a later balance below zero.
        await PayAsync(b, id, "2027-03-01", 500, 0);
        await Refused("2027-02-01", 200, 0, "is too much");
        // The last one pays it off exactly.
        await PayAsync(b, id, "2027-04-01", 100.50m, 0.50m);
        var loan = await GetAsync(b, id);
        Assert.Equal((0m, (DateOnly?)null, (int?)null), (loan.Summary.Owed, loan.Summary.NextDue, loan.PaymentsLeft));
        await SoundAsync(b);
    }

    [Fact]
    public async Task A_statement_shows_the_difference_and_interest_can_take_it()
    {
        await using var b = await TestBooks.CreateAsync();
        var id = await AddAsync(b, Input(b, start: Cash(b)));
        await PayAsync(b, id, "2027-02-01", 500, 50);
        await PayAsync(b, id, "2027-03-01", 500, 47.75m);
        await CompareAsync(b, id, "2027-02-15", 9550.96m);
        // Compared with that day, not with now.
        Assert.Equal(new LoanCheck(D("2027-02-15"), 9550.96m, 9550m, 0.96m), (await GetAsync(b, id)).Summary.Check);
        Assert.Equal(97.75m, await BalanceAsync(b, "Interest Expense")); // comparing changes nothing
        async Task FixAsync() => await DoAsync(b, async (s, _) => await s.CorrectAsync(id, (await s.GetAsync(id, Today)).Input.Version, "t", null));
        await FixAsync();
        var loan = await GetAsync(b, id);
        Assert.Equal((0m, 9098.71m, 98.71m), (loan.Summary.Check!.Difference, loan.Summary.Owed, await BalanceAsync(b, "Interest Expense")));
        Assert.Equal(D("2027-04-01"), loan.Summary.NextDue); // a correction isn't a payment
        await Assert.ThrowsAsync<LedgerException>(FixAsync);
        // And the other way, when you owe less.
        await CompareAsync(b, id, "2027-03-31", 9090m);
        await FixAsync();
        Assert.Equal((-9090m, 90m), (await BalanceAsync(b, "Van loan"), await BalanceAsync(b, "Interest Expense")));
        // It lowers what's owed a day before a due date, and still isn't the payment for it.
        Assert.Equal(D("2027-04-01"), (await GetAsync(b, id)).Summary.NextDue);
        await SoundAsync(b);
    }

    [Fact]
    public async Task Payments_recorded_some_other_way_still_count_and_missing_interest_is_pointed_out()
    {
        await using var b = await TestBooks.CreateAsync();
        var id = await AddAsync(b, Input(b, start: Cash(b)));
        var account = (await GetAsync(b, id)).Input.AccountId!.Value;
        await DoAsync(b, async (_, db) => await new SpendingService(db, new(db)).CreateAsync(new TransferInput(D("2027-02-01"), b.Id("Checking"), account, 500, "", ""), "t"));
        var loan = await GetAsync(b, id);
        Assert.Equal((9500m, D("2027-03-01"), true), (loan.Summary.Owed, loan.Summary.NextDue, loan.Entries[^1].NeedsInterest));
        // An interest-only payment doesn't touch what's owed, and is still this loan's payment.
        var paid = await PayAsync(b, id, "2027-03-01", 47.50m, 47.50m);
        loan = await GetAsync(b, id);
        Assert.Equal((9500m, D("2027-04-01"), 47.50m), (loan.Summary.Owed, loan.Summary.NextDue, loan.Entries[^1].Interest));
        // Voiding it puts March back.
        await DoAsync(b, async (_, db) => await new SpendingService(db, new(db)).VoidAsync(paid, 1, "t", null));
        loan = await GetAsync(b, id);
        Assert.Equal((2, D("2027-03-01"), 0m), (loan.Entries.Count, loan.Summary.NextDue, loan.InterestThisYear));
        await SoundAsync(b);
    }

    [Fact]
    public async Task A_loan_can_start_with_something_it_bought_or_with_starting_balances()
    {
        await using var b = await TestBooks.CreateAsync();
        await AddAsync(b, Input(b, start: new(D("2027-01-05"), 24000, b.Id("Furniture and Equipment"))));
        Assert.Equal((24000m, -24000m, 0m), (await BalanceAsync(b, "Furniture and Equipment"), await BalanceAsync(b, "Van loan"), await BalanceAsync(b, "Checking")));
        // It's offered to the equipment list, as any purchase is.
        await using (var db = b.Open()) Assert.Equal(24000m, Assert.Single(await EquipmentService.UnlistedAsync(db)).Amount);

        await b.PostAsync(b.Entry("2026-12-31", ("Checking", 3000), ("Loan from Shareholder", -3000)));
        var id = await AddAsync(b, Input(b, name: "From the owner", account: b.Id("Loan from Shareholder"), rate: 0, payment: 100));
        Assert.Equal((3000m, 30), ((await GetAsync(b, id)).Summary.Owed, (await GetAsync(b, id)).PaymentsLeft));
        // Two loans can't share an account, or neither balance would mean anything.
        Assert.Contains("already belongs", (await Assert.ThrowsAsync<LedgerException>(() => AddAsync(b, Input(b, name: "Another", account: b.Id("Loan from Shareholder"))))).Message);
        Assert.Contains("what you owe", (await Assert.ThrowsAsync<LedgerException>(() => AddAsync(b, Input(b, name: "Another", account: b.Id("Checking"))))).Message);
        Assert.Contains("where the money went", (await Assert.ThrowsAsync<LedgerException>(() => AddAsync(b, Input(b, name: "Another", start: new(D("2027-01-05"), 100, b.Id("Accumulated Depreciation")))))).Message);
        Assert.Contains("three decimal", (await Assert.ThrowsAsync<LedgerException>(() => AddAsync(b, Input(b, name: "Another", rate: 6.1234m)))).Message);
        // None of those left anything behind.
        Assert.Equal(2, (await DoAsync(b, (s, _) => s.AllAsync(Today))).Count);
        await using (var db = b.Open()) Assert.DoesNotContain(db.Accounts, a => a.Name == "Another");
        await SoundAsync(b);
    }

    [Fact]
    public async Task Editing_keeps_the_31st_and_deleting_leaves_the_books_alone()
    {
        await using var b = await TestBooks.CreateAsync();
        var id = await AddAsync(b, Input(b, due: "2027-01-31", start: Cash(b)));
        await PayAsync(b, id, "2027-01-31", 500, 50);
        var input = (await GetAsync(b, id)).Input;
        Assert.Equal(D("2027-02-28"), input.NextDue);
        await DoAsync(b, (s, _) => s.SaveAsync(id, input with { Payment = 600 }, "t"));
        await PayAsync(b, id, "2027-02-28", 600, 47.75m);
        input = (await GetAsync(b, id)).Input;
        Assert.Equal((D("2027-03-31"), 600m), (input.NextDue, input.Payment));
        await Assert.ThrowsAsync<StaleRecordException>(() => DoAsync(b, (s, _) => s.SaveAsync(id, input with { Version = 1 }, "t")));
        var before = await BalanceAsync(b, "Van loan");
        await DoAsync(b, async (s, _) => { await s.DeleteAsync(id, "t"); return 0; });
        Assert.Equal(before, await BalanceAsync(b, "Van loan"));
        await SoundAsync(b);
    }

    [Fact]
    public async Task A_bank_line_for_the_payment_is_recognized_split_and_undone()
    {
        await using var b = await TestBooks.CreateAsync();
        var id = await AddAsync(b, Input(b, start: Cash(b)));
        async Task<T> Bank<T>(Func<BankService, Task<T>> work) { await using var db = b.Open(); var l = new LedgerService(db); return await work(new BankService(db, l, new(db, l), new(db, l))); }
        // A rule that would have put the whole payment in one category leaves it alone.
        await Bank(async s => { await s.SaveRuleAsync("CAPITAL", false, null, b.Id("Interest Expense"), "t", true); return 0; });
        await Bank(s => s.ImportAsync(b.Id("Checking"), new("a.csv", "Date,Description,Amount\n02/03/2027,CAPITAL AUTO PMT,-500.00\n02/15/2027,SOMETHING ELSE,-500.00\n02/03/2027,CORNER SHOP,-12.00\n", null, true), "t"));
        var lines = (await Bank(s => s.LinesAsync(b.Id("Checking"), BankLineStatus.ToReview))).ToDictionary(l => l.Description);
        Assert.Equal((SuggestionKind.Loan, new LoanCandidate(id, "Van loan")), (lines["CAPITAL AUTO PMT"].Suggestion, lines["CAPITAL AUTO PMT"].Loan));
        Assert.Contains("loan payment", lines["CAPITAL AUTO PMT"].Waiting);
        // The same amount on a day it isn't due is something else.
        Assert.All([lines["SOMETHING ELSE"], lines["CORNER SHOP"]], l => Assert.Null(l.Loan));
        // It's never accepted without a look at the interest.
        Assert.Equal(0, (await Bank(s => s.AcceptAsync(b.Id("Checking"), [lines["CAPITAL AUTO PMT"].Id], "t"))).Done);

        await Bank(async s => { await s.AddLoanPaymentAsync(lines["CAPITAL AUTO PMT"].Id, new(id, 50), "t"); return 0; });
        Assert.Equal((-9550m, 50m, 9500m), (await BalanceAsync(b, "Van loan"), await BalanceAsync(b, "Interest Expense"), await BalanceAsync(b, "Checking")));
        Assert.Equal(D("2027-03-01"), (await GetAsync(b, id)).Summary.NextDue);
        await Bank(async s => { await s.UndoAsync(lines["CAPITAL AUTO PMT"].Id, "t", null); return 0; });
        Assert.Equal((-10000m, D("2027-02-01")), (await BalanceAsync(b, "Van loan"), (await GetAsync(b, id)).Summary.NextDue));
        await SoundAsync(b);
    }

    [Fact]
    public async Task Home_and_the_month_end_list_say_when_a_payment_is_missing()
    {
        await using var b = await TestBooks.CreateAsync();
        async Task<BookTask?> OnHome(string day) { await using var db = b.Open(); return (await new ReportService(db).OverviewAsync(D(day))).Tasks.SingleOrDefault(t => t.Kind == TaskKind.LoanDue); }
        async Task<BookTask?> AtMonthEnd(int month) { await using var db = b.Open(); return (await new ReportService(db).MonthEndAsync(2027, month)).Tasks.SingleOrDefault(t => t.Kind == TaskKind.LoanDue); }
        Assert.Null(await AtMonthEnd(2)); // no loans, so nothing about them
        var id = await AddAsync(b, Input(b, start: Cash(b)));
        Assert.Null(await OnHome("2027-01-31"));
        var task = await OnHome("2027-02-01");
        Assert.Equal((1, 500m, "Van loan"), (task!.Count, task.Amount, Assert.Single(task.Names)));
        Assert.Equal((0, 1), ((await AtMonthEnd(1))!.Count, (await AtMonthEnd(2))!.Count));
        await PayAsync(b, id, "2027-02-02", 500, 50);
        Assert.Null(await OnHome("2027-02-28"));
        Assert.Equal(0, (await AtMonthEnd(2))!.Count);
    }

    [Fact]
    public async Task The_whole_thing_works_over_the_web_api()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        static decimal Num(System.Text.Json.JsonElement e, string name) => e.GetProperty(name).GetDecimal();
        var interest = (await owner.GetAsync("/api/loans")).GetProperty("interestAccountId").GetInt32();
        var bank = await owner.AccountAsync("Checking");
        var loan = await owner.PostAsync("/api/loans", new { name = "Line of credit", accountId = (int?)null, interestAccountId = interest, paidFromAccountId = bank, vendorId = (int?)null, payment = 200, rate = 12, interestBy = "Monthly", nextDue = "2026-02-01", notes = "", start = new { date = "2026-01-01", amount = 1000, accountId = bank } });
        var url = $"/api/loans/{loan.GetProperty("summary").GetProperty("id").GetInt32()}";
        int Version() => loan.GetProperty("input").GetProperty("version").GetInt32();
        var split = await owner.GetAsync($"{url}/split?date=2026-02-01&amount=200");
        Assert.Equal((10m, 190m), (Num(split, "interest"), Num(split, "principal")));
        var payment = new { date = "2026-02-01", paidFromAccountId = bank, amount = 200, interest = 10, reference = "", memo = "" };
        Assert.Equal(3, (await owner.PostAsync($"{url}/payments/preview", payment)).GetArrayLength());
        await owner.PostAsync($"{url}/payments", payment);
        loan = await owner.PostAsync($"{url}/statement", new { date = "2026-02-28", owed = 810.25, version = Version() });
        Assert.Equal(0.25m, Num(loan.GetProperty("summary").GetProperty("check"), "difference"));
        loan = await owner.PostAsync($"{url}/correct", new { version = Version() });
        Assert.Equal((0m, 810.25m), (Num(loan.GetProperty("summary").GetProperty("check"), "difference"), Num(loan.GetProperty("summary"), "owed")));
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Delete, url);
        Assert.Equal(0, (await owner.GetAsync("/api/loans")).GetProperty("loans").GetArrayLength());
    }
}
