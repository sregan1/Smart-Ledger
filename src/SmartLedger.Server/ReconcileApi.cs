using System.Security.Claims;
using SmartLedger.Data;

namespace SmartLedger.Server;

public static class ReconcileApi
{
    public static void MapReconcile(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/reconciliations");
        group.MapGet("/", (ReconcileService service) => service.ListAsync());
        group.MapPost("/", (StartReconciliation input, ReconcileService service, ClaimsPrincipal user) => service.StartAsync(input, Name(user)));
        group.MapGet("/{id:int}", (int id, ReconcileService service) => service.GetAsync(id));
        group.MapPut("/{id:int}", (int id, SaveReconciliation input, ReconcileService service) => service.SaveAsync(id, input));
        group.MapPost("/{id:int}/finish", (int id, SaveReconciliation input, ReconcileService service, ClaimsPrincipal user) => service.FinishAsync(id, input, Name(user)));
        group.MapPost("/{id:int}/reopen", (int id, ReconcileService service, ClaimsPrincipal user) => service.ReopenAsync(id, Name(user)));
        group.MapDelete("/{id:int}", async (int id, ReconcileService service, ClaimsPrincipal user) => { await service.CancelAsync(id, Name(user)); return TypedResults.NoContent(); });
    }

    private static string Name(ClaimsPrincipal user) => user.Identity?.Name ?? "unknown";
}
