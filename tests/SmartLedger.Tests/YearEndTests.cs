using System.IO.Compression;
using System.Net;
using Microsoft.EntityFrameworkCore;
using MimeKit;
using SmartLedger.Core;
using SmartLedger.Data;
using Shop = SmartLedger.Tests.PaymentTests.Shop;

namespace SmartLedger.Tests;

/// <summary>Budgets, the tax summary, and the year's reports for an accountant.</summary>
public class YearEndTests
{
    private static async Task<T> DoAsync<T>(TestBooks b, Func<ReportService, BudgetService, Task<T>> work)
    {
        await using var db = b.Open();
        var reports = new ReportService(db);
        return await work(reports, new BudgetService(db, reports));
    }
    private static Task<Report> RunAsync(TestBooks b, ReportKind kind, string from, string to, bool cash = true, ReportCompare compare = ReportCompare.None, bool detail = false) =>
        DoAsync(b, (r, _) => r.CreateAsync(kind, new(DateOnly.Parse(to), DateOnly.Parse(from), cash, compare, null, detail)));
    private static decimal?[] Row(Report r, string label) => [.. r.Rows.Single(x => x.Texts[0].EndsWith(label, StringComparison.Ordinal) && x.Kind != ReportRowKind.Section).Values];
    private static decimal? Amount(Report r, string label) => Row(r, label)[0];
    private static Task Cost(TestBooks b, string date, string account, decimal amount) => b.PostAsync(b.Entry(date, (account, amount), ("Checking", -amount)));
    private static async Task OnLine(TestBooks b, string account, TaxLine? line)
    {
        await using var db = b.Open();
        (await db.Accounts.SingleAsync(a => a.Name == account)).TaxLine = line;
        await db.SaveChangesAsync();
    }
    private static BudgetInput Plan(TestBooks b, params (string Account, decimal[] Months)[] rows) => new([.. rows.Select(r => new BudgetAmounts(b.Id(r.Account), [.. r.Months, .. new decimal[12 - r.Months.Length]]))]);

    [Fact]
    public void Every_tax_line_is_described_and_the_standard_accounts_are_all_on_one()
    {
        Assert.Equal(Enum.GetValues<TaxLine>().Order(), Enum.GetValues<BusinessKind>().SelectMany(k => TaxForm.For(k).Lines).Select(l => l.Line).Distinct().Order());
        foreach (var kind in Enum.GetValues<BusinessKind>())
        {
            var (form, chart) = (TaxForm.For(kind), ChartOfAccounts.For(kind));
            Assert.Equal(form.Lines.Count, form.Lines.Select(l => l.Line).Distinct().Count());
            Assert.Equal(chart.Count, chart.Select(a => a.Name).Distinct().Count());
            Assert.Equal(chart.Count, chart.Select(a => a.Number).Distinct().Count());
            Assert.Equal(Enum.GetValues<SystemRole>().Except([SystemRole.None, SystemRole.OldBooks]).Order(), chart.Select(a => a.Role).Where(r => r != SystemRole.None).Order());
            foreach (var a in chart.Where(a => AccountRules.IsProfitAndLoss(a.Type)))
                Assert.True(a.Role != SystemRole.None ? a.Tax is null : a.Tax is { } line && form.Fits(line, a.Type), $"{kind} {a.Name}");
            Assert.Single(chart, a => a.Tax == TaxLine.Distributions);
            Assert.False(form.Fits(TaxLine.Distributions, AccountType.Expense));
            Assert.False(form.Fits(TaxLine.Rents, AccountType.Equity));
        }
        foreach (var cents in new long[] { 0, 1, 10001, -101, 200 }) Assert.InRange(TaxForm.DeductibleMeals(cents) - (cents - TaxForm.DeductibleMeals(cents)), -1, 1);
    }

    /// <summary>The same year on each form, worked out by hand.  Profit is 4,681.99 whichever form it is.</summary>
    [Theory]
    [InlineData(BusinessKind.SoleProprietor, "7   Gross income", 6000, "28   Total expenses", 1018.01, "29   Tentative profit (loss)", 4981.99, "2026 Schedule C")]
    [InlineData(BusinessKind.Partnership, "8   Total income (loss)", 6000, "22   Total deductions", 1018.01, "23   Ordinary business income (loss)", 4981.99, "2026 Form 1065")]
    [InlineData(BusinessKind.SCorporation, "6   Total income", 6000, "21   Total deductions", 1018.01, "22   Ordinary business income (loss)", 4981.99, "2026 Form 1120-S")]
    // Interest and donations are on the corporation's own return.
    [InlineData(BusinessKind.Corporation, "11   Total income", 6005, "27   Total deductions", 1093.01, "28   Taxable income before special deductions", 4911.99, "2025 Form 1120")]
    public async Task Each_kind_of_business_gets_its_own_form_and_the_same_profit(BusinessKind kind, string income, double incomeIs, string costs, double costsAre, string result, double resultIs, string basis)
    {
        await using var b = await TestBooks.CreateAsync();
        await OnLine(b, "Dues and Subscriptions", TaxLine.Contributions);
        foreach (var (account, amount) in new[] { ("Consulting Income", -6000m), ("Interest Income", -5m), ("Rent", 600m), ("Insurance", 120m), ("Travel", 48m), ("Advertising and Marketing", 200m), ("Meals", 100.01m), ("Dues and Subscriptions", 75m), ("Officer Compensation", 180m) })
            await Cost(b, "2027-04-01", account, amount);
        await SwitchAsync(b, kind);

        var r = await RunAsync(b, ReportKind.TaxSummary, "2027-01-01", "2027-12-31");

        // Half of 100.01 in meals is 50.01.  A sole proprietor isn't paid wages, so the 180 has no line there.
        var wages = kind == BusinessKind.SoleProprietor ? 0m : 180m;
        Assert.Equal(((decimal)incomeIs, (decimal)costsAre + wages, (decimal)resultIs - wages), (Amount(r, income), Amount(r, costs), Amount(r, result)));
        Assert.Equal(4681.99m, Amount(r, "Net income (profit)"));
        Assert.Equal(Amount(await RunAsync(b, ReportKind.ProfitAndLoss, "2027-01-01", "2027-12-31"), "Net income (profit)"), Amount(r, "Net income (profit)"));
        Assert.Equal(kind == BusinessKind.SoleProprietor, r.Rows.Any(x => x.Texts[0].Contains("Not on a tax line yet")));
        Assert.Contains(basis, r.Basis);
        if (kind == BusinessKind.SoleProprietor) Assert.Equal((120m, 48m, 200m, 50.01m, 600m), (Amount(r, "15   Insurance (other than health)"), Amount(r, "24a   Travel"), Amount(r, "8   Advertising"), Amount(r, "24b   Deductible meals"), Amount(r, "20b   Rent, other business property")));
        if (kind == BusinessKind.Partnership) Assert.Equal((180m, 180m, 418.01m), (Amount(r, "10   Guaranteed payments to partners"), Amount(r, "Guaranteed payments, from line 10"), Amount(r, "21   Other deductions")));
    }

    /// <summary>What the Settings page does to the books themselves.</summary>
    private static async Task SwitchAsync(TestBooks b, BusinessKind kind)
    {
        await using var db = b.Open();
        (await db.Company.SingleAsync()).Kind = kind;
        foreach (var a in await db.Accounts.ToListAsync()) a.TaxLine = TaxForm.Move(a.TaxLine, a.Name, a.Type, kind);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Changing_to_another_form_and_back_puts_every_account_where_it_was()
    {
        foreach (var kind in Enum.GetValues<BusinessKind>())
        {
            await using var b = await TestBooks.CreateAsync();
            await SwitchAsync(b, kind);
            await SwitchAsync(b, BusinessKind.SCorporation);
            await using var db = b.Open();
            var now = await db.Accounts.ToDictionaryAsync(a => a.Name, a => a.TaxLine);
            Assert.All(ChartOfAccounts.SCorporationServices, t => Assert.Equal((t.Name, t.Tax), (t.Name, now[t.Name])));
        }
        Assert.Equal(TaxLine.Insurance, TaxForm.Move(TaxLine.OtherDeductions, "Liability insurance", AccountType.Expense, BusinessKind.SoleProprietor));
        Assert.Equal(TaxLine.OtherDeductions, TaxForm.Move(TaxLine.OtherDeductions, "Health insurance", AccountType.Expense, BusinessKind.SoleProprietor));
        Assert.Null(TaxForm.Move(TaxLine.OfficerPay, "My wages", AccountType.Expense, BusinessKind.SoleProprietor));
    }

    [Fact]
    public async Task Setup_and_settings_give_each_kind_its_own_accounts()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        Assert.Equal(("SCorporation", "Form 1120-S"), ((await owner.GetAsync("/api/company")).GetProperty("kind").GetString(), (await owner.GetAsync("/api/company")).GetProperty("taxForm").GetString()));
        var (before, text) = ((await owner.GetAsync("/api/accounts")).GetArrayLength(), (await owner.GetAsync("/api/accounts")).GetRawText());

        // Looking first changes nothing.
        var look = await owner.ExpectAsync(HttpStatusCode.OK, HttpMethod.Put, "/api/company/kind", new { kind = "SoleProprietor", apply = false });
        Assert.Equal(text, (await owner.GetAsync("/api/accounts")).GetRawText());
        Assert.Equal(["Owner's Investment", "Owner's Draws", "Car and Truck"], look.GetProperty("adds").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal(["Officer Compensation"], look.GetProperty("unsure").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal((before, "Form 1120-S"), ((await owner.GetAsync("/api/accounts")).GetArrayLength(), (await owner.GetAsync("/api/company")).GetProperty("taxForm").GetString()));

        await owner.ExpectAsync(HttpStatusCode.OK, HttpMethod.Put, "/api/company/kind", new { kind = "SoleProprietor", apply = true });
        Assert.Equal((before + 3, "Schedule C"), ((await owner.GetAsync("/api/accounts")).GetArrayLength(), (await owner.GetAsync("/api/company")).GetProperty("taxForm").GetString()));
        Assert.Contains((await owner.GetAsync("/api/tax-lines")).EnumerateArray(), l => l.GetProperty("line").GetString() == "Utilities");
        // Only lines on this form can be chosen.
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Put, "/api/accounts/tax-line", new { accountIds = new[] { await owner.AccountAsync("Rent") }, taxLine = "GuaranteedPayments" });
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Put, "/api/accounts/tax-line", new { accountIds = new[] { await owner.AccountAsync("Rent") }, taxLine = "EquipmentRent" });
    }

    [Fact]
    public async Task A_new_partnership_starts_with_partners_accounts()
    {
        await using var server = new TestServer();
        var client = await server.NewClientAsync();
        await client.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, "/api/setup", new { userName = "owner", password = TestServer.Password, companyName = "Two of Us", booksBegin = "2027-01-01", kind = "Partnership" });
        await client.RefreshAsync();
        var names = (await client.GetAsync("/api/accounts")).EnumerateArray().Select(a => a.GetProperty("name").GetString()).ToList();
        Assert.Contains("Partner Contributions", names);
        Assert.Contains("Guaranteed Payments to Partners", names);
        Assert.DoesNotContain("Common Stock", names);
        Assert.Equal("Form 1065", (await client.GetAsync("/api/company")).GetProperty("taxForm").GetString());
    }

    /// <summary>Worked out by hand.</summary>
    [Fact]
    public async Task Tax_summary_arranges_the_year_and_still_adds_up_to_profit()
    {
        await using var s = await Shop.OpenAsync();
        var b = s.Books;
        await b.PostAsync(b.Entry("2026-12-31", ("Checking", 5000m), ("Furniture and Equipment", 900m), ("Loan from Shareholder", -1000m), ("Common Stock", -4900m)) with { Type = TransactionType.OpeningBalance });
        var a = await s.InvoiceAsync("2027-02-01", 10000m);
        await s.PayAsync(s.Money("2027-03-01", 6000m, "Checking", (a, 6000m)));
        foreach (var (account, amount) in new[] { ("Officer Compensation", 2000m), ("Payroll Taxes", 153m), ("Rent", 600m), ("Meals", 100.01m), ("Computer and Software", 250m), ("Dues and Subscriptions", 40m), ("Advertising and Marketing", 75m), ("Furniture and Equipment", 1500m), ("Shareholder Distributions", 700m), ("Loan from Shareholder", 500m) })
            await Cost(b, "2027-04-01", account, amount);
        await b.PostAsync(b.Entry("2027-04-02", ("Checking", 2000m), ("Loan from Shareholder", -2000m)));
        await b.PostAsync(b.Entry("2027-04-03", ("Checking", 5m), ("Interest Income", -5m)));
        await b.PostAsync(b.Entry("2027-12-31", ("Depreciation", 300m), ("Accumulated Depreciation", -300m)));
        await OnLine(b, "Dues and Subscriptions", null);
        await OnLine(b, "Advertising and Marketing", TaxLine.Contributions);

        var r = await RunAsync(b, ReportKind.TaxSummary, "2027-01-01", "2027-12-31");
        Assert.Equal((6000m, 2000m, 153m, 600m, 300m), (Amount(r, "Gross receipts or sales"), Amount(r, "7   Compensation of officers"), Amount(r, "Taxes and licenses"), Amount(r, "Rents"), Amount(r, "14   Depreciation")));
        // Software, and half of the meals.
        Assert.Equal((300.01m, 50.01m, 50m), (Amount(r, "20   Other deductions"), Amount(r, "Meals, the half you can usually deduct"), Amount(r, "Meals, the other half")));
        Assert.Equal((6000m, 3353.01m, 2646.99m), (Amount(r, "Total income"), Amount(r, "Total deductions"), Amount(r, "Ordinary business income (loss)")));
        Assert.Equal((5m, 75m, 50m, -40m), (Amount(r, "K 4   Interest income"), Amount(r, "Cash charitable contributions"), Amount(r, "K 16c   Nondeductible expenses"), Amount(r, "Dues and Subscriptions")));
        Assert.Equal((5m, -125m, -40m, 2486.99m), (Amount(r, "Plus income passed to the owners"), Amount(r, "Less costs passed to the owners"), Amount(r, "Not on a tax line yet"), Amount(r, "Net income (profit)")));
        Assert.Equal(Amount(await RunAsync(b, ReportKind.ProfitAndLoss, "2027-01-01", "2027-12-31"), "Net income (profit)"), Amount(r, "Net income (profit)"));
        Assert.Equal((2000m, 1500m, 0m, 700m, 2000m, 500m, 2500m), (Amount(r, "Officer wages, from line 7"), Amount(r, "property bought"), Amount(r, "sold or removed"), Amount(r, "Distributions to owners"), Amount(r, "Borrowed from owners"), Amount(r, "Loans paid back to owners"), Amount(r, "Still owed to owners at the end")));
        Assert.Contains("2026 Form 1120-S", r.Basis);

        var billed = await RunAsync(b, ReportKind.TaxSummary, "2027-01-01", "2027-12-31", cash: false, ReportCompare.PreviousYear);
        Assert.Equal([6646.99m, 0m, 6646.99m, null], Row(billed, "Ordinary business income (loss)"));
        Assert.Empty((await RunAsync(b, ReportKind.TaxSummary, "2026-01-01", "2026-12-31")).Rows);
        await s.CheckAsync();
    }

    [Fact]
    public async Task Costs_of_goods_come_off_income_and_starting_balances_are_not_purchases()
    {
        await using var b = await TestBooks.CreateAsync();
        // A year that includes the starting balances themselves, and something on its very first day.
        await b.PostAsync(b.Entry("2027-01-01", ("Checking", 1000m), ("Furniture and Equipment", 900m), ("Common Stock", -1900m)) with { Type = TransactionType.OpeningBalance });
        await b.PostAsync(b.Entry("2027-01-01", ("Checking", 500m), ("Consulting Income", -500m)));
        await Cost(b, "2027-02-01", "Office Supplies", 120m);
        await OnLine(b, "Office Supplies", TaxLine.CostOfGoods);
        var tax = await RunAsync(b, ReportKind.TaxSummary, "2027-01-01", "2027-12-31");
        Assert.Equal((380m, 0m, 380m, 380m), (Amount(tax, "6   Total income"), Amount(tax, "21   Total deductions"), Amount(tax, "Ordinary business income (loss)"), Amount(tax, "Net income (profit)")));
        Assert.Equal(0m, Amount(tax, "property bought"));
        var cash = await RunAsync(b, ReportKind.CashFlow, "2027-01-01", "2027-12-31");
        Assert.Equal((0m, 1380m, 1380m), (Amount(cash, "Cash at the start"), Amount(cash, "Change in cash"), Amount(cash, "Cash at the end")));
    }

    [Fact]
    public void Raising_a_budget_rounds_to_whole_dollars() =>
        Assert.Equal([105_00, 105_00, 10_00, 0, 0, 100_00], new[] { BudgetRules.Raise(100_00, 50_000), BudgetRules.Raise(99_60, 50_000), BudgetRules.Raise(9_50, 0), BudgetRules.Raise(-500, 50_000), BudgetRules.Raise(100_00, -1_000_000), BudgetRules.Raise(100_49, 0) });

    [Fact]
    public async Task A_cost_on_another_forms_line_is_listed_instead_of_lost()
    {
        await using var b = await TestBooks.CreateAsync();
        await Cost(b, "2027-03-10", "Travel", 75m);
        // Only Schedule C has a line for travel, and these books are an S corporation's.
        await using (var db = b.Open()) { (await db.Accounts.SingleAsync(a => a.Name == "Travel")).TaxLine = TaxLine.Travel; await db.SaveChangesAsync(); }

        var r = await RunAsync(b, ReportKind.TaxSummary, "2027-01-01", "2027-12-31");

        Assert.Equal((-75m, -75m), (Amount(r, "Not on a tax line yet"), Amount(r, "Net income (profit)")));
    }

    /// <summary>Worked out by hand, for a year that starts in July.</summary>
    [Fact]
    public async Task Budgets_compare_with_what_happened_and_never_touch_the_books()
    {
        await using var b = await TestBooks.CreateAsync(fiscalYearStartMonth: 7);
        await Cost(b, "2026-08-10", "Rent", 200m);
        await b.PostAsync(b.Entry("2026-07-05", ("Checking", 1000.40m), ("Consulting Income", -1000.40m)));
        await Cost(b, "2027-07-10", "Rent", 250m);
        await Cost(b, "2027-08-31", "Rent", 90m);
        await Cost(b, "2027-08-20", "Travel", 30m);
        await b.PostAsync(b.Entry("2027-08-05", ("Checking", 900m), ("Consulting Income", -900m)));
        var before = await b.BalancesAsync("2028-06-30");
        await using (var db = b.Open()) Assert.False(await db.Budgets.AnyAsync());

        // Last year, raised by 10%, is only a suggestion.
        var idea = await DoAsync(b, (_, x) => x.SuggestAsync(2027, BudgetSource.LastYear, 10));
        Assert.Equal([0m, 220m], idea.Single(i => i.AccountId == b.Id("Rent")).Months.Take(2));
        Assert.Equal(1100m, idea.Single(i => i.AccountId == b.Id("Consulting Income")).Months[0]);
        Assert.False((await DoAsync(b, (_, x) => x.GetAsync(2027))).Exists);

        await DoAsync(b, async (_, x) => { await x.SaveAsync(2027, Plan(b, ("Rent", [500m]), ("Insurance", [1m])), "t"); return 0; });
        await DoAsync(b, async (_, x) => { await x.SaveAsync(2027, Plan(b, ("Rent", [100m, 200m, 300m]), ("Consulting Income", [1000m, 1000m]), ("Insurance", [60m])), "t"); return 0; });
        var saved = await DoAsync(b, (_, x) => x.GetAsync(2027));
        Assert.Equal((new DateOnly(2027, 7, 1), new DateOnly(2028, 6, 30), true, true, false), (saved.From, saved.To, saved.Exists, saved.HasLastYear, saved.HasLastBudget));
        Assert.Equal(600m, saved.Rows.Single(r => r.Name == "Rent").Months.Sum());
        Assert.Equal(200m, saved.Rows.Single(r => r.Name == "Rent").LastYear[1]);
        Assert.Equal(["Consulting Income"], saved.Rows.Where(r => r.IsIncome && r.Months.Sum() > 0).Select(r => r.Name));

        // Partway through a month still covers the whole month.
        var r = await RunAsync(b, ReportKind.Budget, "2027-07-15", "2027-08-02");
        Assert.Equal("Jul 1, 2027 to Aug 31, 2027", r.Period);
        Assert.Equal([340m, 300m, -40m, 113.3m], Row(r, "Rent"));
        Assert.Equal([0m, 60m, 60m, 0m], Row(r, "Insurance"));
        Assert.Equal([30m, 0m, -30m, null], Row(r, "Travel"));
        Assert.Equal([900m, 2000m, 1100m, 45m], Row(r, "Total income"));
        Assert.Equal([370m, 360m, -10m, 102.8m], Row(r, "Total spending"));
        Assert.Equal([530m, 1640m, 1110m, 32.3m], Row(r, "Net income (profit)"));
        Assert.Empty((await RunAsync(b, ReportKind.Budget, "2026-07-01", "2027-06-30")).Rows);

        // Rent used 340 of 300.  Travel had no budget, so it can't be over.
        Assert.Equal([new OverBudget("Rent", 340m, 300m)], await DoAsync(b, (x, _) => x.OverBudgetAsync(new(2027, 8, 3))));
        Assert.Empty(await DoAsync(b, (x, _) => x.OverBudgetAsync(new(2027, 9, 3)))); // September's budget covers it
        Assert.Equal((1, 40m), (await DoAsync(b, (x, _) => x.OverviewAsync(new(2027, 8, 3)))).Tasks.Where(t => t.Kind == TaskKind.OverBudget).Select(t => (t.Count, t.Amount)).Single());

        // July's rent came before this budget began, so only August's 90 counts.
        await DoAsync(b, async (_, x) => { await x.SaveAsync(2027, Plan(b, ("Rent", [0m, 80m])), "t"); return 0; });
        Assert.Equal([new OverBudget("Rent", 90m, 80m)], await DoAsync(b, (x, _) => x.OverBudgetAsync(new(2027, 8, 3))));
        await DoAsync(b, async (_, x) => { await x.SaveAsync(2027, Plan(b, ("Rent", [100m, 200m, 300m])), "t"); return 0; });

        Assert.Equal(before, await b.BalancesAsync("2028-06-30"));
        await Assert.ThrowsAsync<LedgerException>(() => DoAsync(b, async (_, x) => { await x.SaveAsync(2027, Plan(b, ("Rent", [-1m])), "t"); return 0; }));
        await Assert.ThrowsAsync<LedgerException>(() => DoAsync(b, async (_, x) => { await x.SaveAsync(2027, Plan(b, ("Checking", [1m])), "t"); return 0; }));
        Assert.Equal(600m, (await DoAsync(b, (_, x) => x.GetAsync(2027))).Rows.Single(x => x.Name == "Rent").Months.Sum());
    }

    [Fact]
    public async Task Adjusting_entries_are_shown_apart_from_the_rest()
    {
        await using var b = await TestBooks.CreateAsync();
        await Cost(b, "2026-05-01", "Rent", 100m);
        await b.PostAsync(b.Entry("2025-12-31", ("Depreciation", 9m), ("Accumulated Depreciation", -9m)) with { IsAdjusting = true });
        await b.PostAsync(b.Entry("2026-12-31", ("Depreciation", 40m), ("Rent", -100m), ("Office Supplies", 100m), ("Accumulated Depreciation", -40m)) with { IsAdjusting = true });
        var r = await RunAsync(b, ReportKind.TrialBalance, "2026-01-01", "2026-12-31", detail: true);
        Assert.Equal([100m, null, null, 100m, null, null], Row(r, "Rent"));
        Assert.Equal([null, null, 100m, null, 100m, null], Row(r, "Office Supplies"));
        Assert.Equal([null, 9m, null, 40m, null, 49m], Row(r, "Accumulated Depreciation")); // the earlier year's is already part of the balance
        Assert.Equal([109m, 109m, 140m, 140m, 149m, 149m], Row(r, "Total"));
        await using var db = b.Open();
        var ledger = new LedgerService(db);
        await Assert.ThrowsAsync<LedgerException>(() => ledger.PostAsync(b.Entry("2026-12-31", ("Rent", 1m), ("Checking", -1m)) with { Type = TransactionType.Expense, IsAdjusting = true }, "t"));
        Assert.Contains("\"IsAdjusting\":true", (await b.AuditAsync()).Last().AfterJson);
    }

    [Fact]
    public async Task Home_asks_for_the_finished_year_until_it_is_sent()
    {
        await using var b = await TestBooks.CreateAsync();
        Task<bool> Asked(string today) => DoAsync(b, async (r, _) => (await r.OverviewAsync(DateOnly.Parse(today))).Tasks.Any(t => t.Kind == TaskKind.YearEnd));
        await b.PostAsync(b.Entry("2026-12-31", ("Checking", 5m), ("Common Stock", -5m)) with { Type = TransactionType.OpeningBalance });
        Assert.False(await Asked("2027-01-05")); // the old books cover that year
        await Cost(b, "2027-03-01", "Rent", 5m);
        Assert.False(await Asked("2027-12-31"));
        Assert.True(await Asked("2028-01-01"));
        Assert.False(await Asked("2028-07-01"));
        Assert.Equal(new[] { 0, 1 }, await DoAsync(b, async (r, _) => new[] { (await r.MonthEndAsync(2027, 11)).Tasks.Count(t => t.Kind == TaskKind.YearEnd), (await r.MonthEndAsync(2027, 12)).Tasks.Single(t => t.Kind == TaskKind.YearEnd).Count }));

        await OnLine(b, "Rent", null);
        var year = await DoAsync(b, (r, _) => r.YearEndAsync(2027, new(2028, 1, 5)));
        Assert.Equal((true, false, false), (year.Over, year.Locked, year.Sent));
        Assert.Equal(["Rent"], year.NoTaxLine);
        Assert.Contains(year.Tasks, t => t.Kind == TaskKind.Reconcile);
        Assert.Empty(year.Problems);

        await DoAsync(b, async (r, _) => { await r.MarkYearSentAsync(2027, null, "t"); return 0; });
        await DoAsync(b, async (r, _) => { await r.MarkYearSentAsync(2025, null, "t"); return 0; }); // sending an older one again doesn't undo it
        Assert.False(await Asked("2028-01-01"));
        Assert.True((await DoAsync(b, (r, _) => r.YearEndAsync(2027, new(2028, 1, 5)))).Sent);
    }

    [Fact]
    public async Task The_accountant_gets_one_file_with_every_report()
    {
        using var smtp = new FakeSmtp();
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        await owner.PostAsync("/api/journal", await owner.JournalAsync("2025-05-05", 1234.5m));
        var month = new { date = "2025-12-31", number = "", memo = "Depreciation", isAdjusting = true, lines = new object[] { new { accountId = await owner.AccountAsync("Depreciation"), debit = 34.5m, credit = 0m, memo = "" }, new { accountId = await owner.AccountAsync("Accumulated Depreciation"), debit = 0m, credit = 34.5m, memo = "" } } };
        Assert.True((await owner.PostAsync("/api/journal", month)).GetProperty("isAdjusting").GetBoolean());
        var info = await owner.GetAsync("/api/year-end/2025");
        Assert.Equal((1, false), (info.GetProperty("adjusting").GetInt32(), info.GetProperty("sent").GetBoolean()));

        string[] Names(byte[] bytes) { using var zip = new ZipArchive(new MemoryStream(bytes)); return [.. zip.Entries.Where(e => e.Length > 1000).Select(e => e.FullName)]; }
        string[] reports = ["1 Profit and Loss 2025-01-01 to 2025-12-31", "2 Balance Sheet 2025-12-31", "3 Trial Balance with Adjustments 2025-12-31", "4 General Ledger 2025-01-01 to 2025-12-31", "5 Tax Summary 2025-01-01 to 2025-12-31", "6 Unpaid Invoices by Age 2025-12-31"];
        string[] expected = ["Changes to send back.xlsx", .. reports.SelectMany(r => new[] { $"PDF/{r}.pdf", $"Excel/{r}.xlsx" })];
        Assert.Equal(expected, Names(await owner.BytesAsync("/api/year-end/2025/package")));

        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Put, "/api/email/smtp", new { fromName = "Acme", fromAddress = "me@acme.test", copyToSelf = false, host = "127.0.0.1", port = smtp.Port, user = "me", password = "secret" });
        var draft = await owner.GetAsync("/api/year-end/2025/email");
        Assert.Equal("Test Co: reports for the year ended December 31, 2025", draft.GetProperty("subject").GetString());
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, "/api/year-end/2025/email", new { to = "cpa@books.test", cc = "", subject = "Year", body = "Here you go." });
        var file = Assert.IsType<MimePart>(Assert.Single(Assert.Single(smtp.Messages).Attachments));
        Assert.Equal(("Test Co reports for 2025-12-31.zip", "application/zip"), (file.FileName, file.ContentType.MimeType));
        using var bytes = new MemoryStream();
        await file.Content!.DecodeToAsync(bytes);
        Assert.Equal(expected, Names(bytes.ToArray()));
        Assert.True((await owner.GetAsync("/api/year-end/2025")).GetProperty("sent").GetBoolean());
        Assert.Equal("cpa@books.test", (await owner.GetAsync("/api/year-end/2025/email")).GetProperty("to").GetString()); // remembered for next year
        Assert.Single((await owner.GetAsync("/api/year-end/2025/emails")).EnumerateArray());
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Get, $"/api/year-end/{DateTime.Today.Year}/package"); // not over yet

        var rent = await owner.AccountAsync("Rent");
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Put, "/api/accounts/tax-line", new { accountIds = new[] { rent }, taxLine = "Repairs" });
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Put, "/api/accounts/tax-line", new { accountIds = new[] { rent }, taxLine = "OwnerLoans" });
        Assert.Equal("Repairs", (await owner.GetAsync("/api/accounts")).EnumerateArray().Single(a => a.GetProperty("id").GetInt32() == rent).GetProperty("taxLine").GetString());
    }
}
