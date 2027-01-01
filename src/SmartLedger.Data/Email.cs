using SmartLedger.Core;

namespace SmartLedger.Data;

public enum EmailMethod { None, Smtp, Microsoft }

/// <summary>
/// How to send email.  Kept with sign-ins, not in the books, so that a backup never holds a
/// password.  Secrets are encrypted before they get here.
/// </summary>
public class EmailSettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public EmailMethod Method { get; set; }
    public string FromName { get; set; } = "";
    public string FromAddress { get; set; } = "";
    public bool CopyToSelf { get; set; }
    public string SmtpHost { get; set; } = "";
    public int SmtpPort { get; set; } = 587;
    public string SmtpUser { get; set; } = "";
    public string? ProtectedPassword { get; set; }
    public string MicrosoftTenant { get; set; } = "";
    public string MicrosoftClientId { get; set; } = "";
    public string? ProtectedRefreshToken { get; set; }
}

/// <summary>Your own wording.  Without a row, the standard wording is used.</summary>
public class EmailTemplate
{
    public EmailKind Kind { get; set; }
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
}

/// <summary>Unclear means the connection dropped at the last moment, so the email may or may not have gone.</summary>
public enum EmailStatus { Sending, Sent, Failed, Unclear }

/// <summary>A record of each email about a document.</summary>
public class EmailRecord
{
    public int Id { get; set; }
    /// <summary>The invoice or credit memo it was about.  Exactly one of this, the estimate, the customer, the year, and the set of reports is set.</summary>
    public int? TransactionId { get; set; }
    public LedgerTransaction? Transaction { get; set; }
    public int? EstimateId { get; set; }
    public Estimate? Estimate { get; set; }
    /// <summary>For a statement, which covers everything for the customer.</summary>
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    /// <summary>For a year's reports sent to the accountant.</summary>
    public DateOnly? YearEnd { get; set; }
    /// <summary>For a set of saved reports: its name then, because a set can be deleted.</summary>
    public string? ReportSet { get; set; }
    /// <summary>Set when this was a late-payment reminder: which one, in days late.</summary>
    public int? ReminderDays { get; set; }
    /// <summary>Which version of the document was attached.</summary>
    public int DocumentVersion { get; set; }
    public DateTime At { get; set; }
    public string User { get; set; } = "";
    public string To { get; set; } = "";
    public string Cc { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public EmailStatus Status { get; set; }
    public string Error { get; set; } = "";
}
