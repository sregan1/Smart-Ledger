using System.Security.Cryptography;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>A second place for backups, kept outside the books because it belongs to this computer.</summary>
public class BackupCopySettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public string Folder { get; set; } = "";
    /// <summary>Encrypted for this computer.  Empty when copies aren't locked.</summary>
    public string? ProtectedPassword { get; set; }
    public DateTime SetAt { get; set; }
    public DateTime? LastGoodAt { get; set; }
    /// <summary>The newest backup that was copied and checked.</summary>
    public string LastFile { get; set; } = "";
    public string LastError { get; set; } = "";
}

public partial class BackupService
{
    private const string LockedExtension = ".locked" + Extension;
    private const int DaysKept = 30, MonthsKept = 12;

    /// <summary>The newest one worth copying.  The ones made before a restore or update are only for undoing it.</summary>
    public BackupFile? Newest() => List().FirstOrDefault(b => b.Kind is BackupKind.Automatic or BackupKind.Manual);

    /// <summary>Throws with a reason a person can act on when the folder can't be used.</summary>
    public string CheckFolder(string folder)
    {
        folder = folder.Trim().Trim('"');
        if (folder == "") throw new LedgerException("Choose a folder first.");
        // Windows takes //server/share for a network folder too, and GetFullPath turns it into the usual \\server\share.
        if (!Path.IsPathFullyQualified(folder) || Path.GetFullPath(folder).StartsWith(@"\\", StringComparison.Ordinal)) throw new LedgerException("Choose a folder on this computer, such as one in OneDrive or on a USB drive.  Network folders aren't supported.");
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if ((folder + Path.DirectorySeparatorChar).StartsWith(paths.Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new LedgerException("That's where your books already are.  Choose somewhere else, so one problem can't take both.");
        return folder;
    }

    /// <summary>Copies a backup, then reads the copy back and checks it.  Nothing is kept under its real name until it passes.</summary>
    public async Task CopyAsync(BackupFile backup, string folder, string? password)
    {
        folder = CheckFolder(folder);
        var source = PathOf(backup.Name);
        var final = Path.Combine(folder, password is null ? backup.Name : Path.ChangeExtension(backup.Name, null) + LockedExtension);
        var partial = $"{final}.{Guid.NewGuid():N}.partial";
        var check = Path.Combine(paths.Root, $"check-{Guid.NewGuid():N}.db");
        try
        {
            // It's made once, when chosen.  A USB drive that isn't plugged in shouldn't turn into a new folder.
            if (!Directory.Exists(folder)) throw new LedgerException($"{folder} isn't there right now.  If it's on a USB drive, plug it in.");
            await using (var from = File.OpenRead(source))
            await using (var to = new FileStream(partial, FileMode.CreateNew, FileAccess.Write))
            {
                if (password is null) await from.CopyToAsync(to); else BackupLock.Lock(from, to, password);
                to.Flush(flushToDisk: true);
            }

            await using (var from = File.OpenRead(partial))
            await using (var to = File.Create(check))
                if (password is null) await from.CopyToAsync(to); else BackupLock.Unlock(from, to, password);
            if (!Enumerable.SequenceEqual(await HashAsync(source), await HashAsync(check))) throw new LedgerException("The copy came out different from the original, so it wasn't kept.  The drive may be failing.");
            CheckIsBackup(check);
            await using (var db = Open(check))
            {
                var report = await new ReportService(db).VerifyAsync();
                if (!report.Passed) throw new LedgerException("The copy didn't pass its checks, so it wasn't kept.  Choose Verify books to see why.");
            }
            File.Move(partial, final, overwrite: true);
            PruneCopies(folder);
        }
        catch (UnauthorizedAccessException) { throw new LedgerException("Smart Ledger isn't allowed to use that folder yet.  Choose it with Pick a folder, which gives it permission."); }
        catch (IOException e) when ((e.HResult & 0xFFFF) is 112 or 39) { throw new LedgerException("There isn't enough room there for a backup."); }
        catch (IOException e) { throw new LedgerException($"The copy couldn't be saved.  {e.Message}"); }
        finally
        {
            try { File.Delete(partial); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* The drive may be gone. */ }
            foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" }) File.Delete(check + suffix);
        }
    }

    /// <summary>Keeps the newest 30, and the newest from each of the last 12 months.  Only files with our own names are touched.</summary>
    private static void PruneCopies(string folder)
    {
        var copies = new DirectoryInfo(folder).GetFiles("SmartLedger-*" + Extension)
            .Select(f => (File: f, Info: Describe(new FileInfo(f.FullName.Replace(LockedExtension, Extension, StringComparison.Ordinal)), f.Length))).Where(c => c.Info is not null)
            .OrderByDescending(c => c.Info!.CreatedAt).ToList();
        var keep = copies.Take(DaysKept).Concat(copies.GroupBy(c => (c.Info!.CreatedAt.Year, c.Info.CreatedAt.Month)).Take(MonthsKept).Select(g => g.First())).Select(c => c.File.FullName).ToHashSet();
        foreach (var old in copies.Where(c => !keep.Contains(c.File.FullName))) old.File.Delete();
    }

    private static async Task<byte[]> HashAsync(string file) { await using var stream = File.OpenRead(file); return await SHA256.HashDataAsync(stream); }
}
