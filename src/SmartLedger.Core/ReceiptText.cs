using System.Globalization;
using System.Text.RegularExpressions;

namespace SmartLedger.Core;

/// <param name="Total">The likeliest total.  Empty when nothing stands out.</param>
/// <param name="Cents">Every amount on it, because the charge has to be one of them.</param>
public record ReceiptFacts(long? Total, DateOnly? Date, IReadOnlyList<long> Cents, IReadOnlyList<DateOnly> Dates);

/// <summary>Finds the amounts and dates in the words read from a receipt.  Reading isn't perfect, so what it finds is only ever a suggestion.</summary>
public static partial class ReceiptText
{
    // A photo often turns "9.00" into "9. 00" or "9 .00".
    [GeneratedRegex(@"(?<![\d.,/-])(\d{1,3}(?:,\d{3})+|\d{1,7})(?: ?\. ?)(\d{2})(?![\d%]|\.\d|-\d|/\d)")]
    private static partial Regex Amount();
    [GeneratedRegex(@"\btotal\b|amount (?:due|paid|charged)|\bbalance due\b|\bpaid\b|\bcharged?\b", RegexOptions.IgnoreCase)]
    private static partial Regex TotalWords();
    [GeneratedRegex(@"sub ?-?total|total (?:savings|saved|discount|items?|qty|tax)|\btax\b|\bchange\b|\btendered\b|\btip\b|you saved|\bpoints?\b", RegexOptions.IgnoreCase)]
    private static partial Regex NotTotalWords();
    [GeneratedRegex(@"(?<!\d)(\d{4})-(\d{1,2})-(\d{1,2})(?!\d)")]
    private static partial Regex YearFirst();
    // Windows often reads "11/03" as "1 1/03", which would otherwise look like January 3.
    [GeneratedRegex(@"(?<![\d.])([01] \d|\d{1,2}) ?([/.-]) ?([0-3] \d|\d{1,2}) ?\2 ?(\d{4}|\d{2})(?!\d)")]
    private static partial Regex Numbers();
    [GeneratedRegex(@"\b(jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\.? ?(\d{1,2})(?:st|nd|rd|th)?(?:, ?| )(\d{4}|'?\d{2})\b", RegexOptions.IgnoreCase)]
    private static partial Regex MonthFirst();
    [GeneratedRegex(@"\b(\d{1,2})(?:st|nd|rd|th)?[ -]?(jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\.?,?[ -]?(\d{4}|\d{2})\b", RegexOptions.IgnoreCase)]
    private static partial Regex DayFirst();

    /// <param name="today">Dates after this, or long before it, are misreadings.</param>
    public static ReceiptFacts Read(string text, DateOnly today)
    {
        var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l != "").ToList();
        var amounts = new List<(long Cents, int Weight)>();
        for (var i = 0; i < lines.Count; i++)
            foreach (var cents in AmountsIn(lines[i]))
            {
                // The word can be on the line above its amount.
                var weight = Weigh(lines[i]) is not 0 and var w ? w : AmountsIn(lines[i]).Count == 1 && i > 0 && AmountsIn(lines[i - 1]).Count == 0 && Weigh(lines[i - 1]) > 0 ? 1 : 0;
                amounts.Add((cents, weight));
            }
        var likely = amounts.Where(a => a.Weight > 0 && a.Cents > 0).OrderByDescending(a => a.Weight).ThenByDescending(a => a.Cents).Select(a => (long?)a.Cents).FirstOrDefault()
            ?? amounts.Where(a => a.Weight == 0 && a.Cents > 0).Select(a => (long?)a.Cents).Max();

        var dates = lines.SelectMany(DatesIn).Where(d => d <= today.AddDays(2) && d >= today.AddYears(-3)).ToList();
        // The one that appears most, or else the first.
        var date = dates.GroupBy(d => d).OrderByDescending(g => g.Count()).Select(g => (DateOnly?)g.Key).FirstOrDefault();
        return new(likely, date, [.. amounts.Select(a => a.Cents).Where(c => c > 0).Distinct()], [.. dates.Distinct()]);
    }

    private static int Weigh(string line) => NotTotalWords().IsMatch(line) ? -1 : line.Contains("grand total", StringComparison.OrdinalIgnoreCase) || line.Contains("amount", StringComparison.OrdinalIgnoreCase) && TotalWords().IsMatch(line) ? 3 : TotalWords().IsMatch(line) ? 2 : 0;

    private static List<long> AmountsIn(string line) =>
        [.. Amount().Matches(line).Select(m => long.Parse(m.Groups[1].Value.Replace(",", ""), CultureInfo.InvariantCulture) * 100 + long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture))];

    private static IEnumerable<DateOnly> DatesIn(string line)
    {
        static int Year(string y) { var n = int.Parse(y.TrimStart('\''), CultureInfo.InvariantCulture); return n < 100 ? 2000 + n : n; }
        static int Number(Group g) => int.Parse(g.Value.Replace(" ", ""), CultureInfo.InvariantCulture);
        static int Month(Group g) => "janfebmaraprmayjunjulaugsepoctnovdec".IndexOf(g.Value.ToLowerInvariant(), StringComparison.Ordinal) / 3 + 1;
        static IEnumerable<DateOnly> Make(int year, int month, int day) { if (year is >= 2000 and <= 2200 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month)) yield return new(year, month, day); }
        return YearFirst().Matches(line).SelectMany(m => Make(Number(m.Groups[1]), Number(m.Groups[2]), Number(m.Groups[3])))
            // Month first, as receipts here are, unless that can't be right.
            .Concat(Numbers().Matches(line).SelectMany(m => Number(m.Groups[1]) > 12 ? Make(Year(m.Groups[4].Value), Number(m.Groups[3]), Number(m.Groups[1])) : Make(Year(m.Groups[4].Value), Number(m.Groups[1]), Number(m.Groups[3]))))
            .Concat(MonthFirst().Matches(line).SelectMany(m => Make(Year(m.Groups[3].Value), Month(m.Groups[1]), Number(m.Groups[2]))))
            .Concat(DayFirst().Matches(line).SelectMany(m => Make(Year(m.Groups[3].Value), Month(m.Groups[2]), Number(m.Groups[1]))));
    }

    /// <summary>How well a charge fits, from 0 for not at all.  The amount has to be on the receipt; the rest makes it likelier.</summary>
    /// <param name="names">The vendor's name, and anything else written on the charge.</param>
    public static int Fit(ReceiptFacts facts, string text, long cents, DateOnly date, string names)
    {
        if (!facts.Cents.Contains(cents)) return 0;
        // A card charge often shows up a few days after the receipt, and hardly ever before it.
        var days = facts.Dates.Count == 0 ? (int?)null : facts.Dates.Min(d => date.DayNumber - d.DayNumber is var n && n < 0 ? -n + 3 : date.DayNumber - d.DayNumber);
        var score = (cents == facts.Total ? 3 : 1) + (days switch { null => 0, 0 => 4, <= 5 => 3, <= 12 => 1, _ => -3 });
        var words = Words(text).ToHashSet();
        if (Words(names).Any(words.Contains)) score += 3;
        return Math.Max(score, 0);
    }
    /// <summary>What a fit has to reach before it's worth suggesting: the amount, plus a second reason.</summary>
    public const int GoodFit = 5;

    private static readonly HashSet<string> Common = ["corp", "company", "store", "services", "service", "online", "payment", "purchase", "card", "total", "receipt", "thank", "bank"];
    /// <summary>Whether two texts share a word that says something, such as a store's name.</summary>
    public static bool ShareWord(string a, string b) => Words(a).ToHashSet().Overlaps(Words(b));
    private static IEnumerable<string> Words(string text) => Regex.Split(text.ToLowerInvariant(), "[^a-z]+").Where(w => w.Length >= 4 && !Common.Contains(w));
}
