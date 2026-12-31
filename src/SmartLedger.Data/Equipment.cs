using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>Something the business owns that lasts more than a year.</summary>
public class Equipment
{
    public int Id { get; set; }
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "";
    public DateOnly BoughtOn { get; set; }
    public long CostCents { get; set; }
    /// <summary>The entry that put it in your books: an expense, or your starting balances.</summary>
    public int SourceId { get; set; }
    public LedgerTransaction Source { get; set; } = null!;
    public int AssetAccountId { get; set; }
    /// <summary>Where the part already written off is kept.</summary>
    public int WriteOffAccountId { get; set; }
    /// <summary>The cost account for each year's write-off.</summary>
    public int CostAccountId { get; set; }
    /// <summary>Years to spread it over.  Blank means your accountant gives the amounts.</summary>
    public int? LifeYears { get; set; }
    public long EndValueCents { get; set; }
    /// <summary>Written off before it was on this list.</summary>
    public long EarlierCents { get; set; }
    public string Notes { get; set; } = "";
    public int? DisposalId { get; set; }
    public LedgerTransaction? Disposal { get; set; }
    public long ProceedsCents { get; set; }
    public List<WriteOff> WriteOffs { get; set; } = [];

    public bool IsGone => Disposal is { IsVoid: false };
    public long WrittenOff => EarlierCents + WriteOffs.Where(w => !w.Transaction.IsVoid).Sum(w => w.Cents);
    public long Left => CostCents - WrittenOff;
}

/// <summary>One thing's share of a year's write-off entry.</summary>
public class WriteOff
{
    public int TransactionId { get; set; }
    public LedgerTransaction Transaction { get; set; } = null!;
    public int EquipmentId { get; set; }
    public Equipment Equipment { get; set; } = null!;
    public long Cents { get; set; }
}

public record EquipmentInput(string Name, DateOnly BoughtOn, decimal Cost, int SourceId, int AssetAccountId, int WriteOffAccountId, int CostAccountId, int? LifeYears, decimal EndValue, decimal Earlier, string Notes, int Version = 0);
/// <summary>Bought according to your books, and not on the list yet.</summary>
/// <param name="Earlier">Already written off by your old books, for things from your starting balances.</param>
public record UnlistedEquipment(int SourceId, TransactionType Type, DateOnly Date, string Name, int AssetAccountId, decimal Amount, decimal Earlier);
/// <summary>The list beside the Balance Sheet.</summary>
public record EquipmentTotals(decimal ListCost, decimal BooksCost, decimal ListWrittenOff, decimal BooksWrittenOff)
{
    public bool Agrees => ListCost == BooksCost && ListWrittenOff == BooksWrittenOff;
}
public record WriteOffRow(int EquipmentId, string Name, DateOnly BoughtOn, decimal Cost, decimal Left, decimal? Suggested, decimal Amount, bool IsLocked);
/// <param name="TransactionId">The entry, if it has been recorded.</param>
public record WriteOffYear(int Year, DateOnly End, bool IsOver, int? TransactionId, int Version, IReadOnlyList<WriteOffRow> Rows);
public record WriteOffAmount(int EquipmentId, decimal Amount);
public record WriteOffInput(IReadOnlyList<WriteOffAmount> Amounts, int Version = 0, string? OverrideReason = null);
/// <param name="GainAccountId">Blank uses, or adds, an account for gains and losses on equipment.</param>
public record DisposalInput(DateOnly Date, decimal Received, int? BankAccountId, int? GainAccountId, int Version = 0, string? OverrideReason = null);

public class EquipmentService(LedgerDb db, LedgerService ledger)
{
    public static IQueryable<Equipment> Query(LedgerDb db) => db.Equipment.AsSplitQuery().Include(e => e.Source).Include(e => e.Disposal).Include(e => e.WriteOffs).ThenInclude(w => w.Transaction);
    private async Task<Equipment> LoadAsync(int id) => await Query(db).SingleOrDefaultAsync(e => e.Id == id) ?? throw new RecordNotFoundException("item");

    /// <summary>Purchases in your books that aren't on the list.  Some can be for several things at once.</summary>
    public static async Task<List<UnlistedEquipment>> UnlistedAsync(LedgerDb db)
    {
        var accounts = (await db.Accounts.AsNoTracking().Where(a => a.Type == AccountType.FixedAsset).ToListAsync()).Where(a => !ReportService.IsWriteOff(a)).Select(a => a.Id).ToList();
        var bought = await db.Lines.Where(l => !l.Transaction.IsVoid && l.Transaction.Type != TransactionType.Disposal && accounts.Contains(l.AccountId))
            .GroupBy(l => new { l.TransactionId, l.AccountId }).Select(g => new { g.Key.TransactionId, g.Key.AccountId, Cents = g.Sum(l => l.Cents) }).Where(x => x.Cents > 0).ToListAsync();
        if (bought.Count == 0) return [];
        var listed = (await db.Equipment.Select(e => new { e.SourceId, e.AssetAccountId, e.CostCents }).ToListAsync()).GroupBy(e => (e.SourceId, e.AssetAccountId)).ToDictionary(g => g.Key, g => g.Sum(e => e.CostCents));
        var left = bought.Select(b => (b.TransactionId, b.AccountId, Cents: b.Cents - listed.GetValueOrDefault((b.TransactionId, b.AccountId)))).Where(b => b.Cents > 0).ToList();
        var ids = left.Select(l => l.TransactionId).Distinct().ToList();
        var entries = await db.Transactions.AsNoTracking().Include(t => t.Lines).Where(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id);
        var names = await EntryNames.ForAsync(db, ids);
        var totals = await TotalsAsync(db);
        var old = Math.Max(0, totals.BooksWrittenOff - totals.ListWrittenOff);
        return [.. left.Select(l =>
        {
            var t = entries[l.TransactionId];
            var line = t.Lines.First(x => x.AccountId == l.AccountId && x.Cents > 0);
            var isOld = t.Type == TransactionType.OpeningBalance;
            var name = isOld ? "From your starting balances" : line.Memo != "" ? line.Memo : EntryNames.Describe(names.GetValueOrDefault(t.Id), t.Memo);
            return new UnlistedEquipment(t.Id, t.Type, t.Date, name, l.AccountId, Money.FromCents(l.Cents), isOld ? old : 0);
        }).OrderBy(u => u.Date).ThenBy(u => u.SourceId)];
    }

    public static async Task<EquipmentTotals> TotalsAsync(LedgerDb db)
    {
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.Type == AccountType.FixedAsset).ToListAsync();
        var (written, things) = (accounts.Where(ReportService.IsWriteOff).Select(a => a.Id).ToList(), accounts.Where(a => !ReportService.IsWriteOff(a)).Select(a => a.Id).ToList());
        async Task<long> BalanceAsync(List<int> ids) => await db.Lines.Where(l => !l.Transaction.IsVoid && ids.Contains(l.AccountId)).SumAsync(l => l.Cents);
        var own = (await Query(db).AsNoTracking().ToListAsync()).Where(e => !e.IsGone).ToList();
        return new(Money.FromCents(own.Sum(e => e.CostCents)), Money.FromCents(await BalanceAsync(things)), Money.FromCents(own.Sum(e => e.WrittenOff)), Money.FromCents(-await BalanceAsync(written)));
    }

    public Task<int> SaveAsync(int? id, EquipmentInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var e = id is null ? new Equipment() : await LoadAsync(id.Value);
        if (id is not null && e.Version != input.Version) throw new StaleRecordException();
        var (cost, end, earlier) = (Money.ToCents(input.Cost), Money.ToCents(input.EndValue), Money.ToCents(input.Earlier));
        if (e.IsGone && (cost, earlier, input.AssetAccountId, input.WriteOffAccountId, input.SourceId) != (e.CostCents, e.EarlierCents, e.AssetAccountId, e.WriteOffAccountId, e.SourceId)) throw new LedgerException("It's been sold or removed, so its cost can't change.  Undo that first.");
        if (input.Name.Trim().Length is 0 or > 100) throw new LedgerException("Enter a name of up to 100 characters.");
        if (cost <= 0) throw new LedgerException("Enter what it cost.");
        if (end < 0 || end > cost) throw new LedgerException("What it's worth at the end has to be between zero and its cost.");
        if (earlier < 0 || earlier > cost) throw new LedgerException("What's already written off has to be between zero and its cost.");
        if (input.LifeYears is < 1 or > 50) throw new LedgerException("Spread it over 1 to 50 years.");
        if (input.BoughtOn < new DateOnly(1950, 1, 1) || input.BoughtOn > DateOnly.FromDateTime(DateTime.Today).AddYears(5)) throw new LedgerException("Check the date it was bought.");
        var types = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id);
        if (!types.TryGetValue(input.AssetAccountId, out var asset) || asset.Type != AccountType.FixedAsset || ReportService.IsWriteOff(asset)) throw new LedgerException("Choose the equipment account it's kept in.");
        if (!types.TryGetValue(input.WriteOffAccountId, out var writeOff) || !ReportService.IsWriteOff(writeOff)) throw new LedgerException("Choose an Accumulated Depreciation account for the part that's written off.");
        if (!types.TryGetValue(input.CostAccountId, out var expense) || AccountRules.ClassOf(expense.Type) != AccountClass.Expense) throw new LedgerException("Choose a cost account for each year's write-off, such as Depreciation.");
        if (e.WriteOffs.Any(w => !w.Transaction.IsVoid) && (input.WriteOffAccountId, input.CostAccountId) != (e.WriteOffAccountId, e.CostAccountId)) throw new LedgerException("Some of it has been written off here, so those accounts can't change.");
        if (e.WriteOffs.Where(w => !w.Transaction.IsVoid).Sum(w => w.Cents) + earlier > cost) throw new LedgerException("More than that cost has already been written off.");
        if (id is null || (cost, input.SourceId, input.AssetAccountId) != (e.CostCents, e.SourceId, e.AssetAccountId))
        {
            var bought = await db.Lines.Where(l => l.TransactionId == input.SourceId && l.AccountId == input.AssetAccountId && !l.Transaction.IsVoid && l.Transaction.Type != TransactionType.Disposal).SumAsync(l => l.Cents);
            if (bought <= 0) throw new LedgerException("Choose the purchase in your books that it came from.");
            var others = await db.Equipment.Where(x => x.Id != e.Id && x.SourceId == input.SourceId && x.AssetAccountId == input.AssetAccountId).SumAsync(x => x.CostCents);
            if (cost > bought - others) throw new LedgerException($"Your books show {Money.Format(bought - others)} left from that purchase, so it can't cost {Money.Format(cost)}.");
        }
        (e.Name, e.BoughtOn, e.CostCents, e.SourceId, e.AssetAccountId, e.WriteOffAccountId, e.CostAccountId, e.LifeYears, e.EndValueCents, e.EarlierCents, e.Notes) = (input.Name.Trim(), input.BoughtOn, cost, input.SourceId, input.AssetAccountId, input.WriteOffAccountId, input.CostAccountId, input.LifeYears, end, earlier, input.Notes.Trim());
        if (id is null) db.Equipment.Add(e); else e.Version++;
        await db.SaveChangesAsync();
        db.Note(user, id is null ? "Added" : "Changed", "Equipment", e.Id, $"{e.Name}, {Money.Format(cost)}");
        await db.SaveChangesAsync();
        return e.Id;
    });

    public Task DeleteAsync(int id, string user) => ledger.InTransactionAsync(async () =>
    {
        var e = await LoadAsync(id);
        if (e.WriteOffs.Any(w => !w.Transaction.IsVoid) || e.IsGone) throw new LedgerException("Part of it has been written off here, so it has to stay on the list.  If you no longer have it, choose Sold or gone.");
        db.RemoveRange(e.WriteOffs);
        db.Equipment.Remove(e);
        db.Note(user, "Deleted", "Equipment", id, e.Name);
        return await db.SaveChangesAsync();
    });

    private async Task<(DateOnly End, LedgerTransaction? Entry)> YearOfAsync(int year)
    {
        if (year is < 1980 or > 2199) throw new LedgerException("Choose a year.");
        var end = new DateOnly(year, await db.Company.Select(c => c.FiscalYearStartMonth).SingleAsync(), 1).AddYears(1).AddDays(-1);
        return (end, await db.Transactions.SingleOrDefaultAsync(t => t.Type == TransactionType.WriteOff && !t.IsVoid && t.Date == end));
    }

    /// <summary>A year's write-off: what was recorded, or what's suggested.</summary>
    public async Task<WriteOffYear> YearAsync(int year, DateOnly today)
    {
        var (end, entry) = await YearOfAsync(year);
        return new(year, end, end <= today, entry?.Id, entry?.Version ?? 0, Rows(await Query(db).AsNoTracking().OrderBy(e => e.BoughtOn).ThenBy(e => e.Id).ToListAsync(), end, entry?.Id));
    }

    internal static List<WriteOffRow> Rows(IEnumerable<Equipment> all, DateOnly end, int? entryId) => [.. all.Where(e => e.BoughtOn <= end).Select(e =>
    {
        var now = entryId is null ? 0 : e.WriteOffs.Where(w => w.TransactionId == entryId).Sum(w => w.Cents);
        var left = e.Left + now;
        long? suggested = e.IsGone ? 0 : e.LifeYears is { } life ? Math.Min(left, WriteOffs.Suggest(left - e.EndValueCents, e.BoughtOn, life, end)) : null;
        return (e, now, row: new WriteOffRow(e.Id, e.Name, e.BoughtOn, Money.FromCents(e.CostCents), Money.FromCents(left), suggested is null ? null : Money.FromCents(suggested.Value), Money.FromCents(entryId is null ? suggested ?? 0 : now), e.IsGone));
    }).Where(x => x.now > 0 || (!x.e.IsGone && x.row.Left > 0)).Select(x => x.row)];

    /// <summary>Records a year's write-off, or changes the one already there.</summary>
    public Task<int> SaveYearAsync(int year, WriteOffInput input, string user, DateOnly today) => ledger.InTransactionAsync(async () =>
    {
        var (end, entry) = await YearOfAsync(year);
        if (end > today) throw new LedgerException($"That year isn't over until {end:MMMM d, yyyy}.  Record its write-off after that.");
        if ((entry?.Version ?? 0) != input.Version) throw new StaleRecordException();
        var ids = input.Amounts.Select(a => a.EquipmentId).ToList();
        if (ids.Distinct().Count() != ids.Count) throw new LedgerException("Something is listed twice.  Reload the page and try again.");
        var all = await Query(db).ToDictionaryAsync(e => e.Id);
        var amounts = new List<(Equipment Item, long Cents)>();
        foreach (var a in input.Amounts)
        {
            if (!all.TryGetValue(a.EquipmentId, out var e)) throw new RecordNotFoundException("item");
            var (cents, before) = (Money.ToCents(a.Amount), entry is null ? 0 : e.WriteOffs.Where(w => w.TransactionId == entry.Id).Sum(w => w.Cents));
            if (cents < 0) throw new LedgerException($"Enter a positive amount for {e.Name}, or zero.");
            if (e.IsGone && cents != before) throw new LedgerException($"{e.Name} has been sold or removed, so what was written off can't change.  Undo that first.");
            if (cents > 0 && e.BoughtOn > end) throw new LedgerException($"{e.Name} was bought after that year.");
            if (cents > e.Left + before) throw new LedgerException($"Only {Money.Format(e.Left + before)} of {e.Name} is left to write off.");
            if (cents > 0) amounts.Add((e, cents));
        }
        if (entry is not null && all.Values.FirstOrDefault(e => e.IsGone && !ids.Contains(e.Id) && e.WriteOffs.Any(w => w.TransactionId == entry.Id)) is { } lost) throw new LedgerException($"{lost.Name} has been sold or removed, so what was written off can't change.  Undo that first.");
        if (amounts.Count == 0) throw new LedgerException("Enter an amount for at least one thing.");
        var draft = new EntryDraft(TransactionType.WriteOff, end, "", $"Depreciation for the year ended {end:MMMM d, yyyy}", Lines(amounts), IsAdjusting: true);
        var saved = entry is null ? await ledger.PostAsync(draft, user, input.OverrideReason) : await ledger.UpdateAsync(entry.Id, input.Version, draft, user, input.OverrideReason);
        db.WriteOffs.RemoveRange(await db.WriteOffs.Where(w => w.TransactionId == saved.Id).ToListAsync());
        await db.SaveChangesAsync();
        db.WriteOffs.AddRange(amounts.Select(a => new WriteOff { TransactionId = saved.Id, EquipmentId = a.Item.Id, Cents = a.Cents }));
        await db.SaveChangesAsync();
        return saved.Id;
    });

    public Task VoidYearAsync(int year, int version, string user, string? overrideReason) => ledger.InTransactionAsync(async () =>
    {
        var (_, entry) = await YearOfAsync(year);
        if (entry is null) throw new RecordNotFoundException("write-off");
        if ((await Query(db).AsNoTracking().ToListAsync()).FirstOrDefault(e => e.IsGone && e.WriteOffs.Any(w => w.TransactionId == entry.Id)) is { } gone) throw new LedgerException($"{gone.Name} has been sold or removed since, so this can't be voided.  Undo that first.");
        await ledger.VoidAsync(entry.Id, version, TransactionType.WriteOff, user, overrideReason);
        return 0;
    });

    internal static List<PostingLine> Lines(IReadOnlyList<(Equipment Item, long Cents)> amounts) =>
    [
        .. amounts.GroupBy(a => a.Item.CostAccountId).Select(g => new PostingLine(g.Key, g.Sum(a => a.Cents), "This year's write-off")),
        .. amounts.Select(a => new PostingLine(a.Item.WriteOffAccountId, -a.Cents, a.Item.Name)),
    ];

    internal static List<PostingLine> DisposalLines(Equipment e, int? bank, int gain)
    {
        var profit = e.ProceedsCents - e.Left;
        return [.. new (int? Account, long Cents, string Memo)[] { (bank, e.ProceedsCents, "Received"), (e.WriteOffAccountId, e.WrittenOff, "Already written off"), (e.AssetAccountId, -e.CostCents, "Original cost"), (gain, -profit, profit >= 0 ? "Gain" : "Loss") }
            .Where(l => l.Cents != 0).Select(l => new PostingLine(l.Account!.Value, l.Cents, l.Memo))];
    }

    private async Task<EntryDraft> PrepareAsync(Equipment e, DisposalInput input, bool addAccount)
    {
        if (e.IsGone) throw new LedgerException("It's already been sold or removed.");
        if (e.Version != input.Version) throw new StaleRecordException();
        e.ProceedsCents = Money.ToCents(input.Received);
        if (e.ProceedsCents < 0) throw new LedgerException("Enter what you received, or zero if you got nothing.");
        if (input.Date < e.BoughtOn || input.Date < e.Source.Date) throw new LedgerException("That's before it was bought.");
        if (e.WriteOffs.Where(w => !w.Transaction.IsVoid).Select(w => (DateOnly?)w.Transaction.Date).Max() is { } last && input.Date <= last) throw new LedgerException($"It's written off through {last:MMMM d, yyyy}.  Take it out of that year first, or use a later date.");
        if (e.ProceedsCents > 0 && await db.Accounts.Where(a => a.Id == input.BankAccountId).Select(a => (AccountType?)a.Type).SingleOrDefaultAsync() != AccountType.Bank) throw new LedgerException("Choose the bank account the money went to.");
        var accounts = await db.Accounts.OrderBy(a => a.Number).ToListAsync();
        var gain = input.GainAccountId is { } chosen ? accounts.SingleOrDefault(a => a.Id == chosen) : accounts.FirstOrDefault(a => a.TaxLine == TaxLine.EquipmentSales && a.IsActive);
        if (input.GainAccountId is not null && (gain is null || !AccountRules.IsProfitAndLoss(gain.Type))) throw new LedgerException("Choose an income or cost account for the gain or loss.");
        var template = ChartOfAccounts.SCorporationServices.Single(t => t.Tax == TaxLine.EquipmentSales);
        gain ??= accounts.FirstOrDefault(a => a.Name.Equals(template.Name, StringComparison.OrdinalIgnoreCase) && a.IsActive && AccountRules.IsProfitAndLoss(a.Type));
        if (gain is null)
        {
            gain = new Account { Number = accounts.Any(a => a.Number == template.Number) ? "" : template.Number, Name = accounts.Any(a => a.Name.Equals(template.Name, StringComparison.OrdinalIgnoreCase)) ? $"{template.Name} (new)" : template.Name, Type = template.Type, Description = template.Description, TaxLine = template.Tax };
            if (addAccount) { db.Accounts.Add(gain); await db.SaveChangesAsync(); }
            else gain = null;
        }
        // Before it's saved, any account will do to show the amount.
        return new(TransactionType.Disposal, input.Date, "", $"{(e.ProceedsCents > 0 ? "Sold" : "Removed")}: {e.Name}", DisposalLines(e, input.BankAccountId, gain?.Id ?? 0));
    }

    /// <summary>What selling it would do, in plain numbers.</summary>
    public async Task<(decimal Left, decimal Gain)> PreviewDisposalAsync(int id, DisposalInput input)
    {
        var e = await Query(db).AsNoTracking().SingleOrDefaultAsync(e => e.Id == id) ?? throw new RecordNotFoundException("item");
        await PrepareAsync(e, input, false);
        return (Money.FromCents(e.Left), Money.FromCents(e.ProceedsCents - e.Left));
    }

    public Task DisposeAsync(int id, DisposalInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var e = await LoadAsync(id);
        e.DisposalId = (await ledger.PostAsync(await PrepareAsync(e, input, true), user, input.OverrideReason)).Id;
        e.Version++;
        return await db.SaveChangesAsync();
    });

    public Task UndoDisposalAsync(int id, int version, string user, string? overrideReason) => ledger.InTransactionAsync(async () =>
    {
        var e = await LoadAsync(id);
        if (e.Version != version) throw new StaleRecordException();
        if (!e.IsGone) throw new LedgerException("It hasn't been sold or removed.");
        await ledger.VoidAsync(e.Disposal!.Id, e.Disposal.Version, TransactionType.Disposal, user, overrideReason);
        (e.DisposalId, e.Disposal, e.ProceedsCents) = (null, null, 0);
        e.Version++;
        return await db.SaveChangesAsync();
    });
}

public partial class ReportService
{
    private async Task<List<BookTask>> EquipmentTasksAsync(DateOnly from, DateOnly to, bool isHome)
    {
        var items = await EquipmentService.Query(db).AsNoTracking().ToListAsync();
        // Someone who doesn't keep a list hears about it only for the month or year of a purchase.
        var unlisted = (await EquipmentService.UnlistedAsync(db)).Where(u => u.Date <= to && (items.Count > 0 || (!isHome && u.Type != TransactionType.OpeningBalance && u.Date >= from))).ToList();
        List<BookTask> tasks = [];
        if (unlisted.Count > 0 || (!isHome && items.Count > 0)) tasks.Add(new(TaskKind.Equipment, unlisted.Count, unlisted.Sum(u => u.Amount), [.. unlisted.Select(u => u.Name)]));

        var company = await db.Company.AsNoTracking().Select(c => new { c.FiscalYearStartMonth, c.BooksBegin }).SingleAsync();
        var end = FiscalYearStart(to.AddDays(1), company.FiscalYearStartMonth).AddDays(-1);
        if (items.Count == 0 || end < company.BooksBegin || (isHome ? to > end.AddMonths(9) : to != end)) return tasks;
        var isDone = await db.Transactions.AnyAsync(t => t.Type == TransactionType.WriteOff && !t.IsVoid && t.Date == end);
        // Something with no life set waits for the accountant's amount.
        var rows = isDone ? [] : EquipmentService.Rows(items, end, null).Where(r => r.Suggested is null or > 0).ToList();
        if (rows.Count > 0 || !isHome) tasks.Add(new(TaskKind.WriteOff, rows.Count, rows.Sum(r => r.Suggested ?? 0), [end.Year.ToString(English), .. rows.Select(r => r.Name)]));
        return tasks;
    }

    private async Task<int> BadEquipmentAsync()
    {
        var items = await EquipmentService.Query(db).AsNoTracking().ToListAsync();
        var entries = await db.Transactions.AsNoTracking().Include(t => t.Lines).Where(t => !t.IsVoid && (t.Type == TransactionType.WriteOff || t.Type == TransactionType.Disposal)).ToListAsync();
        static List<(int, long)> Sums(IEnumerable<(int AccountId, long Cents)> lines) => [.. lines.GroupBy(l => l.AccountId).Select(g => (g.Key, g.Sum(l => l.Cents))).Where(x => x.Item2 != 0).Order()];
        var bad = 0;
        foreach (var t in entries)
        {
            var actual = Sums(t.Lines.Select(l => (l.AccountId, l.Cents)));
            if (t.Type == TransactionType.WriteOff)
            {
                var shares = items.SelectMany(e => e.WriteOffs.Where(w => w.TransactionId == t.Id).Select(w => (e, w.Cents))).ToList();
                if (!Sums(EquipmentService.Lines(shares).Select(l => (l.AccountId, l.Cents))).SequenceEqual(actual)) bad++;
            }
            else if (items.SingleOrDefault(e => e.DisposalId == t.Id) is not { } e || t.Lines.Where(l => l.AccountId == e.AssetAccountId).Sum(l => l.Cents) != -e.CostCents || t.Lines.Where(l => l.AccountId == e.WriteOffAccountId).Sum(l => l.Cents) != e.WrittenOff) bad++;
        }
        return bad;
    }
}
