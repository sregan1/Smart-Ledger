using System.Globalization;

namespace SmartLedger.Core;

/// <summary>Time is kept in whole minutes.  It becomes hours only at the end, so rounding can't add up.</summary>
public static class Hours
{
    public const int DayMinutes = 24 * 60;

    /// <summary>Hours typed by a person, such as 1.25.  Anything between two minutes is refused.</summary>
    public static int ToMinutes(decimal hours, string what = "number of hours")
    {
        if (hours < 0 || hours > 100_000) throw new LedgerException($"That {what} is too large or below zero.");
        if (hours * 60 != decimal.Truncate(hours * 60)) throw new LedgerException($"That {what} doesn't come to whole minutes.  Use quarter hours, or hours and minutes.");
        return (int)(hours * 60);
    }

    public static decimal FromMinutes(int minutes) => minutes / 60m;

    /// <param name="step">0 keeps the exact time.</param>
    public static int RoundUp(int minutes, int step) => step <= 0 ? minutes : (minutes + step - 1) / step * step;

    /// <summary>Hours for an invoice line, scaled by 10,000.</summary>
    public static long ToE4(int minutes) => Money.ToE4(minutes / 60m);

    /// <summary>1:05 for 65 minutes.</summary>
    public static string Format(int minutes) => string.Create(CultureInfo.InvariantCulture, $"{(minutes < 0 ? "-" : "")}{Math.Abs(minutes) / 60}:{Math.Abs(minutes) % 60:00}");
}
