using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>A journal entry to start from.  It isn't in the ledger, so it never changes a balance.</summary>
public class EntryTemplate
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Memo { get; set; } = "";
    public List<EntryTemplateLine> Lines { get; set; } = [];
}

public class EntryTemplateLine
{
    public int Id { get; set; }
    public int EntryTemplateId { get; set; }
    public int LineNumber { get; set; }
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public bool IsCredit { get; set; }
    /// <summary>Zero when the amount is different each time.</summary>
    public long Cents { get; set; }
    public string Memo { get; set; } = "";
}

public record TemplateLine(int AccountId, bool IsCredit, decimal Amount, string Memo);
public record TemplateInput(string Name, string Memo, IReadOnlyList<TemplateLine> Lines);
public record TemplateInfo(int Id, string Name, string Memo, IReadOnlyList<TemplateLine> Lines);

public class TemplateService(LedgerDb db)
{
    public async Task<List<TemplateInfo>> ListAsync() => [.. (await db.EntryTemplates.AsNoTracking().Include(t => t.Lines.OrderBy(l => l.LineNumber)).OrderBy(t => t.Name).ToListAsync())
        .Select(t => new TemplateInfo(t.Id, t.Name, t.Memo, [.. t.Lines.Select(l => new TemplateLine(l.AccountId, l.IsCredit, Money.FromCents(l.Cents), l.Memo))]))];

    /// <summary>Saving with a name that's already used replaces that template.</summary>
    public async Task<int> SaveAsync(TemplateInput input, string user)
    {
        var name = input.Name.Trim();
        if (name.Length is 0 or > 100) throw new LedgerException("Enter a name for the template, up to 100 characters.");
        if (input.Lines.Count is < 2 or > 200) throw new LedgerException("A template needs at least two lines.");
        if (input.Lines.Any(l => l.Amount < 0)) throw new LedgerException("Enter amounts as positive numbers.");
        if (input.Memo.Length > 500 || input.Lines.Any(l => l.Memo.Length > 500)) throw new LedgerException("A note is too long.");
        var ids = input.Lines.Select(l => l.AccountId).Distinct().ToList();
        if (await db.Accounts.CountAsync(a => ids.Contains(a.Id) && a.Type != AccountType.AccountsReceivable) != ids.Count) throw new LedgerException("Choose an account for each line.");

        // Names are compared the way people read them, so "Payroll" and "payroll" are the same.
        var template = (await db.EntryTemplates.Include(t => t.Lines).ToListAsync()).Find(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
        if (template is null) db.EntryTemplates.Add(template = new EntryTemplate());
        (template.Name, template.Memo) = (name, input.Memo.Trim());
        template.Lines.Clear();
        template.Lines.AddRange(input.Lines.Select((l, i) => new EntryTemplateLine { LineNumber = i + 1, AccountId = l.AccountId, IsCredit = l.IsCredit, Cents = Money.ToCents(l.Amount), Memo = l.Memo.Trim() }));
        db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = user, Action = "Saved", EntityType = "Template", Summary = $"Journal template {name}" });
        await db.SaveChangesAsync();
        return template.Id;
    }

    public async Task DeleteAsync(int id, string user)
    {
        var template = await db.EntryTemplates.Include(t => t.Lines).SingleOrDefaultAsync(t => t.Id == id) ?? throw new RecordNotFoundException("template");
        db.EntryTemplates.Remove(template);
        db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = user, Action = "Deleted", EntityType = "Template", Summary = $"Journal template {template.Name}" });
        await db.SaveChangesAsync();
    }

    /// <summary>For payroll run by an outside provider.  New companies start with it.</summary>
    public async Task AddPayrollAsync(string user)
    {
        var ids = await db.Accounts.Where(a => a.IsActive).ToDictionaryAsync(a => a.Name, a => a.Id);
        await SaveAsync(new("Payroll from a provider", "Payroll",
        [
            new(ids["Officer Compensation"], false, 0, "Gross pay"),
            new(ids["Payroll Taxes"], false, 0, "Employer's share of taxes"),
            new(ids["Payroll Liabilities"], true, 0, "Taxes withheld and owed, not paid yet"),
            new(ids["Checking"], true, 0, "Take-home pay"),
        ]), user);
    }
}
