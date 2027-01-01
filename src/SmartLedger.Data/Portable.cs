using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>Portable files opened lately.  They're kept in memory only, never in the books or on the disk, and forgotten after two hours.</summary>
public class OldCompanyStore(TimeProvider? clock = null)
{
    public record Opened(string FileName, OldCompany Company, DateTimeOffset At);

    private const int Most = 3;
    private static readonly TimeSpan Keep = TimeSpan.FromHours(2);
    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, Opened> files = [];

    public string Add(string name, OldCompany company)
    {
        Forget();
        foreach (var old in files.OrderByDescending(f => f.Value.At).Skip(Most - 1).ToList()) files.TryRemove(old.Key, out _);
        var id = Guid.NewGuid().ToString("N");
        files[id] = new(name, company, clock.GetUtcNow());
        return id;
    }

    public Opened Get(string id)
    {
        Forget();
        if (!files.TryGetValue(id, out var file)) throw new LedgerException("That file isn't open any more.  Choose it again.");
        return files[id] = file with { At = clock.GetUtcNow() };
    }

    private void Forget() { foreach (var f in files.Where(f => f.Value.At < clock.GetUtcNow() - Keep).ToList()) files.TryRemove(f.Key, out _); }
}

/// <summary>Adds customers, vendors, and services from the old books.</summary>
internal class OldLists(LedgerDb db)
{
    private Dictionary<string, PaymentTerm>? terms;

    public static OldPerson OnlyName(string name) => new(name, "", "", "", "", "", "", null, false, false);
    private static string Short(string text, int max) => text.Length <= max ? text : text[..max];

    public async Task AddCustomerAsync(OldPerson p)
    {
        terms ??= (await db.Terms.ToListAsync()).GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        PaymentTerm? term = null;
        if (p.Terms != "" && !terms.TryGetValue(p.Terms, out term) && p.DueDays is { } days) db.Terms.Add(term = terms[p.Terms] = new PaymentTerm { Name = Short(p.Terms, 100), DueDays = days });
        db.Customers.Add(new Customer { Name = p.Name, CompanyName = Short(p.Company, 200), ContactName = Short(p.Contact, 200), Email = Short(p.Email, 200), Phone = Short(p.Phone, 50), BillingAddress = Short(p.Address, 1000), Term = term, IsActive = !p.IsHidden });
    }

    public void AddVendor(OldPerson p) => db.Vendors.Add(new Vendor { Name = p.Name, Email = Short(p.Email, 200), Phone = Short(p.Phone, 50), Address = Short(p.Address, 1000), Is1099 = p.Is1099, IsActive = !p.IsHidden });
}

/// <param name="New">Names that aren't here yet.</param>
/// <param name="Same">How many are here already.</param>
/// <param name="Inactive">How many were left out because QuickBooks has them as inactive.</param>
public record PortableList(ImportKind Kind, IReadOnlyList<string> New, int Same, int Inactive);
public record PortableConcernLine(DateOnly? Date, string Type, string Number, string Name, decimal Amount);
public record PortableConcern(string Title, string Why, string Fix, int Count, decimal Amount, IReadOnlyList<PortableConcernLine> Lines);
/// <param name="Later">How many are dated after the last day of the old books.</param>
/// <param name="Checks">What was compared with QuickBooks Online's own reports.  Empty for a portable file, which has its own balances to match.</param>
public record PortableInfo(string Id, string FileName, int Transactions, DateOnly From, DateOnly To, int Accounts, DateOnly AsOf, int Later, IReadOnlyList<PortableList> Lists, IReadOnlyList<PortableConcern> Concerns, IReadOnlyList<string> Checks);
public record PortableListsInput(IReadOnlyList<ImportKind> Kinds);

/// <param name="NewType">Set to add a new account with this name.</param>
/// <param name="Leave">Leave it out.  Retained Earnings takes up the difference.</param>
public record PortableBalanceChoice(string Name, int? AccountId = null, AccountType? NewType = null, bool Leave = false);
/// <param name="Amount">As a balance sheet shows it.</param>
public record PortableBalance(string Name, AccountType Type, decimal Amount, PortableBalanceChoice Choice);
public record PortableBalancesInput(IReadOnlyList<PortableBalanceChoice> Choices, bool Apply = false);
/// <param name="Notes">What was worked out or left out, and why.</param>
/// <param name="Fill">Ready to check on the Starting balances page.  Empty until applied, and nothing is saved by it.</param>
public record PortableBalances(DateOnly AsOf, IReadOnlyList<PortableBalance> Accounts, decimal RetainedEarnings, IReadOnlyList<string> Notes, StartingInput? Fill);

/// <summary>Everything a portable file can give besides its history: lists, starting balances, and a list of likely mistakes.</summary>
public class PortableService(LedgerDb db, LedgerService ledger, OldCompanyStore files)
{
    private Task<DateOnly> BeginsAsync() => db.Company.Select(c => c.BooksBegin).SingleAsync();

    public Task<PortableInfo> OpenAsync(string name, byte[] data) => OpenAsync(name, OldCompany.Read(data));
    public Task<PortableInfo> OpenAsync(string name, OldCompany company) => InfoAsync(files.Add(name.Trim() is { Length: > 200 } n ? n[..200] : name.Trim(), company));

    public async Task<PortableInfo> InfoAsync(string id)
    {
        var (file, asOf) = (files.Get(id), (await BeginsAsync()).AddDays(-1));
        var c = file.Company;
        return new(id, file.FileName, c.Entries.Count, c.Entries[0].Date, c.Entries[^1].Date, c.Accounts.Count, asOf, c.Entries.Count(e => e.Date > asOf),
            [await ListAsync(ImportKind.Customers, c), await ListAsync(ImportKind.Vendors, c), await ListAsync(ImportKind.Services, c)],
            [.. OldConcerns.Find(c, asOf).Select(x => new PortableConcern(x.Title, x.Why, x.Fix, x.Count, Money.FromCents(x.Cents), [.. x.Lines.Select(l => new PortableConcernLine(l.Date, l.Type, l.Number, l.Name, Money.FromCents(l.Cents)))]))], c.Checks ?? []);
    }

    private async Task<PortableList> ListAsync(ImportKind kind, OldCompany c)
    {
        var have = (await (kind switch { ImportKind.Customers => db.Customers.Select(x => x.Name), ImportKind.Vendors => db.Vendors.Select(x => x.Name), _ => db.Services.Select(x => x.Name) }).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Jobs are kept with their customer.
        var all = kind switch { ImportKind.Customers => c.Customers.Where(p => !p.Name.Contains(':')).Select(p => (p.Name, p.IsHidden)), ImportKind.Vendors => c.Vendors.Select(p => (p.Name, p.IsHidden)), _ => c.Services.Select(s => (s.Name, s.IsHidden)) };
        var usable = all.Where(p => p.Name is { Length: > 0 and <= 200 }).DistinctBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return new(kind, [.. usable.Where(p => !p.IsHidden && !have.Contains(p.Name)).Select(p => p.Name)], usable.Count(p => have.Contains(p.Name)), usable.Count(p => p.IsHidden && !have.Contains(p.Name)));
    }

    public Task AddListsAsync(string id, PortableListsInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var (c, lists) = (files.Get(id).Company, new OldLists(db));
        foreach (var kind in input.Kinds.Distinct())
        {
            var names = (await ListAsync(kind, c)).New.ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (names.Count == 0) continue;
            if (kind == ImportKind.Customers) foreach (var p in c.Customers.Where(p => names.Remove(p.Name))) await lists.AddCustomerAsync(p);
            else if (kind == ImportKind.Vendors) foreach (var p in c.Vendors.Where(p => names.Remove(p.Name))) lists.AddVendor(p);
            else
            {
                var types = c.Accounts.ToDictionary(a => a.Name);
                var income = await db.Accounts.Where(a => a.IsActive && (a.Type == AccountType.Income || a.Type == AccountType.OtherIncome)).OrderBy(a => a.Number).ToListAsync();
                foreach (var s in c.Services.Where(s => names.Remove(s.Name)))
                {
                    var (old, title) = (types[s.Account], s.Account.Split(':')[^1]);
                    var account = income.FirstOrDefault(a => string.Equals(a.Name, title, StringComparison.OrdinalIgnoreCase));
                    if (account is null && AccountRules.ClassOf(old.Type) == AccountClass.Income) income.Add(account = await QuickBooksService.AddAccountAsync(db, title, s.Account, old.Number, AccountType.Income, user));
                    // One that posted to a cost can't be an income account here.
                    account ??= income.FirstOrDefault(a => a.Name == "Reimbursed Expense Income") ?? income.FirstOrDefault(a => a.Type == AccountType.Income) ?? throw new LedgerException("Add an income account before bringing in services.");
                    db.Services.Add(new Service { Name = s.Name, Description = s.Description, RateE4 = s.Rate is >= 0 and <= 1_000_000 ? Money.ToE4(s.Rate) : 0, IncomeAccountId = account.Id });
                }
            }
            db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = user, Action = "Imported", EntityType = kind.ToString(), Summary = $"Imported from {files.Get(id).FileName}: {kind.ToString().ToLowerInvariant()}" });
        }
        return await db.SaveChangesAsync();
    });

    /// <summary>
    /// Works out the balance sheet on the last day of the old books, on the cash basis.  What customers owe, and unpaid
    /// bills, aren't part of a cash-basis balance sheet, and everything that isn't an account of its own is what earlier
    /// years left behind, so Retained Earnings is whatever makes both sides match.
    /// </summary>
    public Task<PortableBalances> BalancesAsync(string id, PortableBalancesInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var c = files.Get(id).Company;
        var company = await db.Company.AsNoTracking().Select(x => new { x.BooksBegin, x.FiscalYearStartMonth }).SingleAsync();
        var asOf = company.BooksBegin.AddDays(-1);
        if (ReportService.FiscalYearStart(company.BooksBegin, company.FiscalYearStartMonth) != company.BooksBegin)
            throw new LedgerException("Your books begin partway through a year, so the balances also need this year's income and costs so far.  Type them from the QuickBooks reports, on the Starting balances page.");
        if (c.Entries[^1].Date < asOf.AddMonths(-3)) throw new LedgerException($"This file stops on {c.Entries[^1].Date:MMMM d, yyyy}, but your old books run through {asOf:MMMM d, yyyy}.  {(c.Checks is null ? "Make a new portable file" : "Export from QuickBooks Online again")} once the year is finished.");

        var ends = c.Entries.Where(e => e.Date <= asOf).SelectMany(e => e.Lines).GroupBy(l => l.Account).ToDictionary(g => g.Key, g => g.Sum(l => l.Cents));
        long End(OldAccount a) => ends.GetValueOrDefault(a.Name);
        var notes = new List<string>();
        var all = await db.Accounts.AsNoTracking().ToListAsync();
        var chosen = input.Choices.GroupBy(x => x.Name).ToDictionary(g => g.Key, g => g.Last());
        static bool Usable(Account a) => a.IsActive && a.Type is not (AccountType.AccountsReceivable or AccountType.AccountsPayable) && !AccountRules.IsProfitAndLoss(a.Type) && a.Role is not (SystemRole.UndepositedFunds or SystemRole.OpeningBalanceEquity or SystemRole.RetainedEarnings);
        bool IsValid(PortableBalanceChoice x) => x.Leave || (x.NewType is { } t ? t is not (AccountType.AccountsReceivable or AccountType.AccountsPayable) && !AccountRules.IsProfitAndLoss(t) : all.Any(a => a.Id == x.AccountId && Usable(a)));

        var rows = new List<(OldAccount Old, PortableBalanceChoice Choice)>();
        foreach (var a in c.Accounts.Where(a => End(a) != 0 && !AccountRules.IsProfitAndLoss(a.Type) && a.Type is not (AccountType.AccountsReceivable or AccountType.AccountsPayable)
            && a.Role is not (SystemRole.RetainedEarnings or SystemRole.OpeningBalanceEquity or SystemRole.UndepositedFunds)))
        {
            var title = a.Name.Split(':')[^1];
            var same = all.FirstOrDefault(x => Usable(x) && string.Equals(x.Name, title, StringComparison.OrdinalIgnoreCase) && AccountRules.ClassOf(x.Type) == AccountRules.ClassOf(a.Type));
            var choice = chosen.GetValueOrDefault(a.Name) is { } pick && IsValid(pick) ? pick : same is not null ? new(a.Name, same.Id) : new(a.Name, NewType: a.Type);
            rows.Add((a, choice));
        }

        // Receivables, payables, and the accounts that only QuickBooks uses.
        long Of(Func<OldAccount, bool> which) => c.Accounts.Where(which).Sum(End);
        if (Of(a => a.Type == AccountType.AccountsReceivable) is not 0 and var owed) notes.Add(owed < 0 ? $"QuickBooks shows that customers paid {Money.Format(-owed)} more than they were billed, usually because payments were entered twice.  That isn't on a cash-basis balance sheet, so it's left out." : $"Customers owed you {Money.Format(owed)}.  That isn't on a cash-basis balance sheet.  Those invoices come in with your history, or you can type them on the next page.");
        if (Of(a => a.Type == AccountType.AccountsPayable) is not 0 and var bills) notes.Add($"You owed {Money.Format(-bills)} on unpaid bills.  That isn't on a cash-basis balance sheet.  Enter each bill under Bills, so you can pay it here.");
        if (Of(a => a.Role == SystemRole.OpeningBalanceEquity) is not 0 and var opening) notes.Add($"Opening Balance Equity was {Money.Format(-opening)}.  It's now part of Retained Earnings.");

        // Money received but not yet in the bank goes with the account it was on its way to.
        // That's the one customer payments usually went to, not one that only earns interest.
        var funnel = c.Accounts.Where(a => a.Role == SystemRole.UndepositedFunds).Select(a => a.Name).ToHashSet();
        var bank = c.Entries.Where(e => OldBooks.TypeOf(e.Type) == "deposit").Select(e => (e.Lines[0].Account, FromDrawer: e.Lines.Any(l => funnel.Contains(l.Account)))).Where(d => rows.Any(r => r.Old.Name == d.Account && r.Old.Type == AccountType.Bank && !r.Choice.Leave))
            .GroupBy(d => d.Account).OrderByDescending(g => g.Count(d => d.FromDrawer)).ThenByDescending(g => g.Count()).FirstOrDefault()?.Key;
        var drawer = OldConcerns.Undeposited(c, asOf);
        var recent = bank is null ? [] : drawer.Where(u => u.Entry.Date >= asOf.AddDays(-OldConcerns.LateDays)).ToList();
        var funds = Of(a => a.Role == SystemRole.UndepositedFunds);
        if (recent.Count > 0) notes.Add($"{Money.Format(recent.Sum(u => u.Cents))} was on its way to the bank.  It's added to {bank}, and each payment is listed as not cleared yet.");
        if (funds - recent.Sum(u => u.Cents) is not 0 and var stale) notes.Add($"Undeposited Funds had {Money.Format(stale)} more that looks old or mistaken, so it's left out, and Retained Earnings is {(stale > 0 ? "lower" : "higher")} by that much.  See the likely mistakes above.");
        // Waiting too long is more likely a mistake than a check still to be cashed.
        var waiting = OldConcerns.Waiting(c, asOf).Where(w => w.Entry.Date >= asOf.AddDays(-OldConcerns.LateDays) && rows.Any(r => r.Old.Name == w.Line.Account && !r.Choice.Leave)).ToList();
        if (waiting.Count > 0) notes.Add($"{waiting.Count} recent {(waiting.Count == 1 ? "transaction hadn't" : "transactions hadn't")} been reconciled, so {(waiting.Count == 1 ? "it's" : "they're")} listed as not cleared yet.  Remove any that are on your last bank statement.");

        if (c.Checks is not null) notes.Add("QuickBooks Online doesn't export which checks and deposits your bank hadn't seen yet.  Add any to the list of uncleared items, so your first reconciliation matches.");

        var left = -(rows.Where(r => !r.Choice.Leave).Sum(r => End(r.Old)) + recent.Sum(u => u.Cents));
        StartingInput? fill = null;
        if (input.Apply)
        {
            var went = new Dictionary<string, Account>();
            foreach (var (old, choice) in rows.Where(r => !r.Choice.Leave))
                went[old.Name] = choice.AccountId is { } known ? all.Single(a => a.Id == known) : await QuickBooksService.AddAccountAsync(db, old.Name.Split(':')[^1], old.Name, old.Number, choice.NewType!.Value, user);
            await db.SaveChangesAsync();
            var retained = await db.Accounts.AsNoTracking().SingleAsync(a => a.Role == SystemRole.RetainedEarnings);
            var totals = went.GroupBy(w => w.Value.Id).ToDictionary(g => g.Key, g => (g.First().Value.Type, Cents: g.Sum(w => ends[w.Key])));
            if (bank is not null && recent.Count > 0) totals[went[bank].Id] = (went[bank].Type, totals[went[bank].Id].Cents + recent.Sum(u => u.Cents));
            totals[retained.Id] = (retained.Type, left);
            fill = new([.. totals.Where(t => t.Value.Cents != 0).Select(t => new StartingBalance(t.Key, Money.FromCents(AccountRules.IsDebitNormal(t.Value.Type) ? t.Value.Cents : -t.Value.Cents)))], 0,
                [.. recent.Select(u => Item(went[bank!], u.Entry, u.Cents)).Concat(waiting.Select(w => Item(went[w.Line.Account], w.Entry, w.Line.Cents))).OrderBy(i => i.Date)]);
        }
        return new PortableBalances(asOf, [.. rows.Select(r => new PortableBalance(r.Old.Name, r.Old.Type, Money.FromCents(AccountRules.IsDebitNormal(r.Old.Type) ? End(r.Old) : -End(r.Old)), r.Choice))], Money.FromCents(-left), notes, fill);

        static StartingItemInfo Item(Account account, OldEntry e, long cents)
        {
            var what = e.Name != "" ? e.Name : e.Memo != "" ? e.Memo : e.Type;
            return new(null, account.Id, e.Date, e.Number.Length <= 40 ? e.Number : e.Number[..40], what.Length <= 200 ? what : what[..200], Money.FromCents(cents));
        }
    });
}
