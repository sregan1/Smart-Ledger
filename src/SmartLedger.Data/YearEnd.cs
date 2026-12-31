using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <param name="Year">The calendar year the fiscal year starts in.</param>
/// <param name="Tasks">What's worth finishing before the reports go out.</param>
/// <param name="NoTaxLine">Categories used this year that aren't on a tax line.</param>
/// <param name="Problems">What Verify Books found wrong.  Usually nothing.</param>
/// <param name="Adjusting">How many adjusting entries the year has.</param>
public record YearEnd(int Year, DateOnly From, DateOnly To, bool CashBasis, bool Over, bool Locked, bool Sent, bool HasEntries, IReadOnlyList<BookTask> Tasks, IReadOnlyList<string> NoTaxLine, IReadOnlyList<string> Problems,
    int Adjusting, string AccountantEmail);

public partial class ReportService
{
    /// <summary>Whether a year is ready to send to the accountant.</summary>
    public async Task<YearEnd> YearEndAsync(int year, DateOnly today)
    {
        if (year is < 1980 or > 2199) throw new LedgerException("Choose a year.");
        var company = await db.Company.AsNoTracking().SingleAsync();
        var from = new DateOnly(year, company.FiscalYearStartMonth, 1);
        var to = from.AddYears(1).AddDays(-1);
        var used = await db.Lines.Where(l => !l.Transaction.IsVoid && l.Transaction.Date >= from && l.Transaction.Date <= to && l.Account.TaxLine == null).Select(l => new { l.Account.Name, l.Account.Type }).Distinct().ToListAsync();
        TaskKind[] matters = [TaskKind.RecurringStuck, TaskKind.ExpenseStuck, TaskKind.ExpenseLate, TaskKind.Equipment, TaskKind.WriteOff, TaskKind.Unbilled, TaskKind.BankLines, TaskKind.Deposits, TaskKind.Uncategorized, TaskKind.Reconcile, TaskKind.StartingBalances];
        var tasks = await TasksAsync(from, to, new(to.Year, to.Month, 1), to, to, to, false);
        return new(year, from, to, company.CashBasis, to < today, company.ClosingDate >= to, company.YearSentThrough >= to, await db.Transactions.AnyAsync(t => !t.IsVoid && t.Date >= from && t.Date <= to),
            [.. tasks.Where(t => t.Count > 0 && matters.Contains(t.Kind))], [.. used.Where(u => AccountRules.IsProfitAndLoss(u.Type)).Select(u => u.Name).Order()],
            [.. (await VerifyAsync()).Checks.Where(c => !c.Passed).Select(c => c.Detail)],
            await db.Transactions.CountAsync(t => t.IsAdjusting && !t.IsVoid && t.Date >= from && t.Date <= to), company.AccountantEmail);
    }

    /// <summary>Remembers that a year's reports went out, so Home stops asking.</summary>
    public async Task MarkYearSentAsync(int year, string? to, string user)
    {
        var company = await db.Company.SingleAsync();
        var end = new DateOnly(year, company.FiscalYearStartMonth, 1).AddYears(1).AddDays(-1);
        if (company.YearSentThrough is null || company.YearSentThrough < end) company.YearSentThrough = end;
        if (to is not null) company.AccountantEmail = to;
        else db.Note(user, "Changed", "Year", year, $"Reports for the year ended {end:yyyy-MM-dd} marked as sent to the accountant");
        await db.SaveChangesAsync();
    }

    /// <summary>The reports an accountant needs for a year.</summary>
    public async Task<List<Report>> YearPackageAsync(int year)
    {
        var start = await db.Company.Select(c => c.FiscalYearStartMonth).SingleAsync();
        var from = new DateOnly(year, start, 1);
        var to = from.AddYears(1).AddDays(-1);
        var adjusted = await db.Transactions.AnyAsync(t => t.IsAdjusting && !t.IsVoid && t.Date >= from && t.Date <= to);
        // These forms always cover a calendar year, whenever the company's own year starts.
        var contractors = await CreateAsync(ReportKind.Form1099, new(new(year, 12, 31), new(year, 1, 1)));
        return
        [
            await CreateAsync(ReportKind.ProfitAndLoss, new(to, from, Compare: ReportCompare.PreviousYear)),
            await CreateAsync(ReportKind.BalanceSheet, new(to, Compare: ReportCompare.PreviousYear)),
            await CreateAsync(ReportKind.TrialBalance, new(to, Detail: adjusted)),
            await CreateAsync(ReportKind.GeneralLedger, new(to, from)),
            await CreateAsync(ReportKind.TaxSummary, new(to, from)),
            await CreateAsync(ReportKind.Aging, new(to, Detail: true)),
            .. contractors.Rows.Count > 0 ? new[] { contractors } : [],
        ];
    }

    /// <summary>The finished year whose reports haven't been sent, if the books cover it.  Stops asking after six months.</summary>
    private async Task<int?> YearToSendAsync(DateOnly today)
    {
        var company = await db.Company.AsNoTracking().Select(c => new { c.FiscalYearStartMonth, c.YearSentThrough }).SingleAsync();
        var end = FiscalYearStart(today, company.FiscalYearStartMonth).AddDays(-1);
        var from = end.AddDays(1).AddYears(-1);
        if (company.YearSentThrough >= end || today > end.AddMonths(6)) return null;
        // Starting balances and imported history mean the old books cover that year.
        return await db.Transactions.AnyAsync(t => !t.IsVoid && t.Type != TransactionType.OpeningBalance && !db.ImportedEntries.Any(i => i.Id == t.Id) && t.Date >= from && t.Date <= end) ? from.Year : null;
    }
}
