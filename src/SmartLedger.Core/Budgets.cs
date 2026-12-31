namespace SmartLedger.Core;

public static class BudgetRules
{
    public const int Months = 12;

    /// <summary>Raises or lowers an amount by a percent, to the nearest whole dollar, since a budget is a guess.  Never below zero.</summary>
    public static long Raise(long cents, long percentE4) =>
        Math.Max(0, (long)decimal.Round(cents * (1 + (percentE4 / 1_000_000m)) / 100, MidpointRounding.AwayFromZero) * 100);
}
