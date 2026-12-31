using System.Security.Claims;
using SmartLedger.Data;

namespace SmartLedger.Server;

public record BooksBeginUpdate(DateOnly BooksBegin);

public static class StartingApi
{
    public static void MapStarting(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/starting-balances");
        group.MapGet("/", (StartingService service) => service.GetAsync());
        group.MapPut("/", async (StartingInput input, StartingService service, ClaimsPrincipal user) => { await service.SaveAsync(input, Name(user)); return await service.GetAsync(); });
        group.MapPost("/invoices", async (StartingInvoiceInput input, StartingService service, ClaimsPrincipal user) => { await service.AddInvoiceAsync(input, Name(user)); return await service.GetAsync(); });
        group.MapPut("/date", async (BooksBeginUpdate input, StartingService service, ClaimsPrincipal user) => { await service.ChangeDateAsync(input.BooksBegin, Name(user)); return await service.GetAsync(); });
    }

    private static string Name(ClaimsPrincipal user) => user.Identity?.Name ?? "unknown";
}
