using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

public enum ReportShow { Both, Income, Costs }
public enum ReportGroup { None, Customer, Vendor, Project, Category, Tag, Month }
public enum ReportOrder { Date, Newest, Largest }

/// <summary>The choices only a report you design has.  Kept with it as JSON when it's saved.</summary>
/// <param name="CustomerId">Zero for what has none.  The same goes for the vendor and the project.</param>
/// <param name="Least">Each line's amount, without its sign.</param>
/// <param name="Words">Found in any of a line's words.</param>
/// <param name="Columns">In order.  One of your own fields is "own:" and its number.  Empty uses the usual ones.</param>
public record ReportDesign(ReportShow Show = ReportShow.Both, ReportGroup Group = ReportGroup.None, ReportOrder Order = ReportOrder.Date, int? CustomerId = null, int? VendorId = null, int? ProjectId = null, decimal? Least = null, decimal? Most = null, string Words = "", string[]? Columns = null);

public partial class ReportService
{
    /// <summary>The words a line can show.  Your own fields come after these.</summary>
    public static readonly IReadOnlyList<string> DesignColumns = ["Date", "Type", "Number", "Customer", "Vendor", "Project", "Category", "Tag", "Description"];
    public static readonly IReadOnlyList<string> UsualColumns = ["Date", "Number", "Customer", "Vendor", "Category", "Description"];
    private const string OwnPrefix = "own:";

    /// <summary>Every line of income and costs that fits, listed or added up as you choose.  They're the ledger's own lines, so nothing chosen gives the same profit as Profit &amp; Loss.</summary>
    private async Task<(Built Report, string Chosen)> DesignedAsync(Setup setup, DateOnly from, ReportOptions options)
    {
        var d = options.Design;
        if (!Enum.IsDefined(d.Show) || !Enum.IsDefined(d.Group) || !Enum.IsDefined(d.Order)) throw new LedgerException("Choose what the report shows.");
        if (d.Least is < 0 || d.Most is < 0 || d.Least > d.Most) throw new LedgerException("Check the smallest and largest amounts.");
        var customers = await db.Customers.AsNoTracking().ToDictionaryAsync(c => c.Id);
        var projects = await db.Projects.AsNoTracking().ToDictionaryAsync(p => p.Id);
        var tags = await db.Tags.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Name);
        var fields = await db.OwnFields.AsNoTracking().OrderBy(f => f.On).ThenBy(f => f.Id).ToListAsync();
        var accounts = setup.Accounts.ToDictionary(a => a.Id);

        // What was chosen, in words, so a printed report says what it leaves out.
        var chosen = new List<string>();
        void Say(string label, int? id, Func<int, string?> name) { if (id is { } n) chosen.Add(n == 0 ? $"No {label}" : $"{char.ToUpperInvariant(label[0])}{label[1..]}: {name(n) ?? throw new LedgerException($"The {label} chosen for this report is gone.  Choose another.")}"); }
        Say("customer", d.CustomerId, x => customers.GetValueOrDefault(x)?.Name);
        var vendor = d.VendorId is > 0 ? await db.Vendors.Where(v => v.Id == d.VendorId).Select(v => v.Name).SingleOrDefaultAsync() : null;
        Say("vendor", d.VendorId, _ => vendor);
        Say("project", d.ProjectId, x => projects.GetValueOrDefault(x)?.Name);
        Say("category", options.AccountId, x => accounts.GetValueOrDefault(x)?.Name);
        Say("tag", options.TagId, x => tags.GetValueOrDefault(x));
        if (d.Least is { } low) chosen.Add($"At least {Money.Format(Money.ToCents(low))}");
        if (d.Most is { } high) chosen.Add($"At most {Money.Format(Money.ToCents(high))}");
        var words = d.Words.Trim();
        if (words != "") chosen.Add($"With \"{words}\"");

        var columns = d.Columns is { Length: > 0 } picked ? picked : [.. UsualColumns.Where(c => c != d.Group.ToString())]; // the heading of each group already says it
        if (columns.Length > 9 || columns.Distinct().Count() != columns.Length) throw new LedgerException("Choose up to nine columns, each once.");
        var headings = columns.Select(c => DesignColumns.Contains(c) ? c : fields.FirstOrDefault(f => c == OwnPrefix + f.Id)?.Name ?? throw new LedgerException("One of this report's columns is gone.  Choose the columns again.")).ToArray();

        var entries = await db.Transactions.AsNoTracking().Select(t => new { t.Id, t.Type, t.Number, t.Memo }).ToDictionaryAsync(t => t.Id);
        var (customerOf, vendorOf) = await EntryNames.SplitAsync(db);
        var invoiceOwn = await db.Sales.AsNoTracking().Where(s => s.Own != "").Select(s => new { s.Id, s.Own }).ToDictionaryAsync(s => s.Id, s => s.Own);
        string Word(WorkLine l, string column) => column switch
        {
            "Date" => Text(l.Date),
            "Type" => TypeName(entries[l.DocumentId].Type),
            "Number" => entries[l.DocumentId].Number,
            "Customer" => l.CustomerId is { } c ? customers[c].Name : customerOf.GetValueOrDefault(l.DocumentId, ""),
            "Vendor" => vendorOf.GetValueOrDefault(l.DocumentId, ""),
            "Project" => l.ProjectId is { } p ? projects[p].Name : "",
            "Category" => accounts[l.AccountId].Name,
            "Tag" => l.TagId is { } t ? tags[t] : "",
            "Description" => l.Memo != "" ? l.Memo : entries[l.DocumentId].Memo,
            _ => OwnWord(l, fields.First(f => column == OwnPrefix + f.Id)),
        };
        string OwnWord(WorkLine l, OwnField f) => OwnValues.Read(f.On switch
        {
            OwnFieldOn.Customer => l.CustomerId is { } c ? customers[c].Own : "",
            OwnFieldOn.Project => l.ProjectId is { } p ? projects[p].Own : "",
            _ => invoiceOwn.GetValueOrDefault(l.DocumentId, ""),
        }).GetValueOrDefault(f.Id, "");
        bool Is(int? wanted, string has, string? name) => wanted is null || (wanted == 0 ? has == "" : has == name);
        var (least, most) = (d.Least is { } a ? Money.ToCents(a) : 0, d.Most is { } b ? Money.ToCents(b) : long.MaxValue);
        string[] searched = [.. DesignColumns, .. fields.Select(f => OwnPrefix + f.Id)];
        var lines = (await WorkLinesAsync(from, options.To, setup.Cash)).Where(l => l.Cents != 0
            && (d.Show == ReportShow.Both || l.IsIncome == (d.Show == ReportShow.Income))
            && (options.AccountId is null || l.AccountId == options.AccountId) && (options.TagId is null || (l.TagId ?? 0) == options.TagId) && (d.ProjectId is null || (l.ProjectId ?? 0) == d.ProjectId)
            && Is(d.CustomerId, Word(l, "Customer"), d.CustomerId is > 0 ? customers[d.CustomerId.Value].Name : null) && Is(d.VendorId, Word(l, "Vendor"), vendor)
            && Math.Abs(l.Cents) >= least && Math.Abs(l.Cents) <= most
            && (words == "" || searched.Any(c => Word(l, c).Contains(words, StringComparison.OrdinalIgnoreCase)))).ToList();

        // Both kinds side by side show what was left.  One kind by itself is a single amount.
        var both = d.Show == ReportShow.Both;
        IReadOnlyList<decimal?> Values(IEnumerable<WorkLine> some, bool one = false)
        {
            var (income, costs) = (0L, 0L);
            foreach (var l in some) if (l.IsIncome) income += l.Cents; else costs += l.Cents;
            return !both ? Row(Money.FromCents(income + costs)) : one ? Row(income == 0 ? null : Money.FromCents(income), costs == 0 ? null : Money.FromCents(costs), null) : Row(Money.FromCents(income), Money.FromCents(costs), Money.FromCents(income - costs));
        }
        long Size(IEnumerable<WorkLine> some) => some.Sum(l => both && !l.IsIncome ? -l.Cents : l.Cents);
        IEnumerable<WorkLine> Sorted(IEnumerable<WorkLine> some) => d.Order switch
        {
            ReportOrder.Newest => some.OrderByDescending(l => l.Date).ThenByDescending(l => l.EntryId).ThenBy(l => l.LineNumber),
            ReportOrder.Largest => some.OrderByDescending(l => Math.Abs(l.Cents)).ThenBy(l => l.Date).ThenBy(l => l.EntryId).ThenBy(l => l.LineNumber),
            _ => some.OrderBy(l => l.Date).ThenBy(l => l.EntryId).ThenBy(l => l.LineNumber),
        };

        var detail = options.Detail || d.Group == ReportGroup.None;
        string[] texts = detail ? headings : [d.Group.ToString()];
        string[] Named(string name) => [.. Enumerable.Repeat("", texts.Length - 1), name];
        var rows = new List<ReportRow>();
        void List(IEnumerable<WorkLine> some) => rows.AddRange(Sorted(some).Select(l => new ReportRow(ReportRowKind.Detail, 1, [.. columns.Select(c => Word(l, c))], Values([l], true), TransactionId: l.DocumentId, TransactionType: entries[l.DocumentId].Type)));
        if (d.Group == ReportGroup.None) List(lines);
        else
        {
            var none = d.Group switch { ReportGroup.Customer => "Not for a customer", ReportGroup.Vendor => "No vendor named", ReportGroup.Project => "Not on a project", ReportGroup.Tag => NoTag, _ => "" };
            // Two customers may each have a project with the same name.
            var groups = lines.GroupBy(l => d.Group switch
            {
                ReportGroup.Month => l.Date.ToString("yyyy-MM", English),
                ReportGroup.Project => l.ProjectId is { } p ? $"{projects[p].Name}, {customers[projects[p].CustomerId].Name}" : "",
                _ => Word(l, d.Group.ToString()),
            });
            groups = d.Group == ReportGroup.Month ? groups.OrderBy(g => g.Key, StringComparer.Ordinal) : groups.OrderBy(g => g.Key == "").ThenByDescending(g => Size(g)).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);
            foreach (var g in groups)
            {
                var name = g.Key == "" ? none : d.Group == ReportGroup.Month ? g.First().Date.ToString("MMMM yyyy", English) : g.Key;
                if (!detail) { rows.Add(new(ReportRowKind.Line, 0, [name], Values(g))); continue; }
                rows.Add(new(ReportRowKind.Section, 0, Named(name), [.. Enumerable.Repeat<decimal?>(null, both ? 3 : 1)]));
                List(g);
                rows.Add(new(ReportRowKind.Subtotal, 0, Named($"Total {name}"), Values(g)));
            }
        }
        if (rows.Count > 0) rows.Add(new(ReportRowKind.Total, 0, Named("Total"), Values(lines)));
        var what = d.Show switch { ReportShow.Income => "Income", ReportShow.Costs => "Costs", _ => "Income and Costs" };
        return (new(what + (d.Group == ReportGroup.None ? "" : $" by {d.Group}"), texts, both ? [new("Income"), new("Costs"), new("Profit")] : [new("Amount")], rows), string.Join("  ·  ", chosen));
    }
}
