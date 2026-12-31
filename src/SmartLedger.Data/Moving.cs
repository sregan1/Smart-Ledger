using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>Something remembered about moving from the old books: a step marked by hand, or a figure typed from an old report.</summary>
public class MoveNote
{
    public string Key { get; set; } = "";
    /// <summary>Empty for a step.</summary>
    public long? Cents { get; set; }
}

/// <summary>In the order they should be done.</summary>
public enum MoveStep { Lists, Balances, History, Compare, Record, Lock }
/// <param name="ByHand">Marked by you, not worked out from the books.</param>
/// <param name="CanMark">Whether you say when it's done.  The others are done when the books show it.</param>
public record MoveStepInfo(MoveStep Step, bool Done, bool ByHand, bool CanMark);
/// <param name="IsMain">The one figure that has to match.  The rest help find a difference.</param>
/// <param name="OldBooks">Typed from the old report.  Empty until then.</param>
public record MoveFigure(string Key, string Label, bool IsMain, decimal Here, decimal? OldBooks);
public record MoveReport(string Key, ReportKind Kind, DateOnly? From, DateOnly To, IReadOnlyList<MoveFigure> Figures);
/// <param name="Recorded">Entries dated on or after the day these books begin.</param>
public record MoveInfo(DateOnly BooksBegin, DateOnly AsOf, bool MidYear, bool IsBegun, bool IsFinished, IReadOnlyList<MoveStepInfo> Steps, IReadOnlyList<MoveReport> Reports,
    int Customers, int Vendors, int Services, decimal Difference, bool HasBalances, int Imported, int Recorded);
public record MoveStepInput(MoveStep Step, bool Done);
public record MoveFigureInput(string Key, decimal? Amount);
/// <param name="Next">Empty when you haven't begun, or have finished.</param>
public record MoveNext(MoveStep? Next);

/// <summary>Walks you through moving from the old books, over as many days as it takes.</summary>
public class MovingService(LedgerDb db, ReportService reports, StartingService starting)
{
    private const string Finished = "finished";
    private static string KeyOf(MoveStep step) => $"step:{step}";

    public async Task<MoveNext> NextAsync()
    {
        // Home asks every time, so don't work out anything for the many who aren't moving.
        if (await db.MoveNotes.AnyAsync(n => n.Key == Finished)) return new(null);
        var begun = await db.MoveNotes.AnyAsync() || await db.HistoryImports.AnyAsync() || await db.Transactions.AnyAsync(t => t.Type == TransactionType.OpeningBalance && !t.IsVoid);
        return new(begun ? (await GetAsync()).Steps.FirstOrDefault(s => !s.Done)?.Step : null);
    }

    public async Task<MoveInfo> GetAsync()
    {
        var notes = await db.MoveNotes.AsNoTracking().ToDictionaryAsync(n => n.Key, n => n.Cents);
        var start = await starting.GetAsync();
        var imported = await db.ImportedEntries.CountAsync();
        var compare = await CompareAsync(start, notes);

        MoveStepInfo ByHand(MoveStep step) => new(step, notes.ContainsKey(KeyOf(step)), notes.ContainsKey(KeyOf(step)), true);
        MoveStepInfo Shown(MoveStep step, bool done) => new(step, done, false, false);
        MoveStepInfo Either(MoveStep step, bool done) => done ? new(step, true, false, false) : ByHand(step);
        IReadOnlyList<MoveStepInfo> steps =
        [
            ByHand(MoveStep.Lists), Shown(MoveStep.Balances, start.IsStarted && start.Difference == 0), Either(MoveStep.History, imported > 0),
            Either(MoveStep.Compare, start.IsStarted && compare.All(r => r.Figures.Where(f => f.IsMain).All(f => f.OldBooks == f.Here))), ByHand(MoveStep.Record), Shown(MoveStep.Lock, start.IsLocked),
        ];
        return new(start.BooksBegin, start.AsOf, start.MidYear, notes.Count > 0 || start.IsStarted || imported > 0, notes.ContainsKey(Finished), steps, compare,
            await db.Customers.CountAsync(), await db.Vendors.CountAsync(), await db.Services.CountAsync(), start.Difference, start.IsStarted, imported, await db.Transactions.CountAsync(t => !t.IsVoid && t.Date >= start.BooksBegin));
    }

    /// <summary>The same reports you'd open anywhere else, so a match here is a real match.</summary>
    private async Task<IReadOnlyList<MoveReport>> CompareAsync(StartingInfo start, Dictionary<string, long?> notes)
    {
        var result = new List<MoveReport>();
        var retained = await db.Accounts.Where(a => a.Role == SystemRole.RetainedEarnings).Select(a => a.Id).SingleAsync();
        async Task Add(string key, ReportKind kind, DateOnly? from, DateOnly to, bool cash, string main, string mainLabel)
        {
            var report = await reports.CreateAsync(kind, new(to, from, cash));
            var figures = new Dictionary<string, (string Label, bool Main, decimal Here)>();
            void Count(string id, string label, bool isMain, decimal amount) => figures[id] = (label, isMain, amount + (figures.TryGetValue(id, out var had) ? had.Here : 0));
            foreach (var row in report.Rows.Where(r => r.Kind != ReportRowKind.Section && r.Values.Count > 0))
            {
                var (label, amount) = (row.Texts[0], row.Values[^1] ?? 0);
                if (row.Kind == ReportRowKind.Total && label == main) Count("main", mainLabel, true, amount);
                // The old profit joins Retained Earnings unless the history came in, so the two only compare as one.
                else if (kind == ReportKind.BalanceSheet && (label == "Profit so far this year" || row.AccountId is { } id && id == retained)) Count("kept", "Retained Earnings plus Net Income", false, amount);
                else if (row.Kind == ReportRowKind.Line) Count(row.AccountId is { } account ? $"account {account}" : $"name {label}", label, false, amount);
            }
            if (!figures.ContainsKey("main")) figures["main"] = (mainLabel, true, 0);
            result.Add(new(key, kind, from, to, [.. figures.OrderByDescending(f => f.Value.Main).Select(f =>
                new MoveFigure($"{key}/{f.Key}", f.Value.Label, f.Value.Main, f.Value.Here, notes.GetValueOrDefault($"{key}/{f.Key}") is { } cents ? Money.FromCents(cents) : null))]));
        }

        await Add("sheet", ReportKind.BalanceSheet, null, start.AsOf, true, "Total assets", "Total assets");
        var month = await db.Company.Select(c => c.FiscalYearStartMonth).SingleAsync();
        var first = start.MidYear ? ReportService.FiscalYearStart(start.AsOf, month) : await db.ImportedEntries.MinAsync(i => (DateOnly?)i.Transaction.Date);
        for (var from = first is { } f ? ReportService.FiscalYearStart(f, month) : DateOnly.MaxValue; from <= start.AsOf; from = from.AddYears(1))
        {
            var end = from.AddYears(1).AddDays(-1);
            await Add($"year {from:yyyy-MM-dd}", ReportKind.ProfitAndLoss, from, end < start.AsOf ? end : start.AsOf, true, "Net income (profit)", "Net income");
        }
        await Add("owed", ReportKind.Aging, null, start.AsOf, false, "Total", "Total owed by customers");
        return result;
    }

    public async Task MarkAsync(MoveStepInput input)
    {
        if (!Enum.IsDefined(input.Step)) throw new LedgerException("That isn't one of the steps.");
        if (input.Done && (await GetAsync()).Steps.Single(s => s.Step == input.Step) is { Done: false, CanMark: false })
            throw new LedgerException(input.Step == MoveStep.Lock ? "This is done when the old year is locked." : "This is done when your starting balances are in and both sides match.");
        await SetAsync(KeyOf(input.Step), input.Done, null);
    }

    public async Task SaveFigureAsync(MoveFigureInput input)
    {
        if (input.Amount is not null && (await GetAsync()).Reports.SelectMany(r => r.Figures).All(f => f.Key != input.Key)) throw new LedgerException("That figure isn't part of the comparison any more.  Reload the page.");
        await SetAsync(input.Key, input.Amount is not null, input.Amount is { } amount ? Money.ToCents(amount) : null);
    }

    /// <summary>Takes the reminder off Home.  Everything you typed stays.</summary>
    public Task FinishAsync(bool finished) => SetAsync(Finished, finished, null);

    private async Task SetAsync(string key, bool keep, long? cents)
    {
        var note = await db.MoveNotes.FindAsync(key);
        if (!keep) { if (note is not null) db.MoveNotes.Remove(note); }
        else if (note is null) db.MoveNotes.Add(new MoveNote { Key = key, Cents = cents });
        else note.Cents = cents;
        await db.SaveChangesAsync();
    }
}
