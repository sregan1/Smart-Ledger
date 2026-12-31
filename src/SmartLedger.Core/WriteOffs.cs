namespace SmartLedger.Core;

/// <summary>Spreads the cost of something that lasts over the years it's used.</summary>
public static class WriteOffs
{
    private static int Months(DateOnly from, DateOnly to) => ((to.Year - from.Year) * 12) + to.Month - from.Month;

    /// <summary>
    /// Straight-line: what's left is spread evenly over the months that are left, counting the month it was bought.
    /// Working from what's left means it always comes out to exactly the cost, even after an accountant's own amount.
    /// </summary>
    /// <param name="left">What hasn't been written off, less what it should be worth at the end.</param>
    /// <param name="yearEnd">The last day of the fiscal year.</param>
    public static long Suggest(long left, DateOnly bought, int lifeYears, DateOnly yearEnd)
    {
        var (start, after) = (new DateOnly(bought.Year, bought.Month, 1), yearEnd.AddDays(1));
        if (left <= 0 || start >= after) return 0;
        var (end, first) = (start.AddMonths(lifeYears * 12), after.AddYears(-1) > start ? after.AddYears(-1) : start);
        if (end <= after) return left;
        return (long)Math.Round((decimal)left * Months(first, after) / Months(first, end), MidpointRounding.AwayFromZero);
    }
}
