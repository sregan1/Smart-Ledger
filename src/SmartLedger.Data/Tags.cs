using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>A label for income and costs, such as a kind of work, so Profit &amp; Loss can be split by it.  It never changes any amount.</summary>
public class Tag
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public record TagInput(string Name, bool IsActive = true);
/// <param name="InUse">Something has this tag, so it can be hidden but not deleted.</param>
public record TagInfo(int Id, string Name, bool IsActive, bool InUse);

public class TagService(LedgerDb db, LedgerService ledger)
{
    public async Task<List<TagInfo>> ListAsync()
    {
        var used = (await UsedIds(db).ToListAsync()).ToHashSet();
        return [.. (await db.Tags.AsNoTracking().OrderBy(t => t.Name).ToListAsync()).Select(t => new TagInfo(t.Id, t.Name, t.IsActive, used.Contains(t.Id)))];
    }

    public Task<int> SaveAsync(int? id, TagInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var tag = id is null ? db.Tags.Add(new Tag()).Entity : await db.Tags.FindAsync(id) ?? throw new RecordNotFoundException("tag");
        var name = input.Name.Trim();
        if (name.Length is 0 or > 40) throw new LedgerException("Enter a tag of up to 40 characters.");
        // These are column headings on the report, so a tag with the same name would be confusing.
        if (name.Equals(ReportService.NoTag, StringComparison.OrdinalIgnoreCase) || name.Equals("Total", StringComparison.OrdinalIgnoreCase)) throw new LedgerException($"\"{name}\" is already a heading on the report.  Choose another name.");
        if (await db.Tags.AnyAsync(t => t.Id != id && t.Name == name)) throw new LedgerException($"You already have a tag named {name}.");
        (tag.Name, tag.IsActive) = (name, input.IsActive);
        await db.SaveChangesAsync();
        db.Note(user, id is null ? "Added" : "Changed", "Tag", tag.Id, name + (tag.IsActive ? "" : " (hidden)"));
        await db.SaveChangesAsync();
        return tag.Id;
    });

    public Task DeleteAsync(int id, string user) => ledger.InTransactionAsync(async () =>
    {
        var tag = await db.Tags.FindAsync(id) ?? throw new RecordNotFoundException("tag");
        if (await UsedIds(db).AnyAsync(x => x == id)) throw new LedgerException($"{tag.Name} is in use, so it can't be deleted.  Hide it instead.");
        db.Tags.Remove(tag);
        db.Note(user, "Deleted", "Tag", id, tag.Name);
        return await db.SaveChangesAsync();
    });

    /// <summary>Checks that every tag named exists.</summary>
    public static async Task CheckAsync(LedgerDb db, IEnumerable<int?> tags)
    {
        var ids = tags.OfType<int>().Distinct().ToList();
        if (ids.Count > 0 && await db.Tags.CountAsync(t => ids.Contains(t.Id)) != ids.Count) throw new LedgerException("Choose tags from the list.");
    }

    private static IQueryable<int> UsedIds(LedgerDb db) => db.Lines.Where(l => l.TagId != null).Select(l => l.TagId!.Value)
        .Union(db.Set<SalesLine>().Where(l => l.TagId != null).Select(l => l.TagId!.Value))
        .Union(db.Set<RecurringLine>().Where(l => l.TagId != null).Select(l => l.TagId!.Value))
        .Union(db.Set<RecurringExpenseLine>().Where(l => l.TagId != null).Select(l => l.TagId!.Value))
        .Union(db.Projects.Where(p => p.TagId != null).Select(p => p.TagId!.Value))
        .Union(db.SavedReports.Where(r => r.TagId > 0).Select(r => r.TagId!.Value));
}

public partial class ReportService
{
    public const string NoTag = "No tag";

    /// <summary>One column for each tag with anything in it, what has no tag, and the whole.</summary>
    private async Task<(List<Span> Spans, List<Dictionary<int, long>> Sums)> ByTagAsync(Setup setup, DateOnly from, DateOnly to)
    {
        var profit = setup.Accounts.Where(a => AccountRules.IsProfitAndLoss(a.Type)).Select(a => a.Id).ToHashSet();
        var spans = new List<Span>();
        var sums = new List<Dictionary<int, long>>();
        foreach (var tag in (await db.Tags.AsNoTracking().OrderBy(t => t.Name).ToListAsync()).Append(new Tag { Id = 0, Name = NoTag }))
        {
            var mine = await SumBetweenAsync(from, to, setup.Cash, tag.Id);
            if (!mine.Any(x => x.Value != 0 && profit.Contains(x.Key))) continue;
            spans.Add(new(tag.Name, from, to, tag.Id));
            sums.Add(mine);
        }
        // Worked out by itself, and not by adding up the columns, so Verify Books can compare the two.
        spans.Add(new("Total", from, to));
        sums.Add(await SumBetweenAsync(from, to, setup.Cash));
        return (spans, sums);
    }

    private async Task VerifyTagsAsync(Action<string, bool, string, string> add)
    {
        // What a form shows and what the ledger has must be the same tag.  Invoice lines of zero aren't posted.
        var posted = await db.Lines.AsNoTracking().Where(l => l.LineNumber > 1 && (l.Transaction.Type == TransactionType.Invoice || l.Transaction.Type == TransactionType.CreditMemo || l.Transaction.Type == TransactionType.Expense || l.Transaction.Type == TransactionType.Bill || l.Transaction.Type == TransactionType.VendorCredit))
            .Select(l => new { l.TransactionId, l.LineNumber, l.TagId }).ToDictionaryAsync(l => (l.TransactionId, l.LineNumber), l => l.TagId);
        var wrong = (await db.Set<ExpenseLine>().Select(l => new { Id = l.ExpenseId, l.LineNumber, l.TagId }).ToListAsync())
            .Concat(await db.Set<VendorBillLine>().Select(l => new { Id = l.BillId, l.LineNumber, l.TagId }).ToListAsync())
            .Count(l => posted.GetValueOrDefault((l.Id, l.LineNumber + 1)) != l.TagId);
        foreach (var sale in (await db.Set<SalesLine>().Where(l => l.Cents != 0).OrderBy(l => l.LineNumber).Select(l => new { l.DocumentId, l.TagId }).ToListAsync()).GroupBy(l => l.DocumentId))
            wrong += sale.Where((l, i) => posted.GetValueOrDefault((sale.Key, i + 2)) != l.TagId).Count();
        add("Tags match the ledger", wrong == 0, "Every tag is the same on its form and in the ledger.", $"{wrong} lines have a different tag in the ledger.");
    }
}
