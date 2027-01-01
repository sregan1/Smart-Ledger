using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Tests;

/// <summary>The guide for moving from QuickBooks.  These books begin January 1, 2027.</summary>
public class MovingTests
{
    private static async Task<T> DoAsync<T>(TestBooks b, Func<MovingService, Task<T>> run) { await using var db = b.Open(); return await run(Service(db)); }
    private static Task DoAsync(TestBooks b, Func<MovingService, Task> run) => DoAsync(b, async s => { await run(s); return 0; });
    private static MovingService Service(LedgerDb db) => new(db, new(db), Starting(db));
    private static StartingService Starting(LedgerDb db) { var ledger = new LedgerService(db); return new(db, ledger, new(db, ledger)); }
    private static Task<MoveInfo> GetAsync(TestBooks b) => DoAsync(b, s => s.GetAsync());
    private static string Done(MoveInfo i) => string.Join(" ", i.Steps.Where(s => s.Done).Select(s => s.Step));
    private static MoveFigure Key(MoveInfo i, ReportKind kind) => i.Reports.Single(r => r.Kind == kind).Figures.Single(f => f.IsMain);
    private static decimal Here(MoveInfo i, ReportKind kind, string label) => i.Reports.Single(r => r.Kind == kind).Figures.Single(f => f.Label == label).Here;

    private static async Task<TestBooks> BooksAsync(string begin = "2027-01-01")
    {
        var b = await TestBooks.CreateAsync();
        await using var db = b.Open();
        await Starting(db).ChangeDateAsync(DateOnly.Parse(begin), "t");
        db.Customers.Add(new Customer { Name = "Acme" });
        await db.SaveChangesAsync();
        return b;
    }
    private static async Task BalancesAsync(TestBooks b)
    {
        await using var db = b.Open();
        await Starting(db).SaveAsync(new([new(b.Id("Checking"), 10000m), new(b.Id("Credit Card"), 800m), new(b.Id("Retained Earnings"), 6200m), new(b.Id("Shareholder Distributions"), -2000m)], 5000m, []), "t");
        await Starting(db).AddInvoiceAsync(new(1, "77", new(2026, 11, 15), new(2026, 12, 15), 2000m, b.Id("Consulting Income")), "t");
    }

    [Fact]
    public async Task Steps_are_done_only_when_the_books_show_it()
    {
        await using var b = await BooksAsync();
        Assert.Null((await DoAsync(b, s => s.NextAsync())).Next); // not everyone is moving
        var info = await GetAsync(b);
        Assert.Equal(("", false, false), (Done(info), info.IsBegun, info.IsFinished));
        // With nothing entered, zero against zero isn't a match.
        await Assert.ThrowsAsync<LedgerException>(() => DoAsync(b, s => s.MarkAsync(new(MoveStep.Balances, true))));
        await Assert.ThrowsAsync<LedgerException>(() => DoAsync(b, s => s.MarkAsync(new(MoveStep.Lock, true))));
        await Assert.ThrowsAsync<LedgerException>(() => DoAsync(b, s => s.MarkAsync(new((MoveStep)99, true))));

        await DoAsync(b, s => s.MarkAsync(new(MoveStep.Lists, true)));
        Assert.Equal(MoveStep.Balances, (await DoAsync(b, s => s.NextAsync())).Next);
        await BalancesAsync(b);
        Assert.Equal("Lists Balances", Done(await GetAsync(b)));
        await DoAsync(b, s => s.MarkAsync(new(MoveStep.History, true)));
        Assert.Equal(MoveStep.Compare, (await DoAsync(b, s => s.NextAsync())).Next);
        await DoAsync(b, s => s.MarkAsync(new(MoveStep.History, false)));
        Assert.Equal(MoveStep.History, (await DoAsync(b, s => s.NextAsync())).Next);
        await DoAsync(b, s => s.MarkAsync(new(MoveStep.History, true)));

        await using (var db = b.Open()) { (await db.Company.SingleAsync()).ClosingDate = new(2026, 12, 31); await db.SaveChangesAsync(); }
        Assert.Equal(MoveStep.Compare, (await DoAsync(b, s => s.NextAsync())).Next); // still says what's missing
        await DoAsync(b, s => s.FinishAsync(true));
        Assert.Null((await DoAsync(b, s => s.NextAsync())).Next);
        await DoAsync(b, s => s.FinishAsync(false));
        Assert.Equal(MoveStep.Compare, (await DoAsync(b, s => s.NextAsync())).Next);
    }

    [Fact]
    public async Task Compares_with_the_same_figures_the_reports_show()
    {
        await using var b = await BooksAsync();
        await BalancesAsync(b);
        var info = await GetAsync(b);
        Assert.Equal([ReportKind.BalanceSheet, ReportKind.Aging], info.Reports.Select(r => r.Kind)); // no history, so no years
        // The cash-basis balance sheet leaves out the unpaid invoice.  What customers owe doesn't.
        Assert.Equal((10000m, 2000m), (Key(info, ReportKind.BalanceSheet).Here, Key(info, ReportKind.Aging).Here));
        Assert.Equal((800m, -2000m, 11200m, 2000m), (Here(info, ReportKind.BalanceSheet, "Credit Card"), Here(info, ReportKind.BalanceSheet, "Shareholder Distributions"), Here(info, ReportKind.BalanceSheet, "Retained Earnings plus Net Income"), Here(info, ReportKind.Aging, "Acme")));

        async Task<string> TypeAsync(ReportKind kind, decimal? amount) { await DoAsync(b, s => s.SaveFigureAsync(new(Key(info, kind).Key, amount))); return Done(await GetAsync(b)); }
        Assert.Equal("Balances", await TypeAsync(ReportKind.BalanceSheet, 10000m));
        Assert.Equal("Balances", await TypeAsync(ReportKind.Aging, 1999.99m)); // a cent off isn't a match
        Assert.Equal("Balances Compare", await TypeAsync(ReportKind.Aging, 2000m));
        Assert.Equal(2000m, Key(await GetAsync(b), ReportKind.Aging).OldBooks);
        Assert.Equal("Balances", await TypeAsync(ReportKind.Aging, null));
        Assert.Null(Key(await GetAsync(b), ReportKind.Aging).OldBooks);
        await TypeAsync(ReportKind.Aging, 2000m);

        // A match stops being one if the books change underneath it.
        await using (var db = b.Open()) await Starting(db).AddInvoiceAsync(new(1, "78", new(2026, 12, 1), new(2026, 12, 31), 50m, b.Id("Consulting Income")), "t");
        Assert.Equal("Balances", Done(await GetAsync(b)));
        await Assert.ThrowsAsync<LedgerException>(() => DoAsync(b, s => s.SaveFigureAsync(new("sheet/account 9999", 5m))));
        await using (var db = b.Open()) Assert.True((await new ReportService(db).VerifyAsync()).Passed);
    }

    [Fact]
    public async Task Each_year_of_history_is_compared()
    {
        const string csv = """
            "Trans #","Type","Date","Num","Name","Memo","Account","Debit","Credit"
            "1","Sales Receipt","09/01/2025","77","Beta","","Undeposited Funds","250.00",""
            "","","","","Beta","Workshop","Consulting Income","","250.00"
            "2","Check","03/05/2026","201","Landlord","","Checking","","900.00"
            "","","","","Landlord","","Rent","900.00",""
            """;
        await using var b = await BooksAsync();
        await BalancesAsync(b);
        await using (var db = b.Open())
        {
            var ledger = new LedgerService(db);
            await new QuickBooksService(db, ledger, new(db, ledger), new(db, ledger), new(db, ledger), new()).RunAsync(new("j.csv", csv, null, [HistorySection.Sales, HistorySection.Expenses], [], true), "t");
        }
        var info = await GetAsync(b);
        var years = info.Reports.Where(r => r.Kind == ReportKind.ProfitAndLoss).ToList();
        Assert.Equal([(new(2025, 1, 1), new(2025, 12, 31), 250m), (new(2026, 1, 1), new(2026, 12, 31), -900m)], years.Select(r => (r.From!.Value, r.To, r.Figures.Single(f => f.IsMain).Here)));
        Assert.True(info.Steps.Single(s => s.Step == MoveStep.History) is { Done: true, ByHand: false });
        // The old profit moves between two lines when history comes in, but not their total.
        Assert.Equal(11200m, Here(info, ReportKind.BalanceSheet, "Retained Earnings plus Net Income"));
        Assert.Equal(info.Reports.SelectMany(r => r.Figures).Count(), info.Reports.SelectMany(r => r.Figures).Select(f => f.Key).Distinct().Count());
    }

    [Fact]
    public async Task Books_that_begin_partway_through_a_year_compare_that_year_so_far()
    {
        await using var b = await BooksAsync("2026-07-01");
        await using (var db = b.Open()) await Starting(db).SaveAsync(new([new(b.Id("Checking"), 700m), new(b.Id("Consulting Income"), 1000m), new(b.Id("Rent"), 300m)], 0m, []), "t");
        var info = await GetAsync(b);
        var year = info.Reports.Single(r => r.Kind == ReportKind.ProfitAndLoss);
        Assert.Equal((new(2026, 1, 1), new(2026, 6, 30), 700m), (year.From!.Value, year.To, year.Figures.Single(f => f.IsMain).Here));
        Assert.Contains(MoveStep.Balances, info.Steps.Where(s => s.Done).Select(s => s.Step));
    }
}
