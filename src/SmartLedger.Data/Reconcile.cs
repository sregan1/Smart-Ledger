using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>One statement compared with the books.  Amounts are in ledger direction, so what is owed on a card is negative.</summary>
public class Reconciliation
{
    public int Id { get; set; }
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public DateOnly StatementDate { get; set; }
    public long BeginningCents { get; set; }
    public long EndingCents { get; set; }
    /// <summary>Empty while it's still being worked on.</summary>
    public DateTime? CompletedAt { get; set; }
    public string User { get; set; } = "";
    /// <summary>The report exactly as it stood when finished.</summary>
    public string? ReportJson { get; set; }
    public List<ReconciledItem> Items { get; set; } = [];
}

/// <summary>An entry ticked off against a statement.  It is kept by entry, since editing one replaces its lines.</summary>
public class ReconciledItem
{
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public int TransactionId { get; set; }
    public LedgerTransaction Transaction { get; set; } = null!;
    public int ReconciliationId { get; set; }
    public Reconciliation Reconciliation { get; set; } = null!;
    /// <summary>The amount when it was ticked, to prove nothing changed since.</summary>
    public long Cents { get; set; }
}

public record StartReconciliation(int AccountId, DateOnly StatementDate, decimal EndingBalance);
public record SaveReconciliation(DateOnly StatementDate, decimal EndingBalance, IReadOnlyList<int> TransactionIds);
public record ReconcileItem(int TransactionId, TransactionType Type, DateOnly Date, string Number, string Description, decimal Amount, bool Cleared, bool AtBank);

/// <param name="Beginning">Balances are as the statement shows them: for a card, what you owe is positive.</param>
/// <param name="Difference">Zero when the books and the statement agree.</param>
public record ReconciliationInfo(int Id, int AccountId, string AccountName, bool IsCard, DateOnly StatementDate, decimal Beginning, decimal Ending, decimal Cleared, decimal Difference, decimal BookBalance,
    DateTime? CompletedAt, string User, bool CanReopen, IReadOnlyList<ReconcileItem> Items);
public record ReconciliationSummary(int Id, int AccountId, string AccountName, DateOnly StatementDate, decimal Ending, DateTime? CompletedAt);

/// <summary>Proves that the books and the bank agree, statement by statement.</summary>
public class ReconcileService(LedgerDb db, LedgerService ledger)
{
    private static int Sign(AccountType type) => type == AccountType.CreditCard ? -1 : 1;

    public async Task<List<ReconciliationSummary>> ListAsync() =>
        [.. (await db.Reconciliations.AsNoTracking().OrderByDescending(r => r.StatementDate).ThenByDescending(r => r.Id).Select(r => new { r.Id, r.AccountId, r.Account.Name, r.Account.Type, r.StatementDate, r.EndingCents, r.CompletedAt }).ToListAsync())
            .Select(r => new ReconciliationSummary(r.Id, r.AccountId, r.Name, r.StatementDate, Money.FromCents(Sign(r.Type) * r.EndingCents), Utc(r.CompletedAt)))];

    public Task<ReconciliationInfo> StartAsync(StartReconciliation input, string user) => ledger.InTransactionAsync(async () =>
    {
        var account = await db.Accounts.FindAsync(input.AccountId);
        if (account is not { Type: AccountType.Bank or AccountType.CreditCard }) throw new LedgerException("Choose a bank account or credit card.");
        if (await db.Reconciliations.AnyAsync(r => r.AccountId == account.Id && r.CompletedAt == null)) throw new LedgerException($"You've already started reconciling {account.Name}.  Finish or cancel that one first.");
        var last = await db.Reconciliations.Where(r => r.AccountId == account.Id).OrderByDescending(r => r.StatementDate).FirstOrDefaultAsync();
        var work = new Reconciliation { Account = account, AccountId = account.Id, BeginningCents = last?.EndingCents ?? 0, User = user };
        await SetStatementAsync(work, input.StatementDate, input.EndingBalance);
        db.Reconciliations.Add(work);
        await db.SaveChangesAsync();
        // Anything already matched to the bank by then is certain to be on the statement.  So is the balance you started with.
        var choices = await ChoicesAsync(work);
        work.Items.AddRange(choices.Where(c => c.BankDate <= work.StatementDate || (last is null && c.IsStartingBalance)).Select(c => Item(work, c)));
        await db.SaveChangesAsync();
        return await InfoAsync(work, choices);
    });

    public async Task<ReconciliationInfo> GetAsync(int id)
    {
        var work = await LoadAsync(id);
        if (work.CompletedAt is null) return await InfoAsync(work, await ChoicesAsync(work));
        return JsonSerializer.Deserialize<ReconciliationInfo>(work.ReportJson!)! with { CanReopen = await IsLatestAsync(work) };
    }

    public Task<ReconciliationInfo> SaveAsync(int id, SaveReconciliation input) => ledger.InTransactionAsync(async () =>
    {
        var work = await OpenAsync(id);
        return await InfoAsync(work, await TickAsync(work, input));
    });

    public Task<ReconciliationInfo> FinishAsync(int id, SaveReconciliation input, string user) => ledger.InTransactionAsync(async () =>
    {
        var work = await OpenAsync(id);
        var choices = await TickAsync(work, input);
        var left = work.EndingCents - work.BeginningCents - work.Items.Sum(i => i.Cents);
        if (left != 0) throw new LedgerException($"There's still a difference of {Money.Format(Math.Abs(left))}.  It has to be zero before you can finish.");
        (work.CompletedAt, work.User) = (DateTime.UtcNow, user);
        work.ReportJson = JsonSerializer.Serialize(await InfoAsync(work, choices));
        Log(user, "Reconciled", work);
        await db.SaveChangesAsync();
        return await GetAsync(id);
    });

    /// <summary>Unlocks the most recent one so it can be corrected.</summary>
    public Task<ReconciliationInfo> ReopenAsync(int id, string user) => ledger.InTransactionAsync(async () =>
    {
        var work = await LoadAsync(id);
        if (work.CompletedAt is null) throw new LedgerException("That one isn't finished, so there's nothing to reopen.");
        if (!await IsLatestAsync(work)) throw new LedgerException("Each statement builds on the one before.  Reopen the most recent one first, and cancel any you've started since.");
        (work.CompletedAt, work.ReportJson) = (null, null);
        Log(user, "Reopened", work);
        await db.SaveChangesAsync();
        return await GetAsync(id);
    });

    public Task CancelAsync(int id, string user) => ledger.InTransactionAsync(async () =>
    {
        var work = await OpenAsync(id);
        Log(user, "Cancelled", work);
        db.Reconciliations.Remove(work);
        return await db.SaveChangesAsync();
    });

    private async Task SetStatementAsync(Reconciliation work, DateOnly date, decimal ending)
    {
        var last = await db.Reconciliations.Where(r => r.AccountId == work.AccountId && r.CompletedAt != null).MaxAsync(r => (DateOnly?)r.StatementDate);
        if (last is not null && date <= last) throw new LedgerException($"You've already reconciled this account through {last:MMMM d, yyyy}.  Use the next statement after that.");
        if (date > DateOnly.FromDateTime(DateTime.Today).AddYears(1) || date.Year < 1980) throw new LedgerException("Check the statement date.");
        (work.StatementDate, work.EndingCents) = (date, Sign(work.Account.Type) * Money.ToCents(ending));
    }

    private async Task<List<Choice>> TickAsync(Reconciliation work, SaveReconciliation input)
    {
        await SetStatementAsync(work, input.StatementDate, input.EndingBalance);
        var choices = await ChoicesAsync(work);
        var ticked = input.TransactionIds.ToHashSet();
        if (!ticked.IsSubsetOf(choices.Select(c => c.Id))) throw new LedgerException("Something on this list has changed since you opened it.  Reload the page and check it again.");
        // Update in place.  Removing and adding the same key at once would confuse the database layer.
        foreach (var gone in work.Items.Where(i => !ticked.Contains(i.TransactionId)).ToList()) work.Items.Remove(gone);
        foreach (var choice in choices.Where(c => ticked.Contains(c.Id)))
            if (work.Items.SingleOrDefault(i => i.TransactionId == choice.Id) is { } existing) existing.Cents = choice.Cents;
            else work.Items.Add(Item(work, choice));
        await db.SaveChangesAsync();
        return choices;
    }

    private static ReconciledItem Item(Reconciliation work, Choice c) => new() { AccountId = work.AccountId, TransactionId = c.Id, Cents = c.Cents };

    private record Choice(int Id, TransactionType Type, DateOnly Date, string Number, string Description, long Cents, DateOnly? BankDate, bool IsStartingBalance);

    /// <summary>Entries that could be on this statement: up to its date, and not already ticked off on an earlier one.</summary>
    private async Task<List<Choice>> ChoicesAsync(Reconciliation work)
    {
        var (account, date) = (work.AccountId, work.StatementDate);
        var rows = await db.Transactions.AsNoTracking().Where(t => !t.IsVoid && t.Lines.Any(l => l.AccountId == account)
                && (t.Date <= date || db.BankLines.Any(b => b.AccountId == account && b.TransactionId == t.Id && b.Date <= date))
                && !db.ReconciledItems.Any(i => i.AccountId == account && i.TransactionId == t.Id && i.ReconciliationId != work.Id))
            .OrderBy(t => t.Date).ThenBy(t => t.Id)
            .Select(t => new
            {
                t.Id, t.Type, t.Date, t.Number, t.Memo, Cents = t.Lines.Where(l => l.AccountId == account).Sum(l => l.Cents), IsMain = !db.StartingItems.Any(i => i.Id == t.Id),
                BankDate = db.BankLines.Where(b => b.AccountId == account && b.TransactionId == t.Id).Select(b => (DateOnly?)b.Date).FirstOrDefault(),
            }).ToListAsync();
        var names = await EntryNames.ForAsync(db, [.. rows.Select(r => r.Id)]);
        return [.. rows.Where(r => r.Cents != 0).Select(r => new Choice(r.Id, r.Type, r.Date, r.Number, EntryNames.Describe(names.GetValueOrDefault(r.Id), r.Memo), r.Cents, r.BankDate, r.Type == TransactionType.OpeningBalance && r.IsMain))];
    }

    private async Task<ReconciliationInfo> InfoAsync(Reconciliation work, List<Choice> choices)
    {
        var sign = Sign(work.Account.Type);
        var ticked = work.Items.Select(i => i.TransactionId).ToHashSet();
        var cleared = choices.Where(c => ticked.Contains(c.Id)).Sum(c => c.Cents);
        var book = await db.Lines.Where(l => l.AccountId == work.AccountId && !l.Transaction.IsVoid && l.Transaction.Date <= work.StatementDate).SumAsync(l => l.Cents);
        return new(work.Id, work.AccountId, work.Account.Name, sign < 0, work.StatementDate, Money.FromCents(sign * work.BeginningCents), Money.FromCents(sign * work.EndingCents), Money.FromCents(sign * cleared),
            Money.FromCents(sign * (work.EndingCents - work.BeginningCents - cleared)), Money.FromCents(sign * book), Utc(work.CompletedAt), work.User, false,
            [.. choices.Select(c => new ReconcileItem(c.Id, c.Type, c.Date, c.Number, c.Description, Money.FromCents(c.Cents), ticked.Contains(c.Id), c.BankDate is not null))]);
    }

    private async Task<bool> IsLatestAsync(Reconciliation work) => !await db.Reconciliations.AnyAsync(r => r.AccountId == work.AccountId && r.Id != work.Id && (r.CompletedAt == null || r.StatementDate > work.StatementDate));

    private async Task<Reconciliation> LoadAsync(int id) => await db.Reconciliations.Include(r => r.Account).Include(r => r.Items).SingleOrDefaultAsync(r => r.Id == id) ?? throw new RecordNotFoundException("reconciliation");

    private async Task<Reconciliation> OpenAsync(int id)
    {
        var work = await LoadAsync(id);
        return work.CompletedAt is null ? work : throw new LedgerException("That reconciliation is finished.  Reopen it to make changes.");
    }

    private static DateTime? Utc(DateTime? at) => at is null ? null : DateTime.SpecifyKind(at.Value, DateTimeKind.Utc);

    private void Log(string user, string action, Reconciliation r) => db.Audit.Add(new AuditEntry
    {
        At = DateTime.UtcNow, User = user, Action = action, EntityType = "Reconciliation", EntityId = r.Id,
        Summary = $"{r.Account.Name} statement of {r.StatementDate:yyyy-MM-dd}, ending at {Money.Format(Sign(r.Account.Type) * r.EndingCents)}",
    });
}

/// <summary>Who an entry was with, for lists that mix every kind.</summary>
public static class EntryNames
{
    /// <param name="ids">Leave out for every entry.</param>
    public static async Task<(Dictionary<int, string> Customers, Dictionary<int, string> Vendors)> SplitAsync(LedgerDb db, IReadOnlyCollection<int>? ids = null)
    {
        var vendors = await db.Expenses.Where(e => e.Vendor != null && (ids == null || ids.Contains(e.Id))).Select(e => new { e.Id, e.Vendor!.Name }).ToDictionaryAsync(e => e.Id, e => e.Name);
        foreach (var b in await db.Bills.Where(b => ids == null || ids.Contains(b.Id)).Select(b => new { b.Id, b.Vendor.Name }).ToListAsync()) vendors[b.Id] = b.Name;
        foreach (var p in await db.BillPayments.Where(p => ids == null || ids.Contains(p.Id)).Select(p => new { p.Id, p.Vendor.Name }).ToListAsync()) vendors[p.Id] = p.Name;
        var customers = await db.Payments.Where(p => ids == null || ids.Contains(p.Id)).Select(p => new { p.Id, p.Customer.Name }).ToDictionaryAsync(p => p.Id, p => p.Name);
        foreach (var s in await db.Sales.Where(s => ids == null || ids.Contains(s.Id)).Select(s => new { s.Id, s.Customer.Name }).ToListAsync()) customers[s.Id] = s.Name;
        foreach (var r in await db.Refunds.Where(r => ids == null || ids.Contains(r.Id)).Select(r => new { r.Id, r.Customer.Name }).ToListAsync()) customers[r.Id] = r.Name;
        return (customers, vendors);
    }

    public static async Task<Dictionary<int, string>> ForAsync(LedgerDb db, IReadOnlyCollection<int> ids)
    {
        var (customers, vendors) = await SplitAsync(db, ids);
        foreach (var (id, name) in vendors) customers[id] = name;
        return customers;
    }

    public static string Describe(string? name, string memo) => string.Join(", ", new[] { name, memo }.Where(x => !string.IsNullOrEmpty(x)));
}
