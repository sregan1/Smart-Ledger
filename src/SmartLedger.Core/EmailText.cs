using System.Text.RegularExpressions;

namespace SmartLedger.Core;

public record EmailText(string Subject, string Body);

/// <summary>What an email is about.  Each kind has its own wording.</summary>
public enum EmailKind { Invoice, CreditMemo, Estimate, Statement, Reminder, Accountant, SalesReceipt, Reports }

/// <summary>Email wording with blanks such as {Number} that are filled in for each document.</summary>
public static partial class EmailTemplates
{
    private static readonly string[] Names = ["CustomerName", "ContactName", "CompanyName"];

    public static IReadOnlyList<string> Placeholders(EmailKind kind) => kind switch
    {
        EmailKind.Estimate => [.. Names, "Number", "Date", "ExpirationDate", "Total"],
        EmailKind.Statement => [.. Names, "Date", "Balance"],
        EmailKind.Reminder => [.. Names, "Number", "Date", "DueDate", "DaysLate", "Total", "Balance"],
        EmailKind.Accountant => ["CompanyName", "YearEnd"],
        EmailKind.Reports => ["CompanyName", "Reports", "Date"],
        EmailKind.SalesReceipt => [.. Names, "Number", "Date", "Total"],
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
        EmailKind.Accountant => new("{CompanyName}: reports for the year ended {YearEnd}",
            "Hello,\n\nOur reports for the year ended {YearEnd} are attached, each as a PDF and an Excel file.\n\nIf anything needs an adjusting entry, please fill in the workbook named \"Changes to send back\" and return it.  There's a sheet in it for questions too.\n\nThank you,\n\n{CompanyName}"),
        EmailKind.Reports => new("{CompanyName}: {Reports}",
            "Hello,\n\nOur reports are attached, as of {Date}.  Each is a PDF and an Excel file.\n\nThank you,\n\n{CompanyName}"),
        EmailKind.SalesReceipt => new("Receipt {Number} from {CompanyName}",
            "Hello {ContactName},\n\nReceipt {Number} for {Total} is attached.  It's paid in full, so there's nothing more to do.\n\nThank you for your business.\n\n{CompanyName}"),
        EmailKind.Reminder => Reminders[0].Text,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>The standard reminders, friendly at first.</summary>
    public static readonly IReadOnlyList<(int Days, EmailText Text)> Reminders =
    [
        (3, new("Reminder: invoice {Number} was due {DueDate}",
            "Hello {ContactName},\n\nA quick reminder that invoice {Number} was due on {DueDate}.  The balance is {Balance}.  Another copy is attached.\n\nIf you've already paid, thank you, and please ignore this.\n\n{CompanyName}")),
        (14, new("Invoice {Number} is {DaysLate} late",
            "Hello {ContactName},\n\nInvoice {Number} was due on {DueDate} and is now {DaysLate} late.  The balance is {Balance}.  A copy is attached.\n\nCould you tell me when to expect payment?  If something about the invoice needs fixing, just reply.\n\nThank you,\n\n{CompanyName}")),
        (30, new("Overdue: invoice {Number}, {Balance}",
            "Hello {ContactName},\n\nInvoice {Number} for {Balance} is now {DaysLate} late.  It was due on {DueDate}, and a copy is attached.\n\nPlease send payment this week, or call me so we can work something out.\n\nThank you,\n\n{CompanyName}")),
    ];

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
