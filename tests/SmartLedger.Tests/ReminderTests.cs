using System.Net;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;
using Shop = SmartLedger.Tests.PaymentTests.Shop;

namespace SmartLedger.Tests;

public class ReminderTests
{
    private static async Task<T> DoAsync<T>(Shop s, Func<ReminderService, Task<T>> work) { await using var db = s.Books.Open(); return await work(new(db)); }
    private static Task<List<ReminderDue>> DueAsync(Shop s, string today) => DoAsync(s, r => r.DueAsync(DateOnly.Parse(today)));
    private static async Task<int> StageAsync(Shop s, string today) => (await DueAsync(s, today)).SingleOrDefault()?.StageDays ?? 0;
    private static Task DoneAsync(Shop s, int invoice, int days, bool skipped = false) => DoAsync(s, async r => { await r.DoneAsync(invoice, days, skipped, "t"); return 0; });
    private static async Task<int> SentInvoiceAsync(Shop s, string date, decimal rate, int? customer = null)
    {
        var invoice = await s.InvoiceAsync(date, rate, customer);
        await s.SellAsync(async x => { await x.MarkSentAsync(invoice, true, "t"); return 0; });
        return invoice;
    }
    private static async Task BankLineAsync(Shop s, string date, decimal amount, string description, BankLineStatus status = BankLineStatus.ToReview)
    {
        await using var db = s.Books.Open();
        var checking = s.Books.Id("Checking");
        db.BankLines.Add(new() { Import = new() { AccountId = checking, FileName = "x.qfx", At = DateTime.UtcNow, User = "t" }, AccountId = checking, Date = DateOnly.Parse(date), Cents = Money.ToCents(amount), Description = description, Status = status });
        await db.SaveChangesAsync();
    }

    [Theory]
    [InlineData(2, null, null)]
    [InlineData(3, null, 3)]
    [InlineData(13, null, 3)]
    [InlineData(13, 3, null)]
    [InlineData(14, 3, 14)]
    [InlineData(200, null, 30)] // only the latest, not all three
    [InlineData(200, 30, null)]
    [InlineData(29, 30, null)]
    public void Only_the_latest_reminder_not_dealt_with_is_due(int late, int? handled, int? expected) => Assert.Equal(expected, ReminderService.StageFor([3, 14, 30], late, handled));

    [Fact]
    public async Task Each_stage_comes_once_as_an_unpaid_invoice_gets_later()
    {
        await using var s = await Shop.OpenAsync();
        var id = await SentInvoiceAsync(s, "2027-01-05", 500m);
        var due = DateOnly.Parse("2027-01-05"); await using (var db = s.Books.Open()) due = await db.Sales.Where(x => x.Id == id).Select(x => x.DueDate).SingleAsync();
        string Day(int late) => due.AddDays(late).ToString("yyyy-MM-dd");
        Assert.Equal(0, await StageAsync(s, Day(2)));
        var first = Assert.Single(await DueAsync(s, Day(3)));
        Assert.Equal((3, 3, 500m, id), (first.StageDays, first.DaysLate, first.Balance, first.InvoiceId));
        await DoneAsync(s, id, 3);
        Assert.Equal(0, await StageAsync(s, Day(13)));
        Assert.Equal(14, await StageAsync(s, Day(14)));
        await DoneAsync(s, id, 14, skipped: true);
        Assert.Contains(await s.Books.AuditAsync(), a => a.Summary.Contains("14-day reminder was skipped"));
        Assert.Equal(30, await StageAsync(s, Day(45)));
        // A part payment lowers what's asked for.  A full one stops the reminders.
        await s.PayAsync(s.Money(Day(20), 200m, "Checking", (id, 200m)));
        Assert.Equal(300m, Assert.Single(await DueAsync(s, Day(45))).Balance);
        await s.PayAsync(s.Money(Day(21), 300m, "Checking", (id, 300m)));
        Assert.Empty(await DueAsync(s, Day(45)));
        await Assert.ThrowsAsync<LedgerException>(() => DoAsync(s, r => r.ForAsync(id, due.AddDays(45))));
    }

    [Fact]
    public async Task Unsent_void_and_opted_out_ones_are_left_alone()
    {
        await using var s = await Shop.OpenAsync();
        await s.InvoiceAsync("2027-01-05", 100m); // never sent
        var gone = await SentInvoiceAsync(s, "2027-01-05", 200m);
        await s.SellAsync(x => x.VoidAsync(TransactionType.Invoice, gone, 1, "t", null));
        var quiet = await SentInvoiceAsync(s, "2027-01-05", 300m, s.Globex);
        Assert.Equal(quiet, Assert.Single(await DueAsync(s, "2027-06-01")).InvoiceId);
        await using (var db = s.Books.Open())
        {
            var c = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == s.Globex);
            await new ListService(db).SaveCustomerAsync(c.Id, new(c.Name, "", "", "", "", "", "", null, true, false), "t");
        }
        Assert.Empty(await DueAsync(s, "2027-06-01"));
        Assert.Equal(30, (await DoAsync(s, r => r.ForAsync(quiet, new(2027, 6, 1)))).StageDays); // you can still choose to send one
        await Assert.ThrowsAsync<LedgerException>(() => DoAsync(s, r => r.ForAsync(gone, new(2027, 6, 1))));
        await Assert.ThrowsAsync<LedgerException>(() => DoAsync(s, r => r.ForAsync(quiet, new(2027, 1, 5))));
    }

    [Fact]
    public async Task More_time_to_pay_starts_the_reminders_over()
    {
        await using var s = await Shop.OpenAsync();
        var id = await SentInvoiceAsync(s, "2027-01-05", 500m);
        await DoneAsync(s, id, 30);
        Assert.Empty(await DueAsync(s, "2027-06-01"));
        SalesInput input;
        await using (var db = s.Books.Open())
        {
            var i = await db.Sales.AsNoTracking().Include(x => x.Lines).Include(x => x.Transaction).SingleAsync(x => x.Id == id);
            input = new(i.CustomerId, i.Transaction.Number, i.Transaction.Date, i.DueDate, i.TermName, i.BillTo, "Changed words only", 0, [.. i.Lines.Select(l => new SalesLineInput(l.ServiceId, l.Description, 1, 500m, l.AccountId, false))], i.Transaction.Version);
        }
        await s.SellAsync(x => x.UpdateAsync(TransactionType.Invoice, id, input, "t"));
        Assert.Empty(await DueAsync(s, "2027-06-01"));
        await s.SellAsync(x => x.UpdateAsync(TransactionType.Invoice, id, input with { DueDate = new(2027, 5, 20), Version = input.Version + 1 }, "t"));
        Assert.Equal(3, await StageAsync(s, "2027-06-01"));
    }

    [Fact]
    public async Task It_warns_when_the_payment_may_already_be_here()
    {
        await using var s = await Shop.OpenAsync();
        var id = await SentInvoiceAsync(s, "2027-01-05", 500m);
        async Task<string> Warning() => string.Join("|", Assert.Single(await DueAsync(s, "2027-03-01")).Warnings);
        Assert.Equal("", await Warning());
        await BankLineAsync(s, "2027-01-02", 500m, "BEFORE THE INVOICE");
        await BankLineAsync(s, "2027-02-02", -500m, "MONEY OUT");
        await BankLineAsync(s, "2027-02-02", 500m, "ALREADY SORTED", BankLineStatus.Excluded);
        Assert.Equal("", await Warning());
        await BankLineAsync(s, "2027-02-02", 77m, "SOMETHING ELSE");
        Assert.StartsWith("A deposit is waiting", await Warning());
        await BankLineAsync(s, "2027-02-03", 500m, "ACH CREDIT");
        Assert.StartsWith("This may be the payment: $500.00 on Feb 3, \"ACH CREDIT\"", await Warning());
        await s.PayAsync(s.Money("2027-02-10", 40m, "Undeposited Funds")); // not matched to an invoice
        Assert.StartsWith("Acme has $40.00 of unused credit.", await Warning());
        Assert.Equal(id, (await DueAsync(s, "2027-03-01"))[0].InvoiceId);
    }

    [Fact]
    public async Task Stages_can_be_changed_or_turned_off_and_mistakes_are_caught()
    {
        await using var s = await Shop.OpenAsync();
        await SentInvoiceAsync(s, "2027-01-05", 500m);
        Task Save(params StageInput[] stages) => DoAsync(s, async r => { await r.SaveStagesAsync(stages, "t"); return 0; });
        await Save(new(60, "Late", "{DaysLate}"), new(7, "Hi", "Pay {Balance}"));
        Assert.Equal(60, await StageAsync(s, "2027-06-01"));
        Assert.Equal("Pay {Balance}", (await DoAsync(s, r => r.WordingAsync(7))).Body);
        foreach (var bad in new StageInput[][] { [new(0, "a", "b")], [new(366, "a", "b")], [new(5, "a", "b"), new(5, "c", "d")], [new(5, "", "b")], [new(5, "a", "{Balence}")], [.. Enumerable.Range(1, 7).Select(i => new StageInput(i, "a", "b"))] })
            await Assert.ThrowsAsync<LedgerException>(() => Save(bad));
        Assert.Equal(60, await StageAsync(s, "2027-06-01"));
        await Save();
        Assert.Empty(await DueAsync(s, "2027-06-01"));
    }

    [Fact]
    public async Task Home_shows_reminders_instead_of_repeating_overdue()
    {
        await using var s = await Shop.OpenAsync();
        var id = await SentInvoiceAsync(s, "2027-01-05", 500m);
        async Task<List<(TaskKind, int, decimal)>> Tasks() { await using var db = s.Books.Open(); return [.. (await new ReportService(db).OverviewAsync(new(2027, 6, 1))).Tasks.Where(t => t.Kind is TaskKind.Reminders or TaskKind.Overdue).Select(t => (t.Kind, t.Count, t.Amount))]; }
        Assert.Equal([(TaskKind.Reminders, 1, 500m)], await Tasks());
        await s.InvoiceAsync("2027-01-06", 90m); // late too, but never sent
        Assert.Equal([(TaskKind.Reminders, 1, 500m), (TaskKind.Overdue, 2, 590m)], await Tasks());
        await DoneAsync(s, id, 30);
        Assert.Equal([(TaskKind.Overdue, 2, 590m)], await Tasks());
    }

    [Fact]
    public async Task A_reminder_is_written_sent_with_the_pdf_and_kept_in_history()
    {
        using var smtp = new FakeSmtp();
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var customer = await owner.PostAsync("/api/customers", new { name = "Globex", companyName = "Globex Corp", contactName = "Pat", email = "pat@globex.test", phone = "", billingAddress = "", notes = "", termId = (int?)null, isActive = true });
        Assert.True(customer.GetProperty("sendReminders").GetBoolean());
        var date = DateTime.Today.AddDays(-20).ToString("yyyy-MM-dd");
        var invoice = await owner.PostAsync("/api/invoices", new { customerId = customer.GetProperty("id").GetInt32(), number = "", date, dueDate = date, termName = "", billTo = "", message = "", taxPercent = 0m, lines = new object[] { new { serviceId = (int?)null, description = "Advice", quantity = 1m, rate = 640m, accountId = await owner.AccountAsync("Consulting Income"), taxable = false } } });
        var id = invoice.GetProperty("id").GetInt32();
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Put, "/api/email/smtp", new { fromName = "Acme", fromAddress = "me@acme.test", copyToSelf = false, host = "127.0.0.1", port = smtp.Port, user = "me", password = "secret" });
        await owner.ExpectAsync(HttpStatusCode.OK, HttpMethod.Put, $"/api/invoices/{id}/sent", new { sent = true });
        Assert.Equal(14, Assert.Single((await owner.GetAsync("/api/reminders")).EnumerateArray()).GetProperty("stageDays").GetInt32());
        var email = (await owner.GetAsync($"/api/reminders/{id}")).GetProperty("email");
        Assert.Equal("Invoice 1001 is 20 days late", email.GetProperty("subject").GetString());
        Assert.Contains("$640.00", email.GetProperty("body").GetString());
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, $"/api/reminders/{id}", new { to = "pat@globex.test", cc = "", subject = email.GetProperty("subject").GetString(), body = email.GetProperty("body").GetString() });
        Assert.Empty((await owner.GetAsync("/api/reminders")).EnumerateArray());
        var sent = Assert.Single((await owner.GetAsync($"/api/invoices/{id}/emails")).EnumerateArray());
        Assert.True(sent.GetProperty("isReminder").GetBoolean());
        Assert.Single(smtp.Messages.Single().Attachments);
        // A reminder that couldn't be sent is still due.
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Delete, "/api/reminder-stages", null);
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Put, "/api/reminder-stages", new { stages = new[] { new { days = 18, subject = "S", body = "B" } } });
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Delete, "/api/email", null);
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, $"/api/reminders/{id}", new { to = "pat@globex.test", cc = "", subject = "S", body = "B" });
        Assert.Single((await owner.GetAsync("/api/reminders")).EnumerateArray());
        Assert.False((await owner.GetAsync("/api/reminder-stages")).GetProperty("isStandard").GetBoolean());
    }
}
