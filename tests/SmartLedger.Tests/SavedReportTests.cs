using System.IO.Compression;
using System.Net;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;
using SmartLedger.Server;

namespace SmartLedger.Tests;

public class SavedReportTests
{
    private static async Task<T> DoAsync<T>(TestBooks b, Func<SavedReportService, LedgerDb, Task<T>> work)
    {
        await using var db = b.Open();
        return await work(new SavedReportService(db, new ReportService(db)), db);
    }
    private static Task<int> SaveAsync(TestBooks b, SavedReportInput input, int? id = null) => DoAsync(b, (s, _) => s.SaveAsync(id, input, "t"));
    private static Task DoAsync(TestBooks b, Func<SavedReportService, Task> work) => DoAsync(b, async (s, _) => { await work(s); return 0; });
    private static SavedReportInput Profit(string name = "Last quarter by month", ReportDates dates = ReportDates.LastQuarter) => new(name, ReportKind.ProfitAndLoss, dates, null, null, true, ReportCompare.ByMonth, false, null, []);

    [Theory]
    [InlineData(ReportDates.ThisMonth, "2027-05-01", "2027-05-31", "2027-05-01", "2027-05-31")]
    [InlineData(ReportDates.LastMonth, "2027-04-01", "2027-04-30", "2027-04-01", "2027-04-30")]
    [InlineData(ReportDates.ThisQuarter, "2027-04-01", "2027-06-30", "2027-05-01", "2027-07-31")]
    [InlineData(ReportDates.LastQuarter, "2027-01-01", "2027-03-31", "2027-02-01", "2027-04-30")]
    [InlineData(ReportDates.ThisYearToDate, "2027-01-01", "2027-05-17", "2026-11-01", "2027-05-17")]
    [InlineData(ReportDates.ThisYear, "2027-01-01", "2027-12-31", "2026-11-01", "2027-10-31")]
    [InlineData(ReportDates.LastYear, "2026-01-01", "2026-12-31", "2025-11-01", "2026-10-31")]
    [InlineData(ReportDates.Everything, "2025-06-01", "2027-05-17", "2025-06-01", "2027-05-17")]
    public void Dates_move_along_with_the_calendar(ReportDates dates, string from, string to, string novemberFrom, string novemberTo)
    {
        (DateOnly, DateOnly) D(string a, string b) => (DateOnly.Parse(a), DateOnly.Parse(b));
        Assert.Equal(D(from, to), ReportPeriods.Resolve(dates, new(2027, 5, 17), 1, new(2025, 6, 1)));
        // A fiscal year that starts in November has its own quarters.
        Assert.Equal(D(novemberFrom, novemberTo), ReportPeriods.Resolve(dates, new(2027, 5, 17), 11, new(2025, 6, 1)));
    }

    [Fact]
    public void Dates_hold_at_the_turn_of_the_year()
    {
        Assert.Equal((new(2026, 12, 1), new(2026, 12, 31)), ReportPeriods.Resolve(ReportDates.LastMonth, new(2027, 1, 1), 1, new(2027, 1, 1)));
        Assert.Equal((new(2026, 10, 1), new(2026, 12, 31)), ReportPeriods.Resolve(ReportDates.LastQuarter, new(2027, 3, 31), 1, new(2027, 1, 1)));
        Assert.Equal((new(2028, 2, 1), new(2028, 2, 29)), ReportPeriods.Resolve(ReportDates.ThisMonth, new(2028, 2, 29), 1, new(2027, 1, 1)));
        Assert.Equal((new(2026, 12, 31), new(2026, 12, 31)), ReportPeriods.Resolve(ReportDates.Everything, new(2026, 12, 31), 1, new(2027, 1, 1))); // before the books begin
    }

    [Fact]
    public async Task Choices_are_kept_and_dates_follow_today()
    {
        await using var b = await TestBooks.CreateAsync();
        var id = await SaveAsync(b, Profit());
        var may = Assert.Single(await DoAsync(b, (s, _) => s.ListAsync(new(2027, 5, 17))));
        Assert.Equal((id, ReportKind.ProfitAndLoss, new DateOnly(2027, 1, 1), new DateOnly(2027, 3, 31), ReportCompare.ByMonth), (may.Id, may.Kind, may.From, may.To, may.Compare));
        Assert.Equal(new(2027, 4, 1), (await DoAsync(b, (s, _) => s.ListAsync(new(2027, 7, 1))))[0].From);
        await SaveAsync(b, Profit("Renamed", ReportDates.Fixed) with { From = new(2027, 2, 1), To = new(2027, 2, 28), Hide = ["Total"], Version = 1 }, id);
        var changed = Assert.Single(await DoAsync(b, (s, _) => s.ListAsync(new(2027, 5, 17))));
        Assert.Equal(("Renamed", new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 28), "Total", 2), (changed.Name, changed.From, changed.To, Assert.Single(changed.Hide), changed.Version));
        await Assert.ThrowsAsync<StaleRecordException>(() => SaveAsync(b, Profit() with { Version = 1 }, id));
        foreach (var bad in new[]
        {
            Profit(" "), Profit("RENAMED"), Profit(new('x', 81)), Profit("a", ReportDates.Fixed), Profit("a", ReportDates.Fixed) with { From = new(2027, 2, 2), To = new(2027, 2, 1) }, Profit("a") with { AccountId = 9999 }, Profit("a") with { Kind = (ReportKind)99 }, Profit("a") with { Hide = [""] },
        }) await Assert.ThrowsAnyAsync<LedgerException>(() => SaveAsync(b, bad));
    }

    [Fact]
    public async Task Columns_can_be_left_out_without_changing_the_rest()
    {
        await using var b = await TestBooks.CreateAsync();
        await b.PostAsync(b.Entry("2027-01-10", ("Rent", 100m), ("Checking", -100m)));
        await using var db = b.Open();
        var reports = new ReportService(db);
        Task<Report> LedgerAsync(params string[] hide) => reports.CreateAsync(ReportKind.GeneralLedger, new(new(2027, 1, 31), new(2027, 1, 1), Hide: hide));
        var full = await LedgerAsync();
        Assert.Equal(["Type", "Number", "Name", "Note", "Amount", "Balance"], full.Choices);
        var some = await LedgerAsync("Number", "Note", "Balance", "Date", "Nonsense");
        Assert.Equal(["Date", "Type", "Name"], some.TextColumns); // the first one always stays
        Assert.Equal(["Amount"], some.Columns.Select(c => c.Label));
        Assert.Equal(full.Choices, some.Choices);
        Assert.Equal(full.Rows.Select(r => r.Values[0]), some.Rows.Select(r => r.Values[0]));
        Assert.All(some.Rows, r => Assert.Equal((3, 1), (r.Texts.Count, r.Values.Count)));
        Assert.Equal(full.Rows.Where(r => r.Kind != ReportRowKind.Detail && r.Kind != ReportRowKind.Line).Select(r => r.Texts[^1]), some.Rows.Where(r => r.Kind != ReportRowKind.Detail && r.Kind != ReportRowKind.Line).Select(r => r.Texts[^1])); // totals keep their names
        Assert.Equal(["Amount", "Balance"], (await LedgerAsync("Amount", "Balance")).Columns.Select(c => c.Label)); // not every amount can go
        foreach (var report in new[] { full, some, await LedgerAsync("Type", "Number", "Name", "Note") }) { Assert.NotEmpty(ReportFiles.Pdf(report)); Assert.NotEmpty(ReportFiles.Excel(report)); }
        // A plain report has nothing to choose.  One that compares can lose the percentage.
        Assert.Empty((await reports.CreateAsync(ReportKind.ProfitAndLoss, new(new(2027, 1, 31)))).Choices);
        var compared = await reports.CreateAsync(ReportKind.ProfitAndLoss, new(new(2027, 1, 31), new(2027, 1, 1), Compare: ReportCompare.PreviousYear, Hide: ["Change %"]));
        Assert.Equal((3, "Change"), (compared.Columns.Count, compared.Columns[2].Label));
    }

    [Fact]
    public async Task Every_report_makes_a_pdf_whatever_its_columns()
    {
        await using var b = await TestBooks.CreateAsync();
        await using (var setup = b.Open())
        {
            PayRunAccounts accounts = new(b.Id("Officer Compensation"), null, b.Id("Payroll Taxes"), null, b.Id("Payroll Liabilities"));
            await new PayrollService(setup, new LedgerService(setup)).CreateAsync(new(new(2027, 1, 15), b.Id("Checking"), 4000, 0, 900, 0, 306, 0, 3100, false, accounts, "", ""), "t");
        }
        await using var db = b.Open();
        foreach (var kind in Enum.GetValues<ReportKind>())
        {
            var report = await new ReportService(db).CreateAsync(kind, new(new(2027, 12, 31), new(2027, 1, 1), Detail: true));
            Assert.All(report.Rows, r => Assert.Equal((report.TextColumns.Count, report.Columns.Count), (r.Texts.Count, r.Values.Count)));
            Assert.NotEmpty(ReportFiles.Pdf(report));
        }
    }

    [Fact]
    public async Task A_set_runs_its_reports_in_order()
    {
        await using var b = await TestBooks.CreateAsync();
        await b.PostAsync(b.Entry("2027-04-10", ("Rent", 100m), ("Checking", -100m)));
        var profit = await SaveAsync(b, Profit("Profit: a/b", ReportDates.LastMonth) with { Compare = ReportCompare.None });
        var sheet = await SaveAsync(b, new("Sheet", ReportKind.BalanceSheet, ReportDates.LastMonth, null, null, true, ReportCompare.None, false, null, []));
        await DoAsync(b, s => s.SaveSetAsync(null, new("Month end", [sheet, profit]), "t"));
        var set = Assert.Single(await DoAsync(b, (s, _) => s.SetsAsync()));
        var (name, reports) = await DoAsync(b, (s, _) => s.RunSetAsync(set.Id, new(2027, 5, 17)));
        Assert.Equal(("Month end", "As of Apr 30, 2027", "Apr 1, 2027 to Apr 30, 2027"), (name, reports[0].Period, reports[1].Period));
        Assert.Equal(-100m, reports[1].Rows[^1].Values[0]);
        using var zip = new ZipArchive(new MemoryStream(YearEndApi.Pack(reports)));
        // A name can't turn into a folder.
        Assert.Equal(["PDF/1 Sheet, Balance Sheet 2027-04-30.pdf", "Excel/1 Sheet, Balance Sheet 2027-04-30.xlsx", "PDF/2 Profit_ a_b, Profit and Loss 2027-04-01 to 2027-04-30.pdf", "Excel/2 Profit_ a_b, Profit and Loss 2027-04-01 to 2027-04-30.xlsx"], zip.Entries.Select(e => e.FullName));

        foreach (var bad in new ReportSetInput[] { new("month END", [sheet]), new("x", []), new("x", [sheet, sheet]), new("x", [99]), new("", [sheet]) }) await Assert.ThrowsAnyAsync<LedgerException>(() => DoAsync(b, s => s.SaveSetAsync(null, bad, "t")));
        await DoAsync(b, s => s.DeleteAsync(profit, "t"));
        Assert.Equal([sheet], (await DoAsync(b, (s, _) => s.SetsAsync()))[0].ReportIds);
        Assert.Contains("Month end", (await Assert.ThrowsAsync<LedgerException>(() => DoAsync(b, s => s.DeleteAsync(sheet, "t")))).Message);
        await DoAsync(b, s => s.DeleteSetAsync(set.Id, "t"));
        await DoAsync(b, s => s.DeleteAsync(sheet, "t"));
        Assert.Equal(0, await DoAsync(b, (_, db) => db.SavedReports.CountAsync()));
    }

    [Fact]
    public async Task Works_from_the_screen()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var saved = await owner.PostAsync("/api/saved-reports", new { name = "Aging", kind = "Aging", dates = "ThisYearToDate", from = (string?)null, to = (string?)null, cashBasis = true, compare = "None", detail = true, accountId = (int?)null, hide = new[] { "Total" }, version = 0 });
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, "/api/report-sets", new { name = "All", reportIds = new[] { saved.GetProperty("id").GetInt32() } });
        var list = await owner.GetAsync("/api/saved-reports");
        Assert.Equal(DateTime.Today.ToString("yyyy-MM-dd"), list.GetProperty("reports")[0].GetProperty("to").GetString());
        Assert.NotEmpty(await owner.BytesAsync($"/api/report-sets/{list.GetProperty("sets")[0].GetProperty("id").GetInt32()}/download"));
        Assert.Equal(1, (await owner.GetAsync("/api/reports/GeneralLedger?To=2027-01-31&Hide=Balance&Hide=Note")).GetProperty("columns").GetArrayLength());
    }
}
