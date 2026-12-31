namespace SmartLedger.Core;

/// <summary>
/// On the cash basis, income counts when an invoice is paid.  A partial payment is spread across
/// the invoice's lines in proportion to their amounts.
/// </summary>
public static class CashBasis
{
    /// <summary>
    /// Splits one payment across invoice lines.  Shares are worked out from the running total paid,
    /// so that once an invoice is paid in full each line has received exactly its own amount.
    /// </summary>
    /// <param name="lineCents">Invoice line amounts, including any sales tax as its own line.</param>
    /// <param name="paidBefore">Cents already applied to this invoice by earlier payments or credits.</param>
    /// <param name="payment">Cents applied now.</param>
    public static long[] Allocate(IReadOnlyList<long> lineCents, long paidBefore, long payment)
    {
        var total = lineCents.Sum();
        var shares = new long[lineCents.Count];
        if (payment == 0) return shares;
        if (total == 0) throw new LedgerException("A payment can't be applied to an invoice that totals zero.");

        for (var i = 0; i < lineCents.Count; i++)
            shares[i] = Portion(lineCents[i], paidBefore + payment, total) - Portion(lineCents[i], paidBefore, total);

        // Put any rounding difference on the largest line.
        var largest = 0;
        for (var i = 1; i < lineCents.Count; i++)
            if (Math.Abs(lineCents[i]) > Math.Abs(lineCents[largest])) largest = i;
        shares[largest] += payment - shares.Sum();
        return shares;
    }

    private static long Portion(long line, long paid, long total) =>
        (long)Math.Round((decimal)line * paid / total, 0, MidpointRounding.AwayFromZero);
}
