using System.Text.RegularExpressions;

namespace SmartLedger.Core;

public record EmailText(string Subject, string Body);

/// <summary>What an email is about.  Each kind has its own wording.</summary>
public enum EmailKind { Invoice, CreditMemo, Estimate, Statement }

/// <summary>Email wording with blanks such as {Number} that are filled in for each document.</summary>
public static partial class EmailTemplates
{
    private static readonly string[] Names = ["CustomerName", "ContactName", "CompanyName"];

    public static IReadOnlyList<string> Placeholders(EmailKind kind) => kind switch
    {
        EmailKind.Estimate => [.. Names, "Number", "Date", "ExpirationDate", "Total"],
        EmailKind.Statement => [.. Names, "Date", "Balance"],
        _ => [.. Names, "Number", "Date", "DueDate", "Total", "Balance"],
    };

    public static EmailText Default(EmailKind kind) => kind switch
    {
        EmailKind.Invoice => new("Invoice {Number} from {CompanyName}",
            "Hello {ContactName},\n\nInvoice {Number} is attached.  The amount due is {Balance}, payable by {DueDate}.\n\nThank you for your business.\n\n{CompanyName}"),
        EmailKind.CreditMemo => new("Credit memo {Number} from {CompanyName}",
            "Hello {ContactName},\n\nCredit memo {Number} for {Total} is attached.  It lowers what you owe us.\n\nThank you,\n\n{CompanyName}"),
        EmailKind.Estimate => new("Estimate {Number} from {CompanyName}",
            "Hello {ContactName},\n\nEstimate {Number} for {Total} is attached.  It's good through {ExpirationDate}.\n\nTo go ahead, just reply to this email.  I'm happy to answer any questions.\n\nThank you,\n\n{CompanyName}"),
        EmailKind.Statement => new("Statement from {CompanyName}",
            "Hello {ContactName},\n\nYour statement as of {Date} is attached.  The balance is {Balance}.\n\nIf you've already sent payment, thank you, and please ignore this.\n\n{CompanyName}"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    [GeneratedRegex(@"\{([^{}\r\n]*)\}")]
    private static partial Regex Blank();

    public static void Check(EmailText text, EmailKind kind) => Check(text, Placeholders(kind));

    /// <summary>Catches a misspelled blank now, before a customer sees it.</summary>
    public static void Check(EmailText text, IReadOnlyList<string> placeholders)
    {
        if (string.IsNullOrWhiteSpace(text.Subject)) throw new LedgerException("Enter a subject.");
        if (string.IsNullOrWhiteSpace(text.Body)) throw new LedgerException("Enter a message.");
        var unknown = Blank().Matches(text.Subject + "\n" + text.Body).Select(m => m.Groups[1].Value).FirstOrDefault(n => !placeholders.Contains(n));
        if (unknown is not null) throw new LedgerException($"{{{unknown}}} isn't something Smart Ledger can fill in.  Choose from: {string.Join(", ", placeholders.Select(p => $"{{{p}}}"))}.");
    }

    /// <summary>Fills every blank in one pass, so text that came from a customer's name is never filled in again.</summary>
    public static EmailText Fill(EmailText text, IReadOnlyDictionary<string, string> values)
    {
        string Fill(string s) => Blank().Replace(s, m => values.GetValueOrDefault(m.Groups[1].Value, m.Value));
        return new(Fill(text.Subject), Fill(text.Body));
    }
}
