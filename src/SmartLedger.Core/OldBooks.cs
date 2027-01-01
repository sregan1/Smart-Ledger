using System.Text.RegularExpressions;

namespace SmartLedger.Core;

/// <param name="Cents">Positive for a debit.</param>
/// <param name="Quantity">Only from a portable file, and only when quantity times rate is exactly the amount, with or without a minus sign.</param>
/// <param name="Cleared">Only from a portable file: whether the bank had seen it.</param>
public record OldLine(string Account, long Cents, string Memo, string Name = "", decimal? Quantity = null, decimal? Rate = null, bool? Cleared = null);
/// <param name="Key">Stays the same each time the report is exported, so nothing comes in twice.</param>
/// <param name="Problem">Why it can't be read, or empty.</param>
public record OldEntry(string Key, string Type, DateOnly Date, string Number, string Name, string Memo, DateOnly? Due, IReadOnlyList<OldLine> Lines, string Problem);
public record OldColumn(string Key, string Label, bool Required);
public record OldBooksFile(IReadOnlyList<string> Headers, IReadOnlyDictionary<string, int> Columns, IReadOnlyList<OldEntry> Entries);

/// <summary>Something owed: an invoice or a bill.</summary>
public class Owed(string key, string party, string job, DateOnly date, string number, long cents)
{
    public string Key => key;
    public string Party => party;
    public string Job => job;
    public DateOnly Date => date;
    public string Number => number;
    public long Left { get; set; } = cents;
}

/// <summary>Something that paid it: a payment or a credit.  Its text is the memo only, since a check number can look like an invoice number.</summary>
public class Paid(string key, string party, string job, DateOnly date, string text, long cents)
{
    public string Key => key;
    public string Party => party;
    public string Job => job;
    public DateOnly Date => date;
    public string Text => text;
    public long Left { get; set; } = cents;
}

/// <param name="IsSure">False when more than one answer was possible.</param>
public record PaidPart(Paid Paid, Owed Owed, long Cents, bool IsSure);

/// <summary>Reads the QuickBooks Desktop Journal report, which lists every transaction with all of its lines.</summary>
public static partial class OldBooks
{
    public const int MaxRows = 200_000;

    private static readonly (string Key, string Label, bool Required, string[] Names)[] Known =
    [
        ("type", "Type", true, ["Type", "Transaction Type"]), ("date", "Date", true, ["Date", "Trans Date", "Transaction Date"]), ("account", "Account", true, ["Account Full Name", "Distribution Account", "Account", "Account Name"]),
        ("debit", "Debit", false, ["Debit"]), ("credit", "Credit", false, ["Credit"]), ("amount", "Amount, if there's no debit and credit", false, ["Amount"]),
        ("trans", "Transaction number", false, ["Trans #", "Trans No", "Trans", "Transaction #", "Transaction ID"]), ("num", "Number", false, ["Num", "No.", "Number", "Ref #"]),
        ("name", "Name", false, ["Name"]), ("memo", "Memo", false, ["Memo", "Description", "Memo/Description", "Line Description"]), ("due", "Due date", false, ["Due Date"]),
    ];

    public static IReadOnlyList<OldColumn> Fields { get; } = [.. Known.Select(k => new OldColumn(k.Key, k.Label, k.Required))];

    /// <summary>"Bill Pmt -Check" becomes "billpmtcheck".</summary>
    public static string TypeOf(string type) => NotLetters().Replace(type, "").ToLowerInvariant();

    [GeneratedRegex("[^A-Za-z]")]
    private static partial Regex NotLetters();
    [GeneratedRegex(@"[^a-z0-9#]")]
    private static partial Regex NotHeader();

    private static string Header(string text) => NotHeader().Replace(text.ToLowerInvariant(), "");

    public static OldBooksFile Read(string csv, IReadOnlyDictionary<string, int>? columns = null) => Read(Csv.Parse(csv, MaxRows), columns);

    public static OldBooksFile Read(List<string[]> table, IReadOnlyDictionary<string, int>? columns = null)
    {
        // Reports can start with a title, so look for the row that names the columns.
        var top = table.FindIndex(r => { var found = Guess(r); return found.ContainsKey("date") && found.ContainsKey("account"); });
        if (top < 0) top = 0;
        if (table.Count < top + 2) throw new LedgerException("That file has no transactions in it.  Export the Journal report from QuickBooks as a CSV file, and choose that.");
        var headers = table[top];
        var map = columns is null ? Guess(headers) : columns.Where(c => c.Value >= 0 && c.Value < headers.Length && Known.Any(k => k.Key == c.Key)).ToDictionary();
        var hasAmounts = (map.ContainsKey("debit") && map.ContainsKey("credit")) || map.ContainsKey("amount");
        if (Known.Any(k => k.Required && !map.ContainsKey(k.Key)) || !hasAmounts) return new(headers, map, []);

        var entries = new List<OldEntry>();
        var repeats = new Dictionary<string, int>();
        List<string[]> group = [];
        var (sum, isClosed) = (0L, false);
        foreach (var row in table.Skip(top + 1))
        {
            string Get(string key) => map.TryGetValue(key, out var i) && i < row.Length ? row[i] : "";
            // A row without an account is a total or a blank.
            if (Get("account") == "") { isClosed = true; continue; }
            string First(string key) => map.TryGetValue(key, out var i) && i < group[0].Length ? group[0][i] : "";
            var isNew = group.Count == 0 || (Get("trans") != "" ? Get("trans") != First("trans")
                : Get("type") != "" && (isClosed || sum == 0 || Get("type") != First("type") || Get("date") != First("date") || Get("num") != First("num")));
            if (isNew) { Finish(); (group, sum) = ([], 0); }
            isClosed = false;
            group.Add(row);
            sum += Cents(row) ?? 0;
        }
        Finish();
        if (entries.Count > 0 && entries.Count(e => e.Problem != "") * 2 > entries.Count)
            throw new LedgerException("Most of the transactions in that file are missing some of their lines, so it looks like a different report.  Export the Journal report, and choose that.");
        return new(headers, map, entries);

        long? Cents(string[] row)
        {
            long? Read(string key) => !map.TryGetValue(key, out var i) || i >= row.Length || row[i] == "" ? 0 : BankFiles.ReadAmount(row[i]);
            return map.ContainsKey("debit") && map.ContainsKey("credit") ? Read("debit") - Read("credit") : Read("amount");
        }

        void Finish()
        {
            if (group.Count == 0) return;
            string Of(string[] row, string key) => map.TryGetValue(key, out var i) && i < row.Length ? row[i] : "";
            string Any(string key) => group.Select(r => Of(r, key)).FirstOrDefault(v => v != "") ?? "";
            var (type, date, number) = (Any("type"), BankFiles.ReadDate(Any("date")), Any("num"));
            var cents = group.Select(Cents).ToList();
            var problem = type == "" ? "It has no type." : date is null ? "Its date can't be read." : cents.Any(c => c is null) ? "One of its amounts can't be read." : cents.Sum() != 0 ? "Its lines don't add up to zero, so part of it is missing from the file." : "";
            var key = Any("trans") is { Length: > 0 } trans ? $"#{trans}" : $"{type}|{Any("date")}|{number}|{Any("name")}|{cents.Where(c => c > 0).Sum()}";
            var times = repeats[key] = repeats.GetValueOrDefault(key) + 1;
            entries.Add(new(times == 1 ? key : $"{key}|{times}", type, date ?? default, number, Any("name"), Of(group[0], "memo"), BankFiles.ReadDate(Any("due")),
                [.. group.Select((r, i) => new OldLine(Of(r, "account"), cents[i] ?? 0, Of(r, "memo"), Of(r, "name"))).Where(l => l.Cents != 0)], problem));
        }
    }

    private static Dictionary<string, int> Guess(string[] headers)
    {
        var map = new Dictionary<string, int>();
        foreach (var (key, _, _, names) in Known)
            foreach (var name in names)
            {
                var i = Array.FindIndex(headers, h => Header(h) == Header(name));
                if (i < 0 || map.ContainsValue(i)) continue;
                map[key] = i;
                break;
            }
        return map;
    }

    /// <summary>
    /// QuickBooks reports don't say which invoice a payment went to, so this works it out: the same amount first, then an
    /// invoice number in the memo, then the oldest.  What each customer owes in total comes out the same either way.
    /// </summary>
    public static List<PaidPart> Match(IEnumerable<Owed> owed, IEnumerable<Paid> paid)
    {
        var parts = new List<PaidPart>();
        var byParty = owed.OrderBy(o => o.Date).GroupBy(o => o.Party, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var sources = paid.OrderBy(p => p.Date).ToList();

        void Use(Paid p, Owed o, bool sure)
        {
            var cents = Math.Min(p.Left, o.Left);
            if (cents <= 0) return;
            parts.Add(new(p, o, cents, sure));
            (p.Left, o.Left) = (p.Left - cents, o.Left - cents);
        }

        foreach (var p in sources)
        {
            if (!byParty.TryGetValue(p.Party, out var all)) continue;
            List<Owed> Open() => [.. all.Where(o => o.Left > 0 && o.Date <= p.Date)];
            var words = Words().Matches(p.Text).Select(m => m.Value.TrimStart('0')).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var named = Open().Where(o => o.Number.Length >= 3 && words.Contains(o.Number.TrimStart('0'))).ToList();
            // A payment for one job goes to that job's invoices before any others.
            var job = Open().Where(o => string.Equals(o.Job, p.Job, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var pool in new[] { job, Open() })
            {
                var same = pool.Where(o => o.Left == p.Left).ToList();
                var pick = same.FirstOrDefault(named.Contains) ?? same.FirstOrDefault();
                if (pick is null) continue;
                Use(p, pick, same.Count == 1 || named.Contains(pick));
                break;
            }
            foreach (var o in named) Use(p, o, true);
            foreach (var pool in new[] { job, Open() })
            {
                var left = pool.Where(o => o.Left > 0).ToList();
                var sure = left.Count == 1 || left.Sum(o => o.Left) == p.Left;
                foreach (var o in left) Use(p, o, sure);
            }
        }
        // Money received before the invoice was written.
        foreach (var p in sources.Where(p => p.Left > 0))
            if (byParty.TryGetValue(p.Party, out var all) && all.Where(o => o.Left == p.Left).ToList() is { Count: > 0 } same) Use(p, same[0], same.Count == 1);
        return parts;
    }

    /// <summary>The same, when the old books say exactly which payment paid what.</summary>
    public static List<PaidPart> Match(IReadOnlyDictionary<string, Owed> owed, IEnumerable<Paid> paid, ILookup<string, OldLink> links)
    {
        var parts = new List<PaidPart>();
        foreach (var p in paid)
            foreach (var link in links[p.Key])
            {
                if (!owed.TryGetValue(link.OwedKey, out var o) || !string.Equals(o.Party, p.Party, StringComparison.OrdinalIgnoreCase)) continue;
                var cents = Math.Min(link.Cents, Math.Min(p.Left, o.Left));
                if (cents <= 0) continue;
                parts.Add(new(p, o, cents, true));
                (p.Left, o.Left) = (p.Left - cents, o.Left - cents);
            }
        return parts;
    }

    [GeneratedRegex(@"[A-Za-z0-9-]+")]
    private static partial Regex Words();
}
