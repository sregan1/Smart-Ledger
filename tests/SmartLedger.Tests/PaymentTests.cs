using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Tests;

public class PaymentTests
{
    /// <summary>Books with two customers and shortcuts for everyday work.</summary>
    internal sealed class Shop : IAsyncDisposable
    {
        public required TestBooks Books { get; init; }
        public int Acme { get; private set; }
        public int Globex { get; private set; }

        public static async Task<Shop> OpenAsync()
        {
            var shop = new Shop { Books = await TestBooks.CreateAsync() };
            await using var db = shop.Books.Open();
            var (a, g) = (new Customer { Name = "Acme" }, new Customer { Name = "Globex" });
            db.Customers.AddRange(a, g);
            await db.SaveChangesAsync();
            (shop.Acme, shop.Globex) = (a.Id, g.Id);
            return shop;
        }

        public async Task<T> DoAsync<T>(Func<PaymentService, Task<T>> work)
        {
            await using var db = Books.Open();
            return await work(new PaymentService(db, new LedgerService(db)));
        }
        public async Task<T> SellAsync<T>(Func<SalesService, Task<T>> work)
        {
            await using var db = Books.Open();
            return await work(new SalesService(db, new LedgerService(db)));
        }

        public Task<int> InvoiceAsync(string date, decimal amount, int? customer = null, TransactionType type = TransactionType.Invoice, string account = "Consulting Income") => SellAsync(s => s.CreateAsync(type,
            new(customer ?? Acme, "", DateOnly.Parse(date), DateOnly.Parse(date), "", "", "", 0, [new(null, "Work", 1, amount, Books.Id(account), false)]), "tester"));

        public PaymentInput Money(string date, decimal amount, string account, params (int Invoice, decimal Amount)[] applied) =>
            new(Acme, DateOnly.Parse(date), amount, account == "Checking" ? PaymentMethod.Ach : PaymentMethod.Check, "77", Books.Id(account), "", [.. applied.Select(a => new PaymentShare(a.Invoice, a.Amount))]);
        public Task<int> PayAsync(PaymentInput input) => DoAsync(s => s.CreateAsync(input, "tester"));
        public DepositInput ToBank(string date, params int[] payments) => new(DateOnly.Parse(date), Books.Id("Checking"), "", payments, []);
        public Task<int> DepositAsync(DepositInput input) => DoAsync(s => s.CreateDepositAsync(input, "tester"));

        public async Task CheckAsync()
        {
            await using var db = Books.Open();
            var report = await new ReportService(db).VerifyAsync();
            Assert.True(report.Passed, string.Join("; ", report.Checks.Where(c => !c.Passed).Select(c => $"{c.Name}: {c.Detail}")));
        }

        public ValueTask DisposeAsync() => Books.DisposeAsync();
    }

    private static Task<LedgerException> RefusedAsync(Func<Task> work) => Assert.ThrowsAnyAsync<LedgerException>(work);

    [Fact]
    public async Task One_payment_can_cover_several_invoices()
    {
        await using var s = await Shop.OpenAsync();
        var (a, b) = (await s.InvoiceAsync("2027-01-05", 1000m), await s.InvoiceAsync("2027-01-10", 500m));
        await s.PayAsync(s.Money("2027-02-01", 1200m, "Checking", (a, 1000m), (b, 200m)));

        var accrual = await s.Books.BalancesAsync("2027-02-28", cash: false);
        Assert.Equal((1200m, 300m, -1500m), (accrual["Checking"], accrual["Accounts Receivable"], accrual["Consulting Income"]));
        var cash = await s.Books.BalancesAsync("2027-02-28", cash: true);
        Assert.Equal((1200m, false, -1200m), (cash["Checking"], cash.ContainsKey("Accounts Receivable"), cash["Consulting Income"]));
        Assert.Empty(await s.Books.BalancesAsync("2027-01-31", cash: true)); // nothing counts before the money arrives
        await s.CheckAsync();
    }

    [Fact]
    public async Task Checks_wait_until_they_are_deposited_together()
    {
        await using var s = await Shop.OpenAsync();
        var (a, b) = (await s.InvoiceAsync("2027-01-05", 1000m), await s.InvoiceAsync("2027-01-10", 500m));
        var (first, second) = (await s.PayAsync(s.Money("2027-01-20", 1000m, "Undeposited Funds", (a, 1000m))), await s.PayAsync(s.Money("2027-01-21", 500m, "Undeposited Funds", (b, 500m))));
        Assert.Equal(1500m, (await s.Books.BalancesAsync("2027-01-31"))["Undeposited Funds"]);

        // The bank kept a $2.50 fee.
        var deposit = await s.DepositAsync(s.ToBank("2027-02-02", first, second) with { Other = [new(s.Books.Id("Bank and Processing Fees"), "Fee", -2.5m)] });
        foreach (var cash in new[] { true, false })
        {
            var after = await s.Books.BalancesAsync("2027-02-28", cash);
            Assert.Equal((1497.5m, 2.5m, -1500m, false), (after["Checking"], after["Bank and Processing Fees"], after["Consulting Income"], after.ContainsKey("Undeposited Funds")));
        }
        await s.CheckAsync();

        await s.DoAsync(p => p.VoidDepositAsync(deposit, 1, "tester", null));
        Assert.Equal(1500m, (await s.Books.BalancesAsync("2027-02-28"))["Undeposited Funds"]);
        await s.DepositAsync(s.ToBank("2027-02-03", first)); // free to be deposited again
        await s.CheckAsync();
    }

    [Fact]
    public async Task A_deposited_payment_is_locked_until_it_is_taken_out()
    {
        await using var s = await Shop.OpenAsync();
        var invoice = await s.InvoiceAsync("2027-01-05", 300m);
        var (kept, removed) = (await s.PayAsync(s.Money("2027-01-20", 100m, "Undeposited Funds", (invoice, 100m))), await s.PayAsync(s.Money("2027-01-20", 200m, "Undeposited Funds")));
        var deposit = await s.DepositAsync(s.ToBank("2027-01-22", kept, removed));

        await RefusedAsync(() => s.DoAsync(p => p.VoidAsync(removed, 1, "tester", null)));
        await RefusedAsync(() => s.DoAsync(p => p.UpdateAsync(removed, s.Money("2027-01-20", 201m, "Undeposited Funds") with { Version = 1 }, "tester")));
        await RefusedAsync(() => s.DoAsync(p => p.UpdateAsync(removed, s.Money("2027-01-20", 200m, "Checking") with { Version = 1 }, "tester")));
        await RefusedAsync(() => s.DepositAsync(s.ToBank("2027-01-23", removed))); // can't be deposited twice
        // Applying it to an invoice doesn't change the deposit, so that's allowed.
        await s.DoAsync(p => p.UpdateAsync(removed, s.Money("2027-01-20", 200m, "Undeposited Funds", (invoice, 200m)) with { Version = 1 }, "tester"));

        await s.DoAsync(p => p.UpdateDepositAsync(deposit, s.ToBank("2027-01-22", kept) with { Version = 1 }, "tester"));
        await s.CheckAsync();
        await s.DoAsync(p => p.VoidAsync(removed, 2, "tester", null));
        var after = await s.Books.BalancesAsync("2027-01-31", cash: false);
        Assert.Equal((100m, 200m, false), (after["Checking"], after["Accounts Receivable"], after.ContainsKey("Undeposited Funds")));
        await s.CheckAsync();
    }

    [Fact]
    public async Task Extra_money_becomes_credit_that_counts_once_there_is_an_invoice()
    {
        await using var s = await Shop.OpenAsync();
        var payment = await s.PayAsync(s.Money("2026-12-20", 400m, "Checking"));
        Assert.Equal(-400m, (await s.Books.BalancesAsync("2026-12-31", cash: true))["Accounts Receivable"]); // owed back to the customer for now
        var invoice = await s.InvoiceAsync("2027-01-15", 1000m);
        await RefusedAsync(() => s.SellAsync(async x => { await x.ApplyCreditAsync(payment, invoice, 400.01m, new(2027, 3, 1), "tester", null); return 0; }));
        // The date given is ignored: the money arrived in 2026, so it counts as soon as the invoice exists.
        await s.SellAsync(async x => { await x.ApplyCreditAsync(payment, invoice, 400m, new(2027, 3, 1), "tester", null); return 0; });
        Assert.False((await s.Books.BalancesAsync("2027-01-14", cash: true)).ContainsKey("Consulting Income"));
        Assert.Equal(-400m, (await s.Books.BalancesAsync("2027-01-15", cash: true))["Consulting Income"]);
        await s.CheckAsync();
    }

    [Fact]
    public async Task Voiding_either_side_puts_the_other_back()
    {
        await using var s = await Shop.OpenAsync();
        var (a, b) = (await s.InvoiceAsync("2027-01-05", 100m), await s.InvoiceAsync("2027-01-06", 100m));
        var payment = await s.PayAsync(s.Money("2027-01-20", 100m, "Checking", (a, 100m)));
        await s.SellAsync(x => x.VoidAsync(TransactionType.Invoice, a, 1, "tester", null));
        await s.CheckAsync();
        await s.SellAsync(async x => { await x.ApplyCreditAsync(payment, b, 100m, new(2027, 1, 20), "tester", null); return 0; }); // the money is still there to use
        await s.DoAsync(p => p.VoidAsync(payment, 1, "tester", null));
        Assert.Equal(100m, (await s.Books.BalancesAsync("2027-01-31", cash: false))["Accounts Receivable"]);
        Assert.Empty(await s.Books.BalancesAsync("2027-01-31", cash: true));
        await s.CheckAsync();
    }

    [Fact]
    public async Task Mistakes_are_refused_and_change_nothing()
    {
        await using var s = await Shop.OpenAsync();
        var (mine, theirs, gone) = (await s.InvoiceAsync("2027-01-05", 100m), await s.InvoiceAsync("2027-01-05", 100m, s.Globex), await s.InvoiceAsync("2027-01-05", 100m));
        await s.SellAsync(x => x.VoidAsync(TransactionType.Invoice, gone, 1, "tester", null));
        foreach (var bad in new[]
        {
            s.Money("2027-01-20", 0m, "Checking"), s.Money("2027-01-20", -5m, "Checking"), s.Money("2027-01-20", 1.005m, "Checking"),
            s.Money("2027-01-20", 200m, "Checking", (mine, 100.01m)), s.Money("2027-01-20", 50m, "Checking", (mine, 60m)), s.Money("2027-01-20", 100m, "Checking", (theirs, 100m)),
            s.Money("2027-01-20", 100m, "Checking", (gone, 100m)), s.Money("2027-01-20", 100m, "Checking", (mine, 50m), (mine, 50m)), s.Money("2027-01-20", 100m, "Checking", (mine, -1m)),
            s.Money("2027-01-20", 100m, "Consulting Income"), s.Money("2027-01-20", 100m, "Checking") with { CustomerId = 999 },
        }) await RefusedAsync(() => s.PayAsync(bad));

        var check = await s.PayAsync(s.Money("2027-01-20", 100m, "Undeposited Funds"));
        var direct = await s.PayAsync(s.Money("2027-01-20", 100m, "Checking"));
        foreach (var bad in new[]
        {
            s.ToBank("2027-01-19", check), s.ToBank("2027-01-21", direct), s.ToBank("2027-01-21"), s.ToBank("2027-01-21", check) with { AccountId = s.Books.Id("Rent") },
            s.ToBank("2027-01-21", check) with { Other = [new(s.Books.Id("Accounts Receivable"), "", 5m)] }, s.ToBank("2027-01-21", check) with { Other = [new(s.Books.Id("Undeposited Funds"), "", 5m)] },
            s.ToBank("2027-01-21", check) with { Other = [new(s.Books.Id("Rent"), "", -100m)] },
        }) await RefusedAsync(() => s.DepositAsync(bad));
        await RefusedAsync(() => s.Books.PostAsync(s.Books.Entry("2027-01-05", ("Undeposited Funds", 5m), ("Consulting Income", -5m))));

        await using var db = s.Books.Open();
        Assert.Equal((2, 0, 0), (await db.Payments.CountAsync(), await db.Deposits.CountAsync(), await db.Applications.CountAsync()));
        await s.CheckAsync();
    }

    [Fact]
    public async Task Closed_periods_protect_payments()
    {
        await using var s = await Shop.OpenAsync();
        var invoice = await s.InvoiceAsync("2027-01-05", 100m);
        var payment = await s.PayAsync(s.Money("2027-01-20", 100m, "Checking", (invoice, 100m)));
        await s.Books.CloseThroughAsync("2027-01-31");
        await Assert.ThrowsAsync<ClosedPeriodException>(() => s.DoAsync(p => p.VoidAsync(payment, 1, "tester", null)));
        await Assert.ThrowsAsync<ClosedPeriodException>(() => s.DoAsync(p => p.UpdateAsync(payment, s.Money("2027-01-20", 100m, "Checking") with { Version = 1 }, "tester")));
        await Assert.ThrowsAsync<ClosedPeriodException>(() => s.PayAsync(s.Money("2027-01-31", 1m, "Checking")));
        await s.DoAsync(p => p.UpdateAsync(payment, s.Money("2027-01-20", 100m, "Checking") with { Version = 1, OverrideReason = "Wrong invoice" }, "tester"));
        var last = (await s.Books.AuditAsync())[^1];
        Assert.Equal("Wrong invoice", last.OverrideReason);
        Assert.Contains($"\"InvoiceId\":{invoice}", last.BeforeJson);
        await s.CheckAsync();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Any_mix_of_everyday_work_keeps_the_books_right(int seed)
    {
        await using var s = await Shop.OpenAsync();
        var random = new Random(seed);
        string Day() => new DateOnly(2027, 1, 1).AddDays(random.Next(300)).ToString("yyyy-MM-dd");
        async Task<int> RefundAsync(Func<RefundService, Task<int>> work) { await using var db = s.Books.Open(); return await work(new RefundService(db, new LedgerService(db))); }
        async Task<T> Read<T>(Func<LedgerDb, Task<T>> query) { await using var db = s.Books.Open(); return await query(db); }

        for (var i = 0; i < 60; i++)
        {
            try
            {
                switch (random.Next(9))
                {
                    case 0 or 1: await s.InvoiceAsync(Day(), random.Next(1, 100000) / 100m); break;
                    case 2: await s.InvoiceAsync(Day(), random.Next(1, 30000) / 100m, type: TransactionType.CreditMemo, account: "Reimbursed Expense Income"); break;
                    case 3 or 4:
                        var open = await Read(db => db.Sales.Where(x => x.Transaction.Type == TransactionType.Invoice && !x.Transaction.IsVoid)
                            .Select(x => new { x.Id, Owed = x.TotalCents - db.Applications.Where(a => a.InvoiceId == x.Id).Sum(a => a.Cents) }).Where(x => x.Owed > 0).Take(3).ToListAsync());
                        var shares = open.Select(o => (o.Id, Amount: random.Next(1, (int)o.Owed + 1) / 100m)).ToArray();
                        await s.PayAsync(s.Money(Day(), shares.Sum(x => x.Amount) + random.Next(0, 5000) / 100m, random.Next(2) == 0 ? "Checking" : "Undeposited Funds", shares)); break;
                    case 5: await s.DepositAsync(s.ToBank("2027-12-01", [.. await Read(db => db.Payments.Where(p => p.DepositId == null && !p.Transaction.IsVoid && p.Account.Role == SystemRole.UndepositedFunds).Select(p => p.Id).Take(2).ToListAsync())])); break;
                    case 6:
                        var (from, to) = await Read(async db => (await db.Transactions.Where(t => t.Type == TransactionType.CreditMemo || t.Type == TransactionType.Payment).Select(t => t.Id).ToListAsync(), await db.Sales.Select(x => x.Id).ToListAsync()));
                        if (from.Count > 0 && to.Count > 0) await s.SellAsync(async x => { await x.ApplyCreditAsync(from[random.Next(from.Count)], to[random.Next(to.Count)], random.Next(1, 5000) / 100m, new(2027, 11, 30), "tester", null); return 0; }); break;
                    case 7:
                        var credits = await Read(db => db.Transactions.Where(t => t.Type == TransactionType.CreditMemo || t.Type == TransactionType.Payment).Select(t => t.Id).ToListAsync());
                        if (credits.Count > 0) await RefundAsync(r => r.CreateAsync(new(credits[random.Next(credits.Count)], DateOnly.Parse(Day()), random.Next(1, 3000) / 100m, PaymentMethod.Ach, "", s.Books.Id("Checking"), ""), "tester")); break;
                    default:
                        var any = await Read(db => db.Transactions.OrderBy(t => t.Id).Skip(random.Next(20)).Select(t => new { t.Id, t.Type, t.Version }).FirstOrDefaultAsync());
                        if (any is null) break;
                        await (any.Type switch
                        {
                            TransactionType.Payment => s.DoAsync(p => p.VoidAsync(any.Id, any.Version, "tester", null)),
                            TransactionType.Refund => RefundAsync(r => r.VoidAsync(any.Id, any.Version, "tester", null)),
                            TransactionType.Deposit => s.DoAsync(p => p.VoidDepositAsync(any.Id, any.Version, "tester", null)),
                            _ => s.SellAsync(x => x.VoidAsync(any.Type, any.Id, any.Version, "tester", null)),
                        }); break;
                }
            }
            catch (LedgerException) { } // a refusal is fine, as long as it changes nothing
        }
        await s.CheckAsync();
        Assert.True(await Read(db => db.Payments.CountAsync()) > 5);

        // Once every invoice is paid and every credit is used, both ways of counting must agree exactly.
        var owing = await Read(db => db.Sales.Where(x => x.Transaction.Type == TransactionType.Invoice && !x.Transaction.IsVoid)
            .Select(x => new { x.Id, Owed = x.TotalCents - db.Applications.Where(a => a.InvoiceId == x.Id).Sum(a => a.Cents) }).Where(x => x.Owed > 0).ToListAsync());
        foreach (var o in owing) await s.PayAsync(s.Money("2027-12-01", o.Owed / 100m, "Checking", (o.Id, o.Owed / 100m)));
        var spare = await Read(async db => (await db.Transactions.Where(t => !t.IsVoid && (t.Type == TransactionType.Payment || t.Type == TransactionType.CreditMemo)).Select(t => new
        {
            t.Id, Left = -t.Lines.Where(l => l.Account.Type == AccountType.AccountsReceivable).Sum(l => l.Cents) - db.Applications.Where(a => a.SourceId == t.Id).Sum(a => a.Cents),
        }).ToListAsync()).Where(t => t.Left > 0).ToList());
        if (spare.Count > 0)
        {
            var last = await s.InvoiceAsync("2027-12-02", spare.Sum(x => x.Left) / 100m);
            foreach (var x in spare) await s.SellAsync(async y => { await y.ApplyCreditAsync(x.Id, last, x.Left / 100m, new(2027, 12, 2), "tester", null); return 0; });
        }
        await s.CheckAsync();
        var (cash, accrual) = (await s.Books.BalancesAsync("2027-12-31", cash: true), await s.Books.BalancesAsync("2027-12-31", cash: false));
        Assert.Equal(accrual.OrderBy(x => x.Key), cash.OrderBy(x => x.Key));
        Assert.False(accrual.ContainsKey("Accounts Receivable"));
    }
}
