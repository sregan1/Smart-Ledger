using System.Net;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using SmartLedger.Core;
using SmartLedger.Server;

namespace SmartLedger.Tests;

public class UpdateTests
{
    private sealed class FakeGitHub : HttpMessageHandler
    {
        public string Body = "";
        public HttpStatusCode Status = HttpStatusCode.OK;
        public List<string> Asked { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            Asked.Add($"{request.Method} {request.RequestUri} | {request.Headers.ToString().Trim()} | {(request.Content is null ? "" : await request.Content.ReadAsStringAsync(stop))}");
            return new(Status) { Content = new StringContent(Body, Encoding.UTF8, "application/json") };
        }
    }

    [Theory]
    [InlineData("v0.4.0", "0.3.9", true)]
    [InlineData("0.10.0", "0.9.0", true)] // by number, not by letter
    [InlineData("v0.4.0", "0.4.0", false)]
    [InlineData("v0.3.0", "0.4.0", false)]
    [InlineData("v1.0.0-beta", "0.4.0", false)]
    [InlineData("latest", "0.4.0", false)]
    [InlineData("", "0.4.0", false)]
    [InlineData(null, "0.4.0", false)]
    public void Newer_means_a_higher_number(string? tag, string current, bool newer) => Assert.Equal(newer, Releases.IsNewer(tag, current));

    [Fact]
    public void Notes_are_plain_words() => Assert.Equal(["First thing", "A link and bold", "No script here"],
        Releases.Notes("## Changes\r\n- First thing\r\n* A [link](https://example.com) and **bold**\n- No <script>script</script> here\n-   \n\n**Full Changelog**: https://example.com"));

    [Fact]
    public async Task A_newer_version_is_shown_until_you_have_it_or_turn_it_off()
    {
        await using var server = new TestServer();
        var github = new FakeGitHub { Body = """{"tag_name":"v99.1.0","body":"- Faster\n- Friendlier"}""" };
        await using var app = server.WithWebHostBuilder(b => b.UseSetting("SmartLedger:UpdatesUrl", "https://updates.test/latest")
            .ConfigureTestServices(s => s.AddHttpClient(UpdateChecker.ClientName).ConfigurePrimaryHttpMessageHandler(() => github)));
        var client = new ApiClient(app.CreateClient());
        await client.RefreshAsync();
        await client.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, "/api/setup", new { userName = "owner", password = TestServer.Password, companyName = "Secret Client Co", booksBegin = "2027-01-01" });
        await client.RefreshAsync();
        github.Asked.Clear();

        var before = await client.GetAsync("/api/updates");
        Assert.True(before.GetProperty("isOn").GetBoolean());
        Assert.Empty(github.Asked); // opening the page doesn't ask
        var found = await client.PostAsync("/api/updates/check");
        Assert.Equal("99.1.0", found.GetProperty("newer").GetString());
        Assert.Equal(["Faster", "Friendlier"], found.GetProperty("notes").EnumerateArray().Select(n => n.GetString()));
        // The same few words for everybody: no version, company, or cookie.
        Assert.Equal("GET https://updates.test/latest | User-Agent: SmartLedger | ", Assert.Single(github.Asked));

        async Task CatchUpAsync() { await using var scope = app.Services.CreateAsyncScope(); await scope.ServiceProvider.GetRequiredService<UpdateChecker>().CatchUpAsync(default); }
        await CatchUpAsync();
        Assert.Single(github.Asked); // once a day is enough

        await client.ExpectAsync(HttpStatusCode.OK, HttpMethod.Put, "/api/updates", new { isOn = false });
        Assert.Null((await client.GetAsync("/api/updates")).GetProperty("newer").GetString());
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Data.AppDb>();
            db.Updates.Single().CheckedAt = DateTime.UtcNow.AddDays(-3);
            await db.SaveChangesAsync();
        }
        await CatchUpAsync();
        Assert.Single(github.Asked); // off means off
        await client.ExpectAsync(HttpStatusCode.OK, HttpMethod.Put, "/api/updates", new { isOn = true });
        github.Body = $$"""{"tag_name":"v{{UpdateChecker.Current}}","body":null}""";
        await CatchUpAsync();
        Assert.Equal(2, github.Asked.Count);
        Assert.Null((await client.GetAsync("/api/updates")).GetProperty("newer").GetString());

        // A strange answer changes nothing.
        foreach (var (status, body) in new[] { (HttpStatusCode.Forbidden, "{}"), (HttpStatusCode.OK, "<html>"), (HttpStatusCode.OK, "[]"), (HttpStatusCode.OK, "{}"), (HttpStatusCode.OK, """{"tag_name":7}"""), (HttpStatusCode.OK, """{"tag_name":"v9<script>"}""") })
        {
            (github.Status, github.Body) = (status, body);
            await client.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/updates/check");
        }
        Assert.Null((await client.GetAsync("/api/updates")).GetProperty("newer").GetString());
    }
}
