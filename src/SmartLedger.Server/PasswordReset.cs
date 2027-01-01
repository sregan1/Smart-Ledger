using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace SmartLedger.Server;

/// <summary>
/// Run as "SmartLedger.Server.exe reset-password" by someone who can already open the data folder,
/// which after installing means a Windows administrator.
/// </summary>
public static class PasswordReset
{
    public const string Command = "reset-password";

    public static async Task<int> RunAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        List<IdentityUser> all;
        try { all = await users.Users.Where(u => u.PasswordHash != null).OrderBy(u => u.UserName).ToListAsync(); }
        catch (Microsoft.Data.Sqlite.SqliteException) { Console.WriteLine("Your books couldn't be opened.  Run this as an administrator, after setting up Smart Ledger."); return 1; }
        if (all.Count == 0) { Console.WriteLine("Smart Ledger hasn't been set up yet, so there's no password to reset."); return 1; }

        var user = all[0];
        if (all.Count > 1)
        {
            Console.Write($"User name ({string.Join(", ", all.Select(u => u.UserName))}): ");
            // Only from the list, so someone who was removed can't be brought back by mistake.
            var name = users.NormalizeName(Console.ReadLine()?.Trim() ?? "");
            user = all.SingleOrDefault(u => u.NormalizedUserName == name);
            if (user is null) { Console.WriteLine("There's no user with that name."); return 1; }
        }
        Console.WriteLine($"Choose a new password for {user.UserName}, at least 12 characters long.  It won't show as you type.");
        var password = Read("New password: ");
        if (Read("Type it again: ") != password) { Console.WriteLine("Those didn't match, so nothing was changed."); return 1; }

        // Checked first, so a password that's refused can't leave the account without one.
        foreach (var rule in users.PasswordValidators)
            if (await rule.ValidateAsync(users, user, password) is { Succeeded: false } refused) { Console.WriteLine(string.Join("  ", refused.Errors.Select(e => e.Description)) + "  Nothing was changed."); return 1; }
        user.PasswordHash = users.PasswordHasher.HashPassword(user, password);
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        // This saves, and signs out anyone still using the old password.
        var result = await users.UpdateSecurityStampAsync(user);
        Console.WriteLine(result.Succeeded ? "Your password was changed.  You can sign in with it now." : "The password couldn't be saved.  Try again.");
        return result.Succeeded ? 0 : 1;
    }

    private static string Read(string prompt)
    {
        Console.Write(prompt);
        if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
        var typed = new System.Text.StringBuilder();
        while (Console.ReadKey(intercept: true) is { Key: not ConsoleKey.Enter } key)
        {
            if (key.Key == ConsoleKey.Backspace) { if (typed.Length > 0) typed.Length--; }
            else if (!char.IsControl(key.KeyChar)) typed.Append(key.KeyChar);
        }
        Console.WriteLine();
        return typed.ToString();
    }
}
