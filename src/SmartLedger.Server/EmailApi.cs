using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

/// <param name="Ready">False when a password or sign-in is missing, such as after moving to another computer.</param>
public record EmailSetupInfo(EmailMethod Method, bool Ready, string FromName, string FromAddress, bool CopyToSelf, string SmtpHost, int SmtpPort, string SmtpUser, bool HasPassword,
    string MicrosoftTenant, string MicrosoftClientId, string RedirectUri);
/// <param name="Password">Leave out to keep the saved one.</param>
public record SmtpUpdate(string FromName, string FromAddress, bool CopyToSelf, string Host, int Port, string User, string? Password = null);
public record MicrosoftUpdate(string FromName, string Tenant, string ClientId);
public record MicrosoftStart(string Url);
public record MicrosoftFinish(string Code, string State);
public record TestEmail(string To);
public record EmailTemplateInfo(string Subject, string Body, bool IsStandard, IReadOnlyList<string> Placeholders);
public record EmailTemplateUpdate(string Subject, string Body);
public record EmailDraft(bool Ready, string From, string To, string Subject, string Body, string AttachmentName);
public record EmailRequest(string To, string Cc, string Subject, string Body);
/// <param name="Outdated">The document was changed after this was sent.</param>
public record EmailInfo(int Id, DateTime At, string User, string To, string Cc, string Subject, string Body, EmailStatus Status, string Error, bool Outdated, bool IsReminder);

public static partial class EmailApi
{
    [GeneratedRegex(@"^([a-zA-Z0-9]([a-zA-Z0-9-]*[a-zA-Z0-9])?\.)+[a-zA-Z]{2,}$")]
    private static partial Regex Domain();

    public static void MapEmail(this RouteGroupBuilder api)
    {
        api.MapGet("/email", async (EmailSender sender, EmailSecrets secrets, MicrosoftMail microsoft) => Info(await sender.SettingsAsync(), secrets, microsoft));

        api.MapPut("/email/smtp", async (SmtpUpdate input, AppDb app, LedgerDb db, EmailSecrets secrets, ClaimsPrincipal user) =>
        {
            var s = await EditAsync(app);
            var from = EmailSender.ParseAddresses(input.FromAddress);
            if (from.Count != 1) throw new LedgerException("Enter one email address to send from.");
            var (host, userName) = (input.Host.Trim(), input.User.Trim());
            if (Uri.CheckHostName(host) == UriHostNameType.Unknown) throw new LedgerException("Enter the mail server's name, such as smtp.example.com.");
            if (input.Port is < 1 or > 65535) throw new LedgerException("The port must be between 1 and 65535.  It's usually 587.");
            var password = string.IsNullOrEmpty(input.Password) ? null : input.Password;
            // A saved password is only ever sent to the server it was entered for.
            var sameServer = string.Equals(s.SmtpHost, host, StringComparison.OrdinalIgnoreCase) && s.SmtpPort == input.Port && s.SmtpUser == userName;
            if (userName != "" && password is null && !(sameServer && secrets.Reveal(s.ProtectedPassword) is not null)) throw new LedgerException("Enter the password for this mail server.");
            s.ProtectedPassword = userName == "" ? null : password is null ? s.ProtectedPassword : secrets.Protect(password);
            (s.FromName, s.FromAddress, s.CopyToSelf) = (input.FromName.Trim(), from[0].Address, input.CopyToSelf);
            (s.SmtpHost, s.SmtpPort, s.SmtpUser, s.Method, s.ProtectedRefreshToken) = (host, input.Port, userName, EmailMethod.Smtp, null);
            await app.SaveChangesAsync();
            await LogAsync(db, user, "Changed", $"Email set to send from {s.FromAddress} through {host}");
            return TypedResults.NoContent();
        });

        api.MapPut("/email/microsoft", async (MicrosoftUpdate input, AppDb app) =>
        {
            var (tenant, client) = (input.Tenant.Trim(), input.ClientId.Trim());
            if (!Guid.TryParse(client, out _)) throw new LedgerException("The application (client) ID should look like 00000000-0000-0000-0000-000000000000.");
            if (!Guid.TryParse(tenant, out _) && !Domain().IsMatch(tenant)) throw new LedgerException("The directory (tenant) ID should look like 00000000-0000-0000-0000-000000000000.");
            var s = await EditAsync(app);
            // A sign-in belongs to the app it was made with.
            if (s.MicrosoftTenant != tenant || s.MicrosoftClientId != client) s.ProtectedRefreshToken = null;
            (s.FromName, s.MicrosoftTenant, s.MicrosoftClientId) = (input.FromName.Trim(), tenant, client);
            await app.SaveChangesAsync();
            return TypedResults.NoContent();
        });
        api.MapPost("/email/microsoft/start", async (EmailSender sender, MicrosoftMail microsoft, ClaimsPrincipal user) =>
            new MicrosoftStart(microsoft.StartSignIn(await sender.SettingsAsync(), Name(user))));
        api.MapPost("/email/microsoft/finish", async (MicrosoftFinish input, AppDb app, LedgerDb db, MicrosoftMail microsoft, ClaimsPrincipal user) =>
        {
            var s = await EditAsync(app);
            await microsoft.FinishSignInAsync(s, input.Code, input.State, Name(user));
            s.ProtectedPassword = null;
            await app.SaveChangesAsync();
            await LogAsync(db, user, "Changed", $"Email set to send from {s.FromAddress} through Microsoft 365");
            return TypedResults.NoContent();
        });

        api.MapDelete("/email", async (AppDb app, LedgerDb db, ClaimsPrincipal user) =>
        {
            var s = await EditAsync(app);
            (s.Method, s.ProtectedPassword, s.ProtectedRefreshToken) = (EmailMethod.None, null, null);
            await app.SaveChangesAsync();
            await LogAsync(db, user, "Changed", "Email turned off");
            return TypedResults.NoContent();
        });

        api.MapPost("/email/test", async (TestEmail input, EmailSender sender) =>
        {
            await sender.SendAsync(await sender.ComposeAsync(new(input.To, "", "Test from Smart Ledger", "This is a test.  If you can read it, Smart Ledger can send email.")));
            return TypedResults.NoContent();
        });

        MapTemplate(api, "invoice", EmailKind.Invoice);
        MapTemplate(api, "sales-receipt", EmailKind.SalesReceipt);
        MapTemplate(api, "credit-memo", EmailKind.CreditMemo);
        MapTemplate(api, "estimate", EmailKind.Estimate);
        MapTemplate(api, "statement", EmailKind.Statement);
        MapTemplate(api, "accountant", EmailKind.Accountant);
        MapTemplate(api, "reports", EmailKind.Reports);
    }

    private static void MapTemplate(RouteGroupBuilder api, string name, EmailKind kind)
    {
        api.MapGet($"/email/templates/{name}", async (LedgerDb db) =>
        {
            var text = await WordingAsync(db, kind);
            return new EmailTemplateInfo(text.Subject, text.Body, !await db.EmailTemplates.AnyAsync(t => t.Kind == kind), EmailTemplates.Placeholders(kind));
        });
        api.MapPut($"/email/templates/{name}", async (EmailTemplateUpdate input, LedgerDb db, ClaimsPrincipal user) =>
        {
            var text = new EmailText(input.Subject.Trim(), input.Body.Trim());
            EmailTemplates.Check(text, kind);
            var own = await db.EmailTemplates.SingleOrDefaultAsync(t => t.Kind == kind);
            if (own is null) db.EmailTemplates.Add(own = new EmailTemplate { Kind = kind });
            (own.Subject, own.Body) = (text.Subject, text.Body);
            await LogAsync(db, user, "Changed", $"Email wording for {NameOf(kind)}s changed");
            return TypedResults.NoContent();
        });
        api.MapDelete($"/email/templates/{name}", async (LedgerDb db, ClaimsPrincipal user) =>
        {
            db.EmailTemplates.RemoveRange(db.EmailTemplates.Where(t => t.Kind == kind));
            await LogAsync(db, user, "Changed", $"Email wording for {NameOf(kind)}s set back to the standard");
            return TypedResults.NoContent();
        });
    }

    /// <summary>Your own wording for a kind of email, or the standard one.</summary>
    internal static async Task<EmailText> WordingAsync(LedgerDb db, EmailKind kind) =>
        await db.EmailTemplates.AsNoTracking().SingleOrDefaultAsync(t => t.Kind == kind) is { } own ? new(own.Subject, own.Body) : EmailTemplates.Default(kind);

    /// <summary>What an email is about, and everything needed to write it.</summary>
    /// <param name="Name">For History, such as "Invoice 1001".</param>
    internal sealed record Subject(string Name, int Version, Customer Customer, string FileName, Dictionary<string, string> Values, Func<Task<byte[]>> File, bool IsVoid = false, bool IsSent = true, EmailKind? Wording = null, string PayUrl = "");

    internal static async Task<Subject> SubjectAsync(LedgerDb db, EmailKind kind, int id)
    {
        if (kind == EmailKind.Estimate)
        {
            var e = await EstimatesApi.DocumentAsync(db, id);
            return new($"Estimate {e.Number}", e.Version, e.Customer, SalesApi.FileName($"Estimate {e.Number}"), await ValuesAsync(db, e.Customer, new()
            {
                ["Number"] = e.Number, ["Date"] = Long(e.Date), ["ExpirationDate"] = Long(e.ExpiresOn), ["Total"] = Money.Format(e.TotalCents),
            }), () => EstimatesApi.PdfAsync(db, e), IsSent: e.SentAt is not null);
        }
        var sale = await SalesApi.DocumentAsync(db, kind == EmailKind.Invoice ? TransactionType.Invoice : TransactionType.CreditMemo, id);
        var applied = await db.Applications.Where(a => a.InvoiceId == id || a.SourceId == id).SumAsync(a => a.Cents);
        return new($"{SalesApi.NameOf(sale)} {sale.Transaction.Number}", sale.Transaction.Version, sale.Customer, SalesApi.FileName(sale), await ValuesAsync(db, sale.Customer, new()
        {
            ["Number"] = sale.Transaction.Number, ["Date"] = Long(sale.Transaction.Date), ["DueDate"] = Long(sale.DueDate),
            ["Total"] = Money.Format(sale.TotalCents), ["Balance"] = Money.Format(sale.TotalCents - applied),
        }), () => SalesApi.PdfAsync(db, sale), sale.Transaction.IsVoid, sale.SentAt is not null, sale.ReceiptPaymentId is null ? null : EmailKind.SalesReceipt,
            SalesApi.PayUrl(sale, await db.Company.Select(c => c.PayLink).SingleAsync(), applied));
    }

    /// <summary>Adds the names every email can use.</summary>
    internal static async Task<Dictionary<string, string>> ValuesAsync(LedgerDb db, Customer customer, Dictionary<string, string> values)
    {
        values["CustomerName"] = customer.CompanyName is { Length: > 0 } name ? name : customer.Name;
        values["ContactName"] = customer.ContactName is { Length: > 0 } contact ? contact : customer.Name;
        values["CompanyName"] = await db.Company.Select(c => c.Name).SingleAsync();
        return values;
    }

    internal static async Task<EmailDraft> DraftAsync(Subject about, EmailText wording, EmailSender sender, EmailSecrets secrets)
    {
        var text = EmailTemplates.Fill(wording, about.Values);
        var settings = await sender.SettingsAsync();
        return new(IsReady(settings, secrets), settings.FromAddress, about.Customer.Email, text.Subject, PayLinks.AddTo(text.Body, about.PayUrl), about.FileName);
    }

    internal static async Task<IEnumerable<EmailInfo>> HistoryAsync(IQueryable<EmailRecord> emails, int? version) =>
        (await emails.AsNoTracking().OrderByDescending(e => e.Id).ToListAsync()).Select(e => new EmailInfo(e.Id, e.At, e.User, e.To, e.Cc, e.Subject, e.Body,
            // Still "sending" minutes later means the program stopped partway through.
            e.Status == EmailStatus.Sending && e.At < DateTime.UtcNow.AddMinutes(-5) ? EmailStatus.Unclear : e.Status, e.Error, version is not null && e.DocumentVersion != version, e.ReminderDays is not null));

    /// <summary>Sends an email with the document attached, and keeps a record of it.</summary>
    /// <param name="record">Already pointing at what the email is about.</param>
    internal static async Task SendAsync(LedgerDb db, EmailSender sender, EmailRecord record, Subject about, EmailRequest input, string user, string historyType, int historyId)
    {
        var message = await sender.ComposeAsync(new(input.To, input.Cc, input.Subject, input.Body, new(about.FileName, await about.File())));
        // Written down first, so there is a trace even if the power goes out halfway.
        (record.DocumentVersion, record.At, record.User, record.Status) = (about.Version, DateTime.UtcNow, user, EmailStatus.Sending);
        (record.To, record.Cc) = (string.Join(", ", message.To.Mailboxes.Select(m => m.Address)), string.Join(", ", message.Cc.Mailboxes.Select(m => m.Address)));
        (record.Subject, record.Body) = (message.Subject ?? "", input.Body.Trim());
        db.Emails.Add(record);
        await db.SaveChangesAsync();
        try { await sender.SendAsync(message); }
        catch (Exception e)
        {
            (record.Status, record.Error) = (e is LedgerException and not EmailUnclearException ? EmailStatus.Failed : EmailStatus.Unclear, e is LedgerException ? e.Message : "Something unexpected went wrong.");
            await db.SaveChangesAsync();
            throw;
        }
        record.Status = EmailStatus.Sent;
        db.Note(user, "Emailed", historyType, historyId, $"{about.FileName} emailed to {record.To}");
        await db.SaveChangesAsync();
    }

    /// <summary>Adds emailing to /api/invoices, /api/credit-memos, and /api/estimates.</summary>
    public static void MapDocumentEmail(RouteGroupBuilder group, EmailKind kind)
    {
        group.MapGet("/{id:int}/email", async (int id, LedgerDb db, EmailSender sender, EmailSecrets secrets) =>
        {
            var about = await SubjectAsync(db, kind, id);
            return await DraftAsync(about, await WordingAsync(db, about.Wording ?? kind), sender, secrets);
        });

        group.MapGet("/{id:int}/emails", async (int id, LedgerDb db) =>
            await HistoryAsync(kind == EmailKind.Estimate ? db.Emails.Where(e => e.EstimateId == id) : db.Emails.Where(e => e.TransactionId == id), (await SubjectAsync(db, kind, id)).Version));

        group.MapPost("/{id:int}/email", async (int id, EmailRequest input, LedgerDb db, EmailSender sender, SalesService sales, EstimateService estimates, ClaimsPrincipal user) =>
        {
            var about = await SubjectAsync(db, kind, id);
            if (about.IsVoid) throw new LedgerException($"This {NameOf(kind)} is void, so it can't be emailed.");
            await SendAsync(db, sender, kind == EmailKind.Estimate ? new() { EstimateId = id } : new() { TransactionId = id }, about, input, Name(user), kind.ToString(), id);
            if (kind == EmailKind.Invoice && !about.IsSent) await sales.MarkSentAsync(id, true, Name(user));
            if (kind == EmailKind.Estimate && !about.IsSent) await estimates.MarkSentAsync(id, true, Name(user));
            return TypedResults.NoContent();
        });
    }

    private static async Task<EmailSettings> EditAsync(AppDb app)
    {
        var s = await app.Email.SingleOrDefaultAsync();
        if (s is null) app.Email.Add(s = new EmailSettings());
        return s;
    }

    private static bool IsReady(EmailSettings s, EmailSecrets secrets) => s.Method switch
    {
        EmailMethod.Smtp => s.SmtpUser == "" || secrets.Reveal(s.ProtectedPassword) is not null,
        EmailMethod.Microsoft => secrets.Reveal(s.ProtectedRefreshToken) is not null,
        _ => false,
    };

    private static EmailSetupInfo Info(EmailSettings s, EmailSecrets secrets, MicrosoftMail microsoft) => new(s.Method, IsReady(s, secrets), s.FromName, s.FromAddress, s.CopyToSelf,
        s.SmtpHost, s.SmtpPort, s.SmtpUser, secrets.Reveal(s.ProtectedPassword) is not null, s.MicrosoftTenant, s.MicrosoftClientId, microsoft.RedirectUri);

    internal static string Long(DateOnly date) => date.ToString("MMMM d, yyyy");
    private static string NameOf(EmailKind kind) => kind switch { EmailKind.CreditMemo => "credit memo", EmailKind.Accountant => "accountant email", EmailKind.Reports => "reports email", EmailKind.SalesReceipt => "sales receipt", _ => kind.ToString().ToLowerInvariant() };
    private static string Name(ClaimsPrincipal user) => user.Identity?.Name ?? "unknown";

    private static async Task LogAsync(LedgerDb db, ClaimsPrincipal user, string action, string summary)
    {
        db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = Name(user), Action = action, EntityType = "Email", Summary = summary });
        await db.SaveChangesAsync();
    }
}
