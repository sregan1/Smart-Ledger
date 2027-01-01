using System.Security.Claims;
using SmartLedger.Data;

namespace SmartLedger.Server;

public static class CleanUpApi
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public static void MapCleanUp(this RouteGroupBuilder api)
    {
        api.MapGet("/clean-up", (CleanUpService service) => service.GetAsync(Today));
        api.MapPut("/clean-up", async (CleanUpMark input, CleanUpService service, ClaimsPrincipal user) =>
        {
            await service.MarkAsync(input, Today, user.UserName());
            return await service.GetAsync(Today);
        });
    }
}
