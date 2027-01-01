using System.Security.Claims;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

/// <summary>Older invoices and expenses from QuickBooks.</summary>
public static class QuickBooksApi
{
    /// <summary>Ten years of a small company's transactions is around 10 MB.</summary>
    private const long MaxBytes = 100 * 1024 * 1024;
    /// <summary>Portable files are packed tightly, so this is a very large company.</summary>
    private const long MaxFileBytes = 300 * 1024 * 1024;

    public static void MapQuickBooks(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/quickbooks");
        group.MapGet("/", (QuickBooksService service) => service.ListAsync());
        group.MapPost("/", async (HistoryRequest input, QuickBooksService service, BackupService backups, ClaimsPrincipal user) =>
        {
            if (input.Apply) backups.Create(BackupKind.BeforeImport);
            return await service.RunAsync(input, Name(user));
        }).WithMetadata(new RequestSizeLimitAttribute(MaxBytes));
        // The body is the file itself.  It's read and then dropped; what was in it stays in memory for a while.
        group.MapPost("/file", async (string name, HttpRequest request, PortableService service) =>
        {
            using var body = new MemoryStream();
            await request.Body.CopyToAsync(body);
            return await service.OpenAsync(name, body.ToArray());
        }).WithMetadata(new RequestSizeLimitAttribute(MaxFileBytes));
        // From QuickBooks Online: one .zip, or several Excel files.  They're read the same way, and dropped.
        group.MapPost("/online", async (HttpRequest request, PortableService service) =>
        {
            if (!request.HasFormContentType) throw new LedgerException("Choose the file QuickBooks Online gave you.");
            var chosen = (await request.ReadFormAsync(new FormOptions { MultipartBodyLengthLimit = MaxFileBytes })).Files;
            var files = new List<(string, byte[])>();
            foreach (var f in chosen)
            {
                using var copy = new MemoryStream();
                await f.CopyToAsync(copy);
                files.Add((Path.GetFileName(f.FileName), copy.ToArray()));
            }
            return await service.OpenAsync(files.Count == 1 ? files[0].Item1 : "QuickBooks Online files", OnlineFiles.Read(files));
        }).WithMetadata(new RequestSizeLimitAttribute(MaxFileBytes));
        group.MapGet("/file/{id}", (string id, PortableService service) => service.InfoAsync(id));
        group.MapPost("/file/{id}/lists", async (string id, PortableListsInput input, PortableService service, BackupService backups, ClaimsPrincipal user) =>
        {
            backups.Create(BackupKind.BeforeImport);
            await service.AddListsAsync(id, input, Name(user));
            return await service.InfoAsync(id);
        });
        group.MapPost("/file/{id}/balances", (string id, PortableBalancesInput input, PortableService service, ClaimsPrincipal user) => service.BalancesAsync(id, input, Name(user)));
        group.MapDelete("/{id:int}", async (int id, string? overrideReason, QuickBooksService service, BackupService backups, ClaimsPrincipal user) =>
        {
            backups.Create(BackupKind.BeforeImport);
            await service.RemoveAsync(id, Name(user), overrideReason);
            return TypedResults.NoContent();
        });
    }

    private static string Name(ClaimsPrincipal user) => user.Identity?.Name ?? "unknown";
}
