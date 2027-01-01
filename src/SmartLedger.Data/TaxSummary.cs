using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

public partial class ReportService
{
    /// <summary>
    /// The year's income and costs, arranged by line of the tax return this kind of business files.  Every account lands somewhere, and the last
    /// section adds back up to the profit on Profit & Loss.  This arranges numbers; it isn't a tax return.
    /// </summary>
    private async Task<Built> TaxSummaryAsync(Setup setup, DateOnly from, ReportOptions options)
    {
        var spans = Spans(from, options.To, options.Compare);
        var (table, form) = (new Table(spans, options.Compare), TaxForm.For(setup.Kind));
        var sums = new List<Dictionary<int, long>>();
        foreach (var span in spans) sums.Add(await SumBetweenAsync(span.From, span.To, setup.Cash));
        long[] Zero() => new long[spans.Count];
        long[] Plus(long[] a, long[] b) => [.. a.Zip(b, (x, y) => x + y)];
        long[] Less(long[] a, long[] b) => [.. a.Zip(b, (x, y) => x - y)];

        var accounts = setup.Accounts.Where(a => AccountRules.IsProfitAndLoss(a.Type)).Select(a => new { a, Sums = sums.Select(s => s.GetValueOrDefault(a.Id)).ToArray() }).Where(x => x.Sums.Any(v => v != 0)).ToList();
        // Income lines show credits as positive, and every other line shows debits as positive, whatever kind of account it is.
        var lines = new Dictionary<TaxLine, List<(string Name, long[] Cents, int? Id)>>();
        void Put(TaxLine line, string name, long[] cents, int? id) { if (!lines.TryGetValue(line, out var list)) lines[line] = list = []; list.Add((name, cents, id)); }
        // One left on another form's line is listed, and never lost.
        bool IsPlaced(Account a) => a.TaxLine is { } l && form.Of(l) is { Part: not TaxPart.Owners };
        foreach (var x in accounts.Where(x => IsPlaced(x.a)))
        {
            var line = x.a.TaxLine!.Value;
            if (line == TaxLine.Meals)
            {
                Put(form.MealsHalf, $"{x.a.Name}, the half you can usually deduct", [.. x.Sums.Select(TaxForm.DeductibleMeals)], x.a.Id);
                Put(TaxLine.NotDeductible, $"{x.a.Name}, the other half", [.. x.Sums.Select(c => c - TaxForm.DeductibleMeals(c))], x.a.Id);
            }
            else Put(line, x.a.Name, form.Of(line)!.Part is TaxPart.Income or TaxPart.OwnerIncome ? [.. x.Sums.Select(c => -c)] : x.Sums, x.a.Id);
        }

        long[] Part(params TaxPart[] parts)
        {
            var total = Zero();
            foreach (var info in form.Lines.Where(l => parts.Contains(l.Part) && lines.ContainsKey(l.Line)))
            {
                var items = lines[info.Line];
                var sum = items.Aggregate(Zero(), (s, i) => Plus(s, i.Cents));
                total = Plus(total, sum);
                table.Rows.Add(table.Row(ReportRowKind.Line, 1, $"{info.Number}   {info.Name}".Trim(), sum));
                foreach (var (name, cents, id) in items) table.Rows.Add(table.Row(ReportRowKind.Detail, 2, name, cents, id));
            }
            return total;
        }

        table.Section("Income");
        var sales = Part(TaxPart.Income);
        var less = Part(TaxPart.LessIncome);
        var income = Less(sales, less);
        table.Add(ReportRowKind.Subtotal, 0, form.Income, income);
        table.Section("Deductions");
        var deductions = Part(TaxPart.Deduction);
        table.Add(ReportRowKind.Subtotal, 0, form.Deductions, deductions);
        var ordinary = Less(income, deductions);
        table.Add(ReportRowKind.Total, 0, form.Result, ordinary);

        var (ownerIncome, ownerCosts) = (Zero(), Zero());
        if (form.Lines.Any(l => l.Part is TaxPart.OwnerIncome or TaxPart.OwnerCost && lines.ContainsKey(l.Line)))
        {
            table.Section(form.Apart);
            ownerIncome = Part(TaxPart.OwnerIncome);
            ownerCosts = Part(TaxPart.OwnerCost);
        }
        var loose = Zero();
        if (accounts.Any(x => !IsPlaced(x.a)))
        {
            table.Section("Not on a tax line yet");
            foreach (var x in accounts.Where(x => !IsPlaced(x.a)))
            {
                // Income above zero, and costs below, so these can be added to the profit.
                long[] effect = [.. x.Sums.Select(c => -c)];
                loose = Plus(loose, effect);
                table.Rows.Add(table.Row(ReportRowKind.Line, 1, x.a.Name, effect, x.a.Id));
            }
        }

        await OwnersAsync(setup, form, spans, table, lines);

        table.Section("How this agrees with Profit & Loss");
        table.Rows.Add(table.Row(ReportRowKind.Line, 1, form.Short, ordinary));
        if (ownerIncome.Any(v => v != 0)) table.Rows.Add(table.Row(ReportRowKind.Line, 1, form.ApartIncome, ownerIncome));
        if (ownerCosts.Any(v => v != 0)) table.Rows.Add(table.Row(ReportRowKind.Line, 1, form.ApartCosts, Less(Zero(), ownerCosts)));
        if (loose.Any(v => v != 0)) table.Rows.Add(table.Row(ReportRowKind.Line, 1, "Not on a tax line yet", loose));
        table.Add(ReportRowKind.Total, 0, "Net income (profit)", Plus(Less(Plus(ordinary, ownerIncome), ownerCosts), loose));
        return new("Tax Summary", [""], table.Columns, accounts.Count == 0 && !await AnyBetweenAsync(spans) ? [] : table.Rows);
    }

    private async Task<bool> AnyBetweenAsync(List<Span> spans)
    {
        var (from, to) = (spans.Min(s => s.From), spans.Max(s => s.To));
        return await db.Transactions.AnyAsync(t => !t.IsVoid && t.Type != TransactionType.OpeningBalance && t.Date >= from && t.Date <= to);
    }

    /// <summary>What moved between the company and its owners, and the equipment it bought.  Accountants always ask.</summary>
    private async Task OwnersAsync(Setup setup, TaxFormInfo form, List<Span> spans, Table table, Dictionary<TaxLine, List<(string Name, long[] Cents, int? Id)>> lines)
    {
        var equipment = setup.Accounts.Where(a => a.Type == AccountType.FixedAsset && !IsWriteOff(a)).Select(a => a.Id).ToList();
        List<int> On(TaxLine line) => [.. setup.Accounts.Where(a => a.TaxLine == line && !AccountRules.IsProfitAndLoss(a.Type)).Select(a => a.Id)];
        var (payouts, loans) = (On(TaxLine.Distributions), On(TaxLine.OwnerLoans));
        var rows = new (string Name, long[] Cents)[]
        {
            ("Equipment and property bought", new long[spans.Count]), ("Equipment and property sold or removed", new long[spans.Count]), (form.Draws, new long[spans.Count]),
            ("Borrowed from owners", new long[spans.Count]), (form.LoansRepaid, new long[spans.Count]), ("Still owed to owners at the end", new long[spans.Count]),
        };
        for (var i = 0; i < spans.Count; i++)
        {
            var span = spans[i];
            // Starting balances describe the old books.  Nothing was bought or paid that day.
            var moved = await db.Lines.AsNoTracking().Where(l => !l.Transaction.IsVoid && l.Transaction.Type != TransactionType.OpeningBalance && l.Transaction.Date >= span.From && l.Transaction.Date <= span.To
                && (equipment.Contains(l.AccountId) || payouts.Contains(l.AccountId) || loans.Contains(l.AccountId))).Select(l => new { l.AccountId, l.Cents }).ToListAsync();
            long Sum(List<int> which, int sign) => moved.Where(m => which.Contains(m.AccountId) && Math.Sign(m.Cents) == sign).Sum(m => Math.Abs(m.Cents));
            (rows[0].Cents[i], rows[1].Cents[i], rows[3].Cents[i], rows[4].Cents[i]) = (Sum(equipment, 1), Sum(equipment, -1), Sum(loans, -1), Sum(loans, 1));
            rows[2].Cents[i] = moved.Where(m => payouts.Contains(m.AccountId)).Sum(m => m.Cents);
            rows[5].Cents[i] = -await db.Lines.Where(l => !l.Transaction.IsVoid && l.Transaction.Date <= span.To && loans.Contains(l.AccountId)).SumAsync(l => l.Cents);
        }
        table.Section("Owners and equipment");
        var work = form.Kind == BusinessKind.Partnership ? TaxLine.GuaranteedPayments : TaxLine.OfficerPay;
        long[] pay = [.. Enumerable.Range(0, spans.Count).Select(i => lines.TryGetValue(work, out var list) ? list.Sum(l => l.Cents[i]) : 0)];
        if (form.OwnerPay is { } name1) table.Rows.Add(table.Row(ReportRowKind.Line, 1, name1, pay));
        foreach (var (name, cents) in rows) table.Rows.Add(table.Row(ReportRowKind.Line, 1, name, cents));
    }

    /// <summary>An account that holds the part of your equipment already written off.</summary>
    public static bool IsWriteOff(Account a) => a.Type == AccountType.FixedAsset && a.Name.Contains("Accumulated", StringComparison.OrdinalIgnoreCase);
}
