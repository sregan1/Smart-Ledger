using System.Net;
using Microsoft.EntityFrameworkCore;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Tests;

/// <summary>Receipts: what's found in the words, which charge is suggested, and what's still missing.</summary>
public class ReceiptTests
{
    private static readonly DateOnly Today = new(2027, 3, 20);
    private static ReceiptFacts Read(string text) => ReceiptText.Read(text, Today);

    [Theory]
    [InlineData("Subtotal 10.00\nTax 0.83\nTotal 10.83", 1083)]
    [InlineData("TOTAL\n42.10", 4210)] // the amount is on the next line
    [InlineData("Cash 50.00\nChange 39.17\nTotal 10.83", 1083)]
    [InlineData("Total savings 99.00\nTotal 12.50", 1250)]
    [InlineData("Sub-Total: $1,200.00\nGrand Total: $1,299.00\nTotal tax 99.00", 129900)]
    [InlineData("Amount paid $59.99\nSubtotal $59.99", 5999)]
    [InlineData("Total (RM): 9. 00\nCHANGE 00", 900)] // a gap from the photo
    [InlineData("Total 8 .75", 875)]
    [InlineData("Coffee 4.50\nBagel 3.25", 450)] // no total, so the largest
    [InlineData("Thank you\nOrder 12345", null)]
    [InlineData("Version 1.10.2\nRate 8.25%\nCall 555.12.34", null)] // not money
    [InlineData("Total 0.00", null)]
    public void The_total_is_found(string text, int? cents) => Assert.Equal(cents, (int?)Read(text).Total);

    [Theory]
    [InlineData("Date: 03/14/2027", "2027-03-14")]
    [InlineData("3/4/27 6:12 PM", "2027-03-04")]
    [InlineData("2027-02-28", "2027-02-28")]
    [InlineData("March 5, 2027", "2027-03-05")]
    [InlineData("Paid on Dec 31st 2026", "2026-12-31")]
    [InlineData("5 Mar 2027", "2027-03-05")]
    [InlineData("25/12/2026", "2026-12-25")] // can only be day first
    [InlineData("1 1/03/2026", "2026-11-03")] // how Windows reads 11/03
    [InlineData("1 0/1 1/2026", "2026-10-11")]
    [InlineData("Lane 5 1/03/2027", "2027-01-03")]
    [InlineData("02/30/2027", null)]
    [InlineData("01/01/2031", null)] // not yet
    [InlineData("01/01/1999", null)]
    [InlineData("Exp 03/28\nPhone 555-12-3456", null)]
    public void The_date_is_found(string text, string? date) => Assert.Equal(date is null ? null : DateOnly.Parse(date), Read(text).Date);

    [Fact]
    public void A_match_needs_the_exact_amount_and_a_second_reason()
    {
        const string text = "ADOBE INC\nMarch 5, 2027\nSubtotal 55.00\nTotal 59.99";
        int Fit(long cents, string date, string name) => ReceiptText.Fit(Read(text), text, cents, DateOnly.Parse(date), name);
        Assert.Equal(0, Fit(6000, "2027-03-05", "Adobe")); // a cent off is a different charge
        Assert.True(Fit(5999, "2027-03-05", "") >= ReceiptText.GoodFit);
        Assert.True(Fit(5999, "2027-03-08", "") >= ReceiptText.GoodFit); // posted late
        Assert.True(Fit(5999, "2027-03-05", "Adobe") > Fit(5999, "2027-03-05", "Zoom"));
        Assert.True(Fit(5999, "2027-03-05", "") > Fit(5999, "2027-03-09", ""));
        Assert.True(Fit(5999, "2027-04-05", "Zoom") < ReceiptText.GoodFit); // next month's charge of the same amount
        Assert.True(Fit(5500, "2027-03-20", "") < ReceiptText.GoodFit); // the subtotal, weeks later
        Assert.True(ReceiptText.Fit(Read("Total 20.00"), "Total 20.00", 2000, Today, "Corner Store") < ReceiptText.GoodFit); // only the amount
    }

    private static async Task<int> SpendAsync(TestBooks b, string date, decimal amount, string vendor = "", string account = "Credit Card", bool refund = false)
    {
        await using var db = b.Open();
        int? vendorId = null;
        if (vendor != "")
        {
            var v = await db.Vendors.SingleOrDefaultAsync(x => x.Name == vendor);
            if (v is null) { db.Vendors.Add(v = new Vendor { Name = vendor }); await db.SaveChangesAsync(); }
            vendorId = v.Id;
        }
        return await new SpendingService(db, new(db)).CreateAsync(new ExpenseInput(DateOnly.Parse(date), vendorId, b.Id(account), refund, "", "", [new(b.Id("Office Supplies"), "", amount)]), "t");
    }
    private static async Task<T> DoAsync<T>(TestBooks b, Func<ReceiptService, Task<T>> run) { await using var db = b.Open(); var ledger = new LedgerService(db); return await run(new(db, new(db, ledger), ledger)); }
    private static Task DoAsync(TestBooks b, Func<ReceiptService, Task> run) => DoAsync(b, async s => { await run(s); return 0; });
    private static byte[] Png(byte last) => [.. ApiTests.TinyPng, last];

    [Fact]
    public async Task The_right_charge_is_suggested_and_attached_only_when_confirmed()
    {
        await using var b = await TestBooks.CreateAsync();
        var february = await SpendAsync(b, "2027-02-05", 59.99m, "Adobe");
        var march = await SpendAsync(b, "2027-03-06", 59.99m, "Adobe");
        await SpendAsync(b, "2027-03-05", 12m, "Cafe");
        var id = await DoAsync(b, s => s.AddAsync(@"C:\scans\adobe.png", Png(1), "ADOBE INC\nMarch 5, 2027\nTotal 59.99"));

        var waiting = Assert.Single(await DoAsync(b, s => s.ListAsync(Today)));
        Assert.Equal(("adobe.png", 59.99m, new DateOnly(2027, 3, 5), true), (waiting.Name, waiting.Total, waiting.Date, waiting.WasRead));
        Assert.Equal([(march, true), (february, false)], waiting.Matches.Select(m => (m.ExpenseId, m.IsLikely)));
        await using (var db = b.Open()) Assert.Empty(await db.Attachments.ToListAsync());

        await DoAsync(b, s => s.AttachAsync(id, march, "t"));
        Assert.Empty(await DoAsync(b, s => s.ListAsync(Today)));
        await using (var db = b.Open())
        {
            var file = await db.Attachments.SingleAsync();
            Assert.Equal((march, "adobe.png", "image/png"), (file.TransactionId, file.Name, file.ContentType));
            Assert.Equal(Png(1), file.Data);
            Assert.Contains(await db.Audit.ToListAsync(), a => a.Action == "Attached" && a.EntityId == march);
            Assert.True((await new ReportService(db).VerifyAsync()).Passed);
        }
        // It can't go in twice, and a charge that has one isn't suggested again.
        Assert.Contains("already with", (await Assert.ThrowsAsync<LedgerException>(() => DoAsync(b, s => s.AddAsync("again.png", Png(1), null)))).Message);
        await DoAsync(b, s => s.AddAsync("second.png", Png(2), "ADOBE INC\nMarch 5, 2027\nTotal 59.99"));
        Assert.Contains("already waiting", (await Assert.ThrowsAsync<LedgerException>(() => DoAsync(b, s => s.AddAsync("second copy.png", Png(2), null)))).Message);
        Assert.Equal([(february, false, false), (march, false, true)], (await DoAsync(b, s => s.ListAsync(Today))).Single().Matches.Select(m => (m.ExpenseId, m.IsLikely, m.HasReceipt)));
        await Assert.ThrowsAsync<RecordNotFoundException>(() => DoAsync(b, s => s.AttachAsync(id, february, "t")));
    }

    [Fact]
    public async Task Two_equal_charges_are_left_for_you_to_choose()
    {
        await using var b = await TestBooks.CreateAsync();
        var (one, two) = (await SpendAsync(b, "2027-03-05", 25m, "Lyft"), await SpendAsync(b, "2027-03-05", 25m, "Lyft"));
        var id = await DoAsync(b, s => s.AddAsync("ride.png", Png(1), "Lyft\n3/5/2027\nTotal $25.00"));
        var matches = (await DoAsync(b, s => s.ListAsync(Today))).Single().Matches;
        Assert.Equal([(one, false), (two, false)], matches.Select(m => (m.ExpenseId, m.IsLikely)));
        await using (var db = b.Open()) await new SpendingService(db, new(db)).VoidAsync(two, 1, "t", null);
        Assert.Equal([(one, true)], (await DoAsync(b, s => s.ListAsync(Today))).Single().Matches.Select(m => (m.ExpenseId, m.IsLikely)));
        await Assert.ThrowsAsync<LedgerException>(() => DoAsync(b, s => s.AttachAsync(id, two, "t")));
        Assert.Single(await DoAsync(b, s => s.ListAsync(Today))); // still here after a refusal

        // Nothing readable is still kept.
        await DoAsync(b, s => s.AddAsync("blurry.png", Png(2), null));
        Assert.Equal((false, null, 0), (await DoAsync(b, s => s.ListAsync(Today))).Where(r => r.Name == "blurry.png").Select(r => (r.WasRead, r.Total, r.Matches.Count)).Single());
    }

    [Fact]
    public async Task Charges_without_a_receipt_are_listed_until_dealt_with()
    {
        await using var b = await TestBooks.CreateAsync();
        async Task<string> Missing() => string.Join(" ", (await DoAsync(b, s => s.MissingAsync(new(2027, 3, 1), new(2027, 3, 31)))).Select(m => m.Amount));
        async Task<List<(TaskKind, int)>> Tasks() { await using var db = b.Open(); return [.. (await new ReportService(db).MonthEndAsync(2027, 3)).Tasks.Where(t => t.Kind is TaskKind.Receipts or TaskKind.MissingReceipts).Select(t => (t.Kind, t.Count))]; }
        var big = await SpendAsync(b, "2027-03-02", 300m);
        await SpendAsync(b, "2027-03-03", 75m);
        await SpendAsync(b, "2027-03-04", 74.99m);
        await SpendAsync(b, "2027-03-05", 90m, account: "Checking");
        await SpendAsync(b, "2027-03-06", 500m, refund: true);
        await SpendAsync(b, "2027-02-28", 400m);
        Assert.Equal("90 75 300", (await Missing()).Replace(".00", ""));
        Assert.Empty(await Tasks()); // you don't keep receipts here yet, so you aren't asked

        await DoAsync(b, async s => { await s.AttachAsync(await s.AddAsync("a.png", Png(1), null), big, "t"); });
        Assert.Equal("90 75", (await Missing()).Replace(".00", ""));
        Assert.Equal([(TaskKind.Receipts, 0), (TaskKind.MissingReceipts, 2)], await Tasks());
        await using (var db = b.Open())
        {
            var report = await new ReportService(db).CreateAsync(ReportKind.MissingReceipts, new(new(2027, 3, 31), new(2027, 3, 1)));
            Assert.Equal((3, "2 charges", 165m, ""), (report.Rows.Count, report.Rows[^1].Texts[^1], report.Rows[^1].Values[0], report.Basis));
        }
        await DoAsync(b, s => s.SetLeastAsync(80m));
        Assert.Equal("90", (await Missing()).Replace(".00", ""));
        var fee = (await DoAsync(b, s => s.MissingAsync(new(2027, 3, 1), new(2027, 3, 31)))).Single().ExpenseId;
        await DoAsync(b, s => s.SetNeededAsync(fee, false));
        Assert.Equal("", await Missing());
        await DoAsync(b, s => s.SetNeededAsync(fee, true));
        Assert.Equal("90", (await Missing()).Replace(".00", ""));
        await Assert.ThrowsAsync<LedgerException>(() => DoAsync(b, s => s.SetLeastAsync(-1m)));
    }

    [Fact]
    public async Task A_pdf_is_read_as_it_arrives_and_anything_else_is_refused()
    {
        await using var server = new TestServer();
        var client = await server.SetUpAsync();
        using var made = new MemoryStream();
        PdfSharp.Fonts.GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        var pdf = new PdfDocument();
        using (var page = XGraphics.FromPdfPage(pdf.AddPage()))
        {
            var font = new XFont("Arial", 12);
            foreach (var (text, y) in new[] { ("Northwind Hosting", 40), ("Invoice date: March 5, 2026", 60), ("Hosting plan", 100), ("Subtotal", 120), ("Total", 140) }) page.DrawString(text, font, XBrushes.Black, 40, y);
            foreach (var (text, y) in new[] { ("$40.00", 100), ("$40.00", 120), ("$43.30", 140) }) page.DrawString(text, font, XBrushes.Black, 400, y);
        }
        pdf.Save(made);
        await client.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, "/api/receipts?name=host.pdf", made.ToArray());
        var receipt = Assert.Single((await client.GetAsync("/api/receipts")).EnumerateArray());
        Assert.Equal((43.30m, "2026-03-05", true), (receipt.GetProperty("total").GetDecimal(), receipt.GetProperty("date").GetString(), receipt.GetProperty("wasRead").GetBoolean()));
        Assert.Equal(made.ToArray(), await client.BytesAsync($"/api/receipts/{receipt.GetProperty("id").GetInt32()}/file"));

        await client.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/receipts?name=page.pdf", "<html><script>"u8.ToArray());
        await client.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/receipts?name=empty.pdf", Array.Empty<byte>());
        await client.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, "/api/receipts?name=broken.pdf", "%PDF-1.7 and then nothing"u8.ToArray()); // kept, though it can't be read
        Assert.Equal(2, (await client.GetAsync("/api/receipts")).GetArrayLength());
        Assert.Empty(Directory.GetFiles(server.Root, "read-*"));
    }
}
