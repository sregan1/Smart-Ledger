using System.Net;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Tests;

public class PayrollTests
{
    private static async Task<T> DoAsync<T>(TestBooks b, Func<PayrollService, LedgerDb, Task<T>> work)
    {
        await using var db = b.Open();
        return await work(new PayrollService(db, new LedgerService(db)), db);
    }
    private static Task<int> AddAsync(TestBooks b, PayRunInput input) => DoAsync(b, (p, _) => p.CreateAsync(input, "t"));
    private static Task<PayrollOwed> OwedAsync(TestBooks b) => DoAsync(b, async (_, db) => (await PayrollService.OwedAsync(db)).Owed);
    private static PayRunAccounts Accounts(TestBooks b) => new(b.Id("Officer Compensation"), b.Id("Salaries and Wages"), b.Id("Payroll Taxes"), b.Id("Employee Benefits"), b.Id("Payroll Liabilities"));
    /// <summary>$4,000 for the owner, $900 held back, $306 on top.</summary>
    private static PayRunInput Simple(TestBooks b, string date = "2027-01-31", bool once = false) => new(DateOnly.Parse(date), b.Id("Checking"), 4000, 0, 900, 0, 306, 0, 3100, once, Accounts(b), "", "");
    private static async Task<T> BankAsync<T>(TestBooks b, Func<BankService, Task<T>> work)
    {
        await using var db = b.Open();
        var ledger = new LedgerService(db);
        return await work(new BankService(db, ledger, new SpendingService(db, ledger), new PaymentService(db, ledger)));
    }
    private static Task ImportAsync(TestBooks b, params string[] rows) => BankAsync(b, s => s.ImportAsync(b.Id("Checking"), new("f.csv", "Date,Description,Amount\n" + string.Join("\n", rows), null, true), "t"));
    private static async Task<List<BankLineInfo>> LinesAsync(TestBooks b) => [.. (await BankAsync(b, s => s.LinesAsync(b.Id("Checking"), BankLineStatus.ToReview))).OrderBy(l => l.Date).ThenBy(l => l.Id)];
    private static async Task AssertSoundAsync(TestBooks b)
    {
        await using var db = b.Open();
        var report = await new ReportService(db).VerifyAsync();
        Assert.True(report.Passed, string.Join("; ", report.Checks.Where(c => !c.Passed).Select(c => c.Detail)));
    }

    [Fact]
    public async Task Every_amount_lands_in_its_own_place()
    {
        await using var b = await TestBooks.CreateAsync();
        // Worked by hand: 6,000 + 2,500 gross; 1,900.55 and 400 held back leaves 6,199.45.  On top: 650.25 and 180.
        await AddAsync(b, new(new(2027, 1, 31), b.Id("Checking"), 6000, 2500, 1900.55m, 400, 650.25m, 180, 6199.45m, false, Accounts(b), "PR1", ""));
        var balances = await b.BalancesAsync("2027-12-31");
        Assert.Equal((6000m, 2500m, 650.25m, 180m, -6199.45m, -3130.80m), (balances["Officer Compensation"], balances["Salaries and Wages"], balances["Payroll Taxes"], balances["Employee Benefits"], balances["Checking"], balances["Payroll Liabilities"]));
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task One_withdrawal_leaves_nothing_owed()
    {
        await using var b = await TestBooks.CreateAsync();
        await AddAsync(b, Simple(b, once: true));
        var balances = await b.BalancesAsync("2027-12-31");
        Assert.Equal((-4306m, false), (balances["Checking"], balances.ContainsKey("Payroll Liabilities")));
        Assert.Equal(0, (await OwedAsync(b)).Total);
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task Refuses_numbers_that_dont_agree()
    {
        await using var b = await TestBooks.CreateAsync();
        var good = Simple(b);
        var e = await Assert.ThrowsAsync<LedgerException>(() => AddAsync(b, good with { TakeHome = 3200 }));
        Assert.Contains("$100.00 more", e.Message);
        foreach (var bad in new[]
        {
            good with { TakeHome = 3099.99m }, good with { Withheld = -900, TakeHome = 4900 }, good with { Officer = 0, TakeHome = -900 }, good with { Withheld = 4001, TakeHome = -1 }, good with { Officer = 0, Withheld = 0, TakeHome = 0 },
            good with { EmployerTaxes = 306.005m }, good with { BankAccountId = b.Id("Credit Card") }, good with { Reference = new('x', 41) }, good with { Accounts = good.Accounts with { OfficerId = null } }, good with { Accounts = good.Accounts with { TaxId = b.Id("Checking") } },
            good with { Accounts = good.Accounts with { OwedId = b.Id("Rent") } }, good with { Accounts = good.Accounts with { OwedId = null } }, good with { Accounts = good.Accounts with { OfficerId = 9999 } },
        }) await Assert.ThrowsAnyAsync<LedgerException>(() => AddAsync(b, bad));
        Assert.Empty(await b.BalancesAsync("2027-12-31"));
        // An account nobody needs can stay blank.
        await AddAsync(b, good with { Accounts = good.Accounts with { WagesId = null, ContributionId = null } });
    }

    [Fact]
    public async Task The_oldest_taxes_are_paid_first_however_the_payment_was_entered()
    {
        await using var b = await TestBooks.CreateAsync();
        Assert.Equal((0m, 0), ((await OwedAsync(b)).Total, (await OwedAsync(b)).Open.Count));
        await b.PostAsync(b.Entry("2027-01-01", ("Rent", 50m), ("Payroll Liabilities", -50m))); // from before
        await AddAsync(b, Simple(b, "2027-01-15"));
        await AddAsync(b, Simple(b, "2027-01-31"));
        var owed = await OwedAsync(b);
        Assert.Equal((2462m, 50m), (owed.Total, owed.Earlier));
        Assert.Equal([1206m, 1206m], owed.Open.Select(o => o.Amount));
        await b.PostAsync(b.Entry("2027-02-01", ("Payroll Liabilities", 1000m), ("Checking", -1000m)));
        owed = await OwedAsync(b);
        Assert.Equal((1462m, 0m), (owed.Total, owed.Earlier));
        Assert.Equal([(new DateOnly(2027, 1, 15), 256m), (new(2027, 1, 31), 1206m)], owed.Open.Select(o => (o.Date, o.Amount)));
        await b.PostAsync(b.Entry("2027-02-02", ("Payroll Liabilities", 1500m), ("Checking", -1500m)));
        owed = await OwedAsync(b);
        Assert.Equal((-38m, 0m, 0), (owed.Total, owed.Earlier, owed.Open.Count)); // overpaid
    }

    [Fact]
    public async Task The_bank_recognizes_pay_and_taxes()
    {
        await using var b = await TestBooks.CreateAsync();
        await AddAsync(b, Simple(b, "2027-01-15"));
        await AddAsync(b, Simple(b, "2027-01-31") with { Officer = 5000, TakeHome = 4100 });
        await ImportAsync(b, "01/13/2027,GUSTO NET,-3100.00", "01/14/2027,GUSTO TAX,-1206.00", "01/14/2027,SOMETHING,-1206.00", "01/20/2027,DEPOSIT,1206.00", "02/01/2027,GUSTO NET,-4100.00");
        var lines = await LinesAsync(b);
        // Both paydays owe the same taxes, so each line is taken for one of them.
        Assert.Equal([SuggestionKind.Match, SuggestionKind.Category, SuggestionKind.Category, SuggestionKind.None, SuggestionKind.Match], lines.Select(l => l.Suggestion));
        Assert.Equal((b.Id("Payroll Liabilities"), "Same amount as the payroll taxes for January 15"), (lines[1].CategoryId, lines[1].Because));
        Assert.Contains("January 31", lines[2].Because);
        Assert.Equal(3, (await BankAsync(b, s => s.AcceptAsync(b.Id("Checking"), [lines[0].Id, lines[1].Id, lines[4].Id], "t"))).Done);
        var balances = await b.BalancesAsync("2027-12-31");
        Assert.Equal((-1206m, -8406m, 9000m, 612m), (balances["Payroll Liabilities"], balances["Checking"], balances["Officer Compensation"], balances["Payroll Taxes"]));
        Assert.Equal([new DateOnly(2027, 1, 31)], (await OwedAsync(b)).Open.Select(o => o.Date));
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task One_tax_payment_can_cover_several_paydays()
    {
        await using var b = await TestBooks.CreateAsync();
        await AddAsync(b, Simple(b, "2027-01-15"));
        await AddAsync(b, Simple(b, "2027-01-31"));
        await ImportAsync(b, "02/15/2027,IRS USATAXPYMT,-2412.00", "02/16/2027,OTHER,-1206.00");
        var lines = await LinesAsync(b);
        Assert.Contains("January 15 through January 31", lines[0].Because);
        Assert.Equal("", lines[1].Because); // both paydays are spoken for
        // An automatic rule goes first.
        await BankAsync(b, async s => { await s.SaveRuleAsync("landlord", false, null, b.Id("Rent"), "t", true); return 0; });
        await ImportAsync(b, "02/17/2027,LANDLORD,-1206.00");
        Assert.Equal(1206m, (await b.BalancesAsync("2027-12-31"))["Rent"]);
    }

    [Fact]
    public async Task Changing_and_voiding()
    {
        await using var b = await TestBooks.CreateAsync();
        var id = await AddAsync(b, Simple(b));
        await DoAsync(b, (p, _) => p.UpdateAsync(id, Simple(b) with { Officer = 4500, TakeHome = 3600, Version = 1 }, "t"));
        await AssertSoundAsync(b);
        Assert.Equal(4500m, (await b.BalancesAsync("2027-12-31"))["Officer Compensation"]);
        await Assert.ThrowsAsync<StaleRecordException>(() => DoAsync(b, (p, _) => p.UpdateAsync(id, Simple(b) with { Version = 1 }, "t")));
        await DoAsync(b, (p, _) => p.VoidAsync(id, 2, "t", null));
        Assert.Empty(await b.BalancesAsync("2027-12-31"));
        Assert.Equal(0, (await OwedAsync(b)).Total);
        await AssertSoundAsync(b);
    }

    [Theory]
    [InlineData("2027-01-15", "2027-01-29", "2027-02-12")] // every two weeks
    [InlineData("2027-01-31", "2027-02-28", "2027-03-31")] // the last day of each month
    [InlineData("2027-01-15", "2027-02-15", "2027-03-15")]
    [InlineData("2027-01-15", "2027-01-31", "2027-02-16")]
    public async Task A_new_one_starts_from_the_last(string first, string second, string next)
    {
        await using var b = await TestBooks.CreateAsync();
        var start = await DoAsync(b, (p, _) => p.StartAsync(new(2027, 1, 5)));
        Assert.Equal((new DateOnly(2027, 1, 5), 0m, Accounts(b), b.Id("Checking")), (start.Date, start.Officer, start.Accounts, start.BankAccountId));
        await AddAsync(b, Simple(b, first));
        Assert.Equal(new(2027, 4, 1), (await DoAsync(b, (p, _) => p.StartAsync(new(2027, 4, 1)))).Date);
        await AddAsync(b, Simple(b, second) with { Withheld = 910, TakeHome = 3090, Reference = "77", Memo = "Mine" });
        start = await DoAsync(b, (p, _) => p.StartAsync(new(2027, 4, 1)));
        Assert.Equal((DateOnly.Parse(next), 4000m, 910m, 3090m, "", "Mine", 0), (start.Date, start.Officer, start.Withheld, start.TakeHome, start.Reference, start.Memo, start.Version));
    }

    [Fact]
    public async Task The_summary_adds_up_by_quarter()
    {
        await using var b = await TestBooks.CreateAsync();
        await AddAsync(b, Simple(b, "2027-03-31"));
        await AddAsync(b, Simple(b, "2027-04-15"));
        await AddAsync(b, Simple(b, "2027-04-30") with { OtherHeld = 100, TakeHome = 3000 });
        var gone = await AddAsync(b, Simple(b, "2027-05-15"));
        await DoAsync(b, (p, _) => p.VoidAsync(gone, 1, "t", null));
        await using var db = b.Open();
        var report = await new ReportService(db).CreateAsync(ReportKind.Payroll, new(new(2027, 12, 31), new(2027, 1, 1)));
        Assert.Equal(["Officer wages", "Taxes held back", "Other held back", "Take-home", "Company's taxes", "Total cost"], report.Columns.Select(c => c.Label));
        Assert.Equal(["Mar 31, 2027", "Quarter 1, 2027", "Apr 15, 2027", "Apr 30, 2027", "Quarter 2, 2027", "Total"], report.Rows.Select(r => r.Kind == ReportRowKind.Detail ? r.Texts[0] : r.Texts[^1]));
        Assert.Equal([8000m, 1800m, 100m, 6100m, 612m, 8612m], report.Rows[4].Values);
        Assert.Equal([12000m, 2700m, 100m, 9200m, 918m, 12918m], report.Rows[^1].Values);
        Assert.Equal("", report.Basis);
        // The same wages show on the tax summary's officer line.
        var tax = await new ReportService(db).CreateAsync(ReportKind.TaxSummary, new(new(2027, 12, 31), new(2027, 1, 1)));
        Assert.Contains(tax.Rows, r => r.Texts[0].Contains("Compensation of officers") && r.Values[0] == 12000m);
    }

    [Fact]
    public async Task Verify_books_notices_a_pay_run_that_disagrees()
    {
        await using var b = await TestBooks.CreateAsync();
        await AddAsync(b, Simple(b));
        await using var db = b.Open();
        async Task<bool> SoundAsync() => (await new ReportService(db).VerifyAsync()).Checks.Single(c => c.Name.StartsWith("Pay runs")).Passed;
        Assert.True(await SoundAsync());
        await db.PayRuns.ExecuteUpdateAsync(u => u.SetProperty(r => r.WithheldCents, 90100));
        Assert.False(await SoundAsync());
        await db.PayRuns.ExecuteDeleteAsync();
        Assert.False(await SoundAsync());
    }

    [Fact]
    public async Task Works_from_the_screen()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var start = System.Text.Json.Nodes.JsonNode.Parse((await owner.GetAsync("/api/payroll/start")).GetRawText())!;
        (start["officer"], start["withheld"], start["employerTaxes"], start["takeHome"]) = (4000, 900, 306, 3100);
        var saved = await owner.PostAsync("/api/payroll", start);
        Assert.Equal((4000m, 1206m, 4306m), (saved.GetProperty("gross").GetDecimal(), saved.GetProperty("toPassOn").GetDecimal(), saved.GetProperty("cost").GetDecimal()));
        Assert.Equal(1206m, (await owner.GetAsync("/api/payroll")).GetProperty("owed").GetProperty("total").GetDecimal());
        start["takeHome"] = 3000;
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/payroll", start);
    }
}
