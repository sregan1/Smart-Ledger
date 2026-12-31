using System.Security.Claims;
using SmartLedger.Data;

namespace SmartLedger.Server;

public static class ProjectsApi
{
    public static void MapProjects(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/projects");
        group.MapGet("/", (ProjectService service) => service.ListAsync());
        group.MapGet("/{id:int}", (int id, ProjectService service) => service.GetAsync(id));
        group.MapPost("/", async (ProjectInput input, ProjectService service, ClaimsPrincipal user) => await service.GetAsync(await service.SaveAsync(null, input, user.UserName())));
        group.MapPut("/{id:int}", async (int id, ProjectInput input, ProjectService service, ClaimsPrincipal user) => await service.GetAsync(await service.SaveAsync(id, input, user.UserName())));
        group.MapDelete("/{id:int}", async (int id, ProjectService service, ClaimsPrincipal user) => { await service.DeleteAsync(id, user.UserName()); return TypedResults.NoContent(); });
    }
}
