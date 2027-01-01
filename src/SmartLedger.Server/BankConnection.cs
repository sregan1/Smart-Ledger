using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

/// <param name="IsAvailable">False for the practice company, which never connects to a real bank.</param>
/// <param name="Notice">What the connection itself had to say last time.</param>
/// <param name="NeedsNewCode">Trying again won't help until there's a new setup code.</param>
public record BankConnectionInfo(bool IsAvailable, bool IsConnected, DateTime? CheckedAt, string Problem, string Notice, bool NeedsNewCode, IReadOnlyList<BankFeedInfo> Accounts);
public record BankConnectRequest(string Code);
public record BankCheckResult(int Added, BankConnectionInfo Connection);

/// <summary>
/// Reads bank activity through SimpleFIN Bridge.  It can only read, and your bank password never comes here: you give
/// it to the bridge on its own site, and paste a setup code into Smart Ledger.
/// </summary>
public class BankConnection(AppDb app, LedgerDb db, BankFeedService feeds, IHttpClientFactory http, IDataProtectionProvider protection, IConfiguration configuration, Site site)
{
    public const string ClientName = "bank";
    /// <summary>The bridge has news about once a day, and turns off anyone who asks more than about 24 times.</summary>
    private static readonly TimeSpan Daily = TimeSpan.FromHours(20), Retry = TimeSpan.FromHours(3), Soonest = TimeSpan.FromHours(1), AfterTrouble = TimeSpan.FromMinutes(2);
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);
    private readonly IDataProtector protector = protection.CreateProtector("SmartLedger.BankLink.v1");

    private sealed class RefusedException(string message, bool needsNewCode) : LedgerException(message) { public bool NeedsNewCode => needsNewCode; }

    private async Task<Uri?> AddressAsync()
    {
        if ((await app.BankLink.AsNoTracking().SingleOrDefaultAsync())?.ProtectedUrl is not { } stored) return null;
        try { return new Uri(protector.Unprotect(stored)); }
        catch (CryptographicException) { return null; }
    }

    public async Task<BankConnectionInfo> GetAsync()
    {
        var link = await app.BankLink.AsNoTracking().SingleOrDefaultAsync();
        if (link?.ProtectedUrl is null) return new(!site.IsPractice, false, null, "", "", false, []);
        var moved = await AddressAsync() is null;
        return new(!site.IsPractice, true, link.CheckedAt is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null,
            moved ? "The bank connection was set up on another computer, so it can't be used here.  Get a new setup code from SimpleFIN Bridge." : link.Problem, link.Notice, moved || link.NeedsNewCode, await feeds.ListAsync());
    }

    /// <summary>Trades a setup code for a lasting sign-in.  A code works only once, so the sign-in is saved before anything else.</summary>
    public async Task<BankConnectionInfo> ConnectAsync(string code, string user, CancellationToken stop)
    {
        if (site.IsPractice) throw new LedgerException("The practice company can't connect to a bank.  Open your own books first.");
        var claim = Allowed(SimpleFin.ReadCode(code)) ?? throw new LedgerException("That code isn't from SimpleFIN Bridge.  Copy the setup code from bridge.simplefin.org.");
        await OneAtATime.WaitAsync(stop);
        try
        {
            using (var answer = await SendAsync(HttpMethod.Post, claim, null, stop))
            {
                if (answer.StatusCode == HttpStatusCode.Forbidden) throw new LedgerException("That code has already been used, or it isn't valid.  Each one works once, so get a new one from SimpleFIN Bridge.  If you didn't use it yourself, someone else may have, so turn that one off there.");
                if (!answer.IsSuccessStatusCode) throw new LedgerException("SimpleFIN Bridge couldn't accept that code right now.  Try again in a few minutes.");
                var text = (await answer.Content.ReadAsStringAsync(stop)).Trim();
                if (!Uri.TryCreate(text, UriKind.Absolute, out var address) || Allowed(address) is null || !address.UserInfo.Contains(':')) throw new LedgerException("SimpleFIN Bridge answered with something unexpected.  Get a new setup code and try again.");
                var link = await app.BankLink.SingleOrDefaultAsync(CancellationToken.None) ?? app.BankLink.Add(new()).Entity;
                (link.ProtectedUrl, link.ConnectedAt, link.TriedAt, link.CheckedAt, link.Problem, link.Notice, link.NeedsNewCode) = (protector.Protect(text), DateTime.UtcNow, null, null, "", "", false);
                await app.SaveChangesAsync(CancellationToken.None);
            }
            db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = user, Action = "Changed", EntityType = "Bank", Summary = "The bank connection was set up" });
            await db.SaveChangesAsync(CancellationToken.None);
            try { await FetchAsync(user, stop); }
            catch (LedgerException) { /* it's connected all the same, and the problem is shown */ }
            return await GetAsync();
        }
        finally { OneAtATime.Release(); }
    }

    public async Task DisconnectAsync(string user)
    {
        await app.BankLink.ExecuteDeleteAsync();
        await feeds.StopAsync(user);
    }

    /// <summary>Asks for what's new, because someone chose to.</summary>
    public async Task<BankCheckResult> CheckAsync(string user, CancellationToken stop)
    {
        await OneAtATime.WaitAsync(stop);
        try
        {
            var link = await app.BankLink.AsNoTracking().SingleOrDefaultAsync(stop);
            if (link?.ProtectedUrl is null) throw new LedgerException("There's no bank connection yet.");
            var now = DateTime.UtcNow;
            // An account that was just chosen hasn't been asked about yet.
            var isNew = await db.BankFeeds.AnyAsync(f => f.AccountId != null && f.SyncedThrough == null && f.Problem == "", stop);
            // After any trouble, such as a bank asking for a new sign-in, trying again soon is the point.
            var hadTrouble = link.Problem != "" || link.Notice != "";
            if (!hadTrouble && !isNew && link.CheckedAt is { } last && now - last < Soonest) throw new LedgerException($"It was checked {Math.Max(1, (int)(now - last).TotalMinutes)} minutes ago.  Banks send new activity about once a day, so wait an hour between checks.");
            if (hadTrouble && !isNew && now - link.TriedAt < AfterTrouble) throw new LedgerException($"{(link.Problem == "" ? link.Notice : link.Problem)}  Wait a couple of minutes before trying again.");
            return new(await FetchAsync(user, stop), await GetAsync());
        }
        finally { OneAtATime.Release(); }
    }

    /// <summary>Does nothing when it isn't connected, or was done in the last day.</summary>
    public async Task CatchUpAsync(CancellationToken stop)
    {
        await OneAtATime.WaitAsync(stop);
        try
        {
            var (link, now) = (await app.BankLink.AsNoTracking().SingleOrDefaultAsync(stop), DateTime.UtcNow);
            if (link is null or { ProtectedUrl: null } or { NeedsNewCode: true } || now - link.CheckedAt < Daily || now - link.TriedAt < Retry) return;
            try { await FetchAsync(RecurringService.Automatic, stop); }
            catch (LedgerException) { /* it's been noted, and will be tried again */ }
        }
        finally { OneAtATime.Release(); }
    }

    private async Task<int> FetchAsync(string user, CancellationToken stop)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var link = await app.BankLink.SingleAsync(stop);
        link.TriedAt = DateTime.UtcNow;
        await app.SaveChangesAsync(stop);
        try
        {
            var address = await AddressAsync() ?? throw new RefusedException("The bank connection was set up on another computer.  Get a new setup code from SimpleFIN Bridge.", true);
            var answers = new List<FeedAnswer>();
            if (await feeds.AskFromAsync(today) is not { } from) answers.Add(await AskAsync(address, "balances-only=1", stop));
            // The end isn't included, and some banks date things ahead of this computer's clock.
            else for (var start = from; start <= today; start = start.AddDays(SimpleFin.MaxDays)) answers.Add(await AskAsync(address, $"start-date={Seconds(start)}&end-date={Seconds(new[] { start.AddDays(SimpleFin.MaxDays), today.AddDays(2) }.Min())}", stop));
            var answer = SimpleFin.Join(answers);
            var added = await feeds.ApplyAsync(answer, today, user);
            (link.CheckedAt, link.Problem, link.Notice, link.NeedsNewCode) = (DateTime.UtcNow, "", string.Join("  ", answer.Errors.Select(e => e.Text).Distinct().Take(5)), false);
            await app.SaveChangesAsync(CancellationToken.None);
            return added;
        }
        catch (LedgerException e)
        {
            (link.Problem, link.NeedsNewCode) = (e.Message, e is RefusedException { NeedsNewCode: true });
            await app.SaveChangesAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            await feeds.FailAsync(e.Message, today);
            throw;
        }
    }

    private static long Seconds(DateOnly day) => new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).ToUnixTimeSeconds();

    private async Task<FeedAnswer> AskAsync(Uri address, string query, CancellationToken stop)
    {
        var url = new UriBuilder(address) { UserName = "", Password = "", Path = address.AbsolutePath.TrimEnd('/') + "/accounts", Query = "version=2&" + query }.Uri;
        using var answer = await SendAsync(HttpMethod.Get, url, address.UserInfo, stop);
        if (answer.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized) throw new RefusedException("SimpleFIN Bridge turned down the connection.  It may have been turned off there.  Get a new setup code and connect again.", true);
        if (answer.StatusCode == HttpStatusCode.PaymentRequired) throw new RefusedException("SimpleFIN Bridge says your subscription needs attention.  Sign in there to renew it.", false);
        if (!answer.IsSuccessStatusCode) throw new LedgerException("SimpleFIN Bridge isn't answering properly right now.  It will be tried again by itself.");
        return SimpleFin.Read(await answer.Content.ReadAsStringAsync(stop));
    }

    /// <summary>The address, if it's one the sign-in may go to.</summary>
    private Uri? Allowed(Uri address) =>
        address.Scheme == Uri.UriSchemeHttps && (address.Host == "simplefin.org" || address.Host.EndsWith(".simplefin.org", StringComparison.Ordinal))
        // Only for trying Smart Ledger with a made-up bank on this computer.
        || address.IsLoopback && configuration.GetValue("SmartLedger:AllowMadeUpBank", false) ? address : null;

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, Uri address, string? signIn, CancellationToken stop)
    {
        try
        {
            for (var hops = 0; hops < 5; hops++)
            {
                using var request = new HttpRequestMessage(method, address);
                if (method == HttpMethod.Post) request.Content = new ByteArrayContent([]);
                if (signIn is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(Uri.UnescapeDataString(signIn))));
                var answer = await http.CreateClient(ClientName).SendAsync(request, stop);
                if ((int)answer.StatusCode is not (301 or 302 or 307 or 308) || answer.Headers.Location is not { } next) return answer;
                answer.Dispose();
                address = Allowed(new Uri(address, next)) ?? throw new LedgerException("SimpleFIN Bridge sent Smart Ledger somewhere unexpected, so it stopped.  Try again later.");
            }
        }
        catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException && !stop.IsCancellationRequested) { /* explained below */ }
        throw new LedgerException("SimpleFIN Bridge couldn't be reached.  Check your internet connection.  It will be tried again by itself.");
    }
}

/// <summary>Brings in new bank activity once a day.  If the PC was off, it catches up at the next start.</summary>
public class BankConnectionJob(IServiceScopeFactory scopes, BooksGate gate, ILogger<BankConnectionJob> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(30));
        try
        {
            do
            {
                try
                {
                    // A restore must not swap the books in the middle of this.
                    using var hold = await gate.ShareAsync(stop);
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<BankConnection>().CatchUpAsync(stop);
                }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Bank activity couldn't be brought in.  It will be tried again."); }
            } while (await timer.WaitForNextTickAsync(stop));
        }
        catch (OperationCanceledException) { /* shutting down */ }
    }
}

public static class BankConnectionApi
{
    public static void MapBankConnection(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/bank/connection");
        group.MapGet("/", (BankConnection connection) => connection.GetAsync());
        group.MapPost("/", (BankConnectRequest input, BankConnection connection, ClaimsPrincipal user, CancellationToken stop) => connection.ConnectAsync(input.Code, Name(user), stop));
        group.MapPost("/check", (BankConnection connection, ClaimsPrincipal user, CancellationToken stop) => connection.CheckAsync(Name(user), stop));
        group.MapDelete("/", async (BankConnection connection, ClaimsPrincipal user) => { await connection.DisconnectAsync(Name(user)); return TypedResults.NoContent(); });
        group.MapPut("/accounts/{id:int}", async (int id, BankFeedUpdate input, BankConnection connection, BankFeedService feeds, ClaimsPrincipal user) =>
        {
            await feeds.SetAsync(id, input, DateOnly.FromDateTime(DateTime.Today), Name(user));
            return await connection.GetAsync();
        });
    }

    private static string Name(ClaimsPrincipal user) => user.Identity?.Name ?? "unknown";
}
