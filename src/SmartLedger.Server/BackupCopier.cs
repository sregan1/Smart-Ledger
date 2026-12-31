using Microsoft.AspNetCore.DataProtection;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

/// <param name="Folder">Empty when no second place is chosen.</param>
/// <param name="NeedsPassword">It was set up on another computer, so the password has to be typed again.</param>
/// <param name="IsLate">No good copy in a week.</param>
/// <param name="SameDrive">On the drive that holds the books.  Only useful when something syncs it elsewhere.</param>
public record BackupCopyInfo(string Folder, bool IsLocked, bool NeedsPassword, DateTime? LastGoodAt, string LastError, bool IsLate, bool SameDrive, bool LooksSynced);
/// <param name="Password">Leave empty to keep the one already set.</param>
public record BackupCopyInput(string Folder, bool IsLocked, string? Password);

/// <summary>Keeps a second copy of your backups somewhere else.</summary>
public class BackupCopier(AppDb app, BackupService backups, DataPaths paths, Site site, IDataProtectionProvider protection, ILogger<BackupCopier> log)
{
    private static readonly TimeSpan Late = TimeSpan.FromDays(7);
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);
    private readonly IDataProtector protector = protection.CreateProtector("SmartLedger.BackupCopy.v1");

    private async Task<BackupCopySettings> SettingsAsync() => await app.BackupCopy.SingleOrDefaultAsync() ?? new();

    private string? Reveal(string? stored)
    {
        if (stored is null) return null;
        try { return protector.Unprotect(stored); }
        catch (CryptographicException) { return null; }
    }

    public async Task<BackupCopyInfo> GetAsync()
    {
        var s = await SettingsAsync();
        return new(s.Folder, s.ProtectedPassword is not null, s.ProtectedPassword is not null && Reveal(s.ProtectedPassword) is null,
            // The database forgets that this is UTC, and the browser would show the wrong hour.
            s.LastGoodAt is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null, s.LastError,
            s.Folder != "" && DateTime.UtcNow - (s.LastGoodAt ?? s.SetAt) > Late, s.Folder != "" && string.Equals(Path.GetPathRoot(s.Folder), Path.GetPathRoot(paths.Root), StringComparison.OrdinalIgnoreCase),
            new[] { "OneDrive", "Dropbox", "Google Drive", "iCloud", "My Drive", @"\Box" }.Any(n => s.Folder.Contains(n, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>For the month-end checklist, and for Home when copies stop working.  Empty for the practice company.</summary>
    public async Task<BookTask?> TaskAsync()
    {
        if (site.IsPractice) return null;
        var info = await GetAsync();
        return new(TaskKind.BackupCopy, info.Folder == "" || info.IsLate ? 1 : 0, 0, info.Folder == "" ? [] : [info.Folder]);
    }

    /// <summary>Tries the folder with a real backup before remembering it.</summary>
    public async Task<BackupCopyInfo> SetAsync(BackupCopyInput input)
    {
        var folder = backups.CheckFolder(input.Folder);
        var s = await SettingsAsync();
        string? password = null;
        if (input.IsLocked)
        {
            password = string.IsNullOrEmpty(input.Password) ? Reveal(s.ProtectedPassword) : input.Password;
            if (password is null) throw new LedgerException("Choose a password for your backup copies.");
            if (password.Length < 12) throw new LedgerException("Use at least 12 characters.  A few unrelated words are easy to remember and hard to guess.");
        }
        try { Directory.CreateDirectory(folder); }
        catch (UnauthorizedAccessException) { throw new LedgerException("Smart Ledger isn't allowed to use that folder yet.  Choose it with Pick a folder, which gives it permission."); }
        catch (IOException) { throw new LedgerException("That folder couldn't be opened.  Check its name, and that the drive is plugged in."); }

        await OneAtATime.WaitAsync();
        try
        {
            // A fresh one, so what you see working is today's books.
            var newest = backups.Create(BackupKind.Manual);
            await backups.CopyAsync(newest, folder, password);
            if (app.Entry(s).State == EntityState.Detached) app.BackupCopy.Add(s);
            (s.Folder, s.ProtectedPassword, s.SetAt, s.LastGoodAt, s.LastFile, s.LastError) = (folder, password is null ? null : protector.Protect(password), DateTime.UtcNow, DateTime.UtcNow, newest.Name, "");
            await app.SaveChangesAsync();
        }
        finally { OneAtATime.Release(); }
        return await GetAsync();
    }

    /// <summary>Copies the newest backup if it isn't there yet.  A problem is remembered, not thrown, because the backup itself is fine.</summary>
    /// <param name="again">Copy it even if it was copied before.</param>
    public async Task CatchUpAsync(bool again = false)
    {
        await OneAtATime.WaitAsync();
        try
        {
            var s = await SettingsAsync();
            if (site.IsPractice || s.Folder == "" || backups.Newest() is not { } newest || !again && newest.Name == s.LastFile) return;
            try
            {
                var password = Reveal(s.ProtectedPassword);
                if (s.ProtectedPassword is not null && password is null) throw new LedgerException("The password for your backup copies can't be read on this computer.  Choose Change, and type it again.");
                await backups.CopyAsync(newest, s.Folder, password);
                (s.LastGoodAt, s.LastFile, s.LastError) = (DateTime.UtcNow, newest.Name, "");
            }
            catch (Exception e)
            {
                log.LogWarning(e, "The backup couldn't be copied to its second folder.");
                s.LastError = e is LedgerException ? e.Message : "Something unexpected went wrong.  It will be tried again.";
            }
            await app.SaveChangesAsync();
        }
        finally { OneAtATime.Release(); }
    }

    public async Task StopAsync()
    {
        if (await app.BackupCopy.SingleOrDefaultAsync() is { } s) app.BackupCopy.Remove(s);
        await app.SaveChangesAsync();
    }
}
