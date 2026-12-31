using System.Globalization;
using System.Text.RegularExpressions;

namespace SmartLedger.Core;

public enum Every { Week, Month, Quarter, Year }

/// <summary>The dates of something that repeats, and the words that change with each date.</summary>
public static partial class Schedules
{
    public static readonly IReadOnlyList<string> Placeholders = ["Month", "LastMonth", "Quarter", "Year"];

    /// <summary>
    /// Always counted from the first date, so one that starts on the 31st uses the last day of a shorter month and then
    /// goes back to the 31st.
    /// </summary>
    public static DateOnly Nth(DateOnly first, Every every, int n) => every switch
    {
        Every.Week => first.AddDays(7 * n),
        Every.Month => first.AddMonths(n),
        Every.Quarter => first.AddMonths(3 * n),
        Every.Year => first.AddYears(n),
        _ => throw new ArgumentOutOfRangeException(nameof(every)),
    };

    /// <summary>Every date from <paramref name="from"/> to <paramref name="through"/>, both included.</summary>
    public static IEnumerable<DateOnly> Dates(DateOnly first, Every every, DateOnly? last, DateOnly from, DateOnly through)
    {
        for (var n = 0; ; n++)
        {
            var date = Nth(first, every, n);
            if (date > through || date > last) yield break;
            if (date >= from) yield return date;
        }
    }

    [GeneratedRegex(@"\{([^{}\r\n]*)\}")]
    private static partial Regex Blank();

    /// <summary>Catches a misspelled word before it ends up on an invoice.</summary>
    public static void Check(string text)
    {
        var unknown = Blank().Matches(text).Select(m => m.Groups[1].Value).FirstOrDefault(n => !Placeholders.Contains(n));
        if (unknown is not null) throw new LedgerException($"{{{unknown}}} isn't something Smart Ledger can fill in.  Choose from: {string.Join(", ", Placeholders.Select(p => $"{{{p}}}"))}.");
    }

    /// <summary>{Month} becomes "March 2027", for example.</summary>
    public static string Fill(string text, DateOnly date)
    {
        static string Month(DateOnly d) => d.ToString("MMMM yyyy", CultureInfo.GetCultureInfo("en-US"));
        return Blank().Replace(text, m => m.Groups[1].Value switch
        {
            "Month" => Month(date),
            "LastMonth" => Month(date.AddMonths(-1)),
            "Quarter" => $"Q{(date.Month + 2) / 3} {date.Year}",
            "Year" => date.Year.ToString(CultureInfo.InvariantCulture),
            _ => m.Value,
        });
    }
}
