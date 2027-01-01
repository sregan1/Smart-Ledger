using SmartLedger.Core;

namespace SmartLedger.Data;

public class Account
{
    public int Id { get; set; }
    public string Number { get; set; } = "";
    public string Name { get; set; } = "";
    public AccountType Type { get; set; }
    public SystemRole Role { get; set; }
    public string Description { get; set; } = "";
    /// <summary>Where it goes on the tax return.  Empty means nobody has said yet.</summary>
    public TaxLine? TaxLine { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>What you plan to earn or spend in one category in one month.  It never touches the ledger.</summary>
public class BudgetAmount
{
    public int Id { get; set; }
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    /// <summary>The first day of the month.</summary>
    public DateOnly Month { get; set; }
    public long Cents { get; set; }
}

/// <summary>Header of anything that affects the ledger.  Never deleted, only voided.</summary>
public class LedgerTransaction
{
    public int Id { get; set; }
    public TransactionType Type { get; set; }
    public DateOnly Date { get; set; }
    public string Number { get; set; } = "";
    public string Memo { get; set; } = "";
    public bool IsVoid { get; set; }
    /// <summary>A year-end correction from your accountant, which reports can show on its own.</summary>
    public bool IsAdjusting { get; set; }
    /// <summary>Goes up with every change, so two people can't overwrite each other.</summary>
    public int Version { get; set; } = 1;
    public DateTime CreatedAt { get; set; }
    public List<JournalLine> Lines { get; set; } = [];
}

public class JournalLine
{
    public int Id { get; set; }
    public int TransactionId { get; set; }
    public LedgerTransaction Transaction { get; set; } = null!;
    public int LineNumber { get; set; }
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    /// <summary>Positive is a debit; negative is a credit.</summary>
    public long Cents { get; set; }
    public string Memo { get; set; } = "";
    public int? TagId { get; set; }
    public Tag? Tag { get; set; }
}

public class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string CompanyName { get; set; } = "";
    public string ContactName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public string BillingAddress { get; set; } = "";
    public string Notes { get; set; } = "";
    public int? TermId { get; set; }
    public PaymentTerm? Term { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Your own fields.  See <see cref="OwnValues"/>.</summary>
    public string Own { get; set; } = "";
    /// <summary>Suggest reminders when this customer pays late.</summary>
    public bool SendReminders { get; set; } = true;
}

public class PaymentTerm
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int DueDays { get; set; }
}

/// <summary>Something you sell, used to fill in invoice lines.</summary>
public class Service
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Price per hour or unit, scaled by 10,000.</summary>
    public long RateE4 { get; set; }
    public int IncomeAccountId { get; set; }
    public Account IncomeAccount { get; set; } = null!;
    public bool Taxable { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Permanent history.  Rows are only ever added.</summary>
public class AuditEntry
{
    public int Id { get; set; }
    public DateTime At { get; set; }
    public string User { get; set; } = "";
    public string Action { get; set; } = "";
    public string EntityType { get; set; } = "";
    public int? EntityId { get; set; }
    public string Summary { get; set; } = "";
    public string? BeforeJson { get; set; }
    public string? AfterJson { get; set; }
    /// <summary>Set when a closed period was changed.</summary>
    public string? OverrideReason { get; set; }
}

/// <summary>One row per company file.</summary>
public class CompanySettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Website { get; set; } = "";
    public DateOnly BooksBegin { get; set; }
    public int FiscalYearStartMonth { get; set; } = 1;
    public bool CashBasis { get; set; } = true;
    /// <summary>How it's taxed.  It decides the tax form, and never changes an amount.</summary>
    public BusinessKind Kind { get; set; }
    public DateOnly? ClosingDate { get; set; }
    /// <summary>Where the year's reports go.</summary>
    public string AccountantEmail { get; set; } = "";
    /// <summary>The last fiscal year end whose reports went to the accountant.</summary>
    public DateOnly? YearSentThrough { get; set; }
    /// <summary>The entry that keeps imported history out of the starting balances.</summary>
    public int? HistoryBalanceId { get; set; }
    /// <summary>Charges smaller than this aren't listed as missing a receipt.</summary>
    public long ReceiptLeastCents { get; set; } = 7500;
    public string SalesTaxName { get; set; } = "Sales tax";
    /// <summary>Usual rate for new invoices, as a percent scaled by 10,000.  Zero when you don't charge it.</summary>
    public long SalesTaxPercentE4 { get; set; }
    /// <summary>Billed time is rounded up to this many minutes.  0 bills the exact time.</summary>
    public int TimeRounding { get; set; }
    /// <summary>Starting message for new invoices, such as how to pay.</summary>
    public string InvoiceMessage { get; set; } = "";
    /// <summary>Where customers can pay online.  Shown on invoices and in their emails.</summary>
    public string PayLink { get; set; } = "";
    /// <summary>How documents for customers look.  None of it changes an amount.</summary>
    public DocumentLayout LookLayout { get; set; }
    /// <summary>Such as #047857.  Blank is plain black and gray.</summary>
    public string LookColor { get; set; } = "";
    public bool ShowQuantity { get; set; } = true;
    public bool ShowRate { get; set; } = true;
    public string QuantityName { get; set; } = "Quantity";
    /// <summary>Kept in the database so that a backup is always one complete file.</summary>
    public byte[]? Logo { get; set; }
    public string? LogoContentType { get; set; }
}
