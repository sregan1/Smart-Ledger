using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using SmartLedger.Data;

namespace SmartLedger.Server;

/// <summary>Older invoices and expenses from QuickBooks.</summary>
public static class QuickBooksApi
{
    /// <summary>Ten years of a small company's transactions is around 10 MB.</summary>
    private const long MaxBytes = 100 * 1024 * 1024;

    public static void MapQuickBooks(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/quickbooks");
        group.MapGet("/", (QuickBooksService service) => service.ListAsync());
        group.MapPost("/", async (HistoryRequest input, QuickBooksService service, BackupService backups, ClaimsPrincipal user) =>
        {
            if (input.Apply) backups.Create(BackupKind.BeforeImport);
            return await service.RunAsync(input, Name(user));
        }).WithMetadata(new RequestSizeLimitAttribute(MaxBytes));
        group.MapDelete("/{id:int}", async (int id, string? overrideReason, QuickBooksService service, BackupService backups, ClaimsPrincipal user) =>
        {
            backups.Create(BackupKind.BeforeImport);
            await service.RemoveAsync(id, Name(user), overrideReason);
            return TypedResults.NoContent();
        });
    }

    private static string Name(ClaimsPrincipal user) => user.Identity?.Name ?? "unknown";
}
