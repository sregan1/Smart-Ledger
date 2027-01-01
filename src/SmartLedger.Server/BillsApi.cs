using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

/// <param name="Left">Still to pay, or for a credit, still to use.</param>
public record VendorBillSummary(int Id, bool IsCredit, string Number, int VendorId, string VendorName, DateOnly Date, DateOnly DueDate, string Memo, decimal Total, decimal Left, bool IsVoid);
public record VendorBillLineInfo(int AccountId, string AccountName, string Description, decimal Amount, int? ProjectId, string ProjectName, BillInfo? Bill, int? TagId, string TagName);
/// <param name="OtherId">The payment or credit used on this bill.  For a credit, the bill it was used on.</param>
public record BillUse(int Id, int OtherId, TransactionType Type, string Number, DateOnly Date, decimal Amount);
public record VendorBillInfo(VendorBillSummary Summary, int Version, IReadOnlyList<VendorBillLineInfo> Lines, IReadOnlyList<BillUse> Uses);
public record BillPaymentLine(int BillId, string Number, DateOnly BillDate, decimal Amount);
public record BillPaymentInfo(int Id, int Version, DateOnly Date, int VendorId, string VendorName, int AccountId, string AccountName, string Reference, string Memo, decimal Total, bool IsVoid, IReadOnlyList<BillPaymentLine> Applied);

public static class BillsApi
{
    public static void MapBills(this RouteGroupBuilder api)
    {
        var bills = api.MapGroup("/bills");
        bills.MapGet("/", async (LedgerDb db) => await SummariesAsync(db, db.Bills));
        bills.MapGet("/{id:int}", (int id, LedgerDb db) => BillAsync(db, id));
        bills.MapPost("/preview", (VendorBillInput input, BillService service, int? id) => service.PreviewAsync(input, id));
        bills.MapPost("/", async (VendorBillInput input, BillService service, LedgerDb db, ClaimsPrincipal user) => await BillAsync(db, await service.CreateAsync(input, user.UserName())));
        bills.MapPut("/{id:int}", async (int id, VendorBillInput input, BillService service, LedgerDb db, ClaimsPrincipal user) => await BillAsync(db, await service.UpdateAsync(id, input, user.UserName())));
        bills.MapPost("/{id:int}/void", async (int id, VoidRequest input, BillService service, LedgerDb db, ClaimsPrincipal user) => await BillAsync(db, await service.VoidAsync(id, input.Version, user.UserName(), input.OverrideReason)));
        bills.MapPost("/{id:int}/credit", async (int id, UseCreditInput input, BillService service, LedgerDb db, ClaimsPrincipal user) => { await service.UseCreditAsync(id, input, user.UserName()); return await BillAsync(db, id); });
        bills.MapPost("/uses/{id:int}/remove", async (int id, UndoRequest input, BillService service, ClaimsPrincipal user) => { await service.RemoveCreditAsync(id, user.UserName(), input.OverrideReason); return TypedResults.NoContent(); });

        var payments = api.MapGroup("/bill-payments");
        payments.MapGet("/{id:int}", (int id, LedgerDb db) => PaymentAsync(db, id));
        payments.MapPost("/preview", (BillPaymentInput input, BillService service, int? id) => service.PreviewPaymentAsync(input, id));
        payments.MapPost("/", async (BillPaymentInput input, BillService service, LedgerDb db, ClaimsPrincipal user) => await PaymentAsync(db, await service.PayAsync(input, user.UserName())));
        payments.MapPut("/{id:int}", async (int id, BillPaymentInput input, BillService service, LedgerDb db, ClaimsPrincipal user) => await PaymentAsync(db, await service.UpdatePaymentAsync(id, input, user.UserName())));
        payments.MapPost("/{id:int}/void", async (int id, VoidRequest input, BillService service, LedgerDb db, ClaimsPrincipal user) => await PaymentAsync(db, await service.VoidPaymentAsync(id, input.Version, user.UserName(), input.OverrideReason)));
    }

    private static async Task<List<VendorBillSummary>> SummariesAsync(LedgerDb db, IQueryable<VendorBill> bills) => [.. (await bills.AsNoTracking().OrderByDescending(b => b.Transaction.Date).ThenByDescending(b => b.Id)
        .Select(b => new { b.Id, b.IsCredit, b.Transaction.Number, b.VendorId, b.Vendor.Name, b.Transaction.Date, b.DueDate, b.Transaction.Memo, b.Cents, Used = db.BillShares.Where(s => s.BillId == b.Id || s.SourceId == b.Id).Sum(s => s.Cents), b.Transaction.IsVoid }).ToListAsync())
        .Select(b => new VendorBillSummary(b.Id, b.IsCredit, b.Number, b.VendorId, b.Name, b.Date, b.DueDate, b.Memo, Money.FromCents(b.Cents), b.IsVoid ? 0 : Money.FromCents(b.Cents - b.Used), b.IsVoid))];

    private static async Task<VendorBillInfo> BillAsync(LedgerDb db, int id)
    {
        var summary = (await SummariesAsync(db, db.Bills.Where(b => b.Id == id))).SingleOrDefault() ?? throw new RecordNotFoundException("bill");
        var version = await db.Transactions.Where(t => t.Id == id).Select(t => t.Version).SingleAsync();
        var lines = await db.Set<VendorBillLine>().AsNoTracking().Where(l => l.BillId == id).OrderBy(l => l.LineNumber).Select(l => new { l.LineNumber, l.AccountId, l.Account.Name, l.Description, l.Cents, l.ProjectId, Project = l.Project == null ? "" : l.Project.Name, l.TagId, Tag = l.Tag == null ? "" : l.Tag.Name }).ToListAsync();
        var billed = await SpendingApi.BilledAsync(db, id);
        var uses = await db.BillShares.AsNoTracking().Where(s => s.BillId == id || s.SourceId == id).OrderBy(s => s.Date).ThenBy(s => s.Id)
            .Select(s => new { s.Id, IsMine = s.BillId == id, s.SourceId, SourceType = s.Source.Type, SourceNumber = s.Source.Number, s.BillId, BillNumber = s.Bill.Transaction.Number, s.Date, s.Cents }).ToListAsync();
        return new(summary, version, [.. lines.Select(l => new VendorBillLineInfo(l.AccountId, l.Name, l.Description, Money.FromCents(l.Cents), l.ProjectId, l.Project, billed.GetValueOrDefault(l.LineNumber), l.TagId, l.Tag))],
            [.. uses.Select(u => new BillUse(u.Id, u.IsMine ? u.SourceId : u.BillId, u.IsMine ? u.SourceType : TransactionType.Bill, u.IsMine ? u.SourceNumber : u.BillNumber, u.Date, Money.FromCents(u.Cents)))]);
    }

    private static async Task<BillPaymentInfo> PaymentAsync(LedgerDb db, int id)
    {
        var p = await db.BillPayments.AsNoTracking().Include(p => p.Transaction).Include(p => p.Vendor).Include(p => p.Account).SingleOrDefaultAsync(p => p.Id == id) ?? throw new RecordNotFoundException("payment");
        var applied = await db.BillShares.AsNoTracking().Where(s => s.SourceId == id).OrderBy(s => s.Bill.DueDate).ThenBy(s => s.Id).Select(s => new { s.BillId, s.Bill.Transaction.Number, s.Bill.Transaction.Date, s.Cents }).ToListAsync();
        return new(p.Id, p.Transaction.Version, p.Transaction.Date, p.VendorId, p.Vendor.Name, p.AccountId, p.Account.Name, p.Transaction.Number, p.Transaction.Memo, Money.FromCents(p.Cents), p.Transaction.IsVoid,
            [.. applied.Select(a => new BillPaymentLine(a.BillId, a.Number, a.Date, Money.FromCents(a.Cents)))]);
    }
}
