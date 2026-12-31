using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>A receipt waiting to be put with its charge.  Then it becomes an <see cref="Attachment"/>.</summary>
public class Receipt
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long Size { get; set; }
    public DateTime AddedAt { get; set; }
    public byte[] Data { get; set; } = [];
    /// <summary>The words read from it.  Null when it couldn't be read.</summary>
    public string? Text { get; set; }
}

/// <param name="IsLikely">Good enough to suggest.  The rest only share the amount.</param>
public record ReceiptMatch(int ExpenseId, DateOnly Date, string Name, string AccountName, decimal Amount, bool IsRefund, bool HasReceipt, bool IsLikely);
/// <param name="WasRead">False when no words could be read, so there's nothing to match by.</param>
/// <param name="Matches">Best first.</param>
public record ReceiptInfo(int Id, string Name, string ContentType, DateTime AddedAt, bool WasRead, decimal? Total, DateOnly? Date, IReadOnlyList<ReceiptMatch> Matches);
public record MissingReceipt(int ExpenseId, DateOnly Date, string Name, string AccountName, string Category, decimal Amount);

/// <summary>Receipts waiting for a charge, and charges waiting for a receipt.</summary>
public class ReceiptService(LedgerDb db, SpendingService spending, LedgerService ledger)
{
    public async Task<List<ReceiptInfo>> ListAsync(DateOnly today)
    {
        var waiting = await db.Receipts.AsNoTracking().OrderBy(r => r.Id).Select(r => new { r.Id, r.Name, r.ContentType, r.AddedAt, r.Text }).ToListAsync();
        var read = waiting.Select(r => (Receipt: r, Facts: ReceiptText.Read(r.Text ?? "", today))).ToList();
        var amounts = read.SelectMany(r => r.Facts.Cents).ToHashSet();
        var charges = (await db.Expenses.AsNoTracking().Where(e => !e.Transaction.IsVoid && !db.ImportedEntries.Any(i => i.Id == e.Id)).Select(e => new
        {
            e.Id, e.Transaction.Date, Vendor = e.Vendor == null ? "" : e.Vendor.Name, e.Transaction.Memo, Account = e.Account.Name, e.Cents, e.IsRefund, Has = db.Attachments.Any(a => a.TransactionId == e.Id),
        }).ToListAsync()).Where(e => amounts.Contains(e.Cents)).ToList();
        return [.. read.Select(r =>
        {
            var fits = charges.Select(c => (Charge: c, Score: ReceiptText.Fit(r.Facts, r.Receipt.Text ?? "", c.Cents, c.Date, $"{c.Vendor} {c.Memo}"))).Where(f => f.Score > 0)
                // One that already has a receipt is probably a different purchase.
                .OrderBy(f => f.Charge.Has).ThenByDescending(f => f.Score).ThenByDescending(f => f.Charge.Date).ThenBy(f => f.Charge.Id).Take(5).ToList();
            return new ReceiptInfo(r.Receipt.Id, r.Receipt.Name, r.Receipt.ContentType, DateTime.SpecifyKind(r.Receipt.AddedAt, DateTimeKind.Utc), !string.IsNullOrWhiteSpace(r.Receipt.Text), r.Facts.Total is { } t ? Money.FromCents(t) : null, r.Facts.Date,
                [.. fits.Select(f => new ReceiptMatch(f.Charge.Id, f.Charge.Date, f.Charge.Vendor != "" ? f.Charge.Vendor : f.Charge.Memo, f.Charge.Account, Money.FromCents(f.Charge.Cents), f.Charge.IsRefund, f.Charge.Has,
                    // Two that fit equally well mean it can't tell, so it doesn't pretend to.
                    !f.Charge.Has && f.Score >= ReceiptText.GoodFit && f == fits[0] && (fits.Count == 1 || fits[1].Charge.Has || fits[1].Score < f.Score)))]);
        })];
    }

    public async Task<int> AddAsync(string name, byte[] data, string? text)
    {
        var (clean, type) = SpendingService.CheckFile(name, data);
        var hash = SHA256.HashData(data);
        // The same file twice is a slip, whether it's still waiting or already with a charge.
        if ((await db.Receipts.Where(r => r.Size == data.Length).Select(r => r.Data).ToListAsync()).Any(d => SHA256.HashData(d).SequenceEqual(hash))) throw new LedgerException($"{clean} is already waiting here.");
        if ((await db.Attachments.Where(a => a.Size == data.Length && !a.Transaction.IsVoid).Select(a => a.Data).ToListAsync()).Any(d => SHA256.HashData(d).SequenceEqual(hash))) throw new LedgerException($"{clean} is already with one of your charges.");
        var receipt = new Receipt { Name = clean, ContentType = type, Size = data.Length, AddedAt = DateTime.UtcNow, Data = data, Text = text is { Length: > 20_000 } ? text[..20_000] : text };
        db.Receipts.Add(receipt);
        await db.SaveChangesAsync();
        return receipt.Id;
    }

    public Task AttachAsync(int id, int expenseId, string user) => ledger.InTransactionAsync(async () =>
    {
        var receipt = await db.Receipts.FindAsync(id) ?? throw new RecordNotFoundException("receipt");
        var expense = await db.Expenses.Include(e => e.Transaction).SingleOrDefaultAsync(e => e.Id == expenseId) ?? throw new RecordNotFoundException("expense");
        if (expense.Transaction.IsVoid) throw new LedgerException("That expense was voided.  Choose another one.");
        await spending.AttachAsync(expenseId, receipt.Name, receipt.Data, user);
        db.Receipts.Remove(receipt);
        return await db.SaveChangesAsync();
    });

    public async Task RemoveAsync(int id)
    {
        db.Receipts.Remove(await db.Receipts.FindAsync(id) ?? throw new RecordNotFoundException("receipt"));
        await db.SaveChangesAsync();
    }

    public async Task<List<MissingReceipt>> MissingAsync(DateOnly from, DateOnly to)
    {
        var cents = await db.Company.Select(c => c.ReceiptLeastCents).SingleAsync();
        return [.. (await db.Expenses.AsNoTracking().Where(e => !e.Transaction.IsVoid && !e.IsRefund && !e.NoReceipt && e.Cents >= cents && e.Transaction.Date >= from && e.Transaction.Date <= to
                && !db.Attachments.Any(a => a.TransactionId == e.Id) && !db.ImportedEntries.Any(i => i.Id == e.Id))
            .OrderByDescending(e => e.Transaction.Date).ThenByDescending(e => e.Id)
            .Select(e => new { e.Id, e.Transaction.Date, Vendor = e.Vendor == null ? "" : e.Vendor.Name, e.Transaction.Memo, Account = e.Account.Name, Count = e.Lines.Count, First = e.Lines.OrderBy(l => l.LineNumber).Select(l => l.Account.Name).First(), e.Cents }).ToListAsync())
            .Select(e => new MissingReceipt(e.Id, e.Date, e.Vendor != "" ? e.Vendor : e.Memo, e.Account, e.Count == 1 ? e.First : "Split", Money.FromCents(e.Cents)))];
    }

    public async Task SetLeastAsync(decimal amount)
    {
        if (amount is < 0 or > 1_000_000) throw new LedgerException("Enter an amount of zero or more.");
        (await db.Company.SingleAsync()).ReceiptLeastCents = Money.ToCents(amount);
        await db.SaveChangesAsync();
    }
    public async Task<decimal> LeastAsync() => Money.FromCents(await db.Company.Select(c => c.ReceiptLeastCents).SingleAsync());

    /// <summary>Some charges never come with one, such as a bank fee.</summary>
    public async Task SetNeededAsync(int expenseId, bool needed)
    {
        var expense = await db.Expenses.FindAsync(expenseId) ?? throw new RecordNotFoundException("expense");
        expense.NoReceipt = !needed;
        await db.SaveChangesAsync();
    }
}

public partial class ReportService
{
    /// <summary>Only for those who keep receipts here, so nobody else is asked about them.</summary>
    private async Task AddReceiptsAsync(List<BookTask> tasks, DateOnly? from = null, DateOnly? to = null)
    {
        var waiting = await db.Receipts.CountAsync();
        if (waiting == 0 && !await db.Attachments.AnyAsync(a => a.Transaction.Type == TransactionType.Expense)) return;
        tasks.Add(new(TaskKind.Receipts, waiting, 0, []));
        if (from is not { } first || to is not { } last) return;
        var missing = await new ReceiptService(db, new(db, new(db)), new(db)).MissingAsync(first, last);
        tasks.Add(new(TaskKind.MissingReceipts, missing.Count, missing.Sum(m => m.Amount), []));
    }

    private async Task<Built> MissingReceiptsAsync(DateOnly from, DateOnly to)
    {
        var spending = new SpendingService(db, new LedgerService(db));
        var missing = await new ReceiptService(db, spending, new LedgerService(db)).MissingAsync(from, to);
        var rows = missing.OrderBy(m => m.Date).ThenBy(m => m.ExpenseId).Select(m => new ReportRow(ReportRowKind.Line, 0, [Text(m.Date), m.Name, m.Category, m.AccountName], [m.Amount], null, m.ExpenseId, TransactionType.Expense)).ToList();
        if (rows.Count > 0) rows.Add(new(ReportRowKind.Total, 0, ["", "", "", missing.Count == 1 ? "1 charge" : $"{missing.Count} charges"], [missing.Sum(m => m.Amount)]));
        return new("Charges Without a Receipt", ["Date", "Paid to", "Category", "Paid from"], [new("Amount")], rows);
    }
}
