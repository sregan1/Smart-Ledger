using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

public enum ReportKind { ProfitAndLoss, BalanceSheet, TrialBalance, GeneralLedger, Aging, IncomeByCustomer, ExpensesByVendor, TimeByProject, UnbilledWork, Estimates, ProjectProfit, CashFlow, Budget, TaxSummary, MissingReceipts, Payroll, UnpaidBills, Form1099, YourOwn }
public enum ReportCompare { None, PreviousPeriod, PreviousYear, ByMonth, ByTag }

/// <param name="From">Not needed for reports about a single day.</param>
/// <param name="CashBasis">Leave out to use the company's usual basis.</param>
/// <param name="AccountId">General ledger only: show just this account.</param>
/// <param name="TagId">Profit &amp; Loss and the ledger of an income or cost account only: show just this tag, or zero for what has none.</param>
/// <param name="Hide">Headings of columns to leave out.</param>
/// <param name="Detail">Show each transaction under its customer or vendor.</param>
/// <param name="Title">A report you designed only: what to call it.</param>
public record ReportOptions(DateOnly To, DateOnly? From = null, bool? CashBasis = null, ReportCompare Compare = ReportCompare.None, int? AccountId = null, bool Detail = false, string[]? Hide = null, int? TagId = null, string? Title = null)
{
    /// <summary>For a report you design.  See <see cref="ReportKind.YourOwn"/>.</summary>
    public ReportDesign Design { get; init; } = new();
}

/// <summary>Hours are held in minutes, and shown as 1:05.</summary>
public enum ReportValueKind { Money, Percent, Hours }
/// <param name="From">The dates behind the column, for looking into a number.</param>
/// <param name="TagId">The only tag it counts, or zero for what has none.</param>
public record ReportColumn(string Label, ReportValueKind Kind = ReportValueKind.Money, DateOnly? From = null, DateOnly? To = null, int? TagId = null);

public enum ReportRowKind { Section, Line, Detail, Subtotal, Total }
/// <param name="Texts">One for each text column.</param>
/// <param name="Values">One for each value column.  Empty means nothing to show, which isn't the same as zero.</param>
public record ReportRow(ReportRowKind Kind, int Level, IReadOnlyList<string> Texts, IReadOnlyList<decimal?> Values, int? AccountId = null, int? TransactionId = null, TransactionType? TransactionType = null, int? ProjectId = null);

/// <param name="Choices">Headings of the columns that can be left out, including any that are.</param>
/// <summary>One shape for every report, so the screen, PDF, and spreadsheet always show the same figures.</summary>
public record Report(ReportKind Kind, string Title, string Company, string Period, string Basis, bool CashBasis, IReadOnlyList<string> TextColumns, IReadOnlyList<ReportColumn> Columns, IReadOnlyList<ReportRow> Rows, string FileName, IReadOnlyList<string> Choices)
{
    /// <summary>Leaves out columns by their headings.  The first one and at least one amount always stay.</summary>
    public Report Without(IReadOnlyCollection<string> hide)
    {
        var texts = Enumerable.Range(0, TextColumns.Count).Where(i => i == 0 || !hide.Contains(TextColumns[i])).ToList();
        var values = Enumerable.Range(0, Columns.Count).Where(i => Columns[i].From is not null || !hide.Contains(Columns[i].Label)).ToList();
        if (values.Count == 0) values = [.. Enumerable.Range(0, Columns.Count)];
        return this with
        {
            TextColumns = [.. texts.Select(i => TextColumns[i])], Columns = [.. values.Select(i => Columns[i])],
            Rows = [.. Rows.Select(r =>
            {
                List<string> kept = [.. texts.Select(i => r.Texts[i])];
                // A total's name is in the last text column, wherever that ends up.
                if (r.Kind is ReportRowKind.Section or ReportRowKind.Subtotal or ReportRowKind.Total) kept[^1] = r.Texts[^1];
                return r with { Texts = kept, Values = [.. values.Select(i => r.Values[i])] };
            })],
        };
    }
}

public partial class ReportService
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static string Text(DateOnly d) => d.ToString("MMM d, yyyy", English);
    private record Span(string Label, DateOnly From, DateOnly To, int? TagId = null);
    private record Setup(string Company, int YearStartMonth, bool Cash, IReadOnlyList<Account> Accounts, BusinessKind Kind);

    public async Task<Report> CreateAsync(ReportKind kind, ReportOptions options)
    {
        var company = await db.Company.AsNoTracking().Select(c => new { c.Name, c.FiscalYearStartMonth, c.CashBasis, c.Kind }).SingleAsync();
        if (options.To.Year is < 1980 or > 2200 || options.From?.Year is < 1980 or > 2200) throw new LedgerException("Check the report's dates.");
        var from = options.From ?? FiscalYearStart(options.To, company.FiscalYearStartMonth);
        if (from > options.To) throw new LedgerException("The first date is after the last.  Switch them around.");
        if (kind == ReportKind.Budget) { (from, var last) = WholeMonths(from, options.To); options = options with { To = last }; }
        // What customers owe exists only once an invoice counts, so aging is always on the accrual basis.
        var work = kind is ReportKind.TimeByProject or ReportKind.UnbilledWork or ReportKind.Estimates or ReportKind.MissingReceipts or ReportKind.Payroll or ReportKind.Form1099;
        var cash = !work && kind is not (ReportKind.Aging or ReportKind.UnpaidBills) && (options.CashBasis ?? company.CashBasis);
        var setup = new Setup(company.Name, company.FiscalYearStartMonth, cash, await db.Accounts.AsNoTracking().OrderBy(a => a.Number).ThenBy(a => a.Name).ToListAsync(), company.Kind);

        // Only income and costs have tags, so splitting anything else by tag would leave most of it out.
        if (kind is not (ReportKind.ProfitAndLoss or ReportKind.GeneralLedger or ReportKind.YourOwn)) options = options with { TagId = null };
        if (options.Compare == ReportCompare.ByTag && (kind != ReportKind.ProfitAndLoss || options.TagId is not null)) options = options with { Compare = ReportCompare.None };
        var tag = kind == ReportKind.YourOwn ? "" : options.TagId switch { null => "", 0 => NoTag, { } id => await db.Tags.Where(t => t.Id == id).Select(t => t.Name).SingleOrDefaultAsync() ?? throw new RecordNotFoundException("tag") };

        var chosen = "";
        var (title, texts, columns, rows) = kind switch
        {
            ReportKind.ProfitAndLoss => await ProfitAndLossAsync(setup, from, options),
            ReportKind.BalanceSheet => await BalanceSheetAsync(setup, options),
            ReportKind.TrialBalance => await TrialBalanceReportAsync(setup, options.To, options.Detail),
            ReportKind.GeneralLedger => await GeneralLedgerAsync(setup, from, options.To, options.AccountId, options.TagId),
            ReportKind.Aging => await AgingAsync(options.To, options.Detail),
            ReportKind.UnpaidBills => await BillsAgingAsync(options.To, options.Detail),
            ReportKind.IncomeByCustomer => await ByNameAsync(setup, from, options, AccountClass.Income),
            ReportKind.ExpensesByVendor => await ByNameAsync(setup, from, options, AccountClass.Expense),
            ReportKind.TimeByProject => await TimeByProjectAsync(from, options.To, options.Detail),
            ReportKind.UnbilledWork => await UnbilledWorkAsync(options.To, options.Detail),
            ReportKind.Estimates => await EstimatesAsync(from, options.To, DateOnly.FromDateTime(DateTime.Today)),
            ReportKind.ProjectProfit => await ProjectProfitAsync(setup, from, options.To, options.Detail),
            ReportKind.CashFlow => await CashFlowAsync(setup, from, options),
            ReportKind.Budget => await BudgetAsync(setup, from, options.To),
            ReportKind.TaxSummary => await TaxSummaryAsync(setup, from, options),
            ReportKind.MissingReceipts => await MissingReceiptsAsync(from, options.To),
            ReportKind.Payroll => await PayrollAsync(from, options.To),
            ReportKind.Form1099 => await Form1099Async(from, options.To, options.Detail),
            ReportKind.YourOwn => await Designed(),
            _ => throw new LedgerException("Choose a report."),
        };
        async Task<Built> Designed()
        {
            (var report, chosen) = await DesignedAsync(setup, from, options);
            return options.Title?.Trim() is { Length: > 0 and <= 80 } name ? report with { Title = name } : report;
        }
        if (tag != "") title = $"{title}, {(options.TagId == 0 ? "no tag" : tag)}";
        var oneDay = kind is ReportKind.BalanceSheet or ReportKind.TrialBalance or ReportKind.Aging or ReportKind.UnpaidBills or ReportKind.UnbilledWork;
        var choices = kind == ReportKind.YourOwn ? [] : texts.Skip(1).Concat(columns.Where(c => c.From is null).Select(c => c.Label)).Distinct().ToList();
        return new Report(kind, title, company.Name, oneDay ? $"As of {Text(options.To)}" : $"{Text(from)} to {Text(options.To)}", work || kind is ReportKind.Aging or ReportKind.UnpaidBills ? "" : (cash ? "Cash basis" : "Accrual basis") + (kind == ReportKind.TaxSummary ? $"  ·  Lines are from the {TaxForm.For(setup.Kind).Year} {TaxForm.For(setup.Kind).Name}" : "") + (chosen == "" ? "" : $"  ·  {chosen}"), cash,
            texts, columns, rows, $"{title.Replace("&", "and").Replace("vs.", "vs")} {(oneDay ? "" : $"{from:yyyy-MM-dd} to ")}{options.To:yyyy-MM-dd}", choices.Count > 1 ? choices : []).Without(options.Hide ?? []);
    }

    private record Built(string Title, IReadOnlyList<string> Texts, IReadOnlyList<ReportColumn> Columns, List<ReportRow> Rows);

    private async Task<Built> ProfitAndLossAsync(Setup setup, DateOnly from, ReportOptions options)
    {
        var byTag = options.Compare == ReportCompare.ByTag;
        var (spans, sums) = byTag ? await ByTagAsync(setup, from, options.To) : (Spans(from, options.To, options.Compare, options.TagId), []);
        if (byTag && spans.Count > 13) throw new LedgerException("That's more tags than fit side by side.  Choose shorter dates, or look at one tag at a time.");
        if (!byTag) foreach (var span in spans) sums.Add(await SumBetweenAsync(span.From, span.To, setup.Cash, options.TagId));
        var table = new Table(spans, options.Compare);

        long[] Group(string title, params AccountType[] types)
        {
            var total = new long[spans.Count];
            var lines = new List<ReportRow>();
            foreach (var a in setup.Accounts.Where(a => types.Contains(a.Type)))
            {
                var values = sums.Select(s => (AccountRules.IsDebitNormal(a.Type) ? 1 : -1) * s.GetValueOrDefault(a.Id)).ToArray();
                if (values.All(v => v == 0)) continue;
                for (var i = 0; i < total.Length; i++) total[i] += values[i];
                lines.Add(table.Row(ReportRowKind.Line, 1, a.Name, values, a.Id));
            }
            if (lines.Count == 0) return total;
            table.Section(title);
            table.Rows.AddRange(lines);
            table.Add(ReportRowKind.Subtotal, 0, $"Total {title.ToLowerInvariant()}", total);
            return total;
        }
        long[] Less(long[] a, long[] b) => [.. a.Zip(b, (x, y) => x - y)];

        var income = Group("Income", AccountType.Income);
        var cost = Group("Cost of services", AccountType.CostOfServices);
        var gross = Less(income, cost);
        if (cost.Any(c => c != 0)) table.Add(ReportRowKind.Subtotal, 0, "Gross profit", gross);
        var operating = Less(gross, Group("Expenses", AccountType.Expense));
        var before = table.Rows.Count;
        var otherIncome = Group("Other income", AccountType.OtherIncome);
        var otherExpense = Group("Other expenses", AccountType.OtherExpense);
        if (table.Rows.Count > before) table.Rows.Insert(before, table.Row(ReportRowKind.Subtotal, 0, "Operating profit", operating));
        if (table.Rows.Count > 0) table.Add(ReportRowKind.Total, 0, "Net income (profit)", Less([.. operating.Zip(otherIncome, (x, y) => x + y)], otherExpense));
        return new("Profit & Loss", [""], table.Columns, table.Rows);
    }

    private async Task<Built> BalanceSheetAsync(Setup setup, ReportOptions options)
    {
        var days = new List<DateOnly> { options.To };
        if (options.Compare == ReportCompare.PreviousPeriod) days.Add(MonthsBack(options.To, 1));
        if (options.Compare == ReportCompare.PreviousYear) days.Add(MonthsBack(options.To, 12));
        var spans = days.Select(d => new Span(Text(d), FiscalYearStart(d, setup.YearStartMonth), d)).ToList();
        var balances = new List<Dictionary<int, long>>();
        foreach (var d in days) balances.Add((await TrialBalanceAsync(d, setup.Cash)).Rows.ToDictionary(r => r.AccountId, r => Money.ToCents(r.Debit) - Money.ToCents(r.Credit)));
        var table = new Table(spans, days.Count > 1 ? options.Compare : ReportCompare.None);

        long[] Group(string title, int sign, IEnumerable<AccountType> types, long[]? profit = null)
        {
            var total = new long[days.Count];
            var lines = new List<ReportRow>();
            void Include(string name, long[] values, int? accountId)
            {
                if (values.All(v => v == 0)) return;
                for (var i = 0; i < total.Length; i++) total[i] += values[i];
                lines.Add(table.Row(ReportRowKind.Line, 2, name, values, accountId));
            }
            foreach (var a in setup.Accounts.Where(a => types.Contains(a.Type))) Include(a.Name, [.. balances.Select(b => sign * b.GetValueOrDefault(a.Id))], a.Id);
            if (profit is not null) Include("Profit so far this year", profit, null);
            if (lines.Count == 0) return total;
            table.Rows.Add(table.Row(ReportRowKind.Section, 1, title, null));
            table.Rows.AddRange(lines);
            table.Add(ReportRowKind.Subtotal, 1, $"Total {title.ToLowerInvariant()}", total);
            return total;
        }
        long[] Sum(params long[][] parts) => [.. Enumerable.Range(0, days.Count).Select(i => parts.Sum(p => p[i]))];

        table.Section("What the business has (assets)");
        var assets = Sum(Group("Bank accounts", 1, [AccountType.Bank]), Group("Owed by customers", 1, [AccountType.AccountsReceivable]),
            Group("Other current assets", 1, [AccountType.OtherCurrentAsset]), Group("Equipment and other fixed assets", 1, [AccountType.FixedAsset]));
        table.Add(ReportRowKind.Total, 0, "Total assets", assets);
        table.Section("What it owes, and the owners' share");
        var owed = Sum(Group("Credit cards", -1, [AccountType.CreditCard]), Group("Unpaid bills", -1, [AccountType.AccountsPayable]),
            Group("Other current liabilities", -1, [AccountType.CurrentLiability]), Group("Long-term loans", -1, [AccountType.LongTermLiability]));
        var isProfit = setup.Accounts.Where(a => AccountRules.IsProfitAndLoss(a.Type)).Select(a => a.Id).ToHashSet();
        var equity = Group("Owners' share (equity)", -1, [AccountType.Equity], [.. balances.Select(b => -b.Where(x => isProfit.Contains(x.Key)).Sum(x => x.Value))]);
        table.Add(ReportRowKind.Total, 0, "Total liabilities and equity", Sum(owed, equity));
        return new("Balance Sheet", [""], table.Columns, assets.Concat(owed).Concat(equity).All(v => v == 0) && table.Rows.Count == 4 ? [] : table.Rows);
    }

    private async Task<Built> TrialBalanceReportAsync(Setup setup, DateOnly asOf, bool adjusted)
    {
        var tb = await TrialBalanceAsync(asOf, setup.Cash);
        if (adjusted) return await AdjustedTrialBalanceAsync(setup, tb);
        var rows = tb.Rows.Select(r => new ReportRow(ReportRowKind.Line, 0, [$"{r.Number} {r.Name}".Trim()], [r.Debit == 0 ? null : r.Debit, r.Credit == 0 ? null : r.Credit], r.AccountId)).ToList();
        if (rows.Count > 0) rows.Add(new(ReportRowKind.Total, 0, ["Total"], [tb.TotalDebit, tb.TotalCredit]));
        return new("Trial Balance", ["Account"], [new("Debit", From: tb.YearStart, To: asOf), new("Credit", From: tb.YearStart, To: asOf)], rows);
    }

    /// <summary>The balances before your accountant's year-end corrections, the corrections, and the balances after.</summary>
    private async Task<Built> AdjustedTrialBalanceAsync(Setup setup, TrialBalance tb)
    {
        var after = tb.Rows.ToDictionary(r => r.AccountId, r => Money.ToCents(r.Debit) - Money.ToCents(r.Credit));
        var changes = await SumAsync(db.Lines.Where(l => !l.Transaction.IsVoid && l.Transaction.IsAdjusting && l.Transaction.Date >= tb.YearStart && l.Transaction.Date <= tb.AsOf));
        static decimal?[] Sides(long cents) => [cents > 0 ? Money.FromCents(cents) : null, cents < 0 ? Money.FromCents(-cents) : null];
        var rows = new List<ReportRow>();
        var totals = new decimal[6];
        foreach (var a in setup.Accounts.OrderBy(a => a.Type))
        {
            var (end, change) = (after.GetValueOrDefault(a.Id), changes.GetValueOrDefault(a.Id));
            if (end == 0 && change == 0) continue;
            decimal?[] values = [.. Sides(end - change), .. Sides(change), .. Sides(end)];
            for (var i = 0; i < totals.Length; i++) totals[i] += values[i] ?? 0;
            rows.Add(new(ReportRowKind.Line, 0, [$"{a.Number} {a.Name}".Trim()], values, a.Id));
        }
        if (rows.Count > 0) rows.Add(new(ReportRowKind.Total, 0, ["Total"], [.. totals.Select(t => (decimal?)t)]));
        ReportColumn After(string label) => new(label, From: tb.YearStart, To: tb.AsOf);
        return new("Trial Balance with Adjustments", ["Account"], [new("Debit before"), new("Credit before"), new("Adjusting debit"), new("Adjusting credit"), After("Debit after"), After("Credit after")], rows);
    }

    /// <summary>Every entry behind every balance.  Amounts are in the account's own direction, so a purchase raises an expense and a payment lowers the bank.</summary>
    private async Task<Built> GeneralLedgerAsync(Setup setup, DateOnly from, DateOnly to, int? onlyAccount, int? tag = null)
    {
        if (onlyAccount is not null && setup.Accounts.All(a => a.Id != onlyAccount)) throw new RecordNotFoundException("account");
        var movements = (await MovementsAsync(from, to, setup.Cash, tag)).ToLookup(m => m.AccountId);
        var opening = from > DateOnly.MinValue ? await SumBetweenAsync(DateOnly.MinValue, from.AddDays(-1), setup.Cash) : [];
        var profitAccounts = setup.Accounts.Where(a => AccountRules.IsProfitAndLoss(a.Type)).Select(a => a.Id).ToHashSet();
        var retained = setup.Accounts.Single(a => a.Role == SystemRole.RetainedEarnings).Id;
        var firstYear = FiscalYearStart(from, setup.YearStartMonth);
        // Profit from years that had already ended belongs in Retained Earnings.
        if (onlyAccount is null || onlyAccount == retained)
        {
            var ended = await SumBetweenAsync(DateOnly.MinValue, firstYear.AddDays(-1), setup.Cash);
            opening[retained] = opening.GetValueOrDefault(retained) + ended.Where(x => profitAccounts.Contains(x.Key)).Sum(x => x.Value);
        }
        var rows = new List<ReportRow>();
        foreach (var a in setup.Accounts.Where(a => (onlyAccount is null || a.Id == onlyAccount) && (tag is null || profitAccounts.Contains(a.Id))))
        {
            var sign = AccountRules.IsDebitNormal(a.Type) ? 1 : -1;
            var isProfit = profitAccounts.Contains(a.Id);
            // Income and expenses are counted for the period only, so the total agrees with Profit & Loss.
            var balance = isProfit ? 0 : sign * opening.GetValueOrDefault(a.Id);
            var lines = movements[a.Id].ToList();
            if (a.Id == retained)
                for (var year = firstYear.AddYears(1); year <= to; year = year.AddYears(1))
                {
                    var sums = await SumBetweenAsync(year.AddYears(-1), year.AddDays(-1), setup.Cash);
                    var profit = sums.Where(x => profitAccounts.Contains(x.Key)).Sum(x => x.Value);
                    if (profit != 0) lines.Add(new(year, a.Id, profit, 0, null, "", $"Profit from the year ended {Text(year.AddDays(-1))}", null, null));
                }
            if (lines.Count == 0 && balance == 0) continue;
            rows.Add(new(ReportRowKind.Section, 0, ["", "", "", "", $"{a.Number} {a.Name}".Trim()], [null, isProfit ? null : Money.FromCents(balance)], a.Id));
            long change = 0;
            foreach (var m in lines.OrderBy(m => m.Date).ThenBy(m => m.TransactionId))
            {
                balance += sign * m.Cents;
                change += sign * m.Cents;
                rows.Add(new(ReportRowKind.Detail, 1, [Text(m.Date), m.Type is null ? "" : TypeName(m.Type.Value), m.Number, m.Customer ?? m.Vendor ?? "", m.Memo], [Money.FromCents(sign * m.Cents), Money.FromCents(balance)],
                    null, m.TransactionId == 0 ? null : m.TransactionId, m.Type));
            }
            rows.Add(new(ReportRowKind.Subtotal, 0, ["", "", "", "", $"Total {a.Name}"], [Money.FromCents(change), Money.FromCents(balance)]));
        }
        return new(onlyAccount is null ? "General Ledger" : $"Ledger for {setup.Accounts.Single(a => a.Id == onlyAccount).Name}", ["Date", "Type", "Number", "Name", "Note"], [new("Amount"), new("Balance")], rows);
    }

    /// <summary>Who owes you, and how late it is, as things stood on one day.</summary>
    private async Task<Built> AgingAsync(DateOnly asOf, bool detail)
    {
        int Bucket(TransactionType type, DateOnly due) => type != TransactionType.Invoice ? 5 : (asOf.DayNumber - due.DayNumber) switch { <= 0 => 0, <= 30 => 1, <= 60 => 2, <= 90 => 3, _ => 4 };
        var open = (await OpenItem.AsOfAsync(db, asOf)).Select(d => new { d, d.Cents, Bucket = Bucket(d.Type, d.DueDate) }).ToList();

        static List<decimal?> Values(IEnumerable<(int Bucket, long Cents)> items)
        {
            var sums = new long[7];
            foreach (var (bucket, cents) in items) { sums[bucket] += cents; sums[6] += cents; }
            return [.. sums.Select((s, i) => s == 0 && i < 6 ? (decimal?)null : Money.FromCents(s))];
        }
        var rows = new List<ReportRow>();
        foreach (var customer in open.GroupBy(x => (x.d.CustomerId, Name: x.d.CustomerName)).OrderBy(g => g.Key.Name, StringComparer.OrdinalIgnoreCase))
        {
            rows.Add(new(ReportRowKind.Line, 0, [customer.Key.Name], Values(customer.Select(x => (x.Bucket, x.Cents)))));
            if (detail)
                foreach (var x in customer.OrderBy(x => x.d.DueDate).ThenBy(x => x.d.Id))
                    rows.Add(new(ReportRowKind.Detail, 1, [$"{TypeName(x.d.Type)} {x.d.Number}".Trim() + (x.d.Type == TransactionType.Invoice ? $", due {Text(x.d.DueDate)}" : $", {Text(x.d.Date)}")], Values([(x.Bucket, x.Cents)]), null, x.d.Id, x.d.Type));
        }
        if (rows.Count > 0) rows.Add(new(ReportRowKind.Total, 0, ["Total"], Values(open.Select(x => (x.Bucket, x.Cents)))));
        return new("Unpaid Invoices by Age", ["Customer"], [new("Not due yet"), new("1–30 days late"), new("31–60"), new("61–90"), new("Over 90"), new("Unused credit"), new("Total")], rows);
    }

    private async Task<Built> ByNameAsync(Setup setup, DateOnly from, ReportOptions options, AccountClass wanted)
    {
        var (sign, isIncome) = wanted == AccountClass.Income ? (-1, true) : (1, false);
        var spans = Spans(from, options.To, options.Compare);
        var accounts = setup.Accounts.Where(a => AccountRules.ClassOf(a.Type) == wanted).ToDictionary(a => a.Id, a => a.Name);
        var none = isIncome ? "Not from a customer" : "No vendor named";
        var items = new List<(int Span, string Name, Movement M)>();
        for (var i = 0; i < spans.Count; i++)
            foreach (var m in await MovementsAsync(spans[i].From, spans[i].To, setup.Cash))
                if (accounts.ContainsKey(m.AccountId)) items.Add((i, (isIncome ? m.Customer : m.Vendor) ?? none, m));
        var table = new Table(spans, options.Compare);
        long[] Sum(IEnumerable<(int Span, string Name, Movement M)> rows)
        {
            var sums = new long[spans.Count];
            foreach (var r in rows) sums[r.Span] += sign * r.M.Cents;
            return sums;
        }
        foreach (var group in items.GroupBy(i => i.Name).OrderBy(g => g.Key == none).ThenByDescending(g => Sum(g)[0]).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var total = Sum(group);
            if (total.All(v => v == 0) && !options.Detail) continue;
            table.Add(ReportRowKind.Line, 0, group.Key, total);
            if (options.Detail)
                foreach (var r in group.OrderBy(r => r.M.Date).ThenBy(r => r.M.TransactionId))
                    table.Rows.Add(table.Row(ReportRowKind.Detail, 1, $"{Text(r.M.Date)}  {TypeName(r.M.Type!.Value)} {r.M.Number}".TrimEnd() + $", {accounts[r.M.AccountId]}", Sum([r])) with { TransactionId = r.M.TransactionId, TransactionType = r.M.Type });
        }
        if (table.Rows.Count > 0) table.Add(ReportRowKind.Total, 0, isIncome ? "Total income" : "Total expenses", Sum(items));
        return new(isIncome ? "Income by Customer" : "Expenses by Vendor", [isIncome ? "Customer" : "Vendor"], table.Columns, table.Rows);
    }

    /// <summary>Lays out the periods side by side, and works out the change when comparing two.</summary>
    private class Table
    {
        private readonly bool showChange;
        public List<ReportColumn> Columns { get; }
        public List<ReportRow> Rows { get; } = [];

        public Table(List<Span> spans, ReportCompare compare)
        {
            showChange = compare is ReportCompare.PreviousPeriod or ReportCompare.PreviousYear;
            Columns = [.. spans.Select(s => new ReportColumn(s.Label, From: s.From, To: s.To, TagId: s.TagId))];
            if (showChange) Columns.AddRange([new("Change"), new("Change %", ReportValueKind.Percent)]);
        }

        public ReportRow Row(ReportRowKind kind, int level, string label, long[]? cents, int? accountId = null)
        {
            if (cents is null) return new(kind, level, [label], [.. Columns.Select(_ => (decimal?)null)], accountId);
            List<decimal?> values = [.. cents.Select(c => (decimal?)Money.FromCents(c))];
            if (showChange) values.AddRange([Money.FromCents(cents[0] - cents[1]), cents[1] == 0 || Math.Sign(cents[0]) == -Math.Sign(cents[1]) ? null : Math.Round((cents[0] - cents[1]) * 100m / Math.Abs(cents[1]), 1, MidpointRounding.AwayFromZero)]);
            return new(kind, level, [label], values, accountId);
        }
        public void Add(ReportRowKind kind, int level, string label, long[] cents) => Rows.Add(Row(kind, level, label, cents));
        public void Section(string label) => Rows.Add(Row(ReportRowKind.Section, 0, label, null));
    }

    private static bool IsMonthEnd(DateOnly d) => d.AddDays(1).Day == 1;
    /// <summary>The same day in an earlier month.  A month's end stays a month's end.</summary>
    private static DateOnly MonthsBack(DateOnly d, int months) => IsMonthEnd(d) ? new DateOnly(d.Year, d.Month, 1).AddMonths(1 - months).AddDays(-1) : d.AddMonths(-months);

    private static List<Span> Spans(DateOnly from, DateOnly to, ReportCompare compare, int? tag) => [.. Spans(from, to, compare).Select(s => s with { TagId = tag })];
    private static List<Span> Spans(DateOnly from, DateOnly to, ReportCompare compare)
    {
        Span Named(DateOnly a, DateOnly b) => new(a.Day == 1 && IsMonthEnd(b) && a.Year == b.Year && a.Month == b.Month ? a.ToString("MMM yyyy", English) : $"{Text(a)} to {Text(b)}", a, b);
        if (compare == ReportCompare.ByMonth)
        {
            var months = new List<Span>();
            for (var start = from; start <= to; start = new DateOnly(start.Year, start.Month, 1).AddMonths(1))
            {
                var end = new DateOnly(start.Year, start.Month, 1).AddMonths(1).AddDays(-1);
                months.Add(new(start.ToString("MMM yyyy", English), start, end < to ? end : to));
                if (months.Count > 12) throw new LedgerException("Month by month works for up to a year at a time.  Choose fewer months.");
            }
            return months.Count == 1 ? months : [.. months, new("Total", from, to)];
        }
        if (compare == ReportCompare.None) return [new("Amount", from, to)];
        if (compare == ReportCompare.PreviousYear) return [Named(from, to), Named(MonthsBackStart(from, 12), MonthsBack(to, 12))];
        // Compare whole months with whole months, since their lengths differ.  Otherwise use the same number of days.
        var count = (to.Year - from.Year) * 12 + to.Month - from.Month + 1;
        return [Named(from, to), from.Day == 1 && IsMonthEnd(to) ? Named(from.AddMonths(-count), from.AddDays(-1)) : Named(from.AddDays(from.DayNumber - to.DayNumber - 1), from.AddDays(-1))];

        static DateOnly MonthsBackStart(DateOnly d, int months) => d.AddMonths(-months);
    }

    /// <param name="tag">Only what has this tag, or zero for what has none.</param>
    internal async Task<Dictionary<int, long>> SumBetweenAsync(DateOnly from, DateOnly to, bool cash, int? tag = null)
    {
        var lines = db.Lines.Where(l => !l.Transaction.IsVoid && l.Transaction.Date >= from && l.Transaction.Date <= to);
        if (cash) lines = lines.Where(l => l.Transaction.Type != TransactionType.Invoice && l.Transaction.Type != TransactionType.CreditMemo && l.Transaction.Type != TransactionType.Bill && l.Transaction.Type != TransactionType.VendorCredit);
        if (tag is not null) lines = lines.Where(l => (l.TagId ?? 0) == tag);
        var sums = await SumAsync(lines);
        if (cash) foreach (var c in (await CashLinesAsync(to)).Where(c => c.Date >= from && (tag is null || (c.TagId ?? 0) == tag))) sums[c.AccountId] = sums.GetValueOrDefault(c.AccountId) + c.Cents;
        return sums;
    }

    private record Movement(DateOnly Date, int AccountId, long Cents, int TransactionId, TransactionType? Type, string Number, string Memo, string? Customer, string? Vendor);

    /// <summary>The individual entries behind <see cref="SumBetweenAsync"/>, with names.</summary>
    private async Task<List<Movement>> MovementsAsync(DateOnly from, DateOnly to, bool cash, int? tag = null)
    {
        var lines = await db.Lines.AsNoTracking().Where(l => !l.Transaction.IsVoid && l.Transaction.Date >= from && l.Transaction.Date <= to
                && (!cash || (l.Transaction.Type != TransactionType.Invoice && l.Transaction.Type != TransactionType.CreditMemo && l.Transaction.Type != TransactionType.Bill && l.Transaction.Type != TransactionType.VendorCredit))
                && (tag == null || (l.TagId ?? 0) == tag))
            .Select(l => new { l.Transaction.Date, l.AccountId, l.Cents, l.TransactionId, l.Transaction.Type, l.Transaction.Number, l.Memo, EntryMemo = l.Transaction.Memo }).ToListAsync();
        var (customers, vendors) = await EntryNames.SplitAsync(db);
        var result = lines.Select(l => new Movement(l.Date, l.AccountId, l.Cents, l.TransactionId, l.Type, l.Number, l.Memo != "" ? l.Memo : l.EntryMemo, customers.GetValueOrDefault(l.TransactionId), vendors.GetValueOrDefault(l.TransactionId))).ToList();
        if (!cash) return result;

        var headers = await db.Transactions.AsNoTracking().Where(t => t.Type == TransactionType.Invoice || t.Type == TransactionType.CreditMemo || t.Type == TransactionType.Payment || t.Type == TransactionType.Refund || t.Type == TransactionType.Bill || t.Type == TransactionType.VendorCredit || t.Type == TransactionType.BillPayment).Select(t => new { t.Id, t.Type, t.Number }).ToDictionaryAsync(t => t.Id);
        result.AddRange((await CashLinesAsync(to)).Where(c => c.Date >= from && (tag is null || (c.TagId ?? 0) == tag)).Select(c => new Movement(c.Date, c.AccountId, c.Cents, c.SourceId, headers[c.SourceId].Type, headers[c.SourceId].Number,
            c.InvoiceId is { } invoice ? $"For {(headers[invoice].Type == TransactionType.Bill ? "bill" : "invoice")} {headers[invoice].Number}".Trim() : "Credit paid back", customers.GetValueOrDefault(c.SourceId), vendors.GetValueOrDefault(c.SourceId))));
        // A payment and the part of an invoice or bill it covers cancel out in what's owed, so don't list both.
        var owed = await db.Accounts.Where(a => a.Role == SystemRole.AccountsReceivable || a.Type == AccountType.AccountsPayable).Select(a => a.Id).ToListAsync();
        return [.. result.Where(m => !owed.Contains(m.AccountId)), .. result.Where(m => owed.Contains(m.AccountId)).GroupBy(m => (m.AccountId, m.Date, m.TransactionId)).Select(g => g.First() with { Cents = g.Sum(m => m.Cents) }).Where(m => m.Cents != 0)];
    }

    private static string TypeName(TransactionType type) => type switch
    {
        TransactionType.Journal => "Journal entry", TransactionType.WriteOff => "Depreciation", TransactionType.Disposal => "Equipment sale", TransactionType.CreditMemo => "Credit memo", TransactionType.OpeningBalance => "Opening balance", TransactionType.VendorCredit => "Vendor credit", TransactionType.BillPayment => "Bill payment", _ => type.ToString(),
    };
}
