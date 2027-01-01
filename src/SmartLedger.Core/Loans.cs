namespace SmartLedger.Core;

/// <summary>How the lender works out interest.</summary>
public enum LoanInterest
{
    /// <summary>A twelfth of the yearly rate for each payment, whatever day it's made.</summary>
    Monthly,
    /// <summary>For each day since the last payment, so paying early saves a little.</summary>
    Daily,
}

/// <param name="Payments">How many payments are left, with the last one usually smaller.</param>
public record LoanOutlook(int Payments, DateOnly Last, long LastCents, long InterestCents);

public static class Loans
{
    private const int MostPayments = 1200;

    /// <param name="rate">The yearly rate, as a percentage such as 6.75.</param>
    public static long Interest(long owed, decimal rate, LoanInterest by, int days) => owed <= 0 || rate <= 0 || (by == LoanInterest.Daily && days <= 0) ? 0
        : (long)Math.Round(by == LoanInterest.Daily ? owed * rate * days / 36500m : owed * rate / 1200m, MidpointRounding.AwayFromZero);

    /// <summary>When it will be paid off at this rate, or nothing if the payments never catch up with the interest.</summary>
    /// <param name="first">The date every payment is counted from, so the 31st stays the 31st.</param>
    public static LoanOutlook? Outlook(long owed, decimal rate, LoanInterest by, long payment, DateOnly first)
    {
        var (left, interest, last) = (owed, 0L, first.AddMonths(-1));
        for (var n = 0; n < MostPayments && left > 0; n++)
        {
            var date = first.AddMonths(n);
            var part = Interest(left, rate, by, date.DayNumber - last.DayNumber);
            if (part >= payment) return null;
            interest += part;
            if (left + part <= payment) return new(n + 1, date, left + part, interest);
            (left, last) = (left + part - payment, date);
        }
        return null;
    }

    /// <summary>
    /// The first payment date that hasn't been paid.  A payment counts for the date it's within a few days of, and
    /// everything before it.
    /// </summary>
    public static DateOnly NextDue(DateOnly first, DateOnly? lastPaid)
    {
        for (var n = 0; ; n++) if (first.AddMonths(n) is var date && (lastPaid is null || date > lastPaid.Value.AddDays(Near))) return date;
    }

    /// <summary>A payment this many days from a date is for that date.</summary>
    public const int Near = 10;
}
