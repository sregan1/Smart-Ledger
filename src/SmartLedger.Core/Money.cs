using System.Globalization;

namespace SmartLedger.Core;

/// <summary>
/// Money is stored as whole cents (long) and handled as decimal.  Quantities and rates are
/// stored as integers scaled by 10,000.
/// </summary>
public static class Money
{
    public const long ScaleE4 = 10_000;
    private const decimal MaxAmount = 999_999_999_999.99m;

    public static long ToCents(decimal amount)
    {
        if (Math.Abs(amount) > MaxAmount) throw new LedgerException("That amount is too large.");
        if (decimal.Round(amount, 2) != amount)
            throw new LedgerException($"{amount} has more than two decimal places.  Enter whole cents.");
        return (long)(amount * 100m);
    }

    public static decimal FromCents(long cents) => cents / 100m;

    public static long ToE4(decimal value)
    {
        if (Math.Abs(value) > MaxAmount) throw new LedgerException("That number is too large.");
        return (long)decimal.Round(value * ScaleE4, 0, MidpointRounding.AwayFromZero);
    }

    public static decimal FromE4(long value) => value / (decimal)ScaleE4;

    /// <summary>Quantity times rate, rounded to cents.</summary>
    public static long Extend(long quantityE4, long rateE4)
    {
        var amount = FromE4(quantityE4) * FromE4(rateE4);
        return ToCents(decimal.Round(amount, 2, MidpointRounding.AwayFromZero));
    }

    public static string Format(long cents) =>
        (cents < 0 ? "-$" : "$") + Math.Abs(FromCents(cents)).ToString("N2", CultureInfo.InvariantCulture);
}

/// <summary>A rule of bookkeeping was broken.  The message is shown to the user as is.</summary>
public class LedgerException(string message) : Exception(message);
