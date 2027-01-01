using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>The customer-facing part of an invoice or credit memo.  Its money lives in the ledger.</summary>
public class SalesDocument
{
    /// <summary>Same as the ledger transaction's Id.</summary>
    public int Id { get; set; }
    public LedgerTransaction Transaction { get; set; } = null!;
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    /// <summary>Name and address as they were when billed, so old invoices don't change when a customer moves.</summary>
    public string BillTo { get; set; } = "";
    public DateOnly DueDate { get; set; }
    public string TermName { get; set; } = "";
    public string Message { get; set; } = "";
    public string TaxName { get; set; } = "";
    /// <summary>Percent, scaled by 10,000.</summary>
    public long TaxPercentE4 { get; set; }
    public long TaxCents { get; set; }
    public long TotalCents { get; set; }
    public DateTime? SentAt { get; set; }
    /// <summary>The latest late-payment reminder sent or skipped, in days late.</summary>
    public int? RemindedDays { get; set; }
    /// <summary>Add a list of the time billed to the PDF.</summary>
    public bool ShowTime { get; set; }
    /// <summary>The estimate this invoice bills all or part of.</summary>
    public int? EstimateId { get; set; }
    public Estimate? Estimate { get; set; }
    /// <summary>Set for a sales receipt: the payment saved along with it.  See <see cref="SalesReceiptService"/>.</summary>
    public int? ReceiptPaymentId { get; set; }
    public CustomerPayment? ReceiptPayment { get; set; }
    /// <summary>The customer's purchase order number, so their office can match the invoice to it.</summary>
    public string PoNumber { get; set; } = "";
    /// <summary>Your own fields.  See <see cref="OwnValues"/>.</summary>
    public string Own { get; set; } = "";
    /// <summary>Where the customer can pay online.  Null follows the company's usual link, and blank shows none.</summary>
    public string? PayLink { get; set; }
    /// <summary>Set on a credit memo that gives up on what this invoice still owed.  See <see cref="UncollectedService"/>.</summary>
    public int? WritesOffId { get; set; }
    public SalesDocument? WritesOff { get; set; }
    public List<SalesLine> Lines { get; set; } = [];
}

public class SalesLine
{
    public int Id { get; set; }
    public int DocumentId { get; set; }
    public int LineNumber { get; set; }
    public int? ServiceId { get; set; }
    public Service? Service { get; set; }
    public string Description { get; set; } = "";
    public long QuantityE4 { get; set; }
    public long RateE4 { get; set; }
    public long Cents { get; set; }
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public bool Taxable { get; set; }
    public int? ProjectId { get; set; }
    public Project? Project { get; set; }
    public int? TagId { get; set; }
    public Tag? Tag { get; set; }
    /// <summary>Part of a project's fixed fee.</summary>
    public bool IsFee { get; set; }
    /// <summary>The line of the estimate this bills.  A line without one is extra work.</summary>
    public int? EstimateLine { get; set; }
}

/// <summary>Part of a payment or credit memo used to pay an invoice, or given back as a refund.</summary>
public class Application
{
    public int Id { get; set; }
    /// <summary>The payment or credit memo.</summary>
    public int SourceId { get; set; }
    public LedgerTransaction Source { get; set; } = null!;
    /// <summary>Exactly one of the invoice and the refund is set.</summary>
    public int? InvoiceId { get; set; }
    public SalesDocument? Invoice { get; set; }
    public int? RefundId { get; set; }
    public CustomerRefund? Refund { get; set; }
    /// <summary>Never earlier than the invoice or its source.</summary>
    public DateOnly Date { get; set; }
    public long Cents { get; set; }
}

/// <param name="IsFee">Bills part of the project's fixed fee.</param>
/// <param name="TimeIds">The time entries this line bills for.  Leaving one out puts it back to unbilled.</param>
/// <param name="CostIds">The billable costs this line passes on.</param>
public record SalesLineInput(int? ServiceId, string Description, decimal Quantity, decimal Rate, int AccountId, bool Taxable, int? ProjectId = null,
    bool IsFee = false, IReadOnlyList<int>? TimeIds = null, IReadOnlyList<int>? CostIds = null, int? EstimateLine = null, int? TagId = null);

/// <param name="Number">Blank to use the next number.</param>
/// <param name="Tax">See <see cref="SalesRules.Calculate"/>.</param>
/// <param name="PayLink">Leave out for the company's usual link, or blank for none.</param>
public record SalesInput(int CustomerId, string Number, DateOnly Date, DateOnly DueDate, string TermName, string BillTo, string Message,
    decimal TaxPercent, IReadOnlyList<SalesLineInput> Lines, int Version = 0, string? OverrideReason = null, bool ShowTime = false, int? EstimateId = null, decimal? Tax = null, string PoNumber = "", string? PayLink = null, Dictionary<int, string>? Own = null);

/// <summary>Invoices and credit memos.  All money goes through <see cref="LedgerService"/>.</summary>
public class SalesService(LedgerDb db, LedgerService ledger)
{
    public async Task<List<EffectLine>> PreviewAsync(TransactionType type, SalesInput input) =>
        await ledger.PreviewAsync((await PrepareAsync(type, input, [])).Draft);

    /// <summary>The document as it would be saved, for showing what the PDF will look like.  Nothing is saved.</summary>
    public async Task<SalesDocument> BuildAsync(TransactionType type, SalesInput input)
    {
        var (_, totals) = await PrepareAsync(type, input, []);
        var number = input.Number.Trim();
        var document = new SalesDocument { Transaction = new() { Type = type, Date = input.Date, Number = number == "" ? await NextNumberAsync(type) : number } };
        await FillAsync(document, input, totals);
        var names = await db.Services.AsNoTracking().ToDictionaryAsync(s => s.Id);
        foreach (var line in document.Lines.Where(l => l.ServiceId is not null)) line.Service = names[line.ServiceId!.Value];
        return document;
    }

    public Task<int> CreateAsync(TransactionType type, SalesInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var number = input.Number.Trim();
        input = input with { Number = number == "" ? await NextNumberAsync(type) : number };
        await CheckNumberAsync(type, input.Number, null);
        var (draft, totals) = await PrepareAsync(type, input, []);
        var document = new SalesDocument();
        await FillAsync(document, input, totals);
        var entry = await ledger.PostAsync(draft, user, input.OverrideReason, new(null, Describe(document)));
        document.Id = entry.Id;
        db.Sales.Add(document);
        await db.SaveChangesAsync();
        await BillingService.AttachAsync(db, type, document, input);
        await EstimateService.CheckInvoiceAsync(db, type, document);
        return entry.Id;
    });

    /// <param name="asReceipt">True only when the payment of a sales receipt is about to change along with it.</param>
    public Task<int> UpdateAsync(TransactionType type, int id, SalesInput input, string user, bool asReceipt = false) => ledger.InTransactionAsync(async () =>
    {
        var document = await LoadAsync(type, id);
        CheckReceipt(document, asReceipt);
        if (document.WritesOffId is not null) throw new LedgerException("A write-off can't be changed.  Undo it, then write the invoice off again.");
        await UncollectedService.CheckNotWrittenOffAsync(db, id);
        input = input with { Number = input.Number.Trim() };
        if (input.Number == "") throw new LedgerException("Enter a number.");
        await CheckNumberAsync(type, input.Number, id);
        var (draft, totals) = await PrepareAsync(type, input, [.. document.Lines.Select(l => l.AccountId)]);

        var used = await UsesOf(id).Where(a => document.ReceiptPaymentId == null || a.SourceId != document.ReceiptPaymentId).ToListAsync();
        if (used.Count > 0)
        {
            if (document.CustomerId != input.CustomerId) throw new LedgerException("The customer can't change once payments or credits are applied.  Remove those first.");
            var applied = used.Sum(a => a.Cents);
            if (totals.TotalCents < applied) throw new LedgerException($"{Money.Format(applied)} is already applied, so the total can't be less than that.  Remove the payment or credit first.");
            if (used.Any(a => a.Date < input.Date)) throw new LedgerException($"A payment or credit was applied on {used.Min(a => a.Date):MMMM d, yyyy}, so the date can't be later than that.");
        }

        var before = Describe(document);
        db.RemoveRange(document.Lines);
        document.Lines = [];
        await FillAsync(document, input, totals);
        await ledger.UpdateAsync(id, input.Version, draft, user, input.OverrideReason, new(before, Describe(document)));
        await BillingService.AttachAsync(db, type, document, input);
        await EstimateService.CheckInvoiceAsync(db, type, document);
        return id;
    });

    /// <summary>Voids the document.  Anything applied to it is released, so a payment stays on the books as unused credit.</summary>
    public Task<int> VoidAsync(TransactionType type, int id, int version, string user, string? overrideReason, bool asReceipt = false) => ledger.InTransactionAsync(async () =>
    {
        var document = await LoadAsync(type, id);
        CheckReceipt(document, asReceipt);
        await UncollectedService.CheckNotWrittenOffAsync(db, id);
        var used = await UsesOf(id).ToListAsync();
        if (used.Any(a => a.RefundId != null)) throw new LedgerException("Part of this was refunded.  Void the refund first.");
        await ledger.CheckPeriodAsync(overrideReason, [.. used.Select(a => a.Date)]);
        var released = used.Select(a => new { a.SourceId, a.InvoiceId, a.Date, a.Cents }).ToList();
        db.Applications.RemoveRange(used);
        await BillingService.ReleaseAsync(db, id);
        await ledger.VoidAsync(id, version, type, user, overrideReason, new(new { Document = Describe(document), Applied = released }, null));
        return id;
    });

    public Task MarkSentAsync(int id, bool sent, string user) => ledger.InTransactionAsync(async () =>
    {
        var document = await LoadAsync(TransactionType.Invoice, id);
        if (document.Transaction.IsVoid) throw new LedgerException("This invoice is void.");
        document.SentAt = sent ? DateTime.UtcNow : null;
        Log(user, sent ? "Sent" : "Marked not sent", "Invoice", id, $"Invoice {document.Transaction.Number}", null);
        return await db.SaveChangesAsync();
    });

    public Task ApplyCreditAsync(int creditId, int invoiceId, decimal amount, DateOnly date, string user, string? overrideReason) => ledger.InTransactionAsync(async () =>
    {
        // Unused money from a payment works just like a credit memo.
        var payment = await db.Payments.Include(p => p.Transaction).SingleOrDefaultAsync(p => p.Id == creditId);
        var memo = payment is null ? await LoadAsync(TransactionType.CreditMemo, creditId) : null;
        var (credit, customerId, total) = (payment?.Transaction ?? memo!.Transaction, payment?.CustomerId ?? memo!.CustomerId, payment?.Cents ?? memo!.TotalCents);
        var what = payment is null ? $"credit memo {credit.Number}" : $"payment {credit.Number}".Trim();
        var invoice = await LoadAsync(TransactionType.Invoice, invoiceId);
        if (credit.IsVoid || invoice.Transaction.IsVoid) throw new LedgerException("A void document can't be used.");
        if (customerId != invoice.CustomerId) throw new LedgerException("The credit and the invoice belong to different customers.");
        if (payment is not null) date = PaymentService.CountsOn(credit.Date, invoice.Transaction.Date);
        if (date < credit.Date || date < invoice.Transaction.Date) throw new LedgerException("The date can't be before the invoice or the credit memo.");
        if (date > DateOnly.FromDateTime(DateTime.Today).AddYears(5)) throw new LedgerException("Check the date.  It's too far in the future.");
        var cents = Money.ToCents(amount);
        if (cents <= 0) throw new LedgerException("Enter an amount greater than zero.");
        var left = total - await UsesOf(creditId).SumAsync(a => a.Cents);
        if (cents > left) throw new LedgerException($"This {(payment is null ? "credit memo" : "payment")} has only {Money.Format(left)} left.");
        var owed = invoice.TotalCents - await UsesOf(invoiceId).SumAsync(a => a.Cents);
        if (cents > owed) throw new LedgerException($"This invoice has only {Money.Format(owed)} left to pay.");
        var reason = await ledger.CheckPeriodAsync(overrideReason, date);

        db.Applications.Add(new Application { SourceId = creditId, InvoiceId = invoiceId, Date = date, Cents = cents });
        Log(user, "Applied", credit.Type.ToString(), creditId, $"{Money.Format(cents)} of {what} applied to invoice {invoice.Transaction.Number}", reason);
        await db.SaveChangesAsync();
        await ledger.CheckHistoryAsync(creditId, credit.Date, user, overrideReason);
        return 0;
    });

    public Task RemoveCreditAsync(int applicationId, string user, string? overrideReason) => ledger.InTransactionAsync(async () =>
    {
        var application = await db.Applications.Include(a => a.Source).Include(a => a.Invoice).ThenInclude(i => i!.Transaction)
            .SingleOrDefaultAsync(a => a.Id == applicationId && a.InvoiceId != null && (a.Source.Type == TransactionType.CreditMemo || a.Source.Type == TransactionType.Payment)) ?? throw new RecordNotFoundException("applied credit");
        await SalesReceiptService.CheckNotReceiptAsync(db, application.SourceId);
        if (await db.Sales.AnyAsync(s => s.Id == application.SourceId && s.WritesOffId != null)) throw new LedgerException("This is a write-off, not credit the customer can use.  To take it back, undo the write-off.");
        await UncollectedService.CheckNotWrittenOffAsync(db, application.InvoiceId!.Value);
        var reason = await ledger.CheckPeriodAsync(overrideReason, application.Date);
        db.Applications.Remove(application);
        Log(user, "Unapplied", application.Source.Type.ToString(), application.SourceId,
            $"{Money.Format(application.Cents)} of {(application.Source.Type == TransactionType.Payment ? "payment" : "credit memo")} {application.Source.Number} removed from invoice {application.Invoice!.Transaction.Number} (applied {application.Date:yyyy-MM-dd})", reason);
        await db.SaveChangesAsync();
        await ledger.CheckHistoryAsync(application.SourceId, application.Source.Date, user, overrideReason);
        return 0;
    });

    public async Task<string> NextNumberAsync(TransactionType type)
    {
        var numbers = db.Transactions.Where(t => t.Type == type);
        // Follow on from the last one made here, or failing that, from the old books.
        var last = await numbers.Where(t => !db.Sales.Any(s => s.Id == t.Id && s.WritesOffId != null)).OrderBy(t => db.ImportedEntries.Any(i => i.Id == t.Id)).ThenByDescending(t => t.Id).Select(t => t.Number).FirstOrDefaultAsync();
        var next = last is null ? (type == TransactionType.CreditMemo ? "CM-1001" : "1001") : SalesRules.NextNumber(last);
        while (await numbers.AnyAsync(t => t.Number == next)) next = SalesRules.NextNumber(next);
        return next;
    }

    private static void CheckReceipt(SalesDocument document, bool asReceipt)
    {
        if (document.ReceiptPaymentId is not null && !asReceipt) throw new LedgerException("This is a sales receipt, so its payment has to change with it.  Open the receipt and change it there.");
    }

    private IQueryable<Application> UsesOf(int id) => db.Applications.Where(a => a.InvoiceId == id || a.SourceId == id);

    private async Task<SalesDocument> LoadAsync(TransactionType type, int id) =>
        await db.Sales.Include(s => s.Transaction).Include(s => s.Lines).SingleOrDefaultAsync(s => s.Id == id && s.Transaction.Type == type)
            ?? throw new RecordNotFoundException(type == TransactionType.Invoice ? "invoice" : "credit memo");

    private async Task CheckNumberAsync(TransactionType type, string number, int? id)
    {
        if (number.Length > 40) throw new LedgerException("That number is too long.  Use 40 characters or fewer.");
        if (await db.Transactions.AnyAsync(t => t.Type == type && t.Number == number && t.Id != id))
            throw new LedgerException($"Number {number} is already used.  Each one must be different so customers and payments don't get mixed up.");
    }

    internal async Task<(EntryDraft Draft, SalesTotals Totals)> PrepareAsync(TransactionType type, SalesInput input, HashSet<int> accountsInUse)
    {
        var what = type switch
        {
            TransactionType.Invoice => "invoice",
            TransactionType.CreditMemo => "credit memo",
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };
        if (!await db.Customers.AnyAsync(c => c.Id == input.CustomerId)) throw new LedgerException("Choose a customer.");
        if (input.Lines.Count == 0) throw new LedgerException($"Add at least one line to the {what}.");
        if (type == TransactionType.Invoice && input.DueDate < input.Date) throw new LedgerException("The due date can't be before the invoice date.");

        await CheckLinesAsync(db, input.Lines);
        if (input.EstimateId is { } estimate && !await db.Estimates.AnyAsync(e => e.Id == estimate)) throw new StaleRecordException();
        await ProjectService.CheckAsync(db, input.Lines.Select(l => l.ProjectId), input.CustomerId);

        var totals = SalesRules.Calculate([.. input.Lines.Select(l => new SalesAmount(l.Quantity, l.Rate, l.Taxable))], input.TaxPercent, input.Tax);
        if (totals.TotalCents <= 0)
            throw new LedgerException(type == TransactionType.Invoice
                ? "An invoice must total more than zero.  To give money back, use a credit memo." : "A credit memo must total more than zero.");

        // An invoice raises what the customer owes (debit) and income (credit).  A credit memo is the reverse.
        var sign = type == TransactionType.Invoice ? 1 : -1;
        var roles = await db.Accounts.Where(a => a.Role == SystemRole.AccountsReceivable || a.Role == SystemRole.SalesTaxPayable).ToDictionaryAsync(a => a.Role, a => a.Id);
        var posting = new List<PostingLine> { new(roles[SystemRole.AccountsReceivable], sign * totals.TotalCents) };
        for (var i = 0; i < input.Lines.Count; i++)
            if (totals.LineCents[i] != 0) posting.Add(new(input.Lines[i].AccountId, -sign * totals.LineCents[i], input.Lines[i].Description, input.Lines[i].TagId));
        if (totals.TaxCents != 0) posting.Add(new(roles[SystemRole.SalesTaxPayable], -sign * totals.TaxCents, "Sales tax"));
        return (new(type, input.Date, input.Number, "", posting), totals);
    }

    /// <summary>Checks that every line uses an income account and a real service.</summary>
    internal static async Task CheckLinesAsync(LedgerDb db, IReadOnlyList<SalesLineInput> lines)
    {
        var ids = lines.Select(l => l.AccountId).Distinct().ToList();
        var accounts = await db.Accounts.Where(a => ids.Contains(a.Id)).ToListAsync();
        if (accounts.Count != ids.Count || accounts.Any(a => AccountRules.ClassOf(a.Type) != AccountClass.Income))
            throw new LedgerException("Choose an income account for every line.");
        var services = lines.Where(l => l.ServiceId is not null).Select(l => l.ServiceId!.Value).Distinct().ToList();
        if (await db.Services.CountAsync(s => services.Contains(s.Id)) != services.Count) throw new LedgerException("Choose services from the list.");
    }

    internal static string CheckPo(string number) => number.Trim() is { Length: <= 60 } po ? po : throw new LedgerException("That purchase order number is too long.  Use 60 characters or fewer.");

    private async Task FillAsync(SalesDocument document, SalesInput input, SalesTotals totals)
    {
        document.CustomerId = input.CustomerId;
        document.BillTo = input.BillTo.Trim();
        // More time to pay starts the reminders over.
        if (document.DueDate != input.DueDate) document.RemindedDays = null;
        document.DueDate = input.DueDate;
        document.TermName = input.TermName.Trim();
        document.Message = input.Message.Trim();
        document.PoNumber = CheckPo(input.PoNumber);
        document.Own = await OwnValues.SaveAsync(db, OwnFieldOn.Invoice, document.Own, input.Own);
        document.PayLink = input.PayLink is null ? null : PayLinks.Check(input.PayLink);
        (document.ShowTime, document.EstimateId) = (input.ShowTime, input.EstimateId);
        document.TaxName = totals.TaxCents == 0 ? "" : await db.Company.Select(c => c.SalesTaxName).SingleAsync();
        document.TaxPercentE4 = Money.ToE4(input.TaxPercent);
        (document.TaxCents, document.TotalCents) = (totals.TaxCents, totals.TotalCents);
        document.Lines.AddRange(input.Lines.Select((l, i) => new SalesLine
        {
            LineNumber = i + 1, ServiceId = l.ServiceId, Description = l.Description.Trim(), QuantityE4 = Money.ToE4(l.Quantity), RateE4 = Money.ToE4(l.Rate),
            Cents = totals.LineCents[i], AccountId = l.AccountId, Taxable = l.Taxable, ProjectId = l.ProjectId, IsFee = l.IsFee, EstimateLine = l.EstimateLine, TagId = l.TagId,
        }));
    }

    private static object Describe(SalesDocument d) => new
    {
        d.CustomerId, d.BillTo, d.DueDate, d.TermName, d.Message, d.PoNumber, d.PayLink, d.TaxPercentE4, d.TaxCents, d.TotalCents,
        Lines = d.Lines.OrderBy(l => l.LineNumber).Select(l => new { l.ServiceId, l.Description, l.QuantityE4, l.RateE4, l.Cents, l.AccountId, l.Taxable, l.ProjectId, l.IsFee, l.TagId }).ToList(),
    };

    private void Log(string user, string action, string type, int id, string summary, string? reason) => db.Audit.Add(new AuditEntry
    {
        At = DateTime.UtcNow, User = user, Action = action, EntityType = type, EntityId = id, Summary = summary, OverrideReason = reason,
    });
}
