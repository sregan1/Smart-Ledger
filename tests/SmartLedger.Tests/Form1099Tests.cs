using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Tests;

public class Form1099Tests
{
    private static async Task<(int Ana, int Bo, int Store)> VendorsAsync(TestBooks b)
    {
        await using var db = b.Open();
        Vendor ana = new() { Name = "Ana", Is1099 = true, Address = "1 Elm St\nTroy, NY 12180\n" }, bo = new() { Name = "Bo", Is1099 = true }, store = new() { Name = "Store" };
        db.Vendors.AddRange(ana, bo, store);
        await db.SaveChangesAsync();
        return (ana.Id, bo.Id, store.Id);
    }
    private static async Task<int> SpendAsync(TestBooks b, int vendor, string from, string date, bool refund, params (string Account, decimal Amount)[] lines)
    {
        await using var db = b.Open();
        return await new SpendingService(db, new(db)).CreateAsync(new ExpenseInput(DateOnly.Parse(date), vendor, b.Id(from), refund, "", "", [.. lines.Select(l => new ExpenseLineInput(b.Id(l.Account), "", l.Amount))]), "t");
    }
    private static async Task<Report> ReportAsync(TestBooks b, int year, bool detail = false)
    {
        await using var db = b.Open();
        return await new ReportService(db).CreateAsync(ReportKind.Form1099, new(new(year, 12, 31), new(year, 1, 1), Detail: detail));
    }
    private static List<(string, decimal?, decimal?)> Lines(Report r) => [.. r.Rows.Where(x => x.Kind != ReportRowKind.Detail).Select(x => (x.Kind == ReportRowKind.Total ? "Total" : x.Texts[0], x.Values[0], x.Values[1]))];

    [Fact]
    public async Task Only_marked_vendors_count_and_card_payments_are_kept_apart()
    {
        await using var b = await TestBooks.CreateAsync();
        var (ana, bo, store) = await VendorsAsync(b);
        await SpendAsync(b, ana, "Checking", "2027-01-01", false, ("Subcontractors", 1000.10m), ("Rent", 500));
        await SpendAsync(b, ana, "Savings", "2027-12-31", false, ("Subcontractors", 0.25m));
        await SpendAsync(b, ana, "Credit Card", "2027-06-01", false, ("Subcontractors", 300));
        await SpendAsync(b, ana, "Checking", "2027-07-01", true, ("Subcontractors", 100));
        await SpendAsync(b, ana, "Credit Card", "2027-07-02", true, ("Subcontractors", 50));
        await SpendAsync(b, bo, "Credit Card", "2027-03-01", false, ("Subcontractors", 5000));
        await SpendAsync(b, store, "Checking", "2027-03-01", false, ("Office Supplies", 9000));
        // The days just outside the year, and one that was voided.
        await SpendAsync(b, ana, "Checking", "2026-12-31", false, ("Subcontractors", 7));
        await SpendAsync(b, ana, "Checking", "2028-01-01", false, ("Subcontractors", 8));
        var gone = await SpendAsync(b, ana, "Checking", "2027-05-01", false, ("Subcontractors", 9));
        await using (var db = b.Open()) await new SpendingService(db, new(db)).VoidAsync(gone, 1, "t", null);

        // Ana by bank: 1,000.10 + 500 + 0.25 - 100.  By card: 300 - 50.
        var report = await ReportAsync(b, 2027);
        Assert.Equal([("Ana", 1400.35m, 250m), ("Bo", null, 5000m), ("Total", 1400.35m, 5250m)], Lines(report));
        Assert.Equal(["Ana", "1 Elm St, Troy, NY 12180", "Subcontractors, Rent"], report.Rows[0].Texts);
        Assert.Equal(2, report.Columns.Count);
        Assert.Equal("", report.Basis);

        var detail = await ReportAsync(b, 2027, true);
        Assert.Equal(Lines(report), Lines(detail));
        Assert.Equal(6, detail.Rows.Count(r => r.Kind == ReportRowKind.Detail));
        Assert.All(detail.Rows.Where(r => r.Kind == ReportRowKind.Detail), r => Assert.NotNull(r.TransactionId));
        Assert.Equal([("Ana", 7m, null), ("Total", 7m, 0m)], Lines(await ReportAsync(b, 2026)));
        Assert.Empty((await ReportAsync(b, 2025)).Rows);
    }

    [Fact]
    public async Task A_bill_counts_when_the_money_is_sent()
    {
        await using var b = await TestBooks.CreateAsync();
        var (ana, _, _) = await VendorsAsync(b);
        async Task<T> Do<T>(Func<BillService, Task<T>> work) { await using var db = b.Open(); return await work(new(db, new(db))); }
        Task<int> Bill(bool credit, string date, decimal amount, string account) => Do(s => s.CreateAsync(new(ana, credit, "", DateOnly.Parse(date), DateOnly.Parse(date), "", [new(b.Id(account), "", amount)]), "t"));
        Task<int> Pay(string from, string date, params BillShareInput[] on) => Do(s => s.PayAsync(new(DateOnly.Parse(date), b.Id(from), "", "", on), "t"));
        var (first, second) = (await Bill(false, "2026-12-10", 900, "Subcontractors"), await Bill(false, "2026-12-11", 400, "Rent"));
        var credit = await Bill(true, "2026-12-12", 100, "Subcontractors");
        await Do(async s => { await s.UseCreditAsync(first, new(credit, 100, new(2026, 12, 12)), "t"); return 0; });
        Assert.Empty((await ReportAsync(b, 2026)).Rows);

        // One bank payment covers both bills, and part of the second goes on the card.  The credit was never paid.
        await Pay("Checking", "2027-01-05", new(first, 800), new(second, 150));
        var card = await Pay("Credit Card", "2027-02-05", new BillShareInput(second, 250));
        var report = await ReportAsync(b, 2027, true);
        Assert.Equal([("Ana", 950m, 250m), ("Total", 950m, 250m)], Lines(report));
        Assert.Equal("Subcontractors, Rent", report.Rows[0].Texts[2]);
        Assert.Equal([TransactionType.BillPayment, TransactionType.BillPayment], report.Rows.Where(r => r.Kind == ReportRowKind.Detail).Select(r => r.TransactionType!.Value));

        await using (var db = b.Open()) await new BillService(db, new(db)).VoidPaymentAsync(card, 1, "t", null);
        Assert.Equal([("Ana", 950m, null), ("Total", 950m, 0m)], Lines(await ReportAsync(b, 2027)));
    }

    [Fact]
    public async Task Costs_from_old_books_are_shown_but_not_counted()
    {
        await using var b = await TestBooks.CreateAsync();
        var (ana, _, _) = await VendorsAsync(b);
        await SpendAsync(b, ana, "Checking", "2027-02-01", false, ("Subcontractors", 60));
        var old = await SpendAsync(b, ana, "Checking", "2027-01-15", false, ("Subcontractors", 40));
        await using (var db = b.Open())
        {
            db.ImportedEntries.Add(new() { Id = old, Key = "x", Import = new() });
            await db.SaveChangesAsync();
        }
        var report = await ReportAsync(b, 2027);
        Assert.Equal(["Bank or check", "Card, not reported", "From old books"], report.Columns.Select(c => c.Label));
        Assert.Equal([60m, null, 40m], report.Rows[0].Values);
        Assert.Equal([60m, 0m, 40m], report.Rows[^1].Values);
    }

    [Fact]
    public async Task The_accountants_file_includes_it_only_when_someone_was_paid()
    {
        await using var b = await TestBooks.CreateAsync();
        var (ana, _, store) = await VendorsAsync(b);
        async Task<List<ReportKind>> Kinds() { await using var db = b.Open(); return [.. (await new ReportService(db).YearPackageAsync(2027)).Select(r => r.Kind)]; }
        await SpendAsync(b, store, "Checking", "2027-02-01", false, ("Office Supplies", 60));
        Assert.DoesNotContain(ReportKind.Form1099, await Kinds());
        await SpendAsync(b, ana, "Checking", "2027-02-01", false, ("Subcontractors", 60));
        Assert.Contains(ReportKind.Form1099, await Kinds());
    }
}
