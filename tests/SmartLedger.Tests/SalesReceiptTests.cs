using System.Net;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;
using Shop = SmartLedger.Tests.PaymentTests.Shop;

namespace SmartLedger.Tests;

public class SalesReceiptTests
{
    private static async Task<T> DoAsync<T>(Shop s, Func<SalesReceiptService, Task<T>> work)
    {
        await using var db = s.Books.Open();
        var ledger = new LedgerService(db);
        return await work(new SalesReceiptService(db, ledger, new SalesService(db, ledger), new PaymentService(db, ledger)));
    }
    private static SalesReceiptInput Input(Shop s, decimal amount, string date = "2027-03-10", string into = "Checking", int version = 0, string number = "", int? customer = null, string? reason = null) =>
        new(new(customer ?? s.Acme, number, DateOnly.Parse(date), new(2030, 1, 1), "Net 30", "", "", 0, [new(null, "Workshop", 2, amount / 2, s.Books.Id("Consulting Income"), false)], version, reason), into == "Checking" ? PaymentMethod.Card : PaymentMethod.Check, " 88 ", s.Books.Id(into));
    private static Task<int> SellAsync(Shop s, SalesReceiptInput input) => DoAsync(s, x => x.CreateAsync(input, "t"));
    private static Task<LedgerException> RefusedAsync(Func<Task> work) => Assert.ThrowsAnyAsync<LedgerException>(work);
    private static async Task<SalesDocument> LoadAsync(Shop s, int id) { await using var db = s.Books.Open(); return await db.Sales.AsNoTracking().Include(x => x.Transaction).Include(x => x.ReceiptPayment!).ThenInclude(p => p.Transaction).SingleAsync(x => x.Id == id); }
    private static async Task<(decimal Income, decimal Bank, decimal Owed)> BooksAsync(Shop s, bool cash, string asOf = "2027-12-31", string bank = "Checking")
    {
        var b = await s.Books.BalancesAsync(asOf, cash);
        return (b.GetValueOrDefault("Consulting Income"), b.GetValueOrDefault(bank), b.GetValueOrDefault("Accounts Receivable"));
    }

    [Fact]
    public async Task A_receipt_is_income_and_money_on_the_same_day_on_both_bases()
    {
        await using var s = await Shop.OpenAsync();
        var effect = await DoAsync(s, x => x.PreviewAsync(Input(s, 250.50m)));
        Assert.Equal(["Checking", "Consulting Income"], effect.Select(e => e.AccountName));
        Assert.Empty(await s.Books.BalancesAsync("2027-12-31")); // a preview saves nothing
        await Assert.ThrowsAnyAsync<LedgerException>(() => DoAsync(s, x => x.PreviewAsync(Input(s, 250.50m) with { AccountId = s.Books.Id("Rent") }))); // money can't go into rent
        var id = await SellAsync(s, Input(s, 250.50m));
        foreach (var cash in new[] { true, false })
        {
            Assert.Equal((0, 0, 0), await BooksAsync(s, cash, "2027-03-09"));
            Assert.Equal((-250.50m, 250.50m, 0), await BooksAsync(s, cash, "2027-03-10"));
        }
        var r = await LoadAsync(s, id);
        Assert.Equal(("1001", new DateOnly(2027, 3, 10), "", "88"), (r.Transaction.Number, r.DueDate, r.TermName, r.ReceiptPayment!.Transaction.Number));
        await s.CheckAsync();
    }

    [Fact]
    public async Task Changing_a_receipt_changes_its_payment()
    {
        await using var s = await Shop.OpenAsync();
        var id = await SellAsync(s, Input(s, 250.50m));
        // Less, then more, on another day, for someone else, and into another account.
        await DoAsync(s, x => x.UpdateAsync(id, Input(s, 100, "2027-04-01", version: 1, number: "R-5", customer: s.Globex), "t"));
        Assert.Equal((-100, 100, 0), await BooksAsync(s, true));
        Assert.Equal((0, 0, 0), await BooksAsync(s, true, "2027-03-31"));
        await s.CheckAsync();
        await DoAsync(s, x => x.UpdateAsync(id, Input(s, 900, "2027-02-01", "Undeposited Funds", 2, "R-5"), "t"));
        Assert.Equal((-900, 900, 0), await BooksAsync(s, true, "2027-02-01", "Undeposited Funds"));
        Assert.Equal(0, (await BooksAsync(s, true)).Bank);
        await RefusedAsync(() => DoAsync(s, x => x.UpdateAsync(id, Input(s, 900, "2027-02-01", "Undeposited Funds", 2, "R-5"), "t"))); // an old copy
        await RefusedAsync(() => DoAsync(s, x => x.UpdateAsync(id, Input(s, 900, "2027-02-01", "Consulting Income", 3, "R-5"), "t")));
        Assert.Equal((-900, 900, 0), await BooksAsync(s, true, "2027-02-01", "Undeposited Funds"));
        await s.CheckAsync();
    }

    [Fact]
    public async Task Half_of_a_receipt_cannot_be_changed_alone()
    {
        await using var s = await Shop.OpenAsync();
        var id = await SellAsync(s, Input(s, 200));
        var r = await LoadAsync(s, id);
        var (payment, other) = (r.ReceiptPaymentId!.Value, await s.InvoiceAsync("2027-03-01", 50));
        int application;
        await using (var db = s.Books.Open()) application = await db.Applications.Where(a => a.InvoiceId == id).Select(a => a.Id).SingleAsync();
        foreach (var work in new Func<Task>[]
        {
            () => s.DoAsync(p => p.VoidAsync(payment, 1, "t", null)), () => s.DoAsync(p => p.UpdateAsync(payment, s.Money("2027-03-10", 200, "Checking", (other, 50)) with { Version = 1 }, "t")),
            () => s.SellAsync(x => x.VoidAsync(TransactionType.Invoice, id, 1, "t", null)), () => s.SellAsync(x => x.UpdateAsync(TransactionType.Invoice, id, Input(s, 200, version: 1, number: "1001").Sale, "t")),
            () => s.SellAsync(async x => { await x.RemoveCreditAsync(application, "t", null); return 0; }),
        }) Assert.Contains("receipt", (await RefusedAsync(work)).Message);
        // An ordinary invoice isn't a receipt.
        await RefusedAsync(() => DoAsync(s, x => x.UpdateAsync(other, Input(s, 50, version: 1, number: "1002"), "t")));
        await RefusedAsync(() => DoAsync(s, x => x.VoidAsync(other, 1, "t", null)));
        Assert.Equal((-250, 200, 50), await BooksAsync(s, false));
        await s.CheckAsync();
    }

    [Fact]
    public async Task A_check_in_a_receipt_goes_to_the_bank_in_a_deposit()
    {
        await using var s = await Shop.OpenAsync();
        var id = await SellAsync(s, Input(s, 200, into: "Undeposited Funds"));
        var payment = (await LoadAsync(s, id)).ReceiptPaymentId!.Value;
        var deposit = await s.DepositAsync(s.ToBank("2027-03-12", payment));
        Assert.Equal((-200, 200, 0), await BooksAsync(s, true));
        // The words can still change, but not what the bank saw.
        await RefusedAsync(() => DoAsync(s, x => x.UpdateAsync(id, Input(s, 201, into: "Undeposited Funds", version: 1, number: "1001"), "t")));
        await RefusedAsync(() => DoAsync(s, x => x.VoidAsync(id, 1, "t", null)));
        await DoAsync(s, x => x.UpdateAsync(id, Input(s, 200, into: "Undeposited Funds", version: 1, number: "R-1"), "t"));
        await s.CheckAsync();
        await s.DoAsync(p => p.VoidDepositAsync(deposit, 1, "t", null));
        await DoAsync(s, x => x.VoidAsync(id, 2, "t", null));
        Assert.DoesNotContain(await s.Books.BalancesAsync("2027-12-31"), b => b.Value != 0);
        Assert.True((await LoadAsync(s, id)) is { Transaction.IsVoid: true, ReceiptPayment.Transaction.IsVoid: true });
        await s.CheckAsync();
    }

    [Fact]
    public async Task A_receipt_that_fails_halfway_leaves_nothing_behind()
    {
        await using var s = await Shop.OpenAsync();
        await RefusedAsync(() => SellAsync(s, Input(s, 200, into: "Consulting Income")));
        await RefusedAsync(() => SellAsync(s, Input(s, 200) with { Reference = new('9', 41) }));
        await RefusedAsync(() => SellAsync(s, Input(s, 0)));
        await RefusedAsync(() => SellAsync(s, Input(s, 200, customer: 999)));
        await using (var db = s.Books.Open()) Assert.Equal((0, 0, 0), (await db.Transactions.CountAsync(), await db.Sales.CountAsync(), await db.Payments.CountAsync()));
        await SellAsync(s, Input(s, 200)); // the number wasn't used up
        await s.CheckAsync();
    }

    [Fact]
    public async Task A_receipt_in_a_closed_period_needs_a_reason()
    {
        await using var s = await Shop.OpenAsync();
        var id = await SellAsync(s, Input(s, 200));
        await using (var db = s.Books.Open()) { (await db.Company.SingleAsync()).ClosingDate = new(2027, 3, 31); await db.SaveChangesAsync(); }
        await Assert.ThrowsAsync<ClosedPeriodException>(() => SellAsync(s, Input(s, 200)));
        await Assert.ThrowsAsync<ClosedPeriodException>(() => DoAsync(s, x => x.UpdateAsync(id, Input(s, 300, "2027-04-02", version: 1, number: "1001"), "t")));
        await Assert.ThrowsAsync<ClosedPeriodException>(() => DoAsync(s, x => x.VoidAsync(id, 1, "t", null)));
        Assert.Equal((-200, 200, 0), await BooksAsync(s, true));
        await DoAsync(s, x => x.VoidAsync(id, 1, "t", "Entered twice"));
        Assert.Equal((0, 0, 0), await BooksAsync(s, true));
        await s.CheckAsync();
    }

    [Fact]
    public async Task A_receipt_can_bill_tracked_time_and_gives_it_back_when_void()
    {
        await using var s = await Shop.OpenAsync();
        var web = await ProjectTests.ProjectAsync(s, rate: 100);
        var time = await TimeTests.WorkAsync(s, web, "2027-03-01", 90);
        var sale = Input(s, 150);
        var id = await SellAsync(s, sale with { Sale = sale.Sale with { Lines = [new(null, "Web", 1.5m, 100, s.Books.Id("Consulting Income"), false, web, TimeIds: [time])] } });
        await using (var db = s.Books.Open()) Assert.Equal(id, (await db.Time.SingleAsync()).InvoiceId);
        await DoAsync(s, x => x.VoidAsync(id, 1, "t", null));
        await using (var db = s.Books.Open()) Assert.Null((await db.Time.SingleAsync()).InvoiceId);
        await s.CheckAsync();
    }

    [Fact]
    public async Task Statements_call_it_a_receipt_and_it_is_never_owed()
    {
        await using var s = await Shop.OpenAsync();
        await SellAsync(s, Input(s, 200));
        await using var db = s.Books.Open();
        var statements = new CustomerStatementService(db);
        var all = await statements.CreateAsync(s.Acme, StatementKind.Activity, new(2027, 3, 1), new(2027, 3, 31));
        Assert.Equal(["Sales receipt 1001", "Payment 88"], all.Lines.Select(l => l.Name));
        Assert.Equal((0, null), (all.Balance, all.Lines[0].DueDate));
        Assert.Empty((await statements.CreateAsync(s.Acme, StatementKind.Unpaid, null, new(2030, 1, 1))).Lines);
    }

    [Theory]
    [InlineData("UPDATE Payments SET CustomerId = 2")]
    [InlineData("UPDATE Transactions SET Date = '2027-03-11' WHERE Type = 'Payment'")]
    [InlineData("DELETE FROM Applications")]
    [InlineData("UPDATE Applications SET Cents = Cents - 1")]
    public async Task Verify_notices_a_receipt_that_does_not_agree(string damage)
    {
        await using var s = await Shop.OpenAsync();
        await SellAsync(s, Input(s, 200));
        await s.CheckAsync();
        await using var db = s.Books.Open();
        await db.Database.ExecuteSqlRawAsync(damage);
        Assert.Contains((await new ReportService(db).VerifyAsync()).Checks, c => !c.Passed && c.Name.StartsWith("Sales receipts"));
    }
}
