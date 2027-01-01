using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Tests;

/// <summary>Bringing in older invoices and expenses from a QuickBooks Journal report.  These books begin January 1, 2026.</summary>
public class HistoryTests
{
    /// <summary>Laid out the way QuickBooks exports it: a blank first column, details on the first line only, and a total after each.</summary>
    private const string File =
        """
        "","Trans #","Type","Date","Num","Adj","Name","Memo","Account","Debit","Credit"
        "","1","Invoice","11/15/2024","1001","","Acme","","1200 · Accounts Receivable","1,000.00",""
        "","","","","","","Acme","Strategy work","4000 · Consulting Revenue","","1,000.00"
        "","","","","","","","","","1,000.00","1,000.00"
        "","2","Payment","01/10/2025","5512","","Acme","","Undeposited Funds","1,000.00",""
        "","","","","","","Acme","","1200 · Accounts Receivable","","1,000.00"
        "","","","","","","","","","1,000.00","1,000.00"
        "","3","Invoice","06/01/2025","1002","","Acme:Website","","1200 · Accounts Receivable","1,082.50",""
        "","","","","","","Acme:Website","Design","4000 · Consulting Revenue","","600.00"
        "","","","","","","Acme:Website","Hosting","Hosting Resale","","400.00"
        "","","","","","","State","Sales tax","Sales Tax Payable","","82.50"
        "","","","","","","","","","1,082.50","1,082.50"
        "","4","Payment","07/01/2025","5530","","Acme:Website","","Checking","500.00",""
        "","","","","","","Acme:Website","","1200 · Accounts Receivable","","500.00"
        "","5","Credit Memo","08/01/2025","CM1","","Acme:Website","","1200 · Accounts Receivable","","100.00"
        "","","","","","","Acme:Website","Less for delay","4000 · Consulting Revenue","100.00",""
        "","6","Sales Receipt","09/01/2025","77","","Beta","","Undeposited Funds","250.00",""
        "","","","","","","Beta","Workshop","4000 · Consulting Revenue","","250.00"
        "","7","Check","03/05/2025","201","","Landlord LLC","March","Checking","","900.00"
        "","","","","","","Landlord LLC","March","Rent","900.00",""
        "","8","Credit Card Charge","04/01/2025","","","Adobe","","Visa","","59.99"
        "","","","","","","Adobe","Creative Cloud","Computer and Software","59.99",""
        "","9","Credit Card Credit","04/20/2025","","","Adobe","","Visa","10.00",""
        "","","","","","","Adobe","Refund","Computer and Software","","10.00"
        "","10","Bill","12/20/2024","L-9","","Lawyer","","Accounts Payable","","300.00"
        "","","","","","","Lawyer","Contract","Legal and Accounting","200.00",""
        "","","","","","","Lawyer","Court","Filing Fees","100.00",""
        "","11","Bill Pmt -Check","01/15/2025","202","","Lawyer","L-9","Checking","","300.00"
        "","","","","","","Lawyer","L-9","Accounts Payable","300.00",""
        "","12","Bill","11/01/2025","P-1","","Printer","","Accounts Payable","","90.00"
        "","","","","","","Printer","Cards","Office Supplies","90.00",""
        "","13","Check","05/01/2025","203","","First Bank","","Checking","","500.00"
        "","","","","","","First Bank","Principal","Bank Loan","455.00",""
        "","","","","","","First Bank","Interest","Interest Expense","45.00",""
        "","14","Transfer","06/15/2025","","","","Funds Transfer","Checking","","500.00"
        "","","","","","","","Funds Transfer","Savings","500.00",""
        "","15","Check","07/15/2025","204","","Visa","","Checking","","49.99"
        "","","","","","","Visa","","Visa","49.99",""
        "","16","Deposit","12/31/2025","","","","Interest","Savings","3.21",""
        "","","","","","","","Interest","Interest Income","","3.21"
        "","17","General Journal","12/31/2025","D1","*","","Year end","Depreciation","300.00",""
        "","","","","","","","Year end","Accumulated Depreciation","","300.00"
        "","18","Invoice","01/05/2026","1003","","Acme","","1200 · Accounts Receivable","70.00",""
        "","","","","","","Acme","Later","4000 · Consulting Revenue","","70.00"
        "","19","Check","02/02/2025","200","","Landlord LLC","VOID: wrong amount","Checking","0.00",""
        "","","","","","","Landlord LLC","VOID: wrong amount","Rent","0.00",""
        "","20","Invoice","10/01/2025","1004","","Gamma","","1200 · Accounts Receivable","800.00",""
        "","","","","","","Gamma","Audit","4000 · Consulting Revenue","","800.00"
        "TOTAL","","","","","","","","","9,999.99","9,999.99"
        """;
    private static readonly HistorySection[] Usual = [HistorySection.Sales, HistorySection.Expenses];
    private static readonly HistoryChoice[] LoanLeftOut = [new("Bank Loan", HistoryUse.Costs, Leave: true)];

    private static async Task<HistoryResult> RunAsync(TestBooks b, string csv, bool apply, HistorySection[]? sections = null, HistoryChoice[]? choices = null, string? reason = null)
    {
        await using var db = b.Open();
        return await Service(db).RunAsync(new("journal.csv", csv, null, sections ?? Usual, choices ?? LoanLeftOut, apply, reason), "t");
    }
    private static QuickBooksService Service(LedgerDb db) { var ledger = new LedgerService(db); return new(db, ledger, new(db, ledger), new(db, ledger), new(db, ledger), new()); }
    private static HistoryRow Row(HistoryResult r, string type, string number) => r.Rows.Single(x => x.Type == type && x.Number == number);
    private static async Task VerifyAsync(TestBooks b)
    {
        await using var db = b.Open();
        var report = await new ReportService(db).VerifyAsync();
        Assert.True(report.Passed, string.Join("  ", report.Checks.Where(c => !c.Passed).Select(c => c.Detail)));
    }
    private static async Task StartAsync(TestBooks b)
    {
        await using var db = b.Open();
        var ledger = new LedgerService(db);
        await new StartingService(db, ledger, new(db, ledger)).SaveAsync(new([new(b.Id("Checking"), 5000m), new(b.Id("Sales Tax Payable"), 45.73m), new(b.Id("Loan from Shareholder"), 2000m), new(b.Id("Common Stock"), 100m)], 2854.27m, []), "t");
    }
    /// <summary>Every row of every table, except the history of changes and the id counters.</summary>
    private static async Task<string> DumpAsync(TestBooks b)
    {
        await using var db = b.Open();
        var rows = new List<string>();
        foreach (var t in await db.Lines.AsNoTracking().Include(l => l.Account).Include(l => l.Transaction).ToListAsync()) if (!t.Transaction.IsVoid) rows.Add($"{t.Transaction.Type} {t.Transaction.Date} {t.Transaction.Number} {t.Transaction.Memo} {t.Account.Name} {t.Cents} {t.Memo}");
        rows.AddRange((await db.Sales.AsNoTracking().Include(s => s.Lines).ToListAsync()).Select(s => $"sale {s.TotalCents} {s.TaxCents} {s.Lines.Count}"));
        rows.AddRange((await db.Applications.AsNoTracking().ToListAsync()).Select(a => $"used {a.Date} {a.Cents}"));
        rows.Add($"{await db.Payments.CountAsync()} {await db.Expenses.CountAsync()} {await db.ImportedEntries.CountAsync()} {await db.HistoryImports.CountAsync()}");
        return string.Join("\n", rows.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Preview_explains_every_transaction_and_saves_nothing()
    {
        await using var b = await TestBooks.CreateAsync();
        var before = await DumpAsync(b);
        var first = await RunAsync(b, File, false, choices: []);
        // Only the loan is unclear.  Everything else matches an account here or is plainly income or a cost.
        Assert.Equal(["Bank Loan"], first.Accounts.Where(a => a.NeedsChoice).Select(a => a.Name));
        Assert.Contains("Bank Loan", (await Assert.ThrowsAsync<LedgerException>(() => RunAsync(b, File, true, choices: []))).Message);
        Assert.Equal(["Checking", "Savings", "Undeposited Funds", "Visa"], first.OwnAccounts);

        var r = await RunAsync(b, File, false);
        Assert.Equal(before, await DumpAsync(b));
        Assert.Equal(20, r.Rows.Count);
        Assert.Equal(12, r.Importing);
        Assert.Equal(8, r.Skipping);
        Assert.Equal(AccountType.Income, r.Accounts.Single(a => a.Name.Contains("Consulting Revenue")).Choice.NewType);
        Assert.Equal(AccountType.Expense, r.Accounts.Single(a => a.Name == "Filing Fees").Choice.NewType);
        Assert.Equal(b.Id("Rent"), r.Accounts.Single(a => a.Name == "Rent").Choice.AccountId);
        Assert.Equal(["Acme", "Beta", "Gamma"], r.NewCustomers);
        Assert.Equal(["Adobe", "First Bank", "Landlord LLC", "Lawyer"], r.NewVendors);
        Assert.Contains("between your own accounts", Row(r, "Check", "204").Note);
        Assert.Contains("between your own accounts", r.Rows.Single(x => x.Type == "Transfer").Note);
        Assert.Contains("voided", Row(r, "Check", "200").Note);
        Assert.Contains("January", Row(r, "Bill", "L-9").Note);
        Assert.Contains("wasn't paid", Row(r, "Bill", "P-1").Note);
        Assert.Contains("comes in with the bill", Row(r, "Bill Pmt -Check", "202").Note);
        Assert.Contains("Only $45.00 of $500.00", Row(r, "Check", "203").Note);
        Assert.Contains("after December 31, 2025", Row(r, "Invoice", "1003").Note);
        Assert.Contains("chose to leave", r.Rows.Single(x => x.Type == "Deposit").Note);
        Assert.Equal([("Acme", 482.50m, 482.50m), ("Gamma", 800m, 800m)], r.Owed.Select(o => (o.Customer, o.OldBooks, o.Here)));
        Assert.DoesNotContain(r.Rows, x => x.NeedsLook);
    }

    /// <summary>Worked out by hand.</summary>
    [Fact]
    public async Task Import_adds_income_costs_and_unpaid_invoices_and_leaves_every_balance_alone()
    {
        await using var b = await TestBooks.CreateAsync();
        await StartAsync(b);
        var start = await b.BalancesAsync("2026-01-01", true);
        var r = await RunAsync(b, File, true);
        Assert.True(r.Applied);

        // On the cash basis, the new books begin exactly as they did without the import.
        Assert.Equal(start.OrderBy(x => x.Key), (await b.BalancesAsync("2026-01-01", true)).OrderBy(x => x.Key));
        var accrual = await b.BalancesAsync("2026-01-01", false);
        Assert.Equal(1282.50m, accrual["Accounts Receivable"]);
        // Tax on the unpaid part joins what was already owed: 45.73 plus 36.77.
        Assert.Equal(-82.50m, accrual["Sales Tax Payable"]);
        Assert.Equal(5000m, accrual["Checking"]);

        // 2024: billed, but nothing paid.  2025: 1,000 + 600 of 1,082.50 before tax (554.27) - 100 credit + 250.
        Assert.Equal([(new DateOnly(2024, 1, 1), 0m, 0m, 0m), (new DateOnly(2025, 1, 1), 1704.27m, 1294.99m, 409.28m)], r.Years.Select(y => (y.From, y.Income, y.Costs, y.Profit)));
        var old = await b.BalancesAsync("2025-12-31", true);
        Assert.Equal((900m, 49.99m, 200m, 100m, 45m), (old["Rent"], old["Computer and Software"], old["Legal and Accounting"], old["Filing Fees"], old["Interest Expense"]));
        Assert.Equal(-409.28m, old.Where(x => x.Key is "Consulting Revenue" or "Hosting Resale" or "Rent" or "Computer and Software" or "Legal and Accounting" or "Filing Fees" or "Interest Expense").Sum(x => x.Value));
        await VerifyAsync(b);

        await using (var db = b.Open())
        {
            var place = await db.Accounts.SingleAsync(a => a.Role == SystemRole.OldBooks);
            Assert.False(place.IsActive);
            var receipt = await db.Sales.Include(s => s.Transaction).SingleAsync(s => s.Transaction.Number == "SR-77");
            Assert.Equal(receipt.TotalCents, await db.Applications.Where(a => a.InvoiceId == receipt.Id).SumAsync(a => a.Cents));
            // The next invoice follows on from QuickBooks, and Home doesn't ask to send the old year to the accountant.
            Assert.Equal("1005", await new SalesService(db, new(db)).NextNumberAsync(TransactionType.Invoice));
            Assert.DoesNotContain((await new ReportService(db).OverviewAsync(new(2026, 2, 1))).Tasks, t => t.Kind is TaskKind.YearEnd or TaskKind.NotSent or TaskKind.Reconcile or TaskKind.StartingBalances && t.Count > 0);
            var info = await new StartingService(db, new(db), new(db, new(db))).GetAsync();
            Assert.Equal((0, 4, 0m), (info.Invoices.Count, info.ImportedInvoices, info.Difference));
            Assert.Contains("QuickBooks", (await Assert.ThrowsAsync<LedgerException>(() => new StartingService(db, new(db), new(db, new(db))).ChangeDateAsync(new(2027, 1, 1), "t"))).Message);
        }

        // Paying the rest later counts then, tax included.
        await using (var db = b.Open())
        {
            var invoice = await db.Sales.Include(s => s.Transaction).SingleAsync(s => s.Transaction.Number == "1002");
            await new PaymentService(db, new(db)).CreateAsync(new(invoice.CustomerId, new(2026, 2, 1), 482.50m, PaymentMethod.Check, "9", b.Id("Checking"), "", [new(invoice.Id, 482.50m)]), "t");
        }
        var later = await b.BalancesAsync("2026-12-31", true);
        Assert.Equal((-82.50m, 5482.50m, -445.73m), (later["Sales Tax Payable"], later["Checking"], later["Consulting Revenue"] + later["Hosting Resale"]));
        await VerifyAsync(b);
    }

    [Fact]
    public async Task Other_income_and_costs_come_in_only_when_asked_for()
    {
        await using var b = await TestBooks.CreateAsync();
        await StartAsync(b);
        var start = await b.BalancesAsync("2026-01-01", true);
        var r = await RunAsync(b, File, true, [HistorySection.Sales, HistorySection.Expenses, HistorySection.Other]);
        Assert.Equal((1707.48m, 1594.99m), (r.Years[1].Income, r.Years[1].Costs));
        Assert.Equal(start.OrderBy(x => x.Key), (await b.BalancesAsync("2026-01-01", true)).OrderBy(x => x.Key));
        await VerifyAsync(b);

        await using var c = await TestBooks.CreateAsync();
        r = await RunAsync(c, File, true, [HistorySection.Expenses]);
        Assert.Equal((0m, 1294.99m), (r.Years[^1].Income, r.Years[^1].Costs));
        Assert.Empty(r.Owed);
        await VerifyAsync(c);
    }

    [Fact]
    public async Task Importing_again_adds_only_what_is_new_and_removing_takes_it_all_out()
    {
        await using var b = await TestBooks.CreateAsync();
        await StartAsync(b);
        var before = await DumpAsync(b);
        // The first time, the file stopped at the end of July.
        var blocks = Split(File);
        var early = blocks[0] + string.Concat(blocks.Skip(1).Where(x => DateOnly.ParseExact(x.Split("\",\"")[3], "MM/dd/yyyy") < new DateOnly(2025, 8, 1)));
        await RunAsync(b, early, true);
        var middle = await DumpAsync(b);
        var second = await RunAsync(b, File, true);
        Assert.Contains("Already imported", Row(second, "Invoice", "1002").Note);
        Assert.Contains("Already imported", Row(second, "Bill", "L-9").Note);
        Assert.Equal(3, second.Importing);
        Assert.All(second.Owed, o => Assert.Equal(o.OldBooks, o.Here));
        await VerifyAsync(b);
        Assert.Contains("nothing to import", (await Assert.ThrowsAsync<LedgerException>(() => RunAsync(b, File, true))).Message);

        await using var whole = await TestBooks.CreateAsync();
        await StartAsync(whole);
        await RunAsync(whole, File, true);
        Assert.Equal((await whole.BalancesAsync("2025-12-31", true)).OrderBy(x => x.Key), (await b.BalancesAsync("2025-12-31", true)).OrderBy(x => x.Key));

        await using var db = b.Open();
        var list = await Service(db).ListAsync();
        Assert.Equal(2, list.Count);
        // The credit memo in the second import pays an invoice in the first.
        Assert.Contains("remove the later import first", (await Assert.ThrowsAsync<LedgerException>(() => Service(db).RemoveAsync(list[1].Id, "t", null))).Message);
        await Service(db).RemoveAsync(list[0].Id, "t", null);
        Assert.Equal(middle, await DumpAsync(b));
        await Service(db).RemoveAsync(list[1].Id, "t", null);
        Assert.Equal(before, await DumpAsync(b));
        await VerifyAsync(b);
        Assert.Contains(await b.AuditAsync(), a => a.Action == "Removed");
        // And it can come back.
        await RunAsync(b, File, true);
        await VerifyAsync(b);
    }

    [Fact]
    public async Task Correcting_or_voiding_imported_history_keeps_balances_alone()
    {
        await using var b = await TestBooks.CreateAsync();
        await StartAsync(b);
        var start = await b.BalancesAsync("2026-01-01", true);
        await RunAsync(b, File, true);
        await b.CloseThroughAsync("2025-12-31");
        await using (var db = b.Open())
        {
            var spending = new SpendingService(db, new(db));
            var rent = await db.Expenses.Include(e => e.Transaction).SingleAsync(e => e.Cents == 90000);
            ExpenseInput Change(DateOnly date, decimal amount, string? reason) => new(date, rent.VendorId, rent.AccountId, false, "201", "", [new(b.Id("Rent"), "", amount)], rent.Transaction.Version, reason);
            await using (var other = b.Open()) await Assert.ThrowsAsync<ClosedPeriodException>(() => new SpendingService(other, new(other)).UpdateAsync(rent.Id, Change(new(2025, 3, 5), 950m, null), "t"));
            await spending.UpdateAsync(rent.Id, Change(new(2025, 3, 5), 950m, "typo"), "t");
        }
        await using (var db = b.Open())
        {
            var spending = new SpendingService(db, new(db));
            var rent = await db.Expenses.Include(e => e.Transaction).SingleAsync(e => e.Cents == 95000);
            Assert.Contains("old books", (await Assert.ThrowsAsync<LedgerException>(() => spending.UpdateAsync(rent.Id, new ExpenseInput(new(2026, 1, 1), rent.VendorId, rent.AccountId, false, "", "", [new(b.Id("Rent"), "", 950m)], rent.Transaction.Version, "x"), "t"))).Message);
        }
        await using (var db = b.Open())
        {
            // Taking a payment off a taxed invoice changes how much tax the old books had collected.
            var part = await db.Payments.Include(p => p.Transaction).SingleAsync(p => p.Cents == 50000);
            await new PaymentService(db, new(db)).VoidAsync(part.Id, part.Transaction.Version, "t", "bounced");
        }
        Assert.Equal(start.OrderBy(x => x.Key), (await b.BalancesAsync("2026-01-01", true)).OrderBy(x => x.Key));
        Assert.Equal(950m, (await b.BalancesAsync("2025-12-31", true))["Rent"]);
        await VerifyAsync(b);
        Assert.IsType<ClosedPeriodException>(await Record.ExceptionAsync(() => RunAsync(b, File, true, [HistorySection.Other])));
        await RunAsync(b, File, true, [HistorySection.Other], reason: "history");
        await VerifyAsync(b);
    }

    [Fact]
    public async Task An_invoice_typed_in_as_a_starting_balance_is_not_doubled()
    {
        await using var b = await TestBooks.CreateAsync();
        await using (var db = b.Open())
        {
            db.Customers.Add(new Customer { Name = "acme" });
            await db.SaveChangesAsync();
            var ledger = new LedgerService(db);
            await new StartingService(db, ledger, new(db, ledger)).AddInvoiceAsync(new((await db.Customers.SingleAsync()).Id, "1002", new(2025, 6, 1), new(2025, 7, 1), 482.50m, b.Id("Consulting Income")), "t");
        }
        var r = await RunAsync(b, File, true);
        Assert.Contains("already have an invoice 1002", Row(r, "Invoice", "1002").Note);
        Assert.Contains("paid invoice 1002", Row(r, "Payment", "5530").Note);
        Assert.Equal(["Beta", "Gamma"], r.NewCustomers);
        // The credit memo was used on it in QuickBooks, so here it's left over, and the check says so.
        Assert.Equal((482.50m, 382.50m), r.Owed.Where(o => o.Customer.Equals("acme", StringComparison.OrdinalIgnoreCase)).Select(o => (o.OldBooks, o.Here)).Single());
        await VerifyAsync(b);
    }

    [Fact]
    public async Task Bills_paid_in_parts_discounts_and_leftovers()
    {
        const string csv =
            """
            Type,Date,Num,Name,Memo,Account,Amount
            Bill,2025-01-05,B1,Print Shop,,Accounts Payable,-100.00
            ,,,,Paper,Office Supplies,33.33
            ,,,,Ink,Printing,66.67
            Bill Pmt -CCard,2025-01-20,,Print Shop,,Amex,-39.10
            ,,,,,Accounts Payable,39.10
            Credit,2025-01-25,VC,Print Shop,,Accounts Payable,10.00
            ,,,,Bad ink,Printing,-10.00
            Bill Pmt -Check,2025-02-20,,Print Shop,,Checking,-50.90
            ,,,,,Accounts Payable,50.90
            Bill Pmt -Check,2025-03-01,,Old Vendor,,Checking,-75.00
            ,,,,,Accounts Payable,75.00
            Invoice,2025-03-01,10,Zed,,Accounts Receivable,200.00
            ,,,,Work,Consulting Income,-200.00
            Invoice,2025-03-02,11,Zed,,Accounts Receivable,200.00
            ,,,,Work,Consulting Income,-200.00
            Payment,2025-04-01,,Zed,,Checking,196.00
            ,,,,,Accounts Receivable,-200.00
            ,,,,Early,Discounts Given,4.00
            Payment,2025-04-02,,Zed,For invoice 0011 thanks,Checking,250.00
            ,,,,,Accounts Receivable,-250.00
            Check,2025-05-01,300,Zed,Refund,Checking,-50.00
            ,,,,,Accounts Receivable,50.00
            Check,2025-05-02,301,Someone,,Checking,-5.00
            ,,,,,Rent,4.00
            """;
        await using var b = await TestBooks.CreateAsync();
        var r = await RunAsync(b, csv, true);
        var after = await b.BalancesAsync("2025-12-31", true);
        // The bill's 100.00 less the vendor's 10.00 credit, and 200 + 200 less a 4.00 discount.
        Assert.Equal((33.33m, 56.67m, -400m, 4m), (after["Office Supplies"], after["Printing"], after["Consulting Income"], after["Discounts Given"]));
        Assert.Contains("3 expenses", Row(r, "Bill", "B1").Note);
        Assert.Contains("$75.00 of it paid a bill that isn't in the file", r.Rows.Single(x => x.Name == "Old Vendor").Note);
        Assert.Contains("don't add up", Row(r, "Check", "301").Note);
        var payments = r.Rows.Where(x => x.Type == "Payment").ToList();
        Assert.Contains("discount of $4.00", payments[0].Note);
        Assert.Contains("invoice 10.  More than one", payments[0].Note);
        Assert.Contains("$50.00 doesn't match", payments[1].Note);
        Assert.Contains("gave money back", Row(r, "Check", "300").Note);
        Assert.Equal([("Zed", 0m, -50m)], r.Owed.Select(o => (o.Customer, o.OldBooks, o.Here)));
        await using (var db = b.Open()) Assert.Equal([new(2025, 1, 20), new(2025, 1, 25), new(2025, 1, 25), new DateOnly(2025, 2, 20)], await db.Expenses.Select(e => e.Transaction.Date).OrderBy(d => d).ToListAsync());
        await VerifyAsync(b);
        Assert.Contains("nothing to import", (await Assert.ThrowsAsync<LedgerException>(() => RunAsync(b, csv, true))).Message);
    }

    /// <summary>What went to what, as "payment>invoice cents", with a question mark when another answer was possible.</summary>
    private static string Matched(Owed[] owed, params Paid[] paid) => string.Join(" ", OldBooks.Match(owed, paid).Select(m => $"{m.Paid.Key}>{m.Owed.Key} {m.Cents}{(m.IsSure ? "" : "?")}"));
    private static Owed Bill(string number, string date, long cents, string job = "A") => new(number, "A", job, DateOnly.Parse(date), number, cents);
    private static Paid Pay(string date, long cents, string memo = "", string job = "A") => new("p", "A", job, DateOnly.Parse(date), memo, cents);

    [Fact]
    public void Payments_find_their_invoices()
    {
        // The same amount wins over an older invoice.
        Assert.Equal("p>1002 200", Matched([Bill("1001", "2025-01-01", 500), Bill("1002", "2025-01-02", 200)], Pay("2025-02-01", 200)));
        // Two of the same amount: the older, marked as uncertain.  A number in the memo settles it.
        Assert.Equal("p>1001 200?", Matched([Bill("1001", "2025-01-01", 200), Bill("1002", "2025-01-02", 200)], Pay("2025-02-01", 200)));
        Assert.Equal("p>1002 200", Matched([Bill("1001", "2025-01-01", 200), Bill("1002", "2025-01-02", 200)], Pay("2025-02-01", 200, "inv #1002")));
        Assert.Equal("p>1002 150 p>1001 50", Matched([Bill("1001", "2025-01-01", 500), Bill("1002", "2025-01-02", 150)], Pay("2025-02-01", 200, "1002, rest on account")));
        // Everything owed, then the oldest first.
        Assert.Equal("p>1001 500 p>1002 200", Matched([Bill("1001", "2025-01-01", 500), Bill("1002", "2025-01-02", 200)], Pay("2025-02-01", 700)));
        Assert.Equal("p>1001 500? p>1002 50?", Matched([Bill("1002", "2025-01-02", 200), Bill("1001", "2025-01-01", 500)], Pay("2025-02-01", 550)));
        // An invoice that didn't exist yet waits until nothing else fits.
        Assert.Equal("p>1001 200", Matched([Bill("1001", "2025-01-01", 500), Bill("1002", "2025-03-01", 200)], Pay("2025-02-01", 200)));
        Assert.Equal("p>1002 200", Matched([Bill("1002", "2025-03-01", 200)], Pay("2025-02-01", 200)));
        // Its own job comes first, and other customers never do.
        Assert.Equal("p>1002 200", Matched([Bill("1001", "2025-01-01", 200), Bill("1002", "2025-01-02", 200, "A:Site")], Pay("2025-02-01", 200, "", "A:Site")));
        Assert.Equal("", Matched([new("1", "B", "B", new(2025, 1, 1), "1", 200)], Pay("2025-02-01", 200)));
    }

    [Fact]
    public async Task A_bill_partly_paid_in_an_earlier_import_keeps_its_place()
    {
        const string first =
            """
            Trans #,Type,Date,Num,Name,Memo,Account,Amount
            1,Bill,2025-01-05,B1,Print Shop,,Accounts Payable,-100.00
            ,,,,,Paper,Office Supplies,100.00
            2,Bill Pmt -Check,2025-02-01,,Print Shop,,Checking,-30.00
            ,,,,,,Accounts Payable,30.00

            """;
        const string rest =
            """
            3,Bill,2025-02-05,B2,Print Shop,,Accounts Payable,-60.00
            ,,,,,Trip,Travel,60.00
            4,Bill Pmt -Check,2025-03-01,,Print Shop,,Checking,-90.00
            ,,,,,,Accounts Payable,90.00

            """;
        await using var b = await TestBooks.CreateAsync();
        await RunAsync(b, first, true);
        await RunAsync(b, first + rest, true);
        var after = await b.BalancesAsync("2025-12-31", true);
        Assert.Equal((100m, 20m), (after["Office Supplies"], after["Travel"]));
        await VerifyAsync(b);
    }

    [Fact]
    public async Task An_incomplete_transaction_does_not_run_into_the_next_one()
    {
        await using var b = await TestBooks.CreateAsync();
        var r = await RunAsync(b, "Type,Date,Num,Name,Memo,Account,Debit,Credit\nCheck,1/2/2025,,Al,,Checking,,5\n,,,,,,5,5\nCheck,1/2/2025,,Al,,Checking,,7\n,,,Al,,Rent,7,\n,,,,,,7,7\nCheck,1/3/2025,,Al,,Checking,,8\n,,,Al,,Rent,8,\n", false);
        Assert.Equal((3, 2), (r.Rows.Count, r.Importing));
        Assert.Single(r.Rows, x => x.NeedsLook);
    }

    [Fact]
    public async Task Invoices_made_here_keep_their_own_numbering_and_verify_notices_damage()
    {
        await using var b = await TestBooks.CreateAsync();
        await using (var db = b.Open())
        {
            db.Customers.Add(new Customer { Name = "New" });
            await db.SaveChangesAsync();
            await new SalesService(db, new(db)).CreateAsync(TransactionType.Invoice, new((await db.Customers.SingleAsync()).Id, "5001", new(2026, 1, 5), new(2026, 2, 5), "", "", "", 0, [new(null, "Work", 1, 10m, b.Id("Consulting Income"), false)]), "t");
        }
        await RunAsync(b, File, true);
        await using var after = b.Open();
        Assert.Equal("5002", await new SalesService(after, new(after)).NextNumberAsync(TransactionType.Invoice));
        await after.Database.ExecuteSqlRawAsync("UPDATE Lines SET Cents = Cents - 100 WHERE TransactionId = (SELECT HistoryBalanceId FROM Company) AND LineNumber = 1; UPDATE Lines SET Cents = Cents + 100 WHERE TransactionId = (SELECT HistoryBalanceId FROM Company) AND LineNumber = 2;");
        Assert.Contains((await new ReportService(after).VerifyAsync()).Checks, c => c.Name == "Imported history leaves your balances alone" && !c.Passed);
    }

    [Fact]
    public async Task Files_that_are_not_a_journal_are_refused()
    {
        await using var b = await TestBooks.CreateAsync();
        Assert.Contains("no transactions", (await Assert.ThrowsAsync<LedgerException>(() => RunAsync(b, "Date,Account", false))).Message);
        // Columns that can't be recognized can be pointed out by hand.
        var odd = "Kind,When,Where,Up,Down\nCheck,1/2/2025,Checking,,5\n,,Rent,5,\n";
        Assert.False((await RunAsync(b, odd, false)).CanRead);
        await using (var db = b.Open())
        {
            var r = await Service(db).RunAsync(new("x.csv", odd, new Dictionary<string, int> { ["type"] = 0, ["date"] = 1, ["account"] = 2, ["debit"] = 3, ["credit"] = 4 }, Usual, []), "t");
            Assert.Equal(1, r.Importing);
        }
        var ledger = "Type,Date,Num,Account,Amount\nCheck,1/2/2025,1,Rent,5\nCheck,1/3/2025,2,Rent,6\nCheck,1/4/2025,3,Rent,7\n";
        Assert.Contains("different report", (await Assert.ThrowsAsync<LedgerException>(() => RunAsync(b, ledger, false))).Message);
        await using var july = await TestBooks.CreateAsync(7);
        Assert.Contains("partway through a year", (await Assert.ThrowsAsync<LedgerException>(() => RunAsync(july, File, false))).Message);
    }

    /// <summary>Made-up companies, checked against sums that don't use the import at all.</summary>
    [Theory, InlineData(1), InlineData(2), InlineData(3), InlineData(4)]
    public async Task Random_history_agrees_with_the_file(int seed)
    {
        var random = new Random(seed);
        var (text, id, day) = (new System.Text.StringBuilder("Trans #,Type,Date,Num,Name,Memo,Account,Debit,Credit\n"), 0, new DateOnly(2023, 1, 1));
        long received = 0, costs = 0, billed = 0;
        var open = new Dictionary<string, List<long>>();
        var owedBills = new List<(string Name, long Cents)>();
        void Add(string type, string num, string name, params (string Account, long Cents)[] lines)
        {
            id++;
            for (var i = 0; i < lines.Length; i++) text.AppendLine($"{(i == 0 ? id : "")},{(i == 0 ? type : "")},{(i == 0 ? day.ToString("MM/dd/yyyy") : "")},{(i == 0 ? num : "")},{name},,{lines[i].Account},{(lines[i].Cents > 0 ? Money.FromCents(lines[i].Cents) : "")},{(lines[i].Cents < 0 ? Money.FromCents(-lines[i].Cents) : "")}");
        }
        for (var n = 0; n < 150; n++)
        {
            day = day.AddDays(random.Next(0, 8));
            var cents = random.Next(100, 500_000);
            switch (random.Next(7))
            {
                case 0 or 1:
                {
                    var (name, part) = ($"Customer {random.Next(4)}", random.Next(1, cents));
                    Add("Invoice", (1000 + n).ToString(), name, ("Accounts Receivable", cents), ("Consulting Income", -part), ("Training", part - cents));
                    if (!open.TryGetValue(name, out var list)) open[name] = list = [];
                    list.Add(cents); billed += cents;
                    break;
                }
                case 2 when open.Any(o => o.Value.Count > 0):
                {
                    var (name, list) = open.First(o => o.Value.Count > 0);
                    var pay = random.Next(3) == 0 ? random.NextInt64(1, list.Sum() + 1) : list[random.Next(list.Count)];
                    Add("Payment", "", name, ("Checking", pay), ("Accounts Receivable", -pay));
                    var left = list.Sum() - pay;
                    open[name] = left > 0 ? [left] : [];
                    received += pay;
                    break;
                }
                case 3: Add("Check", n.ToString(), "Vendor A", ("Checking", -cents), ("Rent", cents)); costs += cents; break;
                case 4: Add("Credit Card Charge", "", "Vendor B", ("Visa", -cents), ("Meals", cents / 2), ("Travel", cents - cents / 2)); costs += cents; break;
                case 5: Add("Bill", n.ToString(), "Vendor C", ("Accounts Payable", -cents), ("Legal and Accounting", cents / 3), ("Insurance", cents - cents / 3)); owedBills.Add(("Vendor C", cents)); break;
                case 6 when owedBills.Count > 0:
                {
                    var pay = random.NextInt64(1, owedBills.Sum(o => o.Cents) + 1);
                    Add("Bill Pmt -Check", "", "Vendor C", ("Checking", -pay), ("Accounts Payable", pay));
                    costs += pay;
                    owedBills = owedBills.Sum(o => o.Cents) - pay is var left and > 0 ? [("Vendor C", left)] : [];
                    break;
                }
            }
        }
        await using var b = await TestBooks.CreateAsync();
        var start = await b.BalancesAsync("2026-01-01", true);
        var all = Split(text.ToString());
        // Half the time it comes in over two exports.
        if (seed % 2 == 0) await RunAsync(b, string.Concat(all.Take(all.Count / 2)), true, choices: []);
        var r = await RunAsync(b, text.ToString(), true, choices: []);
        Assert.Equal(Money.FromCents(received), r.Years.Sum(y => y.Income));
        Assert.Equal(Money.FromCents(costs), r.Years.Sum(y => y.Costs));
        Assert.All(r.Owed, o => Assert.Equal(o.OldBooks, o.Here));
        Assert.Equal(Money.FromCents(billed - received), r.Owed.Sum(o => o.Here));
        Assert.Equal(start.OrderBy(x => x.Key), (await b.BalancesAsync("2026-01-01", true)).OrderBy(x => x.Key));
        await VerifyAsync(b);
    }

    /// <summary>The heading, then each transaction with its lines.</summary>
    private static List<string> Split(string csv)
    {
        var parts = new List<string>();
        var column = csv.StartsWith("\"\"", StringComparison.Ordinal) ? 1 : 0;
        foreach (var line in csv.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
            if (parts.Count == 0 || line.Split(',')[column].Trim('"') != "") parts.Add(line + "\n"); else parts[^1] += line + "\n";
        if (parts[^1].StartsWith("\"TOTAL", StringComparison.Ordinal)) parts.RemoveAt(parts.Count - 1);
        return parts;
    }

    /// <summary>Customer payments recorded on the deposit itself, some of them a second copy of a payment.</summary>
    private const string Deposits =
        """
        "","Trans #","Type","Date","Num","Adj","Name","Memo","Account","Debit","Credit"
        "","1","Invoice","02/01/2025","1","","Acme","","Accounts Receivable","1,000.00",""
        "","","","","","","Acme","","Consulting Revenue","","1,000.00"
        "","2","Payment","03/01/2025","","","Acme","","Undeposited Funds","1,000.00",""
        "","","","","","","Acme","","Accounts Receivable","","1,000.00"
        "","3","Deposit","03/03/2025","copy","","Acme","","Checking","1,000.00",""
        "","","","","","","Acme","","Accounts Receivable","","1,000.00"
        "","4","Invoice","04/01/2025","2","","Beta","","Accounts Receivable","600.00",""
        "","","","","","","Beta","","Consulting Revenue","","600.00"
        "","5","Invoice","04/02/2025","3","","Gamma","","Accounts Receivable","250.00",""
        "","","","","","","Gamma","","Consulting Revenue","","250.00"
        "","6","Deposit","05/01/2025","both","","","","Checking","840.00",""
        "","","","","","","Beta","","Accounts Receivable","","600.00"
        "","","","","","","Gamma","","Accounts Receivable","","250.00"
        "","","","","","","Bank","Wire fee","Bank Fees","10.00",""
        "","7","Invoice","06/01/2025","4","","Delta","","Accounts Receivable","300.00",""
        "","","","","","","Delta","","Consulting Revenue","","300.00"
        "","8","Deposit","06/20/2025","over","","Delta","","Checking","450.00",""
        "","","","","","","Delta","","Accounts Receivable","","450.00"
        "","9","Invoice","11/01/2025","5","","Acme","","Accounts Receivable","75.00",""
        "","","","","","","Acme","","Consulting Revenue","","75.00"
        """;

    [Fact]
    public async Task A_deposit_recorded_straight_to_receivables_pays_only_what_no_payment_covered()
    {
        await using var b = await TestBooks.CreateAsync();
        foreach (var apply in new[] { false, true })
        {
            var r = await RunAsync(b, Deposits, apply, choices: []);
            Assert.False(Row(r, "Deposit", "copy").WillImport);
            Assert.Contains("second copy", Row(r, "Deposit", "copy").Note);
            Assert.Contains("Paid invoice 2.", Row(r, "Deposit", "both").Note);
            Assert.Contains("Paid invoice 3.", Row(r, "Deposit", "both").Note);
            Assert.Contains("Bank Fees, which you chose to leave out", Row(r, "Deposit", "both").Note);
            Assert.True(Row(r, "Deposit", "over").NeedsLook);
            Assert.Contains("150.00 isn't included", Row(r, "Deposit", "over").Note);
            // Cash-basis income: everything but the last invoice, each dollar once.
            if (apply) Assert.Equal(2150m, r.Years.Single().Profit);
        }
        await VerifyAsync(b);

        // The extra 150.00 doesn't become credit, and only Acme's last invoice is still owed.
        Assert.Equal(75m, (await b.BalancesAsync("2026-01-01", false))["Accounts Receivable"]);
        await using var db = b.Open();
        var paid = await db.Applications.GroupBy(a => a.InvoiceId).Select(g => new { g.Key, Cents = g.Sum(a => a.Cents) }).ToListAsync();
        Assert.Equal(["5"], (await db.Sales.Include(s => s.Transaction).Where(s => s.Transaction.Type == TransactionType.Invoice).ToListAsync()).Where(s => s.TotalCents != (paid.SingleOrDefault(p => p.Key == s.Id)?.Cents ?? 0)).Select(s => s.Transaction.Number));
    }

    [Fact]
    public async Task Deposits_like_that_come_in_once_and_keep_their_other_lines_when_asked()
    {
        await using var b = await TestBooks.CreateAsync();
        HistorySection[] all = [HistorySection.Sales, HistorySection.Expenses, HistorySection.Other];
        Assert.Equal(2140m, (await RunAsync(b, Deposits, true, all, [])).Years.Single().Profit);
        var again = await RunAsync(b, Deposits, false, all, []);
        Assert.All(again.Rows, r => Assert.False(r.WillImport));
        Assert.Contains("second copy", Row(again, "Deposit", "copy").Note);
        Assert.Equal("Already imported.", Row(again, "Deposit", "both").Note);
        Assert.Equal("Already imported.", Row(again, "Deposit", "over").Note);
        await VerifyAsync(b);
    }

    [Fact]
    public async Task Payroll_taxes_are_left_out_and_odd_card_accounts_are_asked_about()
    {
        await using var b = await TestBooks.CreateAsync();
        var r = await RunAsync(b,
            """
            "","Trans #","Type","Date","Num","Adj","Name","Memo","Account","Debit","Credit"
            "","1","Check","03/05/2025","1","","IRS","","Checking","","400.00"
            "","","","","","","IRS","","Payroll Liabilities:Federal Taxes","400.00",""
            "","2","Check","03/06/2025","2","","Insurer","","Checking","","90.00"
            "","","","","","","Insurer","","Insurance:Professional Liability","90.00",""
            "","3","Check","03/07/2025","3","","Visa","","Checking","","70.00"
            "","","","","","","Visa","","Credit Card Payments","70.00",""
            """, false, choices: []);
        HistoryChoice Of(string name) => r.Accounts.Single(a => a.Name.EndsWith(name, StringComparison.Ordinal)).Choice;
        Assert.True(Of("Federal Taxes").Leave);
        Assert.Equal(AccountType.Expense, Of("Professional Liability").NewType);
        Assert.Equal((false, null, null), (Of("Credit Card Payments").Leave, Of("Credit Card Payments").NewType, Of("Credit Card Payments").AccountId));
    }
}
