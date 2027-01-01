using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <param name="Sale">Its due date and terms are ignored, because it's already paid.</param>
/// <param name="AccountId">A bank account, or Undeposited Funds for a check waiting to go to the bank.</param>
public record SalesReceiptInput(SalesInput Sale, PaymentMethod Method, string Reference, int AccountId);

/// <summary>
/// Work paid for on the spot.  It's an invoice and the payment for all of it, saved, changed, and voided together, so
/// reports, statements, deposits, and bank matching treat it like any other.
/// </summary>
public class SalesReceiptService(LedgerDb db, LedgerService ledger, SalesService sales, PaymentService payments)
{
    /// <summary>The net result.  What the customer owes goes up and down by the same amount, so it isn't shown.</summary>
    public async Task<List<EffectLine>> PreviewAsync(SalesReceiptInput input)
    {
        var (sale, _) = await sales.PrepareAsync(TransactionType.Invoice, PaidNow(input), []);
        var total = sale.Lines[0].Cents;
        await payments.PrepareAsync(Payment(input, total, [], 0));
        return await ledger.PreviewAsync(sale with { Lines = [new(input.AccountId, total), .. sale.Lines.Skip(1)] });
    }

    public Task<int> CreateAsync(SalesReceiptInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var id = await sales.CreateAsync(TransactionType.Invoice, PaidNow(input), user);
        var document = await db.Sales.SingleAsync(s => s.Id == id);
        document.ReceiptPaymentId = await payments.CreateAsync(Payment(input, document.TotalCents, [new(id, Money.FromCents(document.TotalCents))], 0), user);
        await db.SaveChangesAsync();
        return id;
    });

    /// <param name="input">The version is the sale's own.</param>
    public Task<int> UpdateAsync(int id, SalesReceiptInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var paymentId = await PaymentOfAsync(id);
        await sales.UpdateAsync(TransactionType.Invoice, id, PaidNow(input), user, true);
        var (total, version) = (await db.Sales.Where(s => s.Id == id).Select(s => s.TotalCents).SingleAsync(), await db.Transactions.Where(t => t.Id == paymentId).Select(t => t.Version).SingleAsync());
        await payments.UpdateAsync(paymentId, Payment(input, total, [new(id, Money.FromCents(total))], version), user, true);
        return id;
    });

    public Task<int> VoidAsync(int id, int version, string user, string? overrideReason) => ledger.InTransactionAsync(async () =>
    {
        var paymentId = await PaymentOfAsync(id);
        await payments.VoidAsync(paymentId, await db.Transactions.Where(t => t.Id == paymentId).Select(t => t.Version).SingleAsync(), user, overrideReason, true);
        return await sales.VoidAsync(TransactionType.Invoice, id, version, user, overrideReason, true);
    });

    private async Task<int> PaymentOfAsync(int id) => await db.Sales.Where(s => s.Id == id).Select(s => s.ReceiptPaymentId).SingleOrDefaultAsync() ?? throw new RecordNotFoundException("sales receipt");
    private static SalesInput PaidNow(SalesReceiptInput input) => input.Sale with { DueDate = input.Sale.Date, TermName = "" };
    private static PaymentInput Payment(SalesReceiptInput input, long total, IReadOnlyList<PaymentShare> applied, int version) =>
        new(input.Sale.CustomerId, input.Sale.Date, Money.FromCents(total), input.Method, input.Reference, input.AccountId, "", applied, version, input.Sale.OverrideReason);

    /// <summary>Stops half of a sales receipt from being changed by itself.</summary>
    internal static async Task CheckNotReceiptAsync(LedgerDb db, int paymentId)
    {
        if (await db.Sales.Where(s => s.ReceiptPaymentId == paymentId).Select(s => s.Transaction.Number).SingleOrDefaultAsync() is { } number)
            throw new LedgerException($"This payment belongs to sales receipt {number}.  Open the receipt and change it there.");
    }
}

public partial class ReportService
{
    private async Task VerifyReceiptsAsync(Action<string, bool, string, string> add)
    {
        var receipts = await db.Sales.AsNoTracking().Where(s => s.ReceiptPaymentId != null).Select(s => new
        {
            IsSale = s.Transaction.Type == TransactionType.Invoice, s.CustomerId, s.TotalCents, s.Transaction.Date, s.Transaction.IsVoid,
            Paid = new { s.ReceiptPayment!.CustomerId, s.ReceiptPayment.Cents, s.ReceiptPayment.Transaction.Date, s.ReceiptPayment.Transaction.IsVoid },
            Applied = db.Applications.Where(a => a.InvoiceId == s.Id && a.SourceId == s.ReceiptPaymentId).Sum(a => a.Cents), Others = db.Applications.Count(a => (a.InvoiceId == s.Id) != (a.SourceId == s.ReceiptPaymentId)),
        }).ToListAsync();
        var wrong = receipts.Count(r => !r.IsSale || !r.Paid.Equals(new { r.CustomerId, Cents = r.TotalCents, r.Date, r.IsVoid }) || r.Applied != (r.IsVoid ? 0 : r.TotalCents) || r.Others != 0);
        add("Sales receipts are paid in full", wrong == 0, "Each one agrees with its payment.", $"{wrong} sales receipts don't agree with their payments.");
    }
}
