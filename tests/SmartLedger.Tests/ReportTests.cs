using System.Net;
using Microsoft.EntityFrameworkCore;
using ClosedXML.Excel;
using SmartLedger.Core;
using SmartLedger.Data;
using Shop = SmartLedger.Tests.PaymentTests.Shop;

namespace SmartLedger.Tests;

public class ReportTests
{
    private static async Task<Report> RunAsync(TestBooks b, ReportKind kind, string? from, string to, bool cash, ReportCompare compare = ReportCompare.None, string? account = null, bool detail = false)
    {
        await using var db = b.Open();
        return await new ReportService(db).CreateAsync(kind, new(DateOnly.Parse(to), from is null ? null : DateOnly.Parse(from), cash, compare, account is null ? null : b.Id(account), detail));
    }
    private static decimal?[] Row(Report r, string label) => [.. r.Rows.Single(x => x.Texts[^1] == label && x.Kind != ReportRowKind.Section).Values];
    private static decimal Amount(Report r, string label) => r.Rows.SingleOrDefault(x => x.Texts[^1] == label && x.Kind != ReportRowKind.Section)?.Values[0] ?? 0;

    private static async Task SpendAsync(TestBooks b, string date, decimal amount, string to, string from = "Checking", string? vendor = null)
    {
        await using var db = b.Open();
        int? id = null;
        if (vendor is not null)
        {
            var found = db.Vendors.SingleOrDefault(v => v.Name == vendor) ?? db.Vendors.Add(new Vendor { Name = vendor }).Entity;
            await db.SaveChangesAsync();
            id = found.Id;
        }
        await new SpendingService(db, new LedgerService(db)).CreateAsync(new ExpenseInput(DateOnly.Parse(date), id, b.Id(from), false, "", "", [new(b.Id(to), "", amount)]), "t");
    }

    /// <summary>A small example worked out by hand.</summary>
    private static async Task<Shop> ExampleAsync()
    {
        var s = await Shop.OpenAsync();
        var a = await s.InvoiceAsync("2026-12-10", 1000m); // billed in 2026, paid 400 then 600
        await s.PayAsync(s.Money("2026-12-20", 400m, "Checking", (a, 400m)));
        await s.PayAsync(s.Money("2027-01-15", 600m, "Checking", (a, 600m)));
        await s.InvoiceAsync("2027-01-20", 500m, s.Globex); // never paid
        await SpendAsync(s.Books, "2026-12-05", 50m, "Rent");
        await SpendAsync(s.Books, "2027-01-08", 120m, "Rent", vendor: "Landlord");
        await SpendAsync(s.Books, "2027-01-09", 30m, "Insurance", "Credit Card");
        await s.Books.PostAsync(s.Books.Entry("2027-01-31", ("Checking", 2m), ("Interest Income", -2m)));
        return s;
    }

    [Fact]
    public async Task Profit_and_loss_on_both_bases()
    {
        await using var s = await ExampleAsync();
        var cash = await RunAsync(s.Books, ReportKind.ProfitAndLoss, "2027-01-01", "2027-01-31", true, ReportCompare.PreviousPeriod);
        Assert.Equal(["Jan 2027", "Dec 2026", "Change", "Change %"], cash.Columns.Select(c => c.Label));
        Assert.Equal([600m, 400m, 200m, 50m], Row(cash, "Total income"));
        Assert.Equal([150m, 50m, 100m, 200m], Row(cash, "Total expenses"));
        Assert.Equal([450m, 350m, 100m, 28.6m], Row(cash, "Operating profit"));
        Assert.Equal([2m, 0m, 2m, null], Row(cash, "Interest Income"));
        Assert.Equal([452m, 350m, 102m, 29.1m], Row(cash, "Net income (profit)"));
        var accrual = await RunAsync(s.Books, ReportKind.ProfitAndLoss, "2027-01-01", "2027-01-31", false, ReportCompare.PreviousYear);
        Assert.Equal([500m, 0m, 500m, null], Row(accrual, "Total income"));
        Assert.Equal(352m, Amount(accrual, "Net income (profit)"));
    }

    [Fact]
    public async Task Costs_and_other_items_have_their_own_subtotals()
    {
        await using var b = await TestBooks.CreateAsync();
        await b.PostAsync(b.Entry("2027-01-05", ("Checking", 55m), ("Consulting Income", -100m), ("Subcontractors", 30m), ("Rent", 10m), ("Interest Expense", 5m)));
        var r = await RunAsync(b, ReportKind.ProfitAndLoss, "2027-01-01", "2027-01-31", true);
        Assert.Equal((30m, 70m, 10m, 60m, 5m, 55m), (Amount(r, "Total cost of services"), Amount(r, "Gross profit"), Amount(r, "Total expenses"), Amount(r, "Operating profit"), Amount(r, "Total other expenses"), Amount(r, "Net income (profit)")));
    }

    [Fact]
    public async Task Balance_sheet_on_both_bases()
    {
        await using var s = await ExampleAsync();
        var accrual = await RunAsync(s.Books, ReportKind.BalanceSheet, null, "2027-01-31", false, ReportCompare.PreviousPeriod);
        Assert.Equal([832m, 350m], Row(accrual, "Checking")[..2]);
        Assert.Equal([500m, 600m], Row(accrual, "Accounts Receivable")[..2]);
        Assert.Equal([30m, 0m], Row(accrual, "Credit Card")[..2]);
        Assert.Equal([950m, 0m], Row(accrual, "Retained Earnings")[..2]); // 2026's profit moves here on January 1
        Assert.Equal([352m, 950m], Row(accrual, "Profit so far this year")[..2]);
        Assert.Equal([1332m, 950m], Row(accrual, "Total assets")[..2]);
        Assert.Equal([1332m, 950m], Row(accrual, "Total liabilities and equity")[..2]);
        var cash = await RunAsync(s.Books, ReportKind.BalanceSheet, null, "2027-01-31", true);
        Assert.Equal((0m, 350m, 452m, 832m, 832m), (Amount(cash, "Accounts Receivable"), Amount(cash, "Retained Earnings"), Amount(cash, "Profit so far this year"), Amount(cash, "Total assets"), Amount(cash, "Total liabilities and equity")));
    }

    [Fact]
    public async Task The_overview_agrees_with_the_reports()
    {
        await using var s = await ExampleAsync();
        await s.PayAsync(s.Money("2027-01-25", 40m, "Undeposited Funds"));
        await SpendAsync(s.Books, "2027-01-26", 9m, "Uncategorized Expense");
        await using var db = s.Books.Open();
        var reports = new ReportService(db);
        var o = await reports.OverviewAsync(new(2027, 1, 31));
        Assert.Equal((823m, 40m, 460m, 500m), (o.Cash, o.Waiting, o.Owed, o.Overdue));
        Assert.Equal((1, 1, 602m, 159m), (o.UnpaidCount, o.OverdueCount, o.YearIncome, o.YearSpending));
        Assert.Equal((new DateOnly(2026, 12, 1), 400m, 50m), (o.Months[4].Month, o.Months[4].Income, o.Months[4].Spending));
        Assert.Equal(new(new(2027, 1, 1), 602m, 159m), o.Months[5]);
        Assert.Equal([TaskKind.Deposits, TaskKind.NotSent, TaskKind.Overdue, TaskKind.Uncategorized, TaskKind.Reconcile, TaskKind.YearEnd], o.Tasks.Select(t => t.Kind));
        Assert.Equal((9m, "Checking"), (o.Tasks[3].Amount, o.Tasks[4].Names.Single()));
        var december = await reports.MonthEndAsync(2026, 12);
        Assert.False(december.Locked);
        BookTask Task(TaskKind kind) => december.Tasks.Single(t => t.Kind == kind);
        Assert.Equal((0, 0, 1, 600m), (Task(TaskKind.BankLines).Count, Task(TaskKind.Deposits).Count, Task(TaskKind.NotSent).Count, Task(TaskKind.Overdue).Amount));
    }

    [Theory]
    [InlineData("2027-01-01", null, 1)] // New Year's Day doesn't hide what last year still needs
    [InlineData("2027-12-31", null, 1)]
    [InlineData("2028-01-01", null, 0)] // two years back is history
    [InlineData("2027-01-01", "2026-12-31", 0)] // locked years are finished
    [InlineData("2027-01-01", "2026-12-28", 1)]
    [InlineData("2027-01-01", "2026-12-29", 0)]
    public async Task Home_keeps_asking_about_last_years_uncategorized_entries_until_they_are_locked(string today, string? locked, int expected)
    {
        await using var s = await ExampleAsync();
        await SpendAsync(s.Books, "2026-12-29", 42m, "Uncategorized Expense");
        await using var db = s.Books.Open();
        if (locked is not null) { (await db.Company.SingleAsync()).ClosingDate = DateOnly.Parse(locked); await db.SaveChangesAsync(); }
        var found = (await new ReportService(db).OverviewAsync(DateOnly.Parse(today))).Tasks.Where(t => t.Kind == TaskKind.Uncategorized).ToList();
        Assert.Equal((expected, expected * 42m), (found.Sum(t => t.Count), found.Sum(t => t.Amount)));
    }

    [Fact]
    public async Task Home_counts_an_invoice_as_late_the_day_after_it_is_due_and_leaves_out_void_ones()
    {
        await using var s = await ExampleAsync();
        var mistake = await s.InvoiceAsync("2027-01-05", 75m, s.Globex);
        await s.SellAsync(x => x.VoidAsync(TransactionType.Invoice, mistake, 1, "t", null));
        await using var db = s.Books.Open();
        var reports = new ReportService(db);
        var due = await reports.OverviewAsync(new(2027, 1, 20));
        Assert.Equal((500m, 0m, 1, 0), (due.Owed, due.Overdue, due.UnpaidCount, due.OverdueCount));
        var after = await reports.OverviewAsync(new(2027, 1, 21));
        Assert.Equal((500m, 500m, 1, 1), (after.Owed, after.Overdue, after.UnpaidCount, after.OverdueCount));
    }

    [Fact]
    public async Task A_months_checklist_shows_how_things_stood_when_it_ended()
    {
        await using var s = await ExampleAsync();
        var check = await s.PayAsync(s.Money("2027-01-25", 40m, "Undeposited Funds"));
        await s.DepositAsync(s.ToBank("2027-02-03", check));
        await s.Books.PostAsync(s.Books.Entry("2027-01-02", ("Checking", 10m), ("Opening Balance Equity", -10m)));
        await using var db = s.Books.Open();
        var reports = new ReportService(db);
        async Task<BookTask> TaskAsync(int year, int month, TaskKind kind) => (await reports.MonthEndAsync(year, month)).Tasks.Single(t => t.Kind == kind);
        Assert.Equal((1, 40m), ((await TaskAsync(2027, 1, TaskKind.Deposits)).Count, (await TaskAsync(2027, 1, TaskKind.Deposits)).Amount)); // still in the drawer on January 31
        Assert.Equal(0, (await TaskAsync(2027, 2, TaskKind.Deposits)).Count);
        Assert.Equal((0, 1), ((await TaskAsync(2026, 12, TaskKind.StartingBalances)).Count, (await TaskAsync(2027, 1, TaskKind.StartingBalances)).Count));
    }

    [Fact]
    public async Task Aging_sorts_by_lateness_and_looks_back_in_time()
    {
        await using var s = await ExampleAsync();
        await s.PayAsync(s.Money("2027-01-25", 70m, "Checking")); // not for any invoice
        var dec = await RunAsync(s.Books, ReportKind.Aging, null, "2026-12-31", true, detail: true);
        Assert.Equal([null, 600m, null, null, null, null, 600m], Row(dec, "Acme")); // January's payment hadn't happened yet
        Assert.StartsWith("Invoice", dec.Rows[1].Texts[0]);
        var mar = await RunAsync(s.Books, ReportKind.Aging, null, "2027-03-31", true);
        Assert.Equal([null, null, null, null, null, -70m, -70m], Row(mar, "Acme"));
        Assert.Equal([null, null, null, 500m, null, null, 500m], Row(mar, "Globex")); // 70 days late
        Assert.Equal(430m, Row(mar, "Total")[6]);
        foreach (var (day, column) in new[] { ("2027-01-20", 0), ("2027-01-21", 1), ("2027-02-19", 1), ("2027-02-20", 2), ("2027-03-21", 2), ("2027-03-22", 3), ("2027-04-20", 3), ("2027-04-21", 4) })
            Assert.Equal(500m, Row(await RunAsync(s.Books, ReportKind.Aging, null, day, false), "Globex")[column]);
    }

    [Fact]
    public async Task Income_by_customer_and_expenses_by_vendor()
    {
        await using var s = await ExampleAsync();
        var cash = await RunAsync(s.Books, ReportKind.IncomeByCustomer, "2027-01-01", "2027-01-31", true, detail: true);
        Assert.Equal((600m, 0m, 2m, 602m), (Amount(cash, "Acme"), Amount(cash, "Globex"), Amount(cash, "Not from a customer"), Amount(cash, "Total income")));
        Assert.Contains(cash.Rows, r => r is { Kind: ReportRowKind.Detail, TransactionType: TransactionType.Payment } && r.Values[0] == 600m);
        var accrual = await RunAsync(s.Books, ReportKind.IncomeByCustomer, "2027-01-01", "2027-01-31", false);
        Assert.Equal((0m, 500m), (Amount(accrual, "Acme"), Amount(accrual, "Globex")));
        var spent = await RunAsync(s.Books, ReportKind.ExpensesByVendor, "2026-12-01", "2027-01-31", true, ReportCompare.ByMonth);
        Assert.Equal([0m, 120m, 120m], Row(spent, "Landlord"));
        Assert.Equal([50m, 30m, 80m], Row(spent, "No vendor named"));
    }

    [Fact]
    public async Task The_ledger_shows_running_balances_and_rolls_profit_forward()
    {
        await using var s = await ExampleAsync();
        var checking = await RunAsync(s.Books, ReportKind.GeneralLedger, "2027-01-01", "2027-01-31", true, account: "Checking");
        Assert.Equal([350m, 230m, 830m, 832m, 832m], checking.Rows.Select(r => r.Values[1])); // opening, rent, payment, interest, closing
        Assert.Equal([-120m, 600m, 2m, 482m], checking.Rows.Skip(1).Select(r => r.Values[0]));
        var retained = await RunAsync(s.Books, ReportKind.GeneralLedger, "2026-06-01", "2027-06-30", true, account: "Retained Earnings");
        Assert.Equal([0m, 350m, 350m], retained.Rows.Select(r => r.Values[1]));
        // On the cash basis, a payment and the invoice it covers cancel out.
        Assert.Empty((await RunAsync(s.Books, ReportKind.GeneralLedger, "2026-01-01", "2027-06-30", true, account: "Accounts Receivable")).Rows);
        Assert.Equal(500m, (await RunAsync(s.Books, ReportKind.GeneralLedger, "2026-01-01", "2027-06-30", false, account: "Accounts Receivable")).Rows[^1].Values[1]);
    }

    [Theory]
    [InlineData("2027-01-01", "2027-03-31", "Oct 1, 2026 to Dec 31, 2026")]
    [InlineData("2028-02-01", "2028-02-29", "Jan 2028")]
    [InlineData("2027-01-10", "2027-01-19", "Dec 31, 2026 to Jan 9, 2027")]
    public async Task The_period_before(string from, string to, string expected)
    {
        await using var b = await TestBooks.CreateAsync();
        Assert.Equal(expected, (await RunAsync(b, ReportKind.ProfitAndLoss, from, to, true, ReportCompare.PreviousPeriod)).Columns[1].Label);
        if (to == "2028-02-29") Assert.Equal("Feb 2027", (await RunAsync(b, ReportKind.ProfitAndLoss, from, to, true, ReportCompare.PreviousYear)).Columns[1].Label);
    }

    [Fact]
    public async Task The_end_of_a_short_month_is_compared_with_the_end_of_a_long_one()
    {
        await using var b = await TestBooks.CreateAsync();
        Assert.Equal("Jan 31, 2027", (await RunAsync(b, ReportKind.BalanceSheet, null, "2027-02-28", true, ReportCompare.PreviousPeriod)).Columns[1].Label);
        Assert.Equal("Feb 2028", (await RunAsync(b, ReportKind.ProfitAndLoss, "2029-02-01", "2029-02-28", true, ReportCompare.PreviousYear)).Columns[1].Label);
    }

    /// <summary>Every report reads the books in its own way, so on any books at all they must agree with each other.</summary>
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 7)]
    [InlineData(3, 1)]
    public async Task Reports_agree_with_each_other_on_random_books(int seed, int yearStart)
    {
        await using var s = await Shop.OpenAsync();
        await using (var db = s.Books.Open()) { db.Company.Single().FiscalYearStartMonth = yearStart; await db.SaveChangesAsync(); }
        var random = new Random(seed);
        string Day() => new DateOnly(2026, 3, 1).AddDays(random.Next(600)).ToString("yyyy-MM-dd");
        decimal Some() => random.Next(1, 90000) / 100m;
        var open = new List<(int Id, int Customer, decimal Left)>();
        for (var i = 0; i < 60; i++)
            switch (random.Next(6))
            {
                case 0 or 1:
                    var (customer, amount) = (random.Next(2) == 0 ? s.Acme : s.Globex, Some());
                    open.Add((await s.InvoiceAsync(Day(), amount, customer, account: random.Next(4) == 0 ? "Interest Income" : "Consulting Income"), customer, amount));
                    break;
                case 2 when open.Count > 0:
                    var at = random.Next(open.Count);
                    var (id, who, left) = open[at];
                    var part = random.Next(2) == 0 ? left : Math.Round(left / 3, 2);
                    if (part > 0) await s.PayAsync(s.Money(Day(), part + random.Next(2), "Checking", (id, part)) with { CustomerId = who });
                    open.RemoveAt(at);
                    if (left > part) open.Add((id, who, left - part));
                    break;
                case 3: await s.InvoiceAsync(Day(), Some(), type: TransactionType.CreditMemo); break;
                case 4: await SpendAsync(s.Books, Day(), Some(), "Rent", random.Next(2) == 0 ? "Checking" : "Credit Card", random.Next(2) == 0 ? "Landlord" : null); break;
                default: await s.Books.PostAsync(s.Books.Entry(Day(), (new[] { "Insurance", "Subcontractors", "Interest Expense" }[random.Next(3)], 7.77m), ("Checking", -7.77m))); break;
            }

        foreach (var cash in new[] { true, false })
            foreach (var (from, to) in new[] { ("2026-01-01", "2026-12-31"), ("2026-07-01", "2027-03-15"), ("2027-02-01", "2027-12-31") })
            {
                var profit = await RunAsync(s.Books, ReportKind.ProfitAndLoss, from, to, cash);
                var sheet = await RunAsync(s.Books, ReportKind.BalanceSheet, null, to, cash);
                Assert.Equal(Amount(sheet, "Total assets"), Amount(sheet, "Total liabilities and equity"));
                Assert.Equal(Amount(profit, "Total income") + Amount(profit, "Total other income"), Amount(await RunAsync(s.Books, ReportKind.IncomeByCustomer, from, to, cash), "Total income"));
                Assert.Equal(Amount(sheet, "Total assets") - Amount(await RunAsync(s.Books, ReportKind.BalanceSheet, null, DateOnly.Parse(from).AddDays(-1).ToString("yyyy-MM-dd"), cash), "Total assets")
                    - (Amount(sheet, "Credit Card") - Amount(await RunAsync(s.Books, ReportKind.BalanceSheet, null, DateOnly.Parse(from).AddDays(-1).ToString("yyyy-MM-dd"), cash), "Credit Card")), Amount(profit, "Net income (profit)")); // nothing here but profit changes what the owners have
                Assert.Equal(Amount(profit, "Total cost of services") + Amount(profit, "Total expenses") + Amount(profit, "Total other expenses"), Amount(await RunAsync(s.Books, ReportKind.ExpensesByVendor, from, to, cash), "Total expenses"));

                var months = await RunAsync(s.Books, ReportKind.ProfitAndLoss, from, to, cash, ReportCompare.ByMonth);
                foreach (var row in months.Rows.Where(r => r.Values[0] is not null)) Assert.Equal(row.Values[^1], row.Values.SkipLast(1).Sum());

                // Cash flow has to start and end with what the bank accounts really held.
                var before = await RunAsync(s.Books, ReportKind.BalanceSheet, null, DateOnly.Parse(from).AddDays(-1).ToString("yyyy-MM-dd"), cash);
                var flow = await RunAsync(s.Books, ReportKind.CashFlow, from, to, cash);
                Assert.Equal((Amount(before, "Checking"), Amount(sheet, "Checking"), Amount(profit, "Net income (profit)")), (Amount(flow, "Cash at the start"), Amount(flow, "Cash at the end"), Amount(flow, "Net income (profit)")));
                Assert.Equal(Amount(flow, "Change in cash"), flow.Rows.Where(r => r.Kind == ReportRowKind.Line && r.Level == 1).Sum(r => r.Values[0]));
                Assert.Equal(Amount(before, "Accounts Receivable") - Amount(sheet, "Accounts Receivable"), Amount(flow, cash ? "Paid by customers but not used on an invoice" : "Billed to customers but not received"));

                foreach (var kind in new[] { ReportKind.TaxSummary, ReportKind.CashFlow }) Assert.Equal(Amount(profit, "Net income (profit)"), Amount(await RunAsync(s.Books, kind, from, to, cash), "Net income (profit)"));

                // The ledger's closing balances are the balance sheet, and its activity is the profit and loss.
                var ledger = await RunAsync(s.Books, ReportKind.GeneralLedger, from, to, cash);
                foreach (var name in new[] { "Checking", "Credit Card", "Accounts Receivable", "Retained Earnings" })
                    Assert.Equal(Amount(sheet, name), ledger.Rows.SingleOrDefault(r => r.Texts[^1] == $"Total {name}")?.Values[1] ?? 0);
                foreach (var name in new[] { "Consulting Income", "Interest Income", "Rent", "Insurance" })
                    Assert.Equal(Amount(profit, name), ledger.Rows.SingleOrDefault(r => r.Texts[^1] == $"Total {name}")?.Values[0] ?? 0);
                if (!cash) Assert.Equal(Amount(sheet, "Accounts Receivable"), (await RunAsync(s.Books, ReportKind.Aging, null, to, false)).Rows.LastOrDefault()?.Values[6] ?? 0);
            }
        await s.CheckAsync();
    }

    /// <summary>Worked out by hand.</summary>
    [Fact]
    public async Task Cash_flow_explains_the_difference_between_profit_and_cash()
    {
        await using var s = await Shop.OpenAsync();
        var b = s.Books;
        // Old books: 5,000 in the bank, 3,000 of equipment, and 1,000 owed on the card.
        await b.PostAsync(b.Entry("2026-12-31", ("Checking", 5000m), ("Furniture and Equipment", 3000m), ("Credit Card", -1000m), ("Common Stock", -7000m)) with { Type = TransactionType.OpeningBalance });
        var a = await s.InvoiceAsync("2027-01-10", 4000m);
        await s.PayAsync(s.Money("2027-01-20", 2500m, "Undeposited Funds", (a, 2500m)));
        await SpendAsync(b, "2027-01-05", 300m, "Rent");
        await SpendAsync(b, "2027-01-06", 200m, "Office Supplies", "Credit Card");
        await SpendAsync(b, "2027-01-07", 1200m, "Furniture and Equipment");
        await b.PostAsync(b.Entry("2027-01-08", ("Credit Card", 900m), ("Checking", -900m)));
        await b.PostAsync(b.Entry("2027-01-09", ("Savings", 100m), ("Checking", -100m))); // only moves cash around
        await b.PostAsync(b.Entry("2027-01-15", ("Shareholder Distributions", 700m), ("Checking", -700m)));
        await b.PostAsync(b.Entry("2027-01-16", ("Checking", 2000m), ("Loan from Shareholder", -2000m)));
        await b.PostAsync(b.Entry("2027-01-31", ("Depreciation", 50m), ("Accumulated Depreciation", -50m)));

        var paid = await RunAsync(b, ReportKind.CashFlow, "2027-01-01", "2027-01-31", true);
        // 2,500 in, less 300, 200, and 50
        Assert.Equal((1950m, 50m, 0m, -700m), (Amount(paid, "Net income (profit)"), Amount(paid, "Depreciation, which uses no cash"), Amount(paid, "Paid by customers but not used on an invoice"), Amount(paid, "Charged to Credit Card but not paid")));
        Assert.Equal((1300m, -1200m, 1300m), (Amount(paid, "Cash from running the business"), Amount(paid, "Cash from equipment"), Amount(paid, "Cash from owners and loans")));
        Assert.Equal((1400m, 5000m, 6400m), (Amount(paid, "Change in cash"), Amount(paid, "Cash at the start"), Amount(paid, "Cash at the end")));
        Assert.DoesNotContain(paid.Rows, r => r.Texts[0].Contains("Savings") || r.Texts[0].Contains("Undeposited") || r.Texts[0] == "Starting balances");

        // Counting income when billed changes the profit and the reason, but never the cash.
        var billed = await RunAsync(b, ReportKind.CashFlow, "2027-01-01", "2027-01-31", false);
        Assert.Equal((3450m, -1500m, 1300m, 6400m), (Amount(billed, "Net income (profit)"), Amount(billed, "Billed to customers but not received"), Amount(billed, "Cash from running the business"), Amount(billed, "Cash at the end")));

        // The old equipment wasn't bought in this period.
        var both = await RunAsync(b, ReportKind.CashFlow, "2026-12-01", "2027-01-31", true, ReportCompare.ByMonth);
        Assert.Equal([5000m, 0m, 5000m], Row(both, "Starting balances"));
        Assert.Equal([0m, -1200m, -1200m], Row(both, "Furniture and Equipment"));
        Assert.Equal([0m, 5000m, 0m], Row(both, "Cash at the start"));
        Assert.Equal([5000m, 6400m, 6400m], Row(both, "Cash at the end"));
        Assert.Empty((await RunAsync(b, ReportKind.CashFlow, "2020-01-01", "2020-12-31", true)).Rows);
    }

    [Fact]
    public async Task Pdf_and_excel_hold_the_same_figures()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        await owner.PostAsync("/api/journal", await owner.JournalAsync("2027-01-05", 1234.5m));
        foreach (var kind in Enum.GetValues<ReportKind>())
            foreach (var extra in new[] { "", "&compare=ByMonth&detail=true", "&compare=PreviousYear" })
            {
                var query = $"/api/reports/{kind}/{{0}}?from=2027-01-01&to=2027-12-31&cashBasis=true{extra}";
                var pdf = await owner.SendAsync(HttpMethod.Get, string.Format(query, "pdf"));
                Assert.Equal((HttpStatusCode.OK, "%PDF"), (pdf.StatusCode, System.Text.Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync())[..4])));
                using var book = new XLWorkbook(await (await owner.SendAsync(HttpMethod.Get, string.Format(query, "excel"))).Content.ReadAsStreamAsync());
                if (kind == ReportKind.TrialBalance) Assert.Equal(1234.5, book.Worksheet(1).LastRowUsed()!.Cell(2).GetDouble());
            }
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Get, "/api/reports/ProfitAndLoss?from=2027-02-01&to=2027-01-01");
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Get, "/api/reports/ProfitAndLoss?from=2025-02-01&to=2027-01-01&compare=ByMonth");
    }
}
