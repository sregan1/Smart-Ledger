using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SmartLedger.Server;
using Xunit;

namespace SmartLedger.Tests;

/// <summary>Separate sign-ins on one computer.</summary>
public class UserTests
{
    private const string First = "a first password here", Second = "another long password";

    private static async Task<ApiClient> SignInAsync(TestServer server, string name, string password)
    {
        var client = await server.NewClientAsync();
        await client.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, "/api/login", new { userName = name, password });
        await client.RefreshAsync();
        return client;
    }

    private static async Task RefusedAsync(TestServer server, string name, string password) =>
        await (await server.NewClientAsync()).ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/login", new { userName = name, password });

    private static async Task<string> IdAsync(ApiClient owner, string name) =>
        (await owner.GetAsync("/api/users")).EnumerateArray().Single(u => u.GetProperty("userName").GetString() == name).GetProperty("id").GetString()!;

    /// <summary>Checks who's still allowed on every request, not once a minute.</summary>
    private static void CheckEveryTime(TestServer server) =>
        server.Services.GetRequiredService<IOptions<SecurityStampValidatorOptions>>().Value.ValidationInterval = TimeSpan.Zero;

    [Fact]
    public async Task Someone_added_can_sign_in_and_history_shows_their_name()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        Assert.True((await owner.RefreshAsync()).GetProperty("isOwner").GetBoolean());
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, "/api/users", new { userName = " sam ", password = First });

        var sam = await SignInAsync(server, "sam", First);
        Assert.False((await sam.RefreshAsync()).GetProperty("isOwner").GetBoolean());
        await sam.PostAsync("/api/journal", await sam.JournalAsync("2027-01-05", 25m));

        var history = (await owner.GetAsync("/api/audit")).GetRawText();
        Assert.Contains("\"sam\"", history);
        Assert.Contains("User sam added", history);
        Assert.DoesNotContain(First, history);
        var list = (await owner.GetAsync("/api/users")).EnumerateArray().Select(u => (u.GetProperty("userName").GetString(), u.GetProperty("isOwner").GetBoolean()));
        Assert.Equal([("owner", true), ("sam", false)], list);
    }

    [Fact]
    public async Task Nobody_becomes_the_owner_by_chance()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, "/api/users", new { userName = "sam", password = First });

        // With two people and no record of who set up the books, there's no telling.
        await using var scope = server.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var first = (await UsersApi.OwnerAsync(users))!;
        await users.RemoveClaimsAsync(first, await users.GetClaimsAsync(first));

        Assert.Null(await UsersApi.OwnerAsync(users));
    }

    [Fact]
    public async Task Only_the_owner_manages_users()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, "/api/users", new { userName = "sam", password = First });
        var (ownerId, samId) = (await IdAsync(owner, "owner"), await IdAsync(owner, "sam"));
        var sam = await SignInAsync(server, "sam", First);

        foreach (var (method, url, body) in new (HttpMethod, string, object?)[]
        {
            (HttpMethod.Get, "/api/users", null),
            (HttpMethod.Post, "/api/users", new { userName = "pat", password = Second }),
            (HttpMethod.Post, $"/api/users/{ownerId}/password", new { password = Second }),
            (HttpMethod.Post, $"/api/users/{samId}/password", new { password = Second }),
            (HttpMethod.Delete, $"/api/users/{ownerId}", null),
        })
            Assert.Equal("not-owner", (await sam.ExpectAsync(HttpStatusCode.Forbidden, method, url, body)).GetProperty("code").GetString());

        // The owner can't lock themselves out either.
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Delete, $"/api/users/{ownerId}");
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, $"/api/users/{ownerId}/password", new { password = Second });
        await SignInAsync(server, "owner", TestServer.Password);
        Assert.Equal(2, (await owner.GetAsync("/api/users")).GetArrayLength());
    }

    [Fact]
    public async Task A_removed_user_is_signed_out_and_their_name_is_never_reused()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, "/api/users", new { userName = "sam", password = First });
        var id = await IdAsync(owner, "sam");
        var sam = await SignInAsync(server, "sam", First);
        CheckEveryTime(server);
        await sam.GetAsync("/api/company");

        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Delete, $"/api/users/{id}");

        await sam.ExpectAsync(HttpStatusCode.Unauthorized, HttpMethod.Get, "/api/company");
        await RefusedAsync(server, "sam", First);
        await RefusedAsync(server, "sam", "");
        Assert.Equal(1, (await owner.GetAsync("/api/users")).GetArrayLength());
        Assert.Contains("removed", (await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/users", new { userName = "SAM", password = Second })).GetProperty("title").GetString());
        // Nor can they be brought back by resetting a password.
        await owner.ExpectAsync(HttpStatusCode.NotFound, HttpMethod.Post, $"/api/users/{id}/password", new { password = Second });
        await owner.ExpectAsync(HttpStatusCode.NotFound, HttpMethod.Delete, $"/api/users/{id}");
    }

    [Fact]
    public async Task Resetting_a_password_signs_them_out_and_ends_a_lockout()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, "/api/users", new { userName = "sam", password = First });
        var id = await IdAsync(owner, "sam");
        var sam = await SignInAsync(server, "sam", First);
        CheckEveryTime(server);
        for (var i = 0; i < 5; i++) await RefusedAsync(server, "sam", "wrong");
        await RefusedAsync(server, "sam", First);

        // One that's refused leaves the old one working once the lockout ends.
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, $"/api/users/{id}/password", new { password = "short" });
        await sam.GetAsync("/api/company");

        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, $"/api/users/{id}/password", new { password = Second });
        await sam.ExpectAsync(HttpStatusCode.Unauthorized, HttpMethod.Get, "/api/company");
        await RefusedAsync(server, "sam", First);
        await SignInAsync(server, "sam", Second);
        // Someone else being locked out or reset doesn't touch the owner.
        await owner.GetAsync("/api/company");
    }

    [Fact]
    public async Task Names_and_passwords_follow_the_rules()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        foreach (var (name, password) in new[] { ("Owner", First), ("", First), ("two words", First), ("sam", "short"), ("sam", "aaaaaaaaaaaaaaaa") })
            await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/users", new { userName = name, password });
        Assert.Equal(1, (await owner.GetAsync("/api/users")).GetArrayLength());
    }

    /// <summary>Books from before 0.9.0 have one person, and nothing saying they're the owner.</summary>
    [Fact]
    public async Task The_only_person_in_older_books_becomes_the_owner_even_if_two_tabs_ask_at_once()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        using (var scope = server.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
            var user = (await users.FindByNameAsync("owner"))!;
            await users.RemoveClaimsAsync(user, await users.GetClaimsAsync(user));
            Assert.Empty(await users.GetClaimsAsync(user));
        }
        var tabs = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => owner.GetAsync("/api/session")));
        Assert.All(tabs, t => Assert.True(t.GetProperty("isOwner").GetBoolean()));

        // Adding someone afterward doesn't make anyone else the owner.
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, "/api/users", new { userName = "sam", password = First });
        Assert.False((await (await SignInAsync(server, "sam", First)).GetAsync("/api/session")).GetProperty("isOwner").GetBoolean());
        Assert.True((await owner.GetAsync("/api/session")).GetProperty("isOwner").GetBoolean());
    }
}
