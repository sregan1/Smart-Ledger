using System.Net;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;
using Shop = SmartLedger.Tests.PaymentTests.Shop;

namespace SmartLedger.Tests;

public class EstimateTests
{
    private static readonly DateOnly Date = new(2027, 3, 1);
    private static async Task<T> DoAsync<T>(Shop s, Func<EstimateService, Task<T>> work) { await using var db = s.Books.Open(); return await work(new EstimateService(db, new LedgerService(db))); }
    private static Task DoAsync(Shop s, Func<EstimateService, Task> work) => DoAsync(s, async e => { await work(e); return 0; });
    private static async Task<Estimate> LoadAsync(Shop s, int id) { await using var db = s.Books.Open(); return await db.Estimates.AsNoTracking().Include(e => e.Lines).SingleAsync(e => e.Id == id); }
    private static Task<LedgerException> RefusedAsync(Func<Task> work) => Assert.ThrowsAnyAsync<LedgerException>(work);

    private static SalesInput Input(Shop s, decimal tax, params (string Name, decimal Quantity, decimal Rate, bool Taxable)[] lines) => new(s.Acme, "", Date, Date.AddDays(30), "", "Acme", "Thanks", tax,
        [.. lines.Select(l => new SalesLineInput(null, l.Name, l.Quantity, l.Rate, s.Books.Id("Consulting Income"), l.Taxable))]);
    private static Task<int> MakeAsync(Shop s, decimal tax, params (string Name, decimal Quantity, decimal Rate, bool Taxable)[] lines) => DoAsync(s, e => e.SaveAsync(null, Input(s, tax, lines), "t"));
    private static async Task<SalesInput> StageAsync(Shop s, int id, decimal? percent = null, decimal? amount = null)
    {
        var d = await DoAsync(s, e => e.DraftAsync(id, new(amount, percent)));
        return new(d.CustomerId, "", new(2027, 4, 1), new(2027, 4, 1), "", "", "", d.TaxPercent, d.Lines, EstimateId: d.EstimateId, Tax: d.Tax);
    }
    private static Task<int> InvoiceAsync(Shop s, SalesInput input) => s.SellAsync(x => x.CreateAsync(TransactionType.Invoice, input, "t"));
    private static async Task<int> BillAsync(Shop s, int id, decimal? percent = null, decimal? amount = null) => await InvoiceAsync(s, await StageAsync(s, id, percent, amount));
    private static async Task<List<SalesDocument>> SalesAsync(Shop s) { await using var db = s.Books.Open(); return await db.Sales.AsNoTracking().Include(x => x.Lines).Include(x => x.Transaction).Where(x => !x.Transaction.IsVoid).OrderBy(x => x.Id).ToListAsync(); }

    [Fact]
    public async Task An_estimate_never_touches_the_books()
    {
        await using var s = await Shop.OpenAsync();
        var id = await MakeAsync(s, 0, ("Design", 10, 150, false));
        await DoAsync(s, e => e.AnswerAsync(id, 1, EstimateAnswer.Accepted, Date, "t"));
        Assert.Empty(await s.Books.BalancesAsync("2028-12-31"));
        var saved = await LoadAsync(s, id);
        Assert.Equal(("E-1001", 150000, EstimateAnswer.Accepted), (saved.Number, saved.TotalCents, saved.Answer));
        Assert.Equal("E-1002", await DoAsync(s, e => e.NextNumberAsync()));
        await s.CheckAsync();
    }

    [Theory]
    [InlineData(33.3333, 33.3333)]
    [InlineData(30, 30)]
    [InlineData(12.5, 71.23)]
    [InlineData(1, 1)]
    public async Task Three_stages_add_up_on_every_line_with_tax(decimal first, decimal second)
    {
        await using var s = await Shop.OpenAsync();
        var id = await MakeAsync(s, 6.25m, ("Design", 7, 143.33m, true), ("Build", 1, 1000.01m, false), ("Host", 3, 33.35m, true), ("Discount", -1, 77.77m, true));
        await BillAsync(s, id, first);
        await BillAsync(s, id, second);
        await BillAsync(s, id);
        var (estimate, sales) = (await LoadAsync(s, id), await SalesAsync(s));
        foreach (var line in estimate.Lines) Assert.Equal(line.Cents, sales.SelectMany(x => x.Lines).Where(l => l.EstimateLine == line.LineNumber).Sum(l => l.Cents));
        Assert.Equal((estimate.TaxCents, estimate.TotalCents), (sales.Sum(x => x.TaxCents), sales.Sum(x => x.TotalCents)));
        await RefusedAsync(() => BillAsync(s, id));
        await s.CheckAsync();
    }

    [Fact]
    public async Task Random_stages_always_add_up()
    {
        var random = new Random(20270301);
        for (var run = 0; run < 2000; run++)
        {
            var lines = Enumerable.Range(0, random.Next(1, 12)).Select(_ => (long)random.Next(1, 500000)).ToList();
            if (random.Next(2) == 0) lines.Add(-random.Next(1, (int)Math.Min(lines.Sum(), 100000)));
            if (lines.Sum() == 0) continue;
            var left = lines.ToArray();
            while (left.Sum() > 0)
            {
                var amount = random.Next(5) == 0 ? left.Sum() : random.NextInt64(1, left.Sum() + 1);
                var shares = BillingRules.Split(left, amount);
                Assert.Equal(amount, shares.Sum());
                for (var i = 0; i < left.Length; i++)
                {
                    Assert.True(shares[i] * Math.Sign(left[i]) >= 0 && Math.Abs(shares[i]) <= Math.Abs(left[i]), $"{shares[i]} of {left[i]}");
                    left[i] -= shares[i];
                }
            }
            Assert.All(left, l => Assert.Equal(0, l));
        }
    }

    [Fact]
    public async Task Billing_it_all_at_once_copies_the_lines()
    {
        await using var s = await Shop.OpenAsync();
        var id = await MakeAsync(s, 5, ("Design", 7.5m, 143.33m, true), ("Discount", -1, 50, false));
        await BillAsync(s, id);
        var sale = Assert.Single(await SalesAsync(s));
        Assert.Equal([("Design", 75000L, 1433300L), ("Discount", -10000, 500000)], sale.Lines.Select(l => (l.Description, l.QuantityE4, l.RateE4)));
        Assert.Equal((await LoadAsync(s, id)).TotalCents, sale.TotalCents);
        Assert.Equal(EstimateAnswer.Accepted, (await LoadAsync(s, id)).Answer);
    }

    [Fact]
    public async Task A_stage_can_be_an_amount_and_the_description_says_so()
    {
        await using var s = await Shop.OpenAsync();
        var id = await MakeAsync(s, 0, ("Design", 1, 600, false), ("Build", 1, 1400, false));
        await BillAsync(s, id, percent: 25);
        await BillAsync(s, id, amount: 100);
        await BillAsync(s, id);
        var lines = (await SalesAsync(s)).SelectMany(x => x.Lines.OrderBy(l => l.LineNumber)).Select(l => (l.Description, l.Cents)).ToList();
        Assert.Equal([("Design, 25% of $600.00", 15000L), ("Build, 25% of $1,400.00", 35000), ("Design, part of $600.00", 3000), ("Build, part of $1,400.00", 7000), ("Design, final part of $600.00", 42000), ("Build, final part of $1,400.00", 98000)], lines);
    }

    [Fact]
    public async Task More_than_the_estimate_is_refused_but_extra_lines_are_fine()
    {
        await using var s = await Shop.OpenAsync();
        var id = await MakeAsync(s, 0, ("Design", 1, 600, false), ("Discount", -1, 100, false));
        await RefusedAsync(() => StageAsync(s, id, amount: 500.01m));
        await RefusedAsync(() => StageAsync(s, id, percent: 101));
        await RefusedAsync(() => StageAsync(s, id, percent: 10, amount: 10));
        await RefusedAsync(() => StageAsync(s, id, amount: 0));
        var input = await StageAsync(s, id);
        await RefusedAsync(() => InvoiceAsync(s, input with { Lines = [input.Lines[0] with { Rate = 600.01m }, input.Lines[1]] }));
        await RefusedAsync(() => InvoiceAsync(s, input with { Lines = [input.Lines[0] with { Rate = -1 }, new(null, "x", 1, 50, s.Books.Id("Consulting Income"), false)] }));
        await RefusedAsync(() => InvoiceAsync(s, input with { Lines = [input.Lines[0], input.Lines[1] with { Rate = 100.01m }] }));
        await RefusedAsync(() => InvoiceAsync(s, input with { CustomerId = s.Globex }));
        await RefusedAsync(() => InvoiceAsync(s, input with { EstimateId = null }));
        await RefusedAsync(() => InvoiceAsync(s, input with { EstimateId = 99 }));
        await RefusedAsync(() => s.SellAsync(x => x.CreateAsync(TransactionType.CreditMemo, input, "t")));
        Assert.Empty(await SalesAsync(s));

        await InvoiceAsync(s, input with { Lines = [.. input.Lines, new(null, "Extra page", 1, 250, s.Books.Id("Consulting Income"), false)] });
        Assert.Equal(75000, Assert.Single(await SalesAsync(s)).TotalCents);
        await RefusedAsync(() => InvoiceAsync(s, input));
        await s.CheckAsync();
    }

    [Fact]
    public async Task Voiding_or_changing_an_invoice_puts_the_work_back()
    {
        await using var s = await Shop.OpenAsync();
        var id = await MakeAsync(s, 0, ("Design", 1, 600, false), ("Build", 1, 400, false));
        var first = await BillAsync(s, id, percent: 50);
        var input = await StageAsync(s, id);
        var second = await InvoiceAsync(s, input);
        await RefusedAsync(() => StageAsync(s, id));
        // Taking a line off the second invoice leaves it to bill again.
        await s.SellAsync(x => x.UpdateAsync(TransactionType.Invoice, second, input with { Number = "1002", Lines = [input.Lines[0]], Version = 1 }, "t"));
        var left = await StageAsync(s, id);
        Assert.Equal([(2, 200m)], left.Lines.Select(l => (l.EstimateLine!.Value, l.Rate)));
        await s.SellAsync(x => x.VoidAsync(TransactionType.Invoice, first, 1, "t", null));
        left = await StageAsync(s, id);
        Assert.Equal([(1, 300m), (2, 400m)], left.Lines.Select(l => (l.EstimateLine!.Value, l.Rate)));
        await InvoiceAsync(s, left);
        Assert.Equal(100000, (await SalesAsync(s)).Sum(x => x.TotalCents));
        await s.CheckAsync();
    }

    [Fact]
    public async Task An_estimate_is_fixed_once_it_is_billed()
    {
        await using var s = await Shop.OpenAsync();
        var id = await MakeAsync(s, 0, ("Design", 1, 600, false));
        var invoice = await BillAsync(s, id, percent: 50);
        var version = (await LoadAsync(s, id)).Version;
        await RefusedAsync(() => DoAsync(s, e => e.SaveAsync(id, Input(s, 0, ("Design", 1, 500, false)) with { Number = "E-1001", Version = version }, "t")));
        await RefusedAsync(() => DoAsync(s, e => e.AnswerAsync(id, version, EstimateAnswer.Declined, Date, "t")));
        await RefusedAsync(() => DoAsync(s, e => e.DeleteAsync(id, version, "t")));
        await RefusedAsync(() => DoAsync(s, e => e.MakeProjectAsync(id, version, new(s.Acme, "Web", ProjectBilling.Fixed, null, 600, null, null, ""), Date, "t")));

        await s.SellAsync(x => x.VoidAsync(TransactionType.Invoice, invoice, 1, "t", null));
        await DoAsync(s, e => e.SaveAsync(id, Input(s, 0, ("Design", 1, 500, false)) with { Number = "E-1001", Version = version }, "t"));
        var saved = await LoadAsync(s, id);
        Assert.Equal((50000, EstimateAnswer.Waiting, version + 1), (saved.TotalCents, saved.Answer, saved.Version)); // the customer hasn't agreed to the new price
        await Assert.ThrowsAsync<StaleRecordException>(() => DoAsync(s, e => e.SaveAsync(id, Input(s, 0, ("Design", 1, 400, false)) with { Number = "E-1001", Version = version }, "t")));
        await RefusedAsync(() => DoAsync(s, e => e.DeleteAsync(id, version + 1, "t"))); // its void invoice still names it
        await s.CheckAsync();
    }

    [Fact]
    public async Task An_estimate_becomes_a_project_or_invoices_but_not_both()
    {
        await using var s = await Shop.OpenAsync();
        var id = await MakeAsync(s, 0, ("Design", 1, 600, false));
        ProjectInput input = new(s.Acme, "Web", ProjectBilling.Fixed, null, 600, null, null, "");
        await RefusedAsync(() => DoAsync(s, e => e.MakeProjectAsync(id, 1, input with { CustomerId = s.Globex }, Date, "t")));
        var project = await DoAsync(s, e => e.MakeProjectAsync(id, 1, input, Date, "t"));
        Assert.Equal(((int?)project, EstimateAnswer.Accepted), ((await LoadAsync(s, id)).ProjectId, (await LoadAsync(s, id)).Answer));
        await RefusedAsync(() => StageAsync(s, id));
        await RefusedAsync(() => DoAsync(s, e => e.MakeProjectAsync(id, 2, input with { Name = "Again" }, Date, "t")));
        await RefusedAsync(() => InvoiceAsync(s, new(s.Acme, "", Date, Date, "", "", "", 0, [new(null, "Design", 1, 600, s.Books.Id("Consulting Income"), false, EstimateLine: 1)], EstimateId: id)));
        await s.CheckAsync();

        // Deleting the unused project hands the estimate back.
        await ProjectTests.DoAsync(s, async p => { await p.DeleteAsync(project, "t"); return 0; });
        Assert.Null((await LoadAsync(s, id)).ProjectId);
        await BillAsync(s, id);
        await s.CheckAsync();
    }

    [Fact]
    public async Task A_declined_estimate_cannot_be_billed_until_it_is_accepted()
    {
        await using var s = await Shop.OpenAsync();
        var id = await MakeAsync(s, 0, ("Design", 1, 600, false));
        await DoAsync(s, e => e.AnswerAsync(id, 1, EstimateAnswer.Declined, Date, "t"));
        await RefusedAsync(() => StageAsync(s, id));
        await DoAsync(s, e => e.AnswerAsync(id, 2, EstimateAnswer.Accepted, Date, "t"));
        await StageAsync(s, id);
        await DoAsync(s, e => e.DeleteAsync(id, 3, "t"));
    }

    [Fact]
    public async Task Mistakes_on_the_form_are_refused()
    {
        await using var s = await Shop.OpenAsync();
        var good = Input(s, 0, ("Design", 1, 600, false));
        await DoAsync(s, e => e.SaveAsync(null, good with { Number = "Q-9" }, "t"));
        foreach (var bad in new[]
        {
            good with { Number = "Q-9" }, good with { Number = new('x', 41) }, good with { CustomerId = 99 }, good with { Lines = [] }, good with { DueDate = Date.AddDays(-1) },
            Input(s, 0, ("Free", 1, 0, false)), Input(s, 0, ("Less", -1, 5, false)), good with { Lines = [good.Lines[0] with { AccountId = s.Books.Id("Checking") }] }, good with { Lines = [good.Lines[0] with { ServiceId = 99 }] },
        }) await RefusedAsync(() => DoAsync(s, e => e.SaveAsync(null, bad, "t")));
        Assert.Equal("Q-10", await DoAsync(s, e => e.NextNumberAsync()));
    }

    [Theory]
    [InlineData(false, EstimateAnswer.Waiting, "2027-03-31", EstimateStatus.Draft)]
    [InlineData(true, EstimateAnswer.Waiting, "2027-03-31", EstimateStatus.Sent)] // good through its last day
    [InlineData(true, EstimateAnswer.Waiting, "2027-04-01", EstimateStatus.Expired)]
    [InlineData(true, EstimateAnswer.Accepted, "2027-04-01", EstimateStatus.Accepted)]
    [InlineData(false, EstimateAnswer.Declined, "2027-04-01", EstimateStatus.Declined)]
    public void Status_follows_the_dates_and_the_answer(bool sent, EstimateAnswer answer, string today, EstimateStatus status) =>
        Assert.Equal(status, EstimateService.StatusOf(new() { ExpiresOn = new(2027, 3, 31), SentAt = sent ? DateTime.UtcNow : null, Answer = answer }, false, DateOnly.Parse(today)));

    [Fact]
    public void Agreed_tax_is_used_only_when_rounding_is_the_whole_difference()
    {
        SalesAmount[] lines = [new(1, 100, true)];
        Assert.Equal(626, SalesRules.Calculate(lines, 6.25m, 6.26m).TaxCents);
        Assert.Equal(625, SalesRules.Calculate(lines, 6.25m, 6.31m).TaxCents);
        Assert.Equal(625, SalesRules.Calculate(lines, 6.25m, 0).TaxCents);
    }

    [Theory]
    [InlineData("UPDATE SalesLine SET Cents = Cents + 1 WHERE EstimateLine = 1")]
    [InlineData("UPDATE SalesLine SET EstimateLine = 9")]
    [InlineData("UPDATE EstimateLine SET Cents = Cents - 1")]
    public async Task Verify_notices_an_estimate_that_does_not_agree(string damage)
    {
        await using var s = await Shop.OpenAsync();
        await BillAsync(s, await MakeAsync(s, 0, ("Design", 1, 600, false)));
        await s.CheckAsync();
        await using var db = s.Books.Open();
        await db.Database.ExecuteSqlRawAsync(damage);
        Assert.Contains((await new ReportService(db).VerifyAsync()).Checks, c => !c.Passed && c.Name.StartsWith("Estimates"));
    }

    [Fact]
    public async Task An_estimate_can_be_emailed_accepted_and_billed_from_the_screen()
    {
        using var smtp = new FakeSmtp();
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var customer = await owner.PostAsync("/api/customers", new { name = "Globex", companyName = "Globex Corp", contactName = "Pat", email = "pat@globex.test", phone = "", billingAddress = "", notes = "", termId = (int?)null, isActive = true });
        var estimate = await owner.PostAsync("/api/estimates", new
        {
            customerId = customer.GetProperty("id").GetInt32(), number = "", date = "2026-01-05", dueDate = "2099-02-04", termName = "", billTo = "Globex Corp", message = "", taxPercent = 0m,
            lines = new object[] { new { serviceId = (int?)null, description = "Advice", quantity = 10m, rate = 150.5m, accountId = await owner.AccountAsync("Consulting Income"), taxable = false } },
        });
        var id = estimate.GetProperty("summary").GetProperty("id").GetInt32();
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Put, "/api/email/smtp", new { fromName = "Test Co", fromAddress = "me@acme.test", copyToSelf = false, host = "127.0.0.1", port = smtp.Port, user = "me", password = "secret" });
        var draft = await owner.GetAsync($"/api/estimates/{id}/email");
        Assert.Contains("$1,505.00 is attached.  It's good through February 4, 2099", draft.GetProperty("body").GetString());
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, $"/api/estimates/{id}/email", new { to = "pat@globex.test", cc = "", subject = "Estimate", body = "Hello" });
        Assert.Equal("Estimate E-1001.pdf", Assert.Single(Assert.Single(smtp.Messages).Attachments).ContentDisposition!.FileName);
        Assert.Equal("Sent", (await owner.GetAsync($"/api/estimates/{id}/emails"))[0].GetProperty("status").GetString());
        Assert.Equal("Sent", (await owner.GetAsync($"/api/estimates/{id}")).GetProperty("summary").GetProperty("status").GetString());
        // It was emailed, so it's kept on file.
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Delete, $"/api/estimates/{id}?version=1", null);

        var lines = await owner.PostAsync($"/api/estimates/{id}/draft", new { amount = (decimal?)null, percent = (decimal?)null });
        await owner.PostAsync("/api/invoices", new { customerId = lines.GetProperty("customerId").GetInt32(), number = "", date = "2026-02-05", dueDate = "2026-02-05", termName = "", billTo = "", message = "", taxPercent = 0m, lines = lines.GetProperty("lines"), estimateId = id });
        var done = (await owner.GetAsync($"/api/estimates/{id}")).GetProperty("summary");
        Assert.Equal(("Invoiced", 1505m, 0m), (done.GetProperty("status").GetString(), done.GetProperty("invoiced").GetDecimal(), done.GetProperty("left").GetDecimal()));
    }
}
