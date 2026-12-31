using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;
using Shop = SmartLedger.Tests.PaymentTests.Shop;

namespace SmartLedger.Tests;

public class RefundTests
{
    private static async Task<T> DoAsync<T>(Shop s, Func<RefundService, Task<T>> work)
    {
        await using var db = s.Books.Open();
        return await work(new RefundService(db, new LedgerService(db)));
    }
    private static RefundInput Refund(Shop s, int credit, string date, decimal amount, string account = "Checking", string? reason = null) => new(credit, DateOnly.Parse(date), amount, PaymentMethod.Check, "501", s.Books.Id(account), "", reason);
    private static Task<int> RefundAsync(Shop s, int credit, string date, decimal amount, string? reason = null) => DoAsync(s, r => r.CreateAsync(Refund(s, credit, date, amount, reason: reason), "tester"));
    private static Task<LedgerException> RefusedAsync(Func<Task> work) => Assert.ThrowsAnyAsync<LedgerException>(work);
    private static decimal At(Dictionary<string, decimal> balances, string account) => balances.GetValueOrDefault(account);

    private static async Task<decimal> OwedAsync(Shop s, string asOf)
    {
        await using var db = s.Books.Open();
        var rows = (await new ReportService(db).CreateAsync(ReportKind.Aging, new(DateOnly.Parse(asOf)))).Rows;
        return rows.Count == 0 ? 0 : rows[^1].Values[^1] ?? 0;
    }

    [Fact]
    public async Task Returning_an_overpayment_never_touches_profit()
    {
        await using var s = await Shop.OpenAsync();
        var invoice = await s.InvoiceAsync("2027-01-05", 100);
        var payment = await s.PayAsync(s.Money("2027-01-10", 150, "Checking", (invoice, 100)));
        await RefundAsync(s, payment, "2027-02-01", 50);
        foreach (var cash in new[] { true, false })
        {
            var before = await s.Books.BalancesAsync("2027-01-31", cash);
            Assert.Equal((150m, -50m, -100m), (At(before, "Checking"), At(before, "Accounts Receivable"), At(before, "Consulting Income")));
            var after = await s.Books.BalancesAsync("2027-02-01", cash);
            Assert.Equal((100m, 0m, -100m), (At(after, "Checking"), At(after, "Accounts Receivable"), At(after, "Consulting Income")));
        }
        Assert.Equal(-50, await OwedAsync(s, "2027-01-31"));
        Assert.Equal(0, await OwedAsync(s, "2027-02-01"));
        await s.CheckAsync();
    }

    [Fact]
    public async Task Refunding_a_credit_memo_lowers_cash_income_on_the_refund_date()
    {
        await using var s = await Shop.OpenAsync();
        var invoice = await s.InvoiceAsync("2027-01-05", 100);
        await s.PayAsync(s.Money("2027-01-10", 100, "Checking", (invoice, 100)));
        var memo = await s.InvoiceAsync("2027-01-20", 30, type: TransactionType.CreditMemo);
        Assert.Equal((-100m, 0m), (At(await s.Books.BalancesAsync("2027-01-31", true), "Consulting Income"), At(await s.Books.BalancesAsync("2027-01-31", true), "Accounts Receivable")));
        Assert.Equal(-70, At(await s.Books.BalancesAsync("2027-01-31", false), "Consulting Income"));

        await RefundAsync(s, memo, "2027-02-03", 12.34m);
        var cash = await s.Books.BalancesAsync("2027-02-28", true);
        Assert.Equal((87.66m, 0m, -87.66m), (At(cash, "Checking"), At(cash, "Accounts Receivable"), At(cash, "Consulting Income")));
        var accrual = await s.Books.BalancesAsync("2027-02-28", false);
        Assert.Equal((87.66m, -17.66m, -70m), (At(accrual, "Checking"), At(accrual, "Accounts Receivable"), At(accrual, "Consulting Income")));

        await RefundAsync(s, memo, "2027-03-01", 17.66m);
        cash = await s.Books.BalancesAsync("2027-03-31", true);
        Assert.Equal((await s.Books.BalancesAsync("2027-03-31", false)).OrderBy(x => x.Key), cash.OrderBy(x => x.Key));
        await using var db = s.Books.Open();
        var ledger = await new ReportService(db).CreateAsync(ReportKind.IncomeByCustomer, new(new(2027, 3, 31), new(2027, 1, 1), true, Detail: true));
        Assert.Equal(["Acme", "Total income"], ledger.Rows.Where(r => r.Level == 0).Select(r => r.Texts[0]));
        Assert.Contains(ledger.Rows, r => r.TransactionType == TransactionType.Refund && r.Values[0] == -17.66m);
        await s.CheckAsync();
    }

    [Fact]
    public async Task A_credit_split_between_an_invoice_and_a_refund_counts_every_cent_once()
    {
        await using var s = await Shop.OpenAsync();
        var memo = await s.SellAsync(x => x.CreateAsync(TransactionType.CreditMemo, new(s.Acme, "", new(2027, 1, 2), new(2027, 1, 2), "", "", "", 0,
            [new(null, "A", 1, 33.33m, s.Books.Id("Consulting Income"), false), new(null, "B", 1, 66.68m, s.Books.Id("Reimbursed Expense Income"), false)]), "tester"));
        var invoice = await s.InvoiceAsync("2027-01-03", 40.01m, account: "Reimbursed Expense Income");
        await RefundAsync(s, memo, "2027-01-20", 20.02m);
        await s.SellAsync(async x => { await x.ApplyCreditAsync(memo, invoice, 40.01m, new(2027, 1, 10), "tester", null); return 0; });
        await RefundAsync(s, memo, "2027-01-25", 39.98m);
        await s.CheckAsync();
        var cash = await s.Books.BalancesAsync("2027-01-31", true);
        Assert.Equal((-60m, 33.33m, 26.67m), (At(cash, "Checking"), At(cash, "Consulting Income"), At(cash, "Reimbursed Expense Income")));
        Assert.Equal((await s.Books.BalancesAsync("2027-01-31", false)).OrderBy(x => x.Key), cash.OrderBy(x => x.Key));
    }

    [Fact]
    public async Task Voiding_a_refund_gives_the_credit_back()
    {
        await using var s = await Shop.OpenAsync();
        var payment = await s.PayAsync(s.Money("2027-01-10", 80, "Checking"));
        var refund = await RefundAsync(s, payment, "2027-01-15", 80);
        await RefusedAsync(() => s.DoAsync(p => p.VoidAsync(payment, 1, "tester", null)));
        await DoAsync(s, r => r.VoidAsync(refund, 1, "tester", null));
        var after = await s.Books.BalancesAsync("2027-01-31");
        Assert.Equal((80m, -80m), (At(after, "Checking"), At(after, "Accounts Receivable")));
        await RefundAsync(s, payment, "2027-01-16", 80);
        await s.CheckAsync();
    }

    [Fact]
    public async Task Mistakes_are_refused_and_change_nothing()
    {
        await using var s = await Shop.OpenAsync();
        var invoice = await s.InvoiceAsync("2027-01-05", 100);
        var payment = await s.PayAsync(s.Money("2027-01-10", 150, "Checking", (invoice, 100)));
        var memo = await s.InvoiceAsync("2027-01-20", 30, type: TransactionType.CreditMemo);
        var before = await s.Books.BalancesAsync("2027-12-31");
        await RefusedAsync(() => RefundAsync(s, payment, "2027-02-01", 50.01m));
        await RefusedAsync(() => RefundAsync(s, payment, "2027-02-01", 0));
        await RefusedAsync(() => RefundAsync(s, payment, "2027-02-01", -5));
        await RefusedAsync(() => RefundAsync(s, payment, "2027-01-09", 10));
        await RefusedAsync(() => RefundAsync(s, memo, "2027-01-19", 10));
        await RefusedAsync(() => RefundAsync(s, invoice, "2027-02-01", 10));
        foreach (var account in new[] { "Undeposited Funds", "Consulting Income", "Accounts Receivable" }) await RefusedAsync(() => DoAsync(s, r => r.CreateAsync(Refund(s, payment, "2027-02-01", 10, account), "tester")));
        Assert.Equal(before, await s.Books.BalancesAsync("2027-12-31"));

        await RefundAsync(s, payment, "2027-02-01", 20);
        await RefundAsync(s, memo, "2027-02-01", 30);
        // What was paid back can't be spent again or edited away.
        await RefusedAsync(() => RefundAsync(s, payment, "2027-02-02", 30.01m));
        await RefusedAsync(() => RefundAsync(s, memo, "2027-02-02", 0.01m));
        var other = await s.InvoiceAsync("2027-01-06", 500);
        await RefusedAsync(() => s.SellAsync(async x => { await x.ApplyCreditAsync(payment, other, 30.01m, new(2027, 2, 2), "tester", null); return 0; }));
        async Task<int> Edit(PaymentInput input) => await s.DoAsync(p => p.UpdateAsync(payment, input with { Version = 1 }, "tester"));
        await RefusedAsync(() => Edit(s.Money("2027-01-10", 119.99m, "Checking", (invoice, 100))));
        await RefusedAsync(() => Edit(s.Money("2027-01-10", 150, "Checking", (invoice, 100), (other, 30.01m))));
        await RefusedAsync(() => Edit(s.Money("2027-02-02", 150, "Checking", (invoice, 100))));
        await RefusedAsync(() => Edit(s.Money("2027-01-10", 150, "Checking") with { CustomerId = s.Globex }));
        await RefusedAsync(() => s.SellAsync(x => x.VoidAsync(TransactionType.CreditMemo, memo, 1, "tester", null)));
        await RefusedAsync(() => s.SellAsync(x => x.UpdateAsync(TransactionType.CreditMemo, memo, new(s.Acme, "CM-1001", new(2027, 1, 20), new(2027, 1, 20), "", "", "", 0, [new(null, "W", 1, 29.99m, s.Books.Id("Consulting Income"), false)], 1), "tester")));
        await Edit(s.Money("2027-01-10", 150, "Checking", (invoice, 100), (other, 30)));
        await s.CheckAsync();
    }

    [Fact]
    public async Task Closed_periods_protect_refunds()
    {
        await using var s = await Shop.OpenAsync();
        var payment = await s.PayAsync(s.Money("2027-01-10", 80, "Checking"));
        await s.Books.CloseThroughAsync("2027-01-31");
        await Assert.ThrowsAsync<ClosedPeriodException>(() => RefundAsync(s, payment, "2027-01-15", 10));
        var refund = await RefundAsync(s, payment, "2027-01-15", 10, "Forgot it");
        await Assert.ThrowsAsync<ClosedPeriodException>(() => DoAsync(s, r => r.VoidAsync(refund, 1, "tester", null)));
        await RefundAsync(s, payment, "2027-02-01", 10);
        await s.CheckAsync();
    }

    [Fact]
    public async Task Verify_notices_a_refund_that_lost_its_credit()
    {
        await using var s = await Shop.OpenAsync();
        await RefundAsync(s, await s.PayAsync(s.Money("2027-01-10", 80, "Checking")), "2027-01-15", 80);
        await using var db = s.Books.Open();
        await db.Database.ExecuteSqlRawAsync("DELETE FROM Applications");
        Assert.Contains((await new ReportService(db).VerifyAsync()).Checks, c => !c.Passed && c.Name.StartsWith("Refunds"));
    }
}
