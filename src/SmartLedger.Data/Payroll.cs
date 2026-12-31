using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>One payday, as your payroll provider reported it.</summary>
public class PayRun
{
    public int Id { get; set; }
    public LedgerTransaction Transaction { get; set; } = null!;
    public int BankAccountId { get; set; }
    public Account BankAccount { get; set; } = null!;
    public long OfficerCents { get; set; }
    public long WagesCents { get; set; }
    public long WithheldCents { get; set; }
    public long OtherHeldCents { get; set; }
    public long EmployerTaxCents { get; set; }
    public long ContributionCents { get; set; }
    /// <summary>The provider took pay and taxes from the bank in one withdrawal, so nothing is left to pay.</summary>
    public bool AllAtOnce { get; set; }
    public int? OfficerAccountId { get; set; }
    public int? WagesAccountId { get; set; }
    public int? TaxAccountId { get; set; }
    public int? ContributionAccountId { get; set; }
    /// <summary>Where taxes wait until they're paid.</summary>
    public int? OwedAccountId { get; set; }

    public PayAmounts Amounts => new(OfficerCents, WagesCents, WithheldCents, OtherHeldCents, EmployerTaxCents, ContributionCents);
}

public record PayRunAccounts(int? OfficerId, int? WagesId, int? TaxId, int? ContributionId, int? OwedId);
public record PayRunInput(DateOnly Date, int BankAccountId, decimal Officer, decimal Wages, decimal Withheld, decimal OtherHeld, decimal EmployerTaxes, decimal Contributions, decimal TakeHome, bool AllAtOnce, PayRunAccounts Accounts, string Reference, string Memo, int Version = 0, string? OverrideReason = null);

/// <summary>Taxes from one payday that haven't been paid yet.</summary>
public record OpenPayrollTax(int PayRunId, DateOnly Date, decimal Amount);
/// <param name="Earlier">Owed from before the first pay run here, or entered some other way.</param>
public record PayrollOwed(decimal Total, decimal Earlier, IReadOnlyList<OpenPayrollTax> Open);

public class PayrollService(LedgerDb db, LedgerService ledger)
{
    public async Task<List<EffectLine>> PreviewAsync(PayRunInput input) => await ledger.PreviewAsync((await PrepareAsync(input)).Draft);

    public Task<int> CreateAsync(PayRunInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var (draft, run) = await PrepareAsync(input);
        run.Id = (await ledger.PostAsync(draft, user, input.OverrideReason)).Id;
        db.PayRuns.Add(run);
        await db.SaveChangesAsync();
        return run.Id;
    });

    public Task<int> UpdateAsync(int id, PayRunInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var run = await db.PayRuns.FindAsync(id) ?? throw new RecordNotFoundException("pay run");
        var (draft, changed) = await PrepareAsync(input);
        changed.Id = id;
        db.Entry(run).CurrentValues.SetValues(changed);
        await ledger.UpdateAsync(id, input.Version, draft, user, input.OverrideReason);
        return id;
    });

    public async Task<int> VoidAsync(int id, int version, string user, string? overrideReason) => (await ledger.VoidAsync(id, version, TransactionType.Payroll, user, overrideReason)).Id;

    /// <summary>What a new pay run starts with: last time's amounts, or just the usual accounts.</summary>
    public async Task<PayRunInput> StartAsync(DateOnly today)
    {
        var last = await db.PayRuns.AsNoTracking().Include(r => r.Transaction).Where(r => !r.Transaction.IsVoid).OrderByDescending(r => r.Transaction.Date).ThenByDescending(r => r.Id).Take(2).ToListAsync();
        if (last.Count > 0)
        {
            var next = last.Count == 2 ? After(last[1].Transaction.Date, last[0].Transaction.Date) : today;
            return ToInput(last[0]) with { Date = next, Reference = "", Version = 0 };
        }
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.IsActive).OrderBy(a => a.Number).ThenBy(a => a.Id).ToListAsync();
        int? Find(Func<Account, bool> best, Func<Account, bool>? otherwise = null) => (accounts.FirstOrDefault(best) ?? (otherwise is null ? null : accounts.FirstOrDefault(otherwise)))?.Id;
        static bool Says(Account a, string word) => a.Name.Contains(word, StringComparison.OrdinalIgnoreCase);
        static bool IsCost(Account a) => AccountRules.ClassOf(a.Type) == AccountClass.Expense;
        return new(today, Find(a => a.Type == AccountType.Bank) ?? 0, 0, 0, 0, 0, 0, 0, 0, false, new(
            Find(a => a.TaxLine == TaxLine.OfficerPay, a => IsCost(a) && Says(a, "officer")), Find(a => a.TaxLine == TaxLine.Wages, a => IsCost(a) && (Says(a, "wages") || Says(a, "salaries"))),
            Find(a => IsCost(a) && Says(a, "payroll tax"), a => a.TaxLine == TaxLine.Taxes), Find(a => a.TaxLine is TaxLine.Benefits, a => a.TaxLine is TaxLine.Retirement),
            Find(a => a.Type == AccountType.CurrentLiability && Says(a, "payroll"))), "", "");
    }

    /// <summary>The payday after two others: a month later if they're a month apart, or the same number of days.</summary>
    private static DateOnly After(DateOnly first, DateOnly second)
    {
        var days = second.DayNumber - first.DayNumber;
        if (days is < 28 or > 31) return second.AddDays(Math.Clamp(days, 1, 366));
        var next = second.AddMonths(1);
        return second.AddDays(1).Day == 1 ? new DateOnly(next.Year, next.Month, 1).AddMonths(1).AddDays(-1) : next;
    }

    public static PayRunInput ToInput(PayRun r) => new(r.Transaction.Date, r.BankAccountId, Money.FromCents(r.OfficerCents), Money.FromCents(r.WagesCents), Money.FromCents(r.WithheldCents), Money.FromCents(r.OtherHeldCents), Money.FromCents(r.EmployerTaxCents), Money.FromCents(r.ContributionCents),
        Money.FromCents(r.Amounts.TakeHome), r.AllAtOnce, new(r.OfficerAccountId, r.WagesAccountId, r.TaxAccountId, r.ContributionAccountId, r.OwedAccountId), r.Transaction.Number, r.Transaction.Memo, r.Transaction.Version);

    private async Task<(EntryDraft Draft, PayRun Run)> PrepareAsync(PayRunInput input)
    {
        var run = new PayRun
        {
            BankAccountId = input.BankAccountId, AllAtOnce = input.AllAtOnce,
            OfficerCents = Money.ToCents(input.Officer), WagesCents = Money.ToCents(input.Wages), WithheldCents = Money.ToCents(input.Withheld), OtherHeldCents = Money.ToCents(input.OtherHeld), EmployerTaxCents = Money.ToCents(input.EmployerTaxes), ContributionCents = Money.ToCents(input.Contributions),
            OfficerAccountId = input.Accounts.OfficerId, WagesAccountId = input.Accounts.WagesId, TaxAccountId = input.Accounts.TaxId, ContributionAccountId = input.Accounts.ContributionId, OwedAccountId = input.Accounts.OwedId,
        };
        run.Amounts.Check(Money.ToCents(input.TakeHome));
        if (input.Reference.Length > 40) throw new LedgerException("Keep the reference to 40 characters.");
        var types = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Type);
        if (!types.TryGetValue(input.BankAccountId, out var bank) || bank != AccountType.Bank) throw new LedgerException("Choose the bank account that pay comes from.");
        void Need(long cents, int? id, string what, Func<AccountType, bool> isRight)
        {
            if (id is not null && (!types.TryGetValue(id.Value, out var type) || !isRight(type))) throw new LedgerException($"That account can't be used for {what}.  Choose another under Accounts used.");
            if (cents != 0 && id is null) throw new LedgerException($"Choose an account for {what} under Accounts used.");
        }
        static bool IsCost(AccountType type) => AccountRules.ClassOf(type) == AccountClass.Expense;
        Need(run.OfficerCents, run.OfficerAccountId, "officer wages", IsCost);
        Need(run.WagesCents, run.WagesAccountId, "other wages", IsCost);
        Need(run.EmployerTaxCents, run.TaxAccountId, "the company's taxes", IsCost);
        Need(run.ContributionCents, run.ContributionAccountId, "company contributions", IsCost);
        Need(run.AllAtOnce ? 0 : run.Amounts.ToPassOn, run.OwedAccountId, "taxes not paid yet", t => t == AccountType.CurrentLiability);
        return (new(TransactionType.Payroll, input.Date, input.Reference, string.IsNullOrWhiteSpace(input.Memo) ? "Payroll" : input.Memo.Trim(), Lines(run)), run);
    }

    internal static List<PostingLine> Lines(PayRun r)
    {
        var a = r.Amounts;
        List<(int? Account, long Cents, string Memo)> lines =
        [
            (r.OfficerAccountId, a.Officer, "Officer wages"), (r.WagesAccountId, a.Wages, "Other wages"), (r.TaxAccountId, a.EmployerTaxes, "Company's share of taxes"), (r.ContributionAccountId, a.Contributions, "Company contributions"),
            .. r.AllAtOnce ? [(r.BankAccountId, -a.Cost, "Pay and taxes")] : new (int?, long, string)[] { (r.OwedAccountId, -(a.Withheld + a.EmployerTaxes), "Taxes not paid yet"), (r.OwedAccountId, -(a.OtherHeld + a.Contributions), "Retirement, insurance, and other amounts not paid yet"), (r.BankAccountId, -a.TakeHome, "Take-home pay") },
        ];
        return [.. lines.Where(l => l.Cents != 0).Select(l => new PostingLine(l.Account!.Value, l.Cents, l.Memo))];
    }

    /// <summary>
    /// Payroll taxes still to be paid.  It comes from the account's own balance, taking the oldest payday as paid first,
    /// so it's right however the payments were entered.
    /// </summary>
    public static async Task<(int? AccountId, PayrollOwed Owed)> OwedAsync(LedgerDb db)
    {
        var runs = await db.PayRuns.AsNoTracking().Include(r => r.Transaction).Where(r => !r.Transaction.IsVoid && !r.AllAtOnce && r.OwedAccountId != null).OrderByDescending(r => r.Transaction.Date).ThenByDescending(r => r.Id).ToListAsync();
        if (runs.Count == 0) return (null, new(0, 0, []));
        var account = runs[0].OwedAccountId!.Value;
        var left = -await db.Lines.Where(l => l.AccountId == account && !l.Transaction.IsVoid).SumAsync(l => l.Cents);
        var total = left;
        var open = new List<OpenPayrollTax>();
        foreach (var r in runs.Where(r => r.OwedAccountId == account && r.Amounts.ToPassOn > 0))
        {
            if (left <= 0) break;
            var part = Math.Min(left, r.Amounts.ToPassOn);
            open.Add(new(r.Id, r.Transaction.Date, Money.FromCents(part)));
            left -= part;
        }
        open.Reverse();
        return (account, new(Money.FromCents(total), Money.FromCents(Math.Max(left, 0)), open));
    }

    /// <summary>Withdrawals that would pay what's owed: one payday, or the oldest few together.</summary>
    internal static List<(long Cents, HashSet<int> Runs, string Text)> Payments(PayrollOwed owed)
    {
        var result = owed.Open.Select(o => (Cents: Money.ToCents(o.Amount), Runs: new HashSet<int> { o.PayRunId }, Text: $"Same amount as the payroll taxes for {o.Date:MMMM d}")).ToList();
        for (var n = 2; n <= owed.Open.Count; n++)
            result.Add((owed.Open.Take(n).Sum(o => Money.ToCents(o.Amount)), [.. owed.Open.Take(n).Select(o => o.PayRunId)], $"Same amount as the payroll taxes for {owed.Open[0].Date:MMMM d} through {owed.Open[n - 1].Date:MMMM d}"));
        return result;
    }
}

public partial class ReportService
{
    private async Task<Built> PayrollAsync(DateOnly from, DateOnly to)
    {
        var runs = await db.PayRuns.AsNoTracking().Include(r => r.Transaction).Where(r => !r.Transaction.IsVoid && r.Transaction.Date >= from && r.Transaction.Date <= to).OrderBy(r => r.Transaction.Date).ThenBy(r => r.Id).ToListAsync();
        (string Label, bool Always, Func<PayAmounts, long> Of)[] all =
        [
            ("Officer wages", false, a => a.Officer), ("Other wages", false, a => a.Wages), ("Taxes held back", true, a => a.Withheld), ("Other held back", false, a => a.OtherHeld), ("Take-home", true, a => a.TakeHome),
            ("Company's taxes", true, a => a.EmployerTaxes), ("Company contributions", false, a => a.Contributions), ("Total cost", true, a => a.Cost),
        ];
        var shown = all.Where(c => c.Always || runs.Any(r => c.Of(r.Amounts) != 0)).ToList();
        decimal?[] Values(IEnumerable<PayRun> some) => [.. shown.Select(c => (decimal?)Money.FromCents(some.Sum(r => c.Of(r.Amounts))))];
        var rows = new List<ReportRow>();
        var quarters = runs.GroupBy(r => (r.Transaction.Date.Year, Quarter: (r.Transaction.Date.Month + 2) / 3)).ToList();
        foreach (var q in quarters)
        {
            rows.AddRange(q.Select(r => new ReportRow(ReportRowKind.Detail, 0, [Text(r.Transaction.Date), r.Transaction.Memo], Values([r]), null, r.Id, TransactionType.Payroll)));
            if (quarters.Count > 1) rows.Add(new(ReportRowKind.Subtotal, 0, ["", $"Quarter {q.Key.Quarter}, {q.Key.Year}"], Values(q)));
        }
        if (runs.Count > 0) rows.Add(new(ReportRowKind.Total, 0, ["", "Total"], Values(runs)));
        return new("Payroll Summary", ["Payday", "Note"], [.. shown.Select(c => new ReportColumn(c.Label))], rows);
    }

    private async Task<int> BadPayRunsAsync()
    {
        var runs = await db.PayRuns.AsNoTracking().Include(r => r.Transaction).ThenInclude(t => t.Lines).ToListAsync();
        static List<(int, long)> Sums(IEnumerable<(int AccountId, long Cents)> lines) => [.. lines.GroupBy(l => l.AccountId).Select(g => (g.Key, g.Sum(l => l.Cents))).Where(x => x.Item2 != 0).Order()];
        return runs.Count(r => r.Transaction.Type != TransactionType.Payroll || !Sums(PayrollService.Lines(r).Select(l => (l.AccountId, l.Cents))).SequenceEqual(Sums(r.Transaction.Lines.Select(l => (l.AccountId, l.Cents)))))
            + await db.Transactions.CountAsync(t => t.Type == TransactionType.Payroll && !db.PayRuns.Any(r => r.Id == t.Id));
    }
}
