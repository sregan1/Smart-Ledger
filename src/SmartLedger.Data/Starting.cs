using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>A check or deposit already in the old books that the bank hadn't seen yet.  It's kept apart so it can be matched and reconciled when it clears.</summary>
public class StartingItem
{
    /// <summary>Same as the ledger transaction's Id.</summary>
    public int Id { get; set; }
    public LedgerTransaction Transaction { get; set; } = null!;
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    /// <summary>Positive for a deposit on its way; negative for an uncashed check.</summary>
    public long Cents { get; set; }
}

/// <param name="Amount">As the old balance sheet shows it: positive for what you have, what you owe, and the owners' share.</param>
public record StartingBalance(int AccountId, decimal Amount);
/// <param name="Id">Empty for a new one.</param>
/// <param name="Amount">Negative for a check you wrote.</param>
public record StartingItemInfo(int? Id, int AccountId, DateOnly Date, string Number, string Description, decimal Amount);
/// <param name="Profit">The old balance sheet's "Net Income" line.  It joins Retained Earnings.</param>
public record StartingInput(IReadOnlyList<StartingBalance> Balances, decimal Profit, IReadOnlyList<StartingItemInfo> Items, int Version = 0, string? OverrideReason = null);
/// <summary>What a balance means, so the page can say whether to type it as positive or negative.</summary>
public enum StartingKind { Bank, Card, Owned, WrittenOff, Owed, PaidIn, TakenOut, Kept, Earned, Spent }
/// <param name="UsuallyNegative">True for the few that the old balance sheet shows with a minus sign.</param>
public record StartingAccount(int AccountId, string Number, string Name, AccountType Type, decimal Amount, StartingKind Kind, bool UsuallyNegative);
public record StartingInvoice(int Id, string Number, string CustomerName, DateOnly Date, decimal Amount);
public record StartingInvoiceInput(int CustomerId, string Number, DateOnly Date, DateOnly DueDate, decimal Amount, int AccountId, string? OverrideReason = null);
/// <param name="AsOf">The last day of the old books.</param>
/// <param name="Difference">What's left in Opening Balance Equity.  Zero when everything was entered.</param>
/// <param name="ImportedInvoices">How many invoices came from QuickBooks.  They aren't in the list.</param>
public record StartingInfo(DateOnly BooksBegin, DateOnly AsOf, bool IsStarted, bool IsLocked, bool MidYear, IReadOnlyList<StartingAccount> Accounts, decimal Profit, IReadOnlyList<StartingItemInfo> Items, IReadOnlyList<StartingInvoice> Invoices, decimal Difference, int Version, int ImportedInvoices);

/// <summary>Brings over the balances from the books you used before.</summary>
public partial class StartingService(LedgerDb db, LedgerService ledger, SalesService sales)
{
    private const string ProfitMemo = "Profit for the last year in the old books";

    public async Task<StartingInfo> GetAsync()
    {
        var company = await db.Company.AsNoTracking().Select(c => new { c.BooksBegin, c.FiscalYearStartMonth, c.ClosingDate }).SingleAsync();
        var asOf = company.BooksBegin.AddDays(-1);
        var midYear = ReportService.FiscalYearStart(company.BooksBegin, company.FiscalYearStartMonth) != company.BooksBegin;
        var main = await MainAsync();
        var items = await db.StartingItems.AsNoTracking().Include(i => i.Transaction).Where(i => !i.Transaction.IsVoid).OrderBy(i => i.Transaction.Date).ThenBy(i => i.Id).ToListAsync();
        var retained = await RetainedAsync();
        var lines = main?.Lines ?? [];
        var profit = lines.Where(l => l.AccountId == retained && l.Memo == ProfitMemo).Sum(l => l.Cents);
        var accounts = await db.Accounts.AsNoTracking().OrderBy(a => a.Type).ThenBy(a => a.Number).ThenBy(a => a.Name).ToListAsync();
        var shown = accounts.Where(a => Allowed(a, midYear) && (a.IsActive || lines.Any(l => l.AccountId == a.Id))).Select(a =>
        {
            // What's on the old balance sheet is the bank's figure less anything it hadn't seen yet.
            var cents = lines.Where(l => l.AccountId == a.Id).Sum(l => l.Cents) + items.Where(i => i.AccountId == a.Id).Sum(i => i.Cents) - (a.Id == retained ? profit : 0);
            return new StartingAccount(a.Id, a.Number, a.Name, a.Type, Money.FromCents(Sign(a.Type) * cents), KindOf(a), KindOf(a) is StartingKind.WrittenOff or StartingKind.TakenOut);
        }).ToList();
        var older = db.Sales.AsNoTracking().Where(s => s.Transaction.Type == TransactionType.Invoice && !s.Transaction.IsVoid && s.Transaction.Date <= asOf);
        var imported = await older.CountAsync(s => db.ImportedEntries.Any(i => i.Id == s.Id));
        var invoices = await older.Where(s => !db.ImportedEntries.Any(i => i.Id == s.Id)).OrderBy(s => s.Transaction.Date)
            .Select(s => new { s.Id, s.Transaction.Number, s.Customer.Name, s.Transaction.Date, s.TotalCents }).ToListAsync();
        var left = await db.Lines.Where(l => !l.Transaction.IsVoid && l.Account.Role == SystemRole.OpeningBalanceEquity).SumAsync(l => l.Cents);
        return new(company.BooksBegin, asOf, main is not null || items.Count > 0, company.ClosingDate >= asOf, midYear, shown, Money.FromCents(-profit),
            [.. items.Select(i => new StartingItemInfo(i.Id, i.AccountId, i.Transaction.Date, i.Transaction.Number, i.Transaction.Memo, Money.FromCents(i.Cents)))],
            [.. invoices.Select(i => new StartingInvoice(i.Id, i.Number, i.Name, i.Date, Money.FromCents(i.TotalCents)))], Money.FromCents(left), main?.Version ?? 0, imported);
    }

    public Task SaveAsync(StartingInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var company = await db.Company.SingleAsync();
        var asOf = company.BooksBegin.AddDays(-1);
        var midYear = ReportService.FiscalYearStart(company.BooksBegin, company.FiscalYearStartMonth) != company.BooksBegin;
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id);
        var (retained, plug) = (await RetainedAsync(), accounts.Values.Single(a => a.Role == SystemRole.OpeningBalanceEquity).Id);
        if (input.Balances.Select(b => b.AccountId).Distinct().Count() != input.Balances.Count) throw new LedgerException("An account is listed twice.");
        if (input.Balances.Any(b => !accounts.TryGetValue(b.AccountId, out var a) || !Allowed(a, midYear))) throw new LedgerException("One of those accounts can't have a starting balance.");
        foreach (var i in input.Items)
        {
            if (!accounts.TryGetValue(i.AccountId, out var account) || account.Type is not (AccountType.Bank or AccountType.CreditCard)) throw new LedgerException("Choose the bank account or card for each item that hadn't cleared.");
            if (i.Date > asOf) throw new LedgerException($"Items that hadn't cleared must be dated {asOf:MMMM d, yyyy}, or earlier.  Record anything later the usual way.");
            if (i.Amount == 0) throw new LedgerException("Enter an amount for each item that hadn't cleared.");
            if (i.Description.Length > 200 || i.Number.Length > 40) throw new LedgerException("A description or number is too long.");
        }

        var existing = await db.StartingItems.Include(i => i.Transaction).Where(i => !i.Transaction.IsVoid).ToDictionaryAsync(i => i.Id);
        if (input.Items.Any(i => i.Id is { } id && !existing.ContainsKey(id))) throw new StaleRecordException();
        foreach (var gone in existing.Values.Where(e => input.Items.All(i => i.Id != e.Id)))
            await ledger.VoidAsync(gone.Id, gone.Transaction.Version, TransactionType.OpeningBalance, user, input.OverrideReason);
        foreach (var i in input.Items)
        {
            var cents = Money.ToCents(i.Amount);
            var draft = new EntryDraft(TransactionType.OpeningBalance, i.Date, i.Number, i.Description, [new(i.AccountId, cents), new(plug, -cents)]);
            if (i.Id is not { } id)
            {
                var entry = await ledger.PostAsync(draft, user, input.OverrideReason);
                db.StartingItems.Add(new StartingItem { Id = entry.Id, AccountId = i.AccountId, Cents = cents });
                continue;
            }
            var old = existing[id];
            if (old.AccountId == i.AccountId && old.Cents == cents && old.Transaction.Date == i.Date && old.Transaction.Number == i.Number.Trim() && old.Transaction.Memo == i.Description.Trim()) continue;
            (old.AccountId, old.Cents) = (i.AccountId, cents);
            await ledger.UpdateAsync(id, old.Transaction.Version, draft, user, input.OverrideReason);
        }
        await db.SaveChangesAsync();

        var lines = new List<PostingLine>();
        foreach (var b in input.Balances)
        {
            var cents = Sign(accounts[b.AccountId].Type) * Money.ToCents(b.Amount) - input.Items.Where(i => i.AccountId == b.AccountId).Sum(i => Money.ToCents(i.Amount));
            if (cents != 0) lines.Add(new(b.AccountId, cents));
        }
        foreach (var id in input.Items.Select(i => i.AccountId).Distinct().Where(id => input.Balances.All(b => b.AccountId != id))) lines.Add(new(id, -input.Items.Where(i => i.AccountId == id).Sum(i => Money.ToCents(i.Amount))));
        lines.RemoveAll(l => l.Cents == 0);
        if (input.Profit != 0) lines.Add(new(retained, -Money.ToCents(input.Profit), ProfitMemo));
        var left = lines.Sum(l => l.Cents);
        if (left != 0) lines.Add(new(plug, -left));

        var main = await MainAsync();
        if ((main?.Version ?? 0) != input.Version) throw new StaleRecordException();
        var whole = new EntryDraft(TransactionType.OpeningBalance, asOf, "", "Starting balances", lines);
        if (lines.Count == 0) { if (main is not null) await ledger.VoidAsync(main.Id, main.Version, TransactionType.OpeningBalance, user, input.OverrideReason); }
        else if (main is null) await ledger.PostAsync(whole, user, input.OverrideReason);
        else if (main.Date != asOf || !main.Lines.OrderBy(l => l.LineNumber).Select(l => (l.AccountId, l.Cents, l.Memo)).SequenceEqual(lines.Select(l => (l.AccountId, l.Cents, l.Memo ?? "")))) await ledger.UpdateAsync(main.Id, main.Version, whole, user, input.OverrideReason);
        return 0;
    });

    /// <summary>An invoice still unpaid when the new books began.  Its income counts in the new books once it's paid, on the cash basis.</summary>
    public Task<int> AddInvoiceAsync(StartingInvoiceInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var asOf = (await db.Company.Select(c => c.BooksBegin).SingleAsync()).AddDays(-1);
        if (input.Date > asOf) throw new LedgerException($"This is for invoices dated {asOf:MMMM d, yyyy}, or earlier.  Create later ones from the Invoices page.");
        if (input.Amount <= 0) throw new LedgerException("Enter what the customer still owes.");
        var id = await sales.CreateAsync(TransactionType.Invoice, new(input.CustomerId, input.Number, input.Date, input.DueDate, "", "", "", 0,
            [new(null, "Unpaid balance brought forward from earlier books", 1, input.Amount, input.AccountId, false)], 0, input.OverrideReason), user);
        // It went out long ago, so don't nag about sending it.
        await sales.MarkSentAsync(id, true, user);
        return id;
    });

    /// <summary>Only while nothing depends on it.</summary>
    public Task ChangeDateAsync(DateOnly booksBegin, string user) => ledger.InTransactionAsync(async () =>
    {
        if (booksBegin.Year is < 1980 or > 2100) throw new LedgerException("Check the date your books begin.");
        if (await db.ImportedEntries.AnyAsync()) throw new LedgerException("Take out what you imported from QuickBooks before changing the date your books begin.  You can import it again afterward.");
        if (await db.Transactions.AnyAsync(t => !t.IsVoid && t.Type == TransactionType.OpeningBalance)) throw new LedgerException("Clear your starting balances before changing the date your books begin.");
        var company = await db.Company.SingleAsync();
        db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = user, Action = "Changed", EntityType = "Company", Summary = $"Books begin changed from {company.BooksBegin:yyyy-MM-dd} to {booksBegin:yyyy-MM-dd}" });
        company.BooksBegin = booksBegin;
        return await db.SaveChangesAsync();
    });

    public static StartingKind KindOf(Account a) => a.Type switch
    {
        AccountType.Bank => StartingKind.Bank,
        AccountType.CreditCard => StartingKind.Card,
        AccountType.FixedAsset when ReportService.IsWriteOff(a) => StartingKind.WrittenOff,
        AccountType.AccountsPayable or AccountType.CurrentLiability or AccountType.LongTermLiability => StartingKind.Owed,
        AccountType.Equity when a.Role == SystemRole.RetainedEarnings => StartingKind.Kept,
        AccountType.Equity when a.TaxLine == TaxLine.Distributions || TakenOutWords().IsMatch(a.Name) => StartingKind.TakenOut,
        AccountType.Equity => StartingKind.PaidIn,
        AccountType.Income or AccountType.OtherIncome => StartingKind.Earned,
        AccountType.CostOfServices or AccountType.Expense or AccountType.OtherExpense => StartingKind.Spent,
        _ => StartingKind.Owned,
    };
    [GeneratedRegex(@"distribution|\bdraws?\b|drawings|dividend|withdrawal", RegexOptions.IgnoreCase)]
    private static partial Regex TakenOutWords();

    private Task<LedgerTransaction?> MainAsync() => db.Transactions.AsNoTracking().Include(t => t.Lines).SingleOrDefaultAsync(t => t.Type == TransactionType.OpeningBalance && !t.IsVoid && !db.StartingItems.Any(i => i.Id == t.Id) && !db.Company.Any(c => c.HistoryBalanceId == t.Id));
    private Task<int> RetainedAsync() => db.Accounts.Where(a => a.Role == SystemRole.RetainedEarnings).Select(a => a.Id).SingleAsync();
    private static int Sign(AccountType type) => AccountRules.IsDebitNormal(type) ? 1 : -1;

    /// <summary>Receivables come from the unpaid invoices, and undeposited checks are entered as items on their way to the bank.</summary>
    private static bool Allowed(Account a, bool midYear) => a.Type != AccountType.AccountsReceivable && a.Role is not (SystemRole.UndepositedFunds or SystemRole.OpeningBalanceEquity) && (midYear || !AccountRules.IsProfitAndLoss(a.Type));
}
