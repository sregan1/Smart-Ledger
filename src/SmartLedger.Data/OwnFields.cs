using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>What an own field is about.  Invoice covers everything written on the same form: credit memos, sales receipts, estimates, and recurring invoices.</summary>
public enum OwnFieldOn { Customer, Project, Invoice }

/// <summary>Something you keep track of that Smart Ledger doesn't ask for, such as a contract number.  It's only words, and never changes an amount.</summary>
public class OwnField
{
    public int Id { get; set; }
    public OwnFieldOn On { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Shown on what customers get.</summary>
    public bool Prints { get; set; }
    public bool IsActive { get; set; } = true;
}

public record OwnFieldInput(OwnFieldOn On, string Name, bool Prints, bool IsActive = true);
/// <param name="InUse">Something is filled in, so it can be hidden but not deleted.</param>
public record OwnFieldInfo(int Id, OwnFieldOn On, string Name, bool Prints, bool IsActive, bool InUse);
public record OwnFact(string Label, string Value);

/// <summary>What's filled in, kept with its record as JSON: {"3":"C-1180"}.  Blank when there's nothing.</summary>
public static class OwnValues
{
    public static Dictionary<int, string> Read(string own) => own == "" ? [] : JsonSerializer.Deserialize<Dictionary<int, string>>(own)!;

    /// <summary>Everything filled in, for searching.</summary>
    public static string Words(string own) => string.Join("  ", Read(own).Values);

    /// <param name="before">What's there now.</param>
    /// <param name="input">Null leaves it as it is, for anything that doesn't know about these.</param>
    public static async Task<string> SaveAsync(LedgerDb db, OwnFieldOn on, string before, Dictionary<int, string>? input)
    {
        if (input is null) return before;
        var filled = input.Select(x => (x.Key, Value: x.Value.Trim())).Where(x => x.Value != "").OrderBy(x => x.Key).ToList();
        if (filled.Count == 0) return "";
        var fields = await db.OwnFields.AsNoTracking().Where(f => f.On == on).ToDictionaryAsync(f => f.Id, f => f.Name);
        foreach (var (id, value) in filled)
        {
            if (!fields.TryGetValue(id, out var name)) throw new LedgerException("One of your own fields isn't there anymore.  Open this again.");
            if (value.Length > 100 || value.Any(char.IsControl)) throw new LedgerException($"Keep {name} to one line of up to 100 characters.");
        }
        return JsonSerializer.Serialize(filled.ToDictionary(x => x.Key, x => x.Value));
    }
}

public class OwnFieldService(LedgerDb db, LedgerService ledger)
{
    /// <summary>How many can show at once for each kind of record.</summary>
    public const int Most = 5;

    public async Task<List<OwnFieldInfo>> ListAsync()
    {
        var used = await UsedAsync();
        return [.. (await db.OwnFields.AsNoTracking().OrderBy(f => f.On).ThenBy(f => f.Id).ToListAsync()).Select(f => new OwnFieldInfo(f.Id, f.On, f.Name, f.Prints, f.IsActive, used.Contains(f.Id)))];
    }

    public Task<int> SaveAsync(int? id, OwnFieldInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        if (!Enum.IsDefined(input.On)) throw new LedgerException("Choose where the field goes.");
        var field = id is null ? db.OwnFields.Add(new OwnField { On = input.On }).Entity : await db.OwnFields.FindAsync(id) ?? throw new RecordNotFoundException("field");
        var name = input.Name.Trim();
        if (name.Length is 0 or > 30 || name.Any(char.IsControl)) throw new LedgerException("Enter a name of up to 30 characters.");
        if (field.On != input.On) throw new LedgerException("A field can't move.  Add a new one instead.");
        if (await db.OwnFields.AnyAsync(f => f.Id != id && f.On == input.On && f.Name == name)) throw new LedgerException($"You already have a field named {name} there.");
        if (input.IsActive && await db.OwnFields.CountAsync(f => f.Id != id && f.On == input.On && f.IsActive) >= Most) throw new LedgerException($"You can show up to {Most} fields there.  Hide one first.");
        (field.Name, field.Prints, field.IsActive) = (name, input.Prints, input.IsActive);
        await db.SaveChangesAsync();
        db.Note(user, id is null ? "Added" : "Changed", "OwnField", field.Id, $"{name}, for each {field.On.ToString().ToLowerInvariant()}{(field.IsActive ? "" : " (hidden)")}");
        await db.SaveChangesAsync();
        return field.Id;
    });

    public Task DeleteAsync(int id, string user) => ledger.InTransactionAsync(async () =>
    {
        var field = await db.OwnFields.FindAsync(id) ?? throw new RecordNotFoundException("field");
        if ((await UsedAsync()).Contains(id)) throw new LedgerException($"{field.Name} is filled in somewhere, so it can't be deleted.  Hide it instead.");
        await SavedReportService.CheckUnusedAsync(db, field.Name, d => d.Columns?.Contains($"own:{id}") == true);
        db.OwnFields.Remove(field);
        db.Note(user, "Deleted", "OwnField", id, field.Name);
        return await db.SaveChangesAsync();
    });

    /// <summary>What prints on something sent to a customer: its own, then its projects', then the customer's.</summary>
    /// <param name="own">Filled in on the document itself.</param>
    public static async Task<List<OwnFact>> PrintedAsync(LedgerDb db, int customerId, IEnumerable<int?> projects, string own)
    {
        var fields = await db.OwnFields.AsNoTracking().Where(f => f.Prints && f.IsActive).OrderBy(f => f.Id).ToListAsync();
        if (fields.Count == 0) return [];
        var ids = projects.OfType<int>().Distinct().ToList();
        var values = new Dictionary<OwnFieldOn, List<Dictionary<int, string>>>
        {
            [OwnFieldOn.Invoice] = [OwnValues.Read(own)],
            [OwnFieldOn.Project] = [.. (await db.Projects.Where(p => ids.Contains(p.Id)).OrderBy(p => p.Name).Select(p => p.Own).ToListAsync()).Select(OwnValues.Read)],
            [OwnFieldOn.Customer] = [.. (await db.Customers.Where(c => c.Id == customerId).Select(c => c.Own).ToListAsync()).Select(OwnValues.Read)],
        };
        return [.. values.SelectMany(v => fields.Where(f => f.On == v.Key).Select(f => new OwnFact(f.Name, string.Join(", ", v.Value.Select(x => x.GetValueOrDefault(f.Id, "")).Where(x => x != "").Distinct())))).Where(f => f.Value != "")];
    }

    private async Task<HashSet<int>> UsedAsync() => [.. (await db.Customers.Where(x => x.Own != "").Select(x => x.Own)
        .Union(db.Projects.Where(x => x.Own != "").Select(x => x.Own)).Union(db.Sales.Where(x => x.Own != "").Select(x => x.Own))
        .Union(db.Estimates.Where(x => x.Own != "").Select(x => x.Own)).Union(db.Recurring.Where(x => x.Own != "").Select(x => x.Own)).ToListAsync()).SelectMany(x => OwnValues.Read(x).Keys)];
}
