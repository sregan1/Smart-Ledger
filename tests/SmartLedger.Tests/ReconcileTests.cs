using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Tests;

public class ReconcileTests
{
    private static async Task<T> DoAsync<T>(TestBooks b, Func<ReconcileService, SpendingService, LedgerDb, Task<T>> work)
    {
        await using var db = b.Open();
        var ledger = new LedgerService(db);
        return await work(new(db, ledger), new(db, ledger), db);
    }
    private static Task<int> SpendAsync(TestBooks b, string date, decimal amount, string from = "Checking", bool refund = false) => DoAsync(b, (_, s, _) => s.CreateAsync(new ExpenseInput(DateOnly.Parse(date), null, b.Id(from), refund, "", "", [new(b.Id("Rent"), "", amount)]), "t"));
    private static Task ChangeAsync(TestBooks b, int id, int version, string date, decimal amount, string from = "Checking", string to = "Rent") => DoAsync(b, async (_, s, _) => { await s.UpdateAsync(id, new ExpenseInput(DateOnly.Parse(date), null, b.Id(from), false, "", "", [new(b.Id(to), "", amount)], version), "t"); return 0; });
    private static Task<ReconciliationInfo> StartAsync(TestBooks b, string date, decimal ending, string account = "Checking") => DoAsync(b, (r, _, _) => r.StartAsync(new(b.Id(account), DateOnly.Parse(date), ending), "t"));
    private static Task<ReconciliationInfo> FinishAsync(TestBooks b, ReconciliationInfo r, params int[] ids) => DoAsync(b, (s, _, _) => s.FinishAsync(r.Id, new(r.StatementDate, r.Ending, ids), "t"));
    private static Task<LedgerException> RefusedAsync(Func<Task> work) => Assert.ThrowsAnyAsync<LedgerException>(work);
    private static Task<BooksReport> VerifyAsync(TestBooks b) => DoAsync(b, (_, _, db) => new ReportService(db).VerifyAsync());

    [Fact]
    public async Task Two_statements_in_a_row()
    {
        await using var b = await TestBooks.CreateAsync();
        var income = (await b.PostAsync(b.Entry("2027-01-02", ("Checking", 1000m), ("Consulting Income", -1000m)))).Id;
        var (cleared, late, after) = (await SpendAsync(b, "2027-01-10", 100m), await SpendAsync(b, "2027-01-30", 40m), await SpendAsync(b, "2027-02-02", 7m));
        var jan = await StartAsync(b, "2027-01-31", 900m);
        Assert.Equal((0m, 900m, 860m), (jan.Beginning, jan.Difference, jan.BookBalance));
        Assert.Equal([income, cleared, late], jan.Items.Select(i => i.TransactionId)); // nothing after the statement date
        Assert.Contains("$40.00", (await RefusedAsync(() => FinishAsync(b, jan, income, cleared, late))).Message);
        await RefusedAsync(() => FinishAsync(b, jan, income, cleared, after));
        await RefusedAsync(() => StartAsync(b, "2027-02-28", 1m)); // one at a time

        var saved = await DoAsync(b, (s, _, _) => s.SaveAsync(jan.Id, new(jan.StatementDate, 900m, [income])));
        Assert.Equal((1000m, -100m), (saved.Cleared, saved.Difference));
        var done = await FinishAsync(b, jan, income, cleared);
        Assert.True(done is { Difference: 0m, CompletedAt: not null, CanReopen: true });

        var feb = await StartAsync(b, "2027-02-28", 853m);
        Assert.Equal(900m, feb.Beginning);
        Assert.Equal([late, after], feb.Items.Select(i => i.TransactionId));
        await FinishAsync(b, feb, late, after);
        Assert.True((await VerifyAsync(b)).Passed);
        // January's report still shows what was outstanding then.
        Assert.False((await DoAsync(b, (s, _, _) => s.GetAsync(jan.Id))).Items.Single(i => i.TransactionId == late).Cleared);
        await RefusedAsync(() => StartAsync(b, "2027-02-15", 1m));
        await RefusedAsync(() => DoAsync(b, (s, _, _) => s.ReopenAsync(jan.Id, "t")));
    }

    [Fact]
    public async Task A_finished_reconciliation_protects_its_entries_until_reopened()
    {
        await using var b = await TestBooks.CreateAsync();
        var spent = await SpendAsync(b, "2027-01-10", 100m);
        var jan = await StartAsync(b, "2027-01-31", -100m);
        await ChangeAsync(b, spent, 1, "2027-01-10", 60m); // nothing is locked while it's in progress
        await ChangeAsync(b, spent, 2, "2027-01-10", 100m);
        await FinishAsync(b, jan, spent);
        await RefusedAsync(() => ChangeAsync(b, spent, 3, "2027-01-10", 99m));
        await RefusedAsync(() => ChangeAsync(b, spent, 3, "2027-01-10", 100m, "Savings"));
        await RefusedAsync(() => ChangeAsync(b, spent, 3, "2027-02-01", 100m));
        await RefusedAsync(() => DoAsync(b, async (_, s, _) => { await s.VoidAsync(spent, 3, "t", null); return 0; }));
        await ChangeAsync(b, spent, 3, "2027-01-11", 100m, to: "Insurance");
        Assert.True((await VerifyAsync(b)).Passed);

        await DoAsync(b, (s, _, _) => s.ReopenAsync(jan.Id, "t"));
        await DoAsync(b, async (_, s, _) => { await s.VoidAsync(spent, 4, "t", null); return 0; });
        var open = await DoAsync(b, (s, _, _) => s.GetAsync(jan.Id));
        Assert.Equal((0, -100m), (open.Items.Count, open.Difference));
        await DoAsync(b, async (s, _, _) => { await s.CancelAsync(jan.Id, "t"); return 0; });
        Assert.Empty(await DoAsync(b, (s, _, _) => s.ListAsync()));
    }

    [Fact]
    public async Task A_card_statement_shows_what_you_owe_as_positive()
    {
        await using var b = await TestBooks.CreateAsync();
        var bought = await SpendAsync(b, "2027-01-10", 100m, "Credit Card");
        var returned = await SpendAsync(b, "2027-01-12", 30m, "Credit Card", refund: true);
        var r = await StartAsync(b, "2027-01-31", 70m, "Credit Card");
        Assert.Equal((true, 70m, 70m), (r.IsCard, r.Difference, r.BookBalance));
        r = await FinishAsync(b, r, bought, returned);
        Assert.Equal((70m, 70m), (r.Cleared, r.Ending));
        Assert.Equal(70m, (await StartAsync(b, "2027-02-28", 0m, "Credit Card")).Beginning);
    }

    [Fact]
    public async Task Entries_matched_to_the_bank_are_ticked_already()
    {
        await using var b = await TestBooks.CreateAsync();
        var (inTime, late, early) = (await SpendAsync(b, "2027-01-10", 10m), await SpendAsync(b, "2027-01-30", 20m), await SpendAsync(b, "2027-02-01", 30m));
        async Task<T> Bank<T>(Func<BankService, Task<T>> work) { await using var db = b.Open(); var l = new LedgerService(db); return await work(new BankService(db, l, new SpendingService(db, l), new PaymentService(db, l))); }
        // The last one reached the bank a day before the date it was entered under.
        await Bank(s => s.ImportAsync(b.Id("Checking"), new("f.csv", "Date,Description,Amount\n01/11/2027,A,-10.00\n02/02/2027,B,-20.00\n01/31/2027,C,-30.00\n", null, true), "t"));
        await Bank(s => s.AcceptAsync(b.Id("Checking"), [1, 2, 3], "t"));
        var r = await StartAsync(b, "2027-01-31", -40m);
        Assert.Equal([inTime, early], r.Items.Where(i => i.Cleared).Select(i => i.TransactionId));
        Assert.Contains(r.Items, i => i.TransactionId == late && !i.Cleared);
        await FinishAsync(b, r, inTime, early);
        await ChangeAsync(b, early, 1, "2027-02-01", 30m, to: "Insurance"); // keeping its date is fine
        await RefusedAsync(() => Bank(async s => { await s.UndoAsync(1, "t", null); return 0; }));
    }

    [Fact]
    public async Task Lists_say_who_each_entry_was_with()
    {
        await using var s = await PaymentTests.Shop.OpenAsync();
        await s.PayAsync(s.Money("2027-01-05", 50m, "Checking"));
        await using var db = s.Books.Open();
        var ledger = new LedgerService(db);
        db.Vendors.Add(new Vendor { Name = "Landlord" });
        await db.SaveChangesAsync();
        await new SpendingService(db, ledger).CreateAsync(new ExpenseInput(new(2027, 1, 6), db.Vendors.Single().Id, s.Books.Id("Checking"), false, "", "January", [new(s.Books.Id("Rent"), "", 20m)]), "t");
        Assert.Equal(["Acme", "Landlord, January"], (await new ReconcileService(db, ledger).StartAsync(new(s.Books.Id("Checking"), new(2027, 1, 31), 30m), "t")).Items.Select(i => i.Description));
        var bank = new BankService(db, ledger, new SpendingService(db, ledger), new PaymentService(db, ledger));
        await bank.ImportAsync(s.Books.Id("Checking"), new("f.csv", "Date,Description,Amount\n01/06/2027,A,50.00\n01/06/2027,B,-20.00\n", null, true), "t");
        Assert.Equal(["Landlord, January", "Acme"], (await bank.LinesAsync(s.Books.Id("Checking"), BankLineStatus.ToReview)).Select(l => l.Matches.Single().Description));
    }

    [Theory]
    [InlineData("UPDATE Lines SET Cents = Cents * 2")]
    [InlineData("UPDATE Reconciliations SET BeginningCents = 5")]
    [InlineData("DELETE FROM ReconciledItems")]
    [InlineData("UPDATE Transactions SET IsVoid = 1")]
    public async Task Verify_books_notices_damage(string sql)
    {
        await using var b = await TestBooks.CreateAsync();
        var spent = await SpendAsync(b, "2027-01-10", 100m);
        await FinishAsync(b, await StartAsync(b, "2027-01-31", -100m), spent);
        await using (var db = b.Open()) await db.Database.ExecuteSqlRawAsync(sql);
        Assert.Contains((await VerifyAsync(b)).Checks, c => c.Name == "Finished reconciliations still hold" && !c.Passed);
    }
}
