using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

public enum PaymentMethod { Check, Ach, Wire, Card, Cash, Other }

/// <summary>Money received from a customer.  Any part not applied to an invoice is credit they can use later.</summary>
public class CustomerPayment
{
    /// <summary>Same as the ledger transaction's Id.</summary>
    public int Id { get; set; }
    public LedgerTransaction Transaction { get; set; } = null!;
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public PaymentMethod Method { get; set; }
    public long Cents { get; set; }
    /// <summary>A bank account, or Undeposited Funds for checks waiting to go to the bank.</summary>
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    /// <summary>The bank deposit it went into, if it waited in Undeposited Funds.</summary>
    public int? DepositId { get; set; }
    public Deposit? Deposit { get; set; }
}

/// <summary>Payments taken to the bank together, so the books show the same single amount the bank does.</summary>
public class Deposit
{
    /// <summary>Same as the ledger transaction's Id.</summary>
    public int Id { get; set; }
    public LedgerTransaction Transaction { get; set; } = null!;
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public long Cents { get; set; }
    public List<CustomerPayment> Payments { get; set; } = [];
    public List<DepositLine> Other { get; set; } = [];
}

/// <summary>Something in a deposit besides customer payments, such as interest, or a fee as a negative amount.</summary>
public class DepositLine
{
    public int Id { get; set; }
    public int DepositId { get; set; }
    public int LineNumber { get; set; }
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public string Description { get; set; } = "";
    public long Cents { get; set; }
}

public record PaymentShare(int InvoiceId, decimal Amount);
public record PaymentInput(int CustomerId, DateOnly Date, decimal Amount, PaymentMethod Method, string Reference, int AccountId, string Memo,
    IReadOnlyList<PaymentShare> Applied, int Version = 0, string? OverrideReason = null);
public record DepositLineInput(int AccountId, string Description, decimal Amount);
public record DepositInput(DateOnly Date, int AccountId, string Memo, IReadOnlyList<int> PaymentIds, IReadOnlyList<DepositLineInput> Other, int Version = 0, string? OverrideReason = null);

/// <summary>Customer payments and bank deposits.  All money goes through <see cref="LedgerService"/>.</summary>
public class PaymentService(LedgerDb db, LedgerService ledger)
{
    public async Task<List<EffectLine>> PreviewAsync(PaymentInput input, int? id = null)
    {
        await CheckSharesAsync(input, id);
        return await ledger.PreviewAsync(await PrepareAsync(input));
    }

    public Task<int> CreateAsync(PaymentInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var draft = await PrepareAsync(input);
        var shares = await CheckSharesAsync(input, null);
        var reason = await ledger.CheckPeriodAsync(input.OverrideReason, [input.Date, .. shares.Select(s => s.Date)]);
        var entry = await ledger.PostAsync(draft, user, reason ?? input.OverrideReason, new(null, Describe(input)));
        var payment = new CustomerPayment { Id = entry.Id };
        Fill(payment, input);
        db.Payments.Add(payment);
        AddShares(entry.Id, shares);
        await db.SaveChangesAsync();
        await ledger.CheckHistoryAsync(entry.Id, input.Date, user, input.OverrideReason);
        return entry.Id;
    });

    /// <param name="asReceipt">True only when the sales receipt it belongs to has just changed.</param>
    public Task<int> UpdateAsync(int id, PaymentInput input, string user, bool asReceipt = false) => ledger.InTransactionAsync(async () =>
    {
        var payment = await LoadAsync(id);
        if (!asReceipt) await SalesReceiptService.CheckNotReceiptAsync(db, id);
        var draft = await PrepareAsync(input);
        if (payment.DepositId is not null && (payment.Cents != Money.ToCents(input.Amount) || payment.AccountId != input.AccountId || payment.Transaction.Date != input.Date))
            throw new LedgerException("This payment is part of a bank deposit, so its amount, date, and account can't change.  Take it out of the deposit first.");
        var shares = await CheckSharesAsync(input, id);
        var refunds = await db.Applications.Where(a => a.SourceId == id && a.RefundId != null).ToListAsync();
        if (refunds.Count > 0 && (payment.CustomerId != input.CustomerId || refunds.Any(r => r.Date < input.Date))) throw new LedgerException("Part of this payment was refunded, so its customer can't change, and its date can't be after the refund.");
        var old = await db.Applications.Where(a => a.SourceId == id && a.InvoiceId != null).ToListAsync();
        // Moving money between invoices can change income on either date.
        var reason = await ledger.CheckPeriodAsync(input.OverrideReason, [input.Date, .. old.Select(a => a.Date), .. shares.Select(s => s.Date)]);
        var before = Describe(payment, old);
        db.Applications.RemoveRange(old);
        await db.SaveChangesAsync();
        AddShares(id, shares);
        Fill(payment, input);
        await ledger.UpdateAsync(id, input.Version, draft, user, reason ?? input.OverrideReason, new(before, Describe(input)));
        return id;
    });

    public Task<int> VoidAsync(int id, int version, string user, string? overrideReason, bool asReceipt = false) => ledger.InTransactionAsync(async () =>
    {
        var payment = await LoadAsync(id);
        if (!asReceipt) await SalesReceiptService.CheckNotReceiptAsync(db, id);
        if (payment.DepositId is not null) throw new LedgerException("This payment is part of a bank deposit.  Take it out of the deposit first, then void it.");
        var applied = await db.Applications.Where(a => a.SourceId == id).ToListAsync();
        if (applied.Any(a => a.RefundId != null)) throw new LedgerException("Part of this payment was refunded.  Void the refund first.");
        await ledger.CheckPeriodAsync(overrideReason, [.. applied.Select(a => a.Date)]);
        var before = Describe(payment, applied);
        db.Applications.RemoveRange(applied);
        await ledger.VoidAsync(id, version, TransactionType.Payment, user, overrideReason, new(before, null));
        return id;
    });

    public async Task<List<EffectLine>> PreviewDepositAsync(DepositInput input, int? id = null) => await ledger.PreviewAsync((await PrepareAsync(input, id)).Draft);

    public Task<int> CreateDepositAsync(DepositInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var (draft, payments) = await PrepareAsync(input, null);
        var entry = await ledger.PostAsync(draft, user, input.OverrideReason, new(null, Describe(input)));
        var deposit = new Deposit { Id = entry.Id };
        Fill(deposit, input, draft);
        db.Deposits.Add(deposit);
        foreach (var p in payments) p.DepositId = entry.Id;
        await db.SaveChangesAsync();
        return entry.Id;
    });

    public Task<int> UpdateDepositAsync(int id, DepositInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var deposit = await LoadDepositAsync(id);
        var (draft, payments) = await PrepareAsync(input, id);
        var before = Describe(deposit);
        foreach (var p in deposit.Payments.ToList()) p.DepositId = null;
        db.RemoveRange(deposit.Other);
        deposit.Other = [];
        await db.SaveChangesAsync();
        foreach (var p in payments) p.DepositId = id;
        Fill(deposit, input, draft);
        await ledger.UpdateAsync(id, input.Version, draft, user, input.OverrideReason, new(before, Describe(input)));
        return id;
    });

    /// <summary>Voids the deposit.  Its payments go back to waiting for the bank.</summary>
    public Task<int> VoidDepositAsync(int id, int version, string user, string? overrideReason) => ledger.InTransactionAsync(async () =>
    {
        var deposit = await LoadDepositAsync(id);
        var before = Describe(deposit);
        foreach (var p in deposit.Payments.ToList()) p.DepositId = null;
        await ledger.VoidAsync(id, version, TransactionType.Deposit, user, overrideReason, new(before, null));
        return id;
    });

    private async Task<CustomerPayment> LoadAsync(int id) => await db.Payments.Include(p => p.Transaction).SingleOrDefaultAsync(p => p.Id == id) ?? throw new RecordNotFoundException("payment");
    private async Task<Deposit> LoadDepositAsync(int id) =>
        await db.Deposits.Include(d => d.Transaction).Include(d => d.Payments).Include(d => d.Other).SingleOrDefaultAsync(d => d.Id == id) ?? throw new RecordNotFoundException("deposit");

    internal async Task<EntryDraft> PrepareAsync(PaymentInput input)
    {
        if (!await db.Customers.AnyAsync(c => c.Id == input.CustomerId)) throw new LedgerException("Choose the customer who paid.");
        if (!Enum.IsDefined(input.Method)) throw new LedgerException("Choose how they paid.");
        if (input.Reference.Trim().Length > 40) throw new LedgerException("That reference is too long.  Use 40 characters or fewer.");
        var cents = Money.ToCents(input.Amount);
        if (cents <= 0) throw new LedgerException("Enter the amount you received.");
        var account = await db.Accounts.FindAsync(input.AccountId);
        if (account is null || (account.Type != AccountType.Bank && account.Role != SystemRole.UndepositedFunds)) throw new LedgerException("Choose the bank account it went into, or Undeposited Funds.");
        var receivable = await db.Accounts.Where(a => a.Role == SystemRole.AccountsReceivable).Select(a => a.Id).SingleAsync();
        return new(TransactionType.Payment, input.Date, input.Reference, input.Memo, [new(input.AccountId, cents), new(receivable, -cents)]);
    }

    /// <summary>Checks each invoice being paid, and works out when each part counts.</summary>
    private async Task<List<(int InvoiceId, DateOnly Date, long Cents)>> CheckSharesAsync(PaymentInput input, int? id)
    {
        if (input.Applied.GroupBy(a => a.InvoiceId).Any(g => g.Count() > 1)) throw new LedgerException("Each invoice can be listed only once.");
        var result = new List<(int, DateOnly, long)>();
        foreach (var share in input.Applied)
        {
            var cents = Money.ToCents(share.Amount);
            if (cents == 0) continue;
            var invoice = await db.Sales.Include(s => s.Transaction).SingleOrDefaultAsync(s => s.Id == share.InvoiceId && s.Transaction.Type == TransactionType.Invoice) ?? throw new RecordNotFoundException("invoice");
            var number = invoice.Transaction.Number;
            if (cents < 0) throw new LedgerException($"The amount for invoice {number} can't be negative.");
            if (invoice.CustomerId != input.CustomerId) throw new LedgerException($"Invoice {number} belongs to a different customer.");
            if (invoice.Transaction.IsVoid) throw new LedgerException($"Invoice {number} is void.");
            var owed = invoice.TotalCents - await db.Applications.Where(a => a.InvoiceId == invoice.Id && a.SourceId != id).SumAsync(a => a.Cents);
            if (cents > owed) throw new LedgerException($"Invoice {number} has only {Money.Format(owed)} left to pay.");
            result.Add((invoice.Id, CountsOn(input.Date, invoice.Transaction.Date), cents));
        }
        var total = result.Sum(r => r.Item3);
        var received = Money.ToCents(input.Amount);
        if (total > received) throw new LedgerException($"You've applied {Money.Format(total)}, but the payment is only {Money.Format(received)}.");
        var refunded = id is null ? 0 : await db.Applications.Where(a => a.SourceId == id && a.RefundId != null).SumAsync(a => a.Cents);
        if (total + refunded > received) throw new LedgerException($"{Money.Format(refunded)} of this payment was refunded, so only {Money.Format(Math.Max(received - refunded, 0))} can go toward invoices.");
        return result;
    }

    /// <summary>Money counts when it was received, but never before the invoice existed.</summary>
    public static DateOnly CountsOn(DateOnly paid, DateOnly invoiced) => paid > invoiced ? paid : invoiced;

    private void AddShares(int id, List<(int InvoiceId, DateOnly Date, long Cents)> shares) =>
        db.Applications.AddRange(shares.Select(s => new Application { SourceId = id, InvoiceId = s.InvoiceId, Date = s.Date, Cents = s.Cents }));

    private static void Fill(CustomerPayment payment, PaymentInput input) =>
        (payment.CustomerId, payment.Method, payment.Cents, payment.AccountId) = (input.CustomerId, input.Method, Money.ToCents(input.Amount), input.AccountId);

    private async Task<(EntryDraft Draft, List<CustomerPayment> Payments)> PrepareAsync(DepositInput input, int? id)
    {
        if (await db.Accounts.Where(a => a.Id == input.AccountId).Select(a => (AccountType?)a.Type).SingleOrDefaultAsync() != AccountType.Bank) throw new LedgerException("Choose the bank account you deposited to.");
        var ids = input.PaymentIds.Distinct().ToList();
        if (ids.Count == 0 && input.Other.Count == 0) throw new LedgerException("Choose at least one payment to deposit.");
        var payments = await db.Payments.Include(p => p.Transaction).Include(p => p.Account).Where(p => ids.Contains(p.Id)).ToListAsync();
        if (payments.Count != ids.Count || payments.Any(p => p.Transaction.IsVoid || p.Account.Role != SystemRole.UndepositedFunds || (p.DepositId is not null && p.DepositId != id)))
            throw new LedgerException("One of those payments isn't waiting to be deposited any more.  Reload the page and try again.");
        if (payments.Any(p => p.Transaction.Date > input.Date)) throw new LedgerException("The deposit date can't be before a payment in it was received.");

        var otherIds = input.Other.Select(o => o.AccountId).Distinct().ToList();
        if (await db.Accounts.AnyAsync(a => otherIds.Contains(a.Id) && (a.Role == SystemRole.UndepositedFunds || a.Type == AccountType.AccountsReceivable || a.Id == input.AccountId)))
            throw new LedgerException("Money from customers has to be recorded as a payment first.  Then choose it in the list above.");
        if (input.Other.Any(o => Money.ToCents(o.Amount) == 0)) throw new LedgerException("Every line needs an amount other than zero.");

        var lines = new List<PostingLine>();
        if (payments.Count > 0) lines.Add(new(await db.Accounts.Where(a => a.Role == SystemRole.UndepositedFunds).Select(a => a.Id).SingleAsync(), -payments.Sum(p => p.Cents)));
        lines.AddRange(input.Other.Select(o => new PostingLine(o.AccountId, -Money.ToCents(o.Amount), o.Description)));
        var total = -lines.Sum(l => l.Cents);
        if (total <= 0) throw new LedgerException("A deposit must total more than zero.");
        lines.Insert(0, new(input.AccountId, total));
        return (new(TransactionType.Deposit, input.Date, "", input.Memo, lines), payments);
    }

    private static void Fill(Deposit deposit, DepositInput input, EntryDraft draft)
    {
        (deposit.AccountId, deposit.Cents) = (input.AccountId, draft.Lines[0].Cents);
        deposit.Other.AddRange(input.Other.Select((o, i) => new DepositLine { LineNumber = i + 1, AccountId = o.AccountId, Description = o.Description.Trim(), Cents = Money.ToCents(o.Amount) }));
    }

    private static object Describe(CustomerPayment p, List<Application> applied) =>
        new { p.CustomerId, Method = p.Method.ToString(), p.AccountId, p.Cents, Applied = applied.Select(a => new { a.InvoiceId, a.Cents, a.Date }).ToList() };
    private static object Describe(PaymentInput p) =>
        new { p.CustomerId, Method = p.Method.ToString(), p.AccountId, Cents = Money.ToCents(p.Amount), Applied = p.Applied.Where(a => a.Amount != 0).Select(a => new { a.InvoiceId, Cents = Money.ToCents(a.Amount), Date = (DateOnly?)null }).ToList() };
    private static object Describe(Deposit d) => new { d.AccountId, Payments = d.Payments.Select(p => p.Id).Order().ToList(), Other = d.Other.OrderBy(o => o.LineNumber).Select(o => new { o.AccountId, o.Description, o.Cents }).ToList() };
    private static object Describe(DepositInput d) => new { d.AccountId, Payments = d.PaymentIds.Distinct().Order().ToList(), Other = d.Other.Select(o => new { o.AccountId, o.Description, Cents = Money.ToCents(o.Amount) }).ToList() };
}
