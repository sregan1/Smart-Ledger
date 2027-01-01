using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>Something your accountant asked in the file they sent back.</summary>
public class AccountantQuestion
{
    public int Id { get; set; }
    public DateOnly YearEnd { get; set; }
    public string Text { get; set; } = "";
    /// <summary>Goes back to them in the next file.</summary>
    public string Answer { get; set; } = "";
    public DateTime AskedAt { get; set; }
}

/// <param name="Row">Where it is in the file, so you can find it.</param>
/// <param name="Date">Null when it's blank or can't be read.  <paramref name="DateText"/> says which.</param>
public record ChangeRow(int Row, string Entry, DateOnly? Date, string DateText, string Account, string Debit, string Credit, string Why);
/// <param name="Balances">What each account came to when the file was made, leaving out adjusting entries.</param>
public record ChangeFile(DateOnly YearEnd, string Company, DateTime MadeAt, IReadOnlyDictionary<int, long> Balances, IReadOnlyList<ChangeRow> Rows, IReadOnlyList<string> Questions);

public enum ChangeState { Ready, Added, Problem }
public record ChangeLine(int AccountId, decimal Debit, decimal Credit, string Memo);
/// <param name="Problem">Why it can't be added as it is.  Empty when it can.</param>
/// <param name="IsLocked">It falls in a period you've locked, so a reason is kept in History.</param>
public record AccountantChange(string Name, ChangeState State, DateOnly Date, string Memo, IReadOnlyList<ChangeLine> Lines, IReadOnlyList<EffectLine> Effect, string Problem, bool IsLocked);
public record BalanceChange(string Account, decimal Then, decimal Now);
/// <param name="OtherCompany">The name in the file, when it isn't yours.</param>
/// <param name="Since">Accounts that have changed since the file was made, so the accountant may have worked from old numbers.</param>
public record AccountantChanges(DateOnly YearEnd, DateTime MadeAt, string OtherCompany, IReadOnlyList<BalanceChange> Since, IReadOnlyList<AccountantChange> Entries, int NewQuestions);
public record AccountantQuestionInfo(int Id, DateOnly YearEnd, string Text, string Answer);
public record AnswerInput(string Answer);

/// <summary>Reads the changes an accountant sends back.  It adds nothing to the books: each entry is added only when you say so, as an ordinary journal entry.</summary>
public partial class AccountantService(LedgerDb db, LedgerService ledger)
{
    public const int MaxEntries = 300;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
    private static string Plain(string text) => Spaces().Replace(text, " ").Trim();

    /// <summary>Adjusting entries are left out, so adding the accountant's own changes never looks like the books moved under them.</summary>
    public Task<Dictionary<int, long>> BalancesAsync(DateOnly yearEnd) =>
        db.Lines.Where(l => !l.Transaction.IsVoid && !l.Transaction.IsAdjusting && l.Transaction.Date <= yearEnd).GroupBy(l => l.AccountId).Select(g => new { g.Key, Cents = g.Sum(l => l.Cents) }).Where(g => g.Cents != 0).ToDictionaryAsync(g => g.Key, g => g.Cents);

    /// <summary>The accounts an accountant can use in an entry.  What customers owe, and checks on hand, change only through their own pages.</summary>
    public Task<List<Account>> AccountsAsync() => db.Accounts.AsNoTracking()
        .Where(a => a.IsActive && a.Type != AccountType.AccountsReceivable && a.Role != SystemRole.UndepositedFunds).OrderBy(a => a.Number == "").ThenBy(a => a.Number).ThenBy(a => a.Name).ToListAsync();

    public async Task<List<AccountantQuestionInfo>> QuestionsAsync(DateOnly? yearEnd = null) =>
        await db.AccountantQuestions.AsNoTracking().Where(q => yearEnd == null || q.YearEnd == yearEnd).OrderByDescending(q => q.YearEnd).ThenBy(q => q.Id).Select(q => new AccountantQuestionInfo(q.Id, q.YearEnd, q.Text, q.Answer)).ToListAsync();

    public async Task AnswerAsync(int id, string answer, string user)
    {
        answer = answer.Trim();
        if (answer.Length > 2000) throw new LedgerException("Keep the answer to 2,000 characters or fewer.");
        var question = await db.AccountantQuestions.FindAsync(id) ?? throw new RecordNotFoundException("question");
        question.Answer = answer;
        db.Note(user, answer == "" ? "Cleared" : "Answered", "Accountant", id, $"Question from your accountant: {question.Text}");
        await db.SaveChangesAsync();
    }

    /// <summary>Works out what each change would do, and keeps any new questions.</summary>
    public async Task<AccountantChanges> ReadAsync(ChangeFile file, string user)
    {
        var company = await db.Company.AsNoTracking().SingleAsync();
        var start = file.YearEnd.AddDays(1).AddYears(-1);
        if (file.YearEnd.AddDays(1).Month != company.FiscalYearStartMonth) throw new LedgerException($"This file is for a year ending {file.YearEnd:MMMM d, yyyy}, which isn't how your fiscal year ends.");
        var names = await db.Accounts.AsNoTracking().Select(a => new { a.Id, a.Name, a.Number }).ToListAsync();
        var now = await BalancesAsync(file.YearEnd);
        var since = names.Select(a => (a.Name, Then: file.Balances.GetValueOrDefault(a.Id), Now: now.GetValueOrDefault(a.Id))).Where(a => a.Then != a.Now).OrderBy(a => a.Name)
            .Select(a => new BalanceChange(a.Name, Money.FromCents(a.Then), Money.FromCents(a.Now))).ToList();

        var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in names) byName[Plain(a.Name)] = a.Id;
        // A name wins over a number, in case an account is called "1000".
        foreach (var a in names.Where(a => a.Number != "")) { byName.TryAdd(Plain(a.Number), a.Id); byName.TryAdd(Plain($"{a.Number} {a.Name}"), a.Id); }

        // What's been added before, so choosing the same file again doesn't offer it twice.  Two alike in the file need two in the books.
        var had = (await db.Transactions.AsNoTracking().Where(t => t.IsAdjusting && !t.IsVoid && t.Type == TransactionType.Journal && t.Date >= start).Select(t => new { t.Date, Lines = t.Lines.Select(l => new { l.AccountId, l.Cents }).ToList() }).ToListAsync())
            .GroupBy(t => Key(t.Date, t.Lines.Select(l => (l.AccountId, l.Cents)))).ToDictionary(g => g.Key, g => g.Count());

        var groups = Group(file.Rows);
        if (groups.Count > MaxEntries) throw new LedgerException($"This file has more than {MaxEntries} entries.  Ask your accountant to send it in parts.");
        var entries = new List<AccountantChange>();
        foreach (var (name, rows) in groups)
        {
            var (date, memo, lines, problem) = Entry(rows, file.YearEnd, start, byName);
            List<EffectLine> effect = [];
            var added = false;
            if (problem == "")
            {
                var draft = new EntryDraft(TransactionType.Journal, date, "", memo, lines, true);
                try { effect = await ledger.PreviewAsync(draft); }
                catch (LedgerException e) { problem = e.Message; }
                var key = Key(date, lines.Select(l => (l.AccountId, l.Cents)));
                if (problem == "" && had.GetValueOrDefault(key) > 0) { had[key]--; added = true; }
            }
            entries.Add(new(name, problem != "" ? ChangeState.Problem : added ? ChangeState.Added : ChangeState.Ready, date, memo,
                [.. lines.Select(l => new ChangeLine(l.AccountId, Money.FromCents(Math.Max(l.Cents, 0)), Money.FromCents(Math.Max(-l.Cents, 0)), l.Memo ?? ""))], effect, problem, company.ClosingDate >= date));
        }

        var asked = (await db.AccountantQuestions.Where(q => q.YearEnd == file.YearEnd).Select(q => q.Text).ToListAsync()).ToHashSet();
        var fresh = file.Questions.Select(q => Plain(q)).Select(q => q.Length <= 1000 ? q : q[..1000]).Where(q => q != "" && asked.Add(q)).Take(200).ToList();
        db.AccountantQuestions.AddRange(fresh.Select(q => new AccountantQuestion { YearEnd = file.YearEnd, Text = q, AskedAt = DateTime.UtcNow }));
        if (fresh.Count > 0) db.Note(user, "Received", "Accountant", 0, $"{fresh.Count} {(fresh.Count == 1 ? "question" : "questions")} from your accountant about the year ended {file.YearEnd:yyyy-MM-dd}");
        await db.SaveChangesAsync();
        return new(file.YearEnd, file.MadeAt, string.Equals(file.Company, company.Name, StringComparison.OrdinalIgnoreCase) ? "" : file.Company, since, entries, fresh.Count);
    }

    private static string Key(DateOnly date, IEnumerable<(int Account, long Cents)> lines) =>
        $"{date:yyyyMMdd}|{string.Join('|', lines.GroupBy(l => l.Account).Select(g => (g.Key, Cents: g.Sum(l => l.Cents))).Where(g => g.Cents != 0).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Cents}"))}";

    /// <summary>Rows with the same entry number belong together, wherever they are.  A blank number carries on from the row above.</summary>
    private static List<(string Name, List<ChangeRow> Rows)> Group(IReadOnlyList<ChangeRow> rows)
    {
        var groups = new List<(string Name, List<ChangeRow> Rows)>();
        var current = "1";
        foreach (var row in rows)
        {
            if (row.Entry != "") current = Plain(row.Entry);
            var group = groups.Find(g => string.Equals(g.Name, current, StringComparison.OrdinalIgnoreCase));
            if (group.Rows is null) groups.Add(group = (current, []));
            group.Rows.Add(row);
        }
        return groups;
    }

    /// <summary>Anything unclear is a problem to fix in the file, and never a guess.</summary>
    private static (DateOnly Date, string Memo, List<PostingLine> Lines, string Problem) Entry(List<ChangeRow> rows, DateOnly yearEnd, DateOnly start, Dictionary<string, int> accounts)
    {
        var problems = new List<string>();
        foreach (var r in rows.Where(r => r.Date is null && r.DateText != "")) problems.Add($"Row {r.Row}: \"{r.DateText}\" isn't a date.");
        var dates = rows.Where(r => r.Date is not null).Select(r => r.Date!.Value).Distinct().ToList();
        // A blank date means the last day of the year, which is where most adjustments go.
        var date = dates.Count > 0 ? dates[0] : yearEnd;
        if (dates.Count > 1) problems.Add("It has more than one date.  Give each date its own entry number.");
        else if (date < start) problems.Add($"{date:MMMM d, yyyy} is before this year began.");
        else if (date > yearEnd.AddYears(1)) problems.Add($"{date:MMMM d, yyyy} is more than a year after this year ended.");

        var memo = rows.Select(r => Plain(r.Why)).FirstOrDefault(w => w != "") ?? "";
        if (memo.Length > 500) memo = memo[..500];
        var lines = new List<PostingLine>();
        foreach (var r in rows)
        {
            if (r.Account == "" && r.Debit == "" && r.Credit == "") continue; // only a note
            var (debit, credit) = (Amount(r.Debit), Amount(r.Credit));
            if (r.Account == "") problems.Add($"Row {r.Row}: it has an amount but no account.");
            else if (!accounts.TryGetValue(Plain(r.Account), out var account)) problems.Add($"Row {r.Row}: you don't have an account called \"{Plain(r.Account)}\".  Add it under Accounts, or ask which one they meant.");
            else if (debit is null || credit is null) problems.Add($"Row {r.Row}: \"{(debit is null ? r.Debit : r.Credit)}\" isn't an amount in dollars and cents.");
            else if (debit < 0 || credit < 0) problems.Add($"Row {r.Row}: the amount is below zero.  It should be above zero, in the other column.");
            else if (debit > 0 && credit > 0) problems.Add($"Row {r.Row}: it has both a debit and a credit.");
            else if (debit == 0 && credit == 0) problems.Add($"Row {r.Row}: it has no amount.");
            else lines.Add(new(account, debit.Value - credit.Value, Plain(r.Why) is var why && why != memo ? why.Length > 500 ? why[..500] : why : null));
        }
        if (problems.Count == 0 && lines.Count == 0) problems.Add("It has no accounts or amounts.");
        if (problems.Count == 0 && lines.Sum(l => l.Cents) is var off and not 0)
            problems.Add($"Debits are {Money.Format(lines.Sum(l => Math.Max(l.Cents, 0)))} and credits are {Money.Format(lines.Sum(l => Math.Max(-l.Cents, 0)))}, so it's off by {Money.Format(Math.Abs(off))}.");
        return (date, memo, lines, string.Join("  ", problems));
    }

    private static long? Amount(string text) => text.Trim() is "" or "-" ? 0 : BankFiles.ReadAmount(text);
}
