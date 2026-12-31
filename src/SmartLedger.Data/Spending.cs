using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>Someone you pay.</summary>
public class Vendor
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Address { get; set; } = "";
    public string Notes { get; set; } = "";
    /// <summary>Category filled in on new expenses.</summary>
    public int? AccountId { get; set; }
    public Account? Account { get; set; }
    /// <summary>May need a 1099 form at year end.</summary>
    public bool Is1099 { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Money spent from a bank account or on a credit card.</summary>
public class Expense
{
    /// <summary>Same as the ledger transaction's Id.</summary>
    public int Id { get; set; }
    public LedgerTransaction Transaction { get; set; } = null!;
    public int? VendorId { get; set; }
    public Vendor? Vendor { get; set; }
    /// <summary>The bank account or credit card it was paid from.</summary>
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    /// <summary>Money coming back, such as a returned purchase.</summary>
    public bool IsRefund { get; set; }
    /// <summary>You said this one never had a receipt.</summary>
    public bool NoReceipt { get; set; }
    public long Cents { get; set; }
    public List<ExpenseLine> Lines { get; set; } = [];
}

public class ExpenseLine
{
    public int Id { get; set; }
    public int ExpenseId { get; set; }
    public int LineNumber { get; set; }
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public string Description { get; set; } = "";
    public long Cents { get; set; }
    public int? ProjectId { get; set; }
    public Project? Project { get; set; }
}

/// <summary>Money moved between your own accounts, including paying off a credit card.  It is never income or spending.</summary>
public class Transfer
{
    /// <summary>Same as the ledger transaction's Id.</summary>
    public int Id { get; set; }
    public LedgerTransaction Transaction { get; set; } = null!;
    public int FromAccountId { get; set; }
    public Account From { get; set; } = null!;
    public int ToAccountId { get; set; }
    public Account To { get; set; } = null!;
    public long Cents { get; set; }
}

/// <summary>A receipt or other file kept with a transaction.  Stored in the books so that backups include it.</summary>
public class Attachment
{
    public int Id { get; set; }
    public int TransactionId { get; set; }
    public LedgerTransaction Transaction { get; set; } = null!;
    public string Name { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long Size { get; set; }
    public DateTime AddedAt { get; set; }
    public byte[] Data { get; set; } = [];
}

public record VendorInput(string Name, string Email, string Phone, string Address, string Notes, int? AccountId, bool Is1099, bool IsActive = true);
public record ExpenseLineInput(int AccountId, string Description, decimal Amount, int? ProjectId = null, BillInput? Bill = null);
public record ExpenseInput(DateOnly Date, int? VendorId, int AccountId, bool IsRefund, string Reference, string Memo, IReadOnlyList<ExpenseLineInput> Lines, int Version = 0, string? OverrideReason = null);
public record TransferInput(DateOnly Date, int FromAccountId, int ToAccountId, decimal Amount, string Reference, string Memo, int Version = 0, string? OverrideReason = null);

/// <summary>Expenses, transfers, and receipts.  All money goes through <see cref="LedgerService"/>.</summary>
public class SpendingService(LedgerDb db, LedgerService ledger)
{
    public const int MaxAttachmentBytes = 10 * 1024 * 1024;

    public async Task<List<EffectLine>> PreviewAsync(ExpenseInput input) => await ledger.PreviewAsync(await PrepareAsync(input));
    public async Task<List<EffectLine>> PreviewAsync(TransferInput input) => await ledger.PreviewAsync(await PrepareAsync(input));

    public Task<int> CreateAsync(ExpenseInput input, string user) => CreateAsync(input, user, null);

    /// <param name="schedule">The recurring expense and due date it's for, when that's already known.</param>
    internal Task<int> CreateAsync(ExpenseInput input, string user, (int Id, DateOnly Date)? schedule) => ledger.InTransactionAsync(async () =>
    {
        var entry = await ledger.PostAsync(await PrepareAsync(input), user, input.OverrideReason, new(null, Describe(input)));
        var expense = new Expense { Id = entry.Id };
        Fill(expense, input);
        db.Expenses.Add(expense);
        await db.SaveChangesAsync();
        await BillableCosts.SyncAsync(db, entry.Id, input);
        if (schedule is var (recurring, due))
        {
            db.RecurringExpenseRuns.Add(new() { RecurringExpenseId = recurring, Date = due, ExpenseId = entry.Id });
            await db.SaveChangesAsync();
        }
        else await RecurringExpenseService.LinkAsync(db, expense, input.Date);
        return entry.Id;
    });

    public Task<int> UpdateAsync(int id, ExpenseInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var expense = await db.Expenses.Include(e => e.Lines).SingleOrDefaultAsync(e => e.Id == id) ?? throw new RecordNotFoundException("expense");
        var draft = await PrepareAsync(input);
        var before = Describe(expense);
        db.RemoveRange(expense.Lines);
        expense.Lines = [];
        Fill(expense, input);
        await ledger.UpdateAsync(id, input.Version, draft, user, input.OverrideReason, new(before, Describe(input)));
        await BillableCosts.SyncAsync(db, id, input);
        return id;
    });

    public Task<int> VoidAsync(int id, int version, string user, string? overrideReason) => ledger.InTransactionAsync(async () =>
    {
        var costs = await db.BillableCosts.Include(c => c.Invoice).ThenInclude(i => i!.Transaction).Where(c => c.ExpenseId == id).ToListAsync();
        if (costs.FirstOrDefault(c => c.InvoiceId is not null) is { } billed) throw new LedgerException($"Part of this expense is on invoice {billed.Invoice!.Transaction.Number}.  Take it off the invoice first.");
        db.BillableCosts.RemoveRange(costs);
        // Its schedule goes back to waiting for the real charge.
        db.RecurringExpenseRuns.RemoveRange(await db.RecurringExpenseRuns.Where(r => r.ExpenseId == id && r.Recurring.WaitForBank).ToListAsync());
        return (await ledger.VoidAsync(id, version, TransactionType.Expense, user, overrideReason)).Id;
    });

    public Task<int> CreateAsync(TransferInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var entry = await ledger.PostAsync(await PrepareAsync(input), user, input.OverrideReason);
        db.Transfers.Add(new Transfer { Id = entry.Id, FromAccountId = input.FromAccountId, ToAccountId = input.ToAccountId, Cents = Money.ToCents(input.Amount) });
        await db.SaveChangesAsync();
        return entry.Id;
    });

    public Task<int> UpdateAsync(int id, TransferInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var transfer = await db.Transfers.FindAsync(id) ?? throw new RecordNotFoundException("transfer");
        var draft = await PrepareAsync(input);
        (transfer.FromAccountId, transfer.ToAccountId, transfer.Cents) = (input.FromAccountId, input.ToAccountId, Money.ToCents(input.Amount));
        await ledger.UpdateAsync(id, input.Version, draft, user, input.OverrideReason);
        return id;
    });

    public async Task<int> VoidTransferAsync(int id, int version, string user, string? overrideReason) => (await ledger.VoidAsync(id, version, TransactionType.Transfer, user, overrideReason)).Id;

    private async Task<EntryDraft> PrepareAsync(ExpenseInput input)
    {
        if (await TypeOfAsync(input.AccountId) is not (AccountType.Bank or AccountType.CreditCard)) throw new LedgerException("Choose the bank account or credit card it was paid from.");
        if (input.VendorId is not null && !await db.Vendors.AnyAsync(v => v.Id == input.VendorId)) throw new LedgerException("Choose who was paid from the list.");
        CheckReference(input.Reference);
        await ProjectService.CheckAsync(db, input.Lines.Select(l => l.ProjectId), null);
        if (input.Lines.Count == 0) throw new LedgerException("Add at least one line saying what the money was for.");
        var ids = input.Lines.Select(l => l.AccountId).Distinct().ToList();
        var categories = await db.Accounts.Where(a => ids.Contains(a.Id)).ToListAsync();
        if (categories.Count != ids.Count) throw new LedgerException("Choose a category for every line.");
        var wrong = categories.FirstOrDefault(a => a.Type is AccountType.Bank or AccountType.CreditCard);
        if (wrong is not null) throw new LedgerException($"{wrong.Name} is one of your own accounts, so moving money to it isn't an expense.  Record a transfer instead.");

        if (categories.Any(a => a.Type == AccountType.AccountsPayable) && (await BillService.OpenAsync(db)).FirstOrDefault(b => !b.IsCredit && b.VendorId == input.VendorId) is { } bill)
            throw new LedgerException($"You have an unpaid bill from {bill.Vendor}.  Open Bills and pay it there, so it's marked as paid.");

        var total = input.Lines.Sum(l => Money.ToCents(l.Amount));
        if (total <= 0) throw new LedgerException(input.IsRefund ? "A refund must total more than zero." : "An expense must total more than zero.  If money came back to you, mark it as a refund.");
        var sign = input.IsRefund ? -1 : 1;
        return new(TransactionType.Expense, input.Date, input.Reference, input.Memo,
            [new(input.AccountId, -sign * total), .. input.Lines.Select(l => new PostingLine(l.AccountId, sign * Money.ToCents(l.Amount), l.Description))]);
    }

    private async Task<EntryDraft> PrepareAsync(TransferInput input)
    {
        if (input.FromAccountId == input.ToAccountId) throw new LedgerException("Choose two different accounts.");
        var types = new[] { await TypeOfAsync(input.FromAccountId), await TypeOfAsync(input.ToAccountId) };
        if (types.Any(t => t is null)) throw new LedgerException("Choose both accounts.");
        if (types.Any(t => AccountRules.IsProfitAndLoss(t!.Value))) throw new LedgerException("A transfer only moves money between your own accounts.  To record spending, use an expense.");
        if (!types.Any(t => t is AccountType.Bank or AccountType.CreditCard)) throw new LedgerException("One side has to be a bank account or credit card.  For anything else, use a journal entry.");
        CheckReference(input.Reference);
        var cents = Money.ToCents(input.Amount);
        if (cents <= 0) throw new LedgerException("Enter an amount greater than zero.");
        return new(TransactionType.Transfer, input.Date, input.Reference, input.Memo, [new(input.ToAccountId, cents), new(input.FromAccountId, -cents)]);
    }

    private Task<AccountType?> TypeOfAsync(int id) => db.Accounts.Where(a => a.Id == id).Select(a => (AccountType?)a.Type).SingleOrDefaultAsync();
    private static void CheckReference(string reference) { if (reference.Trim().Length > 40) throw new LedgerException("That reference is too long.  Use 40 characters or fewer."); }

    private static void Fill(Expense expense, ExpenseInput input)
    {
        (expense.VendorId, expense.AccountId, expense.IsRefund, expense.Cents) = (input.VendorId, input.AccountId, input.IsRefund, input.Lines.Sum(l => Money.ToCents(l.Amount)));
        expense.Lines.AddRange(input.Lines.Select((l, i) => new ExpenseLine { LineNumber = i + 1, AccountId = l.AccountId, Description = l.Description.Trim(), Cents = Money.ToCents(l.Amount), ProjectId = l.ProjectId }));
    }

    private static object Describe(Expense e) => new { e.VendorId, e.IsRefund, Projects = e.Lines.OrderBy(l => l.LineNumber).Select(l => l.ProjectId).ToList() };
    private static object Describe(ExpenseInput e) => new { e.VendorId, e.IsRefund, Projects = e.Lines.Select(l => l.ProjectId).ToList(), Billed = e.Lines.Select(l => l.Bill).ToList() };

    /// <summary>Refuses anything that isn't a PDF or a photo, and tidies its name.</summary>
    public static (string Name, string Type) CheckFile(string name, byte[] data)
    {
        if (data.Length == 0) throw new LedgerException("That file is empty.");
        if (data.Length > MaxAttachmentBytes) throw new LedgerException("That file is larger than 10 MB.  Try a smaller scan or photo.");
        // Judge by content, not by the name, so nothing that could run a script is ever stored.
        var type = data.AsSpan().StartsWith("%PDF-"u8) ? "application/pdf"
            : data.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) ? "image/png"
            : data.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "image/jpeg"
            : throw new LedgerException("Attach a PDF, JPEG, or PNG file.");
        name = string.Concat(Path.GetFileName(name.Trim()).Where(c => !char.IsControl(c)));
        return (name.Length is 0 or > 200 ? "Receipt" : name, type);
    }

    public async Task<int> AttachAsync(int transactionId, string name, byte[] data, string user)
    {
        (name, var type) = CheckFile(name, data);
        if (!await db.Transactions.AnyAsync(t => t.Id == transactionId)) throw new RecordNotFoundException("transaction");
        var attachment = new Attachment { TransactionId = transactionId, Name = name, ContentType = type, Size = data.Length, AddedAt = DateTime.UtcNow, Data = data };
        db.Attachments.Add(attachment);
        await LogAsync(user, "Attached", transactionId, attachment.Name);
        return attachment.Id;
    }

    public async Task DetachAsync(int id, string user)
    {
        var attachment = await db.Attachments.FindAsync(id) ?? throw new RecordNotFoundException("file");
        db.Attachments.Remove(attachment);
        await LogAsync(user, "Removed file", attachment.TransactionId, attachment.Name);
    }

    private async Task LogAsync(string user, string action, int transactionId, string name)
    {
        var type = await db.Transactions.Where(t => t.Id == transactionId).Select(t => t.Type).SingleAsync();
        db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = user, Action = action, EntityType = type.ToString(), EntityId = transactionId, Summary = name });
        await db.SaveChangesAsync();
    }
}
