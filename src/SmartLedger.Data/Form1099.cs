using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

public partial class ReportService
{
    private const string OldBooks = "From old books";
    private enum PaidBy { Bank, Card, OldBooks }
    private record PaidOut(int VendorId, int Id, TransactionType Type, DateOnly Date, string Number, IReadOnlyList<string> For, PaidBy By, long Cents);

    /// <summary>What each vendor marked for a 1099 was paid, by the date the money left.  Card payments are kept apart, because the card company reports those.</summary>
    private async Task<Built> Form1099Async(DateOnly from, DateOnly to, bool detail)
    {
        var vendors = await db.Vendors.AsNoTracking().Where(v => v.Is1099).ToListAsync();
        var paid = (await db.Expenses.AsNoTracking().Where(e => !e.Transaction.IsVoid && e.Vendor!.Is1099 && e.Transaction.Date >= from && e.Transaction.Date <= to)
            .Select(e => new
            {
                VendorId = e.VendorId!.Value, e.Id, e.Transaction.Date, e.Transaction.Number, e.Account.Type, e.IsRefund, e.Cents,
                For = e.Lines.OrderBy(l => l.LineNumber).Select(l => l.Account.Name).ToList(), Imported = db.ImportedEntries.Any(i => i.Id == e.Id),
            }).ToListAsync())
            // The import can't tell how an old cost was paid, so those are shown but never counted.
            .Select(e => new PaidOut(e.VendorId, e.Id, TransactionType.Expense, e.Date, e.Number, e.For, e.Imported ? PaidBy.OldBooks : e.Type == AccountType.CreditCard ? PaidBy.Card : PaidBy.Bank, e.IsRefund ? -e.Cents : e.Cents)).ToList();

        var payments = await db.BillPayments.AsNoTracking().Where(p => !p.Transaction.IsVoid && p.Vendor.Is1099 && p.Transaction.Date >= from && p.Transaction.Date <= to)
            .Select(p => new { p.VendorId, p.Id, p.Transaction.Date, p.Transaction.Number, p.Account.Type, p.Cents }).ToListAsync();
        var ids = payments.Select(p => p.Id).ToList();
        var bought = (await db.BillShares.AsNoTracking().Where(s => ids.Contains(s.SourceId)).SelectMany(s => s.Bill.Lines, (s, l) => new { s.SourceId, s.BillId, l.LineNumber, l.Account.Name }).ToListAsync()).ToLookup(x => x.SourceId);
        paid.AddRange(payments.Select(p => new PaidOut(p.VendorId, p.Id, TransactionType.BillPayment, p.Date, p.Number, [.. bought[p.Id].OrderBy(x => x.BillId).ThenBy(x => x.LineNumber).Select(x => x.Name)], p.Type == AccountType.CreditCard ? PaidBy.Card : PaidBy.Bank, p.Cents)));

        var ways = paid.Any(p => p.By == PaidBy.OldBooks) ? 3 : 2;
        List<decimal?> Values(IEnumerable<PaidOut> items, bool zeros = false)
        {
            var sums = new long[ways];
            foreach (var p in items) sums[(int)p.By] += p.Cents;
            return [.. sums.Select(s => s == 0 && !zeros ? (decimal?)null : Money.FromCents(s))];
        }
        static string Names(IEnumerable<string> names) => string.Join(", ", names.Distinct());
        var rows = new List<ReportRow>();
        foreach (var v in vendors.OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase))
        {
            var mine = paid.Where(p => p.VendorId == v.Id).OrderBy(p => p.Date).ThenBy(p => p.Id).ToList();
            if (mine.Count == 0) continue;
            rows.Add(new(ReportRowKind.Line, 0, [v.Name, string.Join(", ", v.Address.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)), Names(mine.SelectMany(p => p.For))], Values(mine)));
            if (detail) rows.AddRange(mine.Select(p => new ReportRow(ReportRowKind.Detail, 1, [$"{Text(p.Date)}  {p.Number}".Trim(), "", Names(p.For)], Values([p]), null, p.Id, p.Type)));
        }
        if (rows.Count > 0) rows.Add(new(ReportRowKind.Total, 0, ["", "", "Total"], Values(paid, true)));
        List<ReportColumn> columns = [new("Bank or check"), new("Card, not reported")];
        if (ways == 3) columns.Add(new(OldBooks));
        return new("1099 Totals", ["Vendor", "Address", "For"], columns, rows);
    }
}
