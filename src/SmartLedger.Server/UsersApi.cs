using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

public record UserInfo(string Id, string UserName, bool IsOwner);
public record NewUser(string UserName, string Password);
public record UserPassword(string Password);

/// <summary>
/// The other people who sign in on this computer.  Only the owner, who set up the books, manages them.
/// A removed user keeps their row without a password, so nobody else can take the name History shows.
/// </summary>
public static class UsersApi
{
    private static readonly Claim Owner = new("SmartLedger.Owner", "true");

    public static async Task<IdentityUser?> OwnerAsync(UserManager<IdentityUser> users)
    {
        if ((await users.GetUsersForClaimAsync(Owner)).FirstOrDefault() is { } owner) return owner;
        // Books set up when there could only be one person have exactly one, who becomes the owner.
        if (await users.Users.OrderBy(u => u.Id).Take(2).ToListAsync() is not [var only]) return null;
        // If two tabs ask at once, one is refused because the other just did it.
        await users.AddClaimAsync(only, Owner);
        return only;
    }

    public static void MapUsers(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/users");
        group.AddEndpointFilter(async (context, next) =>
        {
            var users = context.HttpContext.RequestServices.GetRequiredService<UserManager<IdentityUser>>();
            if ((await OwnerAsync(users))?.Id == users.GetUserId(context.HttpContext.User)) return await next(context);
            return Results.Problem(title: "Only the owner can manage users.", statusCode: 403, extensions: new Dictionary<string, object?> { ["code"] = "not-owner" });
        });

        group.MapGet("/", async (UserManager<IdentityUser> users) =>
        {
            var owner = await OwnerAsync(users);
            return (await users.Users.Where(u => u.PasswordHash != null).OrderBy(u => u.UserName).ToListAsync())
                .Select(u => new UserInfo(u.Id, u.UserName!, u.Id == owner?.Id)).ToList();
        });

        group.MapPost("/", async (NewUser input, UserManager<IdentityUser> users, LedgerDb db, ClaimsPrincipal me) =>
        {
            var name = input.UserName.Trim();
            if (await users.FindByNameAsync(name) is { } taken)
                throw new LedgerException(taken.PasswordHash is null ? "Someone who was removed had that name.  Choose a different one, so History stays clear." : "Someone already has that user name.");
            Check(await users.CreateAsync(new IdentityUser(name), input.Password));
            await LogAsync(db, me, "Created", $"User {name} added");
            return TypedResults.NoContent();
        });

        group.MapPost("/{id}/password", async (string id, UserPassword input, UserManager<IdentityUser> users, LedgerDb db, ClaimsPrincipal me) =>
        {
            var user = await OtherAsync(users, me, id, "Use Change password for your own.");
            // Checked first, so a password that's refused can't leave the account without one.
            foreach (var validator in users.PasswordValidators) Check(await validator.ValidateAsync(users, user, input.Password));
            user.PasswordHash = users.PasswordHasher.HashPassword(user, input.Password);
            user.AccessFailedCount = 0;
            user.LockoutEnd = null;
            // This saves, and signs out anyone still using the old password.
            Check(await users.UpdateSecurityStampAsync(user));
            await LogAsync(db, me, "Changed", $"Password reset for {user.UserName}");
            return TypedResults.NoContent();
        });

        group.MapDelete("/{id}", async (string id, UserManager<IdentityUser> users, LedgerDb db, ClaimsPrincipal me) =>
        {
            var user = await OtherAsync(users, me, id, "You can't remove yourself.");
            user.PasswordHash = null;
            Check(await users.UpdateSecurityStampAsync(user));
            await LogAsync(db, me, "Removed", $"User {user.UserName} removed");
            return TypedResults.NoContent();
        });
    }

    /// <summary>Someone who can still sign in, other than the person asking.</summary>
    private static async Task<IdentityUser> OtherAsync(UserManager<IdentityUser> users, ClaimsPrincipal me, string id, string ifSelf)
    {
        if (id == users.GetUserId(me)) throw new LedgerException(ifSelf);
        return await users.FindByIdAsync(id) is { PasswordHash: not null } user ? user : throw new RecordNotFoundException("user");
    }

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded) throw new LedgerException(string.Join("  ", result.Errors.Select(e => e.Description)));
    }

    private static async Task LogAsync(LedgerDb db, ClaimsPrincipal me, string action, string summary)
    {
        db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = me.UserName(), Action = action, EntityType = "User", Summary = summary });
        await db.SaveChangesAsync();
    }
}
