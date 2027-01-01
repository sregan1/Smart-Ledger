using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>Unpaid lists what's still open on a day.  Activity lists everything that happened between two dates.</summary>
public enum StatementKind { Unpaid, Activity }

/// <summary>An invoice, or a credit that isn't used up.</summary>
/// <param name="Cents">What's left.  Negative for a credit.</param>
public record OpenItem(int Id, TransactionType Type, string Number, DateOnly Date, DateOnly DueDate, int CustomerId, string CustomerName, long TotalCents, long Cents)
{
    /// <summary>Everything open on a day.  The aging report and statements both use this, so they always agree.</summary>
    public static async Task<List<OpenItem>> AsOfAsync(LedgerDb db, DateOnly asOf, int? customerId = null)
    {
        var documents = await db.Sales.AsNoTracking().Where(s => !s.Transaction.IsVoid && s.Transaction.Date <= asOf && (customerId == null || s.CustomerId == customerId)).Select(s => new
        {
            s.Id, s.Transaction.Type, s.Transaction.Number, s.Transaction.Date, s.DueDate, s.CustomerId, s.Customer.Name, s.TotalCents,
            Used = db.Applications.Where(a => (a.InvoiceId == s.Id || a.SourceId == s.Id) && a.Date <= asOf).Sum(a => a.Cents),
        }).ToListAsync();
        var payments = await db.Payments.AsNoTracking().Where(p => !p.Transaction.IsVoid && p.Transaction.Date <= asOf && (customerId == null || p.CustomerId == customerId)).Select(p => new
        {
            p.Id, p.Transaction.Type, p.Transaction.Number, p.Transaction.Date, DueDate = p.Transaction.Date, p.CustomerId, p.Customer.Name, TotalCents = p.Cents, Used = db.Applications.Where(a => a.SourceId == p.Id && a.Date <= asOf).Sum(a => a.Cents),
        }).ToListAsync();
        return [.. documents.Concat(payments).Select(d => (d, Sign: d.Type == TransactionType.Invoice ? 1 : -1))
            .Select(x => new OpenItem(x.d.Id, x.d.Type, x.d.Number, x.d.Date, x.d.DueDate, x.d.CustomerId, x.d.Name, x.Sign * x.d.TotalCents, x.Sign * (x.d.TotalCents - x.d.Used))).Where(x => x.Cents != 0)];
    }
}

/// <param name="Amount">Positive adds to what's owed.</param>
/// <param name="Balance">For Unpaid, what's left on this one.  For Activity, what's owed after it.</param>
public record StatementLine(int Id, TransactionType Type, string Name, DateOnly Date, DateOnly? DueDate, decimal Amount, decimal Balance);
/// <param name="Opening">What was owed before the first date.  Zero for Unpaid.</param>
/// <param name="Overdue">The part of the balance that's late.</param>
public record CustomerStatement(int CustomerId, string CustomerName, StatementKind Kind, DateOnly? From, DateOnly To, decimal Opening, IReadOnlyList<StatementLine> Lines, decimal Balance, decimal Overdue);
public record StatementChoice(int CustomerId, string CustomerName, string Email, decimal Balance, decimal Overdue, DateTime? LastSent);

public class CustomerStatementService(LedgerDb db)
{
    /// <summary>Everyone with something to show.</summary>
    public async Task<List<StatementChoice>> ListAsync(StatementKind kind, DateOnly? from, DateOnly to)
    {
        Check(kind, from, to);
        var open = (await OpenItem.AsOfAsync(db, to)).ToLookup(o => o.CustomerId);
        var active = kind == StatementKind.Unpaid ? [] : (await ActivityAsync(null, to)).Where(a => a.Date >= from).Select(a => a.CustomerId).ToHashSet();
        var ids = open.Select(g => g.Key).Union(active).ToList();
        var sent = await db.Emails.Where(e => e.CustomerId != null && e.Status == EmailStatus.Sent).GroupBy(e => e.CustomerId!.Value).Select(g => new { g.Key, At = g.Max(e => e.At) }).ToDictionaryAsync(g => g.Key, g => g.At);
        return [.. (await db.Customers.AsNoTracking().Where(c => ids.Contains(c.Id)).OrderBy(c => c.Name).ToListAsync()).Select(c =>
            new StatementChoice(c.Id, c.Name, c.Email, Money.FromCents(open[c.Id].Sum(o => o.Cents)), Overdue(open[c.Id], to), sent.TryGetValue(c.Id, out var at) ? at : null))];
    }

    public async Task<CustomerStatement> CreateAsync(int customerId, StatementKind kind, DateOnly? from, DateOnly to)
    {
        Check(kind, from, to);
        var name = await db.Customers.Where(c => c.Id == customerId).Select(c => c.Name).SingleOrDefaultAsync() ?? throw new RecordNotFoundException("customer");
        var open = await OpenItem.AsOfAsync(db, to, customerId);
        var balance = Money.FromCents(open.Sum(o => o.Cents));
        if (kind == StatementKind.Unpaid)
            return new(customerId, name, kind, null, to, 0, [.. open.OrderBy(o => o.Date).ThenBy(o => o.Id).Select(o => new StatementLine(o.Id, o.Type, NameOf(o.Type, o.Number), o.Date, o.Type == TransactionType.Invoice ? o.DueDate : null, Money.FromCents(o.TotalCents), Money.FromCents(o.Cents)))], balance, Overdue(open, to));

        var all = await ActivityAsync(customerId, to);
        var opening = all.Where(a => a.Date < from).Sum(a => a.Cents);
        var running = opening;
        var lines = new List<StatementLine>();
        // On the same day, what was billed comes before what was paid.
        foreach (var a in all.Where(a => a.Date >= from).OrderBy(a => a.Date).ThenByDescending(a => a.Cents > 0).ThenBy(a => a.Id))
            lines.Add(new(a.Id, a.Type, a.IsReceipt ? $"Sales receipt {a.Number}" : NameOf(a.Type, a.Number), a.Date, a.DueDate, Money.FromCents(a.Cents), Money.FromCents(running += a.Cents)));
        return new(customerId, name, kind, from, to, Money.FromCents(opening), lines, Money.FromCents(running), Overdue(open, to));
    }

    private sealed record Activity(int Id, int CustomerId, TransactionType Type, string Number, DateOnly Date, DateOnly? DueDate, long Cents, bool IsReceipt = false);

    private async Task<List<Activity>> ActivityAsync(int? customerId, DateOnly to)
    {
        var sales = await db.Sales.AsNoTracking().Where(s => !s.Transaction.IsVoid && s.Transaction.Date <= to && (customerId == null || s.CustomerId == customerId)).Select(s => new { s.Id, s.CustomerId, s.Transaction.Type, s.Transaction.Number, s.Transaction.Date, s.DueDate, s.TotalCents, IsReceipt = s.ReceiptPaymentId != null }).ToListAsync();
        var payments = await db.Payments.AsNoTracking().Where(p => !p.Transaction.IsVoid && p.Transaction.Date <= to && (customerId == null || p.CustomerId == customerId)).Select(p => new { p.Id, p.CustomerId, p.Transaction.Number, p.Transaction.Date, p.Cents }).ToListAsync();
        var refunds = await db.Refunds.AsNoTracking().Where(r => !r.Transaction.IsVoid && r.Transaction.Date <= to && (customerId == null || r.CustomerId == customerId)).Select(r => new { r.Id, r.CustomerId, r.Transaction.Number, r.Transaction.Date, r.Cents }).ToListAsync();
        return [
            .. sales.Select(s => new Activity(s.Id, s.CustomerId, s.Type, s.Number, s.Date, s.Type == TransactionType.Invoice && !s.IsReceipt ? s.DueDate : null, s.Type == TransactionType.Invoice ? s.TotalCents : -s.TotalCents, s.IsReceipt)),
            .. payments.Select(p => new Activity(p.Id, p.CustomerId, TransactionType.Payment, p.Number, p.Date, null, -p.Cents)),
            .. refunds.Select(r => new Activity(r.Id, r.CustomerId, TransactionType.Refund, r.Number, r.Date, null, r.Cents))];
    }

    private static decimal Overdue(IEnumerable<OpenItem> open, DateOnly to) => Money.FromCents(open.Where(o => o.Type == TransactionType.Invoice && o.DueDate < to).Sum(o => o.Cents));

    private static string NameOf(TransactionType type, string number) => ((type == TransactionType.CreditMemo ? "Credit memo" : type.ToString()) + " " + number).Trim();

    private static void Check(StatementKind kind, DateOnly? from, DateOnly to)
    {
        if (!Enum.IsDefined(kind)) throw new LedgerException("Choose what to show.");
        if (to.Year is < 1980 or > 2200 || from?.Year is < 1980 or > 2200) throw new LedgerException("Check the statement's dates.");
        if (kind == StatementKind.Activity && from is null) throw new LedgerException("Choose the first date.");
        if (kind == StatementKind.Activity && from > to) throw new LedgerException("The first date is after the last.  Switch them around.");
    }
}
