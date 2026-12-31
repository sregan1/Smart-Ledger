using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Tests;

public class StartingTests
{
    private static async Task<T> DoAsync<T>(TestBooks b, Func<StartingService, LedgerDb, LedgerService, Task<T>> work)
    {
        await using var db = b.Open();
        var ledger = new LedgerService(db);
        return await work(new(db, ledger, new SalesService(db, ledger)), db, ledger);
    }
    private static Task SaveAsync(TestBooks b, StartingInput input) => DoAsync(b, async (s, _, _) => { await s.SaveAsync(input, "t"); return 0; });
    private static Task<StartingInfo> GetAsync(TestBooks b) => DoAsync(b, (s, _, _) => s.GetAsync());

    private static async Task<TestBooks> BooksAsync(string begin = "2027-01-01")
    {
        var b = await TestBooks.CreateAsync();
        await DoAsync(b, async (s, db, _) => { await s.ChangeDateAsync(DateOnly.Parse(begin), "t"); db.Customers.Add(new Customer { Name = "Acme" }); return await db.SaveChangesAsync(); });
        return b;
    }

    /// <summary>What the page says about signs has to agree with how the amounts are recorded.</summary>
    [Fact]
    public async Task Each_account_says_which_sign_to_expect()
    {
        await using var b = await BooksAsync();
        var accounts = (await GetAsync(b)).Accounts;
        StartingKind Kind(string name) => accounts.Single(a => a.Name == name).Kind;
        Assert.Equal((StartingKind.Bank, StartingKind.Card, StartingKind.Owned, StartingKind.WrittenOff, StartingKind.Owed), (Kind("Checking"), Kind("Credit Card"), Kind("Furniture and Equipment"), Kind("Accumulated Depreciation"), Kind("Loan from Shareholder")));
        Assert.Equal((StartingKind.PaidIn, StartingKind.TakenOut, StartingKind.Kept), (Kind("Common Stock"), Kind("Shareholder Distributions"), Kind("Retained Earnings")));
        Assert.Equal(["Accumulated Depreciation", "Shareholder Distributions"], accounts.Where(a => a.UsuallyNegative).Select(a => a.Name).Order());
        Assert.Equal(StartingKind.TakenOut, StartingService.KindOf(new() { Name = "Owner Draws", Type = AccountType.Equity }));
        Assert.Equal(StartingKind.PaidIn, StartingService.KindOf(new() { Name = "Drawbridge Capital", Type = AccountType.Equity }));

        // Typed as described, owing on a card lowers what you're worth, and money in the bank raises it.
        await SaveAsync(b, Sheet(b));
        var saved = await b.BalancesAsync("2026-12-31", true);
        foreach (var a in accounts.Where(a => saved.ContainsKey(a.Name) && a.Kind != StartingKind.Kept)) Assert.Equal((a.Kind is StartingKind.Bank or StartingKind.Owned or StartingKind.TakenOut), saved[a.Name] > 0);
    }

    /// <summary>A QuickBooks cash-basis balance sheet: assets of 12,000 against 800 owed and 11,200 of equity.</summary>
    private static StartingInput Sheet(TestBooks b, int version = 0, params StartingItemInfo[] items) => new([new(b.Id("Checking"), 10000m), new(b.Id("Furniture and Equipment"), 3000m), new(b.Id("Accumulated Depreciation"), -1000m),
        new(b.Id("Credit Card"), 800m), new(b.Id("Common Stock"), 100m), new(b.Id("Retained Earnings"), 8000m), new(b.Id("Shareholder Distributions"), -2000m)], 5100m, items, version);
    private static StartingItemInfo Check(TestBooks b, int? id = null, decimal amount = -500m) => new(id, b.Id("Checking"), new(2026, 12, 20), "88", "Landlord", amount);

    [Fact]
    public async Task Balances_unpaid_invoices_and_uncashed_checks_carry_over()
    {
        await using var b = await BooksAsync();
        await SaveAsync(b, Sheet(b, 0, Check(b)));
        await DoAsync(b, (s, _, _) => s.AddInvoiceAsync(new(1, "Q-77", new(2026, 11, 15), new(2026, 12, 15), 2000m, b.Id("Consulting Income")), "t"));
        var info = await GetAsync(b);
        Assert.Equal((0m, 5100m, 10000m, false), (info.Difference, info.Profit, info.Accounts.Single(a => a.Name == "Checking").Amount, info.MidYear));
        Assert.Equal((8000m, -1000m, "Q-77"), (info.Accounts.Single(a => a.Name == "Retained Earnings").Amount, info.Accounts.Single(a => a.Name == "Accumulated Depreciation").Amount, info.Invoices.Single().Number));

        // Cash basis matches QuickBooks exactly.  Accrual also shows the invoice, as profit already earned.
        var cash = await b.BalancesAsync("2027-01-01", cash: true);
        Assert.Equal((10000m, -800m, -13100m, 2000m, false), (cash["Checking"], cash["Credit Card"], cash["Retained Earnings"], cash["Shareholder Distributions"], cash.ContainsKey("Accounts Receivable")));
        var accrual = await b.BalancesAsync("2027-01-01", cash: false);
        Assert.Equal((2000m, -15100m), (accrual["Accounts Receivable"], accrual["Retained Earnings"]));

        // Paid in January: new income on the cash basis, but not on accrual.
        await DoAsync(b, (_, db, l) => new PaymentService(db, l).CreateAsync(new(1, new(2027, 1, 12), 2000m, PaymentMethod.Ach, "", b.Id("Checking"), "", [new(info.Invoices[0].Id, 2000m)]), "t"));
        Assert.Equal(-2000m, (await b.BalancesAsync("2027-01-31", cash: true))["Consulting Income"]);
        Assert.False((await b.BalancesAsync("2027-01-31", cash: false)).ContainsKey("Consulting Income"));

        // January's statement begins with what the bank had, and the check clears by matching its bank line.
        await DoAsync(b, async (_, db, l) =>
        {
            var bank = new BankService(db, l, new SpendingService(db, l), new PaymentService(db, l));
            await bank.ImportAsync(b.Id("Checking"), new("f.csv", "Date,Description,Amount,Check Number\n01/25/2027,CHECK,-500.00,88\n", null, true), "t");
            Assert.Equal(1, (await bank.AcceptAsync(b.Id("Checking"), [1], "t")).Done);
            return 0;
        });
        var rec = await DoAsync(b, (_, db, l) => new ReconcileService(db, l).StartAsync(new(b.Id("Checking"), new(2027, 1, 31), 12000m), "t"));
        Assert.Equal([10500m, -500m], rec.Items.Where(i => i.Cleared).Select(i => i.Amount).OrderDescending());
        await DoAsync(b, (_, db, l) => new ReconcileService(db, l).FinishAsync(rec.Id, new(rec.StatementDate, 12000m, [.. rec.Items.Select(i => i.TransactionId)]), "t"));
        await Assert.ThrowsAnyAsync<LedgerException>(() => SaveAsync(b, Sheet(b, 1, Check(b, info.Items[0].Id, -400m))));
        Assert.True((await DoAsync(b, (_, db, _) => new ReportService(db).VerifyAsync())).Passed);
    }

    [Fact]
    public async Task Saving_again_changes_only_what_changed()
    {
        await using var b = await BooksAsync();
        await SaveAsync(b, Sheet(b, 0, Check(b)));
        var first = await GetAsync(b);
        await SaveAsync(b, Sheet(b, 1, Check(b, first.Items[0].Id)));
        Assert.Equal(1, (await GetAsync(b)).Version); // nothing to do
        await Assert.ThrowsAsync<StaleRecordException>(() => SaveAsync(b, Sheet(b, 0, Check(b, first.Items[0].Id))));

        await SaveAsync(b, Sheet(b, 1, Check(b, first.Items[0].Id, -450m), new StartingItemInfo(null, b.Id("Checking"), new(2026, 12, 31), "", "Deposit on its way", 300m)));
        var second = await GetAsync(b);
        Assert.Equal((2, 10000m, 0m), (second.Items.Count, second.Accounts.Single(a => a.Name == "Checking").Amount, second.Difference));
        await SaveAsync(b, Sheet(b, second.Version) with { Profit = 5000m }); // removes both, and leaves something out
        Assert.Equal((0, 100m), ((await GetAsync(b)).Items.Count, Math.Abs((await GetAsync(b)).Difference)));
        Assert.Equal(10000m, (await b.BalancesAsync("2027-01-01"))["Checking"]);
        await SaveAsync(b, new([], 0m, [], (await GetAsync(b)).Version));
        Assert.Empty(await b.BalancesAsync("2027-12-31"));
        Assert.False((await GetAsync(b)).IsStarted);
        await SaveAsync(b, Sheet(b)); // and starting over works
        Assert.True((await DoAsync(b, (_, db, _) => new ReportService(db).VerifyAsync())).Passed);
    }

    [Fact]
    public async Task First_reconciliation_ticks_the_balance_but_not_what_is_still_outstanding()
    {
        await using var b = await BooksAsync();
        await SaveAsync(b, new([new(b.Id("Checking"), 900m)], 900m, [Check(b, null, -100m)])); // only one account, so the smallest possible entry
        var rec = await DoAsync(b, (_, db, l) => new ReconcileService(db, l).StartAsync(new(b.Id("Checking"), new(2027, 1, 31), 1000m), "t"));
        Assert.Equal([(1000m, true), (-100m, false)], rec.Items.Select(i => (i.Amount, i.Cleared)).OrderByDescending(i => i.Amount));
    }

    [Fact]
    public async Task Starting_partway_through_a_year_includes_income_so_far()
    {
        await using var b = await BooksAsync("2027-07-01");
        Assert.True((await GetAsync(b)).MidYear);
        await SaveAsync(b, new([new(b.Id("Checking"), 700m), new(b.Id("Consulting Income"), 1000m), new(b.Id("Rent"), 300m)], 0m, []));
        Assert.Equal((-1000m, 300m), ((await b.BalancesAsync("2027-07-31"))["Consulting Income"], (await b.BalancesAsync("2027-07-31"))["Rent"]));
        Assert.Equal(0m, (await GetAsync(b)).Difference);
    }

    [Fact]
    public async Task Refuses_what_would_not_make_sense()
    {
        await using var b = await BooksAsync();
        Task Refused(StartingInput input) => Assert.ThrowsAnyAsync<LedgerException>(() => SaveAsync(b, input));
        foreach (var name in new[] { "Accounts Receivable", "Undeposited Funds", "Opening Balance Equity", "Consulting Income" }) await Refused(new([new(b.Id(name), 5m)], 0m, []));
        await Refused(Sheet(b, 0, Check(b) with { Date = new(2027, 1, 1) }));
        await Refused(Sheet(b, 0, Check(b) with { AccountId = b.Id("Rent") }));
        await Refused(Sheet(b, 0, Check(b) with { Id = 99 }));
        await Assert.ThrowsAnyAsync<LedgerException>(() => DoAsync(b, (s, _, _) => s.AddInvoiceAsync(new(1, "", new(2027, 1, 1), new(2027, 1, 1), 5m, b.Id("Consulting Income")), "t")));
        await SaveAsync(b, Sheet(b));
        await Assert.ThrowsAnyAsync<LedgerException>(() => DoAsync(b, async (s, _, _) => { await s.ChangeDateAsync(new(2026, 1, 1), "t"); return 0; }));
    }
}
