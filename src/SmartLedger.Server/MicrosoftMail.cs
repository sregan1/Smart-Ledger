using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using MimeKit;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

/// <summary>Sign-ins that have started but not finished.  Each works once, for one person, for ten minutes.</summary>
public class PendingSignIns
{
    private static readonly TimeSpan Life = TimeSpan.FromMinutes(10);
    private readonly ConcurrentDictionary<string, (string User, string Verifier, DateTime Expires)> pending = new();

    public (string State, string Verifier) Start(string user)
    {
        foreach (var old in pending.Where(p => p.Value.Expires < DateTime.UtcNow)) pending.TryRemove(old);
        var (state, verifier) = (Random(), Random());
        pending[state] = (user, verifier, DateTime.UtcNow + Life);
        return (state, verifier);
    }

    public string Finish(string state, string user) =>
        pending.TryRemove(state, out var p) && p.User == user && p.Expires > DateTime.UtcNow ? p.Verifier
            : throw new LedgerException("That sign-in has expired.  Start again from Settings.");

    private static string Random() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
}

/// <summary>
/// Sends through a Microsoft 365 mailbox.  You sign in on Microsoft's own page, so Smart Ledger
/// never sees the password, and it can only send mail, not read it.
/// </summary>
public class MicrosoftMail(IHttpClientFactory http, AppDb app, EmailSecrets secrets, PendingSignIns pending, IConfiguration configuration)
{
    public const string ClientName = "Microsoft";
    private const string Login = "https://login.microsoftonline.com", Graph = "https://graph.microsoft.com/v1.0";
    private const string Scope = "offline_access https://graph.microsoft.com/Mail.Send https://graph.microsoft.com/User.Read";

    /// <summary>Where Microsoft sends you back.  It must be entered in Microsoft's settings exactly like this.</summary>
    public string RedirectUri => $"http://localhost:{configuration.GetValue("SmartLedger:Port", 5185)}/email-connected";

    public string StartSignIn(EmailSettings settings, string user)
    {
        if (settings.MicrosoftClientId == "" || settings.MicrosoftTenant == "") throw new LedgerException("Enter and save the two IDs from Microsoft first.");
        var (state, verifier) = pending.Start(user);
        return QueryHelpers.AddQueryString($"{Login}/{settings.MicrosoftTenant}/oauth2/v2.0/authorize", new Dictionary<string, string?>
        {
            ["client_id"] = settings.MicrosoftClientId, ["response_type"] = "code", ["response_mode"] = "query", ["redirect_uri"] = RedirectUri, ["scope"] = Scope,
            ["state"] = state, ["code_challenge"] = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))), ["code_challenge_method"] = "S256", ["prompt"] = "select_account",
        });
    }

    public async Task FinishSignInAsync(EmailSettings settings, string code, string state, string user)
    {
        var verifier = pending.Finish(state, user);
        var tokens = await TokenAsync(settings, new() { ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = RedirectUri, ["code_verifier"] = verifier });
        if (tokens.Refresh is null) throw new LedgerException("Microsoft didn't allow Smart Ledger to stay connected.  Check the app's permissions, then try again.");

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Graph}/me?$select=mail,userPrincipalName");
        request.Headers.Authorization = new("Bearer", tokens.Access);
        using var reply = await SendAsync(request);
        if (!reply.IsSuccessStatusCode) throw new LedgerException("You're signed in, but Microsoft didn't say which mailbox is yours.  Try again.");
        var me = await ReadAsync(reply);
        var address = Text(me, "mail") ?? Text(me, "userPrincipalName");
        if (address is null || !address.Contains('@')) throw new LedgerException("That Microsoft account doesn't have a mailbox.");

        settings.FromAddress = address;
        settings.ProtectedRefreshToken = secrets.Protect(tokens.Refresh);
        settings.Method = EmailMethod.Microsoft;
        await app.SaveChangesAsync();
    }

    public async Task SendAsync(EmailSettings settings, MimeMessage message)
    {
        var refresh = secrets.Reveal(settings.ProtectedRefreshToken) ?? throw new LedgerException("Your Microsoft 365 sign-in has ended.  Sign in again in Settings.");
        (string Access, string? Refresh) tokens;
        try { tokens = await TokenAsync(settings, new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh }); }
        catch (SignInEndedException)
        {
            settings.ProtectedRefreshToken = null;
            await app.SaveChangesAsync();
            throw;
        }
        // Microsoft hands out a new one each time.  Keeping it is what keeps you signed in.
        if (tokens.Refresh is not null)
        {
            settings.ProtectedRefreshToken = secrets.Protect(tokens.Refresh);
            await app.SaveChangesAsync();
        }

        using var mime = new MemoryStream();
        await message.WriteToAsync(mime);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Graph}/me/sendMail") { Content = new StringContent(Convert.ToBase64String(mime.ToArray()), Encoding.ASCII, "text/plain") };
        request.Headers.Authorization = new("Bearer", tokens.Access);
        using var reply = await SendAsync(request, handingOver: true);
        if (reply.IsSuccessStatusCode) return;
        if (reply.StatusCode >= HttpStatusCode.InternalServerError) throw new EmailUnclearException();
        var problem = await ReadAsync(reply);
        var detail = problem.ValueKind == JsonValueKind.Object && problem.TryGetProperty("error", out var e) ? Text(e, "message") : null;
        throw new LedgerException($"Microsoft refused this email, so nothing was sent.{(detail is null ? "" : $"  It said: {detail}")}");
    }

    private async Task<(string Access, string? Refresh)> TokenAsync(EmailSettings settings, Dictionary<string, string> form)
    {
        form["client_id"] = settings.MicrosoftClientId;
        form["scope"] = Scope;
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Login}/{settings.MicrosoftTenant}/oauth2/v2.0/token") { Content = new FormUrlEncodedContent(form) };
        using var reply = await SendAsync(request);
        var body = await ReadAsync(reply);
        if (reply.IsSuccessStatusCode && Text(body, "access_token") is { } access) return (access, Text(body, "refresh_token"));
        if (Text(body, "error") is "invalid_grant" or "interaction_required") throw new SignInEndedException();
        // The first line explains the problem; the rest is tracking numbers.
        var detail = Text(body, "error_description")?.Split('\n')[0].Trim();
        throw new LedgerException($"Microsoft didn't accept the sign-in.{(detail is null ? "" : $"  It said: {detail}")}");
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, bool handingOver = false)
    {
        try { return await http.CreateClient(ClientName).SendAsync(request); }
        catch (HttpRequestException e) when (!handingOver || e.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError)
        {
            throw new LedgerException("Can't reach Microsoft.  Check your internet connection, then try again.");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            throw handingOver ? new EmailUnclearException() : new LedgerException("Microsoft took too long to answer.  Try again.");
        }
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage reply)
    {
        try { return JsonSerializer.Deserialize<JsonElement>(await reply.Content.ReadAsStringAsync()); }
        catch (JsonException) { return default; }
    }

    private static string? Text(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private class SignInEndedException() : LedgerException("Your Microsoft 365 sign-in has ended.  Sign in again in Settings.");
}
