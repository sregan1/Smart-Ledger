using System.Security.Claims;
using SmartLedger.Data;

namespace SmartLedger.Server;

public record SavedReports(IReadOnlyList<SavedReportInfo> Reports, IReadOnlyList<ReportSetInfo> Sets);
public record SavedId(int Id);

public static class SavedReportsApi
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public static void MapSavedReports(this RouteGroupBuilder api)
    {
        var saved = api.MapGroup("/saved-reports");
        saved.MapGet("/", async (SavedReportService service) => new SavedReports(await service.ListAsync(Today), await service.SetsAsync()));
        saved.MapPost("/", async (SavedReportInput input, SavedReportService service, ClaimsPrincipal user) => new SavedId(await service.SaveAsync(null, input, user.UserName())));
        saved.MapPut("/{id:int}", async (int id, SavedReportInput input, SavedReportService service, ClaimsPrincipal user) => new SavedId(await service.SaveAsync(id, input, user.UserName())));
        saved.MapDelete("/{id:int}", async (int id, SavedReportService service, ClaimsPrincipal user) => { await service.DeleteAsync(id, user.UserName()); return TypedResults.NoContent(); });

        var sets = api.MapGroup("/report-sets");
        sets.MapPost("/", async (ReportSetInput input, SavedReportService service, ClaimsPrincipal user) => { await service.SaveSetAsync(null, input, user.UserName()); return TypedResults.NoContent(); });
        sets.MapPut("/{id:int}", async (int id, ReportSetInput input, SavedReportService service, ClaimsPrincipal user) => { await service.SaveSetAsync(id, input, user.UserName()); return TypedResults.NoContent(); });
        sets.MapDelete("/{id:int}", async (int id, SavedReportService service, ClaimsPrincipal user) => { await service.DeleteSetAsync(id, user.UserName()); return TypedResults.NoContent(); });
        sets.MapGet("/{id:int}/download", async (int id, SavedReportService service) =>
        {
            var (name, reports) = await service.RunSetAsync(id, Today);
            return TypedResults.File(YearEndApi.Pack(reports), "application/zip", SalesApi.FileName($"{name} {Today:yyyy-MM-dd}").Replace(".pdf", ".zip"));
        });
    }
}
