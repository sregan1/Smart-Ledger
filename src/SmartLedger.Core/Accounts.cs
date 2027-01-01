namespace SmartLedger.Core;

public enum AccountType
{
    Bank,
    AccountsReceivable,
    OtherCurrentAsset,
    FixedAsset,
    CreditCard,
    AccountsPayable,
    CurrentLiability,
    LongTermLiability,
    Equity,
    Income,
    CostOfServices,
    Expense,
    OtherIncome,
    OtherExpense,
}

/// <summary>Accounts the software itself relies on.  They can be renamed but not removed.</summary>
public enum SystemRole
{
    None,
    AccountsReceivable,
    UndepositedFunds,
    RetainedEarnings,
    OpeningBalanceEquity,
    SalesTaxPayable,
    UncategorizedIncome,
    UncategorizedExpense,
    /// <summary>Stands in for the bank accounts and cards behind imported history.</summary>
    OldBooks,
}

public enum AccountClass { Asset, Liability, Equity, Income, Expense }

public static class AccountRules
{
    public static AccountClass ClassOf(AccountType type) => type switch
    {
        AccountType.Bank or AccountType.AccountsReceivable or AccountType.OtherCurrentAsset
            or AccountType.FixedAsset => AccountClass.Asset,
        AccountType.CreditCard or AccountType.AccountsPayable or AccountType.CurrentLiability
            or AccountType.LongTermLiability => AccountClass.Liability,
        AccountType.Equity => AccountClass.Equity,
        AccountType.Income or AccountType.OtherIncome => AccountClass.Income,
        _ => AccountClass.Expense,
    };

    /// <summary>True when a debit makes the account's balance go up.</summary>
    public static bool IsDebitNormal(AccountType type) =>
        ClassOf(type) is AccountClass.Asset or AccountClass.Expense;

    public static bool IsProfitAndLoss(AccountType type) =>
        ClassOf(type) is AccountClass.Income or AccountClass.Expense;
}

public record AccountTemplate(string Number, string Name, AccountType Type, string Description, SystemRole Role = SystemRole.None, TaxLine? Tax = null);

/// <summary>Starting charts of accounts for a services-only business.</summary>
public static class ChartOfAccounts
{
    /// <summary>The owners' accounts, and the few costs, that depend on how the business is taxed.  Everything else is the same for all.</summary>
    public static IReadOnlyList<AccountTemplate> For(BusinessKind kind) => kind switch
    {
        BusinessKind.SCorporation => SCorporationServices,
        BusinessKind.SoleProprietor => Change(kind, ["2500", "3000", "3100", "3200", "6000"],
            new("3000", "Owner's Investment", AccountType.Equity, "Your own money that you put into the business."),
            new("3200", "Owner's Draws", AccountType.Equity, "Money you take out for yourself.  It isn't a cost of the business.", Tax: TaxLine.Distributions),
            new("6220", "Car and Truck", AccountType.Expense, "Costs of a car you use for the business.", Tax: TaxLine.CarAndTruck)),
        BusinessKind.Partnership => Change(kind, ["2500", "3000", "3100", "3200", "6000"],
            new("2500", "Loan from Partner", AccountType.LongTermLiability, "Money a partner lent the business that it will pay back.", Tax: TaxLine.OwnerLoans),
            new("3000", "Partner Contributions", AccountType.Equity, "Money partners put into the business.  You can add one of these for each partner."),
            new("3200", "Partner Distributions", AccountType.Equity, "Money paid out to partners from their share.  You can add one of these for each partner.", Tax: TaxLine.Distributions),
            new("6000", "Guaranteed Payments to Partners", AccountType.Expense, "What partners are paid for their work, whether or not there's a profit.", Tax: TaxLine.GuaranteedPayments)),
        BusinessKind.Corporation => Change(kind, ["3200"],
            new("3200", "Dividends Paid", AccountType.Equity, "Profit the company pays out to its shareholders, not as wages.", Tax: TaxLine.Distributions),
            new("8200", "Federal Income Tax", AccountType.OtherExpense, "Income tax the company itself pays.", Tax: TaxLine.IncomeTax)),
        _ => throw new LedgerException("Choose what kind of business it is."),
    };

    private static List<AccountTemplate> Change(BusinessKind kind, string[] without, params AccountTemplate[] with)
    {
        var form = TaxForm.For(kind);
        // Schedule C has lines of its own for costs the other forms put together.
        TaxLine? Line(AccountTemplate t) => kind != BusinessKind.SoleProprietor ? (t.Tax is { } tax && form.Of(tax) is null ? TaxLine.OtherDeductions : t.Tax) : t.Number switch
        {
            "5000" => TaxLine.ContractLabor, "5100" or "6200" => TaxLine.Travel, "6140" => TaxLine.Insurance, "6150" => TaxLine.LegalFees, "6170" => TaxLine.OfficeExpense, "6190" => TaxLine.Utilities, _ => t.Tax,
        };
        return [.. SCorporationServices.Where(t => !without.Contains(t.Number)).Select(t => t with { Tax = Line(t) }).Concat(with).OrderBy(t => t.Number, StringComparer.Ordinal)];
    }

    public static readonly IReadOnlyList<AccountTemplate> SCorporationServices =
    [
        new("1000", "Checking", AccountType.Bank, "Your main business bank account."),
        new("1010", "Savings", AccountType.Bank, "Money set aside in a business savings account."),
        new("1100", "Accounts Receivable", AccountType.AccountsReceivable, "Money customers owe you.", SystemRole.AccountsReceivable),
        new("1200", "Undeposited Funds", AccountType.OtherCurrentAsset, "Checks you have received but not yet taken to the bank.", SystemRole.UndepositedFunds),
        new("1500", "Furniture and Equipment", AccountType.FixedAsset, "Larger purchases that last more than a year, such as computers."),
        new("1510", "Accumulated Depreciation", AccountType.FixedAsset, "The part of your equipment's cost already written off.  Your accountant usually records this."),
        new("2000", "Credit Card", AccountType.CreditCard, "What you owe on your business credit card."),
        new("2100", "Accounts Payable", AccountType.AccountsPayable, "Bills you owe vendors."),
        new("2200", "Sales Tax Payable", AccountType.CurrentLiability, "Sales tax collected that you still owe the state.", SystemRole.SalesTaxPayable),
        new("2300", "Payroll Liabilities", AccountType.CurrentLiability, "Payroll taxes and withholdings not yet paid."),
        new("2500", "Loan from Shareholder", AccountType.LongTermLiability, "Money you lent the business that it will pay back.", Tax: TaxLine.OwnerLoans),
        new("3000", "Common Stock", AccountType.Equity, "What was paid in for the company's shares."),
        new("3100", "Additional Paid-In Capital", AccountType.Equity, "Money you invested beyond the stock amount."),
        new("3200", "Shareholder Distributions", AccountType.Equity, "Money the company pays you as an owner, not as wages.", Tax: TaxLine.Distributions),
        new("3800", "Retained Earnings", AccountType.Equity, "Profit from earlier years that stayed in the business.", SystemRole.RetainedEarnings),
        new("3900", "Opening Balance Equity", AccountType.Equity, "Used only while entering starting balances.  It should end up at zero.", SystemRole.OpeningBalanceEquity),
        new("4000", "Consulting Income", AccountType.Income, "Fees for your services.", Tax: TaxLine.GrossReceipts),
        new("4100", "Reimbursed Expense Income", AccountType.Income, "Costs you billed back to customers.", Tax: TaxLine.GrossReceipts),
        new("4900", "Uncategorized Income", AccountType.Income, "Income that still needs a category.", SystemRole.UncategorizedIncome),
        new("5000", "Subcontractors", AccountType.CostOfServices, "People you pay to do client work.", Tax: TaxLine.OtherDeductions),
        new("5100", "Billable Travel", AccountType.CostOfServices, "Travel for client work.", Tax: TaxLine.OtherDeductions),
        new("6000", "Officer Compensation", AccountType.Expense, "Wages paid to you as an officer of the company.", Tax: TaxLine.OfficerPay),
        new("6010", "Salaries and Wages", AccountType.Expense, "Wages paid to other employees.", Tax: TaxLine.Wages),
        new("6020", "Payroll Taxes", AccountType.Expense, "The company's share of payroll taxes.", Tax: TaxLine.Taxes),
        new("6030", "Employee Benefits", AccountType.Expense, "Health insurance, retirement contributions, and similar.", Tax: TaxLine.Benefits),
        new("6100", "Advertising and Marketing", AccountType.Expense, "Ads, sponsorships, and marketing materials.", Tax: TaxLine.Advertising),
        new("6110", "Bank and Processing Fees", AccountType.Expense, "Bank charges and payment processing fees.", Tax: TaxLine.OtherDeductions),
        new("6120", "Computer and Software", AccountType.Expense, "Software subscriptions and small hardware.", Tax: TaxLine.OtherDeductions),
        new("6130", "Dues and Subscriptions", AccountType.Expense, "Professional memberships and publications.", Tax: TaxLine.OtherDeductions),
        new("6140", "Insurance", AccountType.Expense, "Business insurance premiums.", Tax: TaxLine.OtherDeductions),
        new("6150", "Legal and Professional Fees", AccountType.Expense, "Accountant, attorney, and similar.", Tax: TaxLine.OtherDeductions),
        new("6160", "Meals", AccountType.Expense, "Business meals.  Ask your accountant what is deductible.", Tax: TaxLine.Meals),
        new("6170", "Office Supplies", AccountType.Expense, "Everyday supplies.", Tax: TaxLine.OtherDeductions),
        new("6180", "Rent", AccountType.Expense, "Office or coworking space.", Tax: TaxLine.Rents),
        new("6190", "Telephone and Internet", AccountType.Expense, "Phone and internet service.", Tax: TaxLine.OtherDeductions),
        new("6200", "Travel", AccountType.Expense, "Travel that isn't billed to a customer.", Tax: TaxLine.OtherDeductions),
        new("6210", "Taxes and Licenses", AccountType.Expense, "Business licenses and state fees.", Tax: TaxLine.Taxes),
        new("6900", "Uncategorized Expense", AccountType.Expense, "Spending that still needs a category.", SystemRole.UncategorizedExpense),
        new("7000", "Interest Income", AccountType.OtherIncome, "Interest the bank pays you.", Tax: TaxLine.InterestIncome),
        new("7100", "Gain or Loss on Equipment", AccountType.OtherIncome, "What you got for equipment you sold, compared with what was left on your books.", Tax: TaxLine.EquipmentSales),
        new("8000", "Interest Expense", AccountType.OtherExpense, "Interest you pay on loans and cards.", Tax: TaxLine.Interest),
        new("8100", "Depreciation", AccountType.OtherExpense, "This year's write-off of equipment.", Tax: TaxLine.Depreciation),
    ];
}
