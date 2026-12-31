using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

/// <param name="Newer">The newer version, such as 0.5.0.  Null when you have the latest, or when checking is off.</param>
/// <param name="Notes">What changed in it.</param>
public record UpdateInfo(string Version, bool IsOn, string? Newer, IReadOnlyList<string> Notes, DateTime? CheckedAt);
public record UpdateChoice(bool IsOn);

/// <summary>Asks GitHub which version is the latest.  The request says nothing about you, your books, or the version you have.</summary>
public class UpdateChecker(AppDb app, IHttpClientFactory http, IConfiguration configuration, Site site)
{
    public const string ClientName = "updates";
    public static readonly string Current = typeof(UpdateChecker).Assembly.GetName().Version!.ToString(3);
    private static readonly TimeSpan Often = TimeSpan.FromHours(24);
    // "off" keeps tests and packaged copies from calling out at all.
    private string Url => configuration["SmartLedger:UpdatesUrl"] is { Length: > 0 } set ? set : "https://api.github.com/repos/sregan1/Smart-Ledger/releases/latest";

    private async Task<UpdateCheck> SettingsAsync() => await app.Updates.SingleOrDefaultAsync() ?? new();

    private async Task SaveAsync(UpdateCheck s)
    {
        if (app.Entry(s).State == EntityState.Detached) app.Add(s);
        await app.SaveChangesAsync();
    }

    public async Task<UpdateInfo> GetAsync()
    {
        var s = await SettingsAsync();
        // After an update, what was found before is no longer newer.
        var isNewer = s.IsOn && Releases.IsNewer(s.Latest, Current);
        return new(Current, s.IsOn, isNewer ? s.Latest : null, isNewer && s.Notes != "" ? s.Notes.Split('\n') : [], s.CheckedAt is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null);
    }

    public async Task<UpdateInfo> SetAsync(bool isOn)
    {
        var s = await SettingsAsync();
        s.IsOn = isOn;
        await SaveAsync(s);
        return await GetAsync();
    }

    /// <summary>Does nothing when it's turned off, or was done in the last day.</summary>
    public async Task CatchUpAsync(CancellationToken stop)
    {
        var s = await SettingsAsync();
        if (s.IsOn && Url != "off" && !(DateTime.UtcNow - s.CheckedAt < Often)) await CheckAsync(stop);
    }

    public async Task<UpdateInfo> CheckAsync(CancellationToken stop)
    {
        const string failed = "The latest version couldn't be checked right now.  Check your internet connection, or try again later.";
        if (site.IsPractice || Url == "off") throw new LedgerException("Checking for updates isn't available here.");
        string? tag, body;
        try
        {
            using var answer = await http.CreateClient(ClientName).GetAsync(Url, stop);
            answer.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(stop));
            tag = json.RootElement.GetProperty("tag_name").GetString();
            body = json.RootElement.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() : "";
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException || e is OperationCanceledException && !stop.IsCancellationRequested) { throw new LedgerException(failed); }
        if (Releases.Parse(tag) is not { } latest) throw new LedgerException(failed);
        var s = await SettingsAsync();
        (s.Latest, s.Notes, s.CheckedAt) = (latest.ToString(3), string.Join('\n', Releases.Notes(body)), DateTime.UtcNow);
        await SaveAsync(s);
        return await GetAsync();
    }
}

/// <summary>Looks once a day.  Being offline is normal, so a failed try is only logged.</summary>
public class UpdateJob(IServiceScopeFactory scopes, ILogger<UpdateJob> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        try
        {
            do
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    // Not before you've set up your company and could have turned it off.
                    if (await scope.ServiceProvider.GetRequiredService<LedgerDb>().Company.AnyAsync(stop)) await scope.ServiceProvider.GetRequiredService<UpdateChecker>().CatchUpAsync(stop);
                }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogInformation("Checking for a newer version didn't work: {Problem}", e.Message); }
            } while (await timer.WaitForNextTickAsync(stop));
        }
        catch (OperationCanceledException) { }
    }
}

public static class UpdatesApi
{
    public static void MapUpdates(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/updates");
        group.MapGet("/", (UpdateChecker updates) => updates.GetAsync());
        group.MapPut("/", (UpdateChoice choice, UpdateChecker updates) => updates.SetAsync(choice.IsOn));
        group.MapPost("/check", (UpdateChecker updates, CancellationToken stop) => updates.CheckAsync(stop));
    }
}
