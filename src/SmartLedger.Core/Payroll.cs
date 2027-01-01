namespace SmartLedger.Core;

/// <summary>What a payroll provider did on one payday, in cents.  Smart Ledger never works any of this out.</summary>
/// <param name="Officer">Gross wages of shareholders who work in the business.  A corporation's return asks for these separately.</param>
/// <param name="Wages">Gross wages of everyone else.</param>
/// <param name="Withheld">Taxes held back from pay.</param>
/// <param name="OtherHeld">Anything else held back, such as retirement or insurance.</param>
/// <param name="EmployerTaxes">The company's own share of payroll taxes.</param>
/// <param name="Contributions">What the company adds for retirement or insurance.</param>
public readonly record struct PayAmounts(long Officer, long Wages, long Withheld, long OtherHeld, long EmployerTaxes, long Contributions)
{
    public long Gross => Officer + Wages;
    public long TakeHome => Gross - Withheld - OtherHeld;
    /// <summary>What still has to go to the tax agencies and others after people are paid.</summary>
    public long ToPassOn => Withheld + OtherHeld + EmployerTaxes + Contributions;
    public long Cost => Gross + EmployerTaxes + Contributions;

    public void Check(long takeHome)
    {
        if (Officer < 0 || Wages < 0 || Withheld < 0 || OtherHeld < 0 || EmployerTaxes < 0 || Contributions < 0) throw new LedgerException("Enter every amount as a positive number, even the ones taken out of pay.");
        if (Gross == 0) throw new LedgerException("Enter the gross wages, before anything is taken out.");
        if (TakeHome < 0) throw new LedgerException("More is held back than the wages come to.  Check the amounts against your provider's summary.");
        if (takeHome != TakeHome) throw new LedgerException($"The numbers don't agree.  Wages less what's held back come to {Money.Format(TakeHome)}, but you entered take-home pay of {Money.Format(takeHome)}.  That's {Money.Format(Math.Abs(takeHome - TakeHome))} {(takeHome > TakeHome ? "more" : "less")}.");
    }
}
