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

    private static async Task<int> SpendAsync(Shop s, string date, bool refund, params (string Account, decimal Amount, int? Project, int? BillTo)[] lines)
    {
        await using var db = s.Books.Open();
        return await new SpendingService(db, new LedgerService(db)).CreateAsync(new ExpenseInput(DateOnly.Parse(date), null, s.Books.Id("Checking"), refund, "", "",
            [.. lines.Select(l => new ExpenseLineInput(s.Books.Id(l.Account), "", l.Amount, l.Project, l.BillTo is { } c ? new(null, c, 0) : null))]), "t");
    }
    private static SalesLineInput Line(Shop s, decimal amount, int? project, string account = "Consulting Income", bool taxable = false) => new(null, "Work", 1, amount, s.Books.Id(account), taxable, project);

    [Fact]
    public async Task Project_profit_counts_the_right_work_on_both_bases()
    {
        await using var s = await Shop.OpenAsync();
        var (site, logo) = (await ProjectAsync(s, "Site", ProjectBilling.Hourly, rate: 100), await ProjectAsync(s, "Logo", ProjectBilling.Fixed, fee: 2000));
        await TimeAsync(s, site, "2027-01-10", 420);
        await TimeAsync(s, logo, "2027-01-11", 180, billable: false);
        // The zero line isn't posted, so the lines after it must still find their own project.
        var invoice = await s.SellAsync(x => x.CreateAsync(TransactionType.Invoice, new(s.Acme, "", new(2027, 1, 20), new(2027, 1, 20), "", "", "", 10, [Line(s, 0, site), Line(s, 1000, logo), Line(s, 700, site, taxable: true), Line(s, 300, null)]), "t"));
        await s.SellAsync(x => x.CreateAsync(TransactionType.CreditMemo, new(s.Acme, "", new(2027, 1, 25), new(2027, 1, 25), "", "", "", 0, [Line(s, 100, logo)]), "t"));
        await SpendAsync(s, "2027-01-12", false, ("Office Supplies", 40, null, null), ("Subcontractors", 250, logo, null), ("Travel", 60, null, s.Globex));
        await SpendAsync(s, "2027-01-13", true, ("Subcontractors", 50, logo, null));
        await s.PayAsync(s.Money("2027-02-05", 1035m, "Checking", (invoice, 1035m))); // half of 2,070.00

        async Task<Report> January(bool cash, string to = "2027-01-31", bool detail = false) { await using var db = s.Books.Open(); return await new ReportService(db).CreateAsync(ReportKind.ProjectProfit, new(DateOnly.Parse(to), new(2027, 1, 1), cash, Detail: detail)); }
        var billed = await January(false);
        Assert.Equal([900m, 200m, 700m, 180m, 233.33m], Values(billed, "Logo"));
        Assert.Equal([700m, 0m, 700m, 420m, 100m], Values(billed, "Site"));
        Assert.Equal([300m, 0m, 300m, null, null], Values(billed, "Not on a project"));
        Assert.Equal([1900m, 200m, 1700m, 600m, 170m], Values(billed, "Total Acme"));
        Assert.Equal([0m, 60m, -60m, null, null], Values(billed, "Globex"));
        Assert.Equal([0m, 40m, -40m, null, null], Values(billed, "Not for a customer"));
        Assert.Equal([1900m, 300m, 1600m, 600m, 160m], Values(billed, "Total, same as Profit & Loss"));
        Assert.Equal(["Acme", "Logo", "Site", "Not on a project", "Total Acme", "Globex", "Not for a customer", "Total, same as Profit & Loss"], billed.Rows.Select(r => r.Texts[0]));
        Assert.Equal(logo, billed.Rows.Single(r => r.Texts[0] == "Logo").ProjectId);

        // Nothing was paid in January.  Half was paid in February, and sales tax isn't income.
        Assert.Equal([0m, 200m, -200m, 180m, -66.67m], Values(await January(true), "Logo"));
        var paid = await January(true, "2027-02-28");
        Assert.Equal([500m, 350m, 150m], [Values(paid, "Logo")[0], Values(paid, "Site")[0], Values(paid, "Not on a project")[0]]);
        Assert.Equal(1000m, Values(paid, "Total, same as Profit & Loss")[0]);

        var detail = await January(false, detail: true);
        Assert.Equal(1900m, detail.Rows.Where(r => r.Kind == ReportRowKind.Detail).Sum(r => r.Values[0]));
        Assert.Equal(300m, detail.Rows.Where(r => r.Kind == ReportRowKind.Detail).Sum(r => r.Values[1]));
        Assert.NotEmpty(ReportFiles.Pdf(detail));

        await using var db = s.Books.Open();
        var page = await new ProjectService(db, new LedgerService(db)).GetAsync(logo);
        Assert.Equal(new ProjectEarnings(900m, 500m, 200m, 700m, 233.33m, page.Earnings.PerHourWhenBilled), page.Earnings);
        Assert.Equal(900m, page.Project.Invoiced);
        Assert.Equal(decimal.Round((700m + page.Project.FeeLeft!.Value) / 3, 2), page.Earnings.PerHourWhenBilled);
    }

    /// <summary>A made-up business with everything mixed together.  Whatever happens, the report has to add up to Profit & Loss.</summary>
    [Theory, InlineData(1), InlineData(2), InlineData(3)]
    public async Task Project_profit_always_adds_up_to_profit_and_loss(int seed)
    {
        await using var s = await Shop.OpenAsync();
        var random = new Random(seed);
        var projects = new List<(int Id, int Customer)>();
        for (var i = 0; i < 4; i++) { var c = i % 2 == 0 ? s.Acme : s.Globex; projects.Add((await ProjectAsync(s, $"P{i}", ProjectBilling.Hourly, c, 100), c)); }
        string Day() => new DateOnly(2027, 1, 1).AddDays(random.Next(150)).ToString("yyyy-MM-dd");
        decimal Amount() => random.Next(1, 90000) / 100m;
        int? Project(int customer) => random.Next(3) == 0 ? null : projects.Where(p => p.Customer == customer).ElementAt(random.Next(2)).Id;
        for (var i = 0; i < 25; i++)
        {
            var customer = random.Next(2) == 0 ? s.Acme : s.Globex;
            var date = DateOnly.Parse(Day());
            var type = random.Next(6) == 0 ? TransactionType.CreditMemo : TransactionType.Invoice;
            var id = await s.SellAsync(x => x.CreateAsync(type, new(customer, "", date, date, "", "", "", random.Next(2) * 7.25m, [.. Enumerable.Range(0, random.Next(1, 5)).Select(n => Line(s, n > 0 && random.Next(5) == 0 ? 0 : Amount(), Project(customer), taxable: random.Next(2) == 0))]), "t"));
            if (type == TransactionType.CreditMemo) continue;
            if (random.Next(8) == 0) { await s.SellAsync(async x => { await using var db = s.Books.Open(); return await x.VoidAsync(type, id, (await db.Transactions.FindAsync(id))!.Version, "t", null); }); continue; }
            await using var look = s.Books.Open();
            var owed = -(await look.Lines.Where(l => l.TransactionId == id && l.Cents < 0).SumAsync(l => l.Cents)) / 100m;
            for (var part = random.Next(3); part > 0 && owed > 0.02m; part--) { var pay = part == 1 ? owed : decimal.Round(owed * random.Next(1, 9) / 10, 2); if (pay <= 0) break; await s.PayAsync(s.Money(date.AddDays(random.Next(40)).ToString("yyyy-MM-dd"), pay, "Checking", (id, pay)) with { CustomerId = customer }); owed -= pay; }
        }
        for (var i = 0; i < 20; i++) await SpendAsync(s, Day(), random.Next(6) == 0, [.. Enumerable.Range(0, random.Next(1, 4)).Select(_ => (random.Next(4) == 0 ? "Furniture and Equipment" : "Travel", Amount(), random.Next(2) == 0 ? projects[random.Next(4)].Id : (int?)null, (int?)null))]);
        for (var i = 0; i < 20; i++) await TimeAsync(s, projects[random.Next(4)].Id, Day(), random.Next(1, 500));
        await s.CheckAsync();
        await using var books = s.Books.Open();
        var reports = new ReportService(books);
        foreach (var cash in new[] { true, false })
            foreach (var (from, to) in new[] { ("2027-01-01", "2027-12-31"), ("2027-02-01", "2027-02-28"), ("2027-03-15", "2027-04-20") })
            {
                var options = new ReportOptions(DateOnly.Parse(to), DateOnly.Parse(from), cash);
                var (profit, mine) = (await reports.CreateAsync(ReportKind.ProfitAndLoss, options), await reports.CreateAsync(ReportKind.ProjectProfit, options));
                Assert.Equal(profit.Rows[^1].Values[0], mine.Rows[^1].Values[2]);
                for (var i = 0; i < 4; i++) Assert.Equal(mine.Rows[^1].Values[i] ?? 0, mine.Rows.Where(r => r.Kind == ReportRowKind.Line).Sum(r => r.Values[i] ?? 0));
                foreach (var name in new[] { "Acme", "Globex" })
                {
                    var income = (await reports.CreateAsync(ReportKind.IncomeByCustomer, options)).Rows.Where(r => r.Texts[0] == name).Sum(r => r.Values[0] ?? 0);
                    var at = mine.Rows.ToList().FindIndex(r => r.Texts[0] == name);
                    var total = at < 0 ? 0 : mine.Rows.Skip(at).TakeWhile((r, n) => n == 0 || r.Level == 1).Where(r => r.Kind == ReportRowKind.Line).Sum(r => r.Values[0] ?? 0);
                    Assert.Equal(income, total);
                }
            }
    }
}
