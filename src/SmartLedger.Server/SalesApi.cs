using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

public record SaleSummary(int Id, string Number, DateOnly Date, DateOnly DueDate, int CustomerId, string CustomerName, decimal Total, decimal Balance, SalesStatus Status, bool IsReceipt, string PoNumber, string OwnWords);
public record SaleLineInfo(int? ServiceId, string Description, decimal Quantity, decimal Rate, decimal Amount, int AccountId, bool Taxable, int? ProjectId, string ProjectName, bool IsFee, IReadOnlyList<int> TimeIds, IReadOnlyList<int> CostIds, int? EstimateLine, int? TagId, string TagName);
/// <param name="OtherId">The invoice or credit memo on the other side.</param>
/// <param name="IsWriteOff">Money given up on, not paid.</param>
public record AppliedInfo(int Id, TransactionType OtherType, int OtherId, string OtherNumber, DateOnly Date, decimal Amount, bool IsWriteOff);
/// <param name="PayLink">What was chosen for this one.  See <see cref="SalesInput"/>.</param>
/// <param name="PayUrl">The link the customer sees while something is owed.  Blank for none.</param>
/// <param name="WritesOffId">The invoice this gives up on.</param>
public record SaleInfo(int Id, int Version, TransactionType Type, string Number, DateOnly Date, DateOnly DueDate, string TermName, int CustomerId, string CustomerName,
    string BillTo, string Message, decimal TaxPercent, string TaxName, decimal Subtotal, decimal Tax, decimal Total, decimal Balance, SalesStatus Status, DateTime? SentAt,
    IReadOnlyList<SaleLineInfo> Lines, IReadOnlyList<AppliedInfo> Applied, bool ShowTime, int? EstimateId, string EstimateNumber, SalesReceiptInfo? Receipt, string PoNumber, string? PayLink, string PayUrl, int? WritesOffId, Dictionary<int, string> Own);
/// <summary>How a sales receipt was paid.</summary>
public record SalesReceiptInfo(int PaymentId, PaymentMethod Method, string Reference, int AccountId, string AccountName, int? DepositId);
public record TotalsRequest(IReadOnlyList<SalesAmount> Lines, decimal TaxPercent, decimal? Tax = null);
public record TotalsInfo(IReadOnlyList<decimal> Amounts, decimal Subtotal, decimal Tax, decimal Total);
public record SentUpdate(bool Sent);
public record ApplyCredit(int CreditId, int InvoiceId, decimal Amount, DateOnly Date, string? OverrideReason = null);
public record RemoveCredit(string? OverrideReason = null);
public record NextNumber(string Number);
public record InvoicingUpdate(string SalesTaxName, decimal SalesTaxPercent, string InvoiceMessage, string PayLink);

/// <summary>Invoices and credit memos.  Both work the same way, at /api/invoices and /api/credit-memos.</summary>
public static class SalesApi
{
    public static void MapSales(this RouteGroupBuilder api)
    {
        Map(api, "/invoices", TransactionType.Invoice);
        Map(api, "/credit-memos", TransactionType.CreditMemo);

        // Shown, listed, printed, and emailed as an invoice.  Saving is different, because the payment goes with it.
        var receipts = api.MapGroup("/sales-receipts");
        receipts.MapPost("/preview", (SalesReceiptInput input, SalesReceiptService service) => service.PreviewAsync(input));
        receipts.MapPost("/", async (SalesReceiptInput input, SalesReceiptService service, LedgerDb db, ClaimsPrincipal user) => await LoadAsync(db, TransactionType.Invoice, await service.CreateAsync(input, Name(user))));
        receipts.MapPut("/{id:int}", async (int id, SalesReceiptInput input, SalesReceiptService service, LedgerDb db, ClaimsPrincipal user) => await LoadAsync(db, TransactionType.Invoice, await service.UpdateAsync(id, input, Name(user))));
        receipts.MapPost("/{id:int}/void", async (int id, VoidRequest input, SalesReceiptService service, LedgerDb db, ClaimsPrincipal user) => await LoadAsync(db, TransactionType.Invoice, await service.VoidAsync(id, input.Version, Name(user), input.OverrideReason)));
        receipts.MapPost("/preview-pdf", async (SalesReceiptInput input, SalesService sales, LedgerDb db, PdfPreviews previews) =>
        {
            var sale = await sales.BuildAsync(TransactionType.Invoice, input.Sale with { DueDate = input.Sale.Date, TermName = "" });
            sale.ReceiptPayment = new() { Method = input.Method, Transaction = new() { Number = input.Reference.Trim() } };
            return previews.Hold(SalesPdf.Invoice(await db.Company.AsNoTracking().SingleAsync(), sale, sale.TotalCents, input.Sale.ShowTime ? await TimeAsync(db, input.Sale) : [], own: await PrintedAsync(db, sale)));
        });

        // The same arithmetic used when saving, so the screen never shows a different total.
        api.MapPost("/sales/totals", (TotalsRequest input) =>
        {
            var t = SalesRules.Calculate(input.Lines, input.TaxPercent, input.Tax);
            return new TotalsInfo([.. t.LineCents.Select(Money.FromCents)], Money.FromCents(t.SubtotalCents), Money.FromCents(t.TaxCents), Money.FromCents(t.TotalCents));
        });

        api.MapPut("/invoices/{id:int}/sent", async (int id, SentUpdate input, SalesService sales, LedgerDb db, ClaimsPrincipal user) =>
        {
            await sales.MarkSentAsync(id, input.Sent, Name(user));
            return await LoadAsync(db, TransactionType.Invoice, id);
        });

        api.MapPost("/invoices/{id:int}/write-off/preview", (int id, UncollectedInput input, UncollectedService service) => service.PreviewAsync(id, input));
        api.MapPost("/invoices/{id:int}/write-off", async (int id, UncollectedInput input, UncollectedService service, LedgerDb db, ClaimsPrincipal user) =>
            await LoadAsync(db, TransactionType.Invoice, await service.WriteOffAsync(id, input, Name(user))));

        api.MapPost("/applied-credits", async (ApplyCredit input, SalesService sales, ClaimsPrincipal user) =>
        {
            await sales.ApplyCreditAsync(input.CreditId, input.InvoiceId, input.Amount, input.Date, Name(user), input.OverrideReason);
            return TypedResults.NoContent();
        });
        api.MapPost("/applied-credits/{id:int}/remove", async (int id, RemoveCredit input, SalesService sales, ClaimsPrincipal user) =>
        {
            await sales.RemoveCreditAsync(id, Name(user), input.OverrideReason);
            return TypedResults.NoContent();
        });

        api.MapPut("/company/invoicing", async (InvoicingUpdate input, LedgerDb db, ClaimsPrincipal user) =>
        {
            SalesRules.Calculate([], input.SalesTaxPercent); // checks the rate
            var c = await db.Company.SingleAsync();
            c.SalesTaxName = input.SalesTaxName.Trim() is { Length: > 0 } name ? name : "Sales tax";
            (c.SalesTaxPercentE4, c.InvoiceMessage, c.PayLink) = (Money.ToE4(input.SalesTaxPercent), input.InvoiceMessage.Trim(), PayLinks.Check(input.PayLink));
            db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = Name(user), Action = "Changed", EntityType = "Company", Summary = "Invoice settings changed" });
            await db.SaveChangesAsync();
            return TypedResults.NoContent();
        });
    }

    private static void Map(RouteGroupBuilder api, string url, TransactionType type)
    {
        var group = api.MapGroup(url);
        group.MapGet("/", (LedgerDb db, int? customerId) => ListAsync(db, type, customerId));
        group.MapGet("/next-number", async (SalesService sales) => new NextNumber(await sales.NextNumberAsync(type)));
        group.MapGet("/{id:int}", (int id, LedgerDb db) => LoadAsync(db, type, id));
        group.MapPost("/preview", (SalesInput input, SalesService sales) => sales.PreviewAsync(type, input));
        group.MapPost("/", async (SalesInput input, SalesService sales, LedgerDb db, ClaimsPrincipal user) =>
            await LoadAsync(db, type, await sales.CreateAsync(type, input, Name(user))));
        group.MapPut("/{id:int}", async (int id, SalesInput input, SalesService sales, LedgerDb db, ClaimsPrincipal user) =>
            await LoadAsync(db, type, await sales.UpdateAsync(type, id, input, Name(user))));
        group.MapPost("/{id:int}/void", async (int id, VoidRequest input, SalesService sales, LedgerDb db, ClaimsPrincipal user) =>
            await LoadAsync(db, type, await sales.VoidAsync(type, id, input.Version, Name(user), input.OverrideReason)));
        group.MapGet("/{id:int}/pdf", async (int id, LedgerDb db, HttpContext http, bool show = false) =>
        {
            var sale = await DocumentAsync(db, type, id);
            var pdf = await PdfAsync(db, sale);
            return show ? PdfPreviews.Show(http, pdf, FileName(sale)) : Results.File(pdf, "application/pdf", FileName(sale));
        });
        // Exactly what saving would make.  Give the id when changing a saved one, so payments are taken off.
        group.MapPost("/preview-pdf", async (SalesInput input, int? id, SalesService sales, LedgerDb db, PdfPreviews previews) =>
        {
            var sale = await sales.BuildAsync(type, input);
            return previews.Hold(SalesPdf.Invoice(await db.Company.AsNoTracking().SingleAsync(), sale, id is null ? 0 : await AppliedAsync(db, id.Value), input.ShowTime ? await TimeAsync(db, input) : [], own: await PrintedAsync(db, sale)));
        });
        EmailApi.MapDocumentEmail(group, type == TransactionType.Invoice ? EmailKind.Invoice : EmailKind.CreditMemo);
    }

    internal static async Task<SalesDocument> DocumentAsync(LedgerDb db, TransactionType type, int id) =>
        await Documents(db, type).SingleOrDefaultAsync(s => s.Id == id) ?? throw new RecordNotFoundException(type == TransactionType.Invoice ? "invoice" : "credit memo");

    internal static async Task<byte[]> PdfAsync(LedgerDb db, SalesDocument sale) => SalesPdf.Invoice(await db.Company.AsNoTracking().SingleAsync(), sale,
        await AppliedAsync(db, sale.Id), sale.ShowTime ? await TimeOf(db).Where(t => t.InvoiceId == sale.Id).ToListAsync() : [], await IsWrittenOffAsync(db, sale.Id), await PrintedAsync(db, sale));
    private static Task<List<OwnFact>> PrintedAsync(LedgerDb db, SalesDocument sale) => OwnFieldService.PrintedAsync(db, sale.CustomerId, sale.Lines.Select(l => l.ProjectId), sale.Own);

    private static Task<bool> IsWrittenOffAsync(LedgerDb db, int id) => db.Sales.AnyAsync(s => s.WritesOffId == id && !s.Transaction.IsVoid);

    private static Task<long> AppliedAsync(LedgerDb db, int id) => db.Applications.Where(a => a.InvoiceId == id || a.SourceId == id).SumAsync(a => a.Cents);
    private static IQueryable<TimeEntry> TimeOf(LedgerDb db) => db.Time.AsNoTracking().Include(t => t.Project).Include(t => t.Service).OrderBy(t => t.Date).ThenBy(t => t.Id);

    private static async Task<List<TimeEntry>> TimeAsync(LedgerDb db, SalesInput input)
    {
        var ids = input.Lines.SelectMany(l => l.TimeIds ?? []).ToList();
        return await TimeOf(db).Where(t => ids.Contains(t.Id)).ToListAsync();
    }

    internal static string NameOf(SalesDocument sale) => sale.Transaction.Type != TransactionType.Invoice ? "Credit memo" : sale.ReceiptPaymentId is null ? "Invoice" : "Sales receipt";
    internal static string FileName(SalesDocument sale) => FileName($"{NameOf(sale)} {sale.Transaction.Number}");
    internal static string FileName(string name) => string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' ? c : '_')) + ".pdf";

    private static string Name(ClaimsPrincipal user) => user.Identity?.Name ?? "unknown";

    private static IQueryable<SalesDocument> Documents(LedgerDb db, TransactionType type) => db.Sales.AsNoTracking().AsSplitQuery().Where(s => s.Transaction.Type == type)
        .Include(s => s.Transaction).Include(s => s.Customer).Include(s => s.Estimate).Include(s => s.ReceiptPayment).ThenInclude(p => p!.Transaction).Include(s => s.ReceiptPayment).ThenInclude(p => p!.Account).Include(s => s.Lines.OrderBy(l => l.LineNumber)).ThenInclude(l => l.Service).Include(s => s.Lines).ThenInclude(l => l.Project).Include(s => s.Lines).ThenInclude(l => l.Tag);

    private static async Task<List<SaleSummary>> ListAsync(LedgerDb db, TransactionType type, int? customerId)
    {
        var rows = await db.Sales.Where(s => s.Transaction.Type == type && (customerId == null || s.CustomerId == customerId))
            .OrderByDescending(s => s.Transaction.Date).ThenByDescending(s => s.Id)
            .Select(s => new
            {
                s.Id, s.Transaction.Number, s.Transaction.Date, s.Transaction.IsVoid, s.DueDate, s.CustomerId, CustomerName = s.Customer.Name, s.TotalCents, s.SentAt, IsReceipt = s.ReceiptPaymentId != null, s.PoNumber, s.Own, IsWriteOff = s.WritesOffId != null, WrittenOff = db.Sales.Any(w => w.WritesOffId == s.Id && !w.Transaction.IsVoid),
                Applied = db.Applications.Where(a => a.InvoiceId == s.Id || a.SourceId == s.Id).Sum(a => a.Cents),
            }).ToListAsync();
        return [.. rows.Select(r => new SaleSummary(r.Id, r.Number, r.Date, r.DueDate, r.CustomerId, r.CustomerName, Money.FromCents(r.TotalCents),
            Money.FromCents(r.IsVoid ? 0 : r.TotalCents - r.Applied), Status(type, r.IsVoid, r.SentAt, r.DueDate, r.TotalCents, r.Applied, r.IsWriteOff || r.WrittenOff), r.IsReceipt, r.PoNumber, OwnValues.Words(r.Own)))];
    }

    private static async Task<SaleInfo> LoadAsync(LedgerDb db, TransactionType type, int id)
    {
        var s = await DocumentAsync(db, type, id);
        var applied = await db.Applications.Where(a => a.InvoiceId == id || a.SourceId == id).OrderBy(a => a.Date).ThenBy(a => a.Id)
            .Select(a => a.InvoiceId == id
                ? new { a.Id, a.Source.Type, OtherId = a.SourceId, a.Source.Number, a.Date, a.Cents, IsWriteOff = db.Sales.Any(w => w.Id == a.SourceId && w.WritesOffId != null) }
                : a.RefundId != null ? new { a.Id, a.Refund!.Transaction.Type, OtherId = a.RefundId.Value, a.Refund.Transaction.Number, a.Date, a.Cents, IsWriteOff = false }
                : new { a.Id, a.Invoice!.Transaction.Type, OtherId = a.InvoiceId!.Value, a.Invoice.Transaction.Number, a.Date, a.Cents, IsWriteOff = false }).ToListAsync();
        var used = applied.Sum(a => a.Cents);
        var time = (await db.Time.Where(t => t.InvoiceId == id).OrderBy(t => t.Date).ThenBy(t => t.Id).Select(t => new { t.Id, t.InvoiceLine }).ToListAsync()).ToLookup(t => t.InvoiceLine!.Value, t => t.Id);
        var costs = (await db.BillableCosts.Where(c => c.InvoiceId == id).OrderBy(c => c.Id).Select(c => new { c.Id, c.InvoiceLine }).ToListAsync()).ToLookup(c => c.InvoiceLine!.Value, c => c.Id);
        return new(s.Id, s.Transaction.Version, type, s.Transaction.Number, s.Transaction.Date, s.DueDate, s.TermName, s.CustomerId, s.Customer.Name, s.BillTo, s.Message,
            Money.FromE4(s.TaxPercentE4), s.TaxName, Money.FromCents(s.TotalCents - s.TaxCents), Money.FromCents(s.TaxCents), Money.FromCents(s.TotalCents),
            Money.FromCents(s.Transaction.IsVoid ? 0 : s.TotalCents - used), Status(type, s.Transaction.IsVoid, s.SentAt, s.DueDate, s.TotalCents, used, s.WritesOffId is not null || applied.Any(a => a.IsWriteOff)), s.SentAt,
            [.. s.Lines.Select(l => new SaleLineInfo(l.ServiceId, l.Description, Money.FromE4(l.QuantityE4), Money.FromE4(l.RateE4), Money.FromCents(l.Cents), l.AccountId, l.Taxable, l.ProjectId, l.Project?.Name ?? "", l.IsFee, [.. time[l.LineNumber]], [.. costs[l.LineNumber]], l.EstimateLine, l.TagId, l.Tag?.Name ?? ""))],
            [.. applied.Select(a => new AppliedInfo(a.Id, a.Type, a.OtherId, a.Number, a.Date, Money.FromCents(a.Cents), a.IsWriteOff))], s.ShowTime, s.EstimateId, s.Estimate?.Number ?? "",
            s.ReceiptPayment is { } p ? new(p.Id, p.Method, p.Transaction.Number, p.AccountId, p.Account.Name, p.DepositId) : null, s.PoNumber, s.PayLink, PayUrl(s, await db.Company.Select(c => c.PayLink).SingleAsync(), used), s.WritesOffId, OwnValues.Read(s.Own));
    }

    /// <summary>Where to pay this invoice online.  Blank when there's no link, or nothing to pay.</summary>
    internal static string PayUrl(SalesDocument s, string usual, long applied) =>
        s.Transaction.Type != TransactionType.Invoice || s.Transaction.IsVoid || s.ReceiptPayment is not null || s.TotalCents - applied <= 0 ? "" : PayLinks.For(s.PayLink, usual);

    private static SalesStatus Status(TransactionType type, bool isVoid, DateTime? sentAt, DateOnly due, long total, long applied, bool writtenOff) => type == TransactionType.Invoice
        ? SalesRules.InvoiceStatus(isVoid, sentAt is not null, due, DateOnly.FromDateTime(DateTime.Today), total, total - applied, writtenOff)
        : writtenOff && !isVoid ? SalesStatus.WrittenOff : SalesRules.CreditStatus(isVoid, total, total - applied);
}
