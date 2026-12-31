using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>Unused credit given back to a customer as money.  It uses up the credit the same way an invoice would.</summary>
public class CustomerRefund
{
    /// <summary>Same as the ledger transaction's Id.</summary>
    public int Id { get; set; }
    public LedgerTransaction Transaction { get; set; } = null!;
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public PaymentMethod Method { get; set; }
    public long Cents { get; set; }
    /// <summary>The bank account or card it was paid from.</summary>
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
}

/// <param name="CreditId">The payment or credit memo with money left on it.</param>
public record RefundInput(int CreditId, DateOnly Date, decimal Amount, PaymentMethod Method, string Reference, int AccountId, string Memo, string? OverrideReason = null);

public class RefundService(LedgerDb db, LedgerService ledger)
{
    public async Task<List<EffectLine>> PreviewAsync(RefundInput input) => await ledger.PreviewAsync((await PrepareAsync(input)).Draft);

    public Task<int> CreateAsync(RefundInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var (draft, customerId) = await PrepareAsync(input);
        var cents = Money.ToCents(input.Amount);
        var entry = await ledger.PostAsync(draft, user, input.OverrideReason, new(null, new { input.CreditId, customerId, Method = input.Method.ToString(), cents }));
        db.Refunds.Add(new CustomerRefund { Id = entry.Id, CustomerId = customerId, Method = input.Method, Cents = cents, AccountId = input.AccountId });
        db.Applications.Add(new Application { SourceId = input.CreditId, RefundId = entry.Id, Date = input.Date, Cents = cents });
        await db.SaveChangesAsync();
        return entry.Id;
    });

    /// <summary>The credit goes back to being unused.</summary>
    public Task<int> VoidAsync(int id, int version, string user, string? overrideReason) => ledger.InTransactionAsync(async () =>
    {
        db.Applications.RemoveRange(await db.Applications.Where(a => a.RefundId == id).ToListAsync());
        return (await ledger.VoidAsync(id, version, TransactionType.Refund, user, overrideReason)).Id;
    });

    private async Task<(EntryDraft Draft, int CustomerId)> PrepareAsync(RefundInput input)
    {
        var credit = await db.Payments.Where(p => p.Id == input.CreditId).Select(p => new { p.CustomerId, p.Cents, p.Transaction.Date, p.Transaction.IsVoid }).SingleOrDefaultAsync()
            ?? await db.Sales.Where(s => s.Id == input.CreditId && s.Transaction.Type == TransactionType.CreditMemo).Select(s => new { s.CustomerId, Cents = s.TotalCents, s.Transaction.Date, s.Transaction.IsVoid }).SingleOrDefaultAsync()
            ?? throw new RecordNotFoundException("credit");
        if (credit.IsVoid) throw new LedgerException("That credit is void, so there's nothing to refund.");
        if (!Enum.IsDefined(input.Method)) throw new LedgerException("Choose how you paid it back.");
        if (input.Reference.Trim().Length > 40) throw new LedgerException("That reference is too long.  Use 40 characters or fewer.");
        if (input.Date < credit.Date) throw new LedgerException($"The refund can't be dated before the credit, {credit.Date:MMMM d, yyyy}.");
        var cents = Money.ToCents(input.Amount);
        if (cents <= 0) throw new LedgerException("Enter an amount greater than zero.");
        var left = credit.Cents - await db.Applications.Where(a => a.SourceId == input.CreditId).SumAsync(a => a.Cents);
        if (cents > left) throw new LedgerException($"Only {Money.Format(left)} of this credit is unused, so you can't refund more than that.");
        if (await db.Accounts.Where(a => a.Id == input.AccountId).Select(a => (AccountType?)a.Type).SingleOrDefaultAsync() is not (AccountType.Bank or AccountType.CreditCard)) throw new LedgerException("Choose the account you paid it from.");
        var receivable = await db.Accounts.Where(a => a.Role == SystemRole.AccountsReceivable).Select(a => a.Id).SingleAsync();
        return (new(TransactionType.Refund, input.Date, input.Reference, input.Memo, [new(receivable, cents), new(input.AccountId, -cents)]), credit.CustomerId);
    }
}
