using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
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
            return TypedResults.File(YearEndApi.Pack(reports), "application/zip", FileName(name));
        });
        sets.MapGet("/{id:int}/email", async (int id, LedgerDb db, SavedReportService service, EmailSender sender, EmailSecrets secrets) =>
            await EmailApi.DraftAsync(await SubjectAsync(db, service, id), await EmailApi.WordingAsync(db, EmailKind.Reports), sender, secrets));
        sets.MapPost("/{id:int}/email", async (int id, EmailRequest input, LedgerDb db, SavedReportService service, EmailSender sender, ClaimsPrincipal user) =>
        {
            var about = await SubjectAsync(db, service, id);
            var record = new EmailRecord { ReportSet = about.Name };
            await EmailApi.SendAsync(db, sender, record, about, input, user.UserName(), "ReportSet", id);
            // Filled in next time.  One already there isn't replaced, because a set can go to anyone.
            if (about.Customer.Email == "") await db.Company.ExecuteUpdateAsync(u => u.SetProperty(c => c.AccountantEmail, record.To));
            return TypedResults.NoContent();
        });
    }

    private static string FileName(string name) => SalesApi.FileName($"{name} {Today:yyyy-MM-dd}").Replace(".pdf", ".zip");

    private static async Task<EmailApi.Subject> SubjectAsync(LedgerDb db, SavedReportService service, int id)
    {
        var name = (await service.SetsAsync()).SingleOrDefault(s => s.Id == id)?.Name ?? throw new RecordNotFoundException("set of reports");
        var company = await db.Company.AsNoTracking().SingleAsync();
        return new(name, 0, new() { Name = "Accountant", Email = company.AccountantEmail }, FileName(name), new() { ["CompanyName"] = company.Name, ["Reports"] = name, ["Date"] = EmailApi.Long(Today) },
            async () => YearEndApi.Pack((await service.RunSetAsync(id, Today)).Reports));
    }
}
