using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

/// <param name="Invoiced">Before sales tax.</param>
/// <param name="Left">Still to invoice, before sales tax.</param>
public record EstimateSummary(int Id, string Number, DateOnly Date, DateOnly ExpiresOn, int CustomerId, string CustomerName, decimal Total, decimal Invoiced, decimal Left, EstimateStatus Status, string OwnWords);
public record EstimateLineInfo(int? ServiceId, string Description, decimal Quantity, decimal Rate, decimal Amount, int AccountId, bool Taxable, decimal Invoiced);
public record EstimateInvoice(int Id, string Number, DateOnly Date, decimal Total, bool IsVoid);
/// <param name="Hours">A suggested hours budget: every quantity that isn't a single item.</param>
/// <param name="Rate">Their rate, if they all share one.</param>
public record EstimateInfo(EstimateSummary Summary, int Version, string BillTo, string Message, decimal TaxPercent, string TaxName, decimal Subtotal, decimal Tax, DateTime? SentAt, DateOnly? AnsweredOn,
    int? ProjectId, string ProjectName, bool CanChange, decimal Hours, decimal? Rate, IReadOnlyList<EstimateLineInfo> Lines, IReadOnlyList<EstimateInvoice> Invoices, string PoNumber, Dictionary<int, string> Own);
public record EstimateAnswerInput(int Version, EstimateAnswer Answer, DateOnly Date);
public record EstimateProject(int Version, ProjectInput Project);

public static class EstimatesApi
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public static void MapEstimates(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/estimates");
        group.MapGet("/", (LedgerDb db, int? customerId) => ListAsync(db, customerId));
        group.MapGet("/next-number", async (EstimateService service) => new NextNumber(await service.NextNumberAsync()));
        group.MapGet("/{id:int}", (int id, LedgerDb db) => LoadAsync(db, id));
        group.MapPost("/", async (SalesInput input, EstimateService service, LedgerDb db, ClaimsPrincipal user) => await LoadAsync(db, await service.SaveAsync(null, input, user.UserName())));
        group.MapPut("/{id:int}", async (int id, SalesInput input, EstimateService service, LedgerDb db, ClaimsPrincipal user) => await LoadAsync(db, await service.SaveAsync(id, input, user.UserName())));
        group.MapDelete("/{id:int}", async (int id, int version, EstimateService service, ClaimsPrincipal user) => { await service.DeleteAsync(id, version, user.UserName()); return TypedResults.NoContent(); });
        group.MapPut("/{id:int}/sent", async (int id, SentUpdate input, EstimateService service, LedgerDb db, ClaimsPrincipal user) => { await service.MarkSentAsync(id, input.Sent, user.UserName()); return await LoadAsync(db, id); });
        group.MapPut("/{id:int}/answer", async (int id, EstimateAnswerInput input, EstimateService service, LedgerDb db, ClaimsPrincipal user) => { await service.AnswerAsync(id, input.Version, input.Answer, input.Date, user.UserName()); return await LoadAsync(db, id); });
        group.MapPost("/{id:int}/project", async (int id, EstimateProject input, EstimateService service, ClaimsPrincipal user, ProjectService projects) => await projects.GetAsync(await service.MakeProjectAsync(id, input.Version, input.Project, Today, user.UserName())));
        group.MapPost("/{id:int}/draft", (int id, EstimateStage stage, EstimateService service) => service.DraftAsync(id, stage));
        group.MapGet("/{id:int}/pdf", async (int id, LedgerDb db, HttpContext http, bool show = false) =>
        {
            var estimate = await DocumentAsync(db, id);
            var (pdf, name) = (await PdfAsync(db, estimate), SalesApi.FileName($"Estimate {estimate.Number}"));
            return show ? PdfPreviews.Show(http, pdf, name) : Results.File(pdf, "application/pdf", name);
        });
        group.MapPost("/preview-pdf", async (SalesInput input, EstimateService service, LedgerDb db, PdfPreviews previews) => previews.Hold(await PdfAsync(db, await service.BuildAsync(input))));
        EmailApi.MapDocumentEmail(group, EmailKind.Estimate);
    }

    internal static async Task<Estimate> DocumentAsync(LedgerDb db, int id) =>
        await db.Estimates.AsNoTracking().Include(e => e.Customer).Include(e => e.Project).Include(e => e.Lines.OrderBy(l => l.LineNumber)).ThenInclude(l => l.Service).SingleOrDefaultAsync(e => e.Id == id) ?? throw new RecordNotFoundException("estimate");

    internal static async Task<byte[]> PdfAsync(LedgerDb db, Estimate estimate) => SalesPdf.Estimate(await db.Company.AsNoTracking().SingleAsync(), estimate, await OwnFieldService.PrintedAsync(db, estimate.CustomerId, [], estimate.Own));

    internal static async Task<List<EstimateSummary>> ListAsync(LedgerDb db, int? customerId)
    {
        var rows = await db.Estimates.AsNoTracking().Include(e => e.Customer).Include(e => e.Project).Where(e => customerId == null || e.CustomerId == customerId).OrderByDescending(e => e.Date).ThenByDescending(e => e.Id).ToListAsync();
        var billed = await db.Sales.Where(s => s.EstimateId != null && !s.Transaction.IsVoid).SelectMany(s => s.Lines.Where(l => l.EstimateLine != null), (s, l) => new { Id = s.EstimateId!.Value, l.Cents })
            .GroupBy(x => x.Id).Select(g => new { g.Key, Cents = g.Sum(x => x.Cents) }).ToDictionaryAsync(g => g.Key, g => g.Cents);
        var fees = await BillingService.FeesBilledAsync(db);
        return [.. rows.Select(e => Summary(e, billed.GetValueOrDefault(e.Id), fees))];
    }

    /// <summary>For a fixed-fee project, what's billed is the part of the fee invoiced.  Hourly projects are billed by the hour, so nothing is left here.</summary>
    private static EstimateSummary Summary(Estimate e, long billed, Dictionary<int, long> fees)
    {
        var subtotal = e.TotalCents - e.TaxCents;
        var left = subtotal - billed;
        if (e.Project is { } p) (billed, left) = p.Billing == ProjectBilling.Fixed ? (fees.GetValueOrDefault(p.Id), p.FeeCents!.Value - fees.GetValueOrDefault(p.Id)) : (0, 0);
        var done = left <= 0 && billed > 0;
        return new(e.Id, e.Number, e.Date, e.ExpiresOn, e.CustomerId, e.Customer.Name, Money.FromCents(e.TotalCents), Money.FromCents(billed), Money.FromCents(left), EstimateService.StatusOf(e, done, Today), OwnValues.Words(e.Own));
    }

    private static async Task<EstimateInfo> LoadAsync(LedgerDb db, int id)
    {
        var e = await DocumentAsync(db, id);
        var billed = await EstimateService.BilledAsync(db, id);
        var invoices = await db.Sales.Where(s => s.EstimateId == id).OrderBy(s => s.Transaction.Date).ThenBy(s => s.Id).Select(s => new { s.Id, s.Transaction.Number, s.Transaction.Date, s.TotalCents, s.Transaction.IsVoid }).ToListAsync();
        var hourly = e.Lines.Where(l => l.QuantityE4 > 0 && l.QuantityE4 != Money.ToE4(1)).ToList();
        var rates = hourly.Select(l => l.RateE4).Distinct().ToList();
        return new(Summary(e, billed.Values.Sum(), await BillingService.FeesBilledAsync(db)), e.Version, e.BillTo, e.Message, Money.FromE4(e.TaxPercentE4), e.TaxName, Money.FromCents(e.TotalCents - e.TaxCents), Money.FromCents(e.TaxCents), e.SentAt, e.AnsweredOn,
            e.ProjectId, e.Project?.Name ?? "", e.ProjectId is null && invoices.All(i => i.IsVoid), Money.FromE4(hourly.Sum(l => l.QuantityE4)), rates.Count == 1 ? Money.FromE4(rates[0]) : null,
            [.. e.Lines.Select(l => new EstimateLineInfo(l.ServiceId, l.Description, Money.FromE4(l.QuantityE4), Money.FromE4(l.RateE4), Money.FromCents(l.Cents), l.AccountId, l.Taxable, Money.FromCents(billed.GetValueOrDefault(l.LineNumber))))],
            [.. invoices.Select(i => new EstimateInvoice(i.Id, i.Number, i.Date, Money.FromCents(i.TotalCents), i.IsVoid))], e.PoNumber, OwnValues.Read(e.Own));
    }
}
