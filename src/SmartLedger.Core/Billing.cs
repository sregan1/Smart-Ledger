namespace SmartLedger.Core;

/// <summary>The arithmetic of fixed fees and retainers.</summary>
public static class BillingRules
{
    /// <summary>
    /// Works out one stage of a fixed fee.  A stage that would leave a cent or two behind, or go over by as much,
    /// is only rounding, so it bills exactly what's left.
    /// </summary>
    public static long Stage(long fee, long billed, decimal percent)
    {
        if (percent is <= 0 or > 100) throw new LedgerException("Enter a percentage above 0, up to 100.");
        var left = fee - billed;
        var stage = Money.ToCents(decimal.Round(Money.FromCents(fee) * percent / 100m, 2, MidpointRounding.AwayFromZero));
        if (Math.Abs(left - stage) <= 2) return left;
        return stage < left ? stage : throw new LedgerException($"That's {Money.Format(stage)}, but only {Money.Format(left)} of the fee is left.");
    }

    /// <summary>Minutes beyond what a retainer covers in a month that haven't been billed yet.</summary>
    /// <param name="total">All billable time in the month.</param>
    /// <param name="billed">The part of it that's already on an invoice.</param>
    public static int Extra(int total, int billed, int included) => Math.Max(0, total - included) - Math.Max(0, billed - included);

    /// <summary>
    /// Splits an amount across lines in proportion to what's left on each.  The shares add up to the amount exactly,
    /// and none goes past what its line has left.
    /// </summary>
    public static long[] Split(IReadOnlyList<long> left, long amount)
    {
        var total = left.Sum();
        if (total <= 0 || amount < 0 || amount > total) throw new LedgerException("That's more than is left to bill.");
        decimal[] exact = [.. left.Select(l => (decimal)l * amount / total)];
        long[] shares = [.. exact.Select(e => (long)Math.Floor(e))];
        // Whole cents still to hand out go to the lines that lost the most to rounding.
        foreach (var i in Enumerable.Range(0, shares.Length).OrderByDescending(i => exact[i] - shares[i]).Take((int)(amount - shares.Sum())).ToList()) shares[i]++;
        return shares;
    }
}
