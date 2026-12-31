using System.Net;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;
using Shop = SmartLedger.Tests.PaymentTests.Shop;

namespace SmartLedger.Tests;

public class StatementTests
{
    private static async Task<T> DoAsync<T>(Shop s, Func<CustomerStatementService, Task<T>> work) { await using var db = s.Books.Open(); return await work(new(db)); }
    private static Task<CustomerStatement> ActivityAsync(Shop s, int customer, string from, string to) => DoAsync(s, x => x.CreateAsync(customer, StatementKind.Activity, DateOnly.Parse(from), DateOnly.Parse(to)));
    private static Task<CustomerStatement> UnpaidAsync(Shop s, int customer, string to) => DoAsync(s, x => x.CreateAsync(customer, StatementKind.Unpaid, null, DateOnly.Parse(to)));

    [Fact]
    public async Task Activity_runs_from_the_opening_balance_to_what_is_owed()
    {
        await using var s = await Shop.OpenAsync();
        var first = await s.InvoiceAsync("2027-01-05", 1000m);
        await s.PayAsync(s.Money("2027-01-20", 400m, "Checking", (first, 400m)));
        await s.InvoiceAsync("2027-02-10", 250m);
        await s.PayAsync(s.Money("2027-02-10", 600m, "Checking", (first, 600m)));
        await s.InvoiceAsync("2027-02-20", 30m, type: TransactionType.CreditMemo);
        await s.InvoiceAsync("2027-03-01", 77m); // after the statement
        await s.InvoiceAsync("2027-02-11", 5m, s.Globex); // someone else's
        var gone = await s.InvoiceAsync("2027-02-12", 999m);
        await s.SellAsync(x => x.VoidAsync(TransactionType.Invoice, gone, 1, "t", null));
        var feb = await ActivityAsync(s, s.Acme, "2027-02-01", "2027-02-28");
        Assert.Equal((600m, 220m), (feb.Opening, feb.Balance));
        Assert.Equal([(TransactionType.Invoice, 250m, 850m), (TransactionType.Payment, -600m, 250m), (TransactionType.CreditMemo, -30m, 220m)], feb.Lines.Select(l => (l.Type, l.Amount, l.Balance)));
        var unpaid = await UnpaidAsync(s, s.Acme, "2027-02-28");
        Assert.Equal((0m, 220m, 250m), (unpaid.Opening, unpaid.Balance, unpaid.Overdue));
        Assert.Equal([(250m, 250m), (-30m, -30m)], unpaid.Lines.Select(l => (l.Amount, l.Balance)));
        // Looking back, the later payment hasn't happened yet.
        Assert.Equal((600m, 1000m), ((await UnpaidAsync(s, s.Acme, "2027-01-31")).Lines.Single().Balance, (await UnpaidAsync(s, s.Acme, "2027-01-31")).Lines.Single().Amount));
    }

    /// <summary>The promise on the screen: both kinds, on any day, add up to the aging report.</summary>
    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)]
    public async Task Both_kinds_always_match_the_aging_report(int seed)
    {
        await using var s = await Shop.OpenAsync();
        var random = new Random(seed);
        string Day(DateOnly d) => d.ToString("yyyy-MM-dd");
        var start = new DateOnly(2027, 1, 1);
        var open = new List<(int Id, int Customer, decimal Left, DateOnly Date)>();
        var credits = new List<(int Id, decimal Left, DateOnly Date)>();
        for (var i = 0; i < 30; i++)
        {
            var (date, customer, amount) = (start.AddDays(i * 5 + random.Next(5)), random.Next(2) == 0 ? s.Acme : s.Globex, random.Next(1, 200000) / 100m);
            switch (random.Next(6))
            {
                case 0 or 1 or 2: open.Add((await s.InvoiceAsync(Day(date), amount, customer), customer, amount, date)); break;
                case 3: await s.InvoiceAsync(Day(date), amount, customer, TransactionType.CreditMemo); break;
                case 4 when open.Count > 0:
                    var pick = random.Next(open.Count); var o = open[pick];
                    var pay = Math.Round(o.Left * random.Next(1, 101) / 100m, 2); if (pay == 0) break;
                    await s.PayAsync(s.Money(Day(date), pay, "Checking", (o.Id, pay)) with { CustomerId = o.Customer });
                    if (o.Left == pay) open.RemoveAt(pick); else open[pick] = o with { Left = o.Left - pay };
                    break;
                default: credits.Add((await s.PayAsync(s.Money(Day(date), amount, "Checking") with { CustomerId = customer }), amount, date)); break;
            }
            if (credits.Count > 0 && random.Next(3) == 0)
            {
                var c = credits[0]; credits.RemoveAt(0);
                await using var db = s.Books.Open();
                await new RefundService(db, new LedgerService(db)).CreateAsync(new(c.Id, date > c.Date ? date : c.Date, Math.Round(c.Left / 2, 2) + 0.01m, PaymentMethod.Check, "", s.Books.Id("Checking"), ""), "t");
            }
        }
        foreach (var offset in new[] { 0, 31, 77, 120, 200 })
        {
            var day = start.AddDays(offset);
            await using var db = s.Books.Open();
            var aging = (await new ReportService(db).CreateAsync(ReportKind.Aging, new(day))).Rows.Where(r => r.Kind == ReportRowKind.Line).ToDictionary(r => r.Texts[0], r => r.Values[6] ?? 0);
            foreach (var (customer, name) in new[] { (s.Acme, "Acme"), (s.Globex, "Globex") })
            {
                var expected = aging.GetValueOrDefault(name);
                var unpaid = await UnpaidAsync(s, customer, Day(day));
                Assert.Equal((expected, expected), (unpaid.Balance, unpaid.Lines.Sum(l => l.Balance)));
                var activity = await ActivityAsync(s, customer, Day(day.AddDays(-20)), Day(day));
                Assert.Equal((expected, expected), (activity.Balance, activity.Opening + activity.Lines.Sum(l => l.Amount)));
                Assert.Equal(expected, activity.Lines.LastOrDefault()?.Balance ?? activity.Opening);
            }
            var list = await DoAsync(s, x => x.ListAsync(StatementKind.Unpaid, null, day));
            Assert.Equal(aging.Values.Sum(), list.Sum(c => c.Balance));
        }
        await s.CheckAsync();
    }

    [Fact]
    public async Task The_list_has_everyone_with_something_to_show()
    {
        await using var s = await Shop.OpenAsync();
        var a = await s.InvoiceAsync("2027-01-05", 100m);
        await s.PayAsync(s.Money("2027-01-09", 100m, "Checking", (a, 100m)));
        await s.InvoiceAsync("2027-01-06", 50m, s.Globex);
        Task<List<StatementChoice>> List(StatementKind kind, string? from, string to) => DoAsync(s, x => x.ListAsync(kind, from is null ? null : DateOnly.Parse(from), DateOnly.Parse(to)));
        Assert.Equal(["Globex"], (await List(StatementKind.Unpaid, null, "2027-01-31")).Select(c => c.CustomerName));
        Assert.Equal(["Acme", "Globex"], (await List(StatementKind.Activity, "2027-01-01", "2027-01-31")).Select(c => c.CustomerName));
        Assert.Equal(["Globex"], (await List(StatementKind.Activity, "2027-02-01", "2027-02-28")).Select(c => c.CustomerName));
        await Assert.ThrowsAsync<LedgerException>(() => List(StatementKind.Activity, null, "2027-01-31"));
        await Assert.ThrowsAsync<LedgerException>(() => List(StatementKind.Activity, "2027-02-01", "2027-01-31"));
        await Assert.ThrowsAsync<RecordNotFoundException>(() => UnpaidAsync(s, 99, "2027-01-31"));
    }

    [Fact]
    public async Task Statements_come_as_pdfs_and_emails()
    {
        using var smtp = new FakeSmtp();
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var income = await owner.AccountAsync("Consulting Income");
        foreach (var name in new[] { "Globex", "Initech" })
        {
            var customer = await owner.PostAsync("/api/customers", new { name, companyName = "", contactName = "Pat", email = "pat@x.test", phone = "", billingAddress = "1 Main St", notes = "", termId = (int?)null, isActive = true });
            await owner.PostAsync("/api/invoices", new { customerId = customer.GetProperty("id").GetInt32(), number = "", date = "2027-01-05", dueDate = "2027-02-04", termName = "", billTo = "", message = "", taxPercent = 0m, lines = new object[] { new { serviceId = (int?)null, description = "Advice", quantity = 1m, rate = 640m, accountId = income, taxable = false } } });
        }
        const string Q = "kind=Unpaid&to=2027-03-01";
        Assert.Equal(2, (await owner.GetAsync($"/api/statements?{Q}")).GetArrayLength());
        using var both = new MemoryStream(await owner.BytesAsync($"/api/statements/pdf?customers=1,2&{Q}"));
        Assert.Equal(2, PdfSharp.Pdf.IO.PdfReader.Open(both, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import).PageCount);
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Get, $"/api/statements/pdf?customers=&{Q}", null);
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Put, "/api/email/smtp", new { fromName = "Acme", fromAddress = "me@acme.test", copyToSelf = false, host = "127.0.0.1", port = smtp.Port, user = "me", password = "secret" });
        var draft = await owner.GetAsync($"/api/statements/1/email?{Q}");
        Assert.Contains("The balance is $640.00", draft.GetProperty("body").GetString());
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, $"/api/statements/1/email?{Q}", new { to = "pat@x.test", cc = "", subject = "Statement", body = "Hi" });
        Assert.Single(smtp.Messages.Single().Attachments);
        Assert.Single((await owner.GetAsync("/api/statements/1/emails")).EnumerateArray());
        Assert.NotEqual(System.Text.Json.JsonValueKind.Null, (await owner.GetAsync($"/api/statements?{Q}"))[0].GetProperty("lastSent").ValueKind);
    }
}
