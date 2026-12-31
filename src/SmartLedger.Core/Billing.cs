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
}
