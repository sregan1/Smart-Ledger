using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using MailKit.Security;
using MimeKit;
using SmartLedger.Core;
using SmartLedger.Data;
using SmartLedger.Server;

namespace SmartLedger.Tests;

/// <summary>A tiny mail server on this computer that keeps what it is sent.</summary>
public sealed class FakeSmtp : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
    public List<string> Commands { get; } = [];
    public List<MimeMessage> Messages { get; } = [];
    public string? RejectRecipient { get; set; }
    public bool HangUpAfterMessage { get; set; }

    public FakeSmtp() { listener.Start(); _ = RunAsync(); }

    private async Task RunAsync()
    {
        try { while (true) { using var client = await listener.AcceptTcpClientAsync(); await TalkAsync(client); } }
        catch (Exception e) when (e is SocketException or ObjectDisposedException or IOException) { }
    }

    private async Task TalkAsync(TcpClient client)
    {
        using var reader = new StreamReader(client.GetStream(), Encoding.Latin1);
        await using var writer = new StreamWriter(client.GetStream(), Encoding.Latin1) { NewLine = "\r\n", AutoFlush = true };
        await writer.WriteLineAsync("220 test");
        while (await reader.ReadLineAsync() is { } line)
        {
            Commands.Add(line);
            var verb = line.Split(' ')[0].ToUpperInvariant();
            if (verb == "EHLO") { await writer.WriteLineAsync("250-test\r\n250 AUTH PLAIN"); continue; }
            if (verb == "AUTH") { await writer.WriteLineAsync(line.EndsWith(Convert.ToBase64String("\0me\0secret"u8), StringComparison.Ordinal) ? "235 ok" : "535 no"); continue; }
            if (verb == "RCPT" && RejectRecipient is not null && line.Contains(RejectRecipient)) { await writer.WriteLineAsync("550 no such person"); continue; }
            if (verb == "QUIT") { await writer.WriteLineAsync("221 bye"); return; }
            if (verb != "DATA") { await writer.WriteLineAsync("250 ok"); continue; }
            await writer.WriteLineAsync("354 go");
            var text = new StringBuilder();
            while (await reader.ReadLineAsync() is { } part && part != ".") text.Append(part.StartsWith('.') ? part[1..] : part).Append("\r\n");
            if (HangUpAfterMessage) return;
            using var raw = new MemoryStream(Encoding.Latin1.GetBytes(text.ToString()));
            Messages.Add(await MimeMessage.LoadAsync(raw));
            await writer.WriteLineAsync("250 kept");
        }
    }

    public void Dispose() => listener.Dispose();
}

/// <summary>Stands in for Microsoft's servers.</summary>
public sealed class FakeMicrosoft : HttpMessageHandler
{
    public List<(string Url, string Body, string? Auth)> Requests { get; } = [];
    public string? TokenError { get; set; }
    public HttpStatusCode SendStatus { get; set; } = HttpStatusCode.Accepted;
    private int issued;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        var url = request.RequestUri!.ToString();
        Requests.Add((url, request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancel), request.Headers.Authorization?.ToString()));
        if (url.Contains("/token"))
            return TokenError is null ? Json(200, new { access_token = "access", refresh_token = $"refresh-{++issued}" }) : Json(400, new { error = TokenError, error_description = "AADSTS1: Nope.\r\nTrace: 1" });
        if (url.Contains("/me?")) return Json(200, new { mail = "me@acme.test", userPrincipalName = "other@acme.test" });
        return SendStatus == HttpStatusCode.Accepted ? new(SendStatus) : Json((int)SendStatus, new { error = new { message = "Mailbox is full." } });
    }

    private static HttpResponseMessage Json(int status, object body) => new((HttpStatusCode)status) { Content = new StringContent(JsonSerializer.Serialize(body)) };
}

public class EmailTests
{
    private const string Client = "11111111-2222-3333-4444-555555555555", Tenant = "66666666-7777-8888-9999-000000000000";

    private static object Smtp(int port, string? password = "secret", string host = "127.0.0.1") =>
        new { fromName = "Acme Consulting", fromAddress = "me@acme.test", copyToSelf = false, host, port, user = "me", password };

    private static async Task<int> InvoiceAsync(ApiClient owner)
    {
        var customer = await owner.PostAsync("/api/customers", new { name = "Globex", companyName = "Globex Corp", contactName = "Pat", email = "pat@globex.test", phone = "", billingAddress = "", notes = "", termId = (int?)null, isActive = true });
        var invoice = await owner.PostAsync("/api/invoices", new
        {
            customerId = customer.GetProperty("id").GetInt32(), number = "", date = "2027-01-05", dueDate = "2027-02-04", termName = "Net 30", billTo = "Globex Corp", message = "", taxPercent = 0m,
            lines = new object[] { new { serviceId = (int?)null, description = "Advice", quantity = 10m, rate = 150.5m, accountId = await owner.AccountAsync("Consulting Income"), taxable = false } },
        });
        return invoice.GetProperty("id").GetInt32();
    }

    private static object Request(string to = "pat@globex.test", string cc = "") => new { to, cc, subject = "Your invoice", body = "Hello.\n.A line that starts with a dot." };

    [Fact]
    public void Blanks_are_filled_once_and_misspelled_ones_are_caught()
    {
        var filled = EmailTemplates.Fill(new("{Number}", "Dear {CustomerName}, {Total}"), new Dictionary<string, string> { ["Number"] = "1001", ["CustomerName"] = "{Total} Inc", ["Total"] = "$5.00" });
        Assert.Equal(new("1001", "Dear {Total} Inc, $5.00"), filled);
        Assert.Contains("{Custmer}", Assert.Throws<LedgerException>(() => EmailTemplates.Check(new("Hi", "Dear {Custmer}"), EmailKind.Invoice)).Message);
        foreach (var kind in Enum.GetValues<EmailKind>()) EmailTemplates.Check(EmailTemplates.Default(kind), kind);
        Assert.Throws<LedgerException>(() => EmailTemplates.Check(new("Hi", "Due {DueDate}"), EmailKind.Estimate));
    }

    [Theory]
    [InlineData("pat")]
    [InlineData("pat@")]
    [InlineData("@globex.test")]
    [InlineData("ok@globex.test, nope")]
    public void Incomplete_addresses_are_refused(string text) => Assert.Throws<LedgerException>(() => EmailSender.ParseAddresses(text));

    [Fact]
    public void Several_addresses_can_be_given() =>
        Assert.Equal(["a@x.test", "b@y.test"], EmailSender.ParseAddresses("a@x.test; Bee <b@y.test>").Select(a => a.Address));

    [Fact]
    public void Passwords_are_never_sent_without_encryption_to_another_computer()
    {
        Assert.Equal(SecureSocketOptions.StartTls, EmailSender.SecurityFor("smtp.example.com", 587));
        Assert.Equal(SecureSocketOptions.StartTls, EmailSender.SecurityFor("smtp.example.com", 25));
        Assert.Equal(SecureSocketOptions.StartTls, EmailSender.SecurityFor("localhost.example.com", 587));
        Assert.Equal(SecureSocketOptions.SslOnConnect, EmailSender.SecurityFor("smtp.example.com", 465));
    }

    [Fact]
    public async Task An_emailed_invoice_arrives_with_its_pdf_and_is_marked_sent()
    {
        using var smtp = new FakeSmtp();
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var id = await InvoiceAsync(owner);
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Put, "/api/email/smtp", Smtp(smtp.Port));

        var draft = await owner.GetAsync($"/api/invoices/{id}/email");
        Assert.True(draft.GetProperty("ready").GetBoolean());
        Assert.Equal("Invoice 1001 from Test Co", draft.GetProperty("subject").GetString());
        Assert.Contains("Hello Pat", draft.GetProperty("body").GetString());
        Assert.Contains("$1,505.00, payable by February 4, 2027", draft.GetProperty("body").GetString());

        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, $"/api/invoices/{id}/email", Request(cc: "boss@globex.test"));
        var message = Assert.Single(smtp.Messages);
        Assert.Equal("me@acme.test", message.From.Mailboxes.Single().Address);
        Assert.Equal("Your invoice", message.Subject);
        Assert.Contains("\n.A line that starts with a dot.", message.TextBody!.ReplaceLineEndings("\n"));
        var pdf = Assert.IsType<MimePart>(Assert.Single(message.Attachments));
        Assert.Equal("Invoice 1001.pdf", pdf.FileName);
        using var bytes = new MemoryStream();
        await pdf.Content!.DecodeToAsync(bytes);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(bytes.ToArray()));
        Assert.Contains(smtp.Commands, c => c.Contains("boss@globex.test"));

        Assert.Equal("Sent", (await owner.GetAsync($"/api/invoices/{id}")).GetProperty("status").GetString());
        var log = Assert.Single((await owner.GetAsync($"/api/invoices/{id}/emails")).EnumerateArray());
        Assert.Equal(("Sent", "pat@globex.test", false), (log.GetProperty("status").GetString(), log.GetProperty("to").GetString(), log.GetProperty("outdated").GetBoolean()));
    }

    [Fact]
    public async Task A_refused_email_is_recorded_and_does_not_mark_the_invoice_sent()
    {
        using var smtp = new FakeSmtp { RejectRecipient = "pat@globex.test" };
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var id = await InvoiceAsync(owner);
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Put, "/api/email/smtp", Smtp(smtp.Port));
        var reply = await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, $"/api/invoices/{id}/email", Request());
        Assert.Contains("pat@globex.test", reply.GetProperty("title").GetString());
        Assert.Empty(smtp.Messages);
        Assert.Equal("NotSent", (await owner.GetAsync($"/api/invoices/{id}")).GetProperty("status").GetString());
        Assert.Equal("Failed", (await owner.GetAsync($"/api/invoices/{id}/emails"))[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_dropped_connection_is_reported_as_unclear()
    {
        using var smtp = new FakeSmtp { HangUpAfterMessage = true };
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var id = await InvoiceAsync(owner);
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Put, "/api/email/smtp", Smtp(smtp.Port));
        var reply = await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, $"/api/invoices/{id}/email", Request());
        Assert.Contains("may or may not", reply.GetProperty("title").GetString());
        Assert.Equal("Unclear", (await owner.GetAsync($"/api/invoices/{id}/emails"))[0].GetProperty("status").GetString());
        Assert.Equal("NotSent", (await owner.GetAsync($"/api/invoices/{id}")).GetProperty("status").GetString());
    }

    [Fact]
    public async Task The_password_is_kept_private()
    {
        using var smtp = new FakeSmtp();
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Put, "/api/email/smtp", Smtp(smtp.Port, "hunter2-secret"));
        Assert.DoesNotContain("hunter2", (await owner.GetAsync("/api/email")).ToString());
        await owner.PostAsync("/api/backups");
        foreach (var file in Directory.EnumerateFiles(server.Root, "*", SearchOption.AllDirectories))
        {
            await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy);
            Assert.False(Encoding.Latin1.GetString(copy.ToArray()).Contains("hunter2"), file);
        }
        // Saving again without it is fine, but a different server has to be given its own password.
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Put, "/api/email/smtp", Smtp(smtp.Port, null));
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Put, "/api/email/smtp", Smtp(smtp.Port, null, "smtp.elsewhere.test"));
        var wrong = await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/email/test", new { to = "me@acme.test" });
        Assert.Contains("user name and password", wrong.GetProperty("title").GetString());
    }

    [Fact]
    public async Task A_void_invoice_cannot_be_emailed_and_later_changes_are_flagged()
    {
        using var smtp = new FakeSmtp();
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var id = await InvoiceAsync(owner);
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Put, "/api/email/smtp", Smtp(smtp.Port));
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, $"/api/invoices/{id}/email", Request());
        await owner.PostAsync($"/api/invoices/{id}/void", new { version = 1 });
        Assert.True((await owner.GetAsync($"/api/invoices/{id}/emails"))[0].GetProperty("outdated").GetBoolean());
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, $"/api/invoices/{id}/email", Request());
        Assert.Single(smtp.Messages);
    }

    private static WebApplicationFactory<Program> With(TestServer server, FakeMicrosoft microsoft) => server.WithWebHostBuilder(b =>
        b.ConfigureTestServices(s => s.AddHttpClient(MicrosoftMail.ClientName).ConfigurePrimaryHttpMessageHandler(() => microsoft)));

    private static async Task<(ApiClient Owner, Dictionary<string, Microsoft.Extensions.Primitives.StringValues> Query)> StartMicrosoftAsync(TestServer server, FakeMicrosoft microsoft)
    {
        await server.SetUpAsync();
        var owner = new ApiClient(With(server, microsoft).CreateClient());
        await owner.RefreshAsync();
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, "/api/login", new { userName = "owner", password = TestServer.Password });
        await owner.RefreshAsync();
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Put, "/api/email/microsoft", new { fromName = "Acme", tenant = Tenant, clientId = Client });
        var url = new Uri((await owner.PostAsync("/api/email/microsoft/start")).GetProperty("url").GetString()!);
        Assert.StartsWith($"https://login.microsoftonline.com/{Tenant}/oauth2/v2.0/authorize", url.ToString());
        return (owner, QueryHelpers.ParseQuery(url.Query));
    }

    [Fact]
    public async Task Microsoft_365_sign_in_and_sending()
    {
        using var microsoft = new FakeMicrosoft();
        await using var server = new TestServer();
        var (owner, query) = await StartMicrosoftAsync(server, microsoft);
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, "/api/email/microsoft/finish", new { code = "the-code", state = query["state"].ToString() });

        // The code can only be redeemed with the secret half of what was sent at the start.
        var redeem = QueryHelpers.ParseQuery(microsoft.Requests[0].Body);
        Assert.Equal(("the-code", query["redirect_uri"].ToString()), (redeem["code"].ToString(), redeem["redirect_uri"].ToString()));
        Assert.Equal(query["code_challenge"].ToString(), WebEncoders.Base64UrlEncode(System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes(redeem["code_verifier"].ToString()))));
        var setup = await owner.GetAsync("/api/email");
        Assert.Equal(("Microsoft", true, "me@acme.test"), (setup.GetProperty("method").GetString(), setup.GetProperty("ready").GetBoolean(), setup.GetProperty("fromAddress").GetString()));
        // Each sign-in link works once.
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/email/microsoft/finish", new { code = "the-code", state = query["state"].ToString() });

        var id = await InvoiceAsync(owner);
        foreach (var expected in new[] { "refresh-1", "refresh-2" })
        {
            await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, $"/api/invoices/{id}/email", Request());
            Assert.Equal(expected, QueryHelpers.ParseQuery(microsoft.Requests[^2].Body)["refresh_token"].ToString());
        }
        Assert.Equal(("https://graph.microsoft.com/v1.0/me/sendMail", "Bearer access"), (microsoft.Requests[^1].Url, microsoft.Requests[^1].Auth));
        using var raw = new MemoryStream(Convert.FromBase64String(microsoft.Requests[^1].Body));
        var message = await MimeMessage.LoadAsync(raw);
        Assert.Equal(("pat@globex.test", 1), (message.To.Mailboxes.Single().Address, message.Attachments.Count()));
    }

    [Fact]
    public async Task Someone_elses_or_made_up_sign_in_links_are_refused()
    {
        using var microsoft = new FakeMicrosoft();
        await using var server = new TestServer();
        var (owner, query) = await StartMicrosoftAsync(server, microsoft);
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/email/microsoft/finish", new { code = "x", state = "made-up" });
        Assert.Empty(microsoft.Requests);
        var pending = new PendingSignIns();
        var (state, _) = pending.Start("owner");
        Assert.Throws<LedgerException>(() => pending.Finish(state, "someone else"));
    }

    [Fact]
    public async Task An_ended_microsoft_sign_in_asks_for_a_new_one()
    {
        using var microsoft = new FakeMicrosoft();
        await using var server = new TestServer();
        var (owner, query) = await StartMicrosoftAsync(server, microsoft);
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, "/api/email/microsoft/finish", new { code = "c", state = query["state"].ToString() });
        var id = await InvoiceAsync(owner);

        microsoft.SendStatus = HttpStatusCode.Forbidden;
        Assert.Contains("Mailbox is full.", (await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, $"/api/invoices/{id}/email", Request())).GetProperty("title").GetString());
        microsoft.SendStatus = HttpStatusCode.BadGateway;
        Assert.Contains("may or may not", (await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, $"/api/invoices/{id}/email", Request())).GetProperty("title").GetString());

        microsoft.TokenError = "invalid_grant";
        Assert.Contains("Sign in again", (await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, $"/api/invoices/{id}/email", Request())).GetProperty("title").GetString());
        Assert.False((await owner.GetAsync("/api/email")).GetProperty("ready").GetBoolean());
        Assert.Equal("NotSent", (await owner.GetAsync($"/api/invoices/{id}")).GetProperty("status").GetString());
    }
}
