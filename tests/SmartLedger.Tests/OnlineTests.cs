using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;
using SmartLedger.Server;

namespace SmartLedger.Tests;

/// <summary>Reading what QuickBooks Online exports, always for an invented company.  Every total here was worked out by hand.</summary>
public class OnlineTests
{
    private static readonly HistorySection[] All = [HistorySection.Sales, HistorySection.Expenses, HistorySection.Other];

    /// <summary>Excel files laid out the way QuickBooks Online lays them out.  These books begin January 1, 2026.</summary>
    private sealed class Made
    {
        public readonly Dictionary<string, List<object?[]>> Files = [];
        public List<object?[]> Journal => Files["Journal.xlsx"];
        public List<object?[]> Balance => Files["Balance Sheet.xlsx"];
        public List<object?[]> Profit => Files["Profit and Loss.xlsx"];
        public List<object?[]> Accounts => Files["Account List.xlsx"];

        public Made()
        {
            Files["Journal.xlsx"] = [["Made Up Co"], ["Journal"], ["All Dates"], [], [null, "Date", "Transaction Type", "Num", "Name", "Memo/Description", "Account", "Debit", "Credit"]];
            Add("01/02/2024", "Journal Entry", "1", "", ("Checking", 10000m), ("Owner's Investment", -10000m));
            Add("11/15/2024", "Invoice", "1001", "Acme", ("Accounts Receivable (A/R)", 1000m), ("Consulting", -1000m));
            Add("12/20/2024", "Bill", "P-1", "Printer", ("Accounts Payable (A/P)", -90m), ("Office:Postage", 90m));
            Add("01/10/2025", "Payment", "5512", "Acme", ("Undeposited Funds", 1000m), ("Accounts Receivable (A/R)", -1000m));
            Add("01/12/2025", "Deposit", "", "", ("Checking", 1000m), ("Undeposited Funds", -1000m));
            // The cost comes first here, which the reader has to put right.
            Add("01/20/2025", "Bill Payment (Check)", "204", "Printer", ("Accounts Payable (A/P)", 90m), ("Checking", -90m));
            Add("03/05/2025", "Expense", "", "Landlord", ("Checking", -900m), ("Rent", 900m));
            Add("04/01/2025", "Expense", "", "Landlord", ("Blue Card", -59.99m), ("Travel", 59.99m));
            Add("05/01/2025", "Credit Card Payment", "", "", ("Checking", -59.99m), ("Blue Card", 59.99m));
            Add("06/01/2025", "Invoice", "1003", "Acme:Website", ("Accounts Receivable (A/R)", 325.83m), ("Consulting", -300m), ("Department of Revenue Payable", -25.83m));
            Add("07/01/2025", "Refund", "9", "Acme", ("Checking", -50m), ("Consulting", 50m));
            Add("12/01/2025", "Invoice", "1004", "Beta", ("Accounts Receivable (A/R)", 200m), ("Consulting", -200m));
            Add("12/28/2025", "Payment", "77", "Beta", ("Undeposited Funds", 200m), ("Accounts Receivable (A/R)", -200m));
            Add("02/01/2026", "Expense", "", "Landlord", ("Checking", -10m), ("Travel", 10m));
            Files["Journal.xlsx"].Add(["TOTAL", null, null, null, null, null, null, 1m, 1m]);

            Files["Balance Sheet.xlsx"] =
            [
                ["Made Up Co"], ["Balance Sheet"], ["As of February 28, 2026"], [], [null, "Total"],
                ["ASSETS"], ["   Current Assets"], ["      Bank Accounts"], ["         Checking", 9890.01m], ["      Total Bank Accounts", 9890.01m],
                ["      Accounts Receivable"], ["         Accounts Receivable (A/R)", 325.83m], ["      Total Accounts Receivable", 325.83m],
                ["      Other Current Assets"], ["         Undeposited Funds", 200m], ["      Total Other Current Assets", 200m], ["   Total Current Assets", 10415.84m], ["TOTAL ASSETS", 10415.84m],
                ["LIABILITIES AND EQUITY"], ["   Liabilities"], ["      Current Liabilities"], ["         Other Current Liabilities"], ["            Department of Revenue Payable", 25.83m], ["         Total Other Current Liabilities", 25.83m], ["      Total Current Liabilities", 25.83m], ["   Total Liabilities", 25.83m],
                ["   Equity"], ["      Owner's Investment", 10000m], ["      Retained Earnings", 400.01m], ["      Net Income", -10m], ["   Total Equity", 10390.01m], ["TOTAL LIABILITIES AND EQUITY", 10415.84m],
                [], ["Saturday, February 28, 2026 10:00 AM GMT-05:00 - Accrual Basis"],
            ];
            Files["Profit and Loss.xlsx"] =
            [
                ["Made Up Co"], ["Profit and Loss"], ["January 1, 2024 - February 28, 2026"], [], [null, "Total"],
                ["Income"], ["   Consulting", 1450m], ["Total Income", 1450m], ["GROSS PROFIT", 1450m],
                ["Expenses"], ["   Office"], ["      Postage", 90m], ["   Total Office", 90m], ["   Rent", 900m], ["   Travel", 69.99m], ["Total Expenses", 1059.99m], ["NET OPERATING INCOME", 390.01m], ["NET INCOME", 390.01m],
                [], ["Saturday, February 28, 2026 10:00 AM GMT-05:00 - Accrual Basis"],
            ];
            Files["Account List.xlsx"] =
            [
                ["Made Up Co"], ["Account List"], [], [null, "Account #", "Full name", "Type", "Detail type", "Description", "Balance"],
                [null, "1000", "Checking", "Bank", "Checking", "", 9890.01m], [null, "", "Blue Card", "Credit Card", "Credit Card", "", 0m], [null, "", "Accounts Payable (A/P)", "Accounts payable (A/P)", "Accounts Payable (A/P)", "", 0m],
                [null, "", "Consulting", "Income", "Service/Fee Income", "", null],
            ];
            Files["Customers.xlsx"] =
            [
                ["Name", "Company name", "Street Address", "City", "State", "Country", "Zip", "Phone", "Email", "Attachments", "Open balance", "Notes"],
                ["Acme", "Acme Inc.", "1 Main St", "Austin", "TX", "USA", "78701", "(555) 555-0100", "ann@example.com", null, 325.83m, null], ["Beta", null, null, null, null, null, null, null, null, null, 0m, null], ["Gone (deleted)", null, null, null, null, null, null, null, null, null, 0m, null],
            ];
            Files["Vendors.xlsx"] =
            [
                ["Made Up Co"], ["Vendor Contact List"], [], [null, "Vendor", "Phone numbers", "Email", "Full name", "Address", "Account #"],
                [null, "Landlord", "Phone:(555) 555-0199", "rent@example.com", "Lee Land", "9 Oak Ave\nAustin, TX 78702", "77"], [null, "Printer", null, null, null, null, null], [], ["Saturday, February 28, 2026 10:00 AM GMT-05:00"],
            ];
        }

        public void Add(string date, string type, string number, string name, params (string Account, decimal Amount)[] lines)
        {
            for (var i = 0; i < lines.Length; i++) Journal.Add([null, i == 0 ? date : null, i == 0 ? type : null, i == 0 ? number : null, name, i == 0 ? "" : "Work", lines[i].Account, lines[i].Amount > 0 ? lines[i].Amount : null, lines[i].Amount < 0 ? -lines[i].Amount : null]);
            Journal.Add([null, null, null, null, null, null, null, lines.Where(l => l.Amount > 0).Sum(l => l.Amount), lines.Where(l => l.Amount > 0).Sum(l => l.Amount)]);
        }

        public void Set(List<object?[]> file, string name, object? amount) { var row = file.First(r => r.Any(c => c is string s && s.Trim() == name)); row[^1] = amount; }

        public static byte[] Book(List<object?[]> rows)
        {
            using var book = new XLWorkbook();
            var sheet = book.AddWorksheet("Sheet1");
            for (var r = 0; r < rows.Count; r++)
                for (var c = 0; c < rows[r].Length; c++)
                    if (rows[r][c] is decimal n) sheet.Cell(r + 1, c + 1).SetValue((double)n); else if (rows[r][c] is DateTime d) sheet.Cell(r + 1, c + 1).SetValue(d); else if (rows[r][c] is string s) sheet.Cell(r + 1, c + 1).SetValue(s);
            using var stream = new MemoryStream();
            book.SaveAs(stream);
            return stream.ToArray();
        }

        public byte[] Zip()
        {
            using var stream = new MemoryStream();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
                foreach (var (name, rows) in Files) { using var entry = zip.CreateEntry("Export/" + name).Open(); entry.Write(Book(rows)); }
            return stream.ToArray();
        }

        public OldCompany Read() => OnlineFiles.Read([("Made Up Co.zip", Zip())]);
        public string Refused() => Assert.Throws<LedgerException>(() => Read()).Message;
    }

    private static QuickBooksService Importer(LedgerDb db, OldCompanyStore files) { var ledger = new LedgerService(db); return new(db, ledger, new(db, ledger), new(db, ledger), new(db, ledger), files); }
    private static async Task<HistoryResult> ImportAsync(TestBooks b, OldCompany company)
    {
        var files = new OldCompanyStore();
        await using var db = b.Open();
        return await Importer(db, files).RunAsync(new("made.zip", "", null, All, [], true, FileId: files.Add("made.zip", company)), "t");
    }

    [Fact]
    public void Everything_in_the_files_is_read()
    {
        var c = new Made().Read();

        Assert.Equal(14, c.Entries.Count);
        Assert.All(c.Entries, e => Assert.Equal(0, e.Lines.Sum(l => l.Cents)));
        Assert.Equal(
            [("Checking", AccountType.Bank, 989001L, "1000"), ("Accounts Receivable (A/R)", AccountType.AccountsReceivable, 32583, ""), ("Undeposited Funds", AccountType.OtherCurrentAsset, 20000, ""), ("Blue Card", AccountType.CreditCard, 0, ""),
             ("Accounts Payable (A/P)", AccountType.AccountsPayable, 0, ""), ("Department of Revenue Payable", AccountType.CurrentLiability, -2583, ""), ("Owner's Investment", AccountType.Equity, -1000000, ""), ("Retained Earnings", AccountType.Equity, 0, ""),
             ("Consulting", AccountType.Income, -145000, ""), ("Office", AccountType.Expense, 0, ""), ("Office:Postage", AccountType.Expense, 9000, ""), ("Rent", AccountType.Expense, 90000, ""), ("Travel", AccountType.Expense, 6999, "")],
            c.Accounts.Select(a => (a.Name, a.Type, a.Cents, a.Number)));
        Assert.Equal((SystemRole.UndepositedFunds, SystemRole.RetainedEarnings), (c.Accounts.Single(a => a.Name == "Undeposited Funds").Role, c.Accounts.Single(a => a.Name == "Retained Earnings").Role));
        // The same words QuickBooks Desktop uses, with the bank or card first.
        Assert.Equal([("Check", "Checking"), ("Credit Card Charge", "Blue Card"), ("Check", "Checking")], c.Entries.Where(e => e.Name == "Landlord").Select(e => (e.Type, e.Lines[0].Account)));
        Assert.Equal(("Bill Pmt -Check", "Checking"), c.Entries.Where(e => e.Number == "204").Select(e => (e.Type, e.Lines[0].Account)).Single());
        Assert.Equal(new DateOnly(2025, 1, 12), c.Deposited[c.Entries.Single(e => e.Number == "5512").Key]);
        Assert.Single(c.Deposited);
        Assert.Equal(["The Journal matches the Balance Sheet for February 28, 2026, in every account.", "The Journal matches the Profit and Loss for January 1, 2024 to February 28, 2026, in every account."], c.Checks);
    }

    [Fact]
    public void Lists_bring_addresses_and_phones()
    {
        var c = new Made().Read();

        var acme = c.Customers.Single(p => p.Name == "Acme");
        Assert.Equal(("Acme Inc.", "ann@example.com", "(555) 555-0100", "1 Main St\nAustin, TX 78701"), (acme.Company, acme.Email, acme.Phone, acme.Address));
        Assert.True(c.Customers.Single(p => p.Name.StartsWith("Gone")).IsHidden);
        var landlord = c.Vendors.Single(p => p.Name == "Landlord");
        Assert.Equal(("Lee Land", "rent@example.com", "(555) 555-0199", "9 Oak Ave\nAustin, TX 78702"), (landlord.Contact, landlord.Email, landlord.Phone, landlord.Address));
        Assert.Equal(2, c.Vendors.Count);
    }

    [Fact]
    public void Lists_say_who_gets_a_1099_and_what_is_a_service()
    {
        var made = new Made();
        made.Files["Vendors.xlsx"] = [["Vendor", "Phone", "1099 Tracking"], ["Landlord", null, "Yes"], ["Printer", null, "No"], ["Airline", null, null]];
        made.Files["Products.xlsx"] = [["Product/Service Name", "Type", "Sales Price", "Income Account"], ["Planning", "Service", 150m, "Consulting"], ["Widget", "Inventory", 9m, "Consulting"], ["Starter set", "Bundle", 99m, "Consulting"]];

        var c = made.Read();

        Assert.Equal(["Landlord"], c.Vendors.Where(v => v.Is1099).Select(v => v.Name));
        Assert.Equal([("Planning", 150m, "Consulting")], c.Services.Select(s => (s.Name, s.Rate, s.Account)));
    }

    [Fact]
    public void A_deposit_goes_with_the_customer_it_names()
    {
        // Beta's payment of the same amount came first, and it's still waiting.
        var made = new Made();
        made.Add("01/05/2026", "Invoice", "1005", "Gamma", ("Accounts Receivable (A/R)", 200m), ("Consulting", -200m));
        made.Add("01/06/2026", "Payment", "88", "Gamma", ("Undeposited Funds", 200m), ("Accounts Receivable (A/R)", -200m));
        made.Add("01/15/2026", "Deposit", "", "Gamma", ("Checking", 200m), ("Undeposited Funds", -200m));
        // Using a credit on an invoice is a payment of nothing.
        made.Add("02/02/2026", "Payment", "", "Acme", ("Accounts Receivable (A/R)", 50m), ("Accounts Receivable (A/R)", -50m));
        made.Set(made.Balance, "Checking", 10090.01m);
        made.Set(made.Balance, "Net Income", 190m);
        made.Set(made.Profit, "Consulting", 1650m);

        var c = made.Read();

        Assert.Equal(17, c.Entries.Count);
        Assert.Equal(new DateOnly(2026, 1, 15), c.Deposited[c.Entries.Single(e => e.Number == "88").Key]);
        Assert.DoesNotContain(c.Entries.Single(e => e.Number == "77").Key, c.Deposited.Keys);
    }

    [Fact]
    public async Task History_comes_in_and_each_year_matches_to_the_cent()
    {
        await using var b = await TestBooks.CreateAsync();

        var r = await ImportAsync(b, new Made().Read());

        Assert.DoesNotContain(r.Accounts, a => a.NeedsChoice);
        Assert.All(r.Owed, o => Assert.Equal(o.OldBooks, o.Here));
        Assert.Equal(325.83m, r.Owed.Sum(o => o.Here));
        // 2024: 1,000 earned, 90 billed.  2025: 300 + 200 - 50 earned, 900 + 59.99 spent, and the 90 counts here when it was paid.
        Assert.Equal([(2024, 910m, 1000m), (2025, -509.99m, -599.99m)], r.Compare.Select(y => (y.From.Year, y.QuickBooks, y.Here)));
        Assert.Equal("Postage", Assert.Single(r.Compare[0].Differences).Account);
        await using var db = b.Open();
        Assert.Equal(2583, await db.Sales.Where(s => s.Transaction.Number == "1003").Select(s => s.TotalCents - s.Lines.Sum(l => l.Cents)).SingleAsync());
        var v = await new ReportService(db).VerifyAsync();
        Assert.True(v.Passed, string.Join("  ", v.Checks.Where(c => !c.Passed).Select(c => c.Name)));
    }

    [Fact]
    public async Task The_same_files_never_come_in_twice()
    {
        await using var b = await TestBooks.CreateAsync();
        await ImportAsync(b, new Made().Read());
        var before = await b.BalancesAsync("2026-12-31", false);

        // Nothing is left to bring in, except what's new since then.
        Assert.Contains("nothing to import", (await Assert.ThrowsAsync<LedgerException>(() => ImportAsync(b, new Made().Read()))).Message);

        Assert.Equal(before, await b.BalancesAsync("2026-12-31", false));
        await using var db = b.Open();
        const string csv = "Type,Date,Num,Name,Account,Debit,Credit\nInvoice,06/01/2024,9,Acme,Accounts Receivable,10,\n,,,,Consulting,,10\n";
        Assert.Contains("already imported history from QuickBooks Online", (await Assert.ThrowsAsync<LedgerException>(() => Importer(db, new()).RunAsync(new("r.csv", csv, null, All, []), "t"))).Message);
    }

    [Fact]
    public async Task Starting_balances_are_worked_out()
    {
        await using var b = await TestBooks.CreateAsync();
        await using var db = b.Open();
        var files = new OldCompanyStore();
        var service = new PortableService(db, new(db), files);
        var info = await service.OpenAsync("made.zip", new Made().Read());

        var r = await service.BalancesAsync(info.Id, new([]), "t");

        // Checking had 9,900.01 and the other 200 was on its way.  10,100.01 - 25.83 owed in tax - 10,000 put in = 74.18.
        Assert.Equal([("Checking", 9900.01m), ("Department of Revenue Payable", 25.83m), ("Owner's Investment", 10000m)], r.Accounts.Select(a => (a.Name, a.Amount)).Order());
        Assert.Equal(74.18m, r.RetainedEarnings);
        Assert.Contains(r.Notes, n => n.Contains("$200.00 was on its way to the bank"));
        Assert.Contains(r.Notes, n => n.Contains("doesn't export which checks"));
        Assert.Equal(1, info.Later);
        Assert.Equal(2, info.Checks.Count);
        Assert.Equal((2, 1), info.Lists.Where(l => l.Kind == ImportKind.Customers).Select(l => (l.New.Count, l.Inactive)).Single());
    }

    [Fact]
    public void Files_that_dont_agree_are_refused()
    {
        static string With(Action<Made> change) { var m = new Made(); change(m); return m.Refused(); }

        Assert.Contains("the Journal isn't one of them", With(m => m.Files.Remove("Journal.xlsx")));
        Assert.Contains("the Balance Sheet isn't one of them", With(m => m.Files.Remove("Balance Sheet.xlsx")));
        Assert.Contains("more than one Journal", With(m => m.Files["Journal (1).xlsx"] = m.Journal));
        Assert.Contains("starting with Checking: $9,890.01 in the Journal, and $9,890.00 there", With(m => m.Set(m.Balance, "Checking", 9890m)));
        Assert.Contains("starting with Rent: $900.00 in the Journal, and $0.00 there", With(m => { m.Profit.RemoveAll(r => r.Length > 0 && r[0] is "   Rent"); m.Accounts.Add([null, "", "Rent", "Expenses", "Rent", "", null]); }));
        Assert.Contains("profit and Retained Earnings: $390.01 in the Journal, and $391.01 there", With(m => m.Set(m.Balance, "Retained Earnings", 401.01m)));
        // Something in the books that the Journal leaves out, as when it doesn't cover all dates.
        Assert.Contains("doesn't agree with the Balance Sheet", With(m => m.Journal.RemoveRange(5, 3)));
        Assert.Contains("what kind of account Blue Card is", With(m => m.Accounts.RemoveAll(r => r.Length > 2 && r[2] is "Blue Card")));
        Assert.Contains("which dates the Balance Sheet covers", With(m => m.Balance[2] = ["Sometime"]));
        Assert.Contains("more than one column", With(m => { foreach (var (r, i) in m.Profit.Select((r, i) => (r, i)).ToList()) m.Profit[i] = i == 4 ? [null, "2024", "2025"] : r.Length > 1 ? [r[0], r[1], r[1]] : r; }));
        Assert.Contains("isn't clear", With(m => m.Journal[5][1] = "31/12/2024"));
        Assert.Contains("isn't clear", With(m => m.Journal[5][7] = 9999m));
        Assert.Contains("older Excel format", Assert.Throws<LedgerException>(() => OnlineFiles.Read([("a.xls", [1, 2, 3])])).Message);
        Assert.Contains("can't be opened", Assert.Throws<LedgerException>(() => OnlineFiles.Read([("a.zip", [1, 2, 3])])).Message);
    }

    [Fact]
    public void Cash_basis_reports_are_compared_as_far_as_they_can_be()
    {
        var m = new Made();
        m.Balance[^1] = ["Saturday, February 28, 2026 10:00 AM GMT-05:00 - Cash Basis"];
        m.Profit[^1] = ["Cash Basis  Saturday, February 28, 2026 10:00 AM GMT-05:00"];
        m.Set(m.Balance, "Accounts Receivable (A/R)", 0m);
        m.Set(m.Balance, "Retained Earnings", 74.18m);
        m.Set(m.Profit, "Consulting", 1150m);

        var checks = m.Read().Checks!;

        Assert.Contains("in every bank account, card, loan, and fixed asset", checks[0]);
        Assert.Contains("its totals weren't compared", checks[1]);
        m.Set(m.Balance, "Checking", 1m);
        Assert.Contains("Checking", m.Refused());
    }

    [Fact]
    public void Account_numbers_and_newer_layouts_are_read_the_same()
    {
        var m = new Made();
        // Newer reports use other headings, repeat them on every line, give real dates, and leave the parents out.
        m.Journal[4] = [null, "Transaction date", "Transaction type", "Num", "Name", "Line description", "Distribution account", "Debit", "Credit"];
        object?[] last = [];
        foreach (var r in m.Journal.Skip(5).Where(r => r.Length > 6 && r[6] is string))
        {
            if (r[1] is string) { r[1] = DateTime.Parse((string)r[1]!, System.Globalization.CultureInfo.GetCultureInfo("en-US")); last = r; } else (r[1], r[2], r[3]) = (last[1], last[2], last[3]);
            r[6] = r[6] switch { "Checking" => "1000 Checking", "Office:Postage" => "6010 Postage", "Rent" => "6020 Rent", "Travel" => "6030 Travel", "Consulting" => "4000 Consulting", "Undeposited Funds" => "1100 Undeposited Funds", "Blue Card" => "2000 Blue Card", var x => x };
        }
        foreach (var r in m.Balance.Concat(m.Profit).Where(r => r.Length > 0 && r[0] is string))
            r[0] = ((string)r[0]!).Replace("   Checking", "   1000 Checking").Replace("   Postage", "   6010 Postage").Replace("   Travel", "   6030 Travel").Replace("Total Office", "Total for Office");
        m.Profit[4] = [null, "Jan - Dec 2024", "Total"];
        for (var i = 5; i < m.Profit.Count; i++) if (m.Profit[i].Length == 2) m.Profit[i] = [m.Profit[i][0], 1m, m.Profit[i][1]];

        var (c, plain) = (m.Read(), new Made().Read());

        Assert.Equal(plain.Accounts.Select(a => (a.Name, a.Type, a.Cents)), c.Accounts.OrderBy(a => a.Type).ThenBy(a => plain.Accounts.ToList().FindIndex(p => p.Name == a.Name)).Select(a => (a.Name, a.Type, a.Cents)));
        Assert.Equal("6010", c.Accounts.Single(a => a.Name == "Office:Postage").Number);
        Assert.Equal(plain.Entries.Select(e => (e.Type, e.Date, e.Number, e.Lines.Count)), c.Entries.Select(e => (e.Type, e.Date, e.Number, e.Lines.Count)));
    }

    [Fact]
    public void Sub_accounts_folded_into_their_parent_still_match()
    {
        var m = new Made();
        m.Profit.RemoveAll(r => r.Length > 0 && r[0] is string s && (s.Contains("Postage") || s.Contains("Total Office")));
        m.Profit[m.Profit.FindIndex(r => r.Length > 0 && r[0] is "   Office")] = ["   Office", 90m];

        Assert.Equal(AccountType.Expense, m.Read().Accounts.Single(a => a.Name == "Office:Postage").Type);
    }

    [Theory]
    [InlineData("All Dates")]
    [InlineData("January 1, 2024 - February 28, 2026")]
    [InlineData("January 2024 - February 2026")]
    [InlineData("Jan 1, 2024 \u2013 Feb 28, 2026")]
    [InlineData("01/01/2024 - 02/28/2026")]
    public void The_dates_a_report_covers_can_be_written_many_ways(string period)
    {
        var m = new Made();
        m.Profit[2] = [period];
        Assert.Contains("to February", m.Read().Checks![1]);
    }

    [Theory]
    [InlineData("January - December 2025", "January 1, 2025 to December 31, 2025")]
    [InlineData("January 1 - December 31, 2025", "January 1, 2025 to December 31, 2025")]
    [InlineData("January 1-December 31, 2025", "January 1, 2025 to December 31, 2025")]
    public void One_year_is_compared_with_that_year_alone(string period, string words)
    {
        var m = new Made();
        m.Profit[2] = [period];
        m.Set(m.Profit, "Consulting", 450m);
        m.Set(m.Profit, "Postage", 0m);
        m.Set(m.Profit, "Travel", 59.99m);
        Assert.Contains(words, m.Read().Checks![1]);
        // A day outside it doesn't count.
        m.Set(m.Profit, "Travel", 69.99m);
        Assert.Contains("Travel", m.Refused());
    }

    [Fact]
    public void A_card_number_in_a_name_is_never_kept()
    {
        var m = new Made();
        foreach (var r in m.Journal.Concat(m.Accounts)) for (var i = 0; i < r.Length; i++) if (r[i] is "Blue Card") r[i] = "Visa 4111 1111 1111 1111";
        foreach (var r in m.Journal.Where(r => r.Length > 5 && r[5] is "Work")) r[5] = "Paid with 4111111111111111";

        var text = JsonSerializer.Serialize(m.Read());

        Assert.DoesNotContain("4111", text);
        Assert.Contains("ending 1111", text);
    }

    [Fact]
    public async Task The_files_can_be_sent_together()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var form = new MultipartFormDataContent();
        foreach (var (name, rows) in new Made().Files) { var file = new ByteArrayContent(Made.Book(rows)); file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream"); form.Add(file, "files", name); }

        var info = await owner.PostAsync("/api/quickbooks/online", form);

        Assert.Equal(14, info.GetProperty("transactions").GetInt32());
        Assert.Equal(2, info.GetProperty("checks").GetArrayLength());
    }
}
