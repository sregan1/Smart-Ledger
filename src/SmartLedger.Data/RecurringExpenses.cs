using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>A cost that repeats, such as rent or a subscription.</summary>
public class RecurringExpense
{
    public int Id { get; set; }
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "";
    public int? VendorId { get; set; }
    public Vendor? Vendor { get; set; }
    /// <summary>The bank account or card it's paid from.</summary>
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public string Memo { get; set; } = "";
    /// <summary>Waits for the real charge from the bank or card.  Otherwise the expense is recorded on its date.</summary>
    public bool WaitForBank { get; set; }
    public Every Every { get; set; }
    public DateOnly FirstDate { get; set; }
    public DateOnly? LastDate { get; set; }
    /// <summary>Dates before this are never expected.  It moves up when the schedule changes or a pause ends.</summary>
    public DateOnly From { get; set; }
    public bool IsActive { get; set; } = true;
    public List<RecurringExpenseLine> Lines { get; set; } = [];
    public List<RecurringExpenseRun> Runs { get; set; } = [];
    /// <summary>Why the next one couldn't be recorded.  Blank when all is well.</summary>
    public string Problem { get; set; } = "";

    public long Cents => Lines.Sum(l => l.Cents);
}

public class RecurringExpenseLine
{
    public int Id { get; set; }
    public int RecurringExpenseId { get; set; }
    public int LineNumber { get; set; }
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public string Description { get; set; } = "";
    public long Cents { get; set; }
    public int? ProjectId { get; set; }
    public Project? Project { get; set; }
    public int? TagId { get; set; }
    public Tag? Tag { get; set; }
}

/// <summary>One due date that has been dealt with.  There can be only one per date, and one date per expense, so nothing is counted twice.</summary>
public class RecurringExpenseRun
{
    public int RecurringExpenseId { get; set; }
    public RecurringExpense Recurring { get; set; } = null!;
    public DateOnly Date { get; set; }
    /// <summary>Blank when the date was skipped.</summary>
    public int? ExpenseId { get; set; }
    public Expense? Expense { get; set; }
    /// <summary>You've been told that its amount was different.</summary>
    public bool AmountSeen { get; set; }
}

public record RecurringExpenseLineInput(int AccountId, string Description, decimal Amount, int? ProjectId = null, int? TagId = null);
public record RecurringExpenseInput(string Name, int? VendorId, int AccountId, string Memo, bool WaitForBank, Every Every, DateOnly FirstDate, DateOnly? LastDate, bool IsActive, IReadOnlyList<RecurringExpenseLineInput> Lines, int Version = 0);

/// <summary>A due date that a bank line may be for.</summary>
/// <param name="Expected">What it usually costs.</param>
/// <param name="CanRecord">False when the amount changed and it's split across categories, so a person has to split it.</param>
public record ExpectedCharge(int RecurringId, string Name, DateOnly Date, decimal Expected, int? VendorId, string Memo, IReadOnlyList<RecurringExpenseLineInput> Lines, bool CanRecord);

public class RecurringExpenseService(LedgerDb db, LedgerService ledger, SpendingService spending)
{
    public Task<int> SaveAsync(int? id, RecurringExpenseInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var r = id is null ? new RecurringExpense() : await LoadAsync(id.Value);
        if (id is not null && r.Version != input.Version) throw new StaleRecordException();
        var name = input.Name.Trim();
        if (name.Length is 0 or > 100) throw new LedgerException("Enter a name of up to 100 characters.");
        if (await db.RecurringExpenses.AnyAsync(x => x.Id != r.Id && x.Name == name)) throw new LedgerException($"You already have a recurring expense named {name}.");
        if (!Enum.IsDefined(input.Every)) throw new LedgerException("Choose how often to repeat.");
        if (input.LastDate < input.FirstDate) throw new LedgerException("The last date can't be before the first one.");
        if (input.FirstDate < new DateOnly(1980, 1, 1) || input.FirstDate > Today.AddYears(5)) throw new LedgerException("Check the first date.");
        foreach (var text in input.Lines.Select(l => l.Description).Append(input.Memo)) Schedules.Check(text);
        if (input.Lines.Any(l => l.Amount == 0)) throw new LedgerException("Enter an amount for every line.");
        // The same checks a real expense gets, so a mistake shows now and not on the first of the month.
        await spending.PreviewAsync(new ExpenseInput(input.FirstDate, input.VendorId, input.AccountId, false, "", input.Memo, [.. input.Lines.Select(l => new ExpenseLineInput(l.AccountId, l.Description, l.Amount, l.ProjectId, TagId: l.TagId))]));

        var moved = id is null || r.FirstDate != input.FirstDate || r.Every != input.Every;
        var resumed = id is not null && !r.IsActive && input.IsActive;
        var done = r.Runs.Count == 0 ? (DateOnly?)null : r.Runs.Max(x => x.Date);
        (r.Name, r.VendorId, r.AccountId, r.Memo, r.WaitForBank, r.Every, r.FirstDate, r.LastDate, r.IsActive, r.Problem) = (name, input.VendorId, input.AccountId, input.Memo.Trim(), input.WaitForBank, input.Every, input.FirstDate, input.LastDate, input.IsActive, "");
        if (moved) r.From = done is { } last && last >= input.FirstDate ? last.AddDays(1) : input.FirstDate;
        if (resumed && r.From < Today) r.From = Today;
        db.RemoveRange(r.Lines);
        r.Lines = [.. input.Lines.Select((l, i) => new RecurringExpenseLine { LineNumber = i + 1, AccountId = l.AccountId, Description = l.Description.Trim(), Cents = Money.ToCents(l.Amount), ProjectId = l.ProjectId, TagId = l.TagId })];
        // Choosing the amount settles any question about the last one.
        foreach (var run in r.Runs) run.AmountSeen = true;
        if (id is null) db.RecurringExpenses.Add(r); else r.Version++;
        await db.SaveChangesAsync();
        db.Note(user, id is null ? "Added" : "Changed", "RecurringExpense", r.Id, $"{name}{(r.IsActive ? "" : " (paused)")}");
        await db.SaveChangesAsync();
        // Something already in your books may be what it's waiting for.
        var books = await db.Expenses.Include(e => e.Transaction).Where(e => e.AccountId == r.AccountId && e.Transaction.Date >= r.From.AddDays(-10) && !db.RecurringExpenseRuns.Any(x => x.ExpenseId == e.Id)).OrderBy(e => e.Transaction.Date).ToListAsync();
        foreach (var expense in books) await LinkAsync(db, expense, expense.Transaction.Date);
        return r.Id;
    });

    public Task DeleteAsync(int id, string user) => ledger.InTransactionAsync(async () =>
    {
        var r = await LoadAsync(id);
        db.RecurringExpenses.Remove(r);
        db.Note(user, "Deleted", "RecurringExpense", id, r.Name);
        return await db.SaveChangesAsync();
    });

    /// <summary>Marks the oldest waiting date as dealt with, without an expense.</summary>
    public Task SkipAsync(int id, DateOnly date, string user) => ledger.InTransactionAsync(async () =>
    {
        var r = await LoadAsync(id);
        if (NextOf(r) != date) throw new StaleRecordException();
        r.Runs.Add(new() { Date = date });
        r.Problem = "";
        db.Note(user, "Skipped", "RecurringExpense", id, $"{r.Name}, {date:yyyy-MM-dd}");
        return await db.SaveChangesAsync();
    });

    /// <summary>Answers "the amount changed": either from now on, or just that once.</summary>
    public Task SettleAmountAsync(int id, bool fromNowOn, string user) => ledger.InTransactionAsync(async () =>
    {
        var r = await LoadAsync(id);
        if (ChangeOf(r) is not { } cents) throw new StaleRecordException();
        if (fromNowOn)
        {
            if (r.Lines.Count != 1) throw new LedgerException("This one is split across categories.  Edit it to say how the new amount is split.");
            r.Lines[0].Cents = cents;
            r.Version++;
            db.Note(user, "Changed", "RecurringExpense", id, $"{r.Name}, now {Money.Format(cents)}");
        }
        foreach (var run in r.Runs) run.AmountSeen = true;
        return await db.SaveChangesAsync();
    });

    /// <summary>
    /// Records what's due for schedules that don't wait for the bank, oldest first.  Safe to run as often as you like.
    /// One that can't be recorded is explained and tried again next time.
    /// </summary>
    /// <returns>How many were recorded.</returns>
    public async Task<int> RunAsync(DateOnly today, string user = RecurringService.Automatic, int? only = null)
    {
        var due = (await db.RecurringExpenses.AsNoTracking().Include(r => r.Runs).Where(r => r.IsActive && !r.WaitForBank && r.From <= today && (only == null || r.Id == only)).ToListAsync())
            .SelectMany(r => WaitingOf(r, today).Select(date => (r.Id, Date: date))).OrderBy(x => x.Date).ThenBy(x => x.Id).ToList();
        var made = 0;
        var stuck = new HashSet<int>();
        foreach (var (id, date) in due)
        {
            if (stuck.Contains(id)) continue;
            db.ChangeTracker.Clear();
            try { if (await MakeAsync(id, date, user)) made++; }
            catch (Exception e) when (e is LedgerException or DbUpdateException)
            {
                stuck.Add(id);
                db.ChangeTracker.Clear();
                var why = e is LedgerException ? e.Message : "Something unexpected went wrong.  It will be tried again.";
                await db.RecurringExpenses.Where(r => r.Id == id).ExecuteUpdateAsync(u => u.SetProperty(r => r.Problem, why));
            }
        }
        db.ChangeTracker.Clear();
        return made;
    }

    private Task<bool> MakeAsync(int id, DateOnly date, string user) => ledger.InTransactionAsync(async () =>
    {
        var r = await LoadAsync(id);
        if (!r.IsActive || r.WaitForBank || r.Runs.Any(x => x.Date == date)) return false;
        await spending.CreateAsync(new ExpenseInput(date, r.VendorId, r.AccountId, false, "", Schedules.Fill(r.Memo, date), [.. LinesOf(r, date).Select(l => new ExpenseLineInput(l.AccountId, l.Description, l.Amount, l.ProjectId, TagId: l.TagId))]), user, (id, date));
        r.Problem = "";
        await db.SaveChangesAsync();
        return true;
    });

    private static List<RecurringExpenseLineInput> LinesOf(RecurringExpense r, DateOnly date) =>
        [.. r.Lines.OrderBy(l => l.LineNumber).Select(l => new RecurringExpenseLineInput(l.AccountId, Schedules.Fill(l.Description, date), Money.FromCents(l.Cents), l.ProjectId, l.TagId))];

    /// <summary>
    /// Ties a new expense to the due date it's for, however it got into your books.  That's what keeps a schedule from
    /// recording it again.
    /// </summary>
    internal static async Task LinkAsync(LedgerDb db, Expense expense, DateOnly date)
    {
        if (expense.IsRefund || await db.Transactions.AnyAsync(t => t.Id == expense.Id && t.IsVoid)) return;
        var near = date.AddDays(11);
        var best = (await db.RecurringExpenses.Include(r => r.Lines).Include(r => r.Runs).Where(r => r.IsActive && r.AccountId == expense.AccountId && r.From <= near).AsSplitQuery().ToListAsync())
            .Where(r => r.VendorId is null || expense.VendorId is null || r.VendorId == expense.VendorId)
            .SelectMany(r => WaitingOf(r, near).Select(due => (r.Id, Due: due, Fit: ExpectedCharges.Fit(r.Cents, expense.Cents, due, date, r.Every, r.VendorId is not null && r.VendorId == expense.VendorId), Recurring: r)))
            // A schedule that records by itself gives way only to something that is plainly the same thing.
            .Where(x => x.Fit > 0 && (x.Recurring.WaitForBank || (x.Recurring.Cents == expense.Cents && x.Recurring.VendorId == expense.VendorId && Math.Abs(x.Due.DayNumber - date.DayNumber) <= 3)))
            .OrderByDescending(x => x.Fit).ThenBy(x => x.Due).ThenBy(x => x.Id).FirstOrDefault();
        if (best.Recurring is null) return;
        db.RecurringExpenseRuns.Add(new() { RecurringExpenseId = best.Id, Date = best.Due, ExpenseId = expense.Id });
        await db.SaveChangesAsync();
    }

    /// <summary>What's expected on a bank account or card, for the bank page.</summary>
    internal static async Task<List<(RecurringExpense Recurring, DateOnly Due)>> ExpectedAsync(LedgerDb db, int accountId, DateOnly through)
    {
        var near = through.AddDays(10);
        return [.. (await db.RecurringExpenses.AsNoTracking().AsSplitQuery().Include(r => r.Vendor).Include(r => r.Lines).Include(r => r.Runs).Where(r => r.IsActive && r.WaitForBank && r.AccountId == accountId && r.From <= near).ToListAsync())
            .SelectMany(r => WaitingOf(r, near).Select(due => (r, due)))];
    }

    internal static ExpectedCharge Describe(RecurringExpense r, DateOnly due, long actual)
    {
        var lines = LinesOf(r, due);
        if (lines.Count == 1) lines[0] = lines[0] with { Amount = Money.FromCents(actual) };
        return new(r.Id, r.Name, due, Money.FromCents(r.Cents), r.VendorId, Schedules.Fill(r.Memo, due), lines, lines.Count == 1 || r.Cents == actual);
    }

    /// <summary>The words that tell whose charge it is.</summary>
    internal static bool IsNamed(RecurringExpense r, string description) => ReceiptText.ShareWord(description, $"{r.Name} {r.Vendor?.Name}");

    /// <summary>Dates that have come and still have no expense.</summary>
    public static IEnumerable<DateOnly> WaitingOf(RecurringExpense r, DateOnly today)
    {
        var done = r.Runs.Select(x => x.Date).ToHashSet();
        return Schedules.Dates(r.FirstDate, r.Every, r.LastDate, r.From, today).Where(d => !done.Contains(d));
    }

    /// <summary>The next date without an expense, or nothing if it has ended.</summary>
    public static DateOnly? NextOf(RecurringExpense r)
    {
        var after = r.From > r.FirstDate ? r.From : r.FirstDate;
        var last = r.Runs.Count == 0 ? after : r.Runs.Max(x => x.Date);
        return WaitingOf(r, (last > after ? last : after).AddYears(2)).Cast<DateOnly?>().FirstOrDefault();
    }

    /// <summary>What the last one cost, when that isn't what the schedule says and you haven't been asked yet.</summary>
    public static long? ChangeOf(RecurringExpense r) =>
        r.Runs.Where(x => x.Expense is { Transaction.IsVoid: false }).MaxBy(x => x.Date) is { AmountSeen: false } last && last.Expense!.Cents != r.Cents ? last.Expense.Cents : null;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    public static IQueryable<RecurringExpense> Query(LedgerDb db) => db.RecurringExpenses.AsSplitQuery().Include(r => r.Vendor).Include(r => r.Account).Include(r => r.Lines.OrderBy(l => l.LineNumber)).Include(r => r.Runs).ThenInclude(x => x.Expense).ThenInclude(e => e!.Transaction);
    private async Task<RecurringExpense> LoadAsync(int id) => await Query(db).SingleOrDefaultAsync(r => r.Id == id) ?? throw new RecordNotFoundException("recurring expense");
}

public partial class ReportService
{
    /// <param name="expectedBy">A charge due by this day should have shown up.</param>
    private async Task<List<BookTask>> RecurringExpenseTasksAsync(DateOnly expectedBy, bool isHome)
    {
        var all = await RecurringExpenseService.Query(db).AsNoTracking().Where(r => r.IsActive).OrderBy(r => r.Name).ToListAsync();
        var stuck = all.Where(r => !r.WaitForBank && r.Problem != "" && RecurringExpenseService.WaitingOf(r, expectedBy.AddDays(isHome ? ExpectedCharges.LateAfter + 1 : 0)).Any()).Select(r => $"{r.Name}: {r.Problem}").ToList();
        var late = all.Where(r => r.WaitForBank).SelectMany(r => RecurringExpenseService.WaitingOf(r, expectedBy).Take(1).Select(due => (r.Name, r.Cents))).ToList();
        var changed = isHome ? all.Where(r => RecurringExpenseService.ChangeOf(r) is not null).Select(r => $"{r.Name} was {Money.Format(RecurringExpenseService.ChangeOf(r)!.Value)}, not {Money.Format(r.Cents)}").ToList() : [];
        List<BookTask> tasks = [new(TaskKind.ExpenseStuck, stuck.Count, 0, stuck), new(TaskKind.ExpenseLate, late.Count, Money.FromCents(late.Sum(l => l.Cents)), [.. late.Select(l => l.Name)]), new(TaskKind.ExpenseChanged, changed.Count, 0, changed)];
        // Someone who doesn't use these isn't told that they're up to date.
        return [.. tasks.Where(t => t.Count > 0 || (!isHome && t.Kind == TaskKind.ExpenseLate && all.Any(r => r.WaitForBank)))];
    }
}
