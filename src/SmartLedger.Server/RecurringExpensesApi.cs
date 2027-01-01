using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

/// <param name="Next">The oldest date still waiting, or the next one to come.</param>
/// <param name="IsLate">It should have shown up on the bank or card by now.</param>
/// <param name="NewAmount">What the last one cost, when that's different and you haven't answered.</param>
public record RecurringExpenseSummary(int Id, string Name, string VendorName, string AccountName, Every Every, DateOnly? Next, decimal Total, bool IsActive, bool WaitForBank, bool IsLate, string Problem, decimal? NewAmount);
public record RecurringExpenseMade(DateOnly Date, int? ExpenseId, DateOnly? PaidOn, decimal Amount, bool IsVoid);
public record RecurringExpenseInfo(RecurringExpenseSummary Summary, RecurringExpenseInput Input, IReadOnlyList<string> Categories, IReadOnlyList<RecurringExpenseMade> Made);
public record AmountAnswer(bool FromNowOn);

public static class RecurringExpensesApi
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public static void MapRecurringExpenses(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/recurring-expenses");
        group.MapGet("/", async (LedgerDb db) => (await RecurringExpenseService.Query(db).AsNoTracking().OrderBy(r => r.Name).ToListAsync()).Select(Summary));
        group.MapGet("/{id:int}", (int id, LedgerDb db) => LoadAsync(db, id));
        group.MapPost("/", (RecurringExpenseInput input, RecurringExpenseService service, LedgerDb db, ClaimsPrincipal user) => SaveAsync(null, input, service, db, user));
        group.MapPut("/{id:int}", (int id, RecurringExpenseInput input, RecurringExpenseService service, LedgerDb db, ClaimsPrincipal user) => SaveAsync(id, input, service, db, user));
        group.MapDelete("/{id:int}", async (int id, RecurringExpenseService service, ClaimsPrincipal user) => { await service.DeleteAsync(id, user.UserName()); return TypedResults.NoContent(); });
        group.MapPost("/{id:int}/skip", async (int id, RecurringSkip input, RecurringExpenseService service, LedgerDb db, ClaimsPrincipal user) =>
        {
            await service.SkipAsync(id, input.Date, user.UserName());
            await service.RunAsync(Today, user.UserName(), id);
            db.ChangeTracker.Clear();
            return await LoadAsync(db, id);
        });
        group.MapPost("/{id:int}/amount", async (int id, AmountAnswer input, RecurringExpenseService service, LedgerDb db, ClaimsPrincipal user) =>
        {
            await service.SettleAmountAsync(id, input.FromNowOn, user.UserName());
            return await LoadAsync(db, id);
        });
    }

    private static async Task<RecurringExpenseInfo> SaveAsync(int? id, RecurringExpenseInput input, RecurringExpenseService service, LedgerDb db, ClaimsPrincipal user)
    {
        var saved = await service.SaveAsync(id, input, user.UserName());
        await service.RunAsync(Today, user.UserName(), saved);
        db.ChangeTracker.Clear();
        return await LoadAsync(db, saved);
    }

    private static RecurringExpenseSummary Summary(RecurringExpense r)
    {
        var next = r.IsActive ? RecurringExpenseService.NextOf(r) : null;
        return new(r.Id, r.Name, r.Vendor?.Name ?? "", r.Account.Name, r.Every, next, Money.FromCents(r.Cents), r.IsActive, r.WaitForBank, r.WaitForBank && next?.AddDays(ExpectedCharges.LateAfter) < Today, next <= Today ? r.Problem : "",
            RecurringExpenseService.ChangeOf(r) is { } cents ? Money.FromCents(cents) : null);
    }

    private static async Task<RecurringExpenseInfo> LoadAsync(LedgerDb db, int id)
    {
        var r = await RecurringExpenseService.Query(db).AsNoTracking().SingleOrDefaultAsync(r => r.Id == id) ?? throw new RecordNotFoundException("recurring expense");
        var names = await db.Accounts.ToDictionaryAsync(a => a.Id, a => a.Name);
        return new(Summary(r), new(r.Name, r.VendorId, r.AccountId, r.Memo, r.WaitForBank, r.Every, r.FirstDate, r.LastDate, r.IsActive, [.. r.Lines.Select(l => new RecurringExpenseLineInput(l.AccountId, l.Description, Money.FromCents(l.Cents), l.ProjectId, l.TagId))], r.Version),
            [.. r.Lines.Select(l => names[l.AccountId])],
            [.. r.Runs.OrderByDescending(x => x.Date).Select(x => new RecurringExpenseMade(x.Date, x.ExpenseId, x.Expense?.Transaction.Date, Money.FromCents(x.Expense?.Cents ?? 0), x.Expense?.Transaction.IsVoid ?? false))]);
    }
}
