using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

public record EntryDraft(TransactionType Type, DateOnly Date, string Number, string Memo, IReadOnlyList<PostingLine> Lines, bool IsAdjusting = false);

public record EffectLine(int AccountId, string AccountName, string Explanation, decimal Debit, decimal Credit);

/// <summary>Extra detail for the history, such as an invoice's descriptions.</summary>
public record HistoryDetail(object? Before, object? After);

/// <summary>
/// The only place that writes to the ledger.  Invoices, payments, and everything else post through
/// here, so balance checks, closed periods, and history can't be bypassed.
/// </summary>
public class LedgerService(LedgerDb db)
{
    private static readonly DateOnly EarliestDate = new(1980, 1, 1);

    /// <summary>Works out what an entry would do, without saving it.</summary>
    public async Task<List<EffectLine>> PreviewAsync(EntryDraft draft)
    {
        var accounts = await CheckAsync(draft, []);
        return [.. draft.Lines.Select(l =>
        {
            var a = accounts[l.AccountId];
            return new EffectLine(a.Id, a.Name, PostingRules.Explain(a.Name, a.Type, a.Role, l.Cents),
                Money.FromCents(Math.Max(l.Cents, 0)), Money.FromCents(Math.Max(-l.Cents, 0)));
        })];
    }

    public Task<LedgerTransaction> PostAsync(EntryDraft draft, string user, string? overrideReason = null, HistoryDetail? detail = null) => InTransactionAsync(async () =>
    {
        await CheckAsync(draft, []);
        var usedOverride = await CheckPeriodAsync(overrideReason, draft.Date);

        var entry = new LedgerTransaction { Type = draft.Type, CreatedAt = DateTime.UtcNow };
        Apply(entry, draft);
        db.Transactions.Add(entry);
        await db.SaveChangesAsync();

        Log(user, "Created", entry, null, usedOverride, detail);
        await db.SaveChangesAsync();
        return entry;
    });

    public Task<LedgerTransaction> UpdateAsync(int id, int version, EntryDraft draft, string user, string? overrideReason = null, HistoryDetail? detail = null) => InTransactionAsync(async () =>
    {
        var entry = await LoadAsync(id, version, draft.Type);
        await CheckAsync(draft, [.. entry.Lines.Select(l => l.AccountId)]);
        var usedOverride = await CheckPeriodAsync(overrideReason, entry.Date, draft.Date);

        var before = Snapshot(entry, detail?.Before);
        db.Lines.RemoveRange(entry.Lines);
        entry.Lines = [];
        Apply(entry, draft);
        await CheckBankAsync(entry, draft.Date);
        entry.Version++;
        await SaveAsync();

        Log(user, "Changed", entry, before, usedOverride, detail);
        await db.SaveChangesAsync();
        await CheckHistoryAsync(entry.Id, entry.Date, user, overrideReason);
        return entry;
    });

    /// <summary>Takes an entry out of every balance while keeping the original for the record.</summary>
    public Task<LedgerTransaction> VoidAsync(int id, int version, TransactionType type, string user, string? overrideReason = null, HistoryDetail? detail = null) => InTransactionAsync(async () =>
    {
        var entry = await LoadAsync(id, version, type);
        var usedOverride = await CheckPeriodAsync(overrideReason, entry.Date);

        var before = Snapshot(entry, detail?.Before);
        if (await db.ReconciledItems.Where(i => i.TransactionId == id && i.Reconciliation.CompletedAt != null).Select(i => new { i.Account.Name, i.Reconciliation.StatementDate }).FirstOrDefaultAsync() is { } done)
            throw new LedgerException($"This was ticked off on your {done.Name} statement of {done.StatementDate:MMMM d, yyyy}, so it can't be voided.  If it's really wrong, reopen that reconciliation first.");
        db.ReconciledItems.RemoveRange(await db.ReconciledItems.Where(i => i.TransactionId == id).ToListAsync());
        entry.IsVoid = true;
        // What the bank said still happened, so its lines go back to be reviewed.
        foreach (var line in await db.BankLines.Where(b => b.TransactionId == id).ToListAsync()) line.PutBack();
        entry.Version++;
        await SaveAsync();

        Log(user, "Voided", entry, before, usedOverride, detail);
        await db.SaveChangesAsync();
        await CheckHistoryAsync(entry.Id, entry.Date, user, overrideReason);
        return entry;
    });

    /// <summary>Set while history comes in, so the balancing entry is worked out once at the end.</summary>
    public bool IsImporting { get; set; }

    /// <summary>Something copied from the old books stays in the old books, however it's corrected.</summary>
    public async Task CheckHistoryAsync(int id, DateOnly date, string user, string? overrideReason)
    {
        if (IsImporting) return;
        var company = await db.Company.AsNoTracking().Select(c => new { c.BooksBegin, c.HistoryBalanceId }).SingleOrDefaultAsync();
        if (company is null || id == company.HistoryBalanceId) return;
        var isImported = await db.ImportedEntries.AnyAsync(i => i.Id == id);
        if (isImported && date >= company.BooksBegin) throw new LedgerException($"This came from your old books, so its date has to be before {company.BooksBegin:MMMM d, yyyy}.");
        if (isImported || (company.HistoryBalanceId is not null && date < company.BooksBegin)) await BalanceHistoryAsync(user, overrideReason);
    }

    /// <summary>
    /// Starting balances already include what imported history did to the bank, loans, and so on.  One entry on the last day
    /// of the old books takes that out again, so that history leaves behind only income, costs, and unpaid invoices.
    /// </summary>
    public Task BalanceHistoryAsync(string user, string? overrideReason) => InTransactionAsync(async () =>
    {
        var company = await db.Company.SingleAsync();
        var moved = await QuickBooksService.MovedAsync(db);
        var lines = moved.Where(m => m.Value != 0).OrderBy(m => m.Key).Select(m => new PostingLine(m.Key, -m.Value)).ToList();
        var retained = await db.Accounts.Where(a => a.Role == SystemRole.RetainedEarnings).Select(a => a.Id).SingleAsync();
        var left = lines.Sum(l => l.Cents);
        if (left != 0) lines.Add(new(retained, -left));
        var old = company.HistoryBalanceId is { } id ? await db.Transactions.AsNoTracking().Include(t => t.Lines).SingleAsync(t => t.Id == id) : null;
        var draft = new EntryDraft(TransactionType.OpeningBalance, company.BooksBegin.AddDays(-1), "", QuickBooksService.BalancingMemo, lines);
        if (lines.Count == 0)
        {
            if (old is not null) await VoidAsync(old.Id, old.Version, old.Type, user, overrideReason);
            company.HistoryBalanceId = null;
        }
        else if (old is null) company.HistoryBalanceId = (await PostAsync(draft, user, overrideReason)).Id;
        else if (!old.Lines.OrderBy(l => l.LineNumber).Select(l => (l.AccountId, l.Cents)).SequenceEqual(lines.Select(l => (l.AccountId, l.Cents)))) await UpdateAsync(old.Id, old.Version, draft, user, overrideReason);
        return await db.SaveChangesAsync();
    });

    /// <summary>Runs work in one database transaction, joining one that's already open.</summary>
    public async Task<T> InTransactionAsync<T>(Func<Task<T>> work)
    {
        if (db.Database.CurrentTransaction is not null) return await work();
        // SQLite takes its write lock here, so nothing read inside can change before we commit.
        await using var transaction = await db.Database.BeginTransactionAsync();
        var result = await work();
        await transaction.CommitAsync();
        return result;
    }

    private async Task<LedgerTransaction> LoadAsync(int id, int version, TransactionType type)
    {
        var entry = await db.Transactions.Include(t => t.Lines.OrderBy(l => l.LineNumber)).ThenInclude(l => l.Account)
            .SingleOrDefaultAsync(t => t.Id == id && t.Type == type) ?? throw new RecordNotFoundException("transaction");
        if (entry.Version != version) throw new StaleRecordException();
        if (entry.IsVoid) throw new LedgerException("This transaction is void, so it can't be changed.  Enter a new one instead.");
        return entry;
    }

    private async Task<Dictionary<int, Account>> CheckAsync(EntryDraft draft, HashSet<int> alreadyUsed)
    {
        if (draft.Date < EarliestDate || draft.Date > DateOnly.FromDateTime(DateTime.Today).AddYears(5))
            throw new LedgerException("Check the date.  It's too far in the past or future.");
        PostingRules.Validate(draft.Lines);
        if (draft.IsAdjusting && draft.Type is not (TransactionType.Journal or TransactionType.WriteOff)) throw new LedgerException("Only a journal entry can be marked as an adjusting entry.");

        var ids = draft.Lines.Select(l => l.AccountId).Distinct().ToList();
        var accounts = await db.Accounts.Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id);
        if (accounts.Count != ids.Count) throw new LedgerException("Choose an account for every line.");
        await TagService.CheckAsync(db, draft.Lines.Select(l => l.TagId));

        var inactive = accounts.Values.FirstOrDefault(a => !a.IsActive && !alreadyUsed.Contains(a.Id));
        if (inactive is not null)
            throw new LedgerException($"{inactive.Name} is inactive.  Choose another account or make it active again.");

        // What customers owe must always agree with their open invoices.
        if (draft.Type is TransactionType.Journal or TransactionType.OpeningBalance && accounts.Values.Any(a => a.Type == AccountType.AccountsReceivable))
            throw new LedgerException("Accounts Receivable changes only through invoices, credit memos, payments, and refunds, so that it always matches what each customer owes.");
        // The same goes for checks waiting to be deposited.
        if (draft.Type is not (TransactionType.Payment or TransactionType.Deposit) && accounts.Values.Any(a => a.Role == SystemRole.UndepositedFunds))
            throw new LedgerException("Undeposited Funds changes only through customer payments and deposits, so that it always matches the checks you're holding.");
        return accounts;
    }

    /// <summary>An entry matched to a bank line, or ticked off on a finished statement, must keep agreeing with it.</summary>
    private async Task CheckBankAsync(LedgerTransaction entry, DateOnly date)
    {
        long Now(int accountId) => entry.Lines.Where(l => l.AccountId == accountId).Sum(l => l.Cents);
        foreach (var item in await db.ReconciledItems.AsNoTracking().Include(i => i.Account).Include(i => i.Reconciliation).Where(i => i.TransactionId == entry.Id && i.Reconciliation.CompletedAt != null).ToListAsync())
            if (Now(item.AccountId) != item.Cents || (date > item.Reconciliation.StatementDate && date != db.Entry(entry).Property(t => t.Date).OriginalValue))
                throw new LedgerException($"This was ticked off on your {item.Account.Name} statement of {item.Reconciliation.StatementDate:MMMM d, yyyy}, so its amount and account can't change, and its date can't move past the statement.  You can still change the category.  If it's really wrong, reopen that reconciliation first.");
        foreach (var line in await db.BankLines.AsNoTracking().Include(b => b.Account).Where(b => b.TransactionId == entry.Id).ToListAsync())
            if (Now(line.AccountId) != line.Cents)
                throw new LedgerException($"This is matched to a {Money.Format(line.Cents)} line from your bank ({line.Account.Name}), so its amount and account can't change.  Undo the match on the Bank activity page first.");
    }

    /// <summary>Refuses changes to a closed period unless a reason is given.</summary>
    /// <returns>The reason to record, or null when no closed period is involved.</returns>
    public async Task<string?> CheckPeriodAsync(string? overrideReason, params DateOnly[] dates)
    {
        var closing = await db.Company.Select(c => c.ClosingDate).SingleOrDefaultAsync();
        if (closing is null || dates.All(d => d > closing)) return null;
        if (string.IsNullOrWhiteSpace(overrideReason)) throw new ClosedPeriodException(closing.Value);
        return overrideReason.Trim();
    }

    private static void Apply(LedgerTransaction entry, EntryDraft draft)
    {
        entry.Date = draft.Date;
        entry.Number = draft.Number.Trim();
        entry.Memo = draft.Memo.Trim();
        entry.IsAdjusting = draft.IsAdjusting;
        entry.Lines.AddRange(draft.Lines.Select((l, i) => new JournalLine
        {
            LineNumber = i + 1,
            AccountId = l.AccountId,
            Cents = l.Cents,
            Memo = l.Memo?.Trim() ?? "",
            TagId = l.TagId,
        }));
    }

    private async Task SaveAsync()
    {
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { throw new StaleRecordException(); }
    }

    private void Log(string user, string action, LedgerTransaction entry, string? before, string? overrideReason, HistoryDetail? detail)
    {
        var total = Money.Format(entry.Lines.Where(l => l.Cents > 0).Sum(l => l.Cents));
        db.Audit.Add(new AuditEntry
        {
            At = DateTime.UtcNow,
            User = user,
            Action = action,
            EntityType = entry.Type.ToString(),
            EntityId = entry.Id,
            Summary = $"{entry.Type} {entry.Number} dated {entry.Date:yyyy-MM-dd} for {total}".Replace("  ", " "),
            BeforeJson = before,
            AfterJson = Snapshot(entry, detail?.After),
            OverrideReason = overrideReason,
        });
    }

    private static string Snapshot(LedgerTransaction t, object? details) => JsonSerializer.Serialize(new
    {
        t.Version, t.Date, t.Number, t.Memo, t.IsVoid, t.IsAdjusting,
        Lines = t.Lines.OrderBy(l => l.LineNumber).Select(l => new { l.AccountId, l.Cents, l.Memo, l.TagId }),
        Details = details,
    });
}
