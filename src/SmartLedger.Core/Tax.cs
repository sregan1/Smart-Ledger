using System.Text.RegularExpressions;

namespace SmartLedger.Core;

/// <summary>How the business is taxed, which decides its tax form and what its owners' accounts are called.</summary>
public enum BusinessKind { SCorporation, SoleProprietor, Partnership, Corporation }

/// <summary>Where an account's amount goes on the tax return.  Kept by name, because line numbers differ between forms and move between years.</summary>
public enum TaxLine
{
    GrossReceipts, Returns, CostOfGoods, EquipmentSales, OtherIncome,
    OfficerPay, Wages, Repairs, BadDebts, Rents, Taxes, Interest, Depreciation, Advertising, Retirement, Benefits, OtherDeductions, Meals,
    InterestIncome, TaxExemptInterest, Contributions, NotDeductible,
    Distributions, OwnerLoans,
    // Lines that only some forms have.
    GuaranteedPayments, IncomeTax, CarAndTruck, Commissions, ContractLabor, Insurance, LegalFees, OfficeExpense, EquipmentRent, Supplies, Travel, Utilities,
}

public enum TaxPart
{
    /// <summary>Adds to income.</summary>
    Income,
    /// <summary>Comes off sales before total income.</summary>
    LessIncome,
    Deduction,
    /// <summary>Income that isn't in the form's own total, such as on its own line of Schedule K.</summary>
    OwnerIncome,
    /// <summary>A cost that isn't in the form's own total.</summary>
    OwnerCost,
    /// <summary>Between the company and its owners, so it isn't income or a deduction.</summary>
    Owners,
}

/// <param name="Number">The line on the form.  "K 4" is line 4 of Schedule K.  Words, such as "Schedule A", are another form.  Blank when it goes on no line.</param>
/// <param name="Name">The form's own wording, or close to it.</param>
/// <param name="Plain">What belongs there.</param>
public record TaxLineInfo(TaxLine Line, string Number, string Name, TaxPart Part, string Plain);

/// <param name="Year">The year of the form these lines were checked against.</param>
/// <param name="Income">The form's total of income.</param>
/// <param name="Result">What's left after deductions.</param>
/// <param name="Short">The same, for a sentence.</param>
/// <param name="Apart">What the section for amounts outside that total is called.</param>
/// <param name="ApartIncome">How that income is described where the report agrees with Profit &amp; Loss.</param>
/// <param name="OwnerPay">What owners are paid for their work, or null when the form has no such thing.</param>
/// <param name="Draws">What owners took out.</param>
public record TaxFormInfo(BusinessKind Kind, string Name, string Owner, int Year, IReadOnlyList<TaxLineInfo> Lines, string Income, string Deductions, string Result, string Short, string Apart, string ApartIncome, string ApartCosts,
    string? OwnerPay, string Draws, string LoansRepaid)
{
    public TaxLineInfo? Of(TaxLine line) => Lines.FirstOrDefault(l => l.Line == line);
    /// <summary>The line for the half of meals that can be deducted.</summary>
    public TaxLine MealsHalf => Kind == BusinessKind.SoleProprietor ? TaxLine.Meals : TaxLine.OtherDeductions;

    /// <summary>Income and costs go on the return itself.  The owners' lines are for what they put in and take out.</summary>
    public bool Fits(TaxLine line, AccountType type) => Of(line) is { } info && (info.Part == TaxPart.Owners
        ? type is AccountType.Equity or AccountType.CurrentLiability or AccountType.LongTermLiability
        : AccountRules.IsProfitAndLoss(type));
}

/// <summary>The return each kind of business files.  The line numbers and names come from the forms the IRS published.</summary>
public static partial class TaxForm
{
    private static readonly IReadOnlyList<TaxLineInfo> SCorporation =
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

    private static readonly IReadOnlyList<TaxLineInfo> SoleProprietor =
    [
        new(TaxLine.GrossReceipts, "1", "Gross receipts or sales", TaxPart.Income, "What customers pay you, including costs you bill back to them."),
        new(TaxLine.Returns, "2", "Returns and allowances", TaxPart.LessIncome, "Money given back to customers, if you keep it apart from your sales."),
        new(TaxLine.CostOfGoods, "4", "Cost of goods sold", TaxPart.LessIncome, "For businesses that make or sell goods.  It needs Part III."),
        new(TaxLine.OtherIncome, "6", "Other income", TaxPart.Income, "Business income that isn't from customers, such as a refund of a cost from an earlier year."),
        new(TaxLine.Advertising, "8", "Advertising", TaxPart.Deduction, "Ads, sponsorships, and marketing."),
        new(TaxLine.CarAndTruck, "9", "Car and truck expenses", TaxPart.Deduction, "Gas, repairs, and insurance for a car used in the business, or the yearly rate for each mile.  Use one or the other, not both."),
        new(TaxLine.Commissions, "10", "Commissions and fees", TaxPart.Deduction, "What you pay people for bringing in work."),
        new(TaxLine.ContractLabor, "11", "Contract labor", TaxPart.Deduction, "People who aren't your employees and do work for you.  Many of them need a 1099-NEC."),
        new(TaxLine.Depreciation, "13", "Depreciation and section 179", TaxPart.Deduction, "The write-off of equipment.  The return can use a different amount than your books, so your accountant will check it."),
        new(TaxLine.Benefits, "14", "Employee benefit programs", TaxPart.Deduction, "Health insurance and similar benefits for employees.  Your own coverage goes on your personal return."),
        new(TaxLine.Insurance, "15", "Insurance (other than health)", TaxPart.Deduction, "Liability and other business insurance."),
        new(TaxLine.Interest, "16c", "Interest, other", TaxPart.Deduction, "Interest on business loans and cards.  A mortgage goes on line 16a, and a vehicle loan on line 16b."),
        new(TaxLine.LegalFees, "17", "Legal and professional services", TaxPart.Deduction, "Accountant, attorney, and similar."),
        new(TaxLine.OfficeExpense, "18", "Office expense", TaxPart.Deduction, "Postage, paper, and everyday office costs."),
        new(TaxLine.Retirement, "19", "Pension and profit-sharing plans", TaxPart.Deduction, "What you put into employees' retirement plans.  Your own goes on your personal return."),
        new(TaxLine.EquipmentRent, "20a", "Rent, vehicles and equipment", TaxPart.Deduction, "Rented cars, machines, and equipment."),
        new(TaxLine.Rents, "20b", "Rent, other business property", TaxPart.Deduction, "Office or coworking space."),
        new(TaxLine.Repairs, "21", "Repairs and maintenance", TaxPart.Deduction, "Keeping equipment and space in working order."),
        new(TaxLine.Supplies, "22", "Supplies", TaxPart.Deduction, "Supplies you use up in your work."),
        new(TaxLine.Taxes, "23", "Taxes and licenses", TaxPart.Deduction, "Licenses, state fees, and your share of employees' payroll taxes.  Your own income and self-employment taxes don't go here."),
        new(TaxLine.Travel, "24a", "Travel", TaxPart.Deduction, "Overnight trips for work, apart from meals."),
        new(TaxLine.Meals, "24b", "Deductible meals", TaxPart.Deduction, "Usually only half can be deducted.  Half goes here, and the other half isn't deducted."),
        new(TaxLine.Utilities, "25", "Utilities", TaxPart.Deduction, "Phone, internet, and power for the business."),
        new(TaxLine.Wages, "26", "Wages", TaxPart.Deduction, "Wages paid to employees.  What you take out for yourself isn't wages."),
        new(TaxLine.BadDebts, "27b", "Bad debts", TaxPart.Deduction, "Invoices you gave up on.  On the cash basis there usually aren't any, because that income was never counted."),
        new(TaxLine.OtherDeductions, "27b", "Other expenses", TaxPart.Deduction, "Every other business cost, such as software and bank fees.  Part V has a list of them, by type."),
        new(TaxLine.InterestIncome, "Schedule B", "Interest income", TaxPart.OwnerIncome, "Interest the bank pays you.  It goes on your personal return, not on Schedule C."),
        new(TaxLine.EquipmentSales, "Form 4797", "Gain (loss) on equipment", TaxPart.OwnerIncome, "A gain or loss from selling business equipment."),
        new(TaxLine.TaxExemptInterest, "", "Tax-exempt interest income", TaxPart.OwnerIncome, "Interest that isn't taxed, such as from city bonds."),
        new(TaxLine.Contributions, "Schedule A", "Charitable contributions", TaxPart.OwnerCost, "Donations.  You deduct these on your personal return."),
        new(TaxLine.NotDeductible, "", "Nondeductible expenses", TaxPart.OwnerCost, "Costs the tax rules don't allow, such as penalties and entertainment."),
        new(TaxLine.Distributions, "", "Owner's draws", TaxPart.Owners, "Money you take out for yourself.  It isn't a cost, and you're taxed on the profit whether you take it out or not."),
        new(TaxLine.OwnerLoans, "", "Loans from the owner", TaxPart.Owners, "Money you lent the business and expect back.  Most owners use owner's investment instead."),
    ];

    private static readonly IReadOnlyList<TaxLineInfo> Partnership =
    [
        new(TaxLine.GrossReceipts, "1a", "Gross receipts or sales", TaxPart.Income, "What customers pay you, including costs you bill back to them."),
        new(TaxLine.Returns, "1b", "Returns and allowances", TaxPart.LessIncome, "Money given back to customers, if you keep it apart from your sales."),
        new(TaxLine.CostOfGoods, "2", "Cost of goods sold", TaxPart.LessIncome, "For businesses that make or sell goods.  It needs Form 1125-A."),
        new(TaxLine.EquipmentSales, "6", "Net gain (loss) from Form 4797", TaxPart.Income, "A gain or loss from selling business equipment."),
        new(TaxLine.OtherIncome, "7", "Other income (loss)", TaxPart.Income, "Business income that isn't from customers, such as a refund of a cost from an earlier year."),
        new(TaxLine.Wages, "9", "Salaries and wages (other than to partners)", TaxPart.Deduction, "Wages paid to employees.  Partners aren't paid wages."),
        new(TaxLine.GuaranteedPayments, "10", "Guaranteed payments to partners", TaxPart.Deduction, "What a partner is paid for their work, or for the use of their money, whether or not there's a profit."),
        new(TaxLine.Repairs, "11", "Repairs and maintenance", TaxPart.Deduction, "Keeping equipment and space in working order."),
        new(TaxLine.BadDebts, "12", "Bad debts", TaxPart.Deduction, "Invoices you gave up on.  On the cash basis there usually aren't any, because that income was never counted."),
        new(TaxLine.Rents, "13", "Rent", TaxPart.Deduction, "Office, coworking, and equipment rent."),
        new(TaxLine.Taxes, "14", "Taxes and licenses", TaxPart.Deduction, "Your share of employees' payroll taxes, state fees, and licenses."),
        new(TaxLine.Interest, "15", "Interest", TaxPart.Deduction, "Interest paid on business loans and cards."),
        new(TaxLine.Depreciation, "16a", "Depreciation", TaxPart.Deduction, "The write-off of equipment.  The return can use a different amount than your books, so your accountant will check it."),
        new(TaxLine.Retirement, "18", "Retirement plans, etc.", TaxPart.Deduction, "What you put into employees' retirement plans.  Partners' own plans are handled differently."),
        new(TaxLine.Benefits, "19", "Employee benefit programs", TaxPart.Deduction, "Health insurance and similar benefits for employees.  Coverage for partners is handled differently, so ask your accountant."),
        new(TaxLine.OtherDeductions, "21", "Other deductions", TaxPart.Deduction, "Every other business cost, including advertising.  The return includes a list of them, by type."),
        new(TaxLine.Meals, "21", "Business meals", TaxPart.Deduction, "Usually only half can be deducted.  Half goes with other deductions, and half goes on Schedule K, line 18c."),
        new(TaxLine.InterestIncome, "K 5", "Interest income", TaxPart.OwnerIncome, "Interest the bank pays you."),
        new(TaxLine.TaxExemptInterest, "K 18a", "Tax-exempt interest income", TaxPart.OwnerIncome, "Interest that isn't taxed, such as from city bonds."),
        new(TaxLine.Contributions, "K 13a", "Cash contributions", TaxPart.OwnerCost, "Donations.  Partners deduct these on their own returns."),
        new(TaxLine.NotDeductible, "K 18c", "Nondeductible expenses", TaxPart.OwnerCost, "Costs the tax rules don't allow, such as penalties and entertainment."),
        new(TaxLine.Distributions, "K 19a", "Distributions of cash", TaxPart.Owners, "Money paid out to partners from their share of the business."),
        new(TaxLine.OwnerLoans, "L 19a", "Loans from partners", TaxPart.Owners, "Money partners lent the business."),
    ];

    private static readonly IReadOnlyList<TaxLineInfo> Corporation =
    [
        new(TaxLine.GrossReceipts, "1a", "Gross receipts or sales", TaxPart.Income, "What customers pay you, including costs you bill back to them."),
        new(TaxLine.Returns, "1b", "Returns and allowances", TaxPart.LessIncome, "Money given back to customers, if you keep it apart from your sales."),
        new(TaxLine.CostOfGoods, "2", "Cost of goods sold", TaxPart.LessIncome, "For businesses that make or sell goods.  It needs Form 1125-A."),
        new(TaxLine.InterestIncome, "5", "Interest", TaxPart.Income, "Interest the bank pays you."),
        new(TaxLine.EquipmentSales, "9", "Net gain (loss) from Form 4797", TaxPart.Income, "A gain or loss from selling business equipment."),
        new(TaxLine.OtherIncome, "10", "Other income", TaxPart.Income, "Business income that isn't from customers, such as a refund of a cost from an earlier year."),
        new(TaxLine.OfficerPay, "12", "Compensation of officers", TaxPart.Deduction, "Wages paid to you and any other officer."),
        new(TaxLine.Wages, "13", "Salaries and wages", TaxPart.Deduction, "Wages paid to everyone else."),
        new(TaxLine.Repairs, "14", "Repairs and maintenance", TaxPart.Deduction, "Keeping equipment and space in working order."),
        new(TaxLine.BadDebts, "15", "Bad debts", TaxPart.Deduction, "Invoices you gave up on.  On the cash basis there usually aren't any, because that income was never counted."),
        new(TaxLine.Rents, "16", "Rents", TaxPart.Deduction, "Office, coworking, and equipment rent."),
        new(TaxLine.Taxes, "17", "Taxes and licenses", TaxPart.Deduction, "The company's share of payroll taxes, state taxes and fees, and licenses.  Federal income tax doesn't go here."),
        new(TaxLine.Interest, "18", "Interest", TaxPart.Deduction, "Interest paid on business loans and cards."),
        new(TaxLine.Contributions, "19", "Charitable contributions", TaxPart.Deduction, "Donations.  There are limits on how much can be deducted, which your accountant works out."),
        new(TaxLine.Depreciation, "20", "Depreciation", TaxPart.Deduction, "The write-off of equipment.  The return can use a different amount than your books, so your accountant will check it."),
        new(TaxLine.Advertising, "22", "Advertising", TaxPart.Deduction, "Ads, sponsorships, and marketing."),
        new(TaxLine.Retirement, "23", "Pension, profit-sharing, etc., plans", TaxPart.Deduction, "What the company puts into retirement plans."),
        new(TaxLine.Benefits, "24", "Employee benefit programs", TaxPart.Deduction, "Health insurance and similar benefits for employees."),
        new(TaxLine.OtherDeductions, "26", "Other deductions", TaxPart.Deduction, "Every other business cost.  The return includes a list of them, by type."),
        new(TaxLine.Meals, "26", "Business meals", TaxPart.Deduction, "Usually only half can be deducted.  Half goes with other deductions, and half goes on Schedule M-1, line 5."),
        new(TaxLine.TaxExemptInterest, "M-1 7", "Tax-exempt interest", TaxPart.OwnerIncome, "Interest that isn't taxed, such as from city bonds."),
        new(TaxLine.IncomeTax, "M-1 2", "Federal income tax per books", TaxPart.OwnerCost, "The company's own income tax.  It lowers your profit, and it can't be deducted."),
        new(TaxLine.NotDeductible, "M-1 5", "Expenses not deducted on this return", TaxPart.OwnerCost, "Costs the tax rules don't allow, such as penalties and entertainment."),
        new(TaxLine.Distributions, "M-2 5a", "Distributions, cash", TaxPart.Owners, "Dividends paid to shareholders.  They aren't wages, and the company can't deduct them."),
        new(TaxLine.OwnerLoans, "L 19", "Loans from shareholders", TaxPart.Owners, "Money owners lent the company."),
    ];

    private const string ToOwners = "Passed to the owners on their own lines (Schedule K)", PlusOwners = "Plus income passed to the owners", LessOwners = "Less costs passed to the owners";
    private static readonly IReadOnlyDictionary<BusinessKind, TaxFormInfo> Forms = new TaxFormInfo[]
    {
        new(BusinessKind.SCorporation, "Form 1120-S", "S corporation", 2026, SCorporation, "6   Total income", "21   Total deductions", "22   Ordinary business income (loss)", "Ordinary business income (line 22)", ToOwners, PlusOwners, LessOwners, "Officer wages, from line 7", "K 16d   Distributions to owners", "K 16e   Loans paid back to owners"),
        new(BusinessKind.SoleProprietor, "Schedule C", "sole proprietor", 2026, SoleProprietor, "7   Gross income", "28   Total expenses", "29   Tentative profit (loss)", "Tentative profit (line 29)", "Not on Schedule C", "Plus income that goes elsewhere", "Less costs that go elsewhere, or aren't deducted", null, "Owner's draws", "Loans paid back to you"),
        new(BusinessKind.Partnership, "Form 1065", "partnership", 2026, Partnership, "8   Total income (loss)", "22   Total deductions", "23   Ordinary business income (loss)", "Ordinary business income (line 23)", ToOwners, PlusOwners, LessOwners, "Guaranteed payments, from line 10", "K 19a   Distributions to partners", "Loans paid back to partners"),
        new(BusinessKind.Corporation, "Form 1120", "corporation", 2025, Corporation, "11   Total income", "27   Total deductions", "28   Taxable income before special deductions", "Taxable income (line 28)", "In your books, but not in taxable income (Schedule M-1)", "Plus income that isn't taxed", "Less costs that can't be deducted", "Officer wages, from line 12", "M-2 5a   Dividends to shareholders", "Loans paid back to shareholders"),
    }.ToDictionary(f => f.Kind);
    public static TaxFormInfo For(BusinessKind kind) => Forms[kind];

    /// <summary>The half of meals that can be deducted.  An odd cent goes to this half, so the two always add up.</summary>
    public static long DeductibleMeals(long cents) => cents - (cents / 2);

    /// <summary>
    /// Where an account goes when the business changes to another form.  A line both forms have stays.  Otherwise the
    /// account's name decides, or it joins the other deductions.  Null when it has no place, so that someone chooses.
    /// </summary>
    public static TaxLine? Move(TaxLine? line, string name, AccountType type, BusinessKind to)
    {
        var form = For(to);
        var usual = ChartOfAccounts.For(to).FirstOrDefault(t => t.Type == type && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))?.Tax;
        TaxLine? Fit(TaxLine? other) => other is { } l && form.Fits(l, type) ? l : null;
        if (line is null) return Fit(usual);
        // Everything was "other" on a form with fewer lines, so look again.
        if (line == TaxLine.OtherDeductions) return Fit(usual) ?? Fit(Named(name)) ?? line;
        if (Fit(line) is { } same) return same;
        return Fit(usual) ?? Fit(line switch
        {
            TaxLine.OfficerPay => TaxLine.GuaranteedPayments,
            TaxLine.GuaranteedPayments => TaxLine.OfficerPay,
            TaxLine.EquipmentRent => TaxLine.Rents,
            TaxLine.IncomeTax => TaxLine.NotDeductible,
            _ => For(BusinessKind.SoleProprietor).Of(line.Value)?.Part == TaxPart.Deduction ? TaxLine.OtherDeductions : null,
        });
    }

    private static TaxLine? Named(string name)
    {
        foreach (var (words, line) in new[] { (Ads(), TaxLine.Advertising), (Cars(), TaxLine.CarAndTruck), (Fees(), TaxLine.Commissions), (Contractors(), TaxLine.ContractLabor), (Insured(), TaxLine.Insurance), (Advice(), TaxLine.LegalFees), (Office(), TaxLine.OfficeExpense), (Supply(), TaxLine.Supplies), (Trips(), TaxLine.Travel), (Power(), TaxLine.Utilities) })
            if (words.IsMatch(name)) return line;
        return null;
    }
    [GeneratedRegex(@"advertis|marketing", RegexOptions.IgnoreCase)] private static partial Regex Ads();
    [GeneratedRegex(@"\b(car|truck|vehicle|auto|mileage|gas|fuel)\b", RegexOptions.IgnoreCase)] private static partial Regex Cars();
    [GeneratedRegex(@"\bcommissions?\b", RegexOptions.IgnoreCase)] private static partial Regex Fees();
    [GeneratedRegex(@"contract(or|ors| labor)\b", RegexOptions.IgnoreCase)] private static partial Regex Contractors();
    [GeneratedRegex(@"^(?!.*health).*\binsurance\b", RegexOptions.IgnoreCase)] private static partial Regex Insured();
    [GeneratedRegex(@"\b(legal|professional (fees|services)|accounting|attorney|bookkeep)", RegexOptions.IgnoreCase)] private static partial Regex Advice();
    [GeneratedRegex(@"\boffice\b|postage", RegexOptions.IgnoreCase)] private static partial Regex Office();
    [GeneratedRegex(@"\bsupplies\b", RegexOptions.IgnoreCase)] private static partial Regex Supply();
    [GeneratedRegex(@"\b(travel|airfare|lodging|hotel)", RegexOptions.IgnoreCase)] private static partial Regex Trips();
    [GeneratedRegex(@"\b(utilit|telephone|phone|internet|electric)", RegexOptions.IgnoreCase)] private static partial Regex Power();
}
