using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>
/// An expense line to be passed on to a customer.  It has its own record because expense lines are replaced on
/// every edit.  The cost stays in its own category; what's billed becomes reimbursed expense income.
/// </summary>
public class BillableCost
{
    public int Id { get; set; }
    public int ExpenseId { get; set; }
    public Expense Expense { get; set; } = null!;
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
}

/// <param name="Id">The existing record when editing, so that a cost already on an invoice stays linked.</param>
public record BillInput(int? Id, int CustomerId, decimal MarkupPercent);

public static class BillableCosts
{
    public static long WithMarkup(long cents, decimal percent)
    {
        if (percent is < 0 or > 1000 || decimal.Round(percent, 4) != percent) throw new LedgerException("Enter a markup between 0% and 1,000%.");
        return Money.ToCents(decimal.Round(Money.FromCents(cents) * (1 + percent / 100m), 2, MidpointRounding.AwayFromZero));
    }

    /// <summary>Makes the billable costs of an expense match its lines.  Call it once the expense itself is saved.</summary>
    public static async Task SyncAsync(LedgerDb db, int expenseId, ExpenseInput input)
    {
        var old = await db.BillableCosts.Include(c => c.Invoice).ThenInclude(i => i!.Transaction).Where(c => c.ExpenseId == expenseId).ToListAsync();
        var kept = new HashSet<int>();
        for (var i = 0; i < input.Lines.Count; i++)
        {
            if (input.Lines[i] is not { Bill: { } bill } line) continue;
            if (input.IsRefund) throw new LedgerException("Money that came back to you can't be billed to a customer.");
            var cents = Money.ToCents(line.Amount);
            if (cents <= 0) throw new LedgerException("Only an amount above zero can be billed to a customer.");
            if (!await db.Customers.AnyAsync(c => c.Id == bill.CustomerId)) throw new LedgerException("Choose the customer to bill for this cost.");
            await ProjectService.CheckAsync(db, [line.ProjectId], bill.CustomerId);
            var amount = WithMarkup(cents, bill.MarkupPercent);
            var cost = bill.Id is null ? new BillableCost { ExpenseId = expenseId } : old.SingleOrDefault(c => c.Id == bill.Id) ?? throw new StaleRecordException();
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

    private static LedgerException OnInvoice(BillableCost cost) => new($"{Money.Format(cost.CostCents)} of this expense is on invoice {cost.Invoice!.Transaction.Number}, so it can't change.  Take it off the invoice first.");
}
