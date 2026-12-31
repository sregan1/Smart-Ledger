using SmartLedger.Data;

namespace SmartLedger.Server;

/// <summary>The guide for moving from QuickBooks.</summary>
public static class MovingApi
{
    public record FinishInput(bool Finished);

    public static void MapMoving(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/move");
        group.MapGet("/", (MovingService service) => service.GetAsync());
        group.MapGet("/next", (MovingService service) => service.NextAsync());
        group.MapPut("/step", async (MoveStepInput input, MovingService service) => { await service.MarkAsync(input); return await service.GetAsync(); });
        group.MapPut("/figure", async (MoveFigureInput input, MovingService service) => { await service.SaveFigureAsync(input); return await service.GetAsync(); });
        group.MapPut("/finished", async (FinishInput input, MovingService service) => { await service.FinishAsync(input.Finished); return await service.GetAsync(); });
    }
}
