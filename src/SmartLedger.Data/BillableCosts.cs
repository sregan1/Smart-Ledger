using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>
/// A line of an expense or a bill to be passed on to a customer.  It has its own record because those lines are
/// replaced on every edit.  The cost stays in its own category; what's billed becomes reimbursed expense income.
/// </summary>
public class BillableCost
{
    public int Id { get; set; }
    /// <summary>The expense it's on.  A cost is on an expense or a bill, never both.</summary>
    public int? ExpenseId { get; set; }
    public Expense? Expense { get; set; }
    public int? VendorBillId { get; set; }
    public VendorBill? VendorBill { get; set; }
    public int LineNumber { get; set; }
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public int? ProjectId { get; set; }
    public Project? Project { get; set; }
    public long CostCents { get; set; }
    /// <summary>Percent added, scaled by 10,000.</summary>
    public long MarkupE4 { get; set; }
    public long BillCents { get; set; }
    /// <summary>The one invoice this is on.  While it's set, the cost is locked.</summary>
    public int? InvoiceId { get; set; }
    public SalesDocument? Invoice { get; set; }
    public int? InvoiceLine { get; set; }

    public LedgerTransaction Entry() => Expense?.Transaction ?? VendorBill!.Transaction;
    public Vendor? Vendor() => Expense is not null ? Expense.Vendor : VendorBill!.Vendor;
    /// <summary>What the line itself says, or the note on the whole thing, or its category.</summary>
    public string What()
    {
        var (said, category) = Expense is not null ? Expense.Lines.Where(l => l.LineNumber == LineNumber).Select(l => (l.Description, l.Account.Name)).Single() : VendorBill!.Lines.Where(l => l.LineNumber == LineNumber).Select(l => (l.Description, l.Account.Name)).Single();
        return said != "" ? said : Entry().Memo != "" ? Entry().Memo : category;
    }
}

/// <param name="Id">The existing record when editing, so that a cost already on an invoice stays linked.</param>
public record BillInput(int? Id, int CustomerId, decimal MarkupPercent);

/// <summary>A line that may be passed on to a customer.</summary>
public record BillableLine(decimal Amount, int? ProjectId, BillInput? Bill);

public static class BillableCosts
{
    public static long WithMarkup(long cents, decimal percent)
    {
        if (percent is < 0 or > 1000 || decimal.Round(percent, 4) != percent) throw new LedgerException("Enter a markup between 0% and 1,000%.");
        return Money.ToCents(decimal.Round(Money.FromCents(cents) * (1 + percent / 100m), 2, MidpointRounding.AwayFromZero));
    }

    public static Task SyncAsync(LedgerDb db, int expenseId, ExpenseInput input) => SyncAsync(db, expenseId, false, input.IsRefund, [.. input.Lines.Select(l => new BillableLine(l.Amount, l.ProjectId, l.Bill))]);
    public static Task SyncAsync(LedgerDb db, int billId, VendorBillInput input) => SyncAsync(db, billId, true, input.IsCredit, [.. input.Lines.Select(l => new BillableLine(l.Amount, l.ProjectId, l.Bill))]);

    /// <summary>What's being passed on from one expense or bill.</summary>
    public static IQueryable<BillableCost> Of(LedgerDb db, int entryId) => db.BillableCosts.Where(c => c.ExpenseId == entryId || c.VendorBillId == entryId);

    /// <summary>Makes the billable costs of an expense or bill match its lines.  Call it once that is saved.</summary>
    private static async Task SyncAsync(LedgerDb db, int entryId, bool isVendorBill, bool isMoneyBack, List<BillableLine> lines)
    {
        var old = await Of(db, entryId).Include(c => c.Invoice).ThenInclude(i => i!.Transaction).ToListAsync();
        var kept = new HashSet<int>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i] is not { Bill: { } bill } line) continue;
            if (isMoneyBack) throw new LedgerException("Money that came back to you can't be billed to a customer.");
            var cents = Money.ToCents(line.Amount);
            if (cents <= 0) throw new LedgerException("Only an amount above zero can be billed to a customer.");
            if (!await db.Customers.AnyAsync(c => c.Id == bill.CustomerId)) throw new LedgerException("Choose the customer to bill for this cost.");
            await ProjectService.CheckAsync(db, [line.ProjectId], bill.CustomerId);
            var amount = WithMarkup(cents, bill.MarkupPercent);
            var cost = bill.Id is null ? new BillableCost { ExpenseId = isVendorBill ? null : entryId, VendorBillId = isVendorBill ? entryId : null } : old.SingleOrDefault(c => c.Id == bill.Id) ?? throw new StaleRecordException();
            if (bill.Id is { } id && !kept.Add(id)) throw new LedgerException("The same cost can't be billed twice.");
            if (cost.InvoiceId is not null && (cost.CustomerId, cost.ProjectId, cost.CostCents, cost.BillCents) != (bill.CustomerId, line.ProjectId, cents, amount)) throw OnInvoice(cost);
            (cost.LineNumber, cost.CustomerId, cost.ProjectId, cost.CostCents, cost.MarkupE4, cost.BillCents) = (i + 1, bill.CustomerId, line.ProjectId, cents, Money.ToE4(bill.MarkupPercent), amount);
            if (bill.Id is null) db.BillableCosts.Add(cost);
        }
        foreach (var gone in old.Where(c => !kept.Contains(c.Id)))
        {
            if (gone.InvoiceId is not null) throw OnInvoice(gone);
            db.BillableCosts.Remove(gone);
        }
        await db.SaveChangesAsync();
    }

    /// <summary>Lets go of everything an expense or bill passes on, when it's voided.</summary>
    public static async Task RemoveAsync(LedgerDb db, int entryId)
    {
        var costs = await Of(db, entryId).Include(c => c.Invoice).ThenInclude(i => i!.Transaction).ToListAsync();
        if (costs.FirstOrDefault(c => c.InvoiceId is not null) is { } billed) throw new LedgerException($"Part of this {(billed.VendorBillId is null ? "expense" : "bill")} is on invoice {billed.Invoice!.Transaction.Number}.  Take it off the invoice first.");
        db.BillableCosts.RemoveRange(costs);
    }

    private static LedgerException OnInvoice(BillableCost cost) => new($"{Money.Format(cost.CostCents)} of this {(cost.VendorBillId is null ? "expense" : "bill")} is on invoice {cost.Invoice!.Transaction.Number}, so it can't change.  Take it off the invoice first.");
}
