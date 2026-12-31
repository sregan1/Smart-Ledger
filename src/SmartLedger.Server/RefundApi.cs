using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

public record RefundInfo(int Id, int Version, DateOnly Date, int CustomerId, string CustomerName, PaymentMethod Method, string Reference, string Memo, decimal Amount, string AccountName, bool IsVoid,
    int? CreditId, TransactionType? CreditType, string CreditNumber);

public static class RefundApi
{
    public static void MapRefunds(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/refunds");
        group.MapGet("/{id:int}", (int id, LedgerDb db) => LoadAsync(db, id));
        group.MapPost("/preview", (RefundInput input, RefundService service) => service.PreviewAsync(input));
        group.MapPost("/", async (RefundInput input, RefundService service, LedgerDb db, ClaimsPrincipal user) => await LoadAsync(db, await service.CreateAsync(input, user.UserName())));
        group.MapPost("/{id:int}/void", async (int id, VoidRequest input, RefundService service, LedgerDb db, ClaimsPrincipal user) => await LoadAsync(db, await service.VoidAsync(id, input.Version, user.UserName(), input.OverrideReason)));
    }

    private static async Task<RefundInfo> LoadAsync(LedgerDb db, int id)
    {
        var r = await db.Refunds.AsNoTracking().Include(r => r.Transaction).Include(r => r.Customer).Include(r => r.Account).SingleOrDefaultAsync(r => r.Id == id) ?? throw new RecordNotFoundException("refund");
        var credit = await db.Applications.Where(a => a.RefundId == id).Select(a => new { a.SourceId, a.Source.Type, a.Source.Number }).FirstOrDefaultAsync();
        return new(r.Id, r.Transaction.Version, r.Transaction.Date, r.CustomerId, r.Customer.Name, r.Method, r.Transaction.Number, r.Transaction.Memo, Money.FromCents(r.Cents), r.Account.Name, r.Transaction.IsVoid,
            credit?.SourceId, credit?.Type, credit?.Number ?? "");
    }
}
