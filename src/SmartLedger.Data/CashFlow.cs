using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

public partial class ReportService
{
    /// <summary>
    /// Explains why the money in the bank changed by a different amount than the profit.  Every entry balances, so
    /// whatever cash did is exactly the opposite of what all the other accounts did.
    /// </summary>
    private async Task<Built> CashFlowAsync(Setup setup, DateOnly from, ReportOptions options)
    {
        var spans = Spans(from, options.To, options.Compare);
        var table = new Table(spans, options.Compare);
        var (moves, starts, brought, sold) = (new List<Dictionary<int, long>>(), new List<Dictionary<int, long>>(), new List<Dictionary<int, long>>(), new List<Dictionary<int, long>>());
        foreach (var span in spans)
        {
            moves.Add(await SumBetweenAsync(span.From, span.To, setup.Cash));
            starts.Add(await SumBetweenAsync(DateOnly.MinValue, span.From.AddDays(-1), setup.Cash));
            // Starting balances aren't things that happened, so buying the old equipment shouldn't show up here.
            brought.Add(await SumAsync(db.Lines.Where(l => !l.Transaction.IsVoid && l.Transaction.Type == TransactionType.OpeningBalance && l.Transaction.Date >= span.From && l.Transaction.Date <= span.To)));
            // A sale shows as the money received, not as the cost and depreciation it takes off the books.
            sold.Add(await SumAsync(db.Lines.Where(l => !l.Transaction.IsVoid && l.Transaction.Type == TransactionType.Disposal && l.Transaction.Date >= span.From && l.Transaction.Date <= span.To)));
        }
        // Checks waiting to be deposited are money you have.
        static bool IsCash(Account a) => a.Type == AccountType.Bank || a.Role == SystemRole.UndepositedFunds;
        long[] Each(Func<int, long> value) => [.. Enumerable.Range(0, spans.Count).Select(value)];
        long[] Plus(long[] a, long[] b) => [.. a.Zip(b, (x, y) => x + y)];
        var cash = setup.Accounts.Where(IsCash).Select(a => a.Id).ToList();
        var profitAccounts = setup.Accounts.Where(a => AccountRules.IsProfitAndLoss(a.Type)).Select(a => a.Id).ToList();

        long[] Group(string title, string total, IEnumerable<(string Name, long[] Values, int? AccountId)> lines)
        {
            var shown = lines.Where(l => l.Values.Any(v => v != 0)).ToList();
            var sum = shown.Aggregate(new long[spans.Count], (s, l) => Plus(s, l.Values));
            if (shown.Count == 0) return sum;
            table.Section(title);
            foreach (var (name, values, id) in shown) table.Rows.Add(table.Row(ReportRowKind.Line, 1, name, values, id));
            table.Add(ReportRowKind.Subtotal, 0, total, sum);
            return sum;
        }
        IEnumerable<(string, long[], int?)> Of(Func<Account, bool> which, Func<Account, string> name) =>
            setup.Accounts.Where(a => which(a) && !IsCash(a)).Select(a => (name(a), Each(i => brought[i].GetValueOrDefault(a.Id) - moves[i].GetValueOrDefault(a.Id) + sold[i].GetValueOrDefault(a.Id)), (int?)a.Id));

        var profit = Each(i => -profitAccounts.Sum(a => moves[i].GetValueOrDefault(a)));
        var running = Group("Running the business", "Cash from running the business",
        [
            ("Net income (profit)", profit, null),
            .. Of(IsWriteOff, _ => "Depreciation, which uses no cash"),
            ("Gain or loss on equipment, which is counted below", Each(i => profitAccounts.Sum(a => sold[i].GetValueOrDefault(a))), null),
            .. Of(a => a.Type == AccountType.AccountsReceivable, _ => setup.Cash ? "Paid by customers but not used on an invoice" : "Billed to customers but not received"),
            .. Of(a => a.Type == AccountType.OtherCurrentAsset, a => a.Name),
            .. Of(a => a.Type == AccountType.CreditCard, a => $"Charged to {a.Name} but not paid"),
            .. Of(a => a.Type == AccountType.AccountsPayable, _ => "Bills received but not paid"),
            .. Of(a => a.Type == AccountType.CurrentLiability, a => $"{a.Name}, owed but not paid"),
        ]);
        var things = Group("Buying and selling equipment", "Cash from equipment",
        [
            .. Of(a => a.Type == AccountType.FixedAsset && !IsWriteOff(a), a => a.Name),
            ("Equipment sold", Each(i => cash.Sum(a => sold[i].GetValueOrDefault(a))), null),
        ]);
        var owners = Group("Owners and loans", "Cash from owners and loans", Of(a => a.Type is AccountType.LongTermLiability or AccountType.Equity, a => a.Name));
        var old = Group("Your old books", "Cash you started with", [("Starting balances", Each(i => -brought[i].Where(b => !cash.Contains(b.Key) && !profitAccounts.Contains(b.Key)).Sum(b => b.Value)), null)]);

        var change = Plus(Plus(running, things), Plus(owners, old));
        var start = Each(i => cash.Sum(a => starts[i].GetValueOrDefault(a)));
        if (table.Rows.Count == 0 && start.All(v => v == 0)) return new("Cash Flow", [""], table.Columns, []);
        table.Add(ReportRowKind.Total, 0, "Change in cash", change);
        table.Add(ReportRowKind.Line, 0, "Cash at the start", start);
        table.Add(ReportRowKind.Total, 0, "Cash at the end", Plus(start, change));
        return new("Cash Flow", [""], table.Columns, table.Rows);
    }
}
