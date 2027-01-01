using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;

namespace SmartLedger.Tests;

/// <summary>The whole server, running in memory with its own data folder.</summary>
public sealed class TestServer : WebApplicationFactory<Program>
{
    public const string Password = "correct horse battery";
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "SmartLedger.Tests", Guid.NewGuid().ToString("N"));

    // Tests run side by side, so they can't share the practice company's port.
    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseSetting("SmartLedger:DataPath", Root).UseSetting("SmartLedger:PracticePort", "0").UseSetting("SmartLedger:UpdatesUrl", "off");

    public async Task<ApiClient> SetUpAsync()
    {
        Directory.CreateDirectory(Root);
        if (!File.Exists(Path.Combine(Root, "company.db"))) await TestBooks.CopyBlankAsync(Path.Combine(Root, "company.db"));
        var client = await NewClientAsync();
        await client.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, "/api/setup", new { userName = "owner", password = Password, companyName = "Test Co", booksBegin = "2027-01-01" });
        await client.RefreshAsync();
        return client;
    }

    public async Task<ApiClient> NewClientAsync()
    {
        var client = new ApiClient(CreateClient());
        await client.RefreshAsync();
        return client;
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        foreach (var file in new[] { "company.db", "app.db" })
        {
            using var connection = new SqliteConnection(Data.DataPaths.ConnectionString(Path.Combine(Root, file)));
            SqliteConnection.ClearPool(connection);
        }
        Directory.Delete(Root, recursive: true);
    }
}

public class ApiClient(HttpClient http)
{
    public string? Token { get; set; }
    public Task<byte[]> BytesAsync(string url) => http.GetByteArrayAsync(url);

    public async Task<JsonElement> RefreshAsync()
    {
        var session = await http.GetFromJsonAsync<JsonElement>("/api/session");
        Token = session.GetProperty("token").GetString();
        return session;
    }

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url)
        {
            Content = body switch { null => null, HttpContent ready => ready, byte[] raw => new ByteArrayContent(raw), _ => JsonContent.Create(body) },
        };
        if (Token is not null) request.Headers.Add("X-SmartLedger-Token", Token);
        return await http.SendAsync(request);
    }

    public async Task<JsonElement> ExpectAsync(HttpStatusCode status, HttpMethod method, string url, object? body = null)
    {
        using var response = await SendAsync(method, url, body);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{method} {url} returned {(int)response.StatusCode}, expected {(int)status}: {text}");
        return text == "" ? default : JsonSerializer.Deserialize<JsonElement>(text);
    }

    public Task<JsonElement> GetAsync(string url) => ExpectAsync(HttpStatusCode.OK, HttpMethod.Get, url);
    public Task<JsonElement> PostAsync(string url, object? body = null) => ExpectAsync(HttpStatusCode.OK, HttpMethod.Post, url, body);

    public async Task<int> AccountAsync(string name) =>
        (await GetAsync("/api/accounts")).EnumerateArray().Single(a => a.GetProperty("name").GetString() == name).GetProperty("id").GetInt32();

    public async Task<object> JournalAsync(string date, decimal amount) => new
    {
        date, number = "", memo = "",
        lines = new object[]
        {
            new { accountId = await AccountAsync("Checking"), debit = amount, credit = 0m, memo = "" },
            new { accountId = await AccountAsync("Consulting Income"), debit = 0m, credit = amount, memo = "" },
        },
    };
}

public class ApiTests
{
    internal static readonly byte[] TinyPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private static string? Code(JsonElement problem) => problem.GetProperty("code").GetString();

    [Fact]
    public async Task Everything_but_sign_in_requires_signing_in()
    {
        await using var server = new TestServer();
        await server.SetUpAsync();
        var stranger = await server.NewClientAsync();
        // Read from the API's own description, so new endpoints are covered automatically.
        var api = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(FindRoot(), "web", "api", "openapi.json")));
        string[] open = ["/api/session", "/api/setup", "/api/login"];
        var count = 0;
        foreach (var path in api.RootElement.GetProperty("paths").EnumerateObject().Where(p => !open.Contains(p.Name)))
            foreach (var method in path.Value.EnumerateObject())
            {
                var url = path.Name.Replace("{id}", "1").Replace("{name}", "x").Replace("{kind}", "Customers");
                using var response = await stranger.SendAsync(new HttpMethod(method.Name.ToUpperInvariant()), url, method.Name == "get" ? null : new { });
                Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{method.Name} {path.Name} returned {(int)response.StatusCode}");
                count++;
            }
        Assert.True(count > 15);
    }

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "SmartLedger.slnx"))) folder = folder.Parent;
        return folder?.FullName ?? throw new InvalidOperationException("Can't find the project folder.");
    }

    [Fact]
    public async Task Changes_without_the_security_token_are_refused()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var journal = await owner.JournalAsync("2027-01-05", 10m);
        owner.Token = null;
        Assert.Equal("stale-session", Code(await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/journal", journal)));
        Assert.Equal(0, (await owner.GetAsync("/api/journal")).GetArrayLength());
    }

    /// <summary>Read from the API's own description, so a new address can't be forgotten.</summary>
    [Fact]
    public async Task Every_change_needs_the_security_token_and_this_computers_name()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        owner.Token = null;
        var api = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(FindRoot(), "web", "api", "openapi.json")));
        var count = 0;
        foreach (var path in api.RootElement.GetProperty("paths").EnumerateObject())
            foreach (var method in path.Value.EnumerateObject().Where(m => m.Name != "get"))
            {
                var url = path.Name.Replace("{id}", "1").Replace("{name}", "x").Replace("{kind}", "Customers");
                using var response = await owner.SendAsync(new HttpMethod(method.Name.ToUpperInvariant()), url, new { });
                var text = await response.Content.ReadAsStringAsync();
                Assert.True(response.StatusCode == HttpStatusCode.BadRequest && text.Contains("stale-session"), $"{method.Name} {path.Name} returned {(int)response.StatusCode} {text}");
                count++;
            }
        Assert.True(count > 100);

        // Another website can point its own name at this computer.  It's turned away before anything is read.
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/session");
        request.Headers.Host = "evil.example";
        using var refused = await server.CreateClient().SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public async Task A_date_at_the_end_of_time_is_refused_plainly()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        foreach (var url in new[] { "/api/overview?today=9999-12-31", "/api/overview?today=0001-01-01", "/api/recurring/dates?first=9999-12-31&every=Month" })
        {
            using var response = await owner.SendAsync(HttpMethod.Get, url);
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{url} returned {(int)response.StatusCode}");
        }
    }

    [Fact]
    public async Task Setup_works_only_once()
    {
        await using var server = new TestServer();
        await server.SetUpAsync();
        var stranger = await server.NewClientAsync();
        await stranger.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/setup", new { userName = "intruder", password = TestServer.Password, companyName = "Mine", booksBegin = "2027-01-01" });
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_login()
    {
        await using var server = new TestServer();
        await server.SetUpAsync();
        var client = await server.NewClientAsync();
        for (var i = 0; i < 5; i++) await client.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/login", new { userName = "owner", password = "wrong" });
        var reply = await client.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/login", new { userName = "owner", password = TestServer.Password });
        Assert.Contains("five minutes", reply.GetProperty("title").GetString());
    }

    [Fact]
    public async Task A_journal_entry_reaches_the_trial_balance_to_the_penny()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        await owner.PostAsync("/api/journal", await owner.JournalAsync("2027-01-05", 0.1m));
        await owner.PostAsync("/api/journal", await owner.JournalAsync("2027-01-06", 0.2m));
        var report = await owner.GetAsync("/api/reports/trial-balance?asOf=2027-01-31");
        Assert.Equal(0.3m, report.GetProperty("totalDebit").GetDecimal());
        Assert.Equal(0.3m, report.GetProperty("totalCredit").GetDecimal());
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/journal", await owner.JournalAsync("2027-01-06", 0.005m));
    }

    [Fact]
    public async Task Closed_period_replies_let_the_screen_ask_for_a_reason()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Put, "/api/company/closing-date", new { closingDate = "2025-12-31" });
        Assert.Equal("closed-period", Code(await owner.ExpectAsync(HttpStatusCode.Conflict, HttpMethod.Post, "/api/journal", await owner.JournalAsync("2025-06-01", 5m))));
    }

    [Fact]
    public async Task Accounts_protect_past_reports()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        await owner.PostAsync("/api/journal", await owner.JournalAsync("2027-01-05", 10m));
        async Task Refused(string account, object change) =>
            await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Put, $"/api/accounts/{await owner.AccountAsync(account)}", change);

        await Refused("Consulting Income", new { number = "4000", name = "Consulting Income", type = "Expense", description = "", isActive = true });
        await Refused("Checking", new { number = "1000", name = "Checking", type = "Bank", description = "", isActive = false });
        await Refused("Undeposited Funds", new { number = "1200", name = "Undeposited Funds", type = "OtherCurrentAsset", description = "", isActive = false });
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/accounts", new { number = "", name = "cHeCkInG", type = "Bank", description = "", isActive = true });
    }

    [Fact]
    public async Task Logos_must_really_be_png_or_jpeg()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Put, "/api/company/logo", "<svg onload='alert(1)'/>"u8.ToArray());
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Put, "/api/company/logo", TinyPng);
        // The right first bytes, but not an image that can go on an invoice.
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Put, "/api/company/logo", TinyPng[..20]);
    }

    [Fact]
    public async Task Restoring_while_entries_are_being_saved_never_breaks_the_books()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var backup = (await owner.PostAsync("/api/backups")).GetProperty("name").GetString();
        var journal = await owner.JournalAsync("2027-01-05", 1m);
        var posting = Enumerable.Range(0, 4).Select(_ => Task.Run(async () => { for (var i = 0; i < 10; i++) await owner.PostAsync("/api/journal", journal); })).ToList();
        for (var i = 0; i < 3; i++) await owner.PostAsync($"/api/backups/{backup}/restore");
        await Task.WhenAll(posting);
        Assert.True((await owner.GetAsync("/api/verify")).GetProperty("passed").GetBoolean());
    }
}
