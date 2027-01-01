using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

/// <param name="Waiting">Dates that have come and still have no invoice.</param>
public record RecurringSummary(int Id, string Name, int CustomerId, string CustomerName, Every Every, DateOnly? Next, decimal Total, bool IsActive, int Waiting, string Problem);
public record RecurringMade(DateOnly Date, int? InvoiceId, string Number, decimal Total, bool IsVoid, bool IsSent);
public record RecurringLineInfo(int? ServiceId, string Description, decimal Quantity, decimal Rate, int AccountId, bool Taxable, int? ProjectId, int? TagId);
public record RecurringInfo(RecurringSummary Summary, int Version, DateOnly FirstDate, DateOnly? LastDate, string TermName, int DueDays, string BillTo, string Message, decimal TaxPercent, IReadOnlyList<RecurringLineInfo> Lines, IReadOnlyList<RecurringMade> Made, string PoNumber, string? PayLink, Dictionary<int, string> Own);
public record RecurringSkip(DateOnly Date);
public record RecurringDone(int Made);

public static class RecurringApi
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public static void MapRecurring(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/recurring");
        group.MapGet("/", async (LedgerDb db) => (await Query(db).OrderBy(r => r.Name).ToListAsync()).Select(Summary));
        group.MapGet("/{id:int}", (int id, LedgerDb db) => LoadAsync(db, id));
        group.MapPost("/", (RecurringInput input, RecurringService service, LedgerDb db, ClaimsPrincipal user) => SaveAsync(null, input, service, db, user));
        group.MapPut("/{id:int}", (int id, RecurringInput input, RecurringService service, LedgerDb db, ClaimsPrincipal user) => SaveAsync(id, input, service, db, user));
        group.MapDelete("/{id:int}", async (int id, RecurringService service, ClaimsPrincipal user) => { await service.DeleteAsync(id, user.UserName()); return TypedResults.NoContent(); });
        group.MapPost("/{id:int}/skip", async (int id, RecurringSkip input, RecurringService service, LedgerDb db, ClaimsPrincipal user) =>
        {
            await service.SkipAsync(id, input.Date, user.UserName());
            await service.RunAsync(Today, user.UserName(), id);
            return await LoadAsync(db, id);
        });
        group.MapPost("/run", async (RecurringService service, ClaimsPrincipal user) => new RecurringDone(await service.RunAsync(Today, user.UserName())));
        // For the form, so you can see the dates before you save.
        group.MapGet("/dates", (DateOnly first, Every every, DateOnly? last) => Schedules.Dates(Api.Near(first)!.Value, every, last, first, first.AddYears(5)).Take(4));
    }

    private static async Task<RecurringInfo> SaveAsync(int? id, RecurringInput input, RecurringService service, LedgerDb db, ClaimsPrincipal user)
    {
        var saved = await service.SaveAsync(id, input, user.UserName());
        await service.RunAsync(Today, user.UserName(), saved);
        return await LoadAsync(db, saved);
    }

    private static IQueryable<RecurringInvoice> Query(LedgerDb db) => db.Recurring.AsNoTracking().AsSplitQuery().Include(r => r.Customer).Include(r => r.Lines.OrderBy(l => l.LineNumber)).Include(r => r.Runs).ThenInclude(x => x.Invoice).ThenInclude(i => i!.Transaction);

    private static RecurringSummary Summary(RecurringInvoice r) => new(r.Id, r.Name, r.CustomerId, r.Customer.Name, r.Every, r.IsActive ? RecurringService.NextOf(r) : null,
        Money.FromCents(SalesRules.Calculate([.. r.Lines.Select(l => new SalesAmount(Money.FromE4(l.QuantityE4), Money.FromE4(l.RateE4), l.Taxable))], Money.FromE4(r.TaxPercentE4)).TotalCents),
        r.IsActive, r.IsActive ? RecurringService.WaitingOf(r, Today).Count() : 0, r.IsActive && RecurringService.WaitingOf(r, Today).Any() ? r.Problem : "");

    private static async Task<RecurringInfo> LoadAsync(LedgerDb db, int id)
    {
        var r = await Query(db).SingleOrDefaultAsync(r => r.Id == id) ?? throw new RecordNotFoundException("recurring invoice");
        return new(Summary(r), r.Version, r.FirstDate, r.LastDate, r.TermName, r.DueDays, r.BillTo, r.Message, Money.FromE4(r.TaxPercentE4),
            [.. r.Lines.Select(l => new RecurringLineInfo(l.ServiceId, l.Description, Money.FromE4(l.QuantityE4), Money.FromE4(l.RateE4), l.AccountId, l.Taxable, l.ProjectId, l.TagId))],
            [.. r.Runs.OrderByDescending(x => x.Date).Select(x => new RecurringMade(x.Date, x.InvoiceId, x.Invoice?.Transaction.Number ?? "", Money.FromCents(x.Invoice?.TotalCents ?? 0), x.Invoice?.Transaction.IsVoid ?? false, x.Invoice?.SentAt is not null))], r.PoNumber, r.PayLink, OwnValues.Read(r.Own));
    }
}

/// <summary>Makes recurring invoices as they come due.  If the PC was off, the missed ones are made at the next start.</summary>
public class RecurringJob(IServiceScopeFactory scopes, BooksGate gate, ILogger<RecurringJob> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(30));
        try
        {
            do
            {
                try
                {
                    // A restore must not swap the books in the middle of this.
                    using var hold = await gate.ShareAsync(stop);
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<RecurringService>().RunAsync(DateOnly.FromDateTime(DateTime.Today));
                    await scope.ServiceProvider.GetRequiredService<RecurringExpenseService>().RunAsync(DateOnly.FromDateTime(DateTime.Today));
                }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Recurring invoices or expenses couldn't be made.  They will be tried again in 30 minutes."); }
            } while (await timer.WaitForNextTickAsync(stop));
        }
        catch (OperationCanceledException) { /* shutting down */ }
    }
}
