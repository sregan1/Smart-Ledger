using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

public enum ProjectBilling { Hourly, Fixed, Retainer, NotBillable }

/// <summary>A job for one customer.  It groups work, invoices, and costs, and never touches the ledger itself.</summary>
public class Project
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public string Name { get; set; } = "";
    public ProjectBilling Billing { get; set; }
    /// <summary>Hourly rate, scaled by 10,000.  Leave out to use each service's own rate.</summary>
    public long? RateE4 { get; set; }
    /// <summary>The agreed price of a fixed-fee project.</summary>
    public long? FeeCents { get; set; }
    /// <summary>Hours a retainer covers each month.</summary>
    public int? IncludedMinutes { get; set; }
    public int? BudgetMinutes { get; set; }
    public string Notes { get; set; } = "";
    /// <summary>Your own fields.  See <see cref="OwnValues"/>.</summary>
    public string Own { get; set; } = "";
    /// <summary>The tag its income and costs start with.</summary>
    public int? TagId { get; set; }
    public Tag? Tag { get; set; }
    public bool IsActive { get; set; } = true;
}

public record ProjectInput(int CustomerId, string Name, ProjectBilling Billing, decimal? Rate, decimal? Fee, decimal? IncludedHours, decimal? BudgetHours, string Notes, bool IsActive = true, int? TagId = null, Dictionary<int, string>? Own = null);

/// <param name="Invoiced">Before sales tax, less credit memos.</param>
public record ProjectInfo(int Id, int CustomerId, string CustomerName, string Name, ProjectBilling Billing, decimal? Rate, decimal? Fee, decimal? IncludedHours, decimal? BudgetHours, string Notes, bool IsActive,
    decimal Invoiced, decimal Costs, int Minutes, decimal Unbilled, decimal? FeeLeft, bool InUse, int? TagId, Dictionary<int, string> Own);
public record ProjectSale(int Id, TransactionType Type, string Number, DateOnly Date, string Description, decimal Amount);
/// <param name="EntryId">The expense or bill.</param>
public record ProjectCost(int EntryId, bool IsBill, DateOnly Date, string Vendor, string Category, string Description, decimal Amount);
public record ProjectDetails(ProjectInfo Project, IReadOnlyList<ProjectSale> Sales, IReadOnlyList<ProjectCost> Costs, ProjectEarnings Earnings);

public class ProjectService(LedgerDb db, LedgerService ledger)
{
    public async Task<List<ProjectInfo>> ListAsync() => await InfoAsync(db.Projects);

    public async Task<ProjectDetails> GetAsync(int id)
    {
        var info = (await InfoAsync(db.Projects.Where(p => p.Id == id))).SingleOrDefault() ?? throw new RecordNotFoundException("project");
        var sales = (await db.Sales.Where(s => !s.Transaction.IsVoid).SelectMany(s => s.Lines.Where(l => l.ProjectId == id), (s, l) => new { s.Id, s.Transaction.Type, s.Transaction.Number, s.Transaction.Date, l.LineNumber, l.Description, l.Cents })
            .OrderByDescending(x => x.Date).ThenByDescending(x => x.Id).ThenBy(x => x.LineNumber).ToListAsync()).Select(x => new ProjectSale(x.Id, x.Type, x.Number, x.Date, x.Description, Money.FromCents(x.Type == TransactionType.Invoice ? x.Cents : -x.Cents)));
        var costs = (await db.Expenses.Where(e => !e.Transaction.IsVoid).SelectMany(e => e.Lines.Where(l => l.ProjectId == id), (e, l) => new { e.Id, e.Transaction.Date, Vendor = e.Vendor == null ? "" : e.Vendor.Name, Category = l.Account.Name, l.LineNumber, l.Description, Memo = e.Transaction.Memo, Cents = e.IsRefund ? -l.Cents : l.Cents })
            .OrderByDescending(x => x.Date).ThenByDescending(x => x.Id).ThenBy(x => x.LineNumber).ToListAsync()).Select(x => new ProjectCost(x.Id, false, x.Date, x.Vendor, x.Category, x.Description != "" ? x.Description : x.Memo, Money.FromCents(x.Cents)));
        var bills = (await db.Bills.Where(b => !b.Transaction.IsVoid).SelectMany(b => b.Lines.Where(l => l.ProjectId == id), (b, l) => new { b.Id, b.Transaction.Date, Vendor = b.Vendor.Name, Category = l.Account.Name, l.LineNumber, l.Description, b.Transaction.Memo, Cents = b.IsCredit ? -l.Cents : l.Cents }).ToListAsync())
            .Select(x => new ProjectCost(x.Id, true, x.Date, x.Vendor, x.Category, x.Description != "" ? x.Description : x.Memo, Money.FromCents(x.Cents)));
        return new(info, [.. sales], [.. costs.Concat(bills).OrderByDescending(c => c.Date).ThenByDescending(c => c.EntryId)], await new ReportService(db).EarningsAsync(id, info.Minutes, info.Unbilled + (info.FeeLeft ?? 0)));
    }

    public Task<int> SaveAsync(int? id, ProjectInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var project = id is null ? db.Projects.Add(new Project()).Entity : await db.Projects.FindAsync(id) ?? throw new RecordNotFoundException("project");
        var name = input.Name.Trim();
        if (name.Length is 0 or > 100) throw new LedgerException("Enter a project name of up to 100 characters.");
        if (!Enum.IsDefined(input.Billing)) throw new LedgerException("Choose how the project is billed.");
        if (!await db.Customers.AnyAsync(c => c.Id == input.CustomerId)) throw new LedgerException("Choose a customer.");
        if (await db.Projects.AnyAsync(p => p.Id != id && p.CustomerId == input.CustomerId && p.Name == name)) throw new LedgerException($"This customer already has a project named {name}.");
        if (id is not null && project.CustomerId != input.CustomerId && await UsedAsync(id.Value)) throw new LedgerException("This project already has work on it, so its customer can't change.  Add a new project instead.");
        if (input.Rate is < 0 or > 1_000_000 || input.Rate is { } r && decimal.Round(r, 4) != r) throw new LedgerException("Enter an hourly rate of zero or more, with up to four decimal places.");
        if (input.Fee is < 0) throw new LedgerException("The fee can't be below zero.");
        if (input.Billing == ProjectBilling.Fixed && input.Fee is null or 0) throw new LedgerException("Enter the fee you agreed on.");
        var feeBilled = (await BillingService.FeesBilledAsync(db, id ?? 0)).GetValueOrDefault(project.Id);
        if (feeBilled > 0 && (input.Billing != ProjectBilling.Fixed || Money.ToCents(input.Fee ?? 0) < feeBilled)) throw new LedgerException($"{Money.Format(feeBilled)} of the fee has been invoiced, so it has to stay a fixed fee of at least that much.");
        await TagService.CheckAsync(db, [input.TagId]);
        (project.CustomerId, project.Name, project.Billing, project.Notes, project.IsActive, project.TagId) = (input.CustomerId, name, input.Billing, input.Notes.Trim(), input.IsActive, input.TagId);
        project.Own = await OwnValues.SaveAsync(db, OwnFieldOn.Project, project.Own, input.Own);
        project.RateE4 = input.Rate is { } rate && input.Billing is ProjectBilling.Hourly or ProjectBilling.Retainer ? Money.ToE4(rate) : null;
        project.FeeCents = input.Fee is { } fee && input.Billing == ProjectBilling.Fixed ? Money.ToCents(fee) : null;
        project.IncludedMinutes = input.IncludedHours is { } included && input.Billing == ProjectBilling.Retainer ? Hours.ToMinutes(included) : null;
        project.BudgetMinutes = input.BudgetHours is > 0 and { } budget ? Hours.ToMinutes(budget) : null;
        await db.SaveChangesAsync();
        db.Note(user, id is null ? "Added" : "Changed", "Project", project.Id, name + (project.IsActive ? "" : " (finished)"));
        await db.SaveChangesAsync();
        return project.Id;
    });

    public Task DeleteAsync(int id, string user) => ledger.InTransactionAsync(async () =>
    {
        var project = await db.Projects.FindAsync(id) ?? throw new RecordNotFoundException("project");
        if (await UsedAsync(id)) throw new LedgerException("This project has work on it, so it can't be deleted.  Mark it finished instead.");
        await SavedReportService.CheckUnusedAsync(db, project.Name, d => d.ProjectId == id);
        db.Projects.Remove(project);
        db.Note(user, "Deleted", "Project", id, project.Name);
        return await db.SaveChangesAsync();
    });

    /// <summary>Checks that every project named exists and belongs to the customer.</summary>
    /// <param name="customerId">Leave out when any customer's project is fine.</param>
    public static async Task CheckAsync(LedgerDb db, IEnumerable<int?> projects, int? customerId)
    {
        var ids = projects.OfType<int>().Distinct().ToList();
        if (ids.Count == 0) return;
        if (await db.Projects.CountAsync(p => ids.Contains(p.Id) && (customerId == null || p.CustomerId == customerId)) != ids.Count) throw new LedgerException("Choose projects from the list.  They have to belong to this customer.");
    }

    private IQueryable<int> UsedIds() => db.Set<SalesLine>().Where(l => l.ProjectId != null).Select(l => l.ProjectId!.Value).Union(db.Set<ExpenseLine>().Where(l => l.ProjectId != null).Select(l => l.ProjectId!.Value)).Union(db.Set<VendorBillLine>().Where(l => l.ProjectId != null).Select(l => l.ProjectId!.Value)).Union(db.Set<RecurringLine>().Where(l => l.ProjectId != null).Select(l => l.ProjectId!.Value)).Union(db.Time.Select(t => t.ProjectId)).Union(db.BillableCosts.Where(c => c.ProjectId != null).Select(c => c.ProjectId!.Value));
    private Task<bool> UsedAsync(int id) => UsedIds().AnyAsync(x => x == id);

    private async Task<List<ProjectInfo>> InfoAsync(IQueryable<Project> projects)
    {
        var list = await projects.AsNoTracking().Include(p => p.Customer).OrderBy(p => p.Customer.Name).ThenBy(p => p.Name).ToListAsync();
        var used = (await UsedIds().ToListAsync()).ToHashSet();
        var sold = await db.Sales.Where(s => !s.Transaction.IsVoid).SelectMany(s => s.Lines.Where(l => l.ProjectId != null), (s, l) => new { Id = l.ProjectId!.Value, Cents = s.Transaction.Type == TransactionType.Invoice ? l.Cents : -l.Cents })
            .GroupBy(x => x.Id).Select(g => new { g.Key, Cents = g.Sum(x => x.Cents) }).ToDictionaryAsync(g => g.Key, g => g.Cents);
        var spent = await db.Expenses.Where(e => !e.Transaction.IsVoid).SelectMany(e => e.Lines.Where(l => l.ProjectId != null), (e, l) => new { Id = l.ProjectId!.Value, Cents = e.IsRefund ? -l.Cents : l.Cents })
            .GroupBy(x => x.Id).Select(g => new { g.Key, Cents = g.Sum(x => x.Cents) }).ToDictionaryAsync(g => g.Key, g => g.Cents);
        foreach (var b in await db.Bills.Where(b => !b.Transaction.IsVoid).SelectMany(b => b.Lines.Where(l => l.ProjectId != null), (b, l) => new { Id = l.ProjectId!.Value, Cents = b.IsCredit ? -l.Cents : l.Cents }).GroupBy(x => x.Id).Select(g => new { g.Key, Cents = g.Sum(x => x.Cents) }).ToListAsync())
            spent[b.Key] = spent.GetValueOrDefault(b.Key) + b.Cents;
        var worked = await db.Time.GroupBy(t => t.ProjectId).Select(g => new { g.Key, Minutes = g.Sum(t => t.Minutes) }).ToDictionaryAsync(g => g.Key, g => g.Minutes);
        var unbilled = await BillingService.ByProjectAsync(db, DateOnly.FromDateTime(DateTime.Today));
        var fees = await BillingService.FeesBilledAsync(db);
        return [.. list.Select(p => new ProjectInfo(p.Id, p.CustomerId, p.Customer.Name, p.Name, p.Billing, p.RateE4 is { } r ? Money.FromE4(r) : null, p.FeeCents is { } f ? Money.FromCents(f) : null,
            p.IncludedMinutes is { } i ? Hours.FromMinutes(i) : null, p.BudgetMinutes is { } b ? Hours.FromMinutes(b) : null, p.Notes, p.IsActive,
            Money.FromCents(sold.GetValueOrDefault(p.Id)), Money.FromCents(spent.GetValueOrDefault(p.Id)), worked.GetValueOrDefault(p.Id), Money.FromCents(unbilled.GetValueOrDefault(p.Id)), p.FeeCents is { } whole ? Money.FromCents(whole - fees.GetValueOrDefault(p.Id)) : null, used.Contains(p.Id), p.TagId, OwnValues.Read(p.Own)))];
    }
}
