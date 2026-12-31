using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>One reminder in the series: how many days late, and what it says.</summary>
public class ReminderStage
{
    public int Id { get; set; }
    public int Days { get; set; }
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
}

/// <param name="StageDays">Which reminder is due.</param>
/// <param name="LastReminder">When one was last sent for this invoice.</param>
/// <param name="Warnings">Reasons the customer may have already paid.</param>
public record ReminderDue(int InvoiceId, string Number, int CustomerId, string CustomerName, string Email, DateOnly DueDate, int DaysLate, decimal Balance, int StageDays, DateTime? LastReminder, IReadOnlyList<string> Warnings);
public record StageInput(int Days, string Subject, string Body);

/// <summary>Works out who is due a reminder.  It only suggests: nothing is sent until you choose to.</summary>
public class ReminderService(LedgerDb db)
{
    public const int MaxStages = 6;

    /// <summary>Every unpaid invoice whose next reminder is due, most overdue first.</summary>
    public async Task<List<ReminderDue>> DueAsync(DateOnly today)
    {
        var stages = await db.ReminderStages.AsNoTracking().Select(s => s.Days).ToListAsync();
        if (stages.Count == 0) return [];
        // An invoice that was never sent needs sending, not a reminder.
        var late = await LateAsync(db.Sales.Where(s => s.SentAt != null && s.Customer.SendReminders), today);
        var due = late.Select(l => (Late: l, Stage: StageFor(stages, l.DaysLate, l.RemindedDays))).Where(x => x.Stage is not null).ToList();
        if (due.Count == 0) return [];
        var warnings = await WarningsAsync([.. due.Select(d => d.Late)], today);
        return [.. due.OrderByDescending(d => d.Late.DaysLate).ThenBy(d => d.Late.Number).Select(d => new ReminderDue(d.Late.Id, d.Late.Number, d.Late.CustomerId, d.Late.CustomerName, d.Late.Email, d.Late.DueDate,
            d.Late.DaysLate, Money.FromCents(d.Late.Owed), d.Stage!.Value, d.Late.LastReminder, warnings[d.Late.Id]))];
    }

    /// <summary>One invoice, whether or not a reminder is due yet.  Uses the latest reminder that fits how late it is.</summary>
    public async Task<ReminderDue> ForAsync(int invoiceId, DateOnly today)
    {
        var state = await db.Sales.Where(s => s.Id == invoiceId && s.Transaction.Type == TransactionType.Invoice).Select(s => new { s.Transaction.IsVoid, s.DueDate }).SingleOrDefaultAsync() ?? throw new RecordNotFoundException("invoice");
        if (state.IsVoid) throw new LedgerException("This invoice is void, so there's nothing to remind them about.");
        if (state.DueDate >= today) throw new LedgerException("This invoice isn't late yet.");
        var late = (await LateAsync(db.Sales.Where(s => s.Id == invoiceId), today)).SingleOrDefault() ?? throw new LedgerException("This invoice is paid, so it doesn't need a reminder.");
        var stages = await db.ReminderStages.AsNoTracking().OrderBy(s => s.Days).Select(s => s.Days).ToListAsync();
        if (stages.Count == 0) throw new LedgerException("Add a reminder in email settings first.");
        var stage = stages.Where(d => d <= late.DaysLate).DefaultIfEmpty(stages[0]).Max();
        return new(late.Id, late.Number, late.CustomerId, late.CustomerName, late.Email, late.DueDate, late.DaysLate, Money.FromCents(late.Owed), stage, late.LastReminder, (await WarningsAsync([late], today))[late.Id]);
    }

    public async Task<EmailText> WordingAsync(int days) =>
        await db.ReminderStages.AsNoTracking().Where(s => s.Days == days).Select(s => new EmailText(s.Subject, s.Body)).SingleOrDefaultAsync() ?? EmailTemplates.Reminders[0].Text;

    /// <summary>This reminder is done with, sent or not.  The next one still comes when its day arrives.</summary>
    public async Task DoneAsync(int invoiceId, int days, bool skipped, string user)
    {
        var invoice = await db.Sales.Include(s => s.Transaction).SingleOrDefaultAsync(s => s.Id == invoiceId && s.Transaction.Type == TransactionType.Invoice) ?? throw new RecordNotFoundException("invoice");
        if (!await db.ReminderStages.AnyAsync(s => s.Days == days)) throw new LedgerException("That reminder isn't in your list any more.  Refresh the page.");
        invoice.RemindedDays = Math.Max(days, invoice.RemindedDays ?? days);
        if (skipped) db.Note(user, "Changed", "Invoice", invoiceId, $"Invoice {invoice.Transaction.Number}: the {days}-day reminder was skipped");
        await db.SaveChangesAsync();
    }

    public async Task SaveStagesAsync(IReadOnlyList<StageInput> input, string user)
    {
        if (input.Count > MaxStages) throw new LedgerException($"Use at most {MaxStages} reminders.");
        if (input.Any(s => s.Days is < 1 or > 365)) throw new LedgerException("Each reminder must be 1 to 365 days late.");
        if (input.GroupBy(s => s.Days).Any(g => g.Count() > 1)) throw new LedgerException("Two reminders can't be on the same day.");
        foreach (var s in input) EmailTemplates.Check(new(s.Subject, s.Body), EmailKind.Reminder);
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.ReminderStages.ExecuteDeleteAsync();
        db.ReminderStages.AddRange(input.OrderBy(s => s.Days).Select(s => new ReminderStage { Days = s.Days, Subject = s.Subject.Trim(), Body = s.Body.Trim() }));
        db.Note(user, "Changed", "Email", 0, input.Count == 0 ? "Late-payment reminders turned off" : $"Late-payment reminders set to {string.Join(", ", input.Select(s => s.Days).Order())} days late");
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    /// <summary>The latest reminder that's due and hasn't been dealt with.  If several came due while you were away, only the latest is suggested.</summary>
    public static int? StageFor(IEnumerable<int> stages, int daysLate, int? handled)
    {
        var due = stages.Where(d => d <= daysLate).DefaultIfEmpty(0).Max();
        return due == 0 || due <= handled ? null : due;
    }

    private sealed record Late(int Id, string Number, DateOnly Date, int CustomerId, string CustomerName, string CompanyName, string Email, DateOnly DueDate, int DaysLate, long Owed, int? RemindedDays, DateTime? LastReminder);

    private async Task<List<Late>> LateAsync(IQueryable<SalesDocument> sales, DateOnly today) =>
        [.. (await sales.AsNoTracking().Where(s => s.Transaction.Type == TransactionType.Invoice && !s.Transaction.IsVoid && s.DueDate < today).Select(s => new
        {
            s.Id, s.Transaction.Number, s.Transaction.Date, s.CustomerId, s.Customer.Name, s.Customer.CompanyName, s.Customer.Email, s.DueDate, s.RemindedDays, Owed = s.TotalCents - db.Applications.Where(a => a.InvoiceId == s.Id).Sum(a => a.Cents),
            Last = db.Emails.Where(e => e.TransactionId == s.Id && e.ReminderDays != null && e.Status == EmailStatus.Sent).Max(e => (DateTime?)e.At),
        }).Where(s => s.Owed > 0).ToListAsync()).Select(s => new Late(s.Id, s.Number, s.Date, s.CustomerId, s.Name, s.CompanyName, s.Email, s.DueDate, today.DayNumber - s.DueDate.DayNumber, s.Owed, s.RemindedDays, s.Last))];

    /// <summary>Asking someone to pay twice is embarrassing, so look for a payment that isn't matched up yet.</summary>
    private async Task<Dictionary<int, List<string>>> WarningsAsync(List<Late> late, DateOnly today)
    {
        var customers = late.Select(l => l.CustomerId).Distinct().ToList();
        var payments = await db.Payments.AsNoTracking().Where(p => customers.Contains(p.CustomerId) && !p.Transaction.IsVoid).Select(p => new { p.CustomerId, Left = p.Cents - db.Applications.Where(a => a.SourceId == p.Id).Sum(a => a.Cents) }).ToListAsync();
        var memos = await db.Sales.AsNoTracking().Where(s => customers.Contains(s.CustomerId) && s.Transaction.Type == TransactionType.CreditMemo && !s.Transaction.IsVoid).Select(s => new { s.CustomerId, Left = s.TotalCents - db.Applications.Where(a => a.SourceId == s.Id).Sum(a => a.Cents) }).ToListAsync();
        var credit = payments.Concat(memos).GroupBy(p => p.CustomerId).ToDictionary(g => g.Key, g => g.Sum(p => p.Left));
        var deposits = await db.BankLines.AsNoTracking().Where(b => b.Status == BankLineStatus.ToReview && b.Cents > 0 && b.Date <= today).Select(b => new { b.Date, b.Cents, b.Description }).ToListAsync();
        var owed = late.GroupBy(l => l.CustomerId).ToDictionary(g => g.Key, g => g.Sum(l => l.Owed));
        var result = new Dictionary<int, List<string>>();
        foreach (var l in late)
        {
            var found = new List<string>();
            if (credit.GetValueOrDefault(l.CustomerId) is > 0 and var left) found.Add($"{l.CustomerName} has {Money.Format(left)} of unused credit.  Apply it to the invoice first.");
            var since = deposits.Where(d => d.Date >= l.Date).ToList();
            var likely = since.FirstOrDefault(d => d.Cents == l.Owed || d.Cents == owed[l.CustomerId] || Names(l).Any(n => d.Description.Contains(n, StringComparison.OrdinalIgnoreCase)));
            if (likely is not null) found.Add($"This may be the payment: {Money.Format(likely.Cents)} on {likely.Date:MMM d}, \"{likely.Description}\".  It's waiting in Bank activity.");
            else if (since.Count > 0) found.Add(since.Count == 1 ? "A deposit is waiting in Bank activity.  Check that it isn't the payment." : $"{since.Count} deposits are waiting in Bank activity.  Check that none is the payment.");
            result[l.Id] = found;
        }
        return result;
    }

    private static IEnumerable<string> Names(Late l) => new[] { l.CustomerName, l.CompanyName }.Where(n => n.Length >= 4);
}
