using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>An invoice to make again and again.  Each one is made for you to check, and never emailed by itself.</summary>
public class RecurringInvoice
{
    public int Id { get; set; }
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "";
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public Every Every { get; set; }
    public DateOnly FirstDate { get; set; }
    public DateOnly? LastDate { get; set; }
    /// <summary>Dates before this are never made.  It moves up when the schedule changes or a pause ends, so nothing old appears by surprise.</summary>
    public DateOnly From { get; set; }
    public bool IsActive { get; set; } = true;
    public string TermName { get; set; } = "";
    public int DueDays { get; set; }
    public string BillTo { get; set; } = "";
    public string Message { get; set; } = "";
    public string PoNumber { get; set; } = "";
    /// <summary>Your own fields.  See <see cref="OwnValues"/>.</summary>
    public string Own { get; set; } = "";
    /// <summary>See <see cref="SalesDocument.PayLink"/>.</summary>
    public string? PayLink { get; set; }
    public long TaxPercentE4 { get; set; }
    public List<RecurringLine> Lines { get; set; } = [];
    public List<RecurringRun> Runs { get; set; } = [];
    /// <summary>Why the next one couldn't be made.  Blank when all is well.</summary>
    public string Problem { get; set; } = "";
}

public class RecurringLine
{
    public int Id { get; set; }
    public int RecurringInvoiceId { get; set; }
    public int LineNumber { get; set; }
    public int? ServiceId { get; set; }
    public Service? Service { get; set; }
    public string Description { get; set; } = "";
    public long QuantityE4 { get; set; }
    public long RateE4 { get; set; }
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public bool Taxable { get; set; }
    public int? ProjectId { get; set; }
    public Project? Project { get; set; }
    public int? TagId { get; set; }
    public Tag? Tag { get; set; }
}

/// <summary>One scheduled date that has been dealt with.  There can be only one per date, so no date is ever invoiced twice.</summary>
public class RecurringRun
{
    public int RecurringInvoiceId { get; set; }
    public RecurringInvoice Recurring { get; set; } = null!;
    public DateOnly Date { get; set; }
    /// <summary>Blank when the date was skipped.</summary>
    public int? InvoiceId { get; set; }
    public SalesDocument? Invoice { get; set; }
}

/// <param name="Invoice">The invoice to repeat.  Its number is the name, its date is the first one, and its due date sets how long the customer has to pay.</param>
public record RecurringInput(Every Every, DateOnly? LastDate, bool IsActive, SalesInput Invoice);

public class RecurringService(LedgerDb db, LedgerService ledger, SalesService sales)
{
    /// <summary>Who History names for invoices nobody pressed a button for.</summary>
    public const string Automatic = "Smart Ledger";

    public Task<int> SaveAsync(int? id, RecurringInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var form = input.Invoice;
        var r = id is null ? new RecurringInvoice() : await LoadAsync(id.Value);
        if (id is not null && r.Version != form.Version) throw new StaleRecordException();
        var name = form.Number.Trim();
        if (name.Length is 0 or > 100) throw new LedgerException("Enter a name of up to 100 characters.");
        if (await db.Recurring.AnyAsync(x => x.Id != r.Id && x.Name == name)) throw new LedgerException($"You already have a recurring invoice named {name}.");
        if (!Enum.IsDefined(input.Every)) throw new LedgerException("Choose how often to repeat.");
        if (input.LastDate < form.Date) throw new LedgerException("The last date can't be before the first one.");
        if (form.Date < new DateOnly(1980, 1, 1) || form.Date > DateOnly.FromDateTime(DateTime.Today).AddYears(5)) throw new LedgerException("Check the first date.");
        foreach (var text in form.Lines.Select(l => l.Description).Append(form.Message)) Schedules.Check(text);
        if (form.Lines.Any(l => l.IsFee || l.TimeIds?.Count > 0 || l.CostIds?.Count > 0 || l.EstimateLine is not null)) throw new LedgerException("A recurring invoice can't bill for tracked work.  Bill that separately.");
        // The same checks a real invoice gets, so a mistake shows now and not on the first of the month.
        await sales.PreviewAsync(TransactionType.Invoice, form with { Number = "", EstimateId = null });

        var moved = id is null || r.FirstDate != form.Date || r.Every != input.Every;
        var resumed = id is not null && !r.IsActive && input.IsActive;
        var done = r.Runs.Count == 0 ? (DateOnly?)null : r.Runs.Max(x => x.Date);
        (r.Name, r.CustomerId, r.Every, r.FirstDate, r.LastDate, r.IsActive) = (name, form.CustomerId, input.Every, form.Date, input.LastDate, input.IsActive);
        if (moved) r.From = done is { } last && last >= form.Date ? last.AddDays(1) : form.Date;
        if (resumed && DateOnly.FromDateTime(DateTime.Today) is var today && r.From < today) r.From = today;
        (r.TermName, r.DueDays, r.BillTo, r.Message, r.TaxPercentE4, r.Problem) = (form.TermName.Trim(), form.DueDate.DayNumber - form.Date.DayNumber, form.BillTo.Trim(), form.Message.Trim(), Money.ToE4(form.TaxPercent), "");
        (r.PoNumber, r.PayLink) = (SalesService.CheckPo(form.PoNumber), form.PayLink is null ? null : PayLinks.Check(form.PayLink));
        r.Own = await OwnValues.SaveAsync(db, OwnFieldOn.Invoice, r.Own, form.Own);
        db.RemoveRange(r.Lines);
        r.Lines = [.. form.Lines.Select((l, i) => new RecurringLine
        {
            LineNumber = i + 1, ServiceId = l.ServiceId, Description = l.Description.Trim(), QuantityE4 = Money.ToE4(l.Quantity), RateE4 = Money.ToE4(l.Rate), AccountId = l.AccountId, Taxable = l.Taxable, ProjectId = l.ProjectId, TagId = l.TagId,
        })];
        if (id is null) db.Recurring.Add(r); else r.Version++;
        await db.SaveChangesAsync();
        db.Note(user, id is null ? "Added" : "Changed", "RecurringInvoice", r.Id, $"{name}{(r.IsActive ? "" : " (paused)")}");
        await db.SaveChangesAsync();
        return r.Id;
    });

    public Task DeleteAsync(int id, string user) => ledger.InTransactionAsync(async () =>
    {
        var r = await LoadAsync(id);
        db.Recurring.Remove(r);
        db.Note(user, "Deleted", "RecurringInvoice", id, r.Name);
        return await db.SaveChangesAsync();
    });

    /// <summary>Marks the oldest waiting date as dealt with, without an invoice.</summary>
    public Task SkipAsync(int id, DateOnly date, string user) => ledger.InTransactionAsync(async () =>
    {
        var r = await LoadAsync(id);
        if (NextOf(r) != date) throw new StaleRecordException();
        r.Runs.Add(new() { Date = date });
        r.Problem = "";
        db.Note(user, "Skipped", "RecurringInvoice", id, $"{r.Name}, {date:yyyy-MM-dd}");
        return await db.SaveChangesAsync();
    });

    /// <summary>
    /// Makes every invoice that's due, oldest first.  Safe to run as often as you like: a date that already has one is
    /// left alone.  One that can't be made is explained and tried again next time, and doesn't hold up the others.
    /// </summary>
    /// <returns>How many were made.</returns>
    public async Task<int> RunAsync(DateOnly today, string user = Automatic, int? only = null)
    {
        var due = (await db.Recurring.AsNoTracking().Include(r => r.Runs).Where(r => r.IsActive && r.From <= today && (only == null || r.Id == only)).ToListAsync())
            .SelectMany(r => WaitingOf(r, today).Select(date => (r.Id, Date: date))).OrderBy(x => x.Date).ThenBy(x => x.Id).ToList();
        var made = 0;
        var stuck = new HashSet<int>();
        foreach (var (id, date) in due)
        {
            if (stuck.Contains(id)) continue; // keep each customer's invoices in order
            db.ChangeTracker.Clear();
            try { if (await MakeAsync(id, date, user)) made++; }
            catch (Exception e) when (e is LedgerException or DbUpdateException)
            {
                stuck.Add(id);
                db.ChangeTracker.Clear();
                var why = e is LedgerException ? e.Message : "Something unexpected went wrong.  It will be tried again.";
                await db.Recurring.Where(r => r.Id == id).ExecuteUpdateAsync(u => u.SetProperty(r => r.Problem, why));
            }
        }
        db.ChangeTracker.Clear();
        return made;
    }

    private Task<bool> MakeAsync(int id, DateOnly date, string user) => ledger.InTransactionAsync(async () =>
    {
        var r = await LoadAsync(id);
        if (!r.IsActive || r.Runs.Any(x => x.Date == date)) return false;
        var invoice = await sales.CreateAsync(TransactionType.Invoice, new(r.CustomerId, "", date, date.AddDays(r.DueDays), r.TermName, r.BillTo, Schedules.Fill(r.Message, date), Money.FromE4(r.TaxPercentE4),
            [.. r.Lines.OrderBy(l => l.LineNumber).Select(l => new SalesLineInput(l.ServiceId, Schedules.Fill(l.Description, date), Money.FromE4(l.QuantityE4), Money.FromE4(l.RateE4), l.AccountId, l.Taxable, l.ProjectId, TagId: l.TagId))], PoNumber: r.PoNumber, PayLink: r.PayLink, Own: OwnValues.Read(r.Own)), user);
        db.RecurringRuns.Add(new() { RecurringInvoiceId = id, Date = date, InvoiceId = invoice });
        r.Problem = "";
        await db.SaveChangesAsync();
        return true;
    });

    /// <summary>Dates that have come and still have no invoice.</summary>
    public static IEnumerable<DateOnly> WaitingOf(RecurringInvoice r, DateOnly today)
    {
        var done = r.Runs.Select(x => x.Date).ToHashSet();
        return Schedules.Dates(r.FirstDate, r.Every, r.LastDate, r.From, today).Where(d => !done.Contains(d));
    }

    /// <summary>The next date without an invoice, or nothing if it has ended.</summary>
    public static DateOnly? NextOf(RecurringInvoice r)
    {
        var after = r.From > r.FirstDate ? r.From : r.FirstDate;
        var last = r.Runs.Count == 0 ? after : r.Runs.Max(x => x.Date);
        return WaitingOf(r, (last > after ? last : after).AddYears(2)).Cast<DateOnly?>().FirstOrDefault();
    }

    private async Task<RecurringInvoice> LoadAsync(int id) => await db.Recurring.Include(r => r.Lines).Include(r => r.Runs).SingleOrDefaultAsync(r => r.Id == id) ?? throw new RecordNotFoundException("recurring invoice");
}
