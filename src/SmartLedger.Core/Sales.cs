using System.Globalization;
using System.Text.RegularExpressions;

namespace SmartLedger.Core;

public record SalesAmount(decimal Quantity, decimal Rate, bool Taxable);
public record SalesTotals(IReadOnlyList<long> LineCents, long SubtotalCents, long TaxCents)
{
    public long TotalCents => SubtotalCents + TaxCents;
}

public enum SalesStatus { NotSent, Sent, PartlyPaid, Paid, Overdue, Void, Unused, PartlyUsed, Used, WrittenOff }

public static partial class SalesRules
{
    private const decimal MaxNumber = 1_000_000_000m;

    /// <param name="taxPercent">For example, 6.25 for 6.25%.</param>
    /// <param name="agreedTax">Tax worked out elsewhere, so that several invoices add up to an estimate.  Used only when it differs by rounding.</param>
    public static SalesTotals Calculate(IReadOnlyList<SalesAmount> lines, decimal taxPercent, decimal? agreedTax = null)
    {
        if (taxPercent is < 0 or > 100 || decimal.Round(taxPercent, 4) != taxPercent)
            throw new LedgerException("The sales tax rate must be between 0 and 100, with at most four decimal places.");
        var cents = new long[lines.Count];
        for (var i = 0; i < lines.Count; i++)
        {
            Check(lines[i].Quantity, "quantity");
            Check(lines[i].Rate, "rate");
            cents[i] = Money.Extend(Money.ToE4(lines[i].Quantity), Money.ToE4(lines[i].Rate));
        }
        // Tax is worked out once on the taxable total, not line by line, so rounding can't add up.
        var taxable = Money.FromCents(cents.Where((_, i) => lines[i].Taxable).Sum());
        var tax = Money.ToCents(decimal.Round(taxable * taxPercent / 100m, 2, MidpointRounding.AwayFromZero));
        if (agreedTax is { } agreed && Math.Abs(Money.ToCents(agreed) - tax) <= 5) tax = Money.ToCents(agreed);
        return new(cents, cents.Sum(), tax);
    }

    private static void Check(decimal value, string what)
    {
        if (Math.Abs(value) > MaxNumber) throw new LedgerException($"That {what} is too large.");
        if (decimal.Round(value, 4) != value) throw new LedgerException($"A {what} can have at most four decimal places.");
    }

    public static SalesStatus InvoiceStatus(bool isVoid, bool sent, DateOnly due, DateOnly today, long total, long balance, bool writtenOff = false) =>
        isVoid ? SalesStatus.Void
        : balance == 0 ? writtenOff ? SalesStatus.WrittenOff : SalesStatus.Paid
        : due < today ? SalesStatus.Overdue
        : balance < total ? SalesStatus.PartlyPaid
        : sent ? SalesStatus.Sent : SalesStatus.NotSent;

    public static SalesStatus CreditStatus(bool isVoid, long total, long left) =>
        isVoid ? SalesStatus.Void : left == 0 ? SalesStatus.Used : left < total ? SalesStatus.PartlyUsed : SalesStatus.Unused;

    [GeneratedRegex(@"\d+$")]
    private static partial Regex TrailingDigits();

    /// <summary>Adds one to the digits at the end, keeping any prefix and leading zeros: INV-009 becomes INV-010.</summary>
    public static string NextNumber(string last)
    {
        var digits = TrailingDigits().Match(last);
        if (!digits.Success) return last + "-1";
        if (digits.Length > 18) return last[..digits.Index] + "1";
        var next = (long.Parse(digits.Value, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture);
        return last[..digits.Index] + next.PadLeft(digits.Length, '0');
    }
}
