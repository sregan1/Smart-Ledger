using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

public enum CleanUpKind { OldUnpaid, UnusedCredit, LooksTwice, NeverDeposited, NoCategory, CostBelowZero, IncomeBelowZero, BankBelowZero }

/// <summary>Something you looked at and said is fine.  If its amount changes, it's listed again.</summary>
public class CleanUpFine
{
    public CleanUpKind Kind { get; set; }
    /// <summary>A transaction, or an account.</summary>
    public int RecordId { get; set; }
    public long Cents { get; set; }
    public DateTime At { get; set; }
    public string User { get; set; } = "";
}

/// <param name="Id">The transaction's Id, or the account's.</param>
/// <param name="Type">Blank for an account.</param>
/// <param name="OtherId">The one it looks the same as.</param>
public record CleanUpItem(int Id, TransactionType? Type, DateOnly? Date, string Number, string Name, decimal Amount, int? OtherId);
public record CleanUpGroup(CleanUpKind Kind, string Title, string Why, string Fix, int Count, decimal Amount, IReadOnlyList<CleanUpItem> Items);
/// <param name="Fine">What you've marked as fine, and can take back.</param>
public record CleanUpList(IReadOnlyList<CleanUpGroup> Groups, IReadOnlyList<CleanUpGroup> Fine, int Count);
public record CleanUpMark(CleanUpKind Kind, int Id, decimal Amount, bool IsFine);

/// <summary>Finds likely mistakes in your books, most of all ones copied from QuickBooks.  It only points at them.  Nothing changes here.</summary>
public class CleanUpService(LedgerDb db, LedgerService ledger)
{
    /// <summary>Longer than a check or a deposit usually takes.</summary>
    public const int LateDays = 60;
    private const int MaxItems = 200;

    private static (string Title, string Why, string Fix) Words(CleanUpKind kind) => kind switch
    {
        CleanUpKind.OldUnpaid => ("Invoices unpaid for more than a year", "They may never be paid, or the payment may be recorded somewhere else.", "If you've given up on one, write it off.  If it was paid, open it and record the payment."),
        CleanUpKind.UnusedCredit => ("Customer money that isn't on an invoice", $"It came in more than {LateDays} days ago, and no invoice uses it.  Usually a payment was entered twice, or never put toward its invoice.", "Open it.  Put it toward an invoice, give it back, or void it if it never happened."),
        CleanUpKind.LooksTwice => ("Entries that look the same", "The same kind, day, name, and amount, more than once.  It can be right, such as two identical tickets.", "Compare both with your bank statement.  If they're really one, open this one and void it."),
        CleanUpKind.NeverDeposited => ("Payments that were never deposited", $"They've waited in Undeposited Funds for more than {LateDays} days, so the money is probably in the bank already.", "Record the deposit that took them to the bank, or void any that never happened."),
        CleanUpKind.NoCategory => ("Entries without a real category", "They count in your profit, but nobody said what they were for.  Your accountant will ask.", "Open each one, and choose where it belongs."),
        CleanUpKind.CostBelowZero => ("Cost accounts with more in than out", "A cost account adds up what you spent, so more coming back than going out usually means something landed in the wrong account.", "Open General Ledger, and look at the money coming in."),
        CleanUpKind.IncomeBelowZero => ("Income accounts with more out than in", "An income account adds up what you earned, so a total below zero usually means something landed in the wrong account.", "Open General Ledger, and look at the money going out."),
        CleanUpKind.BankBelowZero => ("Bank accounts below zero", "A bank account is rarely overdrawn for long, so a deposit is probably missing.", "Compare the account with your bank statement."),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private sealed record Found(CleanUpKind Kind, int Id, TransactionType? Type, DateOnly? Date, string Number, string Name, long Cents, int? OtherId = null);

    public async Task<CleanUpList> GetAsync(DateOnly today)
    {
        var fine = (await db.CleanUpFine.AsNoTracking().ToListAsync()).ToDictionary(f => (f.Kind, f.RecordId), f => f.Cents);
        var found = await FindAsync(today);
        bool IsFine(Found f) => fine.TryGetValue((f.Kind, f.Id), out var cents) && cents == f.Cents;
        static List<CleanUpGroup> Group(IEnumerable<Found> items) => [.. items.GroupBy(f => f.Kind).OrderBy(g => g.Key).Select(g =>
        {
            var (title, why, fix) = Words(g.Key);
            return new CleanUpGroup(g.Key, title, why, fix, g.Count(), Money.FromCents(g.Sum(f => f.Cents)), [.. g.OrderByDescending(f => f.Date).ThenByDescending(f => f.Cents).ThenBy(f => f.Id).Take(MaxItems)
                .Select(f => new CleanUpItem(f.Id, f.Type, f.Date, f.Number, f.Name, Money.FromCents(f.Cents), f.OtherId))]);
        })];
        return new(Group(found.Where(f => !IsFine(f))), Group(found.Where(IsFine)), found.Count(f => !IsFine(f)));
    }

    /// <summary>Says something is fine, or takes that back.  The books themselves don't change.</summary>
    public Task MarkAsync(CleanUpMark input, DateOnly today, string user) => ledger.InTransactionAsync(async () =>
    {
        if (!Enum.IsDefined(input.Kind)) throw new LedgerException("Choose something from the list.");
        var old = await db.CleanUpFine.SingleOrDefaultAsync(f => f.Kind == input.Kind && f.RecordId == input.Id);
        var cents = Money.ToCents(input.Amount);
        if (input.IsFine)
        {
            // Only what's on the list now, for the amount you saw.
            var found = (await FindAsync(today)).SingleOrDefault(f => f.Kind == input.Kind && f.Id == input.Id && f.Cents == cents) ?? throw new StaleRecordException();
            if (old is null) db.CleanUpFine.Add(old = new() { Kind = input.Kind, RecordId = input.Id });
            (old.Cents, old.At, old.User) = (cents, DateTime.UtcNow, user);
            db.Note(user, "Marked as fine", "CleanUp", input.Id, $"{Words(input.Kind).Title}: {$"{found.Name} {found.Number}".Trim()}, {Money.Format(cents)}");
        }
        else if (old is not null)
        {
            db.CleanUpFine.Remove(old);
            db.Note(user, "Listed again", "CleanUp", input.Id, $"{Words(input.Kind).Title}, {Money.Format(old.Cents)}");
        }
        return await db.SaveChangesAsync();
    });

    private async Task<List<Found>> FindAsync(DateOnly today)
    {
        var (late, yearAgo) = (today.AddDays(-LateDays), today.AddYears(-1));
        var found = new List<Found>();

        found.AddRange((await db.Sales.AsNoTracking().Where(s => s.Transaction.Type == TransactionType.Invoice && !s.Transaction.IsVoid && s.DueDate < yearAgo)
            .Select(s => new { s.Id, s.Transaction.Date, s.Transaction.Number, s.Customer.Name, Left = s.TotalCents - db.Applications.Where(a => a.InvoiceId == s.Id).Sum(a => a.Cents) }).Where(s => s.Left > 0).ToListAsync())
            .Select(s => new Found(CleanUpKind.OldUnpaid, s.Id, TransactionType.Invoice, s.Date, s.Number, s.Name, s.Left)));

        found.AddRange((await db.Payments.AsNoTracking().Where(p => !p.Transaction.IsVoid && p.Transaction.Date < late)
            .Select(p => new { p.Id, p.Transaction.Date, p.Transaction.Number, p.Customer.Name, Left = p.Cents - db.Applications.Where(a => a.SourceId == p.Id).Sum(a => a.Cents) }).Where(p => p.Left > 0).ToListAsync())
            .Select(p => new Found(CleanUpKind.UnusedCredit, p.Id, TransactionType.Payment, p.Date, p.Number, p.Name, p.Left)));
        found.AddRange((await db.Sales.AsNoTracking().Where(s => s.Transaction.Type == TransactionType.CreditMemo && !s.Transaction.IsVoid && s.Transaction.Date < late)
            .Select(s => new { s.Id, s.Transaction.Date, s.Transaction.Number, s.Customer.Name, Left = s.TotalCents - db.Applications.Where(a => a.SourceId == s.Id).Sum(a => a.Cents) }).Where(s => s.Left > 0).ToListAsync())
            .Select(s => new Found(CleanUpKind.UnusedCredit, s.Id, TransactionType.CreditMemo, s.Date, s.Number, s.Name, s.Left)));

        // Two that are the same in every way, when at least one came from the old books.  The later one is listed.
        var all = (await db.Sales.AsNoTracking().Where(s => !s.Transaction.IsVoid && s.Transaction.Type == TransactionType.Invoice).Select(s => new { s.Id, s.Transaction.Type, s.Transaction.Date, s.Transaction.Number, s.Customer.Name, Cents = s.TotalCents, Place = 0 }).ToListAsync())
            .Concat(await db.Payments.AsNoTracking().Where(p => !p.Transaction.IsVoid).Select(p => new { p.Id, p.Transaction.Type, p.Transaction.Date, p.Transaction.Number, p.Customer.Name, p.Cents, Place = p.AccountId }).ToListAsync())
            .Concat(await db.Expenses.AsNoTracking().Where(e => !e.Transaction.IsVoid && !e.IsRefund && e.Vendor != null).Select(e => new { e.Id, e.Transaction.Type, e.Transaction.Date, e.Transaction.Number, e.Vendor!.Name, e.Cents, Place = e.AccountId }).ToListAsync())
            .Concat(await db.Bills.AsNoTracking().Where(b => !b.Transaction.IsVoid && !b.IsCredit).Select(b => new { b.Id, b.Transaction.Type, b.Transaction.Date, b.Transaction.Number, b.Vendor.Name, b.Cents, Place = b.PayableId }).ToListAsync());
        var copied = (await db.ImportedEntries.AsNoTracking().Select(i => i.Id).ToListAsync()).ToHashSet();
        foreach (var same in all.GroupBy(e => (e.Type, e.Date, e.Name, e.Cents, e.Place)).Where(g => g.Count() > 1 && g.Any(e => copied.Contains(e.Id))))
        {
            var order = same.OrderBy(e => e.Id).ToList();
            found.AddRange(order.Skip(1).Select(e => new Found(CleanUpKind.LooksTwice, e.Id, e.Type, e.Date, e.Number, e.Name, e.Cents, order[0].Id)));
        }

        found.AddRange((await db.Payments.AsNoTracking().Where(p => !p.Transaction.IsVoid && p.DepositId == null && p.Account.Role == SystemRole.UndepositedFunds && p.Transaction.Date < late)
            .Select(p => new { p.Id, p.Transaction.Date, p.Transaction.Number, p.Customer.Name, p.Cents }).ToListAsync()).Select(p => new Found(CleanUpKind.NeverDeposited, p.Id, TransactionType.Payment, p.Date, p.Number, p.Name, p.Cents)));

        var accounts = await db.Accounts.AsNoTracking().ToListAsync();
        var vague = accounts.Where(IsVague).Select(a => a.Id).ToList();
        foreach (var e in await db.Transactions.AsNoTracking().Where(t => !t.IsVoid && t.Date <= today && t.Lines.Any(l => vague.Contains(l.AccountId)))
            .Select(t => new { t.Id, t.Type, t.Date, t.Number, t.Memo, Lines = t.Lines.Where(l => vague.Contains(l.AccountId)).Select(l => l.Cents).ToList(),
                Name = db.Expenses.Where(x => x.Id == t.Id).Select(x => x.Vendor!.Name).FirstOrDefault() ?? db.Bills.Where(x => x.Id == t.Id).Select(x => x.Vendor.Name).FirstOrDefault() ?? db.Sales.Where(x => x.Id == t.Id).Select(x => x.Customer.Name).FirstOrDefault() }).ToListAsync())
            found.Add(new(CleanUpKind.NoCategory, e.Id, e.Type, e.Date, e.Number, e.Name ?? e.Memo, e.Lines.Sum(Math.Abs)));

        var ends = await db.Lines.Where(l => !l.Transaction.IsVoid && l.Transaction.Date <= today).GroupBy(l => l.AccountId).Select(g => new { g.Key, Cents = g.Sum(l => l.Cents) }).ToDictionaryAsync(g => g.Key, g => g.Cents);
        foreach (var a in accounts)
        {
            var end = ends.GetValueOrDefault(a.Id);
            CleanUpKind? kind = AccountRules.ClassOf(a.Type) switch
            {
                AccountClass.Expense when end < 0 => CleanUpKind.CostBelowZero,
                AccountClass.Income when end > 0 => CleanUpKind.IncomeBelowZero,
                _ => a.Type == AccountType.Bank && a.Role != SystemRole.OldBooks && end < 0 ? CleanUpKind.BankBelowZero : null,
            };
            if (kind is { } k) found.Add(new(k, a.Id, null, null, a.Number, a.Name, Math.Abs(end)));
        }
        return found;
    }

    /// <summary>Accounts QuickBooks uses when nobody chose one.</summary>
    private static bool IsVague(Account a) => AccountRules.IsProfitAndLoss(a.Type) && (a.Role is SystemRole.UncategorizedExpense or SystemRole.UncategorizedIncome
        || a.Name.StartsWith("Uncategorized", StringComparison.OrdinalIgnoreCase) || a.Name.StartsWith("Ask My Accountant", StringComparison.OrdinalIgnoreCase));
}

public partial class ReportService
{
    /// <summary>Only after a move from QuickBooks.  Otherwise the other tasks already say what matters.</summary>
    private async Task AddCleanUpAsync(List<BookTask> tasks, DateOnly today)
    {
        if (!await db.ImportedEntries.AnyAsync()) return;
        var list = await new CleanUpService(db, new(db)).GetAsync(today);
        if (list.Count > 0) tasks.Add(new(TaskKind.CleanUp, list.Count, 0, []));
    }
}
