using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>Something the books need from you.</summary>
public enum TaskKind { RecurringStuck, RecurringNew, BankLines, Deposits, NotSent, Reminders, Overdue, Uncategorized, Reconcile, StartingBalances }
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
        var tasks = (await TasksAsync(yearStart, today, today.AddDays(-35), today)).Where(t => t.Count > 0).ToList();
        var due = await new ReminderService(db).DueAsync(today);
        if (due.Count == 0) return tasks;
        // When every late invoice has a reminder waiting, saying both would repeat itself.
        tasks.RemoveAll(t => t.Kind == TaskKind.Overdue && t.Count == due.Count);
        tasks.Insert(tasks.TakeWhile(t => t.Kind < TaskKind.Reminders).Count(), new(TaskKind.Reminders, due.Count, due.Sum(d => d.Balance), []));
        return tasks;
    }

    /// <summary>What's left to do before a month can be called finished.</summary>
    public async Task<MonthEnd> MonthEndAsync(int year, int month)
    {
        if (year is < 1980 or > 2200 || month is < 1 or > 12) throw new LedgerException("Choose a month.");
        var from = new DateOnly(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);
        // A card's statement can end mid-month, so any statement ending in the month counts.
        return new(from, to, await db.Company.AnyAsync(c => c.ClosingDate >= to), await TasksAsync(from, to, from, to));
    }

    /// <param name="reconciledSince">An account counts as reconciled if its last statement is on or after this.</param>
    private async Task<List<BookTask>> TasksAsync(DateOnly from, DateOnly to, DateOnly reconciledSince, DateOnly overdueOn)
    {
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
        return [Make(TaskKind.RecurringStuck, stuck.Count, names: stuck), Make(TaskKind.RecurringNew, made.Count, made.Sum(o => o.Owed)), Make(TaskKind.BankLines, bank), Make(TaskKind.Deposits, waiting.Count, waiting.Sum()), Make(TaskKind.NotSent, unsent.Count, unsent.Sum(o => o.Owed)), Make(TaskKind.Overdue, late.Count, late.Sum(o => o.Owed)),
            Make(TaskKind.Uncategorized, unsorted.Count, unsorted.Sum(Math.Abs)), Make(TaskKind.Reconcile, behind.Count, names: behind), Make(TaskKind.StartingBalances, starting == 0 ? 0 : 1, starting)];
    }
}
