using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;
using static SmartLedger.Tests.MadePortable;

namespace SmartLedger.Tests;

/// <summary>Reading a QuickBooks portable file, always for an invented company.  These books begin January 1, 2026.</summary>
public class PortableTests
{
    private static readonly HistorySection[] All = [HistorySection.Sales, HistorySection.Expenses, HistorySection.Other];

    private sealed class Made
    {
        public readonly MadePortable File = new();
        public readonly string Checking, Visa, Owed, Payable, Drawer, Stock, Loan, Revenue, Travel, Postage, Interest, Acme, Website, Beta, Landlord, Printer, First;

        public Made()
        {
            var f = File;
            (Checking, Visa, Owed, Payable, Drawer) = (f.Account("Main Checking", Bank), f.Account("Visa 4111 1111 1111 1111", Card), f.Account("Accounts Receivable", Receivable, special: "2"), f.Account("Accounts Payable", MadePortable.Payable, special: "3"), f.Account("Undeposited Funds", OtherAsset, special: "5"));
            (Stock, Loan, Revenue, Travel) = (f.Account("Common Stock", Equity), f.Account("Bank Loan", MadePortable.Loan), f.Account("Consulting Revenue", Income, number: "4005"), f.Account("Travel", Cost));
            f.Account("Retained Earnings", Equity, special: "8");
            (Postage, Interest) = (f.Account("Postage", Cost, parent: f.Account("Office", Cost)), f.Account("Interest Expense", "14"));
            f.Row("abmc_terms", "1", "Net 15", "15", "0");
            Acme = f.Customer("Acme", terms: "1");
            (Website, Beta) = (f.Customer("Website", Acme), f.Customer("Beta Café, \"Ltd\" \\ O'Neil"));
            f.Customer("Gone", hidden: true);
            (Landlord, Printer) = (f.Vendor("Landlord LLC", is1099: true), f.Vendor("Printer"));
            f.Row("abmc_contacts", "1", Acme, "2020-01-01", "Old Name", "", "", "", "old@example.com", "", "", "", "", "", "", "", "");
            f.Row("abmc_contacts", "2", Acme, null, "Acme Inc.", "Ann", "Lee", "", "ann@example.com", "Acme Inc.", "1 Main St", "Austin, TX 78701", "", "", "Austin", "TX", "78701");
            f.Row("abmc_contacts_info", "1", "555-0100", "1", Acme, "0");
            var item = $"{9001}";
            f.Row("abmc_item_user", item, "Strategy", null, "0", Revenue, "125", "Strategy work", "0");
            f.Row("abmc_item_user", "9002", "Subtotal", null, "6", null, "0", "", "0");

            f.Add(8, "2024-01-02", "1", "", new(Checking, 10000) { Cleared = "2" }, new(Stock, -10000));
            First = f.AddDue(4, "2024-11-15", "1001", Acme, "2024-11-30", new(Owed, 1000) { Customer = Acme }, new(Revenue, -1000) { Customer = Acme, Quantity = "-8", Price = "125", Item = item });
            var second = f.AddDue(4, "2024-12-01", "1002", Acme, "2024-12-16", new(Owed, 1000) { Customer = Acme }, new(Revenue, -1000) { Customer = Acme, Memo = "Second, the one that was paid\nin full" });
            var paid = f.Add(7, "2025-01-10", "5512", Acme, new(Drawer, 1000) { Customer = Acme }, new(Owed, -1000) { Customer = Acme });
            f.Link(paid, second, 1000);
            var put = f.Add(2, "2025-01-12", "", "", new(Checking, 1000) { Cleared = "3" }, new(Drawer, -1000));
            f.Link(paid, put, 1000, "9");
            f.AddDue(4, "2025-06-01", "1003", Website, "2025-06-16", new(Owed, 325.83m) { Customer = Website }, new(Revenue, -325.83m) { Customer = Website, Quantity = "-2.5", Price = "130.33", Memo = "Design" });
            f.Add(3, "2025-03-05", "201", Landlord, new(Checking, -900) { Cleared = "2" }, new(Travel, 900));
            f.Add(1, "2025-04-01", "", Landlord, new(Visa, -59.99m), new(Travel, 59.99m));
            f.Add(3, "2025-05-01", "203", "", new(Checking, -500) { Cleared = "2" }, new(Loan, 455), new(Interest, 45));
            var bill = f.Add(9, "2024-12-20", "P-1", Printer, new(Payable, -90), new(Postage, 90));
            f.Link(f.Add(14, "2025-01-20", "204", Printer, new(Checking, -90) { Cleared = "2" }, new(Payable, 90)), bill, 90, "3");
            var last = f.AddDue(4, "2025-12-01", "1004", Beta, "2025-12-31", new(Owed, 200) { Customer = Beta }, new(Revenue, -200) { Customer = Beta });
            var late = f.Add(7, "2025-12-28", "77", Beta, new(Drawer, 200) { Customer = Beta }, new(Owed, -200) { Customer = Beta });
            f.Link(late, last, 200);
            f.Link(late, f.Add(2, "2026-01-03", "", "", new(Checking, 200), new(Drawer, -200)), 200, "9");
            f.Add(3, "2025-12-02", "205", Landlord, new(Checking, -10) { Cleared = "2" }, new(Travel, 10));
            f.Add(3, "2025-12-29", "206", Landlord, new(Checking, -75), new(Travel, 75));
        }
    }

    private static QuickBooksService Importer(LedgerDb db, OldCompanyStore files) { var ledger = new LedgerService(db); return new(db, ledger, new(db, ledger), new(db, ledger), new(db, ledger), files); }
    private static async Task<HistoryResult> ImportAsync(TestBooks b, MadePortable file, HistorySection[]? sections = null, bool apply = true)
    {
        var files = new OldCompanyStore();
        await using var db = b.Open();
        return await Importer(db, files).RunAsync(new("made.qbm", "", null, sections ?? All, [], apply, FileId: files.Add("made.qbm", OldCompany.Read(file.Bytes()))), "t");
    }
    private static async Task VerifyAsync(TestBooks b) { await using var db = b.Open(); var v = await new ReportService(db).VerifyAsync(); Assert.True(v.Passed, string.Join("  ", v.Checks.Where(c => !c.Passed).Select(c => c.Name))); }

    [Theory]
    [InlineData(512)]
    [InlineData(4096)]
    public void Everything_in_the_file_is_read(int sectorSize)
    {
        var c = OldCompany.Read(new Made().File.Bytes(sectorSize));

        Assert.Equal(13, c.Accounts.Count);
        Assert.Equal(("Office:Postage", AccountType.Expense, 9000L), c.Accounts.Where(a => a.Name.EndsWith("Postage", StringComparison.Ordinal)).Select(a => (a.Name, a.Type, a.Cents)).Single());
        Assert.Equal(("4005", AccountType.Income, -252583L), c.Accounts.Where(a => a.Name == "Consulting Revenue").Select(a => (a.Number, a.Type, a.Cents)).Single());
        Assert.Equal(SystemRole.UndepositedFunds, c.Accounts.Single(a => a.Name == "Undeposited Funds").Role);
        Assert.Equal(["Acme", "Acme:Website", "Beta Café, \"Ltd\" \\ O'Neil", "Gone"], c.Customers.Select(p => p.Name));
        var acme = c.Customers[0];
        Assert.Equal(("Acme Inc.", "Ann Lee", "ann@example.com", "555-0100", "1 Main St\nAustin, TX 78701", "Net 15", 15), (acme.Company, acme.Contact, acme.Email, acme.Phone, acme.Address, acme.Terms, acme.DueDays));
        Assert.True(c.Customers[3].IsHidden);
        Assert.Equal([("Landlord LLC", true), ("Printer", false)], c.Vendors.Select(v => (v.Name, v.Is1099)));
        Assert.Equal(("Strategy", 125m, "Consulting Revenue"), c.Services.Select(s => (s.Name, s.Rate, s.Account)).Single());

        var first = c.Entries.Single(e => e.Number == "1001");
        Assert.Equal(("Invoice", new DateOnly(2024, 11, 15), new DateOnly(2024, 11, 30), "Acme"), (first.Type, first.Date, first.Due, first.Name));
        Assert.Equal(["Accounts Receivable", "Consulting Revenue"], first.Lines.Select(l => l.Account));
        Assert.Equal((8m, 125m, "Strategy"), (first.Lines[1].Quantity, first.Lines[1].Rate, first.Lines[1].Memo));
        Assert.Equal((2.5m, 130.33m), c.Entries.Where(e => e.Number == "1003").Select(e => (e.Lines[1].Quantity, e.Lines[1].Rate)).Single());
        Assert.Equal("Second, the one that was paid\nin full", c.Entries.Single(e => e.Number == "1002").Lines[1].Memo);
        Assert.Equal(3, c.Links!.Count);
        Assert.Equal(2, c.Deposited.Count);
    }

    [Fact]
    public void Card_numbers_and_tax_ids_never_come_out_of_the_file()
    {
        var everything = JsonSerializer.Serialize(OldCompany.Read(new Made().File.Bytes()));

        Assert.Contains("Visa card ending 1111", everything);
        Assert.DoesNotContain("4111", everything);
        Assert.DoesNotContain("12-3456789", everything);
    }

    [Fact]
    public void A_file_that_does_not_add_up_is_refused()
    {
        static string Refused(Action<Made> change) { var m = new Made(); change(m); return Assert.Throws<LedgerException>(() => OldCompany.Read(m.File.Bytes())).Message; }

        // One cent off what QuickBooks has.
        Assert.Contains("Main Checking", Refused(m => m.File.Wrong[m.Checking] = 9625.01m));
        Assert.Contains("doesn't balance", Refused(m => m.File.Add(3, "2025-02-01", "9", "", new(m.Checking, -5), new(m.Travel, 4.99m))));
        Assert.Contains("isn't listed", Refused(m => m.File.Add(3, "2025-02-01", "9", "", new(m.Checking, -5), new("999999", 5))));
        Assert.Contains("currency", Refused(m => { m.File.Rate = "1.31"; m.File.Add(3, "2025-02-01", "9", "", new(m.Checking, -5), new(m.Travel, 5)); }));
        Assert.Contains("whole cents", Refused(m => m.File.Add(3, "2025-02-01", "9", "", new(m.Checking, -5.001m), new(m.Travel, 5.001m))));
        Assert.Contains("doesn't list", Refused(m => m.File.Encoding1252 = "utf-16"));
        Assert.Contains("differently", Refused(m => m.File.Drop("abmc_vendor_user")));
        Assert.Contains("kind of account", Refused(m => m.File.Account("Mystery", "42")));
        Assert.Contains("isn't a QuickBooks portable", Assert.Throws<LedgerException>(() => OldCompany.Read(Encoding.ASCII.GetBytes(new string('x', 5000)))).Message);
        Assert.Contains("isn't a QuickBooks portable", Assert.Throws<LedgerException>(() => OldCompany.Read([])).Message);
    }

    [Fact]
    public void A_damaged_file_is_refused_or_read_right_and_never_hangs()
    {
        var whole = new Made().File.Bytes();
        var right = JsonSerializer.Serialize(OldCompany.Read(whole));
        var (random, refused) = (new Random(7), 0);
        for (var i = 0; i < 300; i++)
        {
            var bytes = (byte[])whole.Clone();
            if (i % 3 == 0) bytes = bytes[..random.Next(bytes.Length)];
            // Half of them in the header and the map, where a bad number could send the reader in circles.
            else for (var n = 0; n < 4; n++) bytes[i % 3 == 1 ? random.Next(bytes.Length) : n % 2 == 0 ? random.Next(512) : bytes.Length - 1 - random.Next(1024)] = (byte)random.Next(256);
            try { Assert.Equal(right, JsonSerializer.Serialize(OldCompany.Read(bytes))); }
            catch (LedgerException) { refused++; }
        }
        Assert.InRange(refused, 150, 300);
    }

    [Fact]
    public void Estimates_memorized_and_unposted_lines_change_nothing()
    {
        var m = new Made();
        void Line(string table, string noPost, string memorized) => m.File.Row($"{table}_lineitem", "1", "77777", m.Revenue, "-500", "2025-02-01", "4", "1", "0", noPost, memorized, m.Acme, null, "", "", "", "0", "");
        Line("abmc_estimate", "0", "0"); Line("abmc_invoice", "1", "0"); Line("abmc_invoice", "0", "1");

        Assert.Equal(OldCompany.Read(new Made().File.Bytes()).Entries.Count, OldCompany.Read(m.File.Bytes()).Entries.Count);
    }

    [Fact]
    public async Task Each_payment_goes_to_the_invoice_QuickBooks_says_it_paid()
    {
        await using var b = await TestBooks.CreateAsync();

        var r = await ImportAsync(b, new Made().File);

        Assert.True(r.Applied);
        Assert.DoesNotContain(r.Accounts, a => a.NeedsChoice);
        Assert.Contains(r.Accounts, a => a.Name == "Bank Loan" && a.Choice.Leave);
        Assert.All(r.Owed, o => Assert.Equal(o.OldBooks, o.Here));
        await using var db = b.Open();
        var left = await db.Sales.Where(s => s.Transaction.Type == TransactionType.Invoice).Select(s => new { s.Transaction.Number, Left = s.TotalCents - db.Applications.Where(a => a.InvoiceId == s.Id).Sum(a => a.Cents), s.DueDate }).ToDictionaryAsync(s => s.Number);
        // Both are $1,000, so a report would have given the payment to the older one.
        Assert.Equal((100000, 0, 32583, 0), (left["1001"].Left, left["1002"].Left, left["1003"].Left, left["1004"].Left));
        Assert.Equal(new DateOnly(2024, 11, 30), left["1001"].DueDate);
        var lines = await db.Sales.Where(s => s.Transaction.Number == "1001" || s.Transaction.Number == "1003").OrderBy(s => s.Transaction.Number).SelectMany(s => s.Lines).Select(l => new { l.QuantityE4, l.RateE4, l.Description }).ToListAsync();
        Assert.Equal([(80000L, 1250000L, "Strategy"), (25000L, 1303300L, "Design")], lines.Select(l => (l.QuantityE4, l.RateE4, l.Description)));
        var acme = await db.Customers.Include(c => c.Term).SingleAsync(c => c.Name == "Acme");
        Assert.Equal(("ann@example.com", "1 Main St\nAustin, TX 78701", 15), (acme.Email, acme.BillingAddress, acme.Term!.DueDays));
        Assert.True((await db.Vendors.SingleAsync(v => v.Name == "Landlord LLC")).Is1099);
        Assert.Equal((AccountType.Income, "4005"), await db.Accounts.Where(a => a.Name == "Consulting Revenue").Select(a => new ValueTuple<AccountType, string>(a.Type, a.Number)).SingleAsync());
        await VerifyAsync(b);
    }

    [Fact]
    public async Task Each_year_is_compared_with_QuickBooks_to_the_cent()
    {
        await using var b = await TestBooks.CreateAsync();

        var r = await ImportAsync(b, new Made().File);

        // The bill is from 2024 but was paid in 2025, and costs count when they're paid here.
        Assert.Equal([(2024, 1910m, 2000m), (2025, -564.16m, -654.16m)], r.Compare.Select(y => (y.From.Year, y.QuickBooks, y.Here)));
        Assert.Equal(new HistoryDifference("Postage", -90m, 0m), r.Compare[0].Differences.Single());
        Assert.Equal(new HistoryDifference("Postage", 0m, -90m), r.Compare[1].Differences.Single());
    }

    [Fact]
    public async Task An_unused_payment_comes_before_a_deposit_that_repeats_it()
    {
        await using var b = await TestBooks.CreateAsync();
        var m = new Made();
        // The same $325.83 twice: received but never used on the invoice, and then again on the deposit.
        m.File.Add(7, "2025-07-01", "88", m.Website, new(m.Drawer, 325.83m) { Customer = m.Website }, new(m.Owed, -325.83m) { Customer = m.Website });
        m.File.Add(2, "2025-07-03", "", "", new(m.Checking, 325.83m), new(m.Owed, -325.83m) { Customer = m.Website });

        var r = await ImportAsync(b, m.File);

        Assert.Equal(1000m, r.Owed.Single(o => o.Customer == "Acme").Here);
        Assert.Contains("second copy", r.Rows.Single(x => x.Type == "Deposit" && x.Date == new DateOnly(2025, 7, 3)).Note);
        await VerifyAsync(b);
    }

    [Fact]
    public async Task An_unused_payment_still_comes_first_when_the_deposit_is_months_later()
    {
        await using var b = await TestBooks.CreateAsync();
        var m = new Made();
        m.File.Add(7, "2025-07-01", "88", m.Website, new(m.Drawer, 325.83m) { Customer = m.Website }, new(m.Owed, -325.83m) { Customer = m.Website });
        m.File.Add(2, "2025-10-15", "", "", new(m.Checking, 325.83m), new(m.Owed, -325.83m) { Customer = m.Website });

        await ImportAsync(b, m.File);

        await using var db = b.Open();
        Assert.Equal(("88", new DateOnly(2025, 7, 1)), await db.Applications.Where(a => a.Invoice!.Transaction.Number == "1003").Select(a => new ValueTuple<string, DateOnly>(a.Source.Number, a.Date)).SingleAsync());
        await VerifyAsync(b);
    }

    [Fact]
    public void A_link_never_uses_more_than_is_left_on_either_side()
    {
        var (small, large) = (new Owed("i1", "Acme", "", new(2025, 1, 1), "1", 6000), new Owed("i2", "Acme", "", new(2025, 1, 1), "2", 90000));
        var paid = new Paid("p", "Acme", "", new(2025, 2, 1), "", 10000);

        var parts = OldBooks.Match(new Dictionary<string, Owed> { ["i1"] = small, ["i2"] = large }, [paid], new OldLink[] { new("p", "i1", 99999), new("p", "i2", 99999) }.ToLookup(l => l.PaidKey));

        Assert.Equal([6000L, 4000], parts.Select(p => p.Cents));
        Assert.Equal((0L, 86000, 0), (small.Left, large.Left, paid.Left));
    }

    [Fact]
    public void A_quantity_that_does_not_come_to_the_amount_is_left_out()
    {
        var m = new Made();
        m.File.Add(4, "2025-08-01", "1005", m.Acme, new(m.Owed, 50) { Customer = m.Acme }, new(m.Revenue, -50) { Customer = m.Acme, Quantity = "-10", Price = "50" });

        Assert.Contains(OldCompany.Read(m.File.Bytes()).Entries.Single(e => e.Number == "1005").Lines, l => l is { Cents: -5000, Quantity: null, Rate: null });
    }

    [Fact]
    public async Task A_file_that_points_back_at_itself_is_refused_quickly()
    {
        var bytes = new Made().File.Bytes();
        // The map of sectors comes last.  Make the first sector follow itself.
        var map = (int)(1 + BitConverter.ToUInt32(bytes, 76)) * 512;
        BitConverter.GetBytes(0u).CopyTo(bytes, map);

        await Assert.ThrowsAsync<LedgerException>(() => Task.Run(() => OldCompany.Read(bytes)).WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_payment_QuickBooks_never_used_stays_as_credit()
    {
        await using var b = await TestBooks.CreateAsync();
        var m = new Made();
        m.File.Add(7, "2025-07-01", "88", m.Acme, new(m.Drawer, 50) { Customer = m.Acme }, new(m.Owed, -50) { Customer = m.Acme });

        var r = await ImportAsync(b, m.File);

        Assert.Contains("wasn't used on an invoice in QuickBooks", r.Rows.Single(x => x.Number == "88").Note);
        Assert.Equal((1275.83m, 1275.83m), r.Owed.Where(o => o.Customer == "Acme").Select(o => (o.OldBooks, o.Here)).Single());
        await using var db = b.Open();
        Assert.Empty(await db.Applications.Where(a => a.Source.Number == "88").ToListAsync());
    }

    [Fact]
    public async Task A_cost_passed_on_to_a_customer_counts_as_income_here()
    {
        await using var b = await TestBooks.CreateAsync();
        var m = new Made();
        m.File.Add(4, "2025-08-01", "1005", m.Beta, new(m.Owed, 40) { Customer = m.Beta }, new(m.Travel, -40) { Customer = m.Beta, Memo = "Flight" });

        var r = await ImportAsync(b, m.File);

        Assert.Equal(b.Id("Reimbursed Expense Income"), r.Accounts.Single(a => a.Name == "Travel" && a.Use == HistoryUse.Sales).Choice.AccountId);
        Assert.Equal(-90m, r.Compare[1].Here - r.Compare[1].QuickBooks);
    }

    [Fact]
    public async Task What_you_leave_out_shows_as_a_difference()
    {
        await using var b = await TestBooks.CreateAsync();

        var r = await ImportAsync(b, new Made().File, [HistorySection.Sales]);

        Assert.Equal(525.83m, r.Compare[1].Here);
        Assert.Equal(["Travel", "Interest Expense"], r.Compare[1].Differences.Select(d => d.Account));
    }

    [Fact]
    public async Task The_same_file_again_adds_nothing_and_a_report_is_refused()
    {
        await using var b = await TestBooks.CreateAsync();
        await ImportAsync(b, new Made().File);

        Assert.Equal(0, (await ImportAsync(b, new Made().File, apply: false)).Importing);
        await using var db = b.Open();
        const string Report = "Trans #,Type,Date,Num,Name,Memo,Account,Debit,Credit\n1,Invoice,11/15/2024,1001,Acme,,Accounts Receivable,1000.00,\n,,,,Acme,,Consulting Revenue,,1000.00\n";
        Assert.Contains("come in twice", (await Assert.ThrowsAsync<LedgerException>(() => Importer(db, new()).RunAsync(new("j.csv", Report, null, All, []), "t"))).Message);
    }

    [Fact]
    public async Task A_portable_file_is_refused_after_a_report()
    {
        await using var b = await TestBooks.CreateAsync();
        const string Report = "Trans #,Type,Date,Num,Name,Memo,Account,Debit,Credit\n1,Invoice,11/15/2024,1001,Acme,,Accounts Receivable,1000.00,\n,,,,Acme,,Consulting Revenue,,1000.00\n";
        await using (var db = b.Open()) await Importer(db, new()).RunAsync(new("j.csv", Report, null, All, [], true), "t");

        Assert.Contains("come in twice", (await Assert.ThrowsAsync<LedgerException>(() => ImportAsync(b, new Made().File))).Message);
    }

    [Fact]
    public async Task Lists_come_in_once_with_their_details()
    {
        await using var b = await TestBooks.CreateAsync();
        var files = new OldCompanyStore();
        var id = files.Add("made.qbm", OldCompany.Read(new Made().File.Bytes()));
        PortableService Service(LedgerDb db) => new(db, new(db), files);
        await using (var db = b.Open())
        {
            Assert.Equal([2, 2, 1], (await Service(db).InfoAsync(id)).Lists.Select(l => l.New.Count));
            Assert.Equal(1, (await Service(db).InfoAsync(id)).Lists[0].Inactive);
        }
        for (var i = 0; i < 2; i++) await using (var db = b.Open()) await Service(db).AddListsAsync(id, new([ImportKind.Customers, ImportKind.Vendors, ImportKind.Services]), "t");

        await using var after = b.Open();
        Assert.Equal(["Acme", "Beta Café, \"Ltd\" \\ O'Neil"], await after.Customers.OrderBy(c => c.Name).Select(c => c.Name).ToListAsync());
        Assert.Equal(2, await after.Vendors.CountAsync());
        var service = await after.Services.Include(s => s.IncomeAccount).SingleAsync();
        Assert.Equal(("Strategy", 1250000L, "Consulting Revenue", AccountType.Income), (service.Name, service.RateE4, service.IncomeAccount.Name, service.IncomeAccount.Type));
        Assert.All((await Service(after).InfoAsync(id)).Lists, l => Assert.Empty(l.New));
    }

    [Fact]
    public async Task Starting_balances_match_the_cash_basis_balance_sheet()
    {
        await using var b = await TestBooks.CreateAsync();
        var files = new OldCompanyStore();
        var id = files.Add("made.qbm", OldCompany.Read(new Made().File.Bytes()));
        PortableBalances made;
        await using (var db = b.Open()) Assert.Null((await new PortableService(db, new(db), files).BalancesAsync(id, new([]), "t")).Fill);
        await using (var db = b.Open()) made = await new PortableService(db, new(db), files).BalancesAsync(id, new([], true), "t");

        // Common Stock is here already.  The others are added.
        Assert.Equal([("Main Checking", 9425m), ("Visa card ending 1111", 59.99m), ("Bank Loan", -455m), ("Common Stock", 10000m)], made.Accounts.Select(a => (a.Name, a.Amount)));
        Assert.Equal([(new DateOnly(2025, 12, 28), 200m), (new DateOnly(2025, 12, 29), -75m)], made.Fill!.Items.Select(i => (i.Date, i.Amount)));
        Assert.Contains(made.Notes, n => n.Contains("$200.00 was on its way", StringComparison.Ordinal));
        Assert.Contains(made.Notes, n => n.Contains("Customers owed you $1,325.83", StringComparison.Ordinal));
        await using (var db = b.Open()) { var ledger = new LedgerService(db); await new StartingService(db, ledger, new(db, ledger)).SaveAsync(made.Fill, "t"); }
        await ImportAsync(b, new Made().File);

        await using var after = b.Open();
        var started = new LedgerService(after);
        Assert.Equal(0m, (await new StartingService(after, started, new(after, started)).GetAsync()).Difference);
        var sheet = (await new ReportService(after).CreateAsync(ReportKind.BalanceSheet, new(new(2025, 12, 31), null, true))).Rows;
        decimal? On(string name) => sheet.Single(r => r.Texts[0] == name).Values[^1];
        // Money in the bank by hand: 10,000 + 1,000 + 200 on its way, less 900, 500, 90, 10, and 75.
        Assert.Equal((9625m, 59.99m, 9625m), (On("Main Checking"), On("Visa card ending 1111"), On("Total assets")));
        await VerifyAsync(b);
    }

    [Fact]
    public async Task Old_undeposited_money_is_left_out_and_explained()
    {
        await using var b = await TestBooks.CreateAsync();
        var m = new Made();
        var savings = m.File.Account("Savings Two", Bank);
        for (var i = 1; i <= 5; i++) m.File.Add(2, $"2025-0{i}-28", "", "", new(savings, 1), new(m.Interest, -1));
        m.File.Add(7, "2023-02-01", "1", m.Acme, new(m.Drawer, 400) { Customer = m.Acme }, new(m.Owed, -400) { Customer = m.Acme });
        var files = new OldCompanyStore();
        var id = files.Add("made.qbm", OldCompany.Read(m.File.Bytes()));
        await using var db = b.Open();

        var made = await new PortableService(db, new(db), files).BalancesAsync(id, new([new("Bank Loan", Leave: true)], true), "t");

        Assert.Contains(made.Notes, n => n.Contains("Undeposited Funds had $400.00 more", StringComparison.Ordinal));
        // Savings has more deposits, but they're all interest.
        Assert.Contains(made.Notes, n => n.Contains("added to Main Checking", StringComparison.Ordinal));
        Assert.Equal(200m, made.Fill!.Items.Where(i => i.Amount > 0).Sum(i => i.Amount));
        Assert.Equal(9625m + 5m - 59.99m - 10000m, made.RetainedEarnings);
        Assert.Equal(made.RetainedEarnings, made.Fill.Balances.Single(x => x.AccountId == b.Id("Retained Earnings")).Amount);
    }

    [Fact]
    public async Task A_file_that_stops_too_early_gives_no_balances()
    {
        await using var b = await TestBooks.CreateAsync();
        await using var db = b.Open();
        (await db.Company.SingleAsync()).BooksBegin = new(2028, 1, 1);
        await db.SaveChangesAsync();
        var files = new OldCompanyStore();
        var id = files.Add("made.qbm", OldCompany.Read(new Made().File.Bytes()));

        Assert.Contains("stops on January 3, 2026", (await Assert.ThrowsAsync<LedgerException>(() => new PortableService(db, new(db), files).BalancesAsync(id, new([]), "t"))).Message);
    }

    [Fact]
    public void Likely_mistakes_are_found_and_a_clean_company_has_none()
    {
        static IReadOnlyList<OldConcern> Find(Made m) => OldConcerns.Find(OldCompany.Read(m.File.Bytes()), new(2025, 12, 31));
        // The one unpaid invoice is more than a year late, and nothing else is wrong.
        Assert.Equal(["Invoices unpaid for more than a year"], Find(new()).Select(c => c.Title));
        Assert.Equal(100000, Find(new()).Single().Cents);

        var m = new Made();
        var (opening, lost, hardware) = (m.File.Account("Opening Balance Equity", Equity, special: "1"), m.File.Account("Uncategorized Expenses", Cost, special: "7"), m.File.Account("Hardware", Cost));
        m.File.Add(2, "2025-01-20", "", "", new(m.Checking, 1000), new(m.Owed, -1000) { Customer = m.Acme });
        m.File.Add(7, "2023-02-01", "1", m.Beta, new(m.Drawer, 400) { Customer = m.Beta }, new(m.Owed, -400) { Customer = m.Beta });
        m.File.Add(3, "2025-03-05", "201", m.Landlord, new(m.Checking, -900), new(m.Travel, 900));
        m.File.Add(8, "2024-01-02", "2", "", new(m.Checking, 7), new(opening, -7));
        m.File.Add(3, "2025-02-02", "3", "", new(m.Checking, -6), new(lost, 6));
        m.File.Add(8, "2025-02-03", "4", "", new(m.Checking, 5), new(hardware, -5));
        var found = Find(m).ToDictionary(c => c.Title, c => (c.Count, c.Cents));

        Assert.Equal((1, 100000L), found["Customer money that's probably in the books twice"]);
        Assert.Equal((1, 40000L), found["Payments that were never deposited"]);
        Assert.Equal((1, 40000L), found["Customers who look as if they overpaid"]);
        Assert.Equal((1, 90000L), found["Entries that look the same"]);
        Assert.Equal((1, 700L), found["Opening Balance Equity isn't zero"]);
        Assert.Equal((1, 600L), found["Income or costs without a category"]);
        Assert.Equal((1, 500L), found["Cost accounts with more in than out"]);
        // 1,000 in, 900 out, 7 in, 6 out, and 5 in.
        Assert.Equal((5, 10600L), found["Old transactions the bank never saw"]);
        Assert.DoesNotContain("Bank accounts below zero", found.Keys);
    }

    [Fact]
    public void An_open_file_is_forgotten_after_two_hours()
    {
        var clock = new Clock();
        var files = new OldCompanyStore(clock);
        var company = OldCompany.Read(new Made().File.Bytes());
        var id = files.Add("a", company);
        clock.Now += TimeSpan.FromMinutes(110);
        Assert.Equal("a", files.Get(id).FileName);
        // Using it keeps it open.
        clock.Now += TimeSpan.FromMinutes(110);
        Assert.Equal("a", files.Get(id).FileName);
        clock.Now += TimeSpan.FromMinutes(121);
        Assert.Contains("Choose it again", Assert.Throws<LedgerException>(() => files.Get(id)).Message);

        // Opening a fourth drops the oldest.
        var ids = Enumerable.Range(0, 4).Select(i => { clock.Now += TimeSpan.FromMinutes(1); return files.Add($"{i}", company); }).ToList();
        Assert.Throws<LedgerException>(() => files.Get(ids[0]));
        Assert.Equal("1", files.Get(ids[1]).FileName);
    }

    private sealed class Clock : TimeProvider { public DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero); public override DateTimeOffset GetUtcNow() => Now; }
}
