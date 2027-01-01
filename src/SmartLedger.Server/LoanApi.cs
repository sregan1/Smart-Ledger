using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

/// <param name="InterestAccountId">Where a new loan's interest would usually go.</param>
public record LoanPage(IReadOnlyList<LoanSummary> Loans, int? InterestAccountId);
public record LoanPaid(int ExpenseId);
public record LoanCorrection(int Version, string? OverrideReason = null);

public static class LoanApi
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public static void MapLoans(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/loans");
        group.MapGet("/", async (LoanService service, LedgerDb db) =>
        {
            var costs = (await db.Accounts.AsNoTracking().Where(a => a.IsActive).OrderBy(a => a.Number).ToListAsync()).Where(a => AccountRules.ClassOf(a.Type) == AccountClass.Expense).ToList();
            return new LoanPage([.. (await service.AllAsync(Today)).Select(l => l.Summary)], (costs.FirstOrDefault(a => a.TaxLine == TaxLine.Interest) ?? costs.FirstOrDefault(a => a.Name.Contains("Interest", StringComparison.OrdinalIgnoreCase)))?.Id);
        });
        group.MapGet("/{id:int}", (int id, LoanService service) => service.GetAsync(id, Today));
        group.MapPost("/", async (LoanInput input, LoanService service, ClaimsPrincipal user) => await service.GetAsync(await service.SaveAsync(null, input, user.UserName()), Today));
        group.MapPut("/{id:int}", async (int id, LoanInput input, LoanService service, ClaimsPrincipal user) => await service.GetAsync(await service.SaveAsync(id, input, user.UserName()), Today));
        group.MapDelete("/{id:int}", async (int id, LoanService service, ClaimsPrincipal user) => { await service.DeleteAsync(id, user.UserName()); return TypedResults.NoContent(); });
        group.MapGet("/{id:int}/split", (int id, DateOnly date, decimal amount, LoanService service) => service.SplitAsync(id, date, amount));
        group.MapPost("/{id:int}/payments/preview", (int id, LoanPaymentInput input, LoanService service) => service.PreviewAsync(id, input));
        group.MapPost("/{id:int}/payments", async (int id, LoanPaymentInput input, LoanService service, ClaimsPrincipal user) => new LoanPaid(await service.PayAsync(id, input, user.UserName())));
        group.MapPost("/{id:int}/statement", async (int id, LoanStatementInput input, LoanService service, ClaimsPrincipal user) => { await service.CompareAsync(id, input, user.UserName(), Today); return await service.GetAsync(id, Today); });
        group.MapPost("/{id:int}/correct", async (int id, LoanCorrection input, LoanService service, ClaimsPrincipal user) => { await service.CorrectAsync(id, input.Version, user.UserName(), input.OverrideReason); return await service.GetAsync(id, Today); });
    }
}
