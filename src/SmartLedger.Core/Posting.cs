namespace SmartLedger.Core;

public enum TransactionType
{
    Journal,
    Invoice,
    CreditMemo,
    Payment,
    Deposit,
    Expense,
    Transfer,
    OpeningBalance,
    Refund,
    Payroll,
    /// <summary>A year's depreciation.</summary>
    WriteOff,
    /// <summary>Equipment that was sold or thrown away.</summary>
    Disposal,
    /// <summary>A vendor's bill to pay later.</summary>
    Bill,
    VendorCredit,
    BillPayment,
}

/// <summary>One side of a journal entry.  Positive cents is a debit; negative is a credit.</summary>
/// <param name="TagId">Splits income and costs on reports.  It never changes an amount.</param>
public record PostingLine(int AccountId, long Cents, string? Memo = null, int? TagId = null);

/// <summary>The entry falls on or before the closing date and no override was given.</summary>
public class ClosedPeriodException(DateOnly closingDate) : LedgerException(
    $"Your books are closed through {closingDate:MMMM d, yyyy}.  Changing this could alter reports you've already filed or shared.  To continue, give a reason, which is kept in the history.");

/// <summary>Someone else changed the record first.</summary>
public class StaleRecordException() : LedgerException(
    "This was changed since you opened it.  Reload it to see the latest version, then make your change again.");

public class RecordNotFoundException(string what) : LedgerException($"That {what} wasn't found.  It may have been removed.");

public static class PostingRules
{
    public static void Validate(IReadOnlyList<PostingLine> lines)
    {
        if (lines.Count < 2) throw new LedgerException("An entry needs at least two lines: where the money came from and where it went.");
        if (lines.Any(l => l.Cents == 0)) throw new LedgerException("Every line needs an amount other than zero.");
        var difference = lines.Sum(l => l.Cents);
        if (difference != 0)
            throw new LedgerException($"The entry doesn't balance.  Debits and credits differ by {Money.Format(Math.Abs(difference))}.");
    }

    /// <summary>Describes what a line does, in everyday language.</summary>
    public static string Explain(string accountName, AccountType type, SystemRole role, long cents)
    {
        var goesUp = AccountRules.IsDebitNormal(type) ? cents > 0 : cents < 0;
        var direction = goesUp ? "goes up" : "goes down";
        var subject = role switch
        {
            SystemRole.AccountsReceivable => "What customers owe you",
            SystemRole.UndepositedFunds => "Money waiting to be deposited",
            SystemRole.SalesTaxPayable => "The sales tax you owe",
            _ => AccountRules.ClassOf(type) switch
            {
                AccountClass.Income => $"Income in {accountName}",
                AccountClass.Expense => $"Spending in {accountName}",
                AccountClass.Liability => $"What you owe on {accountName}",
                AccountClass.Equity => $"The owners' stake in the business ({accountName})",
                _ => accountName,
            },
        };
        return $"{subject} {direction} {Money.Format(Math.Abs(cents))}";
    }
}
