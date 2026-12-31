using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

public record TrialBalanceRow(int AccountId, string Number, string Name, AccountType Type, decimal Debit, decimal Credit);
public record TrialBalance(DateOnly AsOf, DateOnly YearStart, IReadOnlyList<TrialBalanceRow> Rows, decimal TotalDebit, decimal TotalCredit);

public record BookCheck(string Name, bool Passed, string Detail);
public record BooksReport(bool Passed, IReadOnlyList<BookCheck> Checks);

public class ReportService(LedgerDb db)
{
    public async Task<TrialBalance> TrialBalanceAsync(DateOnly asOf)
    {
        var startMonth = await db.Company.Select(c => c.FiscalYearStartMonth).SingleAsync();
        var yearStart = FiscalYearStart(asOf, startMonth);
        var accounts = await db.Accounts.AsNoTracking().ToListAsync();
        var lines = db.Lines.Where(l => !l.Transaction.IsVoid && l.Transaction.Date <= asOf);
        var all = await SumAsync(lines);
        var earlier = await SumAsync(lines.Where(l => l.Transaction.Date < yearStart));

        // Profit from earlier years moves to Retained Earnings, so each year's income starts at zero.
        long rolled = 0;
        var balances = new Dictionary<int, long>();
        foreach (var a in accounts)
        {
            var balance = all.GetValueOrDefault(a.Id);
            if (AccountRules.IsProfitAndLoss(a.Type))
            {
                var prior = earlier.GetValueOrDefault(a.Id);
                rolled += prior;
                balance -= prior;
            }
            balances[a.Id] = balance;
        }
        balances[accounts.Single(a => a.Role == SystemRole.RetainedEarnings).Id] += rolled;

        var rows = accounts.Where(a => balances[a.Id] != 0)
            .OrderBy(a => a.Type).ThenBy(a => a.Number).ThenBy(a => a.Name)
            .Select(a => new TrialBalanceRow(a.Id, a.Number, a.Name, a.Type,
                Money.FromCents(Math.Max(balances[a.Id], 0)), Money.FromCents(Math.Max(-balances[a.Id], 0))))
            .ToList();
        return new(asOf, yearStart, rows, rows.Sum(r => r.Debit), rows.Sum(r => r.Credit));
    }

    /// <summary>Checks the books for damage or bookkeeping errors that should never happen.</summary>
    public async Task<BooksReport> VerifyAsync()
    {
        var checks = new List<BookCheck>();
        void Add(string name, bool passed, string good, string bad) => checks.Add(new(name, passed, passed ? good : bad));

        var integrity = await db.Database.SqlQueryRaw<string>("SELECT integrity_check AS Value FROM pragma_integrity_check").ToListAsync();
        Add("The file is healthy", integrity is ["ok"], "No damage found.", "The file is damaged.  Restore your latest backup.");

        var broken = await db.Database.SqlQueryRaw<long>("SELECT COUNT(*) AS Value FROM pragma_foreign_key_check").SingleAsync();
        Add("Nothing is missing", broken == 0, "Every record points to something that exists.", $"{broken} records point to something missing.");

        var unbalanced = await db.Transactions.Where(t => t.Lines.Sum(l => l.Cents) != 0 || t.Lines.Count < 2)
            .OrderBy(t => t.Id).Select(t => t.Id).Take(20).ToListAsync();
        Add("Every entry balances", unbalanced.Count == 0, "Debits equal credits in every entry.",
            $"These entries don't balance: {string.Join(", ", unbalanced)}.");

        var roles = await db.Accounts.Where(a => a.Role != SystemRole.None).Select(a => a.Role).ToListAsync();
        var missing = Enum.GetValues<SystemRole>().Where(r => r != SystemRole.None).Except(roles).ToList();
        Add("Required accounts exist", missing.Count == 0, "All built-in accounts are present.", $"Missing: {string.Join(", ", missing)}.");

        if (missing.Count == 0 && await db.Company.AnyAsync())
        {
            var last = await db.Transactions.MaxAsync(t => (DateOnly?)t.Date) ?? DateOnly.FromDateTime(DateTime.Today);
            var tb = await TrialBalanceAsync(last);
            Add("The trial balance balances", tb.TotalDebit == tb.TotalCredit, $"Both sides total {tb.TotalDebit:C}.",
                $"Debits are {tb.TotalDebit:C} but credits are {tb.TotalCredit:C}.");
        }
        return new(checks.All(c => c.Passed), checks);
    }

    public static DateOnly FiscalYearStart(DateOnly date, int startMonth) =>
        new(date.Month >= startMonth ? date.Year : date.Year - 1, startMonth, 1);

    private static Task<Dictionary<int, long>> SumAsync(IQueryable<JournalLine> lines) =>
        lines.GroupBy(l => l.AccountId).Select(g => new { g.Key, Cents = g.Sum(l => l.Cents) }).ToDictionaryAsync(g => g.Key, g => g.Cents);
}
