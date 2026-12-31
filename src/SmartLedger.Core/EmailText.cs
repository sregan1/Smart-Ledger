using System.Text.RegularExpressions;

namespace SmartLedger.Core;

public record EmailText(string Subject, string Body);

/// <summary>Email wording with blanks such as {Number} that are filled in for each document.</summary>
public static partial class EmailTemplates
{
    public static readonly IReadOnlyList<string> Placeholders = ["CustomerName", "ContactName", "CompanyName", "Number", "Date", "DueDate", "Total", "Balance"];

    public static EmailText Default(TransactionType type) => type switch
    {
        TransactionType.Invoice => new("Invoice {Number} from {CompanyName}",
            "Hello {ContactName},\n\nInvoice {Number} is attached.  The amount due is {Balance}, payable by {DueDate}.\n\nThank you for your business.\n\n{CompanyName}"),
        TransactionType.CreditMemo => new("Credit memo {Number} from {CompanyName}",
            "Hello {ContactName},\n\nCredit memo {Number} for {Total} is attached.  It lowers what you owe us.\n\nThank you,\n\n{CompanyName}"),
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    [GeneratedRegex(@"\{([^{}\r\n]*)\}")]
    private static partial Regex Blank();

    /// <summary>Catches a misspelled blank now, before a customer sees it.</summary>
    public static void Check(EmailText text)
    {
        if (string.IsNullOrWhiteSpace(text.Subject)) throw new LedgerException("Enter a subject.");
        if (string.IsNullOrWhiteSpace(text.Body)) throw new LedgerException("Enter a message.");
        var unknown = Blank().Matches(text.Subject + "\n" + text.Body).Select(m => m.Groups[1].Value).FirstOrDefault(n => !Placeholders.Contains(n));
        if (unknown is not null) throw new LedgerException($"{{{unknown}}} isn't something Smart Ledger can fill in.  Choose from: {string.Join(", ", Placeholders.Select(p => $"{{{p}}}"))}.");
    }

    /// <summary>Fills every blank in one pass, so text that came from a customer's name is never filled in again.</summary>
    public static EmailText Fill(EmailText text, IReadOnlyDictionary<string, string> values)
    {
        string Fill(string s) => Blank().Replace(s, m => values.GetValueOrDefault(m.Groups[1].Value, m.Value));
        return new(Fill(text.Subject), Fill(text.Body));
    }
}
