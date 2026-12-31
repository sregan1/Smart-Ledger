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
public record EmailInfo(int Id, DateTime At, string User, string To, string Cc, string Subject, string Body, EmailStatus Status, string Error, bool Outdated);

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

        MapTemplate(api, "invoice", TransactionType.Invoice);
        MapTemplate(api, "credit-memo", TransactionType.CreditMemo);
    }

    private static void MapTemplate(RouteGroupBuilder api, string name, TransactionType type)
    {
        api.MapGet($"/email/templates/{name}", async (LedgerDb db) =>
        {
            var own = await db.EmailTemplates.AsNoTracking().SingleOrDefaultAsync(t => t.Type == type);
            var text = own is null ? EmailTemplates.Default(type) : new(own.Subject, own.Body);
            return new EmailTemplateInfo(text.Subject, text.Body, own is null, EmailTemplates.Placeholders);
        });
        api.MapPut($"/email/templates/{name}", async (EmailTemplateUpdate input, LedgerDb db, ClaimsPrincipal user) =>
        {
            var text = new EmailText(input.Subject.Trim(), input.Body.Trim());
            EmailTemplates.Check(text);
            var own = await db.EmailTemplates.SingleOrDefaultAsync(t => t.Type == type);
            if (own is null) db.EmailTemplates.Add(own = new EmailTemplate { Type = type });
            (own.Subject, own.Body) = (text.Subject, text.Body);
            await LogAsync(db, user, "Changed", $"Email wording for {Name(type)}s changed");
            return TypedResults.NoContent();
        });
        api.MapDelete($"/email/templates/{name}", async (LedgerDb db, ClaimsPrincipal user) =>
        {
            db.EmailTemplates.RemoveRange(db.EmailTemplates.Where(t => t.Type == type));
            await LogAsync(db, user, "Changed", $"Email wording for {Name(type)}s set back to the standard");
            return TypedResults.NoContent();
        });
    }

    /// <summary>Adds emailing to /api/invoices and /api/credit-memos.</summary>
    public static void MapDocumentEmail(RouteGroupBuilder group, TransactionType type)
    {
        group.MapGet("/{id:int}/email", async (int id, LedgerDb db, EmailSender sender, EmailSecrets secrets) =>
        {
            var sale = await SalesApi.DocumentAsync(db, type, id);
            var company = await db.Company.AsNoTracking().SingleAsync();
            var own = await db.EmailTemplates.AsNoTracking().SingleOrDefaultAsync(t => t.Type == type);
            var applied = await db.Applications.Where(a => a.InvoiceId == id || a.SourceId == id).SumAsync(a => a.Cents);
            var text = EmailTemplates.Fill(own is null ? EmailTemplates.Default(type) : new(own.Subject, own.Body), new Dictionary<string, string>
            {
                ["CustomerName"] = sale.Customer.CompanyName is { Length: > 0 } name ? name : sale.Customer.Name,
                ["ContactName"] = sale.Customer.ContactName is { Length: > 0 } contact ? contact : sale.Customer.Name,
                ["CompanyName"] = company.Name, ["Number"] = sale.Transaction.Number,
                ["Date"] = Long(sale.Transaction.Date), ["DueDate"] = Long(sale.DueDate),
                ["Total"] = Money.Format(sale.TotalCents), ["Balance"] = Money.Format(sale.TotalCents - applied),
            });
            var settings = await sender.SettingsAsync();
            return new EmailDraft(IsReady(settings, secrets), settings.FromAddress, sale.Customer.Email, text.Subject, text.Body, SalesApi.FileName(sale));
        });

        group.MapGet("/{id:int}/emails", async (int id, LedgerDb db) =>
        {
            var version = (await SalesApi.DocumentAsync(db, type, id)).Transaction.Version;
            var rows = await db.Emails.AsNoTracking().Where(e => e.TransactionId == id).OrderByDescending(e => e.Id).ToListAsync();
            // Still "sending" minutes later means the program stopped partway through.
            return rows.Select(e => new EmailInfo(e.Id, e.At, e.User, e.To, e.Cc, e.Subject, e.Body,
                e.Status == EmailStatus.Sending && e.At < DateTime.UtcNow.AddMinutes(-5) ? EmailStatus.Unclear : e.Status, e.Error, e.DocumentVersion != version));
        });

        group.MapPost("/{id:int}/email", async (int id, EmailRequest input, LedgerDb db, EmailSender sender, SalesService sales, ClaimsPrincipal user) =>
        {
            var sale = await SalesApi.DocumentAsync(db, type, id);
            if (sale.Transaction.IsVoid) throw new LedgerException($"This {Name(type)} is void, so it can't be emailed.");
            var message = await sender.ComposeAsync(new(input.To, input.Cc, input.Subject, input.Body, new(SalesApi.FileName(sale), await SalesApi.PdfAsync(db, sale))));

            // Written down first, so there is a trace even if the power goes out halfway.
            var record = new EmailRecord
            {
                TransactionId = id, DocumentVersion = sale.Transaction.Version, At = DateTime.UtcNow, User = Name(user),
                To = string.Join(", ", message.To.Mailboxes.Select(m => m.Address)), Cc = string.Join(", ", message.Cc.Mailboxes.Select(m => m.Address)),
                Subject = message.Subject ?? "", Body = input.Body.Trim(), Status = EmailStatus.Sending,
            };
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
            db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = Name(user), Action = "Emailed", EntityType = type.ToString(), EntityId = id, Summary = $"{SalesApi.FileName(sale)} emailed to {record.To}" });
            await db.SaveChangesAsync();
            if (type == TransactionType.Invoice && sale.SentAt is null) await sales.MarkSentAsync(id, true, Name(user));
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

    private static string Long(DateOnly date) => date.ToString("MMMM d, yyyy");
    private static string Name(TransactionType type) => type == TransactionType.Invoice ? "invoice" : "credit memo";
    private static string Name(ClaimsPrincipal user) => user.Identity?.Name ?? "unknown";

    private static async Task LogAsync(LedgerDb db, ClaimsPrincipal user, string action, string summary)
    {
        db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = Name(user), Action = action, EntityType = "Email", Summary = summary });
        await db.SaveChangesAsync();
    }
}
