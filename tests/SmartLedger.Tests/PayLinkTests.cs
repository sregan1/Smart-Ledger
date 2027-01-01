using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using SmartLedger.Core;
using SmartLedger.Data;
using Shop = SmartLedger.Tests.PaymentTests.Shop;

namespace SmartLedger.Tests;

/// <summary>The "pay online" link, and the customer's purchase order number.</summary>
public class PayLinkTests
{
    private const string Usual = "https://pay.example.com/acme", Own = "https://pay.example.com/big-one";

    /// <summary>A $200 invoice for a new customer.</summary>
    internal static async Task<(int Customer, int Invoice)> InvoiceAsync(ApiClient owner, string? payLink = null, string po = "", string date = "2026-12-01")
    {
        var customer = (await owner.PostAsync("/api/customers", new { name = $"Acme {Guid.NewGuid():N}", companyName = "", contactName = "Pat", email = "pat@acme.test", phone = "", billingAddress = "", notes = "", termId = (int?)null, isActive = true })).GetProperty("id").GetInt32();
        return (customer, (await owner.PostAsync("/api/invoices", await BodyAsync(owner, customer, payLink, po, date))).GetProperty("id").GetInt32());
    }
    private static async Task<object> BodyAsync(ApiClient owner, int customer, string? payLink, string po, string date = "2027-01-05", int version = 0, string number = "") => new
    {
        customerId = customer, number, date, dueDate = date, termName = "", billTo = "Acme", message = "", taxPercent = 0m, payLink, poNumber = po, version,
        lines = new[] { new { serviceId = (int?)null, description = "Advice", quantity = 1m, rate = 200m, accountId = await owner.AccountAsync("Consulting Income"), taxable = false } },
    };
    private static Task SetUsualAsync(ApiClient owner, string link) => owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Put, "/api/company/invoicing", new { salesTaxName = "", salesTaxPercent = 0m, invoiceMessage = "", payLink = link });
    private static async Task<string> UrlAsync(ApiClient owner, int id) => (await owner.GetAsync($"/api/invoices/{id}")).GetProperty("payUrl").GetString()!;
    private static async Task<string> EmailAsync(ApiClient owner, string url) => (await owner.GetAsync(url)).GetProperty("body").GetString()!;

    /// <summary>A PDF draws a line in pieces, so spaces mean nothing.</summary>
    private static string Squash(string text) => Regex.Replace(text, "\\s+", "");

    /// <summary>The words a PDF shows, without spaces, and where its links go.</summary>
    internal static async Task<string> PdfAsync(ApiClient owner, string url)
    {
        using var document = PdfReader.Open(new MemoryStream(await owner.BytesAsync(url)), PdfDocumentOpenMode.Modify);
        static PdfDictionary? Dictionary(PdfItem? item) => (item is PdfSharp.Pdf.Advanced.PdfReference r ? r.Value : item) as PdfDictionary;
        var words = new StringBuilder();
        foreach (var page in document.Pages.Cast<PdfPage>())
        {
            var fonts = Dictionary(page.Resources.Elements["/Font"])!;
            // Plain letters are written as they are.  A font with other letters writes numbers, and says which letter each one is.
            var letters = fonts.Elements.Keys.ToDictionary(k => k, k => Dictionary(Dictionary(fonts.Elements[k])!.Elements["/ToUnicode"]) is not { } map ? null
                : Regex.Matches(Encoding.Latin1.GetString(map.Stream.UnfilteredValue), "<([0-9A-Fa-f]{4})>\\s*<([0-9A-Fa-f]{4})>\\s*<([0-9A-Fa-f]{4})>").ToDictionary(m => m.Groups[1].Value.ToUpperInvariant(), m => ((char)Convert.ToInt32(m.Groups[3].Value, 16)).ToString()));
            Dictionary<string, string>? now = null;
            foreach (Match m in Regex.Matches(Encoding.Latin1.GetString(page.Contents.CreateSingleContent().Stream.UnfilteredValue), @"(/F\d+) [\d.-]+ Tf|<([0-9A-Fa-f]+)>\s*Tj|\(((?:\\.|[^\\)])*)\)\s*Tj"))
            {
                if (m.Groups[1].Success) now = letters[m.Groups[1].Value];
                else if (m.Groups[3].Success) words.Append(Regex.Unescape(m.Groups[3].Value)).Append(' ');
                else { foreach (var c in m.Groups[2].Value.ToUpperInvariant().Chunk(4)) words.Append(now!.GetValueOrDefault(new(c), "?")); words.Append(' '); }
            }
            for (var i = 0; i < page.Annotations.Count; i++) words.Append(" [").Append(Dictionary(page.Annotations[i].Elements["/A"])?.Elements.GetString("/URI")).Append(']');
        }
        return Squash(words.ToString());
    }

    [Fact]
    public void Only_a_real_secure_address_is_taken()
    {
        Assert.Equal("", PayLinks.Check("  "));
        Assert.Equal("https://buy.stripe.com/abc?x=1", PayLinks.Check(" https://buy.stripe.com/abc?x=1 "));
        foreach (var bad in new[] { "buy.stripe.com/abc", "http://buy.stripe.com/abc", "javascript:alert(1)", "https://localhost/pay", "https://me:pw@pay.example.com/", "https://pay.example.com/a b", "https://pay.example.com/\nBcc: x", $"https://pay.example.com/{new string('a', 500)}" })
            Assert.Throws<LedgerException>(() => PayLinks.Check(bad));
    }

    [Fact]
    public void The_link_goes_after_what_is_owed()
    {
        Assert.Equal("Hi,\n\nYou owe $5.\n\nPay online: https://x.co/1\n\nThanks", PayLinks.AddTo("Hi,\r\n\r\nYou owe $5.\r\n\r\nThanks", "https://x.co/1"));
        Assert.Equal("You owe $5.\n\nPay online: https://x.co/1", PayLinks.AddTo("You owe $5.", "https://x.co/1"));
        Assert.Equal("Pay at https://x.co/1", PayLinks.AddTo("Pay at https://x.co/1", "https://x.co/1")); // your own wording already has it
        Assert.Equal("Hi", PayLinks.AddTo("Hi", ""));
    }

    [Fact]
    public async Task An_invoice_follows_the_usual_link_unless_it_has_its_own()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var (_, before) = await InvoiceAsync(owner);
        Assert.Equal("", await UrlAsync(owner, before));
        Assert.DoesNotContain("Payonline", await PdfAsync(owner, $"/api/invoices/{before}/pdf") + Squash(await EmailAsync(owner, $"/api/invoices/{before}/email")));

        await SetUsualAsync(owner, $" {Usual} ");
        Assert.Equal(Usual, (await owner.GetAsync("/api/company")).GetProperty("payLink").GetString());
        var (customer, own) = await InvoiceAsync(owner, Own);
        var (_, none) = await InvoiceAsync(owner, "");
        Assert.Equal((Usual, Own, ""), (await UrlAsync(owner, before), await UrlAsync(owner, own), await UrlAsync(owner, none))); // an older invoice follows along
        var pdf = await PdfAsync(owner, $"/api/invoices/{own}/pdf");
        Assert.Contains("Payonline:pay.example.com/big-one", pdf);
        Assert.Contains($"[{Own}]", pdf); // it can be clicked
        Assert.DoesNotContain("Payonline", await PdfAsync(owner, $"/api/invoices/{none}/pdf"));
        Assert.Contains($"\n\nPay online: {Own}\n\n", await EmailAsync(owner, $"/api/invoices/{own}/email"));
        Assert.DoesNotContain("Pay online", await EmailAsync(owner, $"/api/invoices/{none}/email"));
        // A reminder needs it most of all.
        Assert.Contains(Own, (await owner.GetAsync($"/api/reminders/{own}")).GetProperty("email").GetProperty("body").GetString());

        // Once it's paid, there's nothing left to pay online.
        await owner.PostAsync("/api/payments", new { customerId = customer, date = "2027-01-06", amount = 200m, method = "Ach", reference = "", accountId = await owner.AccountAsync("Checking"), memo = "", applied = new[] { new { invoiceId = own, amount = 200m } } });
        Assert.Equal("", await UrlAsync(owner, own));
        Assert.DoesNotContain("Payonline", await PdfAsync(owner, $"/api/invoices/{own}/pdf") + Squash(await EmailAsync(owner, $"/api/invoices/{own}/email")));

        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Put, "/api/company/invoicing", new { salesTaxName = "", salesTaxPercent = 0m, invoiceMessage = "", payLink = "http://pay.example.com" });
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/invoices", await BodyAsync(owner, customer, "javascript:alert(1)", ""));
        await SetUsualAsync(owner, "");
        Assert.Equal("", await UrlAsync(owner, before));
    }

    [Fact]
    public async Task A_credit_memo_and_a_receipt_never_ask_for_money()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        await SetUsualAsync(owner, Usual);
        var (customer, _) = await InvoiceAsync(owner);
        var credit = await owner.PostAsync("/api/credit-memos", await BodyAsync(owner, customer, Own, ""));
        var receipt = await owner.PostAsync("/api/sales-receipts", new { sale = await BodyAsync(owner, customer, Own, ""), method = "Card", reference = "", accountId = await owner.AccountAsync("Checking") });
        foreach (var (url, sale) in new[] { ("credit-memos", credit), ("invoices", receipt) })
        {
            Assert.Equal("", sale.GetProperty("payUrl").GetString());
            Assert.DoesNotContain("Payonline", await PdfAsync(owner, $"/api/{url}/{sale.GetProperty("id").GetInt32()}/pdf") + Squash(await EmailAsync(owner, $"/api/{url}/{sale.GetProperty("id").GetInt32()}/email")));
        }
    }

    [Fact]
    public async Task A_purchase_order_number_is_printed_and_kept()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var (customer, id) = await InvoiceAsync(owner, po: " PO-7731 ");
        Assert.Equal("PO-7731", (await owner.GetAsync($"/api/invoices/{id}")).GetProperty("poNumber").GetString());
        Assert.Equal("PO-7731", (await owner.GetAsync("/api/invoices"))[0].GetProperty("poNumber").GetString());
        Assert.Contains("YourPOPO-7731", await PdfAsync(owner, $"/api/invoices/{id}/pdf"));
        await owner.ExpectAsync(HttpStatusCode.OK, HttpMethod.Put, $"/api/invoices/{id}", await BodyAsync(owner, customer, null, "", version: 1, number: "1001"));
        Assert.DoesNotContain("YourPO", await PdfAsync(owner, $"/api/invoices/{id}/pdf"));
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/invoices", await BodyAsync(owner, customer, null, new('9', 61)));

        // An estimate hands its number on to the invoice.
        var estimate = await owner.PostAsync("/api/estimates", await BodyAsync(owner, customer, null, "PO-88"));
        var one = estimate.GetProperty("summary").GetProperty("id").GetInt32();
        Assert.Contains("YourPOPO-88", await PdfAsync(owner, $"/api/estimates/{one}/pdf"));
        Assert.Equal("PO-88", (await owner.PostAsync($"/api/estimates/{one}/draft", new { amount = (decimal?)null, percent = (decimal?)null })).GetProperty("poNumber").GetString());
    }

    [Fact]
    public async Task A_recurring_invoice_carries_both()
    {
        await using var s = await Shop.OpenAsync();
        await using var db = s.Books.Open();
        var ledger = new LedgerService(db);
        var service = new RecurringService(db, ledger, new SalesService(db, ledger));
        foreach (var (name, link) in new[] { ("Own", (string?)Own), ("None", ""), ("Usual", null) })
            await service.SaveAsync(null, new(Every.Month, null, true, new(s.Acme, name, new(2026, 12, 1), new(2026, 12, 1), "", "", "", 0, [new(null, "Support", 1, 100, s.Books.Id("Consulting Income"), false)], PoNumber: "PO-5", PayLink: link)), "t");
        await service.RunAsync(new(2026, 12, 1));
        var made = await db.RecurringRuns.AsNoTracking().OrderBy(r => r.RecurringInvoiceId).Select(r => new { r.Invoice!.PoNumber, r.Invoice.PayLink }).ToListAsync();
        Assert.Equal([("PO-5", Own), ("PO-5", ""), ("PO-5", null)], made.Select(m => (m.PoNumber, m.PayLink)));
        await Assert.ThrowsAnyAsync<LedgerException>(() => service.SaveAsync(null, new(Every.Month, null, true, new(s.Acme, "Bad", new(2026, 12, 1), new(2026, 12, 1), "", "", "", 0, [new(null, "Support", 1, 100, s.Books.Id("Consulting Income"), false)], PayLink: "ftp://x.y")), "t"));
    }
}
