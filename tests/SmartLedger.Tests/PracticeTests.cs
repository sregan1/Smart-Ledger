using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Tests;

public class PracticeTests
{
    private static async Task<TestBooks> BooksAsync(string today)
    {
        var b = await TestBooks.CreateAsync();
        await new PracticeCompany(b.Paths, b.Backups).StartOverAsync(DateOnly.Parse(today));
        return b;
    }

    /// <summary>The expected amounts were worked out by hand from the list of sample transactions.</summary>
    [Fact]
    public async Task Sample_books_have_the_documented_totals()
    {
        await using var b = await BooksAsync("2027-04-10");
        var cash = await b.BalancesAsync("2027-04-10", cash: true);
        Assert.Equal((15725.50m, 10500m, false), (cash["Checking"], cash["Savings"], cash.ContainsKey("Credit Card")));
        Assert.Equal((-18500m, 12000m, 918m, 2550m, 1800m), (cash["Consulting Income"], cash["Officer Compensation"], cash["Payroll Taxes"], cash["Rent"], cash["Subcontractors"]));
        // Last year: 30,853.00 brought in, and 2,707.00 of profit.  Distributions were 4 of 1,000.00, then 2,000.00.
        Assert.Equal((267m, 360m, 139.50m, 6000m, -33560m), (cash["Telephone and Internet"], cash["Computer and Software"], cash["Meals"], cash["Shareholder Distributions"], cash["Retained Earnings"]));
        var accrual = await b.BalancesAsync("2027-04-10", cash: false);
        Assert.Equal((8625m, -24725m, -35960m), (accrual["Accounts Receivable"], accrual["Consulting Income"], accrual["Retained Earnings"]));
        // One unpaid bill for 450.00, which counts only on the accrual basis.
        Assert.Equal((450m, -450m, false, false), (accrual["Advertising and Marketing"], accrual["Accounts Payable"], cash.ContainsKey("Advertising and Marketing"), cash.ContainsKey("Accounts Payable")));
        Assert.DoesNotContain("Opening Balance Equity", accrual.Keys);
        Assert.DoesNotContain("Undeposited Funds", accrual.Keys);

        // Work: 120 + 25 + 14 + 6 hours, of which 6 at $150.00 and 2 retainer hours at $150.00 aren't billed.
        await using (var look = b.Open())
        {
            var reports = new ReportService(look);
            var hours = await reports.CreateAsync(ReportKind.TimeByProject, new(new(2027, 3, 31), new(2027, 1, 1)));
            Assert.Equal([165 * 60, 165 * 60, 6 * 60], hours.Rows[^1].Values);
            var unbilled = await reports.CreateAsync(ReportKind.UnbilledWork, new(new(2027, 4, 10)));
            Assert.Equal([6 * 60, 900m, 300m, 0m, 1200m, 3750m], unbilled.Rows[^1].Values);
            Assert.Equal([4200m, 0m], (await reports.CreateAsync(ReportKind.Estimates, new(new(2027, 4, 10), new(2027, 4, 1)))).Rows[^1].Values);
            // The year before: 392 hours at 140.00 and 12 months at 1,000.00, plus 2,400.00 not yet paid.  Spending is 12 months of 5,287.75, plus 420.00 and 300.00, or 64,173.00.
            foreach (var (isCash, came, profit) in new[] { (true, 66880m, 2707m), (false, 69280m, 5107m) })
            {
                var year = await reports.CreateAsync(ReportKind.ProfitAndLoss, new(new(2026, 12, 31), new(2026, 1, 1), isCash));
                Assert.Equal([came, 6000m, 58173m, profit], new[] { "Total income", "Total cost of services", "Total expenses", "Net income (profit)" }.Select(n => year.Rows.Single(r => r.Texts[0] == n).Values[0]));
            }
            // Payroll: 12 paydays of 3,500.00 less 787.25, then 3 of 4,000.00 less 900.00.  The contractor: 12 months of 500.00, then 3 of 600.00.
            foreach (var (y, from, to, gross, home, contractor) in new[] { (2026, 1, 12, 42000m, 32553m, 6000m), (2027, 1, 3, 12000m, 9300m, 1800m) })
            {
                var pay = await reports.CreateAsync(ReportKind.Payroll, new(new DateOnly(y, to, 1).AddMonths(1).AddDays(-1), new(y, from, 1)));
                Assert.Contains(gross, pay.Rows[^1].Values);
                Assert.Contains(home, pay.Rows[^1].Values);
                var forms = await reports.CreateAsync(ReportKind.Form1099, new(new(y, 12, 31), new(y, 1, 1)));
                Assert.Equal([contractor, 0m], forms.Rows[^1].Values);
            }
            // The furniture: 4,200.00 less 1,400.00, over the four years left, is 700.00 a year.
            Assert.Empty(await EquipmentService.UnlistedAsync(look));
            Assert.True((await EquipmentService.TotalsAsync(look)) is { ListCost: 4200m, BooksCost: 4200m, ListWrittenOff: 1400m, BooksWrittenOff: 1400m });
            Assert.Equal(700m, (await new EquipmentService(look, new(look)).YearAsync(2026, new(2027, 4, 10))).Rows.Single().Suggested);
            // The last month: 6,000 and 1,200 came in.  Software was 120 against a plan of 100, phone 89 of 90, and lunch 46.50 of 50.
            var budget = await reports.CreateAsync(ReportKind.Budget, new(new(2027, 3, 31), new(2027, 3, 1), true));
            Assert.Equal([120m, 100m, -20m, 120m], budget.Rows.Single(r => r.Texts[0] == "Computer and Software").Values);
            Assert.Equal([7200m, 8000m, 6011.50m, 5996m, 1188.50m, 2004m], new[] { "Total income", "Total spending", "Net income (profit)" }.SelectMany(n => budget.Rows.Single(r => r.Texts[0] == n).Values.Take(2)));
            Assert.DoesNotContain((await reports.OverviewAsync(new(2027, 4, 10))).Tasks, t => t.Kind == TaskKind.OverBudget);
            Assert.True(await PracticeCompany.InfoAsync(look) is { IsWorkBilled: false, IsEstimateAnswered: false, IsBillPaid: false, IsWrittenOff: false });
            Assert.Equal((2, 1200m), (await reports.OverviewAsync(new(2027, 4, 10))).Tasks.Where(t => t.Kind == TaskKind.Unbilled).Select(t => (t.Count, t.Amount)).Single());
        }

        // Then the exercises: sort the last three bank lines, and reconcile to the made-up statement.
        await using var db = b.Open();
        var ledger = new LedgerService(db);
        var bank = new BankService(db, ledger, new SpendingService(db, ledger), new PaymentService(db, ledger));
        var checking = (await db.Accounts.SingleAsync(a => a.Name == "Checking")).Id;
        var before = await PracticeCompany.InfoAsync(db);
        Assert.Equal((new DateOnly(2027, 3, 31), 3, false), (before.StatementDate, before.LinesToSort, before.IsReconciled));
        foreach (var line in await bank.LinesAsync(checking, BankLineStatus.ToReview))
        {
            if (line.Suggestion == SuggestionKind.Payment) await bank.AddPaymentAsync(line.Id, new(line.Invoices[0].CustomerId, [new(line.Invoices[0].InvoiceId, 6000m)]), "t");
            else await bank.AddAsync(line.Id, new(null, "", [new((await db.Accounts.SingleAsync(a => a.Name == (line.Amount == -12m ? "Bank and Processing Fees" : "Meals"))).Id, "", -line.Amount)]), "t");
        }
        var reconcile = new ReconcileService(db, ledger);
        var work = await reconcile.StartAsync(new(checking, before.StatementDate, before.StatementBalance), "t");
        Assert.True(work.Items.All(i => i.Cleared));
        Assert.Equal(0m, work.Difference);
        await reconcile.FinishAsync(work.Id, new(before.StatementDate, before.StatementBalance, [.. work.Items.Select(i => i.TransactionId)]), "t");
        Assert.True((await PracticeCompany.InfoAsync(db)).IsReconciled);
        cash = await b.BalancesAsync("2027-04-10", cash: true);
        Assert.Equal((21690.10m, -24500m, 162.90m, 12m), (cash["Checking"], cash["Consulting Income"], cash["Meals"], cash["Bank and Processing Fees"]));
    }

    [Theory, InlineData("2026-01-01"), InlineData("2024-02-29"), InlineData("2024-05-31"), InlineData("2025-12-31")]
    public async Task Starting_over_works_on_any_day(string today)
    {
        await using var b = await BooksAsync(today);
        await using (var db = b.Open()) { db.Customers.Add(new Customer { Name = "Added by someone exploring" }); await db.SaveChangesAsync(); }
        await new PracticeCompany(b.Paths, b.Backups).StartOverAsync(DateOnly.Parse(today));
        await using var check = b.Open();
        Assert.Equal(4, await check.Customers.CountAsync());
        Assert.Equal(15725.50m, (await b.BalancesAsync(today))["Checking"]);
        Assert.Equal(3, (await PracticeCompany.InfoAsync(check)).LinesToSort);
        Assert.False(await check.Transactions.AnyAsync(t => t.Date > DateOnly.Parse(today)));
        Assert.True((await new ReportService(check).VerifyAsync()).Passed);
        Assert.Empty(Directory.GetDirectories(b.Paths.Root, "new-*"));
    }
}
