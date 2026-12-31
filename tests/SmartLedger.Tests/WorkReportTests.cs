using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;
using SmartLedger.Server;
using Shop = SmartLedger.Tests.PaymentTests.Shop;

namespace SmartLedger.Tests;

public class WorkReportTests
{
    private static async Task<Report> RunAsync(Shop s, ReportKind kind, string to, string? from = null, bool detail = false)
    {
        await using var db = s.Books.Open();
        return await new ReportService(db).CreateAsync(kind, new(DateOnly.Parse(to), from is null ? null : DateOnly.Parse(from), Detail: detail));
    }
    private static async Task<int> TimeAsync(Shop s, int project, string date, int minutes, bool billable = true)
    {
        await using var db = s.Books.Open();
        return await new TimeService(db, new LedgerService(db)).SaveAsync(null, new(DateOnly.Parse(date), project, null, minutes, "Note", billable), "t");
    }
    private static async Task<int> ProjectAsync(Shop s, string name, ProjectBilling billing, int? customer = null, decimal? rate = null, decimal? fee = null, decimal? included = null)
    {
        await using var db = s.Books.Open();
        return await new ProjectService(db, new LedgerService(db)).SaveAsync(null, new(customer ?? s.Acme, name, billing, rate, fee, included, null, ""), "t");
    }
    private static decimal?[] Values(Report r, string text) => [.. r.Rows.Single(x => x.Texts[0] == text && x.Kind != ReportRowKind.Section).Values];

    [Fact]
    public async Task Time_adds_up_by_project_and_customer()
    {
        await using var s = await Shop.OpenAsync();
        var (hourly, inner, retainer) = (await ProjectAsync(s, "Site", ProjectBilling.Hourly, rate: 90), await ProjectAsync(s, "Inside", ProjectBilling.NotBillable), await ProjectAsync(s, "Support", ProjectBilling.Retainer, s.Globex, 90, included: 2));
        await TimeAsync(s, hourly, "2027-01-31", 50);
        await TimeAsync(s, hourly, "2027-02-01", 65);
        await TimeAsync(s, hourly, "2027-02-28", 25, billable: false);
        await TimeAsync(s, inner, "2027-02-10", 30);
        await TimeAsync(s, retainer, "2027-02-11", 100);
        await TimeAsync(s, hourly, "2027-03-01", 7);
        var feb = await RunAsync(s, ReportKind.TimeByProject, "2027-02-28", "2027-02-01", detail: true);
        Assert.Equal([90m, 65m, 65m], Values(feb, "Site"));
        Assert.Equal([30m, 0m, 0m], Values(feb, "Inside"));
        Assert.Equal([120m, 65m, 65m], Values(feb, "Total Acme"));
        Assert.Equal([100m, 100m, 0m], Values(feb, "Support"));
        Assert.Equal([220m, 165m, 65m], Values(feb, "Total"));
        Assert.Equal("", feb.Basis);
        Assert.DoesNotContain(feb.Rows, r => r.Texts[0] == "Total Globex"); // one project needs no subtotal
        Assert.Equal(220m, feb.Rows.Where(r => r.Kind == ReportRowKind.Detail).Sum(r => r.Values[0]));
        // Files show hours, not money, and a spreadsheet can still add them up.
        Assert.NotEmpty(ReportFiles.Pdf(feb));
        using var book = new XLWorkbook(new MemoryStream(ReportFiles.Excel(feb)));
        var cell = book.Worksheet(1).LastRowUsed()!.Cell(2);
        Assert.Equal(("[h]:mm", 220), (cell.Style.NumberFormat.Format, (int)Math.Round(cell.Value.GetUnifiedNumber() * 1440)));
    }

    [Fact]
    public async Task Unbilled_work_matches_the_screen_and_the_reminder_waits_for_the_month_to_end()
    {
        await using var s = await Shop.OpenAsync();
        var (hourly, fixedFee, retainer) = (await ProjectAsync(s, "Site", ProjectBilling.Hourly, rate: 100), await ProjectAsync(s, "Logo", ProjectBilling.Fixed, s.Globex, fee: 900), await ProjectAsync(s, "Support", ProjectBilling.Retainer, rate: 60, included: 1));
        foreach (var day in new[] { "2027-01-05", "2027-01-06", "2027-01-07" }) await TimeAsync(s, hourly, day, 20); // one hour, not 3 x 33.33
        await TimeAsync(s, hourly, "2027-02-03", 60);
        await TimeAsync(s, retainer, "2027-01-20", 90);
        await TimeAsync(s, retainer, "2027-02-02", 120);
        var report = await RunAsync(s, ReportKind.UnbilledWork, "2027-02-10", detail: true);
        Assert.Equal([120m, 200m, 90m, null, 290m, null], Values(report, "Acme"));
        Assert.Equal([null, null, null, null, 0m, 900m], Values(report, "Globex"));
        Assert.Equal([120m, 200m, 90m, 0m, 290m, 900m], Values(report, "Total"));
        await using var db = s.Books.Open();
        var billing = new BillingService(db);
        Assert.Equal(290m, (await billing.UnbilledAsync(null, new(2027, 2, 10))).Sum(w => w.Total));
        Assert.Equal((1, 13000L), await billing.WaitingAsync(new(2027, 1, 31)));
        Assert.Equal((1, 10000L), await billing.WaitingAsync(new(2027, 1, 30))); // January's retainer isn't over yet
        var reports = new ReportService(db);
        Assert.Equal(130m, (await reports.MonthEndAsync(2027, 1)).Tasks.Single(t => t.Kind == TaskKind.Unbilled).Amount);
        Assert.Equal(130m, (await reports.OverviewAsync(new(2027, 2, 10))).Tasks.Single(t => t.Kind == TaskKind.Unbilled).Amount);
        Assert.DoesNotContain((await reports.OverviewAsync(new(2027, 1, 31))).Tasks, t => t.Kind == TaskKind.Unbilled);
    }

    [Fact]
    public async Task Estimates_are_grouped_by_where_they_stand()
    {
        await using var s = await Shop.OpenAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);
        async Task<int> Estimate(int days, decimal rate, bool sent = true)
        {
            await using var db = s.Books.Open();
            var service = new EstimateService(db, new LedgerService(db));
            var id = await service.SaveAsync(null, new(s.Acme, "", today.AddDays(-40), today.AddDays(days), "", "", "", 0, [new(null, "Work", 1, rate, s.Books.Id("Consulting Income"), false)]), "t");
            if (sent) await service.MarkSentAsync(id, true, "t");
            return id;
        }
        await Estimate(3, 100); await Estimate(60, 200); await Estimate(3, 400, sent: false); await Estimate(-5, 800); await Estimate(-35, 1600);
        var no = await Estimate(60, 3200);
        await using (var db = s.Books.Open()) { var e = await db.Estimates.SingleAsync(e => e.Id == no); await new EstimateService(db, new LedgerService(db)).AnswerAsync(no, e.Version, EstimateAnswer.Declined, today, "t"); }
        var report = await RunAsync(s, ReportKind.Estimates, today.ToString("yyyy-MM-dd"), today.AddDays(-50).ToString("yyyy-MM-dd"));
        Assert.Equal([300m, 0m], Values(report, "Total waiting for an answer"));
        Assert.Equal([400m, 0m], Values(report, "Total not sent"));
        Assert.Equal([2400m, 0m], Values(report, "Total expired"));
        Assert.Equal([3200m, 0m], Values(report, "Total declined"));
        Assert.Equal([6300m, 0m], Values(report, "Total"));
        // Home mentions only the ones worth a call: about to expire, or expired in the last month.
        async Task<BookTask> Task() { await using var db = s.Books.Open(); return (await new ReportService(db).OverviewAsync(today)).Tasks.Single(t => t.Kind == TaskKind.Estimates); }
        Assert.Equal((2, 900m), ((await Task()).Count, (await Task()).Amount));
    }
}
