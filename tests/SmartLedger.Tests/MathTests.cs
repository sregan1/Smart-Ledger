using SmartLedger.Core;

namespace SmartLedger.Tests;

public class MoneyTests
{
    public static TheoryData<string, long> Exact => new() { { "0", 0 }, { "0.01", 1 }, { "0.1", 10 }, { "1000.10", 100010 }, { "-5.25", -525 }, { "999999999999.99", 99999999999999 } };

    [Theory, MemberData(nameof(Exact))]
    public void Converts_to_cents_and_back_exactly(string amount, long cents)
    {
        var value = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(cents, Money.ToCents(value));
        Assert.Equal(value, Money.FromCents(cents));
    }

    [Fact]
    public void Rejects_fractions_of_a_cent_instead_of_rounding() => Assert.Throws<LedgerException>(() => Money.ToCents(1.005m));

    [Fact]
    public void Rejects_amounts_too_large_to_store() => Assert.Throws<LedgerException>(() => Money.ToCents(1_000_000_000_000m));

    [Theory]
    [InlineData(1.5, 133.33, 20000)]   // 199.995 rounds up
    [InlineData(0.25, 150, 3750)]
    [InlineData(7.75, 185.50, 143763)] // 1437.625 rounds up
    [InlineData(-1.5, 133.33, -20000)] // a credit mirrors its charge
    public void Hours_times_rate_rounds_half_a_cent_away_from_zero(double hours, double rate, long cents) =>
        Assert.Equal(cents, Money.Extend(Money.ToE4((decimal)hours), Money.ToE4((decimal)rate)));
}

public class PostingRulesTests
{
    [Fact]
    public void Accepts_a_balanced_entry() => PostingRules.Validate([new(1, 500), new(2, -300), new(3, -200)]);

    [Theory]
    [InlineData(-499)] // too much debit
    [InlineData(-501)] // too much credit
    public void Rejects_one_cent_of_imbalance_either_way(long credit) =>
        Assert.Contains("by $0.01", Assert.Throws<LedgerException>(() => PostingRules.Validate([new(1, 500), new(2, credit)])).Message);

    [Fact]
    public void Rejects_a_single_line() => Assert.Throws<LedgerException>(() => PostingRules.Validate([new(1, 500)]));

    [Fact]
    public void Rejects_a_zero_line() => Assert.Throws<LedgerException>(() => PostingRules.Validate([new(1, 500), new(2, -500), new(3, 0)]));

    // Positive cents is a debit.
    [Theory]
    [InlineData(AccountType.Bank, 100, "up")]
    [InlineData(AccountType.Bank, -100, "down")]
    [InlineData(AccountType.Expense, 100, "up")]
    [InlineData(AccountType.CostOfServices, 100, "up")]
    [InlineData(AccountType.OtherExpense, 100, "up")]
    [InlineData(AccountType.CreditCard, -100, "up")]
    [InlineData(AccountType.CreditCard, 100, "down")]
    [InlineData(AccountType.LongTermLiability, -100, "up")]
    [InlineData(AccountType.Income, -100, "up")]
    [InlineData(AccountType.OtherIncome, -100, "up")]
    [InlineData(AccountType.Equity, 100, "down")]
    public void Explains_the_right_direction(AccountType type, long cents, string direction) =>
        Assert.EndsWith($"goes {direction} $1.00", PostingRules.Explain("X", type, SystemRole.None, cents));

    [Fact]
    public void Starting_accounts_are_complete_and_unique()
    {
        var chart = ChartOfAccounts.SCorporationServices;
        Assert.Equal(chart.Count, chart.Select(a => a.Name.ToLowerInvariant()).Distinct().Count());
        Assert.Equal(chart.Count, chart.Select(a => a.Number).Distinct().Count());
        foreach (var role in Enum.GetValues<SystemRole>().Where(r => r is not (SystemRole.None or SystemRole.OldBooks))) Assert.Single(chart, a => a.Role == role);
    }
}

public class CashBasisTests
{
    [Fact]
    public void Half_payment_gives_each_line_half() => Assert.Equal([30000, 20000], CashBasis.Allocate([60000, 40000], 0, 50000));

    [Fact]
    public void Three_equal_payments_on_uneven_lines_finish_exactly()
    {
        // $100.00 split into thirds, paid $33.33 + $33.33 + $33.34.
        long[] lines = [3333, 3333, 3334];
        var totals = new long[3];
        long paid = 0;
        foreach (var payment in new long[] { 3333, 3333, 3334 })
        {
            var shares = CashBasis.Allocate(lines, paid, payment);
            Assert.Equal(payment, shares.Sum());
            for (var i = 0; i < 3; i++) totals[i] += shares[i];
            paid += payment;
        }
        Assert.Equal(lines, totals);
    }

    [Fact]
    public void A_discount_line_reduces_income_in_proportion() => Assert.Equal([50000, -5000], CashBasis.Allocate([100000, -10000], 0, 45000));

    [Fact]
    public void Rejects_a_payment_on_a_zero_invoice() => Assert.Throws<LedgerException>(() => CashBasis.Allocate([500, -500], 0, 100));

    [Fact]
    public void Random_invoices_paid_in_installments_always_come_out_exact()
    {
        var random = new Random(20270101); // Fixed, so that a failure can be repeated.
        for (var n = 0; n < 20_000; n++)
        {
            var lines = Enumerable.Range(0, random.Next(1, 7)).Select(_ => (long)random.Next(random.Next(5) == 0 ? -500 : 1, 200_000)).ToArray();
            var total = lines.Sum();
            if (total <= 0) continue;
            var received = new long[lines.Length];
            for (long paid = 0; paid < total;)
            {
                var payment = Math.Min(total - paid, random.Next(1, (int)total + 1));
                var shares = CashBasis.Allocate(lines, paid, payment);
                Assert.Equal(payment, shares.Sum());
                for (var i = 0; i < shares.Length; i++) received[i] += shares[i];
                paid += payment;
            }
            Assert.Equal(lines, received);
        }
    }
}
