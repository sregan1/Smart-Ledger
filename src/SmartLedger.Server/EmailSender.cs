using System.Net.Sockets;
using System.Security.Cryptography;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using MimeKit;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

public record EmailAttachment(string Name, byte[] Bytes);
public record OutgoingEmail(string To, string Cc, string Subject, string Body, EmailAttachment? Attachment = null);

/// <summary>The connection was lost while the message was being handed over.</summary>
public class EmailUnclearException() : LedgerException(
    "The connection dropped while sending, so this email may or may not have gone out.  Check your Sent folder, or ask the customer, before sending it again.");

/// <summary>Encrypts passwords and sign-ins before they are stored.</summary>
public class EmailSecrets(IDataProtectionProvider provider)
{
    private readonly IDataProtector protector = provider.CreateProtector("SmartLedger.Email.v1");

    public string Protect(string secret) => protector.Protect(secret);

    /// <summary>Null when there is nothing stored, or when it was encrypted on another computer.</summary>
    public string? Reveal(string? stored)
    {
        if (stored is null) return null;
        try { return protector.Unprotect(stored); }
        catch (CryptographicException) { return null; }
    }
}

/// <summary>Sends one email, by whichever method is set up.</summary>
public class EmailSender(AppDb app, EmailSecrets secrets, MicrosoftMail microsoft)
{
    private const int MaxRecipients = 20;

    public async Task<EmailSettings> SettingsAsync() => await app.Email.SingleOrDefaultAsync() ?? new EmailSettings();

    /// <summary>Checks everything that can be checked before sending.</summary>
    public async Task<MimeMessage> ComposeAsync(OutgoingEmail email)
    {
        var settings = await SettingsAsync();
        if (settings.Method == EmailMethod.None) throw new LedgerException("Email isn't set up yet.  Set it up in Settings first.");
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(settings.FromName, settings.FromAddress));
        message.To.AddRange(ParseAddresses(email.To));
        if (message.To.Count == 0) throw new LedgerException("Enter an email address to send to.");
        message.Cc.AddRange(ParseAddresses(email.Cc));
        if (message.To.Count + message.Cc.Count > MaxRecipients) throw new LedgerException($"Send to {MaxRecipients} people or fewer at a time.");
        // Microsoft keeps its own copy in Sent Items.
        if (settings is { CopyToSelf: true, Method: EmailMethod.Smtp }) message.Bcc.Add(new MailboxAddress(settings.FromName, settings.FromAddress));
        message.Subject = string.Join(' ', email.Subject.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (message.Subject == "") throw new LedgerException("Enter a subject.");
        if (string.IsNullOrWhiteSpace(email.Body)) throw new LedgerException("Enter a message.");
        var body = new BodyBuilder { TextBody = email.Body.Trim() };
        if (email.Attachment is { } file) body.Attachments.Add(file.Name, file.Bytes, new ContentType("application", file.Name.EndsWith(".zip", StringComparison.Ordinal) ? "zip" : "pdf"));
        message.Body = body.ToMessageBody();
        return message;
    }

    public async Task SendAsync(MimeMessage message)
    {
        var settings = await SettingsAsync();
        if (settings.Method == EmailMethod.Microsoft) await microsoft.SendAsync(settings, message);
        else await SendSmtpAsync(settings, message);
    }

    /// <summary>Accepts several addresses, separated by commas or semicolons.</summary>
    public static List<MailboxAddress> ParseAddresses(string text)
    {
        var result = new List<MailboxAddress>();
        foreach (var part in text.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var at = part.LastIndexOf('@');
            if (at < 1 || at == part.Length - 1 || !MailboxAddress.TryParse(part, out var address) || !address.Address.Contains('@') || address.Address.Any(char.IsWhiteSpace))
                throw new LedgerException($"\"{part}\" isn't a complete email address.");
            result.Add(address);
        }
        return result;
    }

    private async Task SendSmtpAsync(EmailSettings settings, MimeMessage message)
    {
        var password = secrets.Reveal(settings.ProtectedPassword);
        if (settings.SmtpUser != "" && password is null) throw new LedgerException("The email password has to be entered again.  Do that in Settings.");
        using var smtp = new SmtpClient { Timeout = 30_000 };
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            await smtp.ConnectAsync(settings.SmtpHost, settings.SmtpPort, SecurityFor(settings.SmtpHost, settings.SmtpPort), limit.Token);
            if (settings.SmtpUser != "") await smtp.AuthenticateAsync(settings.SmtpUser, password!, limit.Token);
        }
        catch (AuthenticationException) { throw new LedgerException("The mail server didn't accept that user name and password.  Many providers need a separate \"app password\" for programs like this one."); }
        catch (SslHandshakeException) { throw new LedgerException($"A secure connection to {settings.SmtpHost} couldn't be made.  Check the server name and port."); }
        catch (NotSupportedException) { throw new LedgerException($"{settings.SmtpHost} doesn't offer a secure connection on port {settings.SmtpPort}, so nothing was sent.  Try port 587 or 465."); }
        catch (Exception e) when (e is SocketException or IOException or OperationCanceledException or TimeoutException or ProtocolException or CommandException)
        {
            throw new LedgerException($"Can't connect to {settings.SmtpHost} on port {settings.SmtpPort}.  Check the server name, the port, and your internet connection.");
        }

        try { await smtp.SendAsync(message, limit.Token); }
        catch (SmtpCommandException e) when (e.ErrorCode == SmtpErrorCode.RecipientNotAccepted) { throw new LedgerException($"The mail server wouldn't accept the address {e.Mailbox?.Address}.  Nothing was sent."); }
        catch (SmtpCommandException e) { throw new LedgerException($"The mail server refused this email, so nothing was sent.  It said: {e.Message}"); }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or TimeoutException or ProtocolException) { throw new EmailUnclearException(); }

        // The message has been accepted.  Trouble saying goodbye doesn't change that.
        try { await smtp.DisconnectAsync(true, limit.Token); } catch (Exception e) when (e is not OutOfMemoryException) { }
    }

    /// <summary>Always encrypted, except to a mail program on this same computer.</summary>
    public static SecureSocketOptions SecurityFor(string host, int port) =>
        host is "localhost" or "127.0.0.1" or "::1" ? SecureSocketOptions.StartTlsWhenAvailable
        : port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
}
