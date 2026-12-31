using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

public record PayRunSummary(int Id, DateOnly Date, string Memo, decimal Gross, decimal TakeHome, decimal Cost, bool IsVoid);
public record PayrollInfo(IReadOnlyList<PayRunSummary> Runs, PayrollOwed Owed, int? OwedAccountId);
public record PayRunInfo(int Id, bool IsVoid, string BankName, PayRunInput Input, decimal Gross, decimal ToPassOn, decimal Cost);

public static class PayrollApi
{
    public static void MapPayroll(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/payroll");
        group.MapGet("/", async (LedgerDb db) =>
        {
            var runs = await db.PayRuns.AsNoTracking().Include(r => r.Transaction).OrderByDescending(r => r.Transaction.Date).ThenByDescending(r => r.Id).ToListAsync();
            var (account, owed) = await PayrollService.OwedAsync(db);
            return new PayrollInfo([.. runs.Select(r => new PayRunSummary(r.Id, r.Transaction.Date, r.Transaction.Memo, Money.FromCents(r.Amounts.Gross), Money.FromCents(r.Amounts.TakeHome), Money.FromCents(r.Amounts.Cost), r.Transaction.IsVoid))], owed, account);
        });
        group.MapGet("/start", (PayrollService service) => service.StartAsync(DateOnly.FromDateTime(DateTime.Today)));
        group.MapGet("/{id:int}", (int id, LedgerDb db) => LoadAsync(db, id));
        group.MapPost("/preview", (PayRunInput input, PayrollService service) => service.PreviewAsync(input));
        group.MapPost("/", async (PayRunInput input, PayrollService service, LedgerDb db, ClaimsPrincipal user) => await LoadAsync(db, await service.CreateAsync(input, user.UserName())));
        group.MapPut("/{id:int}", async (int id, PayRunInput input, PayrollService service, LedgerDb db, ClaimsPrincipal user) => await LoadAsync(db, await service.UpdateAsync(id, input, user.UserName())));
        group.MapPost("/{id:int}/void", async (int id, VoidRequest input, PayrollService service, LedgerDb db, ClaimsPrincipal user) => await LoadAsync(db, await service.VoidAsync(id, input.Version, user.UserName(), input.OverrideReason)));
    }

    private static async Task<PayRunInfo> LoadAsync(LedgerDb db, int id)
    {
        var r = await db.PayRuns.AsNoTracking().Include(r => r.Transaction).Include(r => r.BankAccount).SingleOrDefaultAsync(r => r.Id == id) ?? throw new RecordNotFoundException("pay run");
        return new(id, r.Transaction.IsVoid, r.BankAccount.Name, PayrollService.ToInput(r), Money.FromCents(r.Amounts.Gross), Money.FromCents(r.AllAtOnce ? 0 : r.Amounts.ToPassOn), Money.FromCents(r.Amounts.Cost));
    }
}
