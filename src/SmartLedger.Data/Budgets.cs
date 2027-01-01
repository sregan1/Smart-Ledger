using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <param name="Months">Twelve amounts, starting with the first month of the fiscal year.</param>
/// <param name="LastYear">What really happened, on the company's usual basis.</param>
public record BudgetRow(int AccountId, string Name, bool IsIncome, IReadOnlyList<decimal> Months, IReadOnlyList<decimal> LastYear);
/// <param name="From">The first day of the fiscal year.</param>
/// <param name="Exists">False until something has been saved.</param>
public record BudgetYear(DateOnly From, DateOnly To, bool Exists, bool HasLastYear, bool HasLastBudget, IReadOnlyList<BudgetRow> Rows);
public record BudgetAmounts(int AccountId, IReadOnlyList<decimal> Months);
public record BudgetInput(IReadOnlyList<BudgetAmounts> Rows);
public enum BudgetSource { LastYear, LastBudget }

/// <summary>Plans for income and spending.  Nothing here changes the ledger.</summary>
public class BudgetService(LedgerDb db, ReportService reports)
{
    /// <summary>The fiscal year that starts in a calendar year.</summary>
    public async Task<BudgetYear> GetAsync(int year)
    {
        var from = await StartAsync(year);
        var accounts = await db.Accounts.AsNoTracking().OrderBy(a => a.Number).ThenBy(a => a.Name).ToListAsync();
        var (saved, last) = (await SavedAsync(from), await reports.MonthsAsync(from.AddYears(-1)));
        var hasLastBudget = await db.Budgets.AnyAsync(b => b.Month >= from.AddYears(-1) && b.Month < from);
        var rows = accounts.Where(a => AccountRules.IsProfitAndLoss(a.Type)).Select(a => new { a, Now = saved.GetValueOrDefault(a.Id), Then = last.GetValueOrDefault(a.Id) })
            // Uncategorized amounts are waiting for a real category, so there's nothing to plan.
            .Where(x => x.Now is not null || x.Then is not null || (x.a.IsActive && x.a.Role == SystemRole.None))
            .OrderBy(x => AccountRules.ClassOf(x.a.Type)).ThenBy(x => x.a.Type)
            .Select(x => new BudgetRow(x.a.Id, x.a.Name, AccountRules.ClassOf(x.a.Type) == AccountClass.Income, Amounts(x.Now), Amounts(x.Then))).ToList();
        return new(from, from.AddYears(1).AddDays(-1), saved.Count > 0, last.Count > 0, hasLastBudget, rows);
    }

    /// <summary>Works out a starting point without saving it.</summary>
    public async Task<List<BudgetAmounts>> SuggestAsync(int year, BudgetSource source, decimal percent)
    {
        if (percent is < -100 or > 1000) throw new LedgerException("Choose a percent between -100 and 1,000.");
        var before = (await StartAsync(year)).AddYears(-1);
        var amounts = source == BudgetSource.LastYear ? await reports.MonthsAsync(before) : await SavedAsync(before);
        var e4 = Money.ToE4(percent);
        return [.. amounts.Select(a => new BudgetAmounts(a.Key, [.. a.Value.Select(c => Money.FromCents(BudgetRules.Raise(c, e4)))]))];
    }

    /// <summary>Replaces the whole year's budget.</summary>
    public async Task SaveAsync(int year, BudgetInput input, string user)
    {
        var from = await StartAsync(year);
        var ids = input.Rows.Select(r => r.AccountId).ToList();
        if (ids.Distinct().Count() != ids.Count) throw new LedgerException("Each category can be in the budget only once.");
        var types = await db.Accounts.Where(a => ids.Contains(a.Id)).Select(a => new { a.Id, a.Type }).ToDictionaryAsync(a => a.Id, a => a.Type);
        if (ids.Any(id => !types.TryGetValue(id, out var type) || !AccountRules.IsProfitAndLoss(type))) throw new LedgerException("A budget is for income and expense categories.");
        if (input.Rows.Any(r => r.Months.Count != BudgetRules.Months)) throw new LedgerException("Enter an amount for each of the 12 months.");
        if (input.Rows.Any(r => r.Months.Any(m => m < 0))) throw new LedgerException("Budget amounts can't be below zero.");

        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Budgets.Where(b => b.Month >= from && b.Month < from.AddYears(1)).ExecuteDeleteAsync();
        db.Budgets.AddRange(input.Rows.SelectMany(r => r.Months.Select((m, i) => new BudgetAmount { AccountId = r.AccountId, Month = from.AddMonths(i), Cents = Money.ToCents(m) })).Where(b => b.Cents != 0));
        db.Note(user, "Changed", "Budget", year, $"Budget for the year starting {from:yyyy-MM-dd} saved");
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    private async Task<DateOnly> StartAsync(int year)
    {
        if (year is < 1981 or > 2199) throw new LedgerException("Choose a year.");
        return new(year, await db.Company.Select(c => c.FiscalYearStartMonth).SingleAsync(), 1);
    }

    private async Task<Dictionary<int, long[]>> SavedAsync(DateOnly from)
    {
        var result = new Dictionary<int, long[]>();
        foreach (var b in await db.Budgets.AsNoTracking().Where(b => b.Month >= from && b.Month < from.AddYears(1)).ToListAsync())
        {
            if (!result.TryGetValue(b.AccountId, out var months)) result[b.AccountId] = months = new long[BudgetRules.Months];
            months[((b.Month.Year - from.Year) * 12) + b.Month.Month - from.Month] = b.Cents;
        }
        return result;
    }

    private static List<decimal> Amounts(long[]? cents) => [.. (cents ?? new long[BudgetRules.Months]).Select(Money.FromCents)];
}

public record OverBudget(string Name, decimal Spent, decimal Budget);

public partial class ReportService
{
    /// <summary>A year of income and spending, by category and month.  Income and costs are both above zero when normal.</summary>
    public async Task<Dictionary<int, long[]>> MonthsAsync(DateOnly from)
    {
        var cash = await db.Company.Select(c => c.CashBasis).SingleAsync();
        var types = await db.Accounts.AsNoTracking().Select(a => new { a.Id, a.Type }).ToDictionaryAsync(a => a.Id, a => a.Type);
        var result = new Dictionary<int, long[]>();
        for (var i = 0; i < BudgetRules.Months; i++)
            foreach (var (id, cents) in await SumBetweenAsync(from.AddMonths(i), from.AddMonths(i + 1).AddDays(-1), cash))
            {
                if (cents == 0 || !AccountRules.IsProfitAndLoss(types[id])) continue;
                if (!result.TryGetValue(id, out var months)) result[id] = months = new long[BudgetRules.Months];
                months[i] = AccountRules.IsDebitNormal(types[id]) ? cents : -cents;
            }
        return result;
    }

    private async Task<Dictionary<int, long>> BudgetedAsync(DateOnly from, DateOnly to) =>
        (await db.Budgets.AsNoTracking().Where(b => b.Month >= from && b.Month <= to).Select(b => new { b.AccountId, b.Cents }).ToListAsync()).GroupBy(b => b.AccountId).ToDictionary(g => g.Key, g => g.Sum(b => b.Cents));

    /// <summary>Income and costs for each year of imported history, on the cash basis, to compare with the old program's own report.</summary>
    public async Task<List<HistoryYear>> HistoryYearsAsync(DateOnly first, DateOnly last)
    {
        var types = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Type);
        var years = new List<HistoryYear>();
        for (var from = first; from <= last;)
        {
            from = FiscalYearStart(from, await db.Company.Select(c => c.FiscalYearStartMonth).SingleAsync());
            var to = from.AddYears(1).AddDays(-1);
            var sums = await SumBetweenAsync(from, to, true);
            var (income, costs) = (-sums.Where(s => AccountRules.ClassOf(types[s.Key]) == AccountClass.Income).Sum(s => s.Value), sums.Where(s => AccountRules.ClassOf(types[s.Key]) == AccountClass.Expense).Sum(s => s.Value));
            years.Add(new(from, to, Money.FromCents(income), Money.FromCents(costs), Money.FromCents(income - costs)));
            from = to.AddDays(1);
        }
        return years;
    }

    /// <summary>Budgets are made by the month, so this always covers whole months.</summary>
    private static (DateOnly From, DateOnly To) WholeMonths(DateOnly from, DateOnly to) => (new(from.Year, from.Month, 1), new DateOnly(to.Year, to.Month, 1).AddMonths(1).AddDays(-1));

    private async Task<Built> BudgetAsync(Setup setup, DateOnly from, DateOnly to)
    {
        var (actual, budget) = (await SumBetweenAsync(from, to, setup.Cash), await BudgetedAsync(from, to));
        IReadOnlyList<ReportColumn> columns = [new("Actual", From: from, To: to), new("Budget"), new("Left"), new("Used", ReportValueKind.Percent)];
        if (budget.Count == 0) return new("Budget vs. Actual", [""], columns, []);
        var rows = new List<ReportRow>();
        void Add(ReportRowKind kind, int level, string name, (long Actual, long Budget) v, int? account = null) => rows.Add(new(kind, level, [name],
            [Money.FromCents(v.Actual), Money.FromCents(v.Budget), Money.FromCents(v.Budget - v.Actual), v.Budget <= 0 ? null : Math.Round(v.Actual * 100m / v.Budget, 1, MidpointRounding.AwayFromZero)], account));

        (long Actual, long Budget) Group(string title, params AccountType[] types)
        {
            (long Actual, long Budget) total = (0, 0);
            var start = rows.Count;
            foreach (var a in setup.Accounts.Where(a => types.Contains(a.Type)))
            {
                var v = (Actual: (AccountRules.IsDebitNormal(a.Type) ? 1 : -1) * actual.GetValueOrDefault(a.Id), Budget: budget.GetValueOrDefault(a.Id));
                if (v == (0, 0)) continue;
                total = (total.Actual + v.Actual, total.Budget + v.Budget);
                Add(ReportRowKind.Line, 1, a.Name, v, a.Id);
            }
            if (rows.Count == start) return total;
            rows.Insert(start, new(ReportRowKind.Section, 0, [title], [null, null, null, null]));
            Add(ReportRowKind.Subtotal, 0, $"Total {title.ToLowerInvariant()}", total);
            return total;
        }
        var income = Group("Income", AccountType.Income, AccountType.OtherIncome);
        var costs = Group("Spending", AccountType.CostOfServices, AccountType.Expense, AccountType.OtherExpense);
        Add(ReportRowKind.Total, 0, "Net income (profit)", (income.Actual - costs.Actual, income.Budget - costs.Budget));
        return new("Budget vs. Actual", [""], columns, rows);
    }

    /// <summary>Categories that have used up more than planned this year through this month.  Months before the budget begins had no plan, so they don't count.</summary>
    public async Task<List<OverBudget>> OverBudgetAsync(DateOnly today)
    {
        var company = await db.Company.AsNoTracking().Select(c => new { c.CashBasis, c.FiscalYearStartMonth }).SingleAsync();
        var (from, to) = WholeMonths(FiscalYearStart(today, company.FiscalYearStartMonth), today);
        var budget = await BudgetedAsync(from, to);
        if (budget.Count == 0) return [];
        from = await db.Budgets.Where(b => b.Month >= from && b.Cents != 0).MinAsync(b => (DateOnly?)b.Month) ?? from;
        var actual = await SumBetweenAsync(from, to, company.CashBasis);
        return [.. (await db.Accounts.AsNoTracking().OrderBy(a => a.Number).ThenBy(a => a.Name).ToListAsync()).Where(a => AccountRules.ClassOf(a.Type) == AccountClass.Expense && budget.TryGetValue(a.Id, out var b) && actual.GetValueOrDefault(a.Id) > b)
            .Select(a => new OverBudget(a.Name, Money.FromCents(actual[a.Id]), Money.FromCents(budget[a.Id])))];
    }
}
