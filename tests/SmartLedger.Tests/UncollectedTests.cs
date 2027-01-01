using System.Net;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;
using Shop = SmartLedger.Tests.PaymentTests.Shop;

namespace SmartLedger.Tests;

/// <summary>Writing off what a customer will never pay.</summary>
public class UncollectedTests
{
    private static async Task<T> DoAsync<T>(Shop s, Func<LedgerDb, UncollectedService, Task<T>> work) { await using var db = s.Books.Open(); return await work(db, new UncollectedService(db, new LedgerService(db))); }
    private static Task<int> WriteOffAsync(Shop s, int invoice, decimal amount, string date = "2026-12-01", string note = "", string? reason = null) => DoAsync(s, (_, x) => x.WriteOffAsync(invoice, new(DateOnly.Parse(date), amount, note, reason), "t"));
    private static Task<SalesDocument> CreditAsync(Shop s, int invoice) => DoAsync(s, (db, _) => db.Sales.AsNoTracking().Include(x => x.Transaction).Include(x => x.Lines).SingleAsync(x => x.WritesOffId == invoice && !x.Transaction.IsVoid));
    private static async Task UndoAsync(Shop s, int invoice) { var c = await CreditAsync(s, invoice); await s.SellAsync(x => x.VoidAsync(TransactionType.CreditMemo, c.Id, c.Transaction.Version, "t", null)); }
    private static Task<LedgerException> RefusedAsync(Func<Task> work) => Assert.ThrowsAnyAsync<LedgerException>(work);

    /// <summary>A discount, two kinds of income, and sales tax, in amounts that never divide evenly.</summary>
    private static Task<int> TrickyAsync(Shop s, string date = "2026-03-01") => s.SellAsync(x => x.CreateAsync(TransactionType.Invoice, new(s.Acme, "", DateOnly.Parse(date), DateOnly.Parse(date), "", "", "", 7.125m,
        [new(null, "Advice", 1, 333.33m, s.Books.Id("Consulting Income"), true), new(null, "Free", 1, 0, s.Books.Id("Consulting Income"), false), new(null, "Travel", 1, 66.67m, s.Books.Id("Reimbursed Expense Income"), false), new(null, "Discount", -1, 20.01m, s.Books.Id("Consulting Income"), true)]), "t"));

    [Fact]
    public async Task Cash_basis_never_notices_a_write_off()
    {
        await using var s = await Shop.OpenAsync();
        var id = await TrickyAsync(s);
        var total = (await DoAsync(s, (db, _) => db.Sales.SingleAsync(x => x.Id == id))).TotalCents / 100m;
        Assert.Equal(402.31m, total); // 379.99 + 7.125% of 313.32, which is 22.32
        await s.PayAsync(s.Money("2026-04-01", 100.01m, "Checking", (id, 100.01m)));
        await s.PayAsync(s.Money("2026-05-01", 33.33m, "Checking", (id, 33.33m)));
        var before = await s.Books.BalancesAsync("2026-12-31", cash: true);
        await WriteOffAsync(s, id, total - 133.34m);
        Assert.Equal(before, await s.Books.BalancesAsync("2026-12-31", cash: true)); // every account, to the cent
        var accrual = await s.Books.BalancesAsync("2026-12-31", cash: false);
        Assert.Equal((133.34m, 0m), (accrual["Checking"], accrual.GetValueOrDefault("Accounts Receivable")));
        // On the accrual basis, what's left is exactly what was paid.
        Assert.Equal(-133.34m, accrual["Consulting Income"] + accrual["Reimbursed Expense Income"] + accrual["Sales Tax Payable"]);
        Assert.Equal(before["Consulting Income"], accrual["Consulting Income"]);
        // And nothing moved before the day it was written off.
        Assert.Equal(total - 133.34m, (await s.Books.BalancesAsync("2026-11-30", cash: false))["Accounts Receivable"]);
        await s.CheckAsync();
    }

    [Fact]
    public async Task A_split_that_lands_on_half_a_cent_still_cancels()
    {
        await using var s = await Shop.OpenAsync();
        // One cent toward two equal lines is half a cent each, so which line gets it has to be remembered.
        var id = await s.SellAsync(x => x.CreateAsync(TransactionType.Invoice, new(s.Acme, "", new(2026, 3, 1), new(2026, 3, 1), "", "", "", 0,
            [new(null, "Advice", 1, 1, s.Books.Id("Consulting Income"), false), new(null, "Travel", 1, 1, s.Books.Id("Reimbursed Expense Income"), false)]), "t"));
        await s.PayAsync(s.Money("2026-04-01", 0.01m, "Checking", (id, 0.01m)));
        var before = await s.Books.BalancesAsync("2026-12-31", cash: true);
        await WriteOffAsync(s, id, 1.99m);
        Assert.Equal(before, await s.Books.BalancesAsync("2026-12-31", cash: true));
        await s.CheckAsync();
    }

    [Fact]
    public async Task Any_mix_of_payments_leaves_cash_basis_alone()
    {
        var random = new Random(7);
        await using var s = await Shop.OpenAsync();
        for (var i = 0; i < 12; i++)
        {
            var id = await TrickyAsync(s, $"2026-0{1 + random.Next(6)}-10");
            var left = 402.31m;
            for (var n = random.Next(4); n > 0; n--)
            {
                var part = Math.Min(left - 0.01m, Money.FromCents(1 + random.Next(20000)));
                if (part <= 0) break;
                await s.PayAsync(s.Money($"2026-0{6 + random.Next(4)}-15", part, "Checking", (id, part)));
                left -= part;
            }
            var before = await s.Books.BalancesAsync("2026-12-31", cash: true);
            await WriteOffAsync(s, id, left);
            Assert.Equal(before, await s.Books.BalancesAsync("2026-12-31", cash: true));
        }
        Assert.Equal(0, (await s.Books.BalancesAsync("2026-12-31", cash: false)).GetValueOrDefault("Accounts Receivable"));
        await s.CheckAsync();
    }

    [Fact]
    public async Task The_write_off_keeps_the_project_and_the_tag()
    {
        await using var s = await Shop.OpenAsync();
        var (project, tag) = await DoAsync(s, async (db, _) =>
        {
            var (p, t) = (new Project { Name = "Site", CustomerId = s.Acme }, new Tag { Name = "Web" });
            db.Projects.Add(p); db.Tags.Add(t);
            await db.SaveChangesAsync();
            return (p.Id, t.Id);
        });
        var id = await s.SellAsync(x => x.CreateAsync(TransactionType.Invoice, new(s.Acme, "", new(2026, 3, 1), new(2026, 3, 1), "", "", "", 0, [new(null, "Work", 2, 100, s.Books.Id("Consulting Income"), false, project, TagId: tag)]), "t"));
        await WriteOffAsync(s, id, 200);
        var line = (await CreditAsync(s, id)).Lines.Single();
        Assert.Equal((project, tag, 20000L, "Written off: Work"), (line.ProjectId, line.TagId, line.Cents, line.Description));
        await DoAsync(s, async (db, _) =>
        {
            var r = await new ReportService(db).CreateAsync(ReportKind.ProfitAndLoss, new(new(2026, 12, 31), new(2026, 1, 1), false, TagId: tag));
            Assert.Equal(0, r.Rows.LastOrDefault(x => x.Texts[0] == "Net income (profit)")?.Values[0] ?? 0);
            return 0;
        });
        await s.CheckAsync();
    }

    [Fact]
    public async Task Undoing_it_puts_the_invoice_back()
    {
        await using var s = await Shop.OpenAsync();
        var id = await s.InvoiceAsync("2026-03-01", 500);
        var before = await s.Books.BalancesAsync("2026-12-31", cash: false);
        await WriteOffAsync(s, id, 500, note: " Out of business ");
        Assert.Equal(("WO-1001", "Out of business"), (await CreditAsync(s, id) is var c ? c.Transaction.Number : "", c.Message));
        await UndoAsync(s, id);
        Assert.Equal(before, await s.Books.BalancesAsync("2026-12-31", cash: false));
        // They paid part after all, and the rest is written off again.
        await s.PayAsync(s.Money("2026-12-05", 200, "Checking", (id, 200)));
        await WriteOffAsync(s, id, 300, "2026-12-05");
        Assert.Equal("WO-1001-2", (await CreditAsync(s, id)).Transaction.Number);
        Assert.Equal(-200, (await s.Books.BalancesAsync("2026-12-31", cash: true))["Consulting Income"]);
        // Ordinary numbers carry on as if the write-offs weren't there.
        Assert.Equal("CM-1001", await s.SellAsync(x => x.NextNumberAsync(TransactionType.CreditMemo)));
        await s.InvoiceAsync("2026-12-06", 1, type: TransactionType.CreditMemo);
        await WriteOffAsync(s, await s.InvoiceAsync("2026-12-06", 10), 10, "2026-12-06");
        Assert.Equal("CM-1002", await s.SellAsync(x => x.NextNumberAsync(TransactionType.CreditMemo)));
        await s.CheckAsync();
    }

    [Fact]
    public async Task What_makes_no_sense_is_refused()
    {
        await using var s = await Shop.OpenAsync();
        var id = await s.InvoiceAsync("2026-03-01", 500);
        await s.PayAsync(s.Money("2026-06-01", 200, "Checking", (id, 200)));
        await Assert.ThrowsAsync<StaleRecordException>(() => WriteOffAsync(s, id, 500)); // it was paid down since you looked
        await RefusedAsync(() => WriteOffAsync(s, id, 300, "2026-02-28")); // before the invoice
        await RefusedAsync(() => WriteOffAsync(s, id, 300, "2026-05-31")); // before the payment
        await RefusedAsync(() => WriteOffAsync(s, id, 300, DateTime.Today.AddDays(1).ToString("yyyy-MM-dd")));
        await RefusedAsync(() => WriteOffAsync(s, id, 300, note: new('x', 501)));
        await RefusedAsync(() => WriteOffAsync(s, 9999, 300));
        var credit = await s.InvoiceAsync("2026-03-01", 50, type: TransactionType.CreditMemo);
        await RefusedAsync(() => WriteOffAsync(s, credit, 50));
        await s.Books.CloseThroughAsync("2026-12-31");
        await RefusedAsync(() => WriteOffAsync(s, id, 300));
        await WriteOffAsync(s, id, 300, reason: "Accountant said so");
        await RefusedAsync(() => WriteOffAsync(s, id, 300)); // nothing is left
        await s.Books.CloseThroughAsync(null);
        var gone = await s.InvoiceAsync("2026-03-01", 5);
        await s.SellAsync(x => x.VoidAsync(TransactionType.Invoice, gone, 1, "t", null));
        await RefusedAsync(() => WriteOffAsync(s, gone, 5));
        await s.CheckAsync();
    }

    [Fact]
    public async Task A_written_off_invoice_is_locked_until_it_is_undone()
    {
        await using var s = await Shop.OpenAsync();
        var (id, other) = (await s.InvoiceAsync("2026-03-01", 500), await s.InvoiceAsync("2026-03-01", 70));
        await s.PayAsync(s.Money("2026-04-01", 100, "Checking", (id, 100)));
        await WriteOffAsync(s, id, 400);
        var paid = await DoAsync(s, (db, _) => db.Applications.Where(a => a.InvoiceId == id && a.Cents == 10000).Select(a => a.Id).SingleAsync());
        Assert.Contains("written off", (await RefusedAsync(() => s.SellAsync(async x => { await x.RemoveCreditAsync(paid, "t", null); return 0; }))).Message);
        var credit = await CreditAsync(s, id);
        SalesInput Same(int version, string number, decimal amount = 500) => new(s.Acme, number, new(2026, 3, 1), new(2026, 3, 1), "", "", "", 0, [new(null, "Work", 1, amount, s.Books.Id("Consulting Income"), false)], version);
        Assert.Contains("written off", (await RefusedAsync(() => s.SellAsync(x => x.UpdateAsync(TransactionType.Invoice, id, Same(1, "1001", 600), "t")))).Message);
        Assert.Contains("written off", (await RefusedAsync(() => s.SellAsync(x => x.VoidAsync(TransactionType.Invoice, id, 1, "t", null)))).Message);
        Assert.Contains("write-off", (await RefusedAsync(() => s.SellAsync(x => x.UpdateAsync(TransactionType.CreditMemo, credit.Id, Same(1, "WO-1001"), "t")))).Message);
        var applied = await DoAsync(s, (db, _) => db.Applications.Where(a => a.SourceId == credit.Id).Select(a => a.Id).SingleAsync());
        // Taking it off would leave credit the customer never earned.
        Assert.Contains("not credit the customer can use", (await RefusedAsync(() => s.SellAsync(async x => { await x.RemoveCreditAsync(applied, "t", null); return 0; }))).Message);
        await RefusedAsync(() => s.SellAsync(async x => { await x.ApplyCreditAsync(credit.Id, other, 70, new(2026, 12, 1), "t", null); return 0; }));
        await UndoAsync(s, id);
        await s.SellAsync(x => x.UpdateAsync(TransactionType.Invoice, id, Same(1, "1001", 600), "t"));
        await s.CheckAsync();
    }

    [Fact]
    public async Task Verify_notices_a_write_off_that_came_loose()
    {
        await using var s = await Shop.OpenAsync();
        var id = await s.InvoiceAsync("2026-03-01", 500);
        await WriteOffAsync(s, id, 500);
        await s.CheckAsync();
        await DoAsync(s, async (db, _) => { await db.Applications.ExecuteDeleteAsync(); Assert.Contains((await new ReportService(db).VerifyAsync()).Checks, c => !c.Passed && c.Name.StartsWith("Write-offs")); return 0; });
    }

    [Fact]
    public async Task The_screen_says_written_off_and_not_paid()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var (customer, id) = await PayLinkTests.InvoiceAsync(owner, date: "2027-01-01");
        var today = DateTime.Today.ToString("yyyy-MM-dd");
        var body = new { date = today, amount = 200m, note = "Gone" };
        var effect = (await owner.PostAsync($"/api/invoices/{id}/write-off/preview", body)).EnumerateArray().Select(e => (e.GetProperty("accountName").GetString(), e.GetProperty("debit").GetDecimal(), e.GetProperty("credit").GetDecimal()));
        Assert.Equal([("Accounts Receivable", 0m, 200m), ("Consulting Income", 200m, 0m)], effect);
        Assert.Equal(200m, (await owner.GetAsync($"/api/invoices/{id}")).GetProperty("balance").GetDecimal()); // only a preview
        var after = await owner.PostAsync($"/api/invoices/{id}/write-off", body);
        Assert.Equal(("WrittenOff", 0m, true), (after.GetProperty("status").GetString(), after.GetProperty("balance").GetDecimal(), after.GetProperty("applied")[0].GetProperty("isWriteOff").GetBoolean()));
        Assert.Equal("WrittenOff", (await owner.GetAsync("/api/invoices"))[0].GetProperty("status").GetString());
        var credit = (await owner.GetAsync("/api/credit-memos"))[0];
        Assert.Equal("WrittenOff", credit.GetProperty("status").GetString());
        Assert.Equal(id, (await owner.GetAsync($"/api/credit-memos/{credit.GetProperty("id").GetInt32()}")).GetProperty("writesOffId").GetInt32());
        Assert.DoesNotContain("PAID", await PayLinkTests.PdfAsync(owner, $"/api/invoices/{id}/pdf"));
    }
}
