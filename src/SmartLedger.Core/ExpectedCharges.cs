namespace SmartLedger.Core;

/// <summary>Decides whether a charge is the one a schedule was expecting.</summary>
public static class ExpectedCharges
{
    /// <summary>After this many days, a charge that hasn't shown up is worth a look.</summary>
    public const int LateAfter = 7;

    /// <summary>How well a charge fits, from 0 for not at all.</summary>
    /// <param name="named">The charge names the same vendor.  Without that, only the exact amount will do.</param>
    public static int Fit(long expected, long actual, DateOnly due, DateOnly date, Every every, bool named)
    {
        var days = Math.Abs(date.DayNumber - due.DayNumber);
        // Half a week either way, so one week's charge is never taken for the next one's.
        if (days > (every == Every.Week ? 3 : 10)) return 0;
        // Prices change, but not usually by more than double or half.
        var amount = actual == expected ? 40 : named && actual * 2 >= expected && actual <= expected * 2 ? 10 : 0;
        return amount == 0 ? 0 : amount + (named ? 20 : 0) + (10 - days);
    }
}
