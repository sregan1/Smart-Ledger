using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>One file brought in from a bank, or new lines from the bank connection.</summary>
public class BankImport
{
    public int Id { get; set; }
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public string FileName { get; set; } = "";
    public DateTime At { get; set; }
    public string User { get; set; } = "";
    /// <summary>What the bank said the balance was, when the file includes it.</summary>
    public long? BalanceCents { get; set; }
    public DateOnly? BalanceDate { get; set; }
    /// <summary>The connected account it came from.  Null is a file.</summary>
    public int? FeedId { get; set; }
}

public enum BankLineStatus { ToReview, Matched, Excluded }

/// <summary>What the bank says happened.  It never affects the books until it is matched or added.</summary>
public class BankLine
{
    public int Id { get; set; }
    public int ImportId { get; set; }
    public BankImport Import { get; set; } = null!;
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public DateOnly Date { get; set; }
    /// <summary>Positive is money in.  This is the same direction as a debit to the account.</summary>
    public long Cents { get; set; }
    public string Description { get; set; } = "";
    public string CheckNumber { get; set; } = "";
    /// <summary>The bank's own ID, when the file has one.</summary>
    public string BankId { get; set; } = "";
    public BankLineStatus Status { get; set; }
    public int? TransactionId { get; set; }
    public LedgerTransaction? Transaction { get; set; }
    /// <summary>The transaction was made from this line, so undoing voids it.</summary>
    public bool WasAdded { get; set; }
    /// <summary>The words of the automatic rule that added it.  Empty when a person did.</summary>
    public string AddedByRule { get; set; } = "";
    /// <summary>A person put it back, so automatic rules leave it alone.</summary>
    public bool WaitForMe { get; set; }

    /// <summary>Back to be reviewed.</summary>
    public void PutBack() => (Status, TransactionId, WasAdded, AddedByRule, WaitForMe) = (BankLineStatus.ToReview, null, false, "", true);
}

/// <summary>What to suggest when a description contains some text.</summary>
public class BankRule
{
    public int Id { get; set; }
    public string Text { get; set; } = "";
    public bool MoneyIn { get; set; }
    public int? VendorId { get; set; }
    public Vendor? Vendor { get; set; }
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    /// <summary>Adds lines by itself instead of only suggesting.</summary>
    public bool IsAutomatic { get; set; }
}

/// <summary>Remembers a bank's CSV layout, so columns are chosen only once.</summary>
public class BankLayout
{
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public string Headers { get; set; } = "";
    public string ColumnsJson { get; set; } = "";
}

public record BankImportRequest(string FileName, string Text, CsvColumns? Columns, bool Apply);
public record BankPreviewLine(int Row, DateOnly Date, string Description, decimal Amount, bool IsNew, string Note);
public record BankImportResult(bool IsCsv, IReadOnlyList<string> Headers, CsvColumns? Columns, IReadOnlyList<BankPreviewLine> Lines, IReadOnlyList<BankFileProblem> Problems, int Adding, int Skipping, string AccountEnding, bool Applied, int Sorted = 0);

public enum SuggestionKind { None, Match, Payment, Category, Recurring, Bill, Loan }
public record BillCandidate(int BillId, string Number, int VendorId, string VendorName, DateOnly DueDate, decimal Left);
/// <summary>The loan a line looks like a payment on.</summary>
public record LoanCandidate(int LoanId, string Name);
public record BankCandidate(int TransactionId, TransactionType Type, DateOnly Date, string Number, string Description, decimal Amount);
public record InvoiceCandidate(int InvoiceId, string Number, int CustomerId, string CustomerName, decimal Balance);
/// <param name="AddedByRule">The words of the automatic rule that added it, if one did.</param>
/// <param name="Because">Why a category is suggested, when it isn't a rule.</param>
/// <param name="Waiting">Why an automatic rule left it alone.  Empty when no automatic rule applies, or nothing stands in its way.</param>
public record BankLineInfo(int Id, DateOnly Date, string Description, string CheckNumber, decimal Amount, BankLineStatus Status, int? TransactionId, TransactionType? TransactionType, bool WasAdded,
    SuggestionKind Suggestion, IReadOnlyList<BankCandidate> Matches, IReadOnlyList<InvoiceCandidate> Invoices, int? VendorId, int? CategoryId, string Warning, string AddedByRule = "", bool IsAutomatic = false, string Waiting = "", ExpectedCharge? Expected = null, string Because = "", IReadOnlyList<BillCandidate>? Bills = null, LoanCandidate? Loan = null);

/// <param name="Interest">The part that's interest.  The rest pays down the loan.</param>
public record AddLoanPaymentRequest(int LoanId, decimal Interest, string? OverrideReason = null);
public record MatchRequest(int TransactionId);
/// <param name="IsExpected">It's the recurring expense that was suggested, with changes.</param>
public record AddCategoryRequest(int? VendorId, string Memo, IReadOnlyList<ExpenseLineInput> Lines, string? RememberText = null, string? OverrideReason = null, bool Automatic = false, bool IsExpected = false);
public record AddPaymentRequest(int CustomerId, IReadOnlyList<PaymentShare> Applied, string? OverrideReason = null, PaymentMethod? Method = null, string? Reference = null);
/// <param name="Applied">Bills from one vendor.  Together they have to come to the bank's amount.</param>
public record AddBillPaymentRequest(IReadOnlyList<BillShareInput> Applied, string? OverrideReason = null);
public record AddTransferRequest(int OtherAccountId, string Memo, string? OverrideReason = null);

/// <summary>
/// Bank files, matching, and rules.  A suggestion never posts until it's accepted.  Only a rule you made automatic adds
/// lines by itself, and only when nothing about the line is in doubt.
/// </summary>
public class BankService(LedgerDb db, LedgerService ledger, SpendingService spending, PaymentService payments)
{
    private const int CheckWindow = 120, UsualWindow = 10;
    private readonly BillService vendorBills = new(db, ledger);

    public async Task<BankImportResult> ImportAsync(int accountId, BankImportRequest input, string user)
    {
        var result = await ReadAsync(accountId, input, user);
        return result.Applied ? result with { Sorted = await SortAsync(user, accountId) } : result;
    }

    private Task<BankImportResult> ReadAsync(int accountId, BankImportRequest input, string user) => ledger.InTransactionAsync<BankImportResult>(async () =>
    {
        var account = await AccountAsync(accountId);
        var isCsv = !BankFiles.IsOfx(input.Text);
        BankFile file;
        CsvTable? table = null;
        CsvColumns? columns = null;
        if (isCsv)
        {
            table = BankFiles.ReadTable(input.Text);
            var headers = string.Join("|", table.Headers);
            var layout = await db.BankLayouts.FindAsync(accountId);
            columns = input.Columns ?? (layout is not null && layout.Headers == headers ? JsonSerializer.Deserialize<CsvColumns>(layout.ColumnsJson)! : BankFiles.Guess(table, account.Type == AccountType.CreditCard));
            if (!columns.IsComplete && !input.Apply) return new(true, table.Headers, columns, [], [], 0, 0, "", false);
            file = BankFiles.ReadCsv(table, columns);
            if (input.Apply)
            {
                if (layout is null) db.BankLayouts.Add(layout = new BankLayout { AccountId = accountId });
                (layout.Headers, layout.ColumnsJson) = (headers, JsonSerializer.Serialize(columns));
            }
        }
        else file = BankFiles.ReadOfx(input.Text);

        var compared = await CompareAsync(accountId, null, file.Lines, input.Apply);
        var preview = compared.Select(c => new BankPreviewLine(c.Line.Row, c.Line.Date, c.Line.Description, Money.FromCents(c.Line.Cents), c.IsNew, c.Note)).ToList();
        var fresh = compared.Where(c => c.IsNew).Select(c => c.Line).ToList();

        var applied = input.Apply && fresh.Count > 0;
        if (applied)
        {
            var import = new BankImport { AccountId = accountId, FileName = Path.GetFileName(input.FileName), At = DateTime.UtcNow, User = user, BalanceCents = file.BalanceCents, BalanceDate = file.BalanceDate };
            db.BankLines.AddRange(fresh.Select(l => new BankLine { Import = import, AccountId = accountId, Date = l.Date, Cents = l.Cents, Description = l.Description, CheckNumber = l.CheckNumber, BankId = l.BankId }));
            Log(user, "Imported", $"{fresh.Count} bank lines for {account.Name} from {import.FileName}");
        }
        if (input.Apply) await db.SaveChangesAsync();
        return new(isCsv, table?.Headers ?? [], columns, preview, file.Problems, fresh.Count, preview.Count - fresh.Count, file.AccountEnding, applied);
    });

    /// <param name="ChangedId">A line that's already here, which the bank now gives a different amount.</param>
    private sealed record Compared(BankFileLine Line, bool IsNew, string Note, int? ChangedId = null);

    /// <summary>Works out which lines are already here, from the same place or from the other one.</summary>
    /// <param name="feedId">The connected account they come from.  Null is a file.</param>
    /// <param name="keep">Remember which lines came from both places.</param>
    private async Task<List<Compared>> CompareAsync(int accountId, int? feedId, IReadOnlyList<BankFileLine> lines, bool keep)
    {
        var begins = await db.Company.Select(c => c.BooksBegin).SingleAsync();
        var existing = await db.BankLines.AsNoTracking().Where(l => l.AccountId == accountId).OrderBy(l => l.Id).Select(l => new { l.Id, l.Date, l.Cents, l.Description, l.BankId, l.Import.FeedId }).ToListAsync();
        var copies = await db.BankLineCopies.AsNoTracking().Where(c => c.Line.AccountId == accountId && c.FeedId == feedId).Select(c => new { c.LineId, c.Key, c.Line.Cents }).ToListAsync();
        // Without a bank ID, count copies: a second identical coffee on the same day is real, but a second import of the first isn't.
        static string Key(DateOnly date, long cents, string text) => $"{date:yyyyMMdd}|{cents}|{text.ToUpperInvariant()}";
        var mine = existing.Where(l => l.FeedId == feedId).ToList();
        var ids = mine.Where(l => l.BankId != "").Select(l => (Key: l.BankId, l.Cents, l.Id)).Concat(copies.Select(c => (c.Key, c.Cents, Id: c.LineId))).ToList();
        var known = ids.Select(i => (i.Key, i.Cents)).ToHashSet();
        var byId = ids.GroupBy(i => i.Key).ToDictionary(g => g.Key, g => g.Last());
        var seen = mine.Select(l => Key(l.Date, l.Cents, l.Description)).Concat(copies.Select(c => c.Key)).GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count());
        var similar = existing.Select(l => (l.Date, l.Cents)).ToHashSet();
        // What the other place has sent.  Each of those answers for one line from here, and no more.
        var taken = copies.Select(c => c.LineId).ToHashSet();
        var others = existing.Where(l => l.FeedId != feedId && !taken.Contains(l.Id)).GroupBy(l => (l.Date, l.Cents)).ToDictionary(g => g.Key, g => new Queue<int>(g.Select(l => l.Id)));
        var here = new Dictionary<string, int>();
        var result = new List<Compared>();
        foreach (var line in lines)
        {
            var key = line.BankId != "" ? line.BankId : Key(line.Date, line.Cents, line.Description);
            bool isKnown;
            if (line.BankId == "") isKnown = (here[key] = here.GetValueOrDefault(key) + 1) <= seen.GetValueOrDefault(key);
            // The connection never uses an ID twice, so a different amount means the bank corrected it.
            else if (feedId is not null && byId.TryGetValue(key, out var old)) { result.Add(new(line, false, "Already imported", old.Cents != line.Cents ? old.Id : null)); continue; }
            else isKnown = !known.Add((key, line.Cents));
            if (isKnown) { result.Add(new(line, false, "Already imported")); continue; }
            if (line.Date < begins) { result.Add(new(line, false, "Before your books begin")); continue; }
            if (others.TryGetValue((line.Date, line.Cents), out var waiting) && waiting.TryDequeue(out var twin))
            {
                if (keep) db.BankLineCopies.Add(new BankLineCopy { LineId = twin, FeedId = feedId, Key = key });
                result.Add(new(line, false, feedId is null ? "Already here from your bank connection" : "Already here from a file"));
                continue;
            }
            result.Add(new(line, true, similar.Contains((line.Date, line.Cents)) ? "Same date and amount as one you already have.  Check it when you review." : ""));
        }
        return result;
    }

    /// <summary>Adds new lines from the bank connection, to be reviewed.</summary>
    /// <returns>How many are new, and what the bank changed after it was handled.</returns>
    internal async Task<(int Added, List<string> Changed)> AddFromFeedAsync(BankFeed feed, IReadOnlyList<BankFileLine> lines, string user)
    {
        var account = await AccountAsync(feed.AccountId!.Value);
        var compared = await CompareAsync(account.Id, feed.Id, lines, true);
        var changed = new List<string>();
        foreach (var c in compared.Where(c => c.ChangedId is not null))
        {
            var old = await db.BankLines.Include(l => l.Import).SingleAsync(l => l.Id == c.ChangedId);
            if (old.Status == BankLineStatus.ToReview && old.Import.FeedId == feed.Id) (old.Date, old.Cents, old.Description) = (c.Line.Date, c.Line.Cents, c.Line.Description);
            else if (old.Status != BankLineStatus.Excluded) changed.Add($"Your bank changed {old.Description} on {old.Date:MMM d} from {Money.Format(old.Cents)} to {Money.Format(c.Line.Cents)}, after it was in your books.  Check that entry.");
        }
        var fresh = compared.Where(c => c.IsNew).Select(c => c.Line).ToList();
        if (fresh.Count > 0)
        {
            var import = new BankImport { AccountId = account.Id, FileName = "Bank connection", FeedId = feed.Id, At = DateTime.UtcNow, User = user };
            db.BankLines.AddRange(fresh.OrderBy(l => l.Date).Select(l => new BankLine { Import = import, AccountId = account.Id, Date = l.Date, Cents = l.Cents, Description = l.Description, CheckNumber = l.CheckNumber, BankId = l.BankId }));
            Log(user, "Imported", $"{fresh.Count} bank {(fresh.Count == 1 ? "line" : "lines")} for {account.Name} from the bank connection");
        }
        await db.SaveChangesAsync();
        return (fresh.Count, changed);
    }

    /// <summary>Lets your automatic rules add what they're sure about.</summary>
    internal Task<int> SortNewAsync(string user, int accountId) => SortAsync(user, accountId);

    /// <summary>Lines with the same amount that could be one thing brought in twice.</summary>
    private sealed class Twins(ILookup<long, Twins.Row> rows, HashSet<(int, int?)> copies)
    {
        private const int Days = 3;
        public sealed record Row(int Id, DateOnly Date, long Cents, int ImportId, int? FeedId, BankLineStatus Status);

        /// <summary>Another file with the same day and amount.  The connection tells its own lines apart, so those are never doubted.</summary>
        public bool InAnotherFile(BankLine l, bool handledOnly) =>
            Self(l) is { FeedId: null } && rows[l.Cents].Any(o => o.FeedId is null && o.ImportId != l.ImportId && o.Date == l.Date && (!handledOnly || o.Status != BankLineStatus.ToReview));

        /// <summary>One from the other place, a few days apart.  On the same day it would have been recognized.</summary>
        public Row? FromElsewhere(BankLine l) =>
            Self(l) is not { } me ? null : rows[l.Cents].Where(o => o.Id < l.Id && o.FeedId != me.FeedId && Math.Abs(o.Date.DayNumber - l.Date.DayNumber) <= Days && !copies.Contains((o.Id, me.FeedId)) && !copies.Contains((l.Id, o.FeedId)))
                .OrderBy(o => Math.Abs(o.Date.DayNumber - l.Date.DayNumber)).FirstOrDefault();

        private Row? Self(BankLine l) => rows[l.Cents].FirstOrDefault(r => r.Id == l.Id);
    }

    private async Task<Twins> TwinsAsync(int accountId)
    {
        var rows = await db.BankLines.Where(l => l.AccountId == accountId).Select(l => new Twins.Row(l.Id, l.Date, l.Cents, l.ImportId, l.Import.FeedId, l.Status)).ToListAsync();
        var copies = await db.BankLineCopies.Where(c => c.Line.AccountId == accountId).Select(c => new { c.LineId, c.FeedId }).ToListAsync();
        return new(rows.ToLookup(r => r.Cents), [.. copies.Select(c => (c.LineId, c.FeedId))]);
    }

    public async Task<List<BankLineInfo>> LinesAsync(int accountId, BankLineStatus status, int most = 1000)
    {
        var lines = await db.BankLines.AsNoTracking().Include(l => l.Transaction).Where(l => l.AccountId == accountId && l.Status == status).OrderByDescending(l => l.Date).ThenByDescending(l => l.Id).Take(most).ToListAsync();
        if (status != BankLineStatus.ToReview || lines.Count == 0)
            return [.. lines.Select(l => new BankLineInfo(l.Id, l.Date, l.Description, l.CheckNumber, Money.FromCents(l.Cents), l.Status, l.TransactionId, l.Transaction?.Type, l.WasAdded, SuggestionKind.None, [], [], null, null, "", l.AddedByRule))];

        var open = await UnmatchedAsync(accountId, lines.Min(l => l.Date).AddDays(-CheckWindow), lines.Max(l => l.Date).AddDays(UsualWindow));
        var invoices = await db.Sales.Where(s => s.Transaction.Type == TransactionType.Invoice && !s.Transaction.IsVoid)
            .Select(s => new { s.Id, s.Transaction.Number, s.Transaction.Date, s.CustomerId, s.Customer.Name, Owed = s.TotalCents - db.Applications.Where(a => a.InvoiceId == s.Id).Sum(a => a.Cents) }).Where(s => s.Owed > 0).ToListAsync();
        var rules = await RulesAsync();
        var twins = await TwinsAsync(accountId);
        var isBank = (await AccountAsync(accountId)).Type == AccountType.Bank;
        // Looked up only when a rule could act by itself.
        var doubts = rules.Any(r => r.IsAutomatic) ? await DoubtsAsync(isBank, twins) : null;
        var expected = await RecurringExpenseService.ExpectedAsync(db, accountId, lines.Max(l => l.Date));
        var (owedTo, owed) = isBank ? await PayrollService.OwedAsync(db) : default;
        var taxes = owed is null ? [] : PayrollService.Payments(owed);
        var loans = await db.Loans.AsNoTracking().Include(x => x.Vendor).ToListAsync();
        var owing = (await BillService.OpenAsync(db)).Where(b => !b.IsCredit).ToList();
        // What a schedule already recorded, in case the bank's amount turns out different.
        var openIds = open.Select(o => o.Id).ToList();
        var recorded = await db.RecurringExpenseRuns.AsNoTracking().Include(r => r.Recurring).ThenInclude(r => r.Vendor).Where(r => r.ExpenseId != null && openIds.Contains(r.ExpenseId.Value)).ToListAsync();
        // Each entry in the books is suggested as the best answer only once, so two equal lines don't both claim it.
        var claimed = new HashSet<int>();
        var result = new List<BankLineInfo>();
        foreach (var l in lines.OrderBy(l => l.Date).ThenBy(l => l.Id))
        {
            var matches = open.Where(o => o.Cents == l.Cents && Near(o, l)).OrderBy(o => claimed.Contains(o.Id)).ThenByDescending(o => l.CheckNumber != "" && o.Number == l.CheckNumber).ThenBy(o => Math.Abs(o.Date.DayNumber - l.Date.DayNumber)).ThenBy(o => o.Id).Take(5).ToList();
            var bills = l.Cents > 0 && isBank ? invoices.Where(i => i.Owed == l.Cents && i.Date <= l.Date).Take(5).ToList() : [];
            var rule = RuleFor(rules, l);
            var charge = l.Cents >= 0 ? default : expected.Select(x => (x.Recurring, x.Due, Fit: ExpectedCharges.Fit(x.Recurring.Cents, -l.Cents, x.Due, l.Date, x.Recurring.Every, RecurringExpenseService.IsNamed(x.Recurring, l.Description)))).Where(x => x.Fit > 0).OrderByDescending(x => x.Fit).ThenBy(x => x.Due).ThenBy(x => x.Recurring.Id).FirstOrDefault();
            // An unpaid bill for exactly this amount, or all of one vendor's bills when the line names them.
            List<OpenBill> recent = l.Cents >= 0 ? [] : [.. owing.Where(b => b.Date <= l.Date)];
            var named = recent.Where(b => ReceiptText.ShareWord(l.Description, b.Vendor)).ToList();
            var pays = recent.Where(b => b.Left == -l.Cents).OrderByDescending(named.Contains).Take(1).ToList();
            if (pays.Count == 0) pays = named.GroupBy(b => b.VendorId).FirstOrDefault(g => g.Count() > 1 && g.Sum(b => b.Left) == -l.Cents)?.ToList() ?? [];
            // A rule you made automatic goes first.  What it adds is tied to the schedule all the same.
            var isExpected = charge.Recurring is not null && rule is not { IsAutomatic: true };
            // Payroll taxes are recognized by their exact amount.
            var payroll = l.Cents < 0 && !isExpected && rule is not { IsAutomatic: true } ? taxes.FirstOrDefault(t => t.Cents == -l.Cents) : default;
            var isBill = pays.Count > 0 && (named.Contains(pays[0]) || (rule is null && !isExpected && payroll.Text is null));
            // A schedule that names itself on the line is a better answer than a loan that only has the same amount.
            var loan = l.Cents < 0 && !(isExpected && RecurringExpenseService.IsNamed(charge.Recurring!, l.Description)) && payroll.Text is null ? LoanService.For(loans, l) : null;
            var kind = matches.Count > 0 && claimed.Add(matches[0].Id) ? SuggestionKind.Match : isBill ? SuggestionKind.Bill : bills.Count > 0 ? SuggestionKind.Payment : loan is not null ? SuggestionKind.Loan : isExpected ? SuggestionKind.Recurring : rule is not null || payroll.Text is not null ? SuggestionKind.Category : SuggestionKind.None;
            var warning = twins.InAnotherFile(l, true) ? "You've already handled a bank line with this date and amount, from another file.  This may be a duplicate."
                : twins.FromElsewhere(l) is { } twin ? $"You already have a line for this amount on {twin.Date:MMM d}, from {(twin.FeedId is null ? "a file" : "your bank connection")}.  If it's the same one, choose Other, then \"Leave it out\"." : "";
            if (warning == "" && kind != SuggestionKind.Match && l.Cents < 0 && recorded.Select(r => (r.Recurring, Entry: open.Single(o => o.Id == r.ExpenseId))).FirstOrDefault(r => r.Entry.Cents != l.Cents && ExpectedCharges.Fit(-r.Entry.Cents, -l.Cents, r.Entry.Date, l.Date, r.Recurring.Every, RecurringExpenseService.IsNamed(r.Recurring, l.Description)) > 0) is { Recurring: not null } was)
                warning = $"{was.Recurring.Name} was already recorded on {was.Entry.Date:MMM d} as {Money.Format(-was.Entry.Cents)}.  If this is the same charge, change that expense to {Money.Format(-l.Cents)} first.  Then this line will match it, and it won't be counted twice.";
            if (kind == SuggestionKind.Bill) owing.RemoveAll(pays.Contains); // one line for each bill
            else if (warning == "" && kind != SuggestionKind.Match && recent.FirstOrDefault(b => named.Contains(b) || b.VendorId == rule?.VendorId) is { } unpaid)
                warning = $"You have an unpaid bill from {unpaid.Vendor} for {Money.Format(unpaid.Left)}.  If this pays it, choose Other, then \"I paid a bill\", so the cost isn't counted twice.";
            var isDue = kind == SuggestionKind.Recurring;
            var isTax = kind == SuggestionKind.Category && payroll.Text is not null;
            if (isTax) taxes.RemoveAll(t => t.Runs.Overlaps(payroll.Runs));
            if (isDue) expected.Remove((charge.Recurring!, charge.Due)); // one line for each date
            var automatic = rule is { IsAutomatic: true };
            result.Add(new(l.Id, l.Date, l.Description, l.CheckNumber, Money.FromCents(l.Cents), l.Status, null, null, false, kind,
                [.. matches.Select(m => new BankCandidate(m.Id, m.Type, m.Date, m.Number, m.Description, Money.FromCents(m.Cents)))],
                [.. bills.Select(b => new InvoiceCandidate(b.Id, b.Number, b.CustomerId, b.Name, Money.FromCents(b.Owed)))], isDue ? charge.Recurring!.VendorId : isTax ? null : rule?.VendorId, isDue ? charge.Recurring!.Lines[0].AccountId : isTax ? owedTo : rule?.AccountId, warning,
                IsAutomatic: automatic, Waiting: automatic ? doubts!.Why(l, matches.Count > 0, bills.Count > 0, pays.Count > 0, loan is not null) : "", Expected: isDue ? RecurringExpenseService.Describe(charge.Recurring!, charge.Due, -l.Cents) : null, Because: isTax ? payroll.Text! : "",
                Bills: kind == SuggestionKind.Bill ? [.. pays.Select(b => new BillCandidate(b.Id, b.Number, b.VendorId, b.Vendor, b.DueDate, Money.FromCents(b.Left)))] : [], Loan: loan is null ? null : new(loan.Id, loan.Name)));
        }
        result.Reverse();
        return result;
    }

    /// <summary>What could make a line something other than what its rule says.</summary>
    private sealed record Doubts(DateOnly? ClosedThrough, Twins Twins, HashSet<long> Checks, IReadOnlyList<string> Customers)
    {
        /// <summary>The reason to leave a line for a person, or nothing when it's safe to add.</summary>
        public string Why(BankLine l, bool isInBooks, bool paysInvoice, bool paysBill, bool paysLoan) =>
            l.WaitForMe ? "You undid this one before."
            : isInBooks ? "It may already be in your books."
            : paysInvoice ? "It may be a customer paying an invoice."
            : paysBill ? "It may pay a bill you entered."
            : paysLoan ? "It may be a loan payment, which is part interest."
            : l.Cents > 0 && Checks.Contains(l.Cents) ? "It may be checks you're waiting to deposit."
            : l.Cents > 0 && Customers.FirstOrDefault(c => l.Description.Contains(c, StringComparison.OrdinalIgnoreCase)) is { } name ? $"It may be from {name}, a customer."
            : Twins.InAnotherFile(l, false) ? "Another file has a line with this date and amount, so it may be a duplicate."
            : l.Date <= ClosedThrough ? "Its month is locked."
            : "";
    }

    private async Task<Doubts> DoubtsAsync(bool isBank, Twins twins)
    {
        var closed = await db.Company.Select(c => c.ClosingDate).SingleAsync();
        if (!isBank) return new(closed, twins, [], []);
        var checks = await db.Payments.Where(p => !p.Transaction.IsVoid && p.DepositId == null && p.Account.Role == SystemRole.UndepositedFunds).Select(p => p.Cents).ToListAsync();
        var customers = await db.Customers.Select(c => new { c.Name, c.CompanyName }).ToListAsync();
        // One check, or all of them deposited together.
        return new(closed, twins, [.. checks, checks.Sum()], [.. customers.SelectMany(c => new[] { c.Name, c.CompanyName }).Select(n => n.Trim()).Where(n => n.Length >= 3).Distinct()]);
    }

    /// <summary>
    /// Adds every waiting line that an automatic rule is sure about.  Safe to run as often as you like.  Anything that
    /// can't be added stays where it was, to be looked at.
    /// </summary>
    /// <returns>How many were added.</returns>
    private async Task<int> SortAsync(string user, int? accountId = null)
    {
        if (!await db.BankRules.AnyAsync(r => r.IsAutomatic)) return 0;
        db.ChangeTracker.Clear();
        var sorted = 0;
        foreach (var account in await db.BankLines.Where(l => l.Status == BankLineStatus.ToReview && (accountId == null || l.AccountId == accountId)).Select(l => l.AccountId).Distinct().ToListAsync())
            foreach (var line in (await LinesAsync(account, BankLineStatus.ToReview, int.MaxValue)).Where(l => l is { IsAutomatic: true, Waiting: "", Warning: "" }).Reverse())
            {
                try
                {
                    await AddAsync(line.Id, Suggested(line), user, true);
                    sorted++;
                }
                catch (LedgerException) { /* it stays under To review, where choosing it by hand explains the problem */ }
                db.ChangeTracker.Clear();
            }
        return sorted;
    }

    private static AddCategoryRequest Suggested(BankLineInfo line) => new(line.VendorId, "", [new(line.CategoryId!.Value, "", Math.Abs(line.Amount))]);

    private record Open(int Id, TransactionType Type, DateOnly Date, string Number, string Description, long Cents);

    /// <summary>A check can take months to be cashed.  Anything else reaches the bank within days.</summary>
    private static bool Near(Open entry, BankLine line)
    {
        var days = line.Date.DayNumber - entry.Date.DayNumber;
        return days >= -UsualWindow && days <= (line.CheckNumber != "" && entry.Number == line.CheckNumber ? CheckWindow : UsualWindow);
    }

    /// <summary>Entries on this account that no bank line has claimed yet.</summary>
    private async Task<List<Open>> UnmatchedAsync(int accountId, DateOnly from, DateOnly to)
    {
        var rows = await db.Transactions.Where(t => !t.IsVoid && t.Date >= from && t.Date <= to && t.Lines.Any(l => l.AccountId == accountId)
                && !db.BankLines.Any(b => b.AccountId == accountId && b.TransactionId == t.Id))
            .Select(t => new { t.Id, t.Type, t.Date, t.Number, t.Memo, Cents = t.Lines.Where(l => l.AccountId == accountId).Sum(l => l.Cents) }).ToListAsync();
        var names = await EntryNames.ForAsync(db, [.. rows.Select(r => r.Id)]);
        return [.. rows.Select(r => new Open(r.Id, r.Type, r.Date, r.Number, EntryNames.Describe(names.GetValueOrDefault(r.Id), r.Memo), r.Cents))];
    }

    public Task MatchAsync(int lineId, int transactionId, string user) => ledger.InTransactionAsync(async () =>
    {
        var line = await ReviewableAsync(lineId);
        var entry = (await UnmatchedAsync(line.AccountId, DateOnly.MinValue, DateOnly.MaxValue)).SingleOrDefault(o => o.Id == transactionId) ?? throw new LedgerException("That entry is already matched, or is no longer there.  Reload the page and try again.");
        if (entry.Cents != line.Cents) throw new LedgerException($"The bank says {Money.Format(line.Cents)}, but that entry is for {Money.Format(entry.Cents)}.  Fix the entry first, or choose another.");
        return await FinishAsync(line, transactionId, false, user);
    });

    /// <summary>Records the line as spending, a refund, or other income.</summary>
    /// <returns>How many other lines were added too, when it makes an automatic rule.</returns>
    public async Task<int> AddAsync(int lineId, AddCategoryRequest input, string user)
    {
        var due = input.IsExpected ? await ExpectedAsync(lineId) : null;
        await AddAsync(lineId, input, user, false, due is null ? null : (due.RecurringId, due.Date));
        return input.Automatic && !string.IsNullOrWhiteSpace(input.RememberText) ? await SortAsync(user) : 0;
    }

    private Task AddAsync(int lineId, AddCategoryRequest input, string user, bool automatic, (int Id, DateOnly Date)? schedule = null) => ledger.InTransactionAsync(async () =>
    {
        var line = await ReviewableAsync(lineId);
        var total = input.Lines.Sum(l => Money.ToCents(l.Amount));
        if (total != Math.Abs(line.Cents)) throw new LedgerException($"The lines add up to {Money.Format(total)}, but the bank says {Money.Format(Math.Abs(line.Cents))}.");
        var ids = input.Lines.Select(l => l.AccountId).ToList();
        var classes = (await db.Accounts.Where(a => ids.Contains(a.Id)).Select(a => a.Type).ToListAsync()).Select(AccountRules.ClassOf).ToList();
        var memo = string.IsNullOrWhiteSpace(input.Memo) ? line.Description : input.Memo;
        int id;
        // Interest and the like is income, not a refund of something you bought.
        if (line.Cents > 0 && (await AccountAsync(line.AccountId)).Type == AccountType.Bank && classes.Any(c => c != AccountClass.Expense))
            id = await payments.CreateDepositAsync(new(line.Date, line.AccountId, memo, [], [.. input.Lines.Select(l => new DepositLineInput(l.AccountId, l.Description, l.Amount))], 0, input.OverrideReason), user);
        else id = await spending.CreateAsync(new ExpenseInput(line.Date, input.VendorId, line.AccountId, line.Cents > 0, line.CheckNumber, memo, input.Lines, 0, input.OverrideReason), user, schedule);

        if (!string.IsNullOrWhiteSpace(input.RememberText))
        {
            if (input.Lines.Count != 1) throw new LedgerException("A rule can only remember one category.");
            await SaveRuleAsync(input.RememberText, line.Cents > 0, input.VendorId, input.Lines[0].AccountId, user, input.Automatic);
        }
        if (automatic) line.AddedByRule = (await RuleForAsync(line))?.Text ?? "";
        return await FinishAsync(line, id, true, user);
    });

    private async Task<ExpectedCharge> ExpectedAsync(int lineId)
    {
        var account = await db.BankLines.Where(l => l.Id == lineId).Select(l => (int?)l.AccountId).SingleOrDefaultAsync() ?? throw new RecordNotFoundException("bank line");
        return (await LinesAsync(account, BankLineStatus.ToReview, int.MaxValue)).SingleOrDefault(l => l.Id == lineId)?.Expected ?? throw new LedgerException("That recurring expense isn't waiting for this charge any more.  Reload the page and try again.");
    }

    /// <summary>Records the line as the recurring expense it was suggested to be.</summary>
    public async Task AddExpectedAsync(int lineId, string user, string? overrideReason = null)
    {
        var charge = await ExpectedAsync(lineId);
        if (!charge.CanRecord) throw new LedgerException($"{charge.Name} is split across categories, and its amount changed.  Choose how to split the new amount.");
        await AddAsync(lineId, new(charge.VendorId, charge.Memo, [.. charge.Lines.Select(l => new ExpenseLineInput(l.AccountId, l.Description, l.Amount, l.ProjectId, TagId: l.TagId))], OverrideReason: overrideReason), user, false, (charge.RecurringId, charge.Date));
    }

    public Task AddPaymentAsync(int lineId, AddPaymentRequest input, string user) => ledger.InTransactionAsync(async () =>
    {
        var line = await ReviewableAsync(lineId);
        if (line.Cents < 0) throw new LedgerException("Money went out on this line, so it can't be a customer's payment.");
        var id = await payments.CreateAsync(new(input.CustomerId, line.Date, Money.FromCents(line.Cents), input.Method ?? PaymentMethod.Ach, input.Reference ?? "", line.AccountId, line.Description, input.Applied, 0, input.OverrideReason), user);
        return await FinishAsync(line, id, true, user);
    });

    public Task AddBillPaymentAsync(int lineId, AddBillPaymentRequest input, string user) => ledger.InTransactionAsync(async () =>
    {
        var line = await ReviewableAsync(lineId);
        if (line.Cents > 0) throw new LedgerException("Money came in on this line, so it can't pay a bill.");
        var total = input.Applied.Sum(a => Money.ToCents(a.Amount));
        if (total != -line.Cents) throw new LedgerException($"The bills come to {Money.Format(total)}, but the bank says {Money.Format(-line.Cents)}.");
        var id = await vendorBills.PayAsync(new(line.Date, line.AccountId, line.CheckNumber, line.Description, input.Applied, 0, input.OverrideReason), user);
        return await FinishAsync(line, id, true, user);
    });

    public Task AddLoanPaymentAsync(int lineId, AddLoanPaymentRequest input, string user) => ledger.InTransactionAsync(async () =>
    {
        var line = await ReviewableAsync(lineId);
        if (line.Cents > 0) throw new LedgerException("Money came in on this line, so it can't be a loan payment.");
        var id = await new LoanService(db, ledger, spending).PayAsync(input.LoanId, new(line.Date, line.AccountId, Money.FromCents(-line.Cents), input.Interest, line.CheckNumber, line.Description, input.OverrideReason), user);
        return await FinishAsync(line, id, true, user);
    });

    public Task AddTransferAsync(int lineId, AddTransferRequest input, string user) => ledger.InTransactionAsync(async () =>
    {
        var line = await ReviewableAsync(lineId);
        var (from, to) = line.Cents < 0 ? (line.AccountId, input.OtherAccountId) : (input.OtherAccountId, line.AccountId);
        var id = await spending.CreateAsync(new TransferInput(line.Date, from, to, Money.FromCents(Math.Abs(line.Cents)), "", string.IsNullOrWhiteSpace(input.Memo) ? line.Description : input.Memo, 0, input.OverrideReason), user);
        return await FinishAsync(line, id, true, user);
    });

    public Task ExcludeAsync(int lineId, string user) => ledger.InTransactionAsync(async () =>
    {
        var line = await ReviewableAsync(lineId);
        line.Status = BankLineStatus.Excluded;
        Log(user, "Excluded", $"Bank line {line.Date:yyyy-MM-dd} {line.Description} {Money.Format(line.Cents)}");
        return await db.SaveChangesAsync();
    });

    /// <summary>Puts a line back to be reviewed.  If the entry was made from this line, it is voided.</summary>
    public Task UndoAsync(int lineId, string user, string? overrideReason) => ledger.InTransactionAsync(async () =>
    {
        var line = await db.BankLines.Include(l => l.Transaction).SingleOrDefaultAsync(l => l.Id == lineId && l.Status != BankLineStatus.ToReview) ?? throw new RecordNotFoundException("bank line");
        var (entry, added) = (line.Transaction, line.WasAdded);
        if (entry is not null && await db.ReconciledItems.AnyAsync(i => i.TransactionId == entry.Id && i.AccountId == line.AccountId && i.Reconciliation.CompletedAt != null))
            throw new LedgerException("This is part of a finished reconciliation.  Reopen that first if it's really wrong.");
        line.PutBack();
        Log(user, "Undone", $"Bank line {line.Date:yyyy-MM-dd} {line.Description} {Money.Format(line.Cents)} put back to review");
        await db.SaveChangesAsync();
        if (entry is { IsVoid: false } && added)
            _ = entry.Type switch
            {
                TransactionType.Payment => await payments.VoidAsync(entry.Id, entry.Version, user, overrideReason),
                TransactionType.Deposit => await payments.VoidDepositAsync(entry.Id, entry.Version, user, overrideReason),
                TransactionType.BillPayment => await vendorBills.VoidPaymentAsync(entry.Id, entry.Version, user, overrideReason),
                TransactionType.Transfer => await spending.VoidTransferAsync(entry.Id, entry.Version, user, overrideReason),
                _ => await spending.VoidAsync(entry.Id, entry.Version, user, overrideReason),
            };
        return 0;
    });

    /// <summary>Accepts the suggestion for each line, one at a time, so one problem doesn't stop the rest.</summary>
    public async Task<(int Done, List<string> Problems)> AcceptAsync(int accountId, IReadOnlyList<int> lineIds, string user)
    {
        var (done, problems) = (0, new List<string>());
        foreach (var line in (await LinesAsync(accountId, BankLineStatus.ToReview)).Where(l => lineIds.Contains(l.Id)).Reverse())
        {
            try
            {
                // Payments aren't accepted in bulk: which customer paid is worth a look.
                if (line.Suggestion == SuggestionKind.Match) await MatchAsync(line.Id, line.Matches[0].TransactionId, user);
                // A changed price is worth a look too.
                else if (line.Expected is { } charge && charge.Expected == -line.Amount) await AddExpectedAsync(line.Id, user);
                else if (line.Suggestion == SuggestionKind.Category) await AddAsync(line.Id, Suggested(line), user, false);
                else continue;
                done++;
            }
            catch (LedgerException e)
            {
                db.ChangeTracker.Clear();
                problems.Add($"{line.Description}: {e.Message}");
            }
        }
        return (done, problems);
    }

    public async Task SaveRuleAsync(string text, bool moneyIn, int? vendorId, int accountId, string user, bool automatic = false)
    {
        text = text.Trim();
        if (text.Length is < 3 or > 100) throw new LedgerException("Use at least three letters for a rule, so it doesn't catch too much.");
        if (automatic) CheckSpecific(text);
        if (!await db.Accounts.AnyAsync(a => a.Id == accountId)) throw new LedgerException("Choose a category for the rule.");
        var rule = (await db.BankRules.Where(r => r.MoneyIn == moneyIn).ToListAsync()).FirstOrDefault(r => r.Text.Equals(text, StringComparison.OrdinalIgnoreCase));
        if (rule is null) db.BankRules.Add(rule = new BankRule { Text = text, MoneyIn = moneyIn });
        (rule.VendorId, rule.AccountId, rule.IsAutomatic) = (vendorId, accountId, automatic);
        Log(user, "Saved rule", $"When a bank line contains \"{text}\"{(automatic ? ", add it automatically" : "")}");
        await db.SaveChangesAsync();
    }

    /// <summary>Turns adding by itself on or off.  Turning it on also adds what's already waiting.</summary>
    /// <returns>How many lines were added.</returns>
    public async Task<int> SetAutomaticAsync(int id, bool automatic, string user)
    {
        var rule = await db.BankRules.FindAsync(id) ?? throw new RecordNotFoundException("rule");
        if (automatic) CheckSpecific(rule.Text);
        rule.IsAutomatic = automatic;
        Log(user, "Changed rule", $"When a bank line contains \"{rule.Text}\", {(automatic ? "add it automatically" : "only suggest")}");
        await db.SaveChangesAsync();
        return automatic ? await SortAsync(user) : 0;
    }

    /// <summary>Words banks put on all kinds of lines, so they don't say who was paid.</summary>
    private static readonly HashSet<string> General = new(["ach", "atm", "authorized", "bank", "card", "check", "checkcard", "co", "credit", "debit", "des", "deposit", "electronic", "external", "from", "id", "inc", "llc", "mobile", "of", "on", "online", "payment", "pmt", "point", "pos", "pre", "preauthorized", "purchase", "recurring", "sale", "sq", "the", "to", "transaction", "transfer", "tst", "visa", "web", "withdrawal"], StringComparer.OrdinalIgnoreCase);

    private static void CheckSpecific(string text)
    {
        if (text.Split([' ', '*', '-', '/', '#', '.', ','], StringSplitOptions.RemoveEmptyEntries).All(w => General.Contains(w) || !w.Any(char.IsLetter)))
            throw new LedgerException($"\"{text}\" could be on almost any line, so it can't add them automatically.  Use words that name who was paid.");
    }

    public async Task DeleteRuleAsync(int id, string user)
    {
        var rule = await db.BankRules.FindAsync(id) ?? throw new RecordNotFoundException("rule");
        db.BankRules.Remove(rule);
        Log(user, "Removed rule", $"When a bank line contains \"{rule.Text}\"");
        await db.SaveChangesAsync();
    }

    /// <summary>The longest words come first, because they say the most.</summary>
    private async Task<List<BankRule>> RulesAsync() => [.. (await db.BankRules.AsNoTracking().ToListAsync()).OrderByDescending(r => r.Text.Length).ThenBy(r => r.Id)];
    private static BankRule? RuleFor(List<BankRule> rules, BankLine l) => rules.FirstOrDefault(r => r.MoneyIn == l.Cents > 0 && l.Description.Contains(r.Text, StringComparison.OrdinalIgnoreCase));
    private async Task<BankRule?> RuleForAsync(BankLine line) => RuleFor(await RulesAsync(), line);

    private async Task<int> FinishAsync(BankLine line, int transactionId, bool added, string user)
    {
        (line.Status, line.TransactionId, line.WasAdded) = (BankLineStatus.Matched, transactionId, added);
        Log(user, line.AddedByRule != "" ? "Added automatically" : added ? "Added" : "Matched", $"Bank line {line.Date:yyyy-MM-dd} {line.Description} {Money.Format(line.Cents)}");
        return await db.SaveChangesAsync();
    }

    private async Task<BankLine> ReviewableAsync(int id)
    {
        var line = await db.BankLines.FindAsync(id) ?? throw new RecordNotFoundException("bank line");
        return line.Status == BankLineStatus.ToReview ? line : throw new LedgerException("That line has already been handled.  Reload the page to see the latest.");
    }

    private async Task<Account> AccountAsync(int id)
    {
        var account = await db.Accounts.FindAsync(id);
        return account is { Type: AccountType.Bank or AccountType.CreditCard } ? account : throw new LedgerException("Choose a bank account or credit card.");
    }

    private void Log(string user, string action, string summary) => db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = user, Action = action, EntityType = "Bank", Summary = summary });
}
