using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

public enum BillingDetail { Project, Service, Entry }

public record UnbilledTime(int Id, DateOnly Date, int ProjectId, string ProjectName, string ServiceName, string Notes, int Minutes, decimal Rate, decimal Amount);
public record UnbilledCost(int Id, int EntryId, bool IsBill, DateOnly Date, int? ProjectId, string ProjectName, string Description, decimal Cost, decimal Amount);
public record UnbilledFee(int ProjectId, string ProjectName, decimal Fee, decimal Billed, decimal Left);
/// <summary>Hours in one month beyond what a retainer covers.</summary>
/// <param name="IsOver">The month has ended, so the total is final.</param>
public record UnbilledExtra(int ProjectId, string ProjectName, DateOnly Month, int Minutes, int IncludedMinutes, int ExtraMinutes, decimal Rate, decimal Amount, bool IsOver);
/// <param name="Total">Time, costs, and extra hours.  Fixed fees aren't counted, because they may not be earned yet.</param>
public record UnbilledWork(int CustomerId, string CustomerName, IReadOnlyList<UnbilledTime> Time, IReadOnlyList<UnbilledCost> Costs, IReadOnlyList<UnbilledFee> Fees, IReadOnlyList<UnbilledExtra> Extras, decimal Total);

/// <param name="Amount">Bill this much.  Leave out both this and the percentage to bill all that's left.</param>
/// <param name="Percent">Bill this share of the whole fee.</param>
public record FeeShare(int ProjectId, decimal? Amount, decimal? Percent);
public record ExtraShare(int ProjectId, DateOnly Month);
public record DraftRequest(int CustomerId, BillingDetail Detail, IReadOnlyList<int> TimeIds, IReadOnlyList<int> CostIds, IReadOnlyList<FeeShare> Fees, IReadOnlyList<ExtraShare> Extras);

/// <summary>Finds work that hasn't been invoiced, and turns it into invoice lines.  Nothing is saved until the invoice is.</summary>
public class BillingService(LedgerDb db)
{
    private sealed record Fee(Project Project, long Billed);
    private sealed record Extra(Project Project, DateOnly Month, int Total, int Minutes, long RateE4, List<int> TimeIds);

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static DateOnly MonthOf(DateOnly d) => new(d.Year, d.Month, 1);

    /// <summary>Everything waiting to be billed, by customer.</summary>
    public async Task<List<UnbilledWork>> UnbilledAsync(int? customerId, DateOnly today)
    {
        var time = await TimeAsync(customerId);
        var costs = await CostsAsync(customerId);
        var fees = await FeesAsync(customerId);
        var extras = await ExtrasAsync(customerId, today);
        var names = await db.Customers.Where(c => customerId == null || c.Id == customerId).Select(c => new { c.Id, c.Name }).ToListAsync();
        return [.. names.Select(c =>
        {
            var mine = time.Where(t => t.Project.CustomerId == c.Id).ToList();
            var (myCosts, myExtras) = (costs.Where(x => x.CustomerId == c.Id).ToList(), extras.Where(x => x.Project.CustomerId == c.Id).ToList());
            var total = Lines(mine, BillingDetail.Service, 0).Sum(l => l.Cents) + myCosts.Sum(x => x.BillCents) + myExtras.Sum(x => Amount(x.Minutes, x.RateE4));
            return new UnbilledWork(c.Id, c.Name,
                [.. mine.Select(t => new UnbilledTime(t.Id, t.Date, t.ProjectId, t.Project.Name, t.Service?.Name ?? "", t.Notes, t.BillMinutes, Money.FromE4(RateOf(t)), Money.FromCents(Amount(t.BillMinutes, RateOf(t)))))],
                [.. myCosts.Select(x => new UnbilledCost(x.Id, x.Entry().Id, x.VendorBillId is not null, x.Entry().Date, x.ProjectId, x.Project?.Name ?? "", Describe(x), Money.FromCents(x.CostCents), Money.FromCents(x.BillCents)))],
                [.. fees.Where(f => f.Project.CustomerId == c.Id).Select(f => new UnbilledFee(f.Project.Id, f.Project.Name, Money.FromCents(f.Project.FeeCents!.Value), Money.FromCents(f.Billed), Money.FromCents(f.Project.FeeCents.Value - f.Billed)))],
                [.. myExtras.Select(x => new UnbilledExtra(x.Project.Id, x.Project.Name, x.Month, x.Total, x.Project.IncludedMinutes!.Value, x.Minutes, Money.FromE4(x.RateE4), Money.FromCents(Amount(x.Minutes, x.RateE4)), x.Month.AddMonths(1) <= today))],
                Money.FromCents(total));
        }).Where(w => w.Time.Count + w.Costs.Count + w.Fees.Count + w.Extras.Count > 0).OrderBy(w => w.CustomerName, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Invoice lines for the chosen work, ready to be checked and changed in the invoice editor.</summary>
    public async Task<List<SalesLineInput>> DraftAsync(DraftRequest input, DateOnly today)
    {
        var income = await db.Accounts.Where(a => a.IsActive && (a.Type == AccountType.Income || a.Type == AccountType.OtherIncome)).OrderBy(a => a.Name != "Consulting Income").ThenBy(a => a.Type != AccountType.Income).ThenBy(a => a.Number).ToListAsync();
        if (income.Count == 0) throw new LedgerException("Add an income account first.");
        var usual = income[0].Id;
        var reimbursed = income.FirstOrDefault(a => a.Name == "Reimbursed Expense Income")?.Id ?? usual;
        var lines = new List<SalesLineInput>();

        foreach (var share in input.Fees)
        {
            var fee = (await FeesAsync(input.CustomerId)).SingleOrDefault(f => f.Project.Id == share.ProjectId) ?? throw Changed();
            var (total, billed) = (fee.Project.FeeCents!.Value, fee.Billed);
            if (share.Amount is not null && share.Percent is not null) throw new LedgerException("Enter an amount or a percentage, not both.");
            var cents = share.Percent is { } percent ? BillingRules.Stage(total, billed, percent) : share.Amount is { } amount ? Money.ToCents(amount) : total - billed;
            if (cents <= 0) throw new LedgerException("Enter an amount above zero for the fee.");
            if (cents > total - billed) throw new LedgerException($"Only {Money.Format(total - billed)} of the fee for {fee.Project.Name} is left.");
            var what = billed == 0 && cents == total ? "" : share.Percent is { } p && cents < total - billed ? $", {p.ToString("0.####", English)}% of the {Money.Format(total)} fee" : cents == total - billed ? ", final part of the fee" : $", part of the {Money.Format(total)} fee";
            lines.Add(new(null, fee.Project.Name + what, 1, Money.FromCents(cents), usual, false, share.ProjectId, IsFee: true));
        }

        var time = (await TimeAsync(input.CustomerId)).Where(t => input.TimeIds.Contains(t.Id)).ToList();
        if (time.Count != input.TimeIds.Distinct().Count()) throw Changed();
        lines.AddRange(Lines(time, input.Detail, usual).Select(l => l.Line));

        var extras = await ExtrasAsync(input.CustomerId, today);
        foreach (var share in input.Extras)
        {
            var x = extras.SingleOrDefault(e => e.Project.Id == share.ProjectId && e.Month == share.Month) ?? throw Changed();
            lines.Add(new(null, $"{x.Project.Name}, extra hours in {x.Month.ToString("MMMM yyyy", English)}\n{Hours.Format(x.Total)} worked, {Hours.Format(x.Project.IncludedMinutes!.Value)} included", Money.FromE4(Hours.ToE4(x.Minutes)), Money.FromE4(x.RateE4), usual, false, x.Project.Id, TimeIds: x.TimeIds));
        }

        var costs = (await CostsAsync(input.CustomerId)).Where(c => input.CostIds.Contains(c.Id)).ToList();
        if (costs.Count != input.CostIds.Distinct().Count()) throw Changed();
        lines.AddRange(costs.Select(c => new SalesLineInput(null, Describe(c), 1, Money.FromCents(c.BillCents), reimbursed, false, c.ProjectId, CostIds: [c.Id])));
        var tags = await db.Projects.Where(p => p.CustomerId == input.CustomerId && p.TagId != null).ToDictionaryAsync(p => p.Id, p => p.TagId);
        lines = [.. lines.Select(l => l with { TagId = tags.GetValueOrDefault(l.ProjectId ?? 0) })];
        return lines.Count > 0 ? lines : throw new LedgerException("Tick at least one thing to bill.");
    }

    /// <summary>Work done through a day that still isn't on an invoice.  A retainer's extra hours count once their month is over.</summary>
    /// <returns>How many customers it's for, and how much.</returns>
    public async Task<(int Customers, long Cents)> WaitingAsync(DateOnly through)
    {
        var time = (await TimeAsync(null)).Where(t => t.Date <= through).ToList();
        var costs = (await CostsAsync(null)).Where(c => c.Entry().Date <= through).ToList();
        var extras = (await ExtrasAsync(null, through)).Where(x => x.Month.AddMonths(1) <= through.AddDays(1)).ToList();
        return (time.Select(t => t.Project.CustomerId).Concat(costs.Select(c => c.CustomerId)).Concat(extras.Select(x => x.Project.CustomerId)).Distinct().Count(),
            Lines(time, BillingDetail.Service, 0).Sum(l => l.Cents) + costs.Sum(c => c.BillCents) + extras.Sum(x => Amount(x.Minutes, x.RateE4)));
    }

    private static StaleRecordException Changed() => new();

    /// <summary>Unbilled amounts by project, for lists.</summary>
    public static async Task<Dictionary<int, long>> ByProjectAsync(LedgerDb db, DateOnly today)
    {
        var billing = new BillingService(db);
        var result = Lines(await billing.TimeAsync(null), BillingDetail.Service, 0).GroupBy(l => l.Line.ProjectId!.Value).ToDictionary(g => g.Key, g => g.Sum(l => l.Cents));
        foreach (var c in (await billing.CostsAsync(null)).Where(c => c.ProjectId is not null)) result[c.ProjectId!.Value] = result.GetValueOrDefault(c.ProjectId.Value) + c.BillCents;
        foreach (var x in await billing.ExtrasAsync(null, today)) result[x.Project.Id] = result.GetValueOrDefault(x.Project.Id) + Amount(x.Minutes, x.RateE4);
        return result;
    }

    /// <summary>How much of each fixed fee is on live invoices.</summary>
    public static Task<Dictionary<int, long>> FeesBilledAsync(LedgerDb db, int? projectId = null) => db.Sales.Where(s => !s.Transaction.IsVoid)
        .SelectMany(s => s.Lines.Where(l => l.IsFee && (projectId == null || l.ProjectId == projectId))).GroupBy(l => l.ProjectId!.Value).Select(g => new { g.Key, Cents = g.Sum(l => l.Cents) }).ToDictionaryAsync(g => g.Key, g => g.Cents);

    private static long RateOf(TimeEntry t) => t.Project.RateE4 ?? t.Service?.RateE4 ?? 0;
    private static long Amount(int minutes, long rateE4) => Money.Extend(Hours.ToE4(minutes), rateE4);
    private static string Describe(BillableCost c) => $"{(c.Vendor() is { } v ? v.Name + ": " : "")}{c.What()}, {c.Entry().Date.ToString("MMM d", English)}";

    /// <summary>Groups time into invoice lines.  Minutes are added up before they become hours.</summary>
    private static List<(SalesLineInput Line, long Cents)> Lines(List<TimeEntry> time, BillingDetail detail, int usualAccount) =>
        [.. time.GroupBy(t => new
        {
            t.ProjectId, Rate = RateOf(t), Account = t.Service?.IncomeAccountId ?? usualAccount, Taxable = t.Service?.Taxable ?? false,
            Service = detail == BillingDetail.Project ? null : t.ServiceId, Entry = detail == BillingDetail.Entry ? t.Id : 0,
        }).OrderBy(g => g.First().Project.Name, StringComparer.OrdinalIgnoreCase).ThenBy(g => g.Min(t => t.Date)).ThenBy(g => g.Min(t => t.Id)).Select(g =>
        {
            var first = g.First();
            var service = first.Service is { } s ? s.Description != "" ? s.Description : s.Name : "";
            string[] parts = detail switch
            {
                BillingDetail.Project => [first.Project.Name],
                BillingDetail.Service => [first.Project.Name, service],
                _ => [first.Date.ToString("MMM d", English), service != "" ? service : first.Project.Name, first.Notes],
            };
            var minutes = g.Sum(t => t.BillMinutes);
            return (new SalesLineInput(detail == BillingDetail.Project ? null : first.ServiceId, string.Join(", ", parts.Where(x => x != "")), Money.FromE4(Hours.ToE4(minutes)), Money.FromE4(g.Key.Rate), g.Key.Account, g.Key.Taxable, g.Key.ProjectId, TimeIds: [.. g.Select(t => t.Id)]), Amount(minutes, g.Key.Rate));
        })];

    private Task<List<TimeEntry>> TimeAsync(int? customerId) => db.Time.AsNoTracking().Include(t => t.Project).Include(t => t.Service)
        .Where(t => t.InvoiceId == null && t.IsBillable && t.Project.Billing == ProjectBilling.Hourly && (customerId == null || t.Project.CustomerId == customerId)).OrderBy(t => t.Date).ThenBy(t => t.Id).ToListAsync();

    private Task<List<BillableCost>> CostsAsync(int? customerId) => db.BillableCosts.AsNoTracking().Include(c => c.Project).Include(c => c.Expense).ThenInclude(e => e!.Transaction).Include(c => c.Expense).ThenInclude(e => e!.Vendor)
        .Include(c => c.Expense).ThenInclude(e => e!.Lines).ThenInclude(l => l.Account)
        .Include(c => c.VendorBill).ThenInclude(b => b!.Transaction).Include(c => c.VendorBill).ThenInclude(b => b!.Vendor).Include(c => c.VendorBill).ThenInclude(b => b!.Lines).ThenInclude(l => l.Account).AsSplitQuery()
        .Where(c => c.InvoiceId == null && (customerId == null || c.CustomerId == customerId)).OrderBy(c => c.Expense != null ? c.Expense.Transaction.Date : c.VendorBill!.Transaction.Date).ThenBy(c => c.Id).ToListAsync();

    private async Task<List<Fee>> FeesAsync(int? customerId)
    {
        var billed = await FeesBilledAsync(db);
        var projects = await db.Projects.AsNoTracking().Where(p => p.Billing == ProjectBilling.Fixed && p.IsActive && (customerId == null || p.CustomerId == customerId)).OrderBy(p => p.Name).ToListAsync();
        return [.. projects.Select(p => new Fee(p, billed.GetValueOrDefault(p.Id))).Where(x => x.Billed < x.Project.FeeCents)];
    }

    private async Task<List<Extra>> ExtrasAsync(int? customerId, DateOnly today)
    {
        var time = await db.Time.AsNoTracking().Include(t => t.Project).Include(t => t.Service).Where(t => t.IsBillable && t.Project.Billing == ProjectBilling.Retainer && t.Project.IncludedMinutes != null && (customerId == null || t.Project.CustomerId == customerId)).ToListAsync();
        return [.. time.GroupBy(t => (t.ProjectId, Month: MonthOf(t.Date))).Select(g =>
        {
            var project = g.First().Project;
            var (total, billed) = (g.Sum(t => t.BillMinutes), g.Where(t => t.InvoiceId is not null).Sum(t => t.BillMinutes));
            // Without a rate on the project, use the services' rate if they all share one.
            var rates = g.Select(RateOf).Distinct().ToList();
            return new Extra(project, g.Key.Month, total, BillingRules.Extra(total, billed, project.IncludedMinutes!.Value), rates.Count == 1 ? rates[0] : 0, g.Where(t => t.InvoiceId is null).Select(t => t.Id).Order().ToList());
        }).Where(x => x.Minutes > 0).OrderBy(x => x.Project.Name, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Month)];
    }

    /// <summary>
    /// Records what each line of an invoice bills for.  Whatever the invoice had before is let go first, so work taken
    /// off it goes back to unbilled.  Runs in the same database transaction that saves the invoice.
    /// </summary>
    public static async Task AttachAsync(LedgerDb db, TransactionType type, SalesDocument document, SalesInput input)
    {
        await ReleaseAsync(db, document.Id);
        await db.SaveChangesAsync();
        var seen = new HashSet<(char, int)>();
        for (var i = 0; i < input.Lines.Count; i++)
        {
            var line = input.Lines[i];
            var (timeIds, costIds) = (line.TimeIds ?? [], line.CostIds ?? []);
            if (timeIds.Count + costIds.Count == 0 && !line.IsFee) continue;
            if (type != TransactionType.Invoice) throw new LedgerException("Only an invoice can bill for tracked work.");
            if (timeIds.Any(id => !seen.Add(('t', id))) || costIds.Any(id => !seen.Add(('c', id)))) throw new LedgerException("The same work is on this invoice twice.");

            var time = await db.Time.Include(t => t.Project).Include(t => t.Invoice).ThenInclude(d => d!.Transaction).Where(t => timeIds.Contains(t.Id)).ToListAsync();
            var costs = await db.BillableCosts.Include(c => c.Invoice).ThenInclude(d => d!.Transaction).Where(c => costIds.Contains(c.Id)).ToListAsync();
            if (time.Count != timeIds.Count || costs.Count != costIds.Count) throw new StaleRecordException();
            if ((time.FirstOrDefault(t => t.InvoiceId is not null)?.Invoice ?? costs.FirstOrDefault(c => c.InvoiceId is not null)?.Invoice) is { } other) throw new LedgerException($"Some of this work is already on invoice {other.Transaction.Number}.");
            if (time.Any(t => t.ProjectId != line.ProjectId || !t.IsBillable) || costs.Any(c => c.ProjectId != line.ProjectId || c.CustomerId != input.CustomerId)) throw new LedgerException("The work on a line has to belong to this customer and the line's project.");
            foreach (var t in time) (t.InvoiceId, t.InvoiceLine) = (document.Id, i + 1);
            foreach (var c in costs) (c.InvoiceId, c.InvoiceLine) = (document.Id, i + 1);

            if (line.IsFee)
            {
                var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Id == line.ProjectId) is { Billing: ProjectBilling.Fixed } p ? p : throw new LedgerException("Only a fixed-fee project has a fee to bill.");
                if (document.Lines.Single(l => l.LineNumber == i + 1).Cents <= 0) throw new LedgerException("Enter an amount above zero for the fee.");
                var billed = (await FeesBilledAsync(db, project.Id)).GetValueOrDefault(project.Id);
                if (billed > project.FeeCents) throw new LedgerException($"That's {Money.Format(billed - project.FeeCents!.Value)} more than the {Money.Format(project.FeeCents.Value)} fee for {project.Name}.  To charge more, raise the fee on the project, or add a separate line.");
            }
        }
        await db.SaveChangesAsync();
    }

    /// <summary>Puts everything on an invoice back to unbilled.</summary>
    public static async Task ReleaseAsync(LedgerDb db, int invoiceId)
    {
        foreach (var t in await db.Time.Where(t => t.InvoiceId == invoiceId).ToListAsync()) (t.InvoiceId, t.InvoiceLine) = (null, null);
        foreach (var c in await db.BillableCosts.Where(c => c.InvoiceId == invoiceId).ToListAsync()) (c.InvoiceId, c.InvoiceLine) = (null, null);
    }
}
