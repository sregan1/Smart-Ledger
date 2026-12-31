namespace SmartLedger.Core;

/// <summary>Where an account's amount goes on Form 1120-S.  Kept by name, because line numbers move between years.</summary>
public enum TaxLine
{
    GrossReceipts, Returns, CostOfGoods, EquipmentSales, OtherIncome,
    OfficerPay, Wages, Repairs, BadDebts, Rents, Taxes, Interest, Depreciation, Advertising, Retirement, Benefits, OtherDeductions, Meals,
    InterestIncome, TaxExemptInterest, Contributions, NotDeductible,
    Distributions, OwnerLoans,
}

public enum TaxPart
{
    /// <summary>Adds to income.</summary>
    Income,
    /// <summary>Comes off sales before total income.</summary>
    LessIncome,
    Deduction,
    /// <summary>Income passed to the owners on its own line of Schedule K.</summary>
    OwnerIncome,
    /// <summary>A cost passed to the owners on its own line of Schedule K.</summary>
    OwnerCost,
    /// <summary>Between the company and its owners, so it isn't income or a deduction.</summary>
    Owners,
}

/// <param name="Number">The line on the form.  Lines that start with K are on Schedule K.</param>
/// <param name="Name">The form's own wording, or close to it.</param>
/// <param name="Plain">What belongs there.</param>
public record TaxLineInfo(TaxLine Line, string Number, string Name, TaxPart Part, string Plain);

/// <summary>Form 1120-S as an S corporation files it.  Checked against the form the IRS published for <see cref="FormYear"/>.</summary>
public static class TaxForm
{
    public const int FormYear = 2026;

    public static readonly IReadOnlyList<TaxLineInfo> Lines =
    [
        new(TaxLine.GrossReceipts, "1a", "Gross receipts or sales", TaxPart.Income, "What customers pay you, including costs you bill back to them."),
        new(TaxLine.Returns, "1b", "Returns and allowances", TaxPart.LessIncome, "Money given back to customers, if you keep it apart from your sales."),
        new(TaxLine.CostOfGoods, "2", "Cost of goods sold", TaxPart.LessIncome, "For businesses that make or sell goods.  It needs Form 1125-A."),
        new(TaxLine.EquipmentSales, "4", "Net gain (loss) from Form 4797", TaxPart.Income, "A gain or loss from selling business equipment."),
        new(TaxLine.OtherIncome, "5", "Other income (loss)", TaxPart.Income, "Business income that isn't from customers, such as a refund of a cost from an earlier year."),
        new(TaxLine.OfficerPay, "7", "Compensation of officers", TaxPart.Deduction, "Wages paid to you and any other officer."),
        new(TaxLine.Wages, "8", "Salaries and wages", TaxPart.Deduction, "Wages paid to everyone else."),
        new(TaxLine.Repairs, "9", "Repairs and maintenance", TaxPart.Deduction, "Keeping equipment and space in working order."),
        new(TaxLine.BadDebts, "10", "Bad debts", TaxPart.Deduction, "Invoices you gave up on.  On the cash basis there usually aren't any, because that income was never counted."),
        new(TaxLine.Rents, "11", "Rents", TaxPart.Deduction, "Office, coworking, and equipment rent."),
        new(TaxLine.Taxes, "12", "Taxes and licenses", TaxPart.Deduction, "The company's share of payroll taxes, state fees, and licenses."),
        new(TaxLine.Interest, "13", "Interest", TaxPart.Deduction, "Interest paid on business loans and cards."),
        new(TaxLine.Depreciation, "14", "Depreciation", TaxPart.Deduction, "The write-off of equipment.  The return can use a different amount than your books, so your accountant will check it."),
        new(TaxLine.Advertising, "16", "Advertising", TaxPart.Deduction, "Ads, sponsorships, and marketing."),
        new(TaxLine.Retirement, "17", "Pension, profit-sharing, etc., plans", TaxPart.Deduction, "What the company puts into retirement plans."),
        new(TaxLine.Benefits, "18", "Employee benefit programs", TaxPart.Deduction, "Health insurance and similar benefits for employees.  Coverage for owners is handled differently, so ask your accountant."),
        new(TaxLine.OtherDeductions, "20", "Other deductions", TaxPart.Deduction, "Every other business cost.  The return includes a list of them, by type."),
        new(TaxLine.Meals, "20", "Business meals", TaxPart.Deduction, "Usually only half can be deducted.  Half goes with other deductions, and half goes on Schedule K, line 16c."),
        new(TaxLine.InterestIncome, "K 4", "Interest income", TaxPart.OwnerIncome, "Interest the bank pays you."),
        new(TaxLine.TaxExemptInterest, "K 16a", "Tax-exempt interest income", TaxPart.OwnerIncome, "Interest that isn't taxed, such as from city bonds."),
        new(TaxLine.Contributions, "K 12a", "Cash charitable contributions", TaxPart.OwnerCost, "Donations.  Owners deduct these on their own returns."),
        new(TaxLine.NotDeductible, "K 16c", "Nondeductible expenses", TaxPart.OwnerCost, "Costs the tax rules don't allow, such as penalties and entertainment."),
        new(TaxLine.Distributions, "K 16d", "Distributions", TaxPart.Owners, "Money paid to owners that isn't wages."),
        new(TaxLine.OwnerLoans, "K 16e", "Loans from shareholders", TaxPart.Owners, "Money owners lent the company.  What it pays back goes on this line."),
    ];

    private static readonly Dictionary<TaxLine, TaxLineInfo> ByLine = Lines.ToDictionary(l => l.Line);
    public static TaxLineInfo Of(TaxLine line) => ByLine[line];

    /// <summary>Income and costs go on the return itself.  The owners' lines are for what they put in and take out.</summary>
    public static bool Fits(TaxLine line, AccountType type) => Of(line).Part == TaxPart.Owners
        ? type is AccountType.Equity or AccountType.CurrentLiability or AccountType.LongTermLiability
        : AccountRules.IsProfitAndLoss(type);

    /// <summary>The half of meals that can be deducted.  An odd cent goes to this half, so the two always add up.</summary>
    public static long DeductibleMeals(long cents) => cents - (cents / 2);
}
