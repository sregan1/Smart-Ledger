using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>
/// Money borrowed and paid back in parts.  What's owed is always the balance of its account, so this can't disagree with
/// the Balance Sheet.
/// </summary>
public class Loan
{
    public int Id { get; set; }
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "";
    /// <summary>Holds what's owed on this loan, and nothing else.</summary>
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public int InterestAccountId { get; set; }
    public int PaidFromAccountId { get; set; }
    public int? VendorId { get; set; }
    public Vendor? Vendor { get; set; }
    public long PaymentCents { get; set; }
    /// <summary>Thousandths of a percent a year, so 6.75% is 6750.</summary>
    public int RateThousandths { get; set; }
    public LoanInterest InterestBy { get; set; }
    public DateOnly FirstDue { get; set; }
    public string Notes { get; set; } = "";
    /// <summary>The lender's last statement that was compared.</summary>
    public DateOnly? CheckedOn { get; set; }
    public long CheckedCents { get; set; }

    public decimal Rate => RateThousandths / 1000m;
}

/// <summary>A payment recorded for a loan.  It's what ties an interest-only payment to its loan.</summary>
public class LoanPayment
{
    public int ExpenseId { get; set; }
    public Expense Expense { get; set; } = null!;
    public int LoanId { get; set; }
    public Loan Loan { get; set; } = null!;
}

/// <summary>The money arriving, if your books don't have it yet.</summary>
/// <param name="AccountId">The bank account it went to, or the equipment account if it paid for something directly.</param>
public record LoanStart(DateOnly Date, decimal Amount, int AccountId);
/// <param name="AccountId">Blank adds an account with the loan's name.</param>
/// <param name="Rate">A yearly percentage, such as 6.75.</param>
public record LoanInput(string Name, int? AccountId, int InterestAccountId, int PaidFromAccountId, int? VendorId, decimal Payment, decimal Rate, LoanInterest InterestBy, DateOnly NextDue, string Notes, LoanStart? Start = null, int Version = 0, string? OverrideReason = null);
public record LoanPaymentInput(DateOnly Date, int PaidFromAccountId, decimal Amount, decimal Interest, string Reference, string Memo, string? OverrideReason = null);
public record LoanStatementInput(DateOnly Date, decimal Owed, int Version);
/// <summary>How a payment divides.</summary>
/// <param name="Owed">Before the payment.</param>
/// <param name="Days">Since the last entry, when interest is counted by the day.</param>
/// <param name="Recent">Another payment within a few days, in case this one is already recorded.</param>
public record LoanSplit(decimal Owed, decimal Interest, decimal Principal, decimal Payoff, int? Days, DateOnly? Recent);
/// <param name="Change">What it did to the amount owed.</param>
/// <param name="NeedsInterest">A payment with no interest in it, though the loan has a rate.</param>
public record LoanEntry(int Id, TransactionType Type, DateOnly Date, string Description, decimal Change, decimal Interest, decimal Owed, bool IsPayment, bool NeedsInterest);
/// <param name="Difference">What the lender says, less what your books say.  Above zero, you owe more than your books show.</param>
public record LoanCheck(DateOnly Date, decimal Theirs, decimal Yours, decimal Difference);
public record LoanSummary(int Id, string Name, string Lender, decimal Owed, decimal Payment, decimal Rate, DateOnly? NextDue, DateOnly? PaidOff, LoanCheck? Check);
/// <param name="PaymentsLeft">Blank when it's paid off, or when the payments never catch up with the interest.</param>
public record LoanInfo(LoanSummary Summary, LoanInput Input, string AccountName, int? PaymentsLeft, decimal? InterestLeft, decimal InterestThisYear, IReadOnlyList<LoanEntry> Entries);

/// <summary>Loans and their payments.  A payment is an ordinary expense with two lines, so it can be changed or voided like any other.</summary>
public class LoanService(LedgerDb db, LedgerService ledger, SpendingService spending)
{
    private async Task<Loan> LoadAsync(int id) => await db.Loans.Include(l => l.Account).Include(l => l.Vendor).SingleOrDefaultAsync(l => l.Id == id) ?? throw new RecordNotFoundException("loan");

    public async Task<List<LoanInfo>> AllAsync(DateOnly today)
    {
        var result = new List<LoanInfo>();
        foreach (var loan in await db.Loans.AsNoTracking().Include(l => l.Account).Include(l => l.Vendor).OrderBy(l => l.Name).ToListAsync()) result.Add(await DescribeAsync(loan, today));
        return result;
    }

    public async Task<LoanInfo> GetAsync(int id, DateOnly today) => await DescribeAsync(await LoadAsync(id), today);

    private async Task<LoanInfo> DescribeAsync(Loan loan, DateOnly today)
    {
        var entries = await EntriesAsync(loan);
        var owed = entries.Count == 0 ? 0 : Money.ToCents(entries[^1].Owed);
        var due = NextDue(loan, entries);
        var outlook = owed > 0 ? Loans.Outlook(owed, loan.Rate, loan.InterestBy, loan.PaymentCents, due) : null;
        var yearStart = ReportService.FiscalYearStart(today, await db.Company.Select(c => c.FiscalYearStartMonth).SingleAsync());
        LoanCheck? check = null;
        if (loan.CheckedOn is { } on)
        {
            var yours = entries.LastOrDefault(e => e.Date <= on)?.Owed ?? 0;
            check = new(on, Money.FromCents(loan.CheckedCents), yours, Money.FromCents(loan.CheckedCents) - yours);
        }
        return new(new(loan.Id, loan.Name, loan.Vendor?.Name ?? "", Money.FromCents(owed), Money.FromCents(loan.PaymentCents), loan.Rate, owed > 0 ? due : null, outlook?.Last, check),
            new(loan.Name, loan.AccountId, loan.InterestAccountId, loan.PaidFromAccountId, loan.VendorId, Money.FromCents(loan.PaymentCents), loan.Rate, loan.InterestBy, due, loan.Notes, Version: loan.Version),
            loan.Account.Name, outlook?.Payments, outlook is null ? null : Money.FromCents(outlook.InterestCents),
            entries.Where(e => e.Date >= yearStart && e.Date <= today).Sum(e => e.Interest), entries);
    }

    private static DateOnly NextDue(Loan loan, IEnumerable<LoanEntry> entries) => Loans.NextDue(loan.FirstDue, entries.LastOrDefault(e => e.IsPayment)?.Date);

    /// <summary>Everything that changed what's owed, oldest first, read from the ledger itself.</summary>
    private async Task<List<LoanEntry>> EntriesAsync(Loan loan)
    {
        var paid = (await db.LoanPayments.Where(p => p.LoanId == loan.Id).Select(p => p.ExpenseId).ToListAsync()).ToHashSet();
        var rows = await db.Transactions.Where(t => !t.IsVoid && (paid.Contains(t.Id) || t.Lines.Any(l => l.AccountId == loan.AccountId))).OrderBy(t => t.Date).ThenBy(t => t.Id)
            .Select(t => new { t.Id, t.Type, t.Date, t.Memo, Cents = t.Lines.Where(l => l.AccountId == loan.AccountId).Sum(l => l.Cents), Interest = t.Lines.Where(l => l.AccountId == loan.InterestAccountId).Sum(l => l.Cents) }).ToListAsync();
        var names = await EntryNames.ForAsync(db, [.. rows.Select(r => r.Id)]);
        var (owed, result) = (0L, new List<LoanEntry>());
        foreach (var r in rows)
        {
            owed -= r.Cents;
            var isPayment = paid.Contains(r.Id) || (r.Cents > 0 && r.Type is TransactionType.Expense or TransactionType.Transfer or TransactionType.BillPayment);
            result.Add(new(r.Id, r.Type, r.Date, EntryNames.Describe(names.GetValueOrDefault(r.Id), r.Memo), Money.FromCents(-r.Cents), Money.FromCents(r.Interest), Money.FromCents(owed), isPayment,
                isPayment && loan.RateThousandths > 0 && r.Interest == 0));
        }
        return result;
    }

    public Task<int> SaveAsync(int? id, LoanInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var loan = id is null ? new Loan() : await LoadAsync(id.Value);
        if (id is not null && loan.Version != input.Version) throw new StaleRecordException();
        var name = input.Name.Trim();
        if (name.Length is 0 or > 100) throw new LedgerException("Enter a name of up to 100 characters.");
        if (await db.Loans.AnyAsync(l => l.Id != loan.Id && l.Name == name)) throw new LedgerException($"You already have a loan named {name}.");
        var payment = Money.ToCents(input.Payment);
        if (payment <= 0) throw new LedgerException("Enter the usual payment.");
        if (input.Rate is < 0 or > 100) throw new LedgerException("Enter the yearly rate as a percentage from 0 to 100, such as 6.75.");
        if (input.Rate * 1000 != Math.Truncate(input.Rate * 1000)) throw new LedgerException("Use up to three decimal places for the rate, such as 6.875.");
        if (!Enum.IsDefined(input.InterestBy)) throw new LedgerException("Choose how interest is worked out.");
        if (input.NextDue < new DateOnly(1980, 1, 1) || input.NextDue > DateOnly.FromDateTime(DateTime.Today).AddYears(50)) throw new LedgerException("Check when the next payment is due.");
        if (input.VendorId is not null && !await db.Vendors.AnyAsync(v => v.Id == input.VendorId)) throw new LedgerException("Choose the lender from your vendors.");
        var types = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id);
        if (!types.TryGetValue(input.InterestAccountId, out var interest) || AccountRules.ClassOf(interest.Type) != AccountClass.Expense) throw new LedgerException("Choose a cost account for the interest, such as Interest Expense.");
        if (!types.TryGetValue(input.PaidFromAccountId, out var from) || from.Type is not (AccountType.Bank or AccountType.CreditCard)) throw new LedgerException("Choose the account you pay it from.");
        if (id is null && input.AccountId is null)
        {
            if (types.Values.Any(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) throw new LedgerException($"You already have an account named {name}.  Choose it, or give the loan another name.");
            var account = new Account { Name = name, Number = Enumerable.Range(0, 400).Select(n => $"{2510 + n}").First(n => types.Values.All(a => a.Number != n)), Type = AccountType.LongTermLiability, Description = "What's still owed on this loan." };
            db.Accounts.Add(account);
            await db.SaveChangesAsync();
            db.Note(user, "Created", "Account", account.Id, $"Account {account.Name} (active)");
            loan.AccountId = account.Id;
        }
        else
        {
            var chosen = input.AccountId ?? loan.AccountId;
            if (!types.TryGetValue(chosen, out var owes) || owes.Type is not (AccountType.LongTermLiability or AccountType.CurrentLiability) || owes.Role != SystemRole.None) throw new LedgerException("Choose the account that holds what you owe on this loan.");
            if (await db.Loans.Where(l => l.Id != loan.Id && l.AccountId == chosen).Select(l => l.Name).FirstOrDefaultAsync() is { } other) throw new LedgerException($"{owes.Name} already belongs to {other}.  Each loan needs an account of its own, so its balance can be compared with the lender's.");
            loan.AccountId = chosen;
        }
        // The form shows the next date, not the first, so an unchanged one keeps a loan due on the 31st on the 31st.
        if (id is null || input.NextDue != NextDue(loan, await EntriesAsync(loan))) loan.FirstDue = input.NextDue;
        (loan.Name, loan.InterestAccountId, loan.PaidFromAccountId, loan.VendorId, loan.PaymentCents, loan.RateThousandths, loan.InterestBy, loan.Notes) = (name, input.InterestAccountId, input.PaidFromAccountId, input.VendorId, payment, (int)(input.Rate * 1000), input.InterestBy, input.Notes.Trim());
        if (id is null) db.Loans.Add(loan); else loan.Version++;
        await db.SaveChangesAsync();
        db.Note(user, id is null ? "Added" : "Changed", "Loan", loan.Id, $"{name}, {Money.Format(payment)} a month at {loan.Rate:0.###}%");
        await db.SaveChangesAsync();
        if (id is null && input.Start is { } start) await StartAsync(loan, start, types, user, input.OverrideReason);
        return loan.Id;
    });

    private async Task StartAsync(Loan loan, LoanStart start, Dictionary<int, Account> accounts, string user, string? overrideReason)
    {
        var (cents, memo) = (Money.ToCents(start.Amount), $"Borrowed: {loan.Name}");
        if (cents <= 0) throw new LedgerException("Enter how much you borrowed.");
        if (!accounts.TryGetValue(start.AccountId, out var went) || went.Type is not (AccountType.Bank or AccountType.FixedAsset) || ReportService.IsWriteOff(went)) throw new LedgerException("Choose where the money went: a bank account, or an equipment account if it paid for something directly.");
        if (went.Type == AccountType.Bank) await spending.CreateAsync(new TransferInput(start.Date, loan.AccountId, went.Id, start.Amount, "", memo, 0, overrideReason), user);
        else await ledger.PostAsync(new(TransactionType.Journal, start.Date, "", memo, [new(went.Id, cents, loan.Name), new(loan.AccountId, -cents, memo)]), user, overrideReason);
    }

    /// <summary>Takes it off the list.  Everything already recorded stays in your books.</summary>
    public Task DeleteAsync(int id, string user) => ledger.InTransactionAsync(async () =>
    {
        var loan = await LoadAsync(id);
        db.LoanPayments.RemoveRange(await db.LoanPayments.Where(p => p.LoanId == id).ToListAsync());
        db.Loans.Remove(loan);
        db.Note(user, "Deleted", "Loan", id, loan.Name);
        return await db.SaveChangesAsync();
    });

    /// <summary>Suggests how a payment on a date divides, from what was owed then.</summary>
    public async Task<LoanSplit> SplitAsync(int id, DateOnly date, decimal amount)
    {
        var loan = await LoadAsync(id);
        var entries = await EntriesAsync(loan);
        var (cents, before) = (Money.ToCents(amount), entries.LastOrDefault(e => e.Date <= date));
        var owed = before is null ? 0 : Money.ToCents(before.Owed);
        var days = before is null ? 0 : date.DayNumber - before.Date.DayNumber;
        var interest = Loans.Interest(owed, loan.Rate, loan.InterestBy, days);
        var mine = Math.Min(interest, Math.Max(cents, 0));
        return new(Money.FromCents(owed), Money.FromCents(mine), Money.FromCents(cents - mine), Money.FromCents(Math.Max(owed, 0) + interest), loan.InterestBy == LoanInterest.Daily ? days : null,
            entries.LastOrDefault(e => e.IsPayment && Math.Abs(e.Date.DayNumber - date.DayNumber) <= Loans.Near)?.Date);
    }

    public async Task<List<EffectLine>> PreviewAsync(int id, LoanPaymentInput input) => await spending.PreviewAsync(await PrepareAsync(await LoadAsync(id), input));

    public Task<int> PayAsync(int id, LoanPaymentInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var loan = await LoadAsync(id);
        var expense = await spending.CreateAsync(await PrepareAsync(loan, input), user);
        db.LoanPayments.Add(new() { ExpenseId = expense, LoanId = id });
        await db.SaveChangesAsync();
        return expense;
    });

    private async Task<ExpenseInput> PrepareAsync(Loan loan, LoanPaymentInput input)
    {
        var (total, interest) = (Money.ToCents(input.Amount), Money.ToCents(input.Interest));
        if (total <= 0) throw new LedgerException("Enter what you paid.");
        if (interest < 0) throw new LedgerException("Interest can't be less than zero.");
        if (interest > total) throw new LedgerException("The interest can't be more than the payment.");
        var principal = total - interest;
        var entries = await EntriesAsync(loan);
        // Counting later entries too, so a payment dated earlier can't take it below zero either.
        var owed = entries.Where(e => e.Date >= input.Date).Select(e => e.Owed).Append(entries.LastOrDefault(e => e.Date <= input.Date)?.Owed ?? 0).Min();
        if (principal > Money.ToCents(owed)) throw new LedgerException(owed <= 0 ? $"Your books don't show anything owed on {loan.Name} on that date.  Check the date, or when the loan started."
            : $"Your books show {Money.Format(Money.ToCents(owed))} owed, so {Money.Format(principal)} of principal is too much.  Compare your books with the lender's statement.");
        List<ExpenseLineInput> lines = [];
        if (principal > 0) lines.Add(new(loan.AccountId, "Principal", Money.FromCents(principal)));
        if (interest > 0) lines.Add(new(loan.InterestAccountId, "Interest", Money.FromCents(interest)));
        return new(input.Date, loan.VendorId, input.PaidFromAccountId, false, input.Reference, string.IsNullOrWhiteSpace(input.Memo) ? $"Loan payment: {loan.Name}" : input.Memo, lines, 0, input.OverrideReason);
    }

    public Task CompareAsync(int id, LoanStatementInput input, string user, DateOnly today) => ledger.InTransactionAsync(async () =>
    {
        var loan = await LoadAsync(id);
        if (loan.Version != input.Version) throw new StaleRecordException();
        var owed = Money.ToCents(input.Owed);
        if (owed < 0) throw new LedgerException("Enter what the statement says you still owe.");
        if (input.Date > today) throw new LedgerException("That statement date hasn't come yet.");
        (loan.CheckedOn, loan.CheckedCents) = (input.Date, owed);
        loan.Version++;
        db.Note(user, "Compared", "Loan", id, $"{loan.Name}: the lender says {Money.Format(owed)} on {input.Date:MMM d, yyyy}");
        return await db.SaveChangesAsync();
    });

    /// <summary>Moves the difference from the last comparison between interest and what's owed.</summary>
    public Task<int> CorrectAsync(int id, int version, string user, string? overrideReason) => ledger.InTransactionAsync(async () =>
    {
        var loan = await LoadAsync(id);
        if (loan.Version != version) throw new StaleRecordException();
        var check = (await DescribeAsync(loan, loan.CheckedOn ?? DateOnly.MinValue)).Summary.Check ?? throw new LedgerException("Compare it with a statement first.");
        var cents = Money.ToCents(check.Difference);
        if (cents == 0) throw new LedgerException("Your books already agree with that statement.");
        var memo = $"To match the lender's statement: {loan.Name}";
        return (await ledger.PostAsync(new(TransactionType.Journal, check.Date, "", memo, [new(loan.InterestAccountId, cents, memo), new(loan.AccountId, -cents, memo)]), user, overrideReason)).Id;
    });

    /// <summary>Loans with a payment due by a date that isn't in your books.</summary>
    public static async Task<List<LoanSummary>> DueAsync(LedgerDb db, DateOnly by)
    {
        if (!await db.Loans.AnyAsync()) return [];
        var ledger = new LedgerService(db);
        return [.. (await new LoanService(db, ledger, new(db, ledger)).AllAsync(by)).Select(l => l.Summary).Where(s => s.NextDue <= by)];
    }

    /// <summary>The loan a bank line looks like a payment on: the usual amount, near a date it's due or naming the lender.</summary>
    internal static Loan? For(IReadOnlyList<Loan> loans, BankLine line) => loans.Where(l => l.PaymentCents == -line.Cents)
        .Select(l => (Loan: l, IsNamed: IsNamed(l, line.Description))).Where(x => x.IsNamed || IsNearDue(x.Loan, line.Date)).OrderByDescending(x => x.IsNamed).Select(x => x.Loan).FirstOrDefault();

    internal static bool IsNamed(Loan loan, string description) => ReceiptText.ShareWord(description, loan.Name) || (loan.Vendor is { } lender && ReceiptText.ShareWord(description, lender.Name));

    private static bool IsNearDue(Loan loan, DateOnly date)
    {
        var due = Loans.NextDue(loan.FirstDue, date.AddDays(-2 * Loans.Near - 1));
        return Math.Abs(due.DayNumber - date.DayNumber) <= Loans.Near;
    }
}
