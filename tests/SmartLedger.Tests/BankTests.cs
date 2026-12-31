using System.Net;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Tests;

public class BankFileTests
{
    [Fact]
    public void A_quickbooks_web_connect_file_reads_like_any_other_bank_file()
    {
        // QBO is OFX with a few extra tags that name the bank to QuickBooks.
        const string text = "OFXHEADER:100\r\nDATA:OFXSGML\r\nVERSION:102\r\nSECURITY:NONE\r\nENCODING:USASCII\r\nCHARSET:1252\r\nCOMPRESSION:NONE\r\nOLDFILEUID:NONE\r\nNEWFILEUID:NONE\r\n\r\n"
            + "<OFX><SIGNONMSGSRSV1><SONRS><STATUS><CODE>0<SEVERITY>INFO</STATUS><DTSERVER>20270131120000<LANGUAGE>ENG<INTU.BID>3000<INTU.USERID>acme</SONRS></SIGNONMSGSRSV1>"
            + "<CREDITCARDMSGSRSV1><CCSTMTTRNRS><TRNUID>0<CCSTMTRS><CURDEF>USD<CCACCTFROM><ACCTID>4111000022223333</CCACCTFROM><BANKTRANLIST><DTSTART>20270101<DTEND>20270131"
            + "<STMTTRN><TRNTYPE>DEBIT<DTPOSTED>20270105120000[-5:EST]<TRNAMT>-54.10<FITID>A1<NAME>OFFICE STORE &amp; CO</STMTTRN>"
            + "<STMTTRN><TRNTYPE>CREDIT<DTPOSTED>20270120<TRNAMT>1200.00<FITID>A2<NAME>PAYMENT THANK YOU</STMTTRN></BANKTRANLIST><LEDGERBAL><BALAMT>-310.55<DTASOF>20270131</LEDGERBAL></CCSTMTRS></CCSTMTTRNRS></CREDITCARDMSGSRSV1></OFX>";
        Assert.True(BankFiles.IsOfx(text));
        var file = BankFiles.ReadOfx(text);
        Assert.Equal([(new DateOnly(2027, 1, 5), -5410L, "OFFICE STORE & CO", "A1"), (new(2027, 1, 20), 120000, "PAYMENT THANK YOU", "A2")], file.Lines.Select(l => (l.Date, l.Cents, l.Description, l.BankId)));
        Assert.Equal((0, "3333", -31055L), (file.Problems.Count, file.AccountEnding, file.BalanceCents!.Value));
    }

    internal const string OldOfx = """
        OFXHEADER:100
        DATA:OFXSGML

        <OFX><BANKMSGSRSV1><STMTTRNRS><STMTRS><CURDEF>USD<BANKACCTFROM><BANKID>1<ACCTID>000123456789<ACCTTYPE>CHECKING</BANKACCTFROM>
        <BANKTRANLIST><DTSTART>20270101<DTEND>20270131
        <STMTTRN><TRNTYPE>CHECK<DTPOSTED>20270105120000[-5:EST]<TRNAMT>-100.00<FITID>A1<CHECKNUM>101<NAME>CHECK 101
        <STMTTRN>
        <TRNTYPE>CREDIT
        <DTPOSTED>20270106
        <TRNAMT>+1,234.56
        <FITID>A2
        <NAME>SMITH &amp; JONES
        <MEMO>ACH PAYMENT
        </STMTTRN>
        <STMTTRN><TRNTYPE>DEBIT<DTPOSTED>bad<TRNAMT>-5.00<FITID>A3<NAME>BROKEN</STMTTRN>
        </BANKTRANLIST><LEDGERBAL><BALAMT>1134.56<DTASOF>20270131</LEDGERBAL></STMTRS></STMTTRNRS></BANKMSGSRSV1></OFX>
        """;

    [Fact]
    public void Reads_the_older_ofx_style_without_closing_tags()
    {
        var file = BankFiles.ReadOfx(OldOfx);
        Assert.Equal([new(1, new(2027, 1, 5), -10000, "CHECK 101", "101", "A1"), new(2, new(2027, 1, 6), 123456, "SMITH & JONES ACH PAYMENT", "", "A2")], file.Lines);
        Assert.Equal("BROKEN", Assert.Single(file.Problems).Text);
        Assert.Equal(("6789", 113456L, new DateOnly(2027, 1, 31)), (file.AccountEnding, file.BalanceCents, file.BalanceDate));
    }

    [Fact]
    public void Reads_the_newer_xml_style()
    {
        var file = BankFiles.ReadOfx("""<?xml version="1.0"?><OFX><CURDEF>USD</CURDEF><ACCTID>42</ACCTID><BANKTRANLIST><STMTTRN><DTPOSTED>20270203000000.000</DTPOSTED><TRNAMT>-9.99</TRNAMT><FITID>x</FITID><NAME>ZOOM.US</NAME><MEMO>ZOOM.US 888-799 CA</MEMO></STMTTRN></BANKTRANLIST></OFX>""");
        Assert.Equal([new(1, new(2027, 2, 3), -999, "ZOOM.US 888-799 CA", "", "x")], file.Lines);
    }

    [Fact]
    public void Refuses_foreign_money_and_files_with_two_accounts()
    {
        Assert.Contains("EUR", Assert.Throws<LedgerException>(() => BankFiles.ReadOfx(OldOfx.Replace("USD", "EUR"))).Message);
        Assert.Throws<LedgerException>(() => BankFiles.ReadOfx(OldOfx + "<ACCTID>999"));
    }

    private static BankFile Csv(string text, bool card = false) { var t = BankFiles.ReadTable(text); return BankFiles.ReadCsv(t, BankFiles.Guess(t, card)); }
    private static (DateOnly, long, string)[] Rows(BankFile f) => [.. f.Lines.Select(l => (l.Date, l.Cents, l.Description))];

    [Fact]
    public void Reads_common_bank_layouts()
    {
        DateOnly d = new(2027, 1, 5);
        // One signed amount, with extra columns and a trailing comma.
        Assert.Equal([(d, -4200, "COFFEE, INC")], Rows(Csv("Details,Posting Date,Description,Amount,Type,Balance,Check or Slip #\nDEBIT,01/05/2027,\"COFFEE, INC\",-42.00,ACH,100.00,,\n")));
        // A summary above the real heading, and a balance row that isn't a transaction.
        var summary = Csv("Description,,Summary Amt.\nBeginning balance as of 01/01/2027,,\"1,000.00\"\n\nDate,Description,Amount,Running Bal.\n01/01/2027,Beginning balance,,\"1,000.00\"\n1/5/2027,Rent,\"-1,500.25\",x\n");
        Assert.Equal([(d, -150025, "Rent")], Rows(summary));
        Assert.Single(summary.Problems);
        // Separate columns.  Money out is negative at some banks and positive at others.
        Assert.Equal([(d, -500, "Fee"), (d, -600, "Fee2"), (d, 700, "Interest")], Rows(Csv("Date,Description,Debit,Credit\n2027-01-05,Fee,5.00,\n2027-01-05,Fee2,-6.00,\n2027-01-05,Interest,,7.00\n")));
        // No heading at all.
        Assert.Equal([(d, -1234, "PURCHASE AT STORE"), (d, 5000, "DEPOSIT AT BRANCH")], Rows(Csv("\"01/05/2027\",\"-12.34\",\"*\",\"\",\"PURCHASE AT STORE\"\n\"01/05/2027\",\"50.00\",\"*\",\"\",\"DEPOSIT AT BRANCH\"\n")));
    }

    [Fact]
    public void Card_files_that_list_purchases_as_positive_are_flipped()
    {
        const string text = "Date,Description,Amount\n01/05/2027,A,10.00\n01/06/2027,B,20.00\n01/07/2027,PAYMENT,-30.00\n";
        Assert.Equal([-1000, -2000, 3000], Csv(text, card: true).Lines.Select(l => l.Cents));
        Assert.Equal([1000, 2000, -3000], Csv(text).Lines.Select(l => l.Cents));
    }

    [Fact]
    public void Pending_and_unclear_rows_are_reported_not_guessed()
    {
        var file = Csv("Status,Date,Description,Amount\nPending,01/05/2027,A,1.00\nPosted,31/12/2027,B,1.00\nPosted,01/05/2027,C,1.2.3\nPosted,01/05/2027,D,0.00\nPosted,01/05/2027,E,1.00\n");
        Assert.Equal("E", Assert.Single(file.Lines).Description);
        Assert.Equal(["A", "B", "C", "D"], file.Problems.Select(p => p.Text));
    }

    [Theory]
    [InlineData("$1,234.56", 123456)]
    [InlineData("(12.34)", -1234)]
    [InlineData("12.34-", -1234)]
    [InlineData("-$5", -500)]
    [InlineData("+.5", 50)]
    [InlineData("1,23.45", null)]
    [InlineData("12.345", null)]
    [InlineData("1.234,56", null)]
    [InlineData("--5", null)]
    [InlineData("", null)]
    public void Amounts_are_read_exactly_or_not_at_all(string text, int? cents) => Assert.Equal(cents, BankFiles.ReadAmount(text));
}

public class BankTests
{
    private static async Task<T> DoAsync<T>(TestBooks b, Func<BankService, LedgerDb, Task<T>> work)
    {
        await using var db = b.Open();
        var ledger = new LedgerService(db);
        return await work(new BankService(db, ledger, new SpendingService(db, ledger), new PaymentService(db, ledger)), db);
    }
    private static Task DoAsync(TestBooks b, Func<BankService, Task> work) => DoAsync(b, async (s, _) => { await work(s); return 0; });
    private static Task<BankImportResult> ImportAsync(TestBooks b, string text, string account = "Checking", bool apply = true) => DoAsync(b, (s, _) => s.ImportAsync(b.Id(account), new("f.csv", text, null, apply), "t"));
    private static Task<List<BankLineInfo>> LinesAsync(TestBooks b, BankLineStatus status = BankLineStatus.ToReview, string account = "Checking") => DoAsync(b, (s, _) => s.LinesAsync(b.Id(account), status));
    private static string Csv(params string[] rows) => "Date,Description,Amount\n" + string.Join("\n", rows);

    private static async Task AssertSoundAsync(TestBooks b)
    {
        await using var db = b.Open();
        var report = await new ReportService(db).VerifyAsync();
        Assert.True(report.Passed, string.Join("; ", report.Checks.Where(c => !c.Passed).Select(c => c.Detail)));
    }

    private static async Task<int> SpendAsync(TestBooks b, string date, decimal amount, string reference = "")
    {
        await using var db = b.Open();
        return await new SpendingService(db, new LedgerService(db)).CreateAsync(new ExpenseInput(DateOnly.Parse(date), null, b.Id("Checking"), false, reference, "", [new(b.Id("Rent"), "", amount)]), "t");
    }

    [Fact]
    public async Task Importing_changes_no_balances_and_repeats_are_skipped()
    {
        await using var b = await TestBooks.CreateAsync();
        // Two identical coffees on one day are both real.
        var text = Csv("01/05/2027,COFFEE,-4.50", "01/05/2027,COFFEE,-4.50", "01/06/2027,LUNCH,-12.00");
        Assert.False((await ImportAsync(b, text, apply: false)).Applied);
        Assert.Empty(await LinesAsync(b));
        Assert.Equal(3, (await ImportAsync(b, text)).Adding);
        var again = await ImportAsync(b, text);
        Assert.Equal((0, 3, false), (again.Adding, again.Skipping, again.Applied));
        // A longer download that overlaps adds only what's new, including a third coffee.
        var longer = await ImportAsync(b, Csv("01/05/2027,Coffee,-4.50", "01/05/2027,COFFEE,-4.50", "01/05/2027,COFFEE,-4.50", "01/06/2027,LUNCH,-12.00", "01/07/2027,GAS,-30.00"));
        Assert.Equal((2, 3), (longer.Adding, longer.Skipping));
        Assert.Equal(5, (await LinesAsync(b)).Count);
        Assert.Empty(await b.BalancesAsync("2027-12-31"));
    }

    [Fact]
    public async Task Bank_ids_prevent_duplicates_and_old_lines_are_left_out()
    {
        await using var b = await TestBooks.CreateAsync();
        Assert.Equal(2, (await ImportAsync(b, BankFileTests.OldOfx)).Adding);
        Assert.Equal(0, (await ImportAsync(b, BankFileTests.OldOfx.Replace("CHECK 101", "RENAMED"))).Adding);
        // The same money from a CSV can't be told apart for certain, so it comes in with a warning.
        var csv = await ImportAsync(b, Csv("01/05/2027,CHECK #101,-100.00", "12/31/2025,TOO OLD,-1.00"));
        Assert.Equal((1, 1), (csv.Adding, csv.Skipping));
        Assert.Contains("Same date and amount", csv.Lines[0].Note);
        Assert.Contains("before your books", csv.Lines[1].Note, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Entries_already_in_the_books_are_matched_not_added_again()
    {
        await using var b = await TestBooks.CreateAsync();
        var (rent, check) = (await SpendAsync(b, "2027-02-01", 900m), await SpendAsync(b, "2027-01-02", 100m, "101"));
        await ImportAsync(b, BankFileTests.OldOfx.Replace("20270105120000", "20270315")); // the check cleared ten weeks later
        await ImportAsync(b, Csv("02/03/2027,LANDLORD,-900.00", "02/03/2027,OTHER,-900.00", "02/20/2027,LATER,-900.00"));
        var lines = await LinesAsync(b);
        BankLineInfo Line(string text) => lines.Single(l => l.Description == text);
        Assert.Equal((SuggestionKind.Match, check), (Line("CHECK 101").Suggestion, Line("CHECK 101").Matches[0].TransactionId));
        Assert.Equal((SuggestionKind.Match, rent), (Line("LANDLORD").Suggestion, Line("LANDLORD").Matches[0].TransactionId));
        Assert.Equal(SuggestionKind.None, Line("OTHER").Suggestion); // only one entry, so only one line may claim it
        Assert.Empty(Line("LATER").Matches);

        var before = await b.BalancesAsync("2027-12-31");
        await DoAsync(b, s => s.MatchAsync(Line("LANDLORD").Id, rent, "t"));
        Assert.Equal(before, await b.BalancesAsync("2027-12-31"));
        await Assert.ThrowsAnyAsync<LedgerException>(() => DoAsync(b, s => s.MatchAsync(Line("OTHER").Id, rent, "t")));
        await Assert.ThrowsAnyAsync<LedgerException>(() => DoAsync(b, s => s.MatchAsync(Line("OTHER").Id, check, "t")));
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task A_matched_entry_must_keep_agreeing_with_the_bank()
    {
        await using var b = await TestBooks.CreateAsync();
        var rent = await SpendAsync(b, "2027-02-01", 900m);
        await ImportAsync(b, Csv("02/03/2027,LANDLORD,-900.00"));
        await DoAsync(b, s => s.AcceptAsync(b.Id("Checking"), [1], "t"));
        async Task Change(decimal amount, string from, string to) { await using var db = b.Open(); await new SpendingService(db, new LedgerService(db)).UpdateAsync(rent, new ExpenseInput(new(2027, 2, 1), null, b.Id(from), false, "", "", [new(b.Id(to), "", amount)], 1), "t"); }
        await Assert.ThrowsAnyAsync<LedgerException>(() => Change(901m, "Checking", "Rent"));
        await Assert.ThrowsAnyAsync<LedgerException>(() => Change(900m, "Savings", "Rent"));
        await Change(900m, "Checking", "Insurance"); // fixing the category is fine
        // Voiding it puts the bank's line back to be dealt with.
        await using (var db = b.Open()) await new SpendingService(db, new LedgerService(db)).VoidAsync(rent, 2, "t", null);
        Assert.Single(await LinesAsync(b));
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task Adding_and_undoing_each_kind_of_line()
    {
        await using var b = await TestBooks.CreateAsync();
        int customer, invoice;
        await using (var db = b.Open())
        {
            customer = db.Customers.Add(new Customer { Name = "Acme" }).Entity.Id;
            await db.SaveChangesAsync();
            customer = (await db.Customers.SingleAsync()).Id;
            invoice = await new SalesService(db, new LedgerService(db)).CreateAsync(TransactionType.Invoice, new(customer, "", new(2027, 1, 2), new(2027, 1, 2), "", "", "", 0, [new(null, "Work", 1, 750m, b.Id("Consulting Income"), false)]), "t");
        }
        await ImportAsync(b, Csv("01/05/2027,ZOOM.US,-15.99", "01/06/2027,ACME ACH,750.00", "01/07/2027,TO CARD,-200.00", "01/08/2027,INTEREST,1.23", "01/09/2027,ZOOM REFUND,5.00", "01/10/2027,PERSONAL,-9.00"));
        var lines = (await LinesAsync(b)).ToDictionary(l => l.Description);
        Assert.Equal((SuggestionKind.Payment, invoice), (lines["ACME ACH"].Suggestion, lines["ACME ACH"].Invoices[0].InvoiceId));

        AddCategoryRequest To(string account, decimal amount, string? remember = null) => new(null, "", [new(b.Id(account), "", amount)], remember);
        await Assert.ThrowsAnyAsync<LedgerException>(() => DoAsync(b, s => s.AddAsync(lines["ZOOM.US"].Id, To("Computer and Software", 16m), "t")));
        await DoAsync(b, s => s.AddAsync(lines["ZOOM.US"].Id, To("Computer and Software", 15.99m, "zoom.us"), "t"));
        await DoAsync(b, s => s.AddPaymentAsync(lines["ACME ACH"].Id, new(customer, [new(invoice, 750m)], null, PaymentMethod.Wire, "W-7"), "t"));
        await using (var look = b.Open()) Assert.Equal((PaymentMethod.Wire, "W-7"), await look.Payments.Select(p => ValueTuple.Create(p.Method, p.Transaction.Number)).SingleAsync());
        await DoAsync(b, s => s.AddTransferAsync(lines["TO CARD"].Id, new(b.Id("Credit Card"), ""), "t"));
        await DoAsync(b, s => s.AddAsync(lines["INTEREST"].Id, To("Interest Income", 1.23m), "t"));
        await DoAsync(b, s => s.AddAsync(lines["ZOOM REFUND"].Id, To("Computer and Software", 5m), "t"));
        await DoAsync(b, s => s.ExcludeAsync(lines["PERSONAL"].Id, "t"));
        Assert.Empty(await LinesAsync(b));
        var after = await b.BalancesAsync("2027-12-31");
        Assert.Equal((540.24m, 10.99m, -750m, 200m, -1.23m), (after["Checking"], after["Computer and Software"], after["Consulting Income"], after["Credit Card"], after["Interest Income"]));
        await AssertSoundAsync(b);

        // The card's own file shows the same payment, which should be recognized rather than added twice.
        await ImportAsync(b, Csv("01/08/2027,PAYMENT THANK YOU,200.00", "01/08/2027,BUY,-1.00", "01/08/2027,BUY2,-1.00"), "Credit Card");
        Assert.Equal(SuggestionKind.Match, (await LinesAsync(b, account: "Credit Card")).Single(l => l.Amount == 200m).Suggestion);

        // Next month's bill is suggested from the rule.
        await ImportAsync(b, Csv("02/05/2027,ZOOM.US 888,-15.99"));
        var next = Assert.Single(await LinesAsync(b));
        Assert.Equal((SuggestionKind.Category, b.Id("Computer and Software")), (next.Suggestion, next.CategoryId));
        Assert.Equal(1, (await DoAsync(b, (s, _) => s.AcceptAsync(b.Id("Checking"), [next.Id], "t"))).Done);

        foreach (var status in new[] { BankLineStatus.Matched, BankLineStatus.Excluded })
            foreach (var line in await LinesAsync(b, status)) await DoAsync(b, s => s.UndoAsync(line.Id, "t", null));
        Assert.Equal(7, (await LinesAsync(b)).Count);
        Assert.Empty(await b.BalancesAsync("2027-12-31", cash: true));
        await AssertSoundAsync(b);
    }

    private static AddCategoryRequest Zoom(TestBooks b, decimal amount, bool automatic = true, string words = "zoom", string account = "Computer and Software") => new(null, "", [new(b.Id(account), "", amount)], words, null, automatic);
    private static async Task<BankLineInfo> LineAsync(TestBooks b, string text, BankLineStatus status = BankLineStatus.ToReview, string account = "Checking") => (await LinesAsync(b, status, account)).Single(l => l.Description == text);
    private static async Task<int> RuleIdAsync(TestBooks b) { await using var db = b.Open(); return (await db.BankRules.SingleAsync()).Id; }

    [Fact]
    public async Task An_automatic_rule_adds_lines_that_are_waiting_and_ones_that_come_later()
    {
        await using var b = await TestBooks.CreateAsync();
        await ImportAsync(b, Csv("01/05/2027,ZOOM.US 1,-15.99", "02/05/2027,ZOOM.US 2,-16.99", "02/06/2027,LUNCH,-12.00", "02/07/2027,ZOOM REFUND,3.00"));
        await ImportAsync(b, Csv("02/09/2027,ZOOM ON CARD,-20.00"), "Credit Card");
        Assert.Equal(2, await DoAsync(b, async (s, _) => await s.AddAsync((await LineAsync(b, "ZOOM.US 1")).Id, Zoom(b, 15.99m), "t"))); // one here, one on the card
        Assert.Equal(["ZOOM REFUND", "LUNCH"], (await LinesAsync(b)).Select(l => l.Description)); // a rule for money out never takes money in
        Assert.Empty(await LinesAsync(b, account: "Credit Card"));
        Assert.Equal(("", "zoom"), ((await LineAsync(b, "ZOOM.US 1", BankLineStatus.Matched)).AddedByRule, (await LineAsync(b, "ZOOM.US 2", BankLineStatus.Matched)).AddedByRule));
        Assert.Equal((3, 1), await DoAsync(b, async (s, _) => { var r = await s.ImportAsync(b.Id("Checking"), new("m.csv", Csv("03/05/2027,ZOOM.US 3,-17.99", "03/06/2027,GAS,-9.00", "03/07/2027,TOLL,-2.00"), null, true), "t"); return (r.Adding, r.Sorted); }));
        var after = await b.BalancesAsync("2027-12-31");
        Assert.Equal((-50.97m, -20m, 70.97m), (after["Checking"], after["Credit Card"], after["Computer and Software"]));
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task An_automatic_rule_leaves_anything_doubtful_for_a_person()
    {
        await using var b = await TestBooks.CreateAsync();
        await using (var db = b.Open())
        {
            var acme = db.Customers.Add(new Customer { Name = "Acme" }).Entity;
            await db.SaveChangesAsync();
            var ledger = new LedgerService(db);
            await new SalesService(db, ledger).CreateAsync(TransactionType.Invoice, new(acme.Id, "", new(2027, 1, 2), new(2027, 1, 2), "", "", "", 0, [new(null, "Work", 1, 750m, b.Id("Consulting Income"), false)]), "t");
            foreach (var amount in new[] { 40m, 60m }) await new PaymentService(db, ledger).CreateAsync(new(acme.Id, new(2027, 3, 1), amount, PaymentMethod.Check, "", b.Id("Undeposited Funds"), "", []), "t");
            (await db.Company.SingleAsync()).ClosingDate = new(2027, 1, 31);
            await db.SaveChangesAsync();
            await new BankService(db, ledger, new(db, ledger), new(db, ledger)).SaveRuleAsync("AUTO", true, null, b.Id("Interest Income"), "t", true);
            await new BankService(db, ledger, new(db, ledger), new(db, ledger)).SaveRuleAsync("AUTO", false, null, b.Id("Computer and Software"), "t", true);
        }
        await SpendAsync(b, "2027-03-03", 77m);
        Assert.Equal(0, (await ImportAsync(b, Csv("03/09/2027,AUTO TWIN,-31.00"))).Sorted + (await ImportAsync(b, Csv("03/09/2027,OTHER NAME FOR TWIN,-31.00"))).Sorted - 1); // the first came in alone, so it was certain
        var result = await ImportAsync(b, Csv("03/04/2027,AUTO BOOKED,-77.00", "03/04/2027,AUTO INVOICE,750.00", "03/04/2027,AUTO CHECK,60.00", "03/04/2027,AUTO CHECKS,100.00", "03/04/2027,AUTO ACME PMT,10.00",
            "01/31/2027,AUTO LOCKED,-5.00", "03/09/2027,AUTO AGAIN,-31.00", "03/04/2027,AUTO GOOD,-8.00", "03/04/2027,AUTO INTEREST,1.23"));
        Assert.Equal(2, result.Sorted);
        var waiting = (await LinesAsync(b)).Where(l => l.IsAutomatic).ToDictionary(l => l.Description, l => l.Waiting);
        Assert.Equal(["AUTO ACME PMT", "AUTO AGAIN", "AUTO BOOKED", "AUTO CHECK", "AUTO CHECKS", "AUTO INVOICE", "AUTO LOCKED"], waiting.Keys.Order());
        Assert.All(waiting.Values, Assert.NotEmpty);
        Assert.Contains("already be in your books", waiting["AUTO BOOKED"]);
        Assert.Contains("invoice", waiting["AUTO INVOICE"]);
        Assert.Contains("deposit", waiting["AUTO CHECKS"]);
        Assert.Contains("Acme", waiting["AUTO ACME PMT"]);
        Assert.Contains("locked", waiting["AUTO LOCKED"]);
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task Two_files_with_the_same_line_are_never_both_added()
    {
        await using var b = await TestBooks.CreateAsync();
        await ImportAsync(b, Csv("03/09/2027,ZOOM.US FROM ONE FILE,-31.00", "03/10/2027,ZOOM.US START,-1.00"));
        await ImportAsync(b, Csv("03/09/2027,ZOOM.US FROM ANOTHER,-31.00"));
        Assert.Equal(0, await DoAsync(b, async (s, _) => await s.AddAsync((await LineAsync(b, "ZOOM.US START")).Id, Zoom(b, 1m), "t")));
        Assert.All(await LinesAsync(b), l => Assert.Contains("duplicate", l.Waiting));
        // Two in one file are both real.
        Assert.Equal(2, (await ImportAsync(b, Csv("04/09/2027,ZOOM.US,-31.00", "04/09/2027,ZOOM.US,-31.00"))).Sorted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // voided from the expense's own page
    public async Task Undoing_an_automatic_line_sticks(bool fromExpense)
    {
        await using var b = await TestBooks.CreateAsync();
        await ImportAsync(b, Csv("01/05/2027,ZOOM.US 1,-15.99", "02/05/2027,ZOOM.US 2,-16.99"));
        await DoAsync(b, async (s, _) => await s.AddAsync((await LineAsync(b, "ZOOM.US 1")).Id, Zoom(b, 15.99m), "t"));
        foreach (var line in await LinesAsync(b, BankLineStatus.Matched)) // the one it learned from, and the one it added
            if (fromExpense) { await using var db = b.Open(); await new SpendingService(db, new LedgerService(db)).VoidAsync(line.TransactionId!.Value, 1, "t", null); }
            else await DoAsync(b, s => s.UndoAsync(line.Id, "t", null));
        Assert.Equal(0, (await ImportAsync(b, Csv("02/06/2027,LUNCH,-12.00"))).Sorted);
        Assert.Equal(2, (await LinesAsync(b)).Count(l => l is { IsAutomatic: true, AddedByRule: "" } && l.Waiting.Contains("undid")));
        Assert.Empty(await b.BalancesAsync("2027-12-31"));
        // It can still be added by hand.
        Assert.Equal(1, (await DoAsync(b, async (s, _) => await s.AcceptAsync(b.Id("Checking"), [(await LineAsync(b, "ZOOM.US 2")).Id], "t"))).Done);
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task Automatic_can_be_turned_on_and_off()
    {
        await using var b = await TestBooks.CreateAsync();
        await ImportAsync(b, Csv("01/05/2027,ZOOM.US 1,-15.99", "02/05/2027,ZOOM.US 2,-16.99"));
        Assert.Equal(0, await DoAsync(b, async (s, _) => await s.AddAsync((await LineAsync(b, "ZOOM.US 1")).Id, Zoom(b, 15.99m, automatic: false), "t")));
        var next = await LineAsync(b, "ZOOM.US 2");
        Assert.Equal((SuggestionKind.Category, false, ""), (next.Suggestion, next.IsAutomatic, next.Waiting));
        var rule = await RuleIdAsync(b);
        Assert.Equal(1, await DoAsync(b, (s, _) => s.SetAutomaticAsync(rule, true, "t")));
        Assert.Equal(0, await DoAsync(b, (s, _) => s.SetAutomaticAsync(rule, false, "t")));
        Assert.Equal(0, (await ImportAsync(b, Csv("03/05/2027,ZOOM.US 3,-17.99"))).Sorted);
        // A longer, more exact rule that only suggests wins over a shorter automatic one.
        await DoAsync(b, s => s.SetAutomaticAsync(rule, true, "t"));
        await DoAsync(b, s => s.SaveRuleAsync("ZOOM.US PHONE", false, null, b.Id("Rent"), "t"));
        Assert.Equal(0, (await ImportAsync(b, Csv("04/05/2027,ZOOM.US PHONE,-5.00"))).Sorted);
        Assert.Equal(b.Id("Rent"), (await LineAsync(b, "ZOOM.US PHONE")).CategoryId);
    }

    [Theory]
    [InlineData("POS PURCHASE", false), InlineData("DEBIT CARD 01/05", false), InlineData("ACH*PAYMENT", false)]
    [InlineData("POS PURCHASE ZOOM", true), InlineData("7-ELEVEN", true), InlineData("SQ *COFFEE", true)]
    public async Task An_automatic_rule_must_name_someone(string words, bool allowed)
    {
        await using var b = await TestBooks.CreateAsync();
        Task Save(bool automatic) => DoAsync(b, s => s.SaveRuleAsync(words, false, null, b.Id("Rent"), "t", automatic));
        await Save(false); // suggesting is harmless
        var rule = await RuleIdAsync(b);
        if (allowed) { await Save(true); return; }
        await Assert.ThrowsAnyAsync<LedgerException>(() => Save(true));
        await Assert.ThrowsAnyAsync<LedgerException>(() => DoAsync(b, s => s.SetAutomaticAsync(rule, true, "t")));
    }

    [Fact]
    public async Task A_line_a_rule_cannot_add_waits_without_stopping_the_others()
    {
        await using var b = await TestBooks.CreateAsync();
        await DoAsync(b, s => s.SaveRuleAsync("ZOOM", false, null, b.Id("Computer and Software"), "t", true));
        await DoAsync(b, s => s.SaveRuleAsync("SAVE", false, null, b.Id("Savings"), "t", true)); // moving money isn't spending, so this can't work
        Assert.Equal(2, (await ImportAsync(b, Csv("01/05/2027,ZOOM 1,-1.00", "01/06/2027,SAVE,-50.00", "01/07/2027,ZOOM 2,-2.00"))).Sorted);
        Assert.Equal("SAVE", Assert.Single(await LinesAsync(b)).Description);
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task A_layout_is_remembered_and_the_api_shows_what_is_waiting()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var checking = await owner.AccountAsync("Checking");
        object File(object? columns, bool apply) => new { fileName = "C:\\Users\\me\\jan.csv", text = "Date,What,Sum\n01/05/2027,COFFEE,-4.50\n", columns, apply };
        var first = await owner.PostAsync($"/api/bank/accounts/{checking}/import", File(null, false));
        Assert.Equal(0, first.GetProperty("adding").GetInt32()); // the headings aren't ones we know
        await owner.PostAsync($"/api/bank/accounts/{checking}/import", File(new { date = 0, description = 1, amount = 2, moneyIn = (int?)null, moneyOut = (int?)null, checkNumber = (int?)null, flipSign = false }, true));
        Assert.Equal(1, (await owner.PostAsync($"/api/bank/accounts/{checking}/import", File(null, false))).GetProperty("skipping").GetInt32());
        var account = (await owner.GetAsync("/api/bank/accounts"))[0];
        Assert.Equal((1, 0m), (account.GetProperty("toReview").GetInt32(), account.GetProperty("bookBalance").GetDecimal()));
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, $"/api/bank/accounts/{await owner.AccountAsync("Rent")}/import", File(null, false));
    }
}
