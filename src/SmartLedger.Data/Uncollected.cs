using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <param name="Amount">What you were shown as still owed, so nothing is written off that you didn't see.</param>
/// <param name="Note">Why, for your own records.</param>
public record UncollectedInput(DateOnly Date, decimal Amount, string Note, string? OverrideReason = null);

/// <summary>
/// Gives up on money a customer still owes.  It's a credit memo that mirrors the unpaid part of the invoice, line by line.
/// On the cash basis the two cancel exactly, because that income never counted.
/// </summary>
public class UncollectedService(LedgerDb db, LedgerService ledger)
{
    public async Task<List<EffectLine>> PreviewAsync(int invoiceId, UncollectedInput input) => await ledger.PreviewAsync((await PrepareAsync(invoiceId, input)).Draft);

    public Task<int> WriteOffAsync(int invoiceId, UncollectedInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var (draft, document) = await PrepareAsync(invoiceId, input);
        var entry = await ledger.PostAsync(draft, user, input.OverrideReason, new(null, new { WritesOffInvoice = invoiceId, document.TotalCents, Note = document.Message }));
        document.Id = entry.Id;
        db.Sales.Add(document);
        db.Applications.Add(new() { SourceId = entry.Id, InvoiceId = invoiceId, Date = input.Date, Cents = document.TotalCents });
        db.Note(user, "Wrote off", "Invoice", invoiceId, $"{Money.Format(document.TotalCents)} of invoice {draft.Memo["Write off invoice ".Length..]}{(document.Message == "" ? "" : $": {document.Message}")}");
        await db.SaveChangesAsync();
        await ledger.CheckHistoryAsync(entry.Id, input.Date, user, input.OverrideReason);
        return invoiceId;
    });

    private async Task<(EntryDraft Draft, SalesDocument Document)> PrepareAsync(int invoiceId, UncollectedInput input)
    {
        var invoice = await db.Sales.AsNoTracking().Include(s => s.Transaction).Include(s => s.Lines).SingleOrDefaultAsync(s => s.Id == invoiceId && s.Transaction.Type == TransactionType.Invoice) ?? throw new RecordNotFoundException("invoice");
        if (invoice.Transaction.IsVoid) throw new LedgerException("This invoice is void, so there's nothing to write off.");
        var used = await db.Applications.AsNoTracking().Where(a => a.InvoiceId == invoiceId).Select(a => new { a.Cents, a.Date }).ToListAsync();
        var paid = used.Sum(a => a.Cents);
        var left = invoice.TotalCents - paid;
        if (left <= 0) throw new LedgerException("Nothing is owed on this invoice, so there's nothing to write off.");
        if (Money.ToCents(input.Amount) != left) throw new StaleRecordException();
        if (input.Date < invoice.Transaction.Date) throw new LedgerException("The date can't be before the invoice.");
        // The write-off takes what's left after every payment, so it has to come after them.
        if (used.Count > 0 && input.Date < used.Max(a => a.Date)) throw new LedgerException($"The date can't be before the last payment or credit, on {used.Max(a => a.Date):MMMM d, yyyy}.");
        if (input.Date > DateOnly.FromDateTime(DateTime.Today)) throw new LedgerException("The date can't be in the future.");
        var note = input.Note.Trim();
        if (note.Length > 500) throw new LedgerException("Keep the note to 500 characters or fewer.");

        // The same split the cash basis will make of this credit, so every account comes out to zero there.
        var lines = invoice.Lines.Where(l => l.Cents != 0).OrderBy(l => l.LineNumber).ToList();
        var shares = CashBasis.Allocate([.. lines.Select(l => l.Cents), .. invoice.TaxCents == 0 ? Array.Empty<long>() : [invoice.TaxCents]], paid, left);
        var tax = invoice.TaxCents == 0 ? 0 : shares[^1];
        var number = await NumberAsync(invoice.Transaction.Number);
        var document = new SalesDocument
        {
            CustomerId = invoice.CustomerId, BillTo = invoice.BillTo, DueDate = input.Date, Message = note, TaxName = tax == 0 ? "" : invoice.TaxName, TaxPercentE4 = invoice.TaxPercentE4, TaxCents = tax, TotalCents = left, WritesOffId = invoiceId,
            Lines = [.. lines.Select((l, i) => (Line: l, Cents: shares[i])).Where(x => x.Cents != 0).Select((x, i) => new SalesLine
            {
                LineNumber = i + 1, ServiceId = x.Line.ServiceId, Description = $"Written off: {(x.Line.Description == "" ? $"invoice {invoice.Transaction.Number}" : x.Line.Description)}", QuantityE4 = Money.ToE4(1), RateE4 = Money.ToE4(Money.FromCents(x.Cents)),
                Cents = x.Cents, AccountId = x.Line.AccountId, Taxable = x.Line.Taxable, ProjectId = x.Line.ProjectId, TagId = x.Line.TagId,
            })],
        };
        var receivable = await db.Accounts.Where(a => a.Role == SystemRole.AccountsReceivable).Select(a => a.Id).SingleAsync();
        var posting = new List<PostingLine> { new(receivable, -left) };
        posting.AddRange(document.Lines.Select(l => new PostingLine(l.AccountId, l.Cents, l.Description, l.TagId)));
        if (tax != 0) posting.Add(new(await db.Accounts.Where(a => a.Role == SystemRole.SalesTaxPayable).Select(a => a.Id).SingleAsync(), tax, "Sales tax"));
        return (new(TransactionType.CreditMemo, input.Date, number, $"Write off invoice {invoice.Transaction.Number}", posting), document);
    }

    /// <summary>Named after its invoice: WO-1001.  Writing it off again after an undo makes WO-1001-2.</summary>
    private async Task<string> NumberAsync(string invoice)
    {
        var first = $"WO-{invoice}";
        var taken = (await db.Transactions.Where(t => t.Type == TransactionType.CreditMemo && t.Number.StartsWith(first)).Select(t => t.Number).ToListAsync()).ToHashSet();
        var number = first;
        for (var n = 2; taken.Contains(number); n++) number = $"{first}-{n}";
        return number;
    }

    /// <summary>A live write-off has to be undone before its invoice can change, or the two would stop matching.</summary>
    public static async Task CheckNotWrittenOffAsync(LedgerDb db, int invoiceId)
    {
        if (await db.Sales.AnyAsync(s => s.WritesOffId == invoiceId && !s.Transaction.IsVoid)) throw new LedgerException("This invoice was written off.  Undo the write-off first.");
    }
}
