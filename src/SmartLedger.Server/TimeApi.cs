using System.Security.Claims;
using SmartLedger.Data;

namespace SmartLedger.Server;

public record TimeRounding(int Minutes);
public record TimerState(TimerInfo? Timer);

public static class TimeApi
{
    public static void MapTime(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/time");
        group.MapGet("/", (DateOnly? from, DateOnly? to, int? projectId, TimeService service) => service.ListAsync(from, to, projectId));
        group.MapPost("/", async (TimeInput input, TimeService service, ClaimsPrincipal user) => { await service.SaveAsync(null, input, user.UserName()); return TypedResults.NoContent(); });
        group.MapPut("/{id:int}", async (int id, TimeInput input, TimeService service, ClaimsPrincipal user) => { await service.SaveAsync(id, input, user.UserName()); return TypedResults.NoContent(); });
        group.MapDelete("/{id:int}", async (int id, TimeService service, ClaimsPrincipal user) => { await service.DeleteAsync(id, user.UserName()); return TypedResults.NoContent(); });
        group.MapPut("/cell", async (WeekCell input, TimeService service, ClaimsPrincipal user) => { await service.SaveCellAsync(input, user.UserName()); return TypedResults.NoContent(); });

        group.MapGet("/timer", async (TimeService service) => new TimerState(await service.TimerAsync(DateTime.UtcNow)));
        group.MapPost("/timer", async (TimerInput input, TimeService service) => { await service.StartAsync(input, DateTime.UtcNow); return TypedResults.NoContent(); });
        group.MapPost("/timer/stop", async (TimerStop input, TimeService service, ClaimsPrincipal user) => { await service.StopAsync(input, DateTime.UtcNow, user.UserName()); return TypedResults.NoContent(); });
        group.MapDelete("/timer", async (TimeService service) => { await service.DiscardAsync(); return TypedResults.NoContent(); });

        group.MapGet("/rounding", async (TimeService service) => new TimeRounding(await service.RoundingAsync()));
        group.MapPut("/rounding", async (TimeRounding input, TimeService service, ClaimsPrincipal user) => { await service.SetRoundingAsync(input.Minutes, user.UserName()); return TypedResults.NoContent(); });
    }
}
