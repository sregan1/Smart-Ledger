using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

/// <param name="Unapplied">Credit the customer can still use.</param>
/// <param name="Waiting">True while a check waits in Undeposited Funds.</param>
public record PaymentSummary(int Id, DateOnly Date, int CustomerId, string CustomerName, PaymentMethod Method, string Reference, decimal Amount, decimal Unapplied, string AccountName,
    int? DepositId, DateOnly? DepositedOn, bool Waiting, bool IsVoid);
public record PaidInvoice(int InvoiceId, string Number, DateOnly Date, decimal Amount);
public record PaymentInfo(int Id, int Version, DateOnly Date, int CustomerId, string CustomerName, PaymentMethod Method, string Reference, string Memo, decimal Amount, decimal Unapplied,
    int AccountId, string AccountName, int? DepositId, bool IsVoid, IReadOnlyList<PaidInvoice> Applied, IReadOnlyList<PaidBack> Refunds, PaidReceipt? Receipt);
/// <summary>The sales receipt a payment belongs to.</summary>
public record PaidReceipt(int Id, string Number);
public record PaidBack(int Id, DateOnly Date, decimal Amount);
public record DepositSummary(int Id, DateOnly Date, int AccountId, string AccountName, string Memo, decimal Total, int PaymentCount, bool IsVoid);
public record DepositLineInfo(int AccountId, string AccountName, string Description, decimal Amount);
public record DepositInfo(int Id, int Version, DateOnly Date, int AccountId, string AccountName, string Memo, decimal Total, bool IsVoid, IReadOnlyList<PaymentSummary> Payments, IReadOnlyList<DepositLineInfo> Other);

public static class PaymentsApi
{
    public static void MapPayments(this RouteGroupBuilder api)
    {
        var payments = api.MapGroup("/payments");
        payments.MapGet("/", (LedgerDb db, int? customerId) => ListAsync(db.Payments.Where(p => customerId == null || p.CustomerId == customerId), db));
        payments.MapGet("/{id:int}", (int id, LedgerDb db) => LoadAsync(db, id));
        payments.MapPost("/preview", (PaymentInput input, int? id, PaymentService service) => service.PreviewAsync(input, id));
        payments.MapPost("/", async (PaymentInput input, PaymentService service, LedgerDb db, ClaimsPrincipal user) => await LoadAsync(db, await service.CreateAsync(input, Name(user))));
        payments.MapPut("/{id:int}", async (int id, PaymentInput input, PaymentService service, LedgerDb db, ClaimsPrincipal user) => await LoadAsync(db, await service.UpdateAsync(id, input, Name(user))));
        payments.MapPost("/{id:int}/void", async (int id, VoidRequest input, PaymentService service, LedgerDb db, ClaimsPrincipal user) =>
            await LoadAsync(db, await service.VoidAsync(id, input.Version, Name(user), input.OverrideReason)));

        var deposits = api.MapGroup("/deposits");
        deposits.MapGet("/", async (LedgerDb db) => (await db.Deposits.OrderByDescending(d => d.Transaction.Date).ThenByDescending(d => d.Id)
            .Select(d => new { d.Id, d.Transaction.Date, d.AccountId, d.Account.Name, d.Transaction.Memo, d.Cents, d.Payments.Count, d.Transaction.IsVoid }).ToListAsync())
            .Select(d => new DepositSummary(d.Id, d.Date, d.AccountId, d.Name, d.Memo, Money.FromCents(d.Cents), d.Count, d.IsVoid)));
        // What can go into a deposit: everything waiting, plus what is already in the one being edited.
        deposits.MapGet("/available", (LedgerDb db, int? depositId) => ListAsync(db.Payments.Where(p =>
            !p.Transaction.IsVoid && p.Account.Role == SystemRole.UndepositedFunds && (p.DepositId == null || p.DepositId == depositId)), db));
        deposits.MapGet("/{id:int}", (int id, LedgerDb db) => LoadDepositAsync(db, id));
        deposits.MapPost("/preview", (DepositInput input, int? id, PaymentService service) => service.PreviewDepositAsync(input, id));
        deposits.MapPost("/", async (DepositInput input, PaymentService service, LedgerDb db, ClaimsPrincipal user) => await LoadDepositAsync(db, await service.CreateDepositAsync(input, Name(user))));
        deposits.MapPut("/{id:int}", async (int id, DepositInput input, PaymentService service, LedgerDb db, ClaimsPrincipal user) => await LoadDepositAsync(db, await service.UpdateDepositAsync(id, input, Name(user))));
        deposits.MapPost("/{id:int}/void", async (int id, VoidRequest input, PaymentService service, LedgerDb db, ClaimsPrincipal user) =>
            await LoadDepositAsync(db, await service.VoidDepositAsync(id, input.Version, Name(user), input.OverrideReason)));
    }

    private static string Name(ClaimsPrincipal user) => user.Identity?.Name ?? "unknown";

    private static async Task<List<PaymentSummary>> ListAsync(IQueryable<CustomerPayment> payments, LedgerDb db)
    {
        var rows = await payments.OrderByDescending(p => p.Transaction.Date).ThenByDescending(p => p.Id).Select(p => new
        {
            p.Id, p.Transaction.Date, p.CustomerId, Customer = p.Customer.Name, p.Method, p.Transaction.Number, p.Cents, Account = p.Account.Name, p.Account.Role,
            p.DepositId, DepositedOn = p.Deposit == null ? (DateOnly?)null : p.Deposit.Transaction.Date, p.Transaction.IsVoid,
            Applied = db.Applications.Where(a => a.SourceId == p.Id).Sum(a => a.Cents),
        }).ToListAsync();
        return [.. rows.Select(p => new PaymentSummary(p.Id, p.Date, p.CustomerId, p.Customer, p.Method, p.Number, Money.FromCents(p.Cents), Money.FromCents(p.IsVoid ? 0 : p.Cents - p.Applied),
            p.Account, p.DepositId, p.DepositedOn, !p.IsVoid && p.Role == SystemRole.UndepositedFunds && p.DepositId is null, p.IsVoid))];
    }

    private static async Task<PaymentInfo> LoadAsync(LedgerDb db, int id)
    {
        var p = await db.Payments.AsNoTracking().Include(p => p.Transaction).Include(p => p.Customer).Include(p => p.Account).SingleOrDefaultAsync(p => p.Id == id) ?? throw new RecordNotFoundException("payment");
        var applied = await db.Applications.Where(a => a.SourceId == id && a.InvoiceId != null).OrderBy(a => a.Invoice!.Transaction.Date).ThenBy(a => a.InvoiceId)
            .Select(a => new { InvoiceId = a.InvoiceId!.Value, a.Invoice!.Transaction.Number, a.Invoice.Transaction.Date, a.Cents }).ToListAsync();
        var refunds = await db.Applications.Where(a => a.SourceId == id && a.RefundId != null).OrderBy(a => a.Date).Select(a => new { Id = a.RefundId!.Value, a.Date, a.Cents }).ToListAsync();
        return new(p.Id, p.Transaction.Version, p.Transaction.Date, p.CustomerId, p.Customer.Name, p.Method, p.Transaction.Number, p.Transaction.Memo, Money.FromCents(p.Cents),
            Money.FromCents(p.Transaction.IsVoid ? 0 : p.Cents - applied.Sum(a => a.Cents) - refunds.Sum(r => r.Cents)), p.AccountId, p.Account.Name, p.DepositId, p.Transaction.IsVoid,
            [.. applied.Select(a => new PaidInvoice(a.InvoiceId, a.Number, a.Date, Money.FromCents(a.Cents)))], [.. refunds.Select(r => new PaidBack(r.Id, r.Date, Money.FromCents(r.Cents)))],
            await db.Sales.Where(s => s.ReceiptPaymentId == id).Select(s => new PaidReceipt(s.Id, s.Transaction.Number)).SingleOrDefaultAsync());
    }

    private static async Task<DepositInfo> LoadDepositAsync(LedgerDb db, int id)
    {
        var d = await db.Deposits.AsNoTracking().Include(d => d.Transaction).Include(d => d.Account).Include(d => d.Other.OrderBy(o => o.LineNumber)).ThenInclude(o => o.Account)
            .SingleOrDefaultAsync(d => d.Id == id) ?? throw new RecordNotFoundException("deposit");
        return new(d.Id, d.Transaction.Version, d.Transaction.Date, d.AccountId, d.Account.Name, d.Transaction.Memo, Money.FromCents(d.Cents), d.Transaction.IsVoid,
            await ListAsync(db.Payments.Where(p => p.DepositId == id), db), [.. d.Other.Select(o => new DepositLineInfo(o.AccountId, o.Account.Name, o.Description, Money.FromCents(o.Cents)))]);
    }
}
