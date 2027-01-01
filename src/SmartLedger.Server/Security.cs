using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

public static class DataFolder
{
    private const UnixFileMode OnlyMe = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>One for the whole PC on Windows, where a service runs it.  On a Mac, each person has their own.</summary>
    public static string Usual => Path.Combine(Environment.GetFolderPath(OperatingSystem.IsWindows() ? Environment.SpecialFolder.CommonApplicationData : Environment.SpecialFolder.LocalApplicationData), "SmartLedger");

    /// <summary>Takes away the permissions given here from every file this program makes, wherever it is.</summary>
    [DllImport("libc", EntryPoint = "umask")]
    private static extern uint Withhold(uint permissions);

    /// <summary>Creates the data folder, closed to other users of the computer.</summary>
    public static void Prepare(DataPaths paths)
    {
        // Everything for the group and for everyone else.  This covers copies of backups in other folders too.
        if (!OperatingSystem.IsWindows()) Withhold(0b000_111_111);
        if (!Directory.Exists(paths.Root))
        {
            if (OperatingSystem.IsWindows())
            {
                var security = new DirectorySecurity();
                security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                using var me = WindowsIdentity.GetCurrent();
                foreach (var who in new[] { me.User!, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) })
                    security.AddAccessRule(new FileSystemAccessRule(who, FileSystemRights.FullControl,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                new DirectoryInfo(paths.Root).Create(security);
            }
            else
            {
                Directory.CreateDirectory(paths.Root, OnlyMe);
            }
        }
        // It may have been copied here from another Mac, or made by hand.
        else if (!OperatingSystem.IsWindows() && File.GetUnixFileMode(paths.Root) != OnlyMe) File.SetUnixFileMode(paths.Root, OnlyMe);
        Directory.CreateDirectory(paths.Keys);
        Directory.CreateDirectory(paths.Backups);
    }
}

public class SecurityHeaders(RequestDelegate next)
{
    private const string Policy = "default-src 'self'; img-src 'self' data: blob:; style-src 'self' 'unsafe-inline'; base-uri 'none'; form-action 'self'; ";

    /// <summary>For a PDF shown inside one of Smart Ledger's own pages.  Other websites still can't hold it.</summary>
    public static void AllowOwnFrame(IHeaderDictionary headers) => headers.ContentSecurityPolicy = Policy + "object-src 'self'; frame-ancestors 'self'";

    public Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy = Policy + "object-src 'none'; frame-ancestors 'none'";
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "no-referrer";
        if (context.Request.Path.StartsWithSegments("/api")) headers.CacheControl = "no-store";
        return next(context);
    }
}

/// <summary>
/// Stops other websites from sending changes on the user's behalf, and holds requests while a
/// restore replaces the books.
/// </summary>
public class RequestProtection(RequestDelegate next)
{
    public const string HeaderName = "X-SmartLedger-Token";

    public async Task InvokeAsync(HttpContext context, IAntiforgery antiforgery, BooksGate gate)
    {
        if (!context.Request.Path.StartsWithSegments("/api")) { await next(context); return; }

        var method = context.Request.Method;
        if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) && !HttpMethods.IsOptions(method)
            && !await antiforgery.IsRequestValidAsync(context))
        {
            await Results.Problem(title: "Your session is out of date.  Reload the page and try again.", statusCode: 400,
                extensions: new Dictionary<string, object?> { ["code"] = "stale-session" }).ExecuteAsync(context);
            return;
        }

        // A restore locks the books itself, so it can't also hold a share.
        if (context.GetEndpoint()?.Metadata.GetMetadata<LocksBooks>() is not null) { await next(context); return; }
        using (await gate.ShareAsync(context.RequestAborted)) await next(context);
    }
}

public class LocksBooks;

/// <summary>Turns broken bookkeeping rules into messages people can act on.</summary>
public class LedgerErrors : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancel)
    {
        // A request the server can't read, or one that's too large, is the sender's problem, not a crash.
        if (exception is BadHttpRequestException bad)
        {
            await Results.Problem(title: bad.StatusCode == 413 ? "That's too large to send." : "That request couldn't be read.  Reload the page and try again.",
                statusCode: bad.StatusCode, extensions: new Dictionary<string, object?> { ["code"] = "bad-request" }).ExecuteAsync(context);
            return true;
        }
        if (exception is not LedgerException) return false;
        var (status, code) = exception switch
        {
            ClosedPeriodException => (409, "closed-period"),
            StaleRecordException => (409, "stale-record"),
            LockedBackupException => (400, "locked-backup"),
            RecordNotFoundException => (404, "not-found"),
            _ => (400, "rule"),
        };
        await Results.Problem(title: exception.Message, statusCode: status,
            extensions: new Dictionary<string, object?> { ["code"] = code }).ExecuteAsync(context);
        return true;
    }
}

/// <summary>Backs up once a day, whenever the program is running.</summary>
public class DailyBackup(BackupService backups, IServiceScopeFactory scopes, ILogger<DailyBackup> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(30));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                // Before you've set up your company there's nothing worth keeping.
                if (!await scope.ServiceProvider.GetRequiredService<LedgerDb>().Company.AnyAsync(stop)) continue;
                var latest = backups.List().FirstOrDefault(b => b.Kind == BackupKind.Automatic);
                if (latest?.CreatedAt.ToLocalTime().Date != DateTime.Today) backups.Create(BackupKind.Automatic);
                await scope.ServiceProvider.GetRequiredService<BackupCopier>().CatchUpAsync();
            }
            catch (Exception e) { log.LogError(e, "The daily backup failed.  It will be tried again in 30 minutes."); }
        } while (await WaitAsync(timer, stop));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken stop)
    {
        try { return await timer.WaitForNextTickAsync(stop); }
        catch (OperationCanceledException) { return false; }
    }
}
