using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

public record VendorInfo(int Id, string Name, string Email, string Phone, string Address, string Notes, int? AccountId, string? AccountName, bool Is1099, bool IsActive);
/// <param name="Category">The category, or "Split" when there are several.</param>
public record ExpenseSummary(int Id, DateOnly Date, int? VendorId, string VendorName, string AccountName, string Category, string Reference, string Memo, bool IsRefund, decimal Total, int Files, bool IsVoid);
public record ExpenseLineInfo(int AccountId, string AccountName, string Description, decimal Amount, int? ProjectId, string ProjectName, BillInfo? Bill, int? TagId, string TagName);
/// <summary>How a line is being passed on to a customer.</summary>
public record BillInfo(int Id, int CustomerId, string CustomerName, decimal MarkupPercent, decimal Amount, int? InvoiceId, string InvoiceNumber);
public record ExpenseInfo(int Id, int Version, DateOnly Date, int? VendorId, string VendorName, int AccountId, string AccountName, bool IsRefund, string Reference, string Memo, decimal Total, bool IsVoid, IReadOnlyList<ExpenseLineInfo> Lines);
public record TransferInfo(int Id, int Version, DateOnly Date, int FromAccountId, string FromName, int ToAccountId, string ToName, decimal Amount, string Reference, string Memo, bool IsVoid);
public record AttachmentInfo(int Id, string Name, string ContentType, long Size, DateTime AddedAt);

public static class SpendingApi
{
    /// <summary>Stops just past the limit.  The service then refuses it with a reason.</summary>
    internal static async Task<byte[]> ReadBodyAsync(HttpRequest request)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        for (int read; (read = await request.Body.ReadAsync(chunk)) > 0 && buffer.Length <= SpendingService.MaxAttachmentBytes;) buffer.Write(chunk, 0, read);
        return buffer.ToArray();
    }

    public static void MapSpending(this RouteGroupBuilder api)
    {
        api.MapGet("/vendors", async (LedgerDb db) => await Vendors(db).ToListAsync());
        api.MapPost("/vendors", async (VendorInput input, ListService lists, LedgerDb db, ClaimsPrincipal user) => await VendorAsync(db, (await lists.SaveVendorAsync(null, input, Name(user))).Id));
        api.MapPut("/vendors/{id:int}", async (int id, VendorInput input, ListService lists, LedgerDb db, ClaimsPrincipal user) => await VendorAsync(db, (await lists.SaveVendorAsync(id, input, Name(user))).Id));

        var expenses = api.MapGroup("/expenses");
        expenses.MapGet("/", async (LedgerDb db, int? vendorId) => (await db.Expenses.Where(e => vendorId == null || e.VendorId == vendorId).OrderByDescending(e => e.Transaction.Date).ThenByDescending(e => e.Id)
            .Select(e => new
            {
                e.Id, e.Transaction.Date, e.VendorId, Vendor = e.Vendor == null ? "" : e.Vendor.Name, Account = e.Account.Name, e.Transaction.Number, e.Transaction.Memo, e.IsRefund, e.Cents, e.Transaction.IsVoid,
                Count = e.Lines.Count, First = e.Lines.OrderBy(l => l.LineNumber).Select(l => l.Account.Name).First(), Files = db.Attachments.Count(a => a.TransactionId == e.Id),
            }).ToListAsync()).Select(e => new ExpenseSummary(e.Id, e.Date, e.VendorId, e.Vendor, e.Account, e.Count == 1 ? e.First : "Split", e.Number, e.Memo, e.IsRefund, Money.FromCents(e.Cents), e.Files, e.IsVoid)));
        expenses.MapGet("/{id:int}", (int id, LedgerDb db) => ExpenseAsync(db, id));
        expenses.MapPost("/preview", (ExpenseInput input, SpendingService service) => service.PreviewAsync(input));
        expenses.MapPost("/", async (ExpenseInput input, SpendingService service, LedgerDb db, ClaimsPrincipal user) => await ExpenseAsync(db, await service.CreateAsync(input, Name(user))));
        expenses.MapPut("/{id:int}", async (int id, ExpenseInput input, SpendingService service, LedgerDb db, ClaimsPrincipal user) => await ExpenseAsync(db, await service.UpdateAsync(id, input, Name(user))));
        expenses.MapPost("/{id:int}/void", async (int id, VoidRequest input, SpendingService service, LedgerDb db, ClaimsPrincipal user) =>
            await ExpenseAsync(db, await service.VoidAsync(id, input.Version, Name(user), input.OverrideReason)));

        var transfers = api.MapGroup("/transfers");
        transfers.MapGet("/", async (LedgerDb db) => (await Transfers(db).OrderByDescending(t => t.Transaction.Date).ThenByDescending(t => t.Id).ToListAsync()).Select(ToInfo));
        transfers.MapGet("/{id:int}", (int id, LedgerDb db) => TransferAsync(db, id));
        transfers.MapPost("/preview", (TransferInput input, SpendingService service) => service.PreviewAsync(input));
        transfers.MapPost("/", async (TransferInput input, SpendingService service, LedgerDb db, ClaimsPrincipal user) => await TransferAsync(db, await service.CreateAsync(input, Name(user))));
        transfers.MapPut("/{id:int}", async (int id, TransferInput input, SpendingService service, LedgerDb db, ClaimsPrincipal user) => await TransferAsync(db, await service.UpdateAsync(id, input, Name(user))));
        transfers.MapPost("/{id:int}/void", async (int id, VoidRequest input, SpendingService service, LedgerDb db, ClaimsPrincipal user) =>
            await TransferAsync(db, await service.VoidTransferAsync(id, input.Version, Name(user), input.OverrideReason)));

        api.MapGet("/transactions/{id:int}/files", async (int id, LedgerDb db) => await db.Attachments.Where(a => a.TransactionId == id).OrderBy(a => a.Id)
            .Select(a => new AttachmentInfo(a.Id, a.Name, a.ContentType, a.Size, a.AddedAt)).ToListAsync());
        // The body is the file itself.
        api.MapPost("/transactions/{id:int}/files", async (int id, string name, HttpRequest request, SpendingService service, ClaimsPrincipal user) =>
        {
            await service.AttachAsync(id, name, await ReadBodyAsync(request), Name(user));
            return TypedResults.NoContent();
        });
        api.MapGet("/files/{id:int}", async (int id, LedgerDb db) =>
        {
            var file = await db.Attachments.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id) ?? throw new RecordNotFoundException("file");
            return Results.File(file.Data, file.ContentType, file.Name);
        });
        api.MapDelete("/files/{id:int}", async (int id, SpendingService service, ClaimsPrincipal user) => { await service.DetachAsync(id, Name(user)); return TypedResults.NoContent(); });
    }

    private static string Name(ClaimsPrincipal user) => user.Identity?.Name ?? "unknown";

    private static IQueryable<VendorInfo> Vendors(LedgerDb db) => db.Vendors.OrderBy(v => v.Name)
        .Select(v => new VendorInfo(v.Id, v.Name, v.Email, v.Phone, v.Address, v.Notes, v.AccountId, v.Account == null ? null : v.Account.Name, v.Is1099, v.IsActive));
    private static async Task<VendorInfo> VendorAsync(LedgerDb db, int id) => (await Vendors(db).ToListAsync()).Single(v => v.Id == id);

    /// <summary>What's being passed on to customers from one expense or bill, by line.</summary>
    internal static async Task<Dictionary<int, BillInfo>> BilledAsync(LedgerDb db, int entryId) => (await BillableCosts.Of(db, entryId).AsNoTracking().Select(c => new { c.LineNumber, c.Id, c.CustomerId, c.Customer.Name, c.MarkupE4, c.BillCents, c.InvoiceId, Number = c.Invoice == null ? "" : c.Invoice.Transaction.Number }).ToListAsync())
        .ToDictionary(c => c.LineNumber, c => new BillInfo(c.Id, c.CustomerId, c.Name, Money.FromE4(c.MarkupE4), Money.FromCents(c.BillCents), c.InvoiceId, c.Number));

    private static async Task<ExpenseInfo> ExpenseAsync(LedgerDb db, int id)
    {
        var e = await db.Expenses.AsNoTracking().Include(e => e.Transaction).Include(e => e.Vendor).Include(e => e.Account).Include(e => e.Lines.OrderBy(l => l.LineNumber)).ThenInclude(l => l.Account).Include(e => e.Lines).ThenInclude(l => l.Project).Include(e => e.Lines).ThenInclude(l => l.Tag)
            .SingleOrDefaultAsync(e => e.Id == id) ?? throw new RecordNotFoundException("expense");
        var bills = await BilledAsync(db, id);
        return new(e.Id, e.Transaction.Version, e.Transaction.Date, e.VendorId, e.Vendor?.Name ?? "", e.AccountId, e.Account.Name, e.IsRefund, e.Transaction.Number, e.Transaction.Memo, Money.FromCents(e.Cents),
            e.Transaction.IsVoid, [.. e.Lines.Select(l => new ExpenseLineInfo(l.AccountId, l.Account.Name, l.Description, Money.FromCents(l.Cents), l.ProjectId, l.Project?.Name ?? "", bills.GetValueOrDefault(l.LineNumber), l.TagId, l.Tag?.Name ?? ""))]);
    }

    private static IQueryable<Transfer> Transfers(LedgerDb db) => db.Transfers.AsNoTracking().Include(t => t.Transaction).Include(t => t.From).Include(t => t.To);
    private static async Task<TransferInfo> TransferAsync(LedgerDb db, int id) => ToInfo(await Transfers(db).SingleOrDefaultAsync(t => t.Id == id) ?? throw new RecordNotFoundException("transfer"));
    private static TransferInfo ToInfo(Transfer t) => new(t.Id, t.Transaction.Version, t.Transaction.Date, t.FromAccountId, t.From.Name, t.ToAccountId, t.To.Name, Money.FromCents(t.Cents), t.Transaction.Number, t.Transaction.Memo, t.Transaction.IsVoid);
}
