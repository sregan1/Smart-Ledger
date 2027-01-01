using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>Something the books need from you.</summary>
public enum TaskKind { RecurringStuck, RecurringNew, ExpenseStuck, ExpenseLate, ExpenseChanged, Equipment, WriteOff, Bills, Unbilled, BankStopped, BankLines, Deposits, NotSent, Reminders, Estimates, Overdue, Uncategorized, Reconcile, StartingBalances, OverBudget, YearEnd, BackupCopy, Receipts, MissingReceipts, CleanUp, AccountantAsked, LoanDue }
/// <param name="Count">Zero means it's done.</param>
/// <param name="Names">Which accounts, when that matters.</param>
public record BookTask(TaskKind Kind, int Count, decimal Amount, IReadOnlyList<string> Names);

public record CashPlace(int AccountId, string Name, bool IsCard, decimal Balance);
public record MonthFigures(DateOnly Month, decimal Income, decimal Spending);
/// <param name="Waiting">Checks received but not deposited.</param>
/// <param name="Owed">What customers owe, less any unused credit.</param>
public record Overview(DateOnly AsOf, bool CashBasis, IReadOnlyList<CashPlace> Places, decimal Cash, decimal Waiting, decimal Owed, decimal Overdue, int UnpaidCount, int OverdueCount,
    decimal YearIncome, decimal YearSpending, DateOnly YearStart, IReadOnlyList<MonthFigures> Months, IReadOnlyList<BookTask> Tasks);
public record MonthEnd(DateOnly From, DateOnly To, bool Locked, IReadOnlyList<BookTask> Tasks);

public partial class ReportService
{
    /// <summary>The whole business at a glance.</summary>
    public async Task<Overview> OverviewAsync(DateOnly today)
    {
        var company = await db.Company.AsNoTracking().Select(c => new { c.CashBasis, c.FiscalYearStartMonth }).SingleAsync();
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id);
        var balances = await SumAsync(db.Lines.Where(l => !l.Transaction.IsVoid && l.Transaction.Date <= today));
        var places = accounts.Values.Where(a => a.Type is AccountType.Bank or AccountType.CreditCard && (a.IsActive || balances.GetValueOrDefault(a.Id) != 0)).OrderBy(a => a.Type).ThenBy(a => a.Number).ThenBy(a => a.Name)
            .Select(a => new CashPlace(a.Id, a.Name, a.Type == AccountType.CreditCard, Money.FromCents((a.Type == AccountType.CreditCard ? -1 : 1) * balances.GetValueOrDefault(a.Id)))).ToList();
        var unpaid = await db.Sales.Where(s => s.Transaction.Type == TransactionType.Invoice && !s.Transaction.IsVoid && s.Transaction.Date <= today)
            .Select(s => new { s.DueDate, Owed = s.TotalCents - db.Applications.Where(a => a.InvoiceId == s.Id && a.Date <= today).Sum(a => a.Cents) }).Where(s => s.Owed != 0).ToListAsync();

        (decimal, decimal) Split(Dictionary<int, long> sums) => (Money.FromCents(-sums.Where(s => AccountRules.ClassOf(accounts[s.Key].Type) == AccountClass.Income).Sum(s => s.Value)), Money.FromCents(sums.Where(s => AccountRules.ClassOf(accounts[s.Key].Type) == AccountClass.Expense).Sum(s => s.Value)));
        var months = new List<MonthFigures>();
        for (var i = 5; i >= 0; i--)
        {
            var month = new DateOnly(today.Year, today.Month, 1).AddMonths(-i);
            var end = month.AddMonths(1).AddDays(-1);
            var (income, spending) = Split(await SumBetweenAsync(month, end < today ? end : today, company.CashBasis));
            months.Add(new(month, income, spending));
        }
        var yearStart = FiscalYearStart(today, company.FiscalYearStartMonth);
        var (yearIncome, yearSpending) = Split(await SumBetweenAsync(yearStart, today, company.CashBasis));
        long Role(SystemRole role) => balances.GetValueOrDefault(accounts.Values.Single(a => a.Role == role).Id);
        return new(today, company.CashBasis, places, places.Where(p => !p.IsCard).Sum(p => p.Balance), Money.FromCents(Role(SystemRole.UndepositedFunds)), Money.FromCents(Role(SystemRole.AccountsReceivable)),
            Money.FromCents(unpaid.Where(u => u.DueDate < today).Sum(u => u.Owed)), unpaid.Count, unpaid.Count(u => u.DueDate < today), yearIncome, yearSpending, yearStart, months,
            [.. await HomeTasksAsync(yearStart, today)]);
    }

    /// <summary>Only what needs doing today.</summary>
    private async Task<IEnumerable<BookTask>> HomeTasksAsync(DateOnly yearStart, DateOnly today)
    {
        // Last year still needs its categories until it's locked, most of all at tax time.
        var closed = await db.Company.Select(c => c.ClosingDate).SingleAsync();
        var open = closed is { } day && day >= yearStart.AddYears(-1) ? day.AddDays(1) : yearStart.AddYears(-1);
        var tasks = (await TasksAsync(open, today, today.AddDays(-35), today, new DateOnly(today.Year, today.Month, 1).AddDays(-1), today.AddDays(-ExpectedCharges.LateAfter - 1), true)).Where(t => t.Count > 0).ToList();
        await AddEstimatesAsync(tasks, today);
        var over = await OverBudgetAsync(today);
        if (over.Count > 0) tasks.Add(new(TaskKind.OverBudget, over.Count, over.Sum(o => o.Spent - o.Budget), [.. over.Select(o => o.Name)]));
        await AddReceiptsAsync(tasks);
        await AddBankConnectionAsync(tasks, today);
        tasks.RemoveAll(t => t.Count == 0);
        await AddCleanUpAsync(tasks, today);
        if (await db.AccountantQuestions.CountAsync(q => q.Answer == "") is > 0 and var asked) tasks.Add(new(TaskKind.AccountantAsked, asked, 0, []));
        await AddLoansAsync(tasks, today);
        tasks.RemoveAll(t => t.Count == 0);
        if (await YearToSendAsync(today) is { } year) tasks.Add(new(TaskKind.YearEnd, 1, 0, [$"{year}"]));
        var due = await new ReminderService(db).DueAsync(today);
        if (due.Count == 0) return tasks;
        // When every late invoice has a reminder waiting, saying both would repeat itself.
        tasks.RemoveAll(t => t.Kind == TaskKind.Overdue && t.Count == due.Count);
        tasks.Insert(tasks.TakeWhile(t => t.Kind < TaskKind.Reminders).Count(), new(TaskKind.Reminders, due.Count, due.Sum(d => d.Balance), []));
        return tasks;
    }

    /// <summary>Estimates worth following up: sent a week ago or about to expire, with no answer.  Long-dead ones are left alone.</summary>
    private async Task AddEstimatesAsync(List<BookTask> tasks, DateOnly today)
    {
        var (weekAgo, soon, dead) = (DateTime.UtcNow.AddDays(-7), today.AddDays(7), today.AddDays(-30));
        var waiting = await db.Estimates.Where(e => e.SentAt != null && e.Answer == EstimateAnswer.Waiting && e.ExpiresOn >= dead && (e.SentAt <= weekAgo || e.ExpiresOn <= soon) && !db.Sales.Any(s => s.EstimateId == e.Id && !s.Transaction.IsVoid)).Select(e => e.TotalCents).ToListAsync();
        if (waiting.Count > 0) tasks.Insert(tasks.TakeWhile(t => t.Kind < TaskKind.Estimates).Count(), new(TaskKind.Estimates, waiting.Count, Money.FromCents(waiting.Sum()), []));
    }

    /// <summary>What's left to do before a month can be called finished.</summary>
    public async Task<MonthEnd> MonthEndAsync(int year, int month)
    {
        if (year is < 1980 or > 2200 || month is < 1 or > 12) throw new LedgerException("Choose a month.");
        var from = new DateOnly(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);
        // A card's statement can end mid-month, so any statement ending in the month counts.
        var tasks = await TasksAsync(from, to, from, to, to, to, false);
        var company = await db.Company.AsNoTracking().Select(c => new { c.ClosingDate, c.YearSentThrough, c.FiscalYearStartMonth }).SingleAsync();
        await AddReceiptsAsync(tasks, from, to);
        await AddLoansAsync(tasks, to);
        // The last month of the year has one more job.
        if (to.AddDays(1).Month == company.FiscalYearStartMonth) tasks.Add(new(TaskKind.YearEnd, company.YearSentThrough >= to ? 0 : 1, 0, [$"{to.AddDays(1).Year - 1}"]));
        return new(from, to, company.ClosingDate >= to, tasks);
    }

    private async Task AddLoansAsync(List<BookTask> tasks, DateOnly by)
    {
        if (!await db.Loans.AnyAsync()) return;
        var due = await LoanService.DueAsync(db, by);
        tasks.Add(new(TaskKind.LoanDue, due.Count, due.Sum(l => l.Payment), [.. due.Select(l => l.Name)]));
    }

    /// <param name="from">The start of the period being checked.</param>
    /// <param name="billedThrough">Work done by this day should be on an invoice.</param>
    /// <param name="expectedBy">A recurring charge due by this day should have shown up.</param>
    /// <param name="reconciledSince">An account counts as reconciled if its last statement is on or after this.</param>
    private async Task<List<BookTask>> TasksAsync(DateOnly from, DateOnly to, DateOnly reconciledSince, DateOnly overdueOn, DateOnly billedThrough, DateOnly expectedBy, bool isHome)
    {
        var unbilled = await new BillingService(db).WaitingAsync(billedThrough);
        var bank = await db.BankLines.CountAsync(b => b.Status == BankLineStatus.ToReview && b.Date <= to);
        var waiting = await db.Payments.Where(p => !p.Transaction.IsVoid && p.Transaction.Date <= to && p.Account.Role == SystemRole.UndepositedFunds && (p.DepositId == null || p.Deposit!.Transaction.Date > to)).Select(p => p.Cents).ToListAsync();
        var open = await db.Sales.Where(s => s.Transaction.Type == TransactionType.Invoice && !s.Transaction.IsVoid && s.Transaction.Date <= to)
            .Select(s => new { s.DueDate, s.SentAt, IsNew = s.SentAt == null && db.RecurringRuns.Any(r => r.InvoiceId == s.Id), Owed = s.TotalCents - db.Applications.Where(a => a.InvoiceId == s.Id && a.Date <= to).Sum(a => a.Cents) }).Where(s => s.Owed > 0).ToListAsync();
        var unsorted = await db.Lines.Where(l => !l.Transaction.IsVoid && l.Transaction.Date >= from && l.Transaction.Date <= to && (l.Account.Role == SystemRole.UncategorizedIncome || l.Account.Role == SystemRole.UncategorizedExpense)).Select(l => l.Cents).ToListAsync();
        var behind = await db.Accounts.Where(a => (a.Type == AccountType.Bank || a.Type == AccountType.CreditCard) && a.IsActive && db.Lines.Any(l => l.AccountId == a.Id && !l.Transaction.IsVoid && l.Transaction.Date <= reconciledSince)
            && !db.Reconciliations.Any(r => r.AccountId == a.Id && r.CompletedAt != null && r.StatementDate >= reconciledSince)).OrderBy(a => a.Number).Select(a => a.Name).ToListAsync();
        var starting = await db.Lines.Where(l => !l.Transaction.IsVoid && l.Account.Role == SystemRole.OpeningBalanceEquity && l.Transaction.Date <= to).SumAsync(l => l.Cents);
        var stuck = (await db.Recurring.AsNoTracking().Include(r => r.Runs).Where(r => r.IsActive && r.Problem != "").OrderBy(r => r.Name).ToListAsync()).Where(r => RecurringService.WaitingOf(r, to).Any()).Select(r => $"{r.Name}: {r.Problem}").ToList();
        BookTask Make(TaskKind kind, int count, long cents = 0, IReadOnlyList<string>? names = null) => new(kind, count, Money.FromCents(Math.Abs(cents)), names ?? []);
        var (late, unsent, made) = (open.Where(o => o.DueDate < overdueOn).ToList(), open.Where(o => o.SentAt is null && !o.IsNew).ToList(), open.Where(o => o.IsNew).ToList());
        return [Make(TaskKind.RecurringStuck, stuck.Count, names: stuck), Make(TaskKind.RecurringNew, made.Count, made.Sum(o => o.Owed)), .. await RecurringExpenseTasksAsync(expectedBy, isHome), .. await EquipmentTasksAsync(from, to, isHome), await BillsDueAsync(to, isHome), Make(TaskKind.Unbilled, unbilled.Customers, unbilled.Cents), Make(TaskKind.BankLines, bank), Make(TaskKind.Deposits, waiting.Count, waiting.Sum()), Make(TaskKind.NotSent, unsent.Count, unsent.Sum(o => o.Owed)), Make(TaskKind.Overdue, late.Count, late.Sum(o => o.Owed)),
            Make(TaskKind.Uncategorized, unsorted.Count, unsorted.Sum(Math.Abs)), Make(TaskKind.Reconcile, behind.Count, names: behind), Make(TaskKind.StartingBalances, starting == 0 ? 0 : 1, starting)];
    }
}
