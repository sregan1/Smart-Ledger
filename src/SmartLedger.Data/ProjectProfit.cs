using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <param name="Billed">Income when billed, before sales tax and less credit memos.</param>
/// <param name="Paid">Income when paid.</param>
/// <param name="Profit">What was billed, less costs.</param>
/// <param name="PerHour">Profit for each hour worked, or empty when there are no hours.</param>
/// <param name="PerHourWhenBilled">The same, once the work and fee still waiting are billed.  Empty when nothing is waiting.</param>
public record ProjectEarnings(decimal Billed, decimal Paid, decimal Costs, decimal Profit, decimal? PerHour, decimal? PerHourWhenBilled);

public partial class ReportService
{
    /// <summary>One income or cost line of the ledger, with the customer and project it was for.  Income and costs are both above zero when normal.</summary>
    /// <param name="EntryId">What made it count: the invoice or bill itself, or on the cash basis, its payment.</param>
    private record WorkLine(int AccountId, bool IsIncome, long Cents, int? CustomerId, int? ProjectId, DateOnly Date, int EntryId, int DocumentId, int LineNumber, int? TagId, string Memo);

    private static decimal? PerHour(long cents, long minutes) => minutes == 0 ? null : decimal.Round(cents / 100m * 60 / minutes, 2, MidpointRounding.AwayFromZero);

    /// <summary>Every line that Profit & Loss counts between two dates.  They're the same ledger lines, so the two reports can't disagree.</summary>
    private async Task<List<WorkLine>> WorkLinesAsync(DateOnly from, DateOnly to, bool cash)
    {
        var types = await db.Accounts.AsNoTracking().Select(a => new { a.Id, a.Type }).ToDictionaryAsync(a => a.Id, a => a.Type);
        var lines = await db.Lines.AsNoTracking().Where(l => !l.Transaction.IsVoid && l.Transaction.Date >= from && l.Transaction.Date <= to
                && (!cash || (l.Transaction.Type != TransactionType.Invoice && l.Transaction.Type != TransactionType.CreditMemo && l.Transaction.Type != TransactionType.Bill && l.Transaction.Type != TransactionType.VendorCredit)))
            .Select(l => new { Entry = l.TransactionId, l.LineNumber, l.AccountId, l.Cents, l.Transaction.Date, Cause = l.TransactionId, l.TagId, l.Memo }).ToListAsync();
        if (cash)
        {
            var memos = await db.Lines.AsNoTracking().Where(l => l.Memo != "" && (l.Transaction.Type == TransactionType.Invoice || l.Transaction.Type == TransactionType.CreditMemo || l.Transaction.Type == TransactionType.Bill || l.Transaction.Type == TransactionType.VendorCredit)).ToDictionaryAsync(l => (l.TransactionId, l.LineNumber), l => l.Memo);
            lines.AddRange((await CashLinesAsync(to)).Where(c => c.Date >= from && c.DocumentId != 0).Select(c => new { Entry = c.DocumentId, c.LineNumber, c.AccountId, c.Cents, c.Date, Cause = c.SourceId, c.TagId, Memo = memos.GetValueOrDefault((c.DocumentId, c.LineNumber), "") }));
        }

        // An invoice posts what the customer owes first, then each line that isn't zero, in order.
        var owners = new Dictionary<(int, int), (int? Customer, int? Project)>();
        foreach (var sale in await db.Sales.AsNoTracking().Select(s => new { s.Id, s.CustomerId, Projects = s.Lines.Where(l => l.Cents != 0).OrderBy(l => l.LineNumber).Select(l => l.ProjectId).ToList() }).ToListAsync())
            for (var i = 0; i < sale.Projects.Count; i++) owners[(sale.Id, i + 2)] = (sale.CustomerId, sale.Projects[i]);
        // An expense posts what paid for it first, then every line.  One without a project may still be for a customer.
        var billed = await db.BillableCosts.AsNoTracking().Select(c => new { Id = c.ExpenseId ?? c.VendorBillId!.Value, c.LineNumber, c.CustomerId }).ToDictionaryAsync(c => (c.Id, c.LineNumber), c => c.CustomerId);
        int? BilledTo(int entry, int line) => billed.TryGetValue((entry, line), out var customer) ? customer : null;
        foreach (var l in await db.Set<ExpenseLine>().AsNoTracking().Select(l => new { l.ExpenseId, l.LineNumber, l.ProjectId, CustomerId = l.Project == null ? (int?)null : l.Project.CustomerId }).ToListAsync())
            owners[(l.ExpenseId, l.LineNumber + 1)] = (l.CustomerId ?? BilledTo(l.ExpenseId, l.LineNumber), l.ProjectId);

        // So does a bill.
        foreach (var l in await db.Set<VendorBillLine>().AsNoTracking().Select(l => new { l.BillId, l.LineNumber, l.ProjectId, CustomerId = l.Project == null ? (int?)null : l.Project.CustomerId }).ToListAsync())
            owners[(l.BillId, l.LineNumber + 1)] = (l.CustomerId ?? BilledTo(l.BillId, l.LineNumber), l.ProjectId);

        return [.. lines.Where(l => AccountRules.IsProfitAndLoss(types[l.AccountId])).Select(l =>
        {
            var isIncome = AccountRules.ClassOf(types[l.AccountId]) == AccountClass.Income;
            var (customer, project) = owners.GetValueOrDefault((l.Entry, l.LineNumber));
            return new WorkLine(l.AccountId, isIncome, isIncome ? -l.Cents : l.Cents, customer, project, l.Date, l.Cause, l.Entry, l.LineNumber, l.TagId, l.Memo);
        })];
    }

    private async Task<Built> ProjectProfitAsync(Setup setup, DateOnly from, DateOnly to, bool detail)
    {
        var lines = await WorkLinesAsync(from, to, setup.Cash);
        var hours = await db.Time.Where(t => t.Date >= from && t.Date <= to).GroupBy(t => t.ProjectId).Select(g => new { g.Key, Minutes = g.Sum(t => t.Minutes) }).ToDictionaryAsync(g => g.Key, g => (long)g.Minutes);
        var customers = await db.Customers.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name);
        var projects = await db.Projects.AsNoTracking().Select(p => new { p.Id, p.Name, p.CustomerId }).ToDictionaryAsync(p => p.Id);
        var accounts = setup.Accounts.ToDictionary(a => a.Id);

        static long Profit(IEnumerable<WorkLine> x) => x.Sum(l => l.IsIncome ? l.Cents : -l.Cents);
        static decimal?[] Values(IReadOnlyCollection<WorkLine> x, long minutes)
        {
            var (income, costs) = (x.Where(l => l.IsIncome).Sum(l => l.Cents), x.Where(l => !l.IsIncome).Sum(l => l.Cents));
            return Row(Money.FromCents(income), Money.FromCents(costs), Money.FromCents(income - costs), minutes == 0 ? null : minutes, PerHour(income - costs, minutes));
        }
        var rows = new List<ReportRow>();
        void Add(int level, string name, List<WorkLine> mine, long minutes, int? projectId = null)
        {
            rows.Add(new(ReportRowKind.Line, level, [name], Values(mine, minutes), ProjectId: projectId));
            if (!detail) return;
            foreach (var g in mine.GroupBy(l => l.AccountId).OrderBy(g => !g.First().IsIncome).ThenBy(g => accounts[g.Key].Number).ThenBy(g => accounts[g.Key].Name))
            {
                var cents = Money.FromCents(g.Sum(l => l.Cents));
                rows.Add(new(ReportRowKind.Detail, level + 1, [accounts[g.Key].Name], g.First().IsIncome ? Row(cents, null, null, null, null) : Row(null, cents, null, null, null)));
            }
        }

        var byCustomer = lines.Where(l => l.CustomerId is not null).ToLookup(l => l.CustomerId!.Value);
        var worked = hours.Keys.ToLookup(p => projects[p].CustomerId);
        // The most profitable come first.
        foreach (var customer in byCustomer.Select(g => g.Key).Union(worked.Select(g => g.Key)).OrderByDescending(c => Profit(byCustomer[c])).ThenBy(c => customers[c], StringComparer.OrdinalIgnoreCase))
        {
            var byProject = byCustomer[customer].ToLookup(l => l.ProjectId);
            var mine = byProject.Where(g => g.Key is not null).Select(g => g.Key!.Value).Union(worked[customer]).OrderByDescending(p => Profit(byProject[p])).ThenBy(p => projects[p].Name, StringComparer.OrdinalIgnoreCase).ToList();
            var rest = byProject[null].ToList();
            if (mine.Count == 0) { Add(0, customers[customer], rest, 0); continue; }
            rows.Add(new(ReportRowKind.Section, 0, [customers[customer]], Row(null, null, null, null, null)));
            foreach (var p in mine) Add(1, projects[p].Name, [.. byProject[p]], hours.GetValueOrDefault(p), p);
            if (rest.Count > 0) Add(1, "Not on a project", rest, 0);
            if (mine.Count + (rest.Count > 0 ? 1 : 0) > 1) rows.Add(new(ReportRowKind.Subtotal, 0, [$"Total {customers[customer]}"], Values([.. byCustomer[customer]], mine.Sum(p => hours.GetValueOrDefault(p)))));
        }
        var general = lines.Where(l => l.CustomerId is null).ToList();
        if (general.Count > 0) Add(0, "Not for a customer", general, 0);
        if (rows.Count > 0) rows.Add(new(ReportRowKind.Total, 0, ["Total, same as Profit & Loss"], Values(lines, hours.Values.Sum())));
        return new("Profit by Project", ["Customer and project"], [new("Income"), new("Costs"), new("Profit"), new("Hours", ReportValueKind.Hours), new("Profit per hour")], rows);
    }

    /// <summary>One project from its first day until now.</summary>
    /// <param name="waiting">Finished work and any fee not billed yet.</param>
    public async Task<ProjectEarnings> EarningsAsync(int projectId, long minutes, decimal waiting)
    {
        List<WorkLine> Mine(List<WorkLine> lines) => [.. lines.Where(l => l.ProjectId == projectId)];
        long Income(List<WorkLine> lines) => lines.Where(l => l.IsIncome).Sum(l => l.Cents);
        var billed = Mine(await WorkLinesAsync(DateOnly.MinValue, DateOnly.MaxValue, false));
        var paid = Mine(await WorkLinesAsync(DateOnly.MinValue, DateOnly.MaxValue, true));
        var costs = billed.Where(l => !l.IsIncome).Sum(l => l.Cents);
        var profit = Income(billed) - costs;
        return new(Money.FromCents(Income(billed)), Money.FromCents(Income(paid)), Money.FromCents(costs), Money.FromCents(profit), PerHour(profit, minutes), waiting > 0 ? PerHour(profit + Money.ToCents(waiting), minutes) : null);
    }
}
