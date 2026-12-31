using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>Reports about work, not money in the ledger.  They don't depend on cash or accrual.</summary>
public partial class ReportService
{
    private static decimal?[] Row(params decimal?[] values) => values;

    /// <summary>Hours on each project between two dates.</summary>
    private async Task<Built> TimeByProjectAsync(DateOnly from, DateOnly to, bool detail)
    {
        var time = await db.Time.AsNoTracking().Include(t => t.Service).Include(t => t.Project).ThenInclude(p => p.Customer).Where(t => t.Date >= from && t.Date <= to).OrderBy(t => t.Date).ThenBy(t => t.Id).ToListAsync();
        static decimal?[] Sum(IEnumerable<TimeEntry> entries)
        {
            var (worked, billable, waiting) = (0, 0, 0);
            foreach (var t in entries)
            {
                worked += t.Minutes;
                if (!t.IsBillable || t.Project.Billing == ProjectBilling.NotBillable) continue;
                billable += t.BillMinutes;
                if (t.InvoiceId is null && t.Project.Billing == ProjectBilling.Hourly) waiting += t.BillMinutes;
            }
            return Row(worked, billable, waiting);
        }
        var rows = new List<ReportRow>();
        foreach (var customer in time.GroupBy(t => (t.Project.CustomerId, t.Project.Customer.Name)).OrderBy(g => g.Key.Name, StringComparer.OrdinalIgnoreCase))
        {
            rows.Add(new(ReportRowKind.Section, 0, [customer.Key.Name], Row(null, null, null)));
            var projects = customer.GroupBy(t => (t.ProjectId, t.Project.Name)).OrderBy(g => g.Key.Name, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var project in projects)
            {
                rows.Add(new(ReportRowKind.Line, 1, [project.Key.Name], Sum(project)));
                if (detail)
                    foreach (var t in project) rows.Add(new(ReportRowKind.Detail, 2, [string.Join(", ", new[] { Text(t.Date), t.Service?.Name ?? "", t.Notes.ReplaceLineEndings(" ") }.Where(x => x != ""))], Sum([t])));
            }
            if (projects.Count > 1) rows.Add(new(ReportRowKind.Subtotal, 0, [$"Total {customer.Key.Name}"], Sum(customer)));
        }
        if (rows.Count > 0) rows.Add(new(ReportRowKind.Total, 0, ["Total"], Sum(time)));
        return new("Time by Project", ["Project"], [new("Worked", ReportValueKind.Hours), new("Billable", ReportValueKind.Hours), new("Waiting to be billed", ReportValueKind.Hours)], rows);
    }

    /// <summary>What's waiting to go on an invoice right now, the same as the Unbilled work screen.</summary>
    private async Task<Built> UnbilledWorkAsync(DateOnly today, bool detail)
    {
        var rows = new List<ReportRow>();
        var totals = new decimal?[6];
        foreach (var w in await new BillingService(db).UnbilledAsync(null, today))
        {
            decimal?[] values = [w.Time.Sum(t => t.Minutes), w.Total - w.Costs.Sum(c => c.Amount) - w.Extras.Sum(x => x.Amount), w.Extras.Sum(x => x.Amount), w.Costs.Sum(c => c.Amount), w.Total, w.Fees.Sum(f => f.Left)];
            for (var i = 0; i < 6; i++) totals[i] = (totals[i] ?? 0) + values[i];
            rows.Add(new(ReportRowKind.Line, 0, [w.CustomerName], [.. values.Select((v, i) => v == 0 && i != 4 ? null : v)]));
            if (!detail) continue;
            void Add(string text, params decimal?[] v) => rows.Add(new(ReportRowKind.Detail, 1, [text], v));
            foreach (var t in w.Time) Add(string.Join(", ", new[] { Text(t.Date), t.ProjectName, t.ServiceName, t.Notes.ReplaceLineEndings(" ") }.Where(x => x != "")), t.Minutes, t.Amount, null, null, t.Amount, null);
            foreach (var x in w.Extras) Add($"{x.ProjectName}, extra hours in {x.Month.ToString("MMMM yyyy", English)}", null, null, x.Amount, null, x.Amount, null);
            foreach (var c in w.Costs) Add(c.Description, null, null, null, c.Amount, c.Amount, null);
            foreach (var f in w.Fees) Add($"{f.ProjectName}, fixed fee", null, null, null, null, null, f.Left);
        }
        if (rows.Count > 0) rows.Add(new(ReportRowKind.Total, 0, ["Total"], totals));
        return new("Unbilled Work", ["Customer"], [new("Hours", ReportValueKind.Hours), new("Time"), new("Extra retainer hours"), new("Costs"), new("Ready to bill"), new("Fixed fees left")], rows);
    }

    /// <summary>Estimates dated in the period, by where they stand today.</summary>
    private async Task<Built> EstimatesAsync(DateOnly from, DateOnly to, DateOnly today)
    {
        var estimates = await db.Estimates.AsNoTracking().Include(e => e.Customer).Include(e => e.Project).Where(e => e.Date >= from && e.Date <= to).OrderBy(e => e.Date).ThenBy(e => e.Id).ToListAsync();
        var billed = await db.Sales.Where(s => s.EstimateId != null && !s.Transaction.IsVoid).SelectMany(s => s.Lines.Where(l => l.EstimateLine != null), (s, l) => new { s.EstimateId, l.Cents }).GroupBy(x => x.EstimateId!.Value).Select(g => new { g.Key, Cents = g.Sum(x => x.Cents) }).ToDictionaryAsync(g => g.Key, g => g.Cents);
        var items = estimates.Select(e => { var done = billed.GetValueOrDefault(e.Id); return (e, Before: e.TotalCents - e.TaxCents, Done: done, Status: EstimateService.StatusOf(e, done != 0 && done >= e.TotalCents - e.TaxCents, today)); }).ToList();
        decimal?[] Sum(IEnumerable<(Estimate e, long Before, long Done, EstimateStatus Status)> x) { var all = x.ToList(); return Row(Money.FromCents(all.Sum(i => i.Before)), Money.FromCents(all.Sum(i => i.Done))); }
        var rows = new List<ReportRow>();
        foreach (var (status, name) in new[] { (EstimateStatus.Sent, "Waiting for an answer"), (EstimateStatus.Draft, "Not sent"), (EstimateStatus.Accepted, "Accepted"), (EstimateStatus.Invoiced, "Fully invoiced"), (EstimateStatus.Expired, "Expired"), (EstimateStatus.Declined, "Declined") })
        {
            var mine = items.Where(i => i.Status == status).ToList();
            if (mine.Count == 0) continue;
            rows.Add(new(ReportRowKind.Section, 0, [name], Row(null, null)));
            foreach (var i in mine)
                rows.Add(new(ReportRowKind.Line, 1, [$"{i.e.Number}, {i.e.Customer.Name}, {Text(i.e.Date)}" + (i.e.Project is { } p ? $", now the project {p.Name}" : status == EstimateStatus.Sent ? $", good through {Text(i.e.ExpiresOn)}" : "")], Sum([i])));
            rows.Add(new(ReportRowKind.Subtotal, 0, [$"Total {name.ToLowerInvariant()}"], Sum(mine)));
        }
        if (rows.Count > 0) rows.Add(new(ReportRowKind.Total, 0, ["Total"], Sum(items)));
        return new("Estimates", ["Estimate"], [new("Before sales tax"), new("Invoiced from it")], rows);
    }
}
