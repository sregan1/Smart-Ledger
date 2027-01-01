using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>The sign-in to the bank connection.  It's kept outside the books, so a backup never holds it.</summary>
public class BankLink
{
    public int Id { get; set; } = 1;
    public string? ProtectedUrl { get; set; }
    public DateTime ConnectedAt { get; set; }
    public DateTime? TriedAt { get; set; }
    public DateTime? CheckedAt { get; set; }
    /// <summary>Why the last try didn't work.  Empty when it did.</summary>
    public string Problem { get; set; } = "";
    /// <summary>What the connection itself had to say last time.</summary>
    public string Notice { get; set; } = "";
    /// <summary>It was turned off or refused, so trying again is no use until there's a new code.</summary>
    public bool NeedsNewCode { get; set; }
}

/// <summary>One account the bank connection offers, and which account of yours it goes to.</summary>
public class BankFeed
{
    public int Id { get; set; }
    /// <summary>The connection's own name for it.  See <see cref="FeedAccount"/>.</summary>
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Bank { get; set; } = "";
    public string Currency { get; set; } = "";
    /// <summary>Null when nothing is brought in from it.</summary>
    public int? AccountId { get; set; }
    public Account? Account { get; set; }
    /// <summary>Nothing before this day is brought in.</summary>
    public DateOnly? StartFrom { get; set; }
    /// <summary>Everything through this day has come in.  The next check starts a little before it.</summary>
    public DateOnly? SyncedThrough { get; set; }
    public long? BalanceCents { get; set; }
    public DateOnly? BalanceDate { get; set; }
    public string Problem { get; set; } = "";
    public DateOnly? ProblemSince { get; set; }
    /// <summary>It was in the latest answer.</summary>
    public bool IsOffered { get; set; } = true;
}

/// <summary>A bank line that also came from somewhere else, such as a file as well as the connection.  It's what keeps it from being brought in twice.</summary>
public class BankLineCopy
{
    public int Id { get; set; }
    public int LineId { get; set; }
    public BankLine Line { get; set; } = null!;
    /// <summary>Where the other copy came from.  Null is a file.</summary>
    public int? FeedId { get; set; }
    /// <summary>How that place tells its lines apart.</summary>
    public string Key { get; set; } = "";
}

/// <param name="Balance">With the sign the bank gives it: a card that owes money is below zero.</param>
public record BankFeedInfo(int Id, string Name, string Bank, bool IsUsable, int? AccountId, DateOnly? StartFrom, decimal? Balance, DateOnly? BalanceDate, string Problem);
/// <param name="StartFrom">Leave it out to carry on after the last line you already have.</param>
public record BankFeedUpdate(int? AccountId, DateOnly? StartFrom = null);

/// <summary>Brings in lines from the bank connection.  Like a file, it only adds lines to review.</summary>
public class BankFeedService(LedgerDb db, LedgerService ledger, BankService bank)
{
    /// <summary>Banks sometimes post late, so each check looks back this far.</summary>
    public const int Overlap = 10;
    /// <summary>The furthest back to ask for.</summary>
    public const int MostDays = 360;
    private const int StaleAfter = 6;

    public async Task<List<BankFeedInfo>> ListAsync()
    {
        var feeds = await db.BankFeeds.AsNoTracking().Include(f => f.Account).Where(f => f.IsOffered || f.AccountId != null).OrderBy(f => f.Bank).ThenBy(f => f.Name).ThenBy(f => f.Id).ToListAsync();
        return [.. feeds.Select(f => new BankFeedInfo(f.Id, f.Name, f.Bank, IsDollars(f), f.AccountId, f.StartFrom, IsDollars(f) && f.BalanceCents is { } b ? Money.FromCents(b) : null, f.BalanceDate, f.Problem))];
    }

    private static bool IsDollars(BankFeed f) => f.Currency.Equals("USD", StringComparison.OrdinalIgnoreCase);

    /// <summary>The day after the last line that's here, so the connection carries on from the last file.</summary>
    private async Task<DateOnly> NextDayAsync(int accountId, DateOnly begins, DateOnly today)
    {
        var last = await db.BankLines.Where(l => l.AccountId == accountId).MaxAsync(l => (DateOnly?)l.Date);
        return new[] { begins, today.AddDays(-MostDays), last?.AddDays(1) ?? begins }.Max();
    }

    public Task<int> SetAsync(int id, BankFeedUpdate input, DateOnly today, string user) => ledger.InTransactionAsync(async () =>
    {
        var feed = await db.BankFeeds.FindAsync(id) ?? throw new RecordNotFoundException("bank account");
        if (input.AccountId is not { } accountId)
        {
            if (feed.AccountId is not null) Log(user, $"{feed.Name} is no longer brought in from the bank connection");
            (feed.AccountId, feed.StartFrom, feed.SyncedThrough, feed.Problem, feed.ProblemSince) = (null, null, null, "", null);
            return await db.SaveChangesAsync();
        }
        var account = await db.Accounts.FindAsync(accountId);
        if (account is not { Type: AccountType.Bank or AccountType.CreditCard, IsActive: true }) throw new LedgerException("Choose one of your bank accounts or cards.");
        if (!IsDollars(feed)) throw new LedgerException($"{feed.Name} isn't in US dollars.  Smart Ledger works in US dollars only for now.");
        if (await db.BankFeeds.Where(f => f.Id != id && f.AccountId == accountId).Select(f => f.Name).FirstOrDefaultAsync() is { } other) throw new LedgerException($"{account.Name} already gets its activity from {other}.  Stop that one first.");
        var begins = await db.Company.Select(c => c.BooksBegin).SingleAsync();
        var start = input.StartFrom ?? await NextDayAsync(accountId, begins, today);
        if (start < begins) throw new LedgerException($"Start on or after {begins:MMM d, yyyy}, when your books begin.");
        if (start < today.AddDays(-MostDays)) throw new LedgerException("The connection goes back a year at most.  Start later, and import a file for anything older.");
        if (feed.AccountId == accountId && feed.StartFrom == start) return 0;
        // Going further back, or to another account, means looking at all of it again.  What's already here is skipped.
        if (feed.AccountId != accountId || start < feed.StartFrom) feed.SyncedThrough = null;
        (feed.AccountId, feed.StartFrom, feed.Problem, feed.ProblemSince) = (accountId, start, "", null);
        Log(user, $"{feed.Name} now comes into {account.Name}, from {start:MMM d, yyyy}");
        return await db.SaveChangesAsync();
    });

    /// <summary>Stops every account, and keeps the lines that have come in.</summary>
    public async Task StopAsync(string user)
    {
        foreach (var f in await db.BankFeeds.ToListAsync()) (f.AccountId, f.StartFrom, f.SyncedThrough, f.Problem, f.ProblemSince, f.IsOffered) = (null, null, null, "", null, false);
        Log(user, "The bank connection was removed");
        await db.SaveChangesAsync();
    }

    /// <summary>The day to ask from, or nothing when no account is in use.</summary>
    public async Task<DateOnly?> AskFromAsync(DateOnly today)
    {
        var feeds = await db.BankFeeds.Where(f => f.AccountId != null).Select(f => new { f.StartFrom, f.SyncedThrough }).ToListAsync();
        if (feeds.Count == 0) return null;
        var first = feeds.Min(f => f.SyncedThrough is { } through && through.AddDays(-Overlap) > f.StartFrom ? through.AddDays(-Overlap) : f.StartFrom!.Value);
        return first < today.AddDays(-MostDays) ? today.AddDays(-MostDays) : first > today ? today : first;
    }

    /// <summary>The same problem for every account in use, when the connection as a whole didn't work.</summary>
    public async Task FailAsync(string problem, DateOnly today)
    {
        foreach (var feed in await db.BankFeeds.Where(f => f.AccountId != null).ToListAsync()) SetProblem(feed, problem, today);
        await db.SaveChangesAsync();
    }

    private static void SetProblem(BankFeed feed, string problem, DateOnly today) => (feed.Problem, feed.ProblemSince) = (problem, problem == "" ? null : feed.ProblemSince ?? today);

    /// <summary>Remembers which accounts there are.  It brings in nothing.</summary>
    public async Task OfferAsync(FeedAnswer answer)
    {
        var feeds = await db.BankFeeds.ToListAsync();
        foreach (var feed in feeds) feed.IsOffered = false;
        foreach (var a in answer.Accounts)
        {
            var feed = feeds.SingleOrDefault(f => f.Key == a.Key) ?? db.BankFeeds.Add(new BankFeed { Key = a.Key }).Entity;
            (feed.Name, feed.Bank, feed.Currency, feed.IsOffered) = (a.Name, a.Bank, a.Currency, true);
            if (a.BalanceDate is not null) (feed.BalanceCents, feed.BalanceDate) = (a.BalanceCents, a.BalanceDate);
        }
        await db.SaveChangesAsync();
    }

    /// <summary>Adds what's new to Bank activity.</summary>
    /// <param name="answer">Everything since the day from <see cref="AskFromAsync"/>.</param>
    /// <returns>How many lines are new.</returns>
    public async Task<int> ApplyAsync(FeedAnswer answer, DateOnly today, string user)
    {
        await OfferAsync(answer);
        var added = 0;
        foreach (var id in await db.BankFeeds.Where(f => f.AccountId != null).OrderBy(f => f.Id).Select(f => f.Id).ToListAsync())
        {
            var (count, accountId) = await ledger.InTransactionAsync(async () => await ApplyAsync(await db.BankFeeds.SingleAsync(f => f.Id == id), answer, today, user));
            added += count;
            if (count > 0) await bank.SortNewAsync(user, accountId);
        }
        return added;
    }

    private async Task<(int Added, int AccountId)> ApplyAsync(BankFeed feed, FeedAnswer answer, DateOnly today, string user)
    {
        var accountId = feed.AccountId!.Value;
        if (answer.Accounts.SingleOrDefault(a => a.Key == feed.Key) is not { } a)
        {
            SetProblem(feed, $"{feed.Name} isn't in your bank connection any more.  Look at your account at SimpleFIN Bridge.", today);
            await db.SaveChangesAsync();
            return (0, accountId);
        }
        var (added, changed) = await bank.AddFromFeedAsync(feed, [.. a.Lines.Where(l => l.Date >= feed.StartFrom)], user);
        var problems = answer.Errors.Where(e => e.IsAbout(a)).Select(e => e.Text).Concat(a.Problems).ToList();
        // With a problem, something may be missing, so the next check covers the same days again.
        if (problems.Count == 0)
        {
            // The bank's own day is used, because what it sends can be days behind.
            var through = a.BalanceDate is { } day && day < today ? day : today;
            if (!(feed.SyncedThrough >= through)) feed.SyncedThrough = through;
            if (a.BalanceDate is { } last && last < today.AddDays(-StaleAfter)) problems.Add($"Nothing new has come from {(feed.Bank == "" ? feed.Name : feed.Bank)} since {last:MMM d}.  Sign in to SimpleFIN Bridge to see why.");
        }
        SetProblem(feed, string.Join("  ", problems.Concat(changed).Distinct().Take(5)), today);
        await db.SaveChangesAsync();
        return (added, accountId);
    }

    private void Log(string user, string summary) => db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = user, Action = "Changed", EntityType = "Bank", Summary = summary });
}

public partial class ReportService
{
    /// <summary>A bank connection with a problem for a day or more.  Trouble that clears up by itself isn't worth a mention.</summary>
    private async Task AddBankConnectionAsync(List<BookTask> tasks, DateOnly today)
    {
        var stopped = await db.BankFeeds.Where(f => f.AccountId != null && f.ProblemSince < today).OrderBy(f => f.Account!.Number).Select(f => f.Account!.Name).ToListAsync();
        if (stopped.Count > 0) tasks.Insert(tasks.TakeWhile(t => t.Kind < TaskKind.BankLines).Count(), new(TaskKind.BankStopped, stopped.Count, 0, stopped));
    }
}
