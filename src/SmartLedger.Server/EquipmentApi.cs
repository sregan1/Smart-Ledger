using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

public record EquipmentSummary(int Id, string Name, DateOnly BoughtOn, decimal Cost, decimal WrittenOff, decimal Left, DateOnly? GoneOn);
/// <param name="Years">Fiscal years with a write-off, or that can have one, newest first.</param>
public record EquipmentPage(IReadOnlyList<EquipmentSummary> Items, IReadOnlyList<UnlistedEquipment> Unlisted, EquipmentTotals Totals, IReadOnlyList<WriteOffYearSummary> Years, int? WriteOffAccountId, int? CostAccountId);
public record WriteOffYearSummary(int Year, DateOnly End, decimal? Recorded);
public record EquipmentWriteOff(int Year, DateOnly End, decimal Amount);
public record EquipmentInfo(EquipmentSummary Summary, EquipmentInput Input, TransactionType SourceType, DateOnly SourceDate, IReadOnlyList<EquipmentWriteOff> WriteOffs, decimal? Received, decimal? Gain);
public record DisposalPreview(decimal Left, decimal Gain);

public static class EquipmentApi
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public static void MapEquipment(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/equipment");
        group.MapGet("/", async (LedgerDb db) =>
        {
            var items = await EquipmentService.Query(db).AsNoTracking().OrderBy(e => e.BoughtOn).ThenBy(e => e.Id).ToListAsync();
            var company = await db.Company.AsNoTracking().Select(c => new { c.FiscalYearStartMonth, c.BooksBegin }).SingleAsync();
            var recorded = (await db.Transactions.AsNoTracking().Include(t => t.Lines).Where(t => t.Type == TransactionType.WriteOff && !t.IsVoid).ToListAsync()).ToDictionary(t => t.Date, t => Money.FromCents(t.Lines.Where(l => l.Cents > 0).Sum(l => l.Cents)));
            var years = new List<WriteOffYearSummary>();
            for (var start = ReportService.FiscalYearStart(Today, company.FiscalYearStartMonth); items.Count > 0 && years.Count < 50 && start.AddYears(1) > company.BooksBegin; start = start.AddYears(-1))
            {
                var end = start.AddYears(1).AddDays(-1);
                if (end <= Today) years.Add(new(start.Year, end, recorded.TryGetValue(end, out var amount) ? amount : null));
            }
            var accounts = await db.Accounts.AsNoTracking().Where(a => a.IsActive).OrderBy(a => a.Number).ToListAsync();
            return new EquipmentPage([.. items.Select(Summary)], await EquipmentService.UnlistedAsync(db), await EquipmentService.TotalsAsync(db), years,
                accounts.FirstOrDefault(ReportService.IsWriteOff)?.Id, (accounts.FirstOrDefault(a => a.TaxLine == TaxLine.Depreciation) ?? accounts.FirstOrDefault(a => AccountRules.ClassOf(a.Type) == AccountClass.Expense && a.Name.Contains("Depreciation", StringComparison.OrdinalIgnoreCase)))?.Id);
        });
        group.MapGet("/{id:int}", (int id, LedgerDb db) => LoadAsync(db, id));
        group.MapPost("/", async (EquipmentInput input, EquipmentService service, LedgerDb db, ClaimsPrincipal user) => await LoadAsync(db, await service.SaveAsync(null, input, user.UserName())));
        group.MapPut("/{id:int}", async (int id, EquipmentInput input, EquipmentService service, LedgerDb db, ClaimsPrincipal user) => await LoadAsync(db, await service.SaveAsync(id, input, user.UserName())));
        group.MapDelete("/{id:int}", async (int id, EquipmentService service, ClaimsPrincipal user) => { await service.DeleteAsync(id, user.UserName()); return TypedResults.NoContent(); });
        group.MapPost("/{id:int}/dispose/preview", async (int id, DisposalInput input, EquipmentService service) => { var (left, gain) = await service.PreviewDisposalAsync(id, input); return new DisposalPreview(left, gain); });
        group.MapPost("/{id:int}/dispose", async (int id, DisposalInput input, EquipmentService service, LedgerDb db, ClaimsPrincipal user) => { await service.DisposeAsync(id, input, user.UserName()); return await LoadAsync(db, id); });
        group.MapPost("/{id:int}/undo", async (int id, VoidRequest input, EquipmentService service, LedgerDb db, ClaimsPrincipal user) => { await service.UndoDisposalAsync(id, input.Version, user.UserName(), input.OverrideReason); return await LoadAsync(db, id); });

        var years = api.MapGroup("/write-offs/{year:int}");
        years.MapGet("", (int year, EquipmentService service) => service.YearAsync(year, Today));
        years.MapPut("", async (int year, WriteOffInput input, EquipmentService service, ClaimsPrincipal user) => { await service.SaveYearAsync(year, input, user.UserName(), Today); return await service.YearAsync(year, Today); });
        years.MapPost("/void", async (int year, VoidRequest input, EquipmentService service, ClaimsPrincipal user) => { await service.VoidYearAsync(year, input.Version, user.UserName(), input.OverrideReason); return TypedResults.NoContent(); });
    }

    private static EquipmentSummary Summary(Equipment e) => new(e.Id, e.Name, e.BoughtOn, Money.FromCents(e.CostCents), Money.FromCents(e.WrittenOff), e.IsGone ? 0 : Money.FromCents(e.Left), e.IsGone ? e.Disposal!.Date : null);

    private static async Task<EquipmentInfo> LoadAsync(LedgerDb db, int id)
    {
        var e = await EquipmentService.Query(db).AsNoTracking().SingleOrDefaultAsync(e => e.Id == id) ?? throw new RecordNotFoundException("item");
        return new(Summary(e), new(e.Name, e.BoughtOn, Money.FromCents(e.CostCents), e.SourceId, e.AssetAccountId, e.WriteOffAccountId, e.CostAccountId, e.LifeYears, Money.FromCents(e.EndValueCents), Money.FromCents(e.EarlierCents), e.Notes, e.Version), e.Source.Type, e.Source.Date,
            [.. e.WriteOffs.Where(w => !w.Transaction.IsVoid).OrderByDescending(w => w.Transaction.Date).Select(w => new EquipmentWriteOff(w.Transaction.Date.AddYears(-1).AddDays(1).Year, w.Transaction.Date, Money.FromCents(w.Cents)))],
            e.IsGone ? Money.FromCents(e.ProceedsCents) : null, e.IsGone ? Money.FromCents(e.ProceedsCents - e.Left) : null);
    }
}
