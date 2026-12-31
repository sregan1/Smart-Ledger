using System.Net;
using Microsoft.EntityFrameworkCore;
using PdfSharp.Pdf.IO;
using SmartLedger.Core;
using SmartLedger.Data;
using SmartLedger.Server;

namespace SmartLedger.Tests;

public class SalesRulesTests
{
    [Fact]
    public void Tax_applies_only_to_taxable_lines_and_is_rounded_once()
    {
        // Three taxable lines of $0.50 at 5% would be 3 cents each if rounded line by line (9 cents).
        // Rounded once: $1.50 x 5% = 7.5 cents, which rounds to 8.
        var t = SalesRules.Calculate([new(1, 0.5m, true), new(1, 0.5m, true), new(1, 0.5m, true), new(2, 100, false)], 5);
        Assert.Equal((20150, 8, 20158), (t.SubtotalCents, t.TaxCents, t.TotalCents));
    }

    [Fact]
    public void A_discount_line_lowers_the_tax_too()
    {
        // ($1,000.00 - $100.00) x 6.25% = $56.25
        var t = SalesRules.Calculate([new(10, 100, true), new(-1, 100, true)], 6.25m);
        Assert.Equal((90000, 5625), (t.SubtotalCents, t.TaxCents));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    [InlineData(6.12345)]
    public void Rejects_impossible_tax_rates(double percent) => Assert.Throws<LedgerException>(() => SalesRules.Calculate([], (decimal)percent));

    [Fact]
    public void Rejects_quantities_finer_than_can_be_stored() => Assert.Throws<LedgerException>(() => SalesRules.Calculate([new(1.00005m, 1, false)], 0));

    [Theory]
    [InlineData("1001", "1002")]
    [InlineData("INV-009", "INV-010")]
    [InlineData("2027-99", "2027-100")]
    [InlineData("A", "A-1")]
    public void Counts_up_from_the_last_number(string last, string next) => Assert.Equal(next, SalesRules.NextNumber(last));

    [Fact]
    public void Status_follows_the_balance_and_due_date()
    {
        DateOnly due = new(2027, 1, 31), after = new(2027, 2, 1);
        Assert.Equal(SalesStatus.NotSent, SalesRules.InvoiceStatus(false, false, due, due, 100, 100));
        Assert.Equal(SalesStatus.Sent, SalesRules.InvoiceStatus(false, true, due, due, 100, 100)); // due today isn't late
        Assert.Equal(SalesStatus.PartlyPaid, SalesRules.InvoiceStatus(false, true, due, due, 100, 40));
        Assert.Equal(SalesStatus.Overdue, SalesRules.InvoiceStatus(false, true, due, after, 100, 40));
        Assert.Equal(SalesStatus.Paid, SalesRules.InvoiceStatus(false, true, due, after, 100, 0));
        Assert.Equal(SalesStatus.Void, SalesRules.InvoiceStatus(true, true, due, after, 100, 100));
    }
}

public class SalesTests
{
    private const TransactionType Invoice = TransactionType.Invoice, Credit = TransactionType.CreditMemo;

    private static async Task<(TestBooks Books, int Customer)> StartAsync()
    {
        var b = await TestBooks.CreateAsync();
        await using var db = b.Open();
        var customer = db.Customers.Add(new Customer { Name = "Acme" }).Entity;
        await db.SaveChangesAsync();
        return (b, customer.Id);
    }

    private static SalesInput Input(TestBooks b, int customer, string date, decimal tax, params (string Account, decimal Quantity, decimal Rate, bool Taxable)[] lines) =>
        new(customer, "", DateOnly.Parse(date), DateOnly.Parse(date).AddDays(30), "Net 30", "Acme\n1 Main St", "Thanks", tax,
            [.. lines.Select(l => new SalesLineInput(null, "Work", l.Quantity, l.Rate, b.Id(l.Account), l.Taxable))]);

    private static async Task<T> RunAsync<T>(TestBooks b, Func<SalesService, Task<T>> work)
    {
        await using var db = b.Open();
        return await work(new SalesService(db, new LedgerService(db)));
    }
    private static Task RunAsync(TestBooks b, Func<SalesService, Task> work) => RunAsync(b, async s => { await work(s); return 0; });

    private static async Task PayAsync(TestBooks b, int invoice, string date, decimal amount)
    {
        await using var db = b.Open();
        var customer = (await db.Sales.FindAsync(invoice))!.CustomerId;
        await new PaymentService(db, new LedgerService(db)).CreateAsync(new(customer, DateOnly.Parse(date), amount, PaymentMethod.Ach, "", b.Id("Checking"), "", [new(invoice, amount)]), "tester");
    }

    private static async Task AssertSoundAsync(TestBooks b)
    {
        await using var db = b.Open();
        var report = await new ReportService(db).VerifyAsync();
        Assert.True(report.Passed, string.Join("; ", report.Checks.Where(c => !c.Passed).Select(c => $"{c.Name}: {c.Detail}")));
    }

    [Fact]
    public async Task An_invoice_counts_at_once_on_accrual_and_not_at_all_on_cash()
    {
        var (b, customer) = await StartAsync();
        await using var _ = b;
        // 10 h x $150 = $1,500.00 untaxed; $200.00 taxed at 6.25% = $12.50.
        await RunAsync(b, s => s.CreateAsync(Invoice, Input(b, customer, "2027-01-10", 6.25m, ("Consulting Income", 10, 150, false), ("Reimbursed Expense Income", 1, 200, true)), "t"));
        Assert.Equal(new Dictionary<string, decimal> { ["Accounts Receivable"] = 1712.50m, ["Consulting Income"] = -1500m, ["Reimbursed Expense Income"] = -200m, ["Sales Tax Payable"] = -12.50m },
            await b.BalancesAsync("2027-01-31", cash: false));
        Assert.Empty(await b.BalancesAsync("2027-01-31", cash: true));
        await AssertSoundAsync(b);
    }

    /// <summary>The plan's key scenario: a two-line invoice, partly paid on each side of year end.</summary>
    [Fact]
    public async Task Partial_payments_across_year_end_land_in_the_right_year_on_each_basis()
    {
        var (b, customer) = await StartAsync();
        await using var _ = b;
        var id = await RunAsync(b, s => s.CreateAsync(Invoice, Input(b, customer, "2026-12-01", 0, ("Consulting Income", 1, 600, false), ("Reimbursed Expense Income", 1, 400, false)), "t"));
        await PayAsync(b, id, "2026-12-20", 250m);
        await PayAsync(b, id, "2027-01-20", 750m);

        Assert.Equal(new Dictionary<string, decimal> { ["Checking"] = 250m, ["Accounts Receivable"] = 750m, ["Consulting Income"] = -600m, ["Reimbursed Expense Income"] = -400m },
            await b.BalancesAsync("2026-12-31", cash: false));
        // A quarter was paid: a quarter of each line.
        Assert.Equal(new Dictionary<string, decimal> { ["Checking"] = 250m, ["Consulting Income"] = -150m, ["Reimbursed Expense Income"] = -100m },
            await b.BalancesAsync("2026-12-31", cash: true));

        Assert.Equal(new Dictionary<string, decimal> { ["Checking"] = 1000m, ["Retained Earnings"] = -1000m }, await b.BalancesAsync("2027-01-31", cash: false));
        Assert.Equal(new Dictionary<string, decimal> { ["Checking"] = 1000m, ["Retained Earnings"] = -250m, ["Consulting Income"] = -450m, ["Reimbursed Expense Income"] = -300m },
            await b.BalancesAsync("2027-01-31", cash: true));
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task A_credit_memo_takes_back_exactly_the_income_it_names()
    {
        var (b, customer) = await StartAsync();
        await using var _ = b;
        var invoice = await RunAsync(b, s => s.CreateAsync(Invoice, Input(b, customer, "2027-01-05", 0, ("Consulting Income", 1, 600, false), ("Reimbursed Expense Income", 1, 400, false)), "t"));
        var credit = await RunAsync(b, s => s.CreateAsync(Credit, Input(b, customer, "2027-01-10", 0, ("Reimbursed Expense Income", 1, 100, false)), "t"));
        Assert.Equal(900m, (await b.BalancesAsync("2027-01-31", cash: false))["Accounts Receivable"]);

        await RunAsync(b, s => s.ApplyCreditAsync(credit, invoice, 100m, new(2027, 1, 10), "t", null));
        await AssertSoundAsync(b);
        await PayAsync(b, invoice, "2027-01-20", 900m);

        // Once settled, both bases agree: $600 of consulting and $300 of reimbursements.
        var expected = new Dictionary<string, decimal> { ["Checking"] = 900m, ["Consulting Income"] = -600m, ["Reimbursed Expense Income"] = -300m };
        Assert.Equal(expected, await b.BalancesAsync("2027-01-31", cash: false));
        Assert.Equal(expected, await b.BalancesAsync("2027-01-31", cash: true));
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task Credits_cannot_be_overused_or_misdirected()
    {
        var (b, customer) = await StartAsync();
        await using var _ = b;
        int other;
        await using (var db = b.Open()) { var c = db.Customers.Add(new Customer { Name = "Beta" }).Entity; await db.SaveChangesAsync(); other = c.Id; }
        var line = ("Consulting Income", 1m, 100m, false);
        var small = await RunAsync(b, s => s.CreateAsync(Invoice, Input(b, customer, "2027-01-05", 0, ("Consulting Income", 1, 40, false)), "t"));
        var big = await RunAsync(b, s => s.CreateAsync(Invoice, Input(b, customer, "2027-01-05", 0, ("Consulting Income", 1, 500, false)), "t"));
        var beta = await RunAsync(b, s => s.CreateAsync(Invoice, Input(b, other, "2027-01-05", 0, line), "t"));
        var credit = await RunAsync(b, s => s.CreateAsync(Credit, Input(b, customer, "2027-01-06", 0, line), "t"));
        Task Apply(int invoice, decimal amount, string date = "2027-01-06") => RunAsync(b, s => s.ApplyCreditAsync(credit, invoice, amount, DateOnly.Parse(date), "t", null));

        await Assert.ThrowsAsync<LedgerException>(() => Apply(small, 40.01m));
        await Assert.ThrowsAsync<LedgerException>(() => Apply(big, 100.01m));
        await Assert.ThrowsAsync<LedgerException>(() => Apply(beta, 10m));
        await Assert.ThrowsAsync<LedgerException>(() => Apply(big, 0m));
        await Assert.ThrowsAsync<LedgerException>(() => Apply(big, -5m));
        await Assert.ThrowsAsync<LedgerException>(() => Apply(big, 10m, "2027-01-05"));
        await Apply(small, 40m);
        await Assert.ThrowsAsync<LedgerException>(() => Apply(big, 60.01m));
        await Apply(big, 60m);
        await AssertSoundAsync(b);

        await RunAsync(b, async s => { await using var db = b.Open(); await s.RemoveCreditAsync(await db.Applications.Where(a => a.InvoiceId == small).Select(a => a.Id).SingleAsync(), "t", null); });
        await Apply(big, 40m);
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task Editing_a_partly_paid_invoice_protects_what_was_paid()
    {
        var (b, customer) = await StartAsync();
        await using var _ = b;
        var id = await RunAsync(b, s => s.CreateAsync(Invoice, Input(b, customer, "2027-01-05", 0, ("Consulting Income", 1, 1000, false)), "t"));
        await PayAsync(b, id, "2027-01-20", 300m);
        SalesInput Edit(string date, decimal rate, int version = 1) => Input(b, customer, date, 0, ("Consulting Income", 1, rate, false)) with { Number = "1001", Version = version };

        await Assert.ThrowsAsync<LedgerException>(() => RunAsync(b, s => s.UpdateAsync(Invoice, id, Edit("2027-01-05", 299.99m), "t")));
        await Assert.ThrowsAsync<LedgerException>(() => RunAsync(b, s => s.UpdateAsync(Invoice, id, Edit("2027-01-21", 1000), "t")));
        await RunAsync(b, s => s.UpdateAsync(Invoice, id, Edit("2027-01-06", 800), "t"));
        await Assert.ThrowsAsync<StaleRecordException>(() => RunAsync(b, s => s.UpdateAsync(Invoice, id, Edit("2027-01-06", 900), "t")));
        Assert.Equal(500m, (await b.BalancesAsync("2027-01-31", cash: false))["Accounts Receivable"]);
        Assert.Equal(-300m, (await b.BalancesAsync("2027-01-31", cash: true))["Consulting Income"]);
        await AssertSoundAsync(b);

        // The history holds the invoice's own wording, not just its amounts.
        Assert.Contains("1 Main St", (await b.AuditAsync()).Last(a => a.Action == "Changed").BeforeJson);
    }

    [Fact]
    public async Task Voiding_a_paid_invoice_keeps_the_payment_as_unused_credit()
    {
        var (b, customer) = await StartAsync();
        await using var _ = b;
        var id = await RunAsync(b, s => s.CreateAsync(Invoice, Input(b, customer, "2027-01-05", 0, ("Consulting Income", 1, 1000, false)), "t"));
        await PayAsync(b, id, "2027-01-20", 300m);
        await RunAsync(b, s => s.VoidAsync(Invoice, id, 1, "t", null));

        var expected = new Dictionary<string, decimal> { ["Checking"] = 300m, ["Accounts Receivable"] = -300m };
        Assert.Equal(expected, await b.BalancesAsync("2027-01-31", cash: false));
        Assert.Equal(expected, await b.BalancesAsync("2027-01-31", cash: true));
        Assert.Contains("\"Applied\":[{", (await b.AuditAsync()).Last(a => a.Action == "Voided").BeforeJson);
    }

    [Fact]
    public async Task Closed_periods_cover_invoices_and_applied_credits()
    {
        var (b, customer) = await StartAsync();
        await using var _ = b;
        var input = Input(b, customer, "2026-12-15", 0, ("Consulting Income", 1, 100, false));
        var invoice = await RunAsync(b, s => s.CreateAsync(Invoice, input, "t"));
        var credit = await RunAsync(b, s => s.CreateAsync(Credit, input, "t"));
        await RunAsync(b, s => s.ApplyCreditAsync(credit, invoice, 50, new(2026, 12, 20), "t", null));
        await b.CloseThroughAsync("2026-12-31");
        int applied;
        await using (var db = b.Open()) applied = await db.Applications.Select(a => a.Id).SingleAsync();

        await Assert.ThrowsAsync<ClosedPeriodException>(() => RunAsync(b, s => s.CreateAsync(Invoice, input, "t")));
        await Assert.ThrowsAsync<ClosedPeriodException>(() => RunAsync(b, s => s.VoidAsync(Invoice, invoice, 1, "t", null)));
        await Assert.ThrowsAsync<ClosedPeriodException>(() => RunAsync(b, s => s.RemoveCreditAsync(applied, "t", null)));
        await Assert.ThrowsAsync<ClosedPeriodException>(() => RunAsync(b, s => s.ApplyCreditAsync(credit, invoice, 10, new(2026, 12, 31), "t", null)));
        await RunAsync(b, s => s.ApplyCreditAsync(credit, invoice, 10, new(2027, 1, 1), "t", null));
        await RunAsync(b, s => s.VoidAsync(Invoice, invoice, 1, "t", "Accountant asked"));
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task Refuses_bad_invoices_without_leaving_anything_behind()
    {
        var (b, customer) = await StartAsync();
        await using var _ = b;
        var good = Input(b, customer, "2027-01-05", 0, ("Consulting Income", 1, 100, false));
        foreach (var bad in new[]
        {
            good with { CustomerId = 999 }, good with { Lines = [] }, good with { DueDate = new(2027, 1, 4) },
            Input(b, customer, "2027-01-05", 0, ("Checking", 1, 100, false)), Input(b, customer, "2027-01-05", 0, ("Consulting Income", 1, -100, false)),
            Input(b, customer, "2027-01-05", 0, ("Consulting Income", 0, 100, false)),
        })
            await Assert.ThrowsAsync<LedgerException>(() => RunAsync(b, s => s.CreateAsync(Invoice, bad, "t")));
        await using var db = b.Open();
        Assert.Equal((0, 0, 0), (await db.Transactions.CountAsync(), await db.Sales.CountAsync(), await db.Audit.CountAsync()));
    }

    [Fact]
    public async Task Numbers_count_up_and_never_repeat()
    {
        var (b, customer) = await StartAsync();
        await using var _ = b;
        var input = Input(b, customer, "2027-01-05", 0, ("Consulting Income", 1, 100, false));
        await RunAsync(b, s => s.CreateAsync(Invoice, input with { Number = "INV-009" }, "t"));
        await RunAsync(b, s => s.CreateAsync(Invoice, input, "t"));
        await Assert.ThrowsAsync<LedgerException>(() => RunAsync(b, s => s.CreateAsync(Invoice, input with { Number = "INV-010" }, "t")));
        await RunAsync(b, s => s.CreateAsync(Credit, input, "t"));
        await using var db = b.Open();
        Assert.Equal(["INV-009", "INV-010", "CM-1001"], await db.Transactions.OrderBy(t => t.Id).Select(t => t.Number).ToListAsync());
    }

    /// <summary>Random invoices, credits, and payments.  Once all is settled, the two bases must agree to the penny.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task When_everything_is_settled_cash_and_accrual_agree(int seed)
    {
        var (b, customer) = await StartAsync();
        await using var _ = b;
        var random = new Random(seed);
        string[] accounts = ["Consulting Income", "Reimbursed Expense Income", "Interest Income"];
        (string, decimal, decimal, bool)[] Lines(int max) => [.. Enumerable.Range(0, random.Next(1, 5)).Select(_ =>
            (accounts[random.Next(3)], random.Next(1, 400) / 4m, random.Next(1, max) / 100m, random.Next(2) == 0))];

        for (var n = 0; n < 12; n++)
        {
            var day = new DateOnly(2026, 11, 1).AddDays(random.Next(60));
            var tax = random.Next(3) * 3.125m;
            var invoice = await RunAsync(b, s => s.CreateAsync(Invoice, Input(b, customer, day.ToString("yyyy-MM-dd"), tax, Lines(30_000)), "t"));
            decimal owed;
            await using (var db = b.Open()) owed = Money.FromCents(await db.Sales.Where(s => s.Id == invoice).Select(s => s.TotalCents).SingleAsync());
            if (random.Next(2) == 0)
            {
                var credit = await RunAsync(b, s => s.CreateAsync(Credit, Input(b, customer, day.ToString("yyyy-MM-dd"), tax, Lines(50)), "t"));
                decimal worth;
                await using (var db = b.Open()) worth = Money.FromCents(await db.Sales.Where(s => s.Id == credit).Select(s => s.TotalCents).SingleAsync());
                if (worth > owed) { await RunAsync(b, s => s.VoidAsync(Credit, credit, 1, "t", null)); }
                else
                {
                    // Apply in two steps, to exercise partial use of both documents.
                    var part = Math.Floor(worth * 50) / 100;
                    if (part > 0) await RunAsync(b, s => s.ApplyCreditAsync(credit, invoice, part, day, "t", null));
                    await RunAsync(b, s => s.ApplyCreditAsync(credit, invoice, worth - part, day.AddDays(3), "t", null));
                    owed -= worth;
                }
            }
            for (var date = day; owed > 0; date = date.AddDays(random.Next(1, 20)))
            {
                var pay = Math.Min(owed, random.Next(1, (int)(owed * 100) + 1) / 100m);
                await PayAsync(b, invoice, date.ToString("yyyy-MM-dd"), pay);
                owed -= pay;
            }
            await AssertSoundAsync(b);
        }
        // Compare in one lifetime total: a year boundary would rightly differ between the bases.
        async Task<Dictionary<string, decimal>> LifetimeAsync(bool cash)
        {
            await using (var db = b.Open()) { await db.Database.ExecuteSqlRawAsync("UPDATE Company SET FiscalYearStartMonth = 11"); }
            return await b.BalancesAsync("2027-10-31", cash);
        }
        Assert.Equal((await LifetimeAsync(false)).OrderBy(x => x.Key), (await LifetimeAsync(true)).OrderBy(x => x.Key));
    }

    [Theory]
    [InlineData("UPDATE Sales SET TotalCents = TotalCents + 1", "Invoices match the ledger")]
    [InlineData("UPDATE Applications SET Cents = 999999", "Payments and credits are applied correctly")]
    [InlineData("UPDATE Applications SET Date = '2020-01-01'", "Payments and credits are applied correctly")]
    [InlineData("UPDATE Payments SET Cents = Cents + 1", "What customers owe matches their invoices")]
    [InlineData("UPDATE Payments SET Cents = Cents + 1", "Payments and deposits match the ledger")]
    [InlineData("UPDATE Payments SET AccountId = (SELECT Id FROM Accounts WHERE Role = 'UndepositedFunds')", "Undeposited Funds matches the checks you're holding")]
    public async Task Verify_books_notices_invoice_damage(string damage, string check)
    {
        var (b, customer) = await StartAsync();
        await using var _ = b;
        var id = await RunAsync(b, s => s.CreateAsync(Invoice, Input(b, customer, "2027-01-05", 0, ("Consulting Income", 1, 1000, false)), "t"));
        await PayAsync(b, id, "2027-01-20", 300m);
        await AssertSoundAsync(b);
        await using var db = b.Open();
        await db.Database.ExecuteSqlRawAsync(damage);
        Assert.Contains((await new ReportService(db).VerifyAsync()).Checks, c => c.Name == check && !c.Passed);
    }
}

public class SalesApiTests
{
    [Fact]
    public async Task An_invoice_goes_from_draft_numbers_to_pdf()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var income = await owner.AccountAsync("Consulting Income");
        var customer = (await owner.PostAsync("/api/customers", new { name = "Acme", companyName = "", contactName = "", email = "", phone = "", billingAddress = "", notes = "", termId = 3, isActive = true })).GetProperty("id").GetInt32();
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Put, "/api/company/logo", ApiTests.TinyPng);
        object Body(int lines) => new
        {
            customerId = customer, number = "", date = "2027-01-05", dueDate = "2027-02-04", termName = "Net 30", billTo = "Acme", message = "Thank you", taxPercent = 6.25m,
            lines = Enumerable.Range(0, lines).Select(_ => new { serviceId = (int?)null, description = "Advice", quantity = 1.5m, rate = 133.33m, accountId = income, taxable = true }),
        };

        var totals = await owner.PostAsync("/api/sales/totals", new { lines = new[] { new { quantity = 1.5m, rate = 133.33m, taxable = true } }, taxPercent = 6.25m });
        var invoice = await owner.PostAsync("/api/invoices", Body(1));
        Assert.Equal(("1001", 212.50m, "NotSent"), (invoice.GetProperty("number").GetString(), invoice.GetProperty("total").GetDecimal(), invoice.GetProperty("status").GetString()));
        Assert.Equal(212.50m, totals.GetProperty("total").GetDecimal()); // $200.00 + $12.50

        var id = invoice.GetProperty("id").GetInt32();
        await owner.ExpectAsync(HttpStatusCode.OK, HttpMethod.Put, $"/api/invoices/{id}/sent", new { sent = true });
        Assert.NotEqual("NotSent", (await owner.GetAsync("/api/invoices"))[0].GetProperty("status").GetString());
        await owner.ExpectAsync(HttpStatusCode.NotFound, HttpMethod.Get, $"/api/credit-memos/{id}");

        var longId = (await owner.PostAsync("/api/invoices", Body(80))).GetProperty("id").GetInt32();
        foreach (var (which, pages) in new[] { (id, 1), (longId, 2) })
        {
            using var response = await owner.SendAsync(HttpMethod.Get, $"/api/invoices/{which}/pdf");
            Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
            using var pdf = PdfReader.Open(new MemoryStream(await response.Content.ReadAsByteArrayAsync()), PdfDocumentOpenMode.Import);
            Assert.True(pdf.PageCount >= pages && (pages > 1 || pdf.PageCount == 1), $"{pdf.PageCount} pages");
            Assert.Equal((612, 792), (Math.Round(pdf.Pages[0].Width.Point), Math.Round(pdf.Pages[0].Height.Point))); // US Letter
        }
    }

    /// <summary>What a PDF draws on each page, without its dates and ids.</summary>
    private static List<string> Drawn(byte[] pdf)
    {
        using var document = PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Modify);
        return [.. document.Pages.Cast<PdfSharp.Pdf.PdfPage>().SelectMany(p => System.Text.Encoding.Latin1.GetString(p.Contents.CreateSingleContent().Stream.UnfilteredValue).Split('\n'))];
    }

    [Fact]
    public async Task A_preview_shows_exactly_what_saving_will_make_and_saves_nothing()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var income = await owner.AccountAsync("Consulting Income");
        var customer = (await owner.PostAsync("/api/customers", new { name = "Acme", companyName = "", contactName = "", email = "", phone = "", billingAddress = "", notes = "", termId = 3, isActive = true })).GetProperty("id").GetInt32();
        object Body(decimal rate, string number = "", int version = 0) => new
        {
            customerId = customer, number, date = "2027-01-05", dueDate = "2027-02-04", termName = "Net 30", billTo = "Acme\n1 Main St", message = "Thank you", taxPercent = 6.25m, version,
            lines = new[] { new { serviceId = (int?)null, description = "Advice", quantity = 1.5m, rate, accountId = income, taxable = true } },
        };
        async Task<List<string>> PreviewAsync(string url, object body) => Drawn(await owner.BytesAsync((await owner.PostAsync(url, body)).GetProperty("url").GetString()!));

        foreach (var kind in new[] { "invoices", "credit-memos", "estimates" })
        {
            var preview = await PreviewAsync($"/api/{kind}/preview-pdf", Body(133.33m));
            Assert.Equal(0, (await owner.GetAsync($"/api/{kind}")).GetArrayLength());
            var saved = await owner.PostAsync($"/api/{kind}", Body(133.33m));
            var id = (kind == "estimates" ? saved.GetProperty("summary") : saved).GetProperty("id").GetInt32();
            Assert.Equal(Drawn(await owner.BytesAsync($"/api/{kind}/{id}/pdf")), preview);
            Assert.NotEqual(preview, await PreviewAsync($"/api/{kind}/preview-pdf", Body(133.34m)));
        }

        // Changing one that's partly paid still takes the payment off.
        var invoice = (await owner.GetAsync("/api/invoices"))[0];
        var (invoiceId, invoiceNumber) = (invoice.GetProperty("id").GetInt32(), invoice.GetProperty("number").GetString()!);
        await owner.PostAsync("/api/payments", new { customerId = customer, date = "2027-01-06", amount = 100m, method = "Check", reference = "", accountId = await owner.AccountAsync("Checking"), memo = "", applied = new[] { new { invoiceId, amount = 100m } }, version = 0 });
        Assert.Equal(Drawn(await owner.BytesAsync($"/api/invoices/{invoiceId}/pdf")), await PreviewAsync($"/api/invoices/preview-pdf?id={invoiceId}", Body(133.33m, invoiceNumber)));
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/invoices/preview-pdf", new { customerId = customer, number = "", date = "2027-01-05", dueDate = "2027-02-04", termName = "", billTo = "", message = "", taxPercent = 0, lines = Array.Empty<object>() });
    }

    [Fact]
    public async Task Only_smart_ledgers_own_pages_can_hold_a_pdf()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var customer = (await owner.PostAsync("/api/customers", new { name = "Acme", companyName = "", contactName = "", email = "", phone = "", billingAddress = "", notes = "", termId = 3, isActive = true })).GetProperty("id").GetInt32();
        var id = (await owner.PostAsync("/api/invoices", new { customerId = customer, number = "", date = "2027-01-05", dueDate = "2027-02-04", termName = "", billTo = "", message = "", taxPercent = 0,
            lines = new[] { new { serviceId = (int?)null, description = "Advice", quantity = 1, rate = 10, accountId = await owner.AccountAsync("Consulting Income"), taxable = false } } })).GetProperty("id").GetInt32();
        foreach (var (url, own, shown) in new[] { ($"/api/invoices/{id}/pdf?show=true", true, "inline"), ($"/api/invoices/{id}/pdf", false, "attachment"), ("/api/invoices", false, null) })
        {
            using var response = await owner.SendAsync(HttpMethod.Get, url);
            Assert.Equal(own, response.Headers.GetValues("Content-Security-Policy").Single().Contains("frame-ancestors 'self'"));
            Assert.Equal(shown, response.Content.Headers.ContentDisposition?.DispositionType);
        }
        await owner.ExpectAsync(HttpStatusCode.NotFound, HttpMethod.Get, $"/api/pdf-previews/{Guid.NewGuid()}");
    }

    [Fact]
    public async Task Leaving_something_out_is_refused_instead_of_read_as_zero()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/sales/totals", new { lines = new[] { new { quantity = 1m, taxable = true } }, taxPercent = 5m });
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/customers", new { name = "Acme" });
    }
}
