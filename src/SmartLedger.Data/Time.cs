using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>Work done on a project.  It never touches the ledger: money moves only when it's put on an invoice.</summary>
public class TimeEntry
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    public int ProjectId { get; set; }
    public Project Project { get; set; } = null!;
    public int? ServiceId { get; set; }
    public Service? Service { get; set; }
    /// <summary>What was really worked.</summary>
    public int Minutes { get; set; }
    /// <summary>What will be billed, after any rounding up.</summary>
    public int BillMinutes { get; set; }
    public bool IsBillable { get; set; }
    public string Notes { get; set; } = "";
    /// <summary>The one invoice this is on.  While it's set, the entry is locked.</summary>
    public int? InvoiceId { get; set; }
    public SalesDocument? Invoice { get; set; }
    public int? InvoiceLine { get; set; }
}

/// <summary>The one timer that can be running.  It's kept in the books, so closing the browser doesn't stop it.</summary>
public class RunningTimer
{
    public const int OnlyId = 1;
    public int Id { get; set; } = OnlyId;
    public int? ProjectId { get; set; }
    public Project? Project { get; set; }
    public int? ServiceId { get; set; }
    public Service? Service { get; set; }
    public string Notes { get; set; } = "";
    public DateTime StartedAt { get; set; }
}

public record TimeInput(DateOnly Date, int ProjectId, int? ServiceId, int Minutes, string Notes, bool IsBillable = true);
public record TimeInfo(int Id, DateOnly Date, int ProjectId, string ProjectName, string CustomerName, ProjectBilling Billing, int? ServiceId, string ServiceName, int Minutes, int BillMinutes, bool IsBillable, string Notes, int? InvoiceId, string InvoiceNumber);
/// <summary>One box in the weekly timesheet: all the time on one project and service on one day.</summary>
public record WeekCell(DateOnly Date, int ProjectId, int? ServiceId, int Minutes);
public record TimerInput(int? ProjectId, int? ServiceId, string Notes);
/// <param name="Seconds">How long it has been running.</param>
/// <param name="NeedsCheck">It has run so long that it was probably forgotten.</param>
public record TimerInfo(int? ProjectId, string ProjectName, int? ServiceId, string Notes, DateTime StartedAt, int Seconds, bool NeedsCheck);
/// <param name="Minutes">Leave out to use the time on the timer.</param>
public record TimerStop(int ProjectId, int? ServiceId, string Notes, int? Minutes, bool IsBillable = true);

public class TimeService(LedgerDb db, LedgerService ledger)
{
    /// <summary>After this long, the timer asks how long you really worked.</summary>
    public static readonly TimeSpan LongTimer = TimeSpan.FromHours(8);
    public static readonly int[] RoundingChoices = [0, 6, 15];

    public async Task<List<TimeInfo>> ListAsync(DateOnly? from, DateOnly? to, int? projectId) => await db.Time
        .Where(t => (from == null || t.Date >= from) && (to == null || t.Date <= to) && (projectId == null || t.ProjectId == projectId))
        .OrderByDescending(t => t.Date).ThenByDescending(t => t.Id)
        .Select(t => new TimeInfo(t.Id, t.Date, t.ProjectId, t.Project.Name, t.Project.Customer.Name, t.Project.Billing, t.ServiceId, t.Service == null ? "" : t.Service.Name, t.Minutes, t.BillMinutes, t.IsBillable, t.Notes,
            t.InvoiceId, t.Invoice == null ? "" : t.Invoice.Transaction.Number)).ToListAsync();

    public Task<int> SaveAsync(int? id, TimeInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var entry = id is null ? new TimeEntry() : await LoadAsync(id.Value);
        if (input.Date < new DateOnly(1980, 1, 1) || input.Date > DateOnly.FromDateTime(DateTime.Today).AddYears(1)) throw new LedgerException("Check the date.  It's too far in the past or future.");
        if (input.Minutes <= 0) throw new LedgerException("Enter how long you worked, such as 1:30.");
        if (input.Minutes > Hours.DayMinutes) throw new LedgerException("That's more than 24 hours in one day.");
        var project = await db.Projects.FindAsync(input.ProjectId) ?? throw new LedgerException("Choose a project.");
        if (input.ServiceId is not null && !await db.Services.AnyAsync(s => s.Id == input.ServiceId)) throw new LedgerException("Choose a service from the list.");
        // An entry keeps the rounding it was saved with until its time changes.
        if (id is null || entry.Minutes != input.Minutes) entry.BillMinutes = Hours.RoundUp(input.Minutes, await db.Company.Select(c => c.TimeRounding).SingleAsync());
        (entry.Date, entry.ProjectId, entry.ServiceId, entry.Minutes, entry.Notes) = (input.Date, input.ProjectId, input.ServiceId, input.Minutes, input.Notes.Trim());
        entry.IsBillable = input.IsBillable && project.Billing != ProjectBilling.NotBillable;
        if (id is null) db.Time.Add(entry);
        await db.SaveChangesAsync();
        db.Note(user, id is null ? "Added" : "Changed", "Time", entry.Id, $"{Hours.Format(entry.Minutes)} on {project.Name}, {entry.Date:yyyy-MM-dd}");
        await db.SaveChangesAsync();
        return entry.Id;
    });

    public Task DeleteAsync(int id, string user) => ledger.InTransactionAsync(async () =>
    {
        var entry = await LoadAsync(id);
        db.Time.Remove(entry);
        db.Note(user, "Deleted", "Time", id, $"{Hours.Format(entry.Minutes)} on {(await db.Projects.FindAsync(entry.ProjectId))!.Name}, {entry.Date:yyyy-MM-dd}");
        return await db.SaveChangesAsync();
    });

    /// <summary>Saves one box of the weekly timesheet.  Zero clears it.</summary>
    public Task SaveCellAsync(WeekCell cell, string user) => ledger.InTransactionAsync(async () =>
    {
        var there = await db.Time.Where(t => t.Date == cell.Date && t.ProjectId == cell.ProjectId && t.ServiceId == cell.ServiceId).ToListAsync();
        if (there.Count > 1) throw new LedgerException("There are several entries that day, so change them one at a time in the list.");
        var old = there.SingleOrDefault();
        if (cell.Minutes < 0) throw new LedgerException("Time can't be below zero.");
        if (cell.Minutes == (old?.Minutes ?? 0)) return 0;
        if (cell.Minutes == 0) await DeleteAsync(old!.Id, user);
        else await SaveAsync(old?.Id, new(cell.Date, cell.ProjectId, cell.ServiceId, cell.Minutes, old?.Notes ?? "", old?.IsBillable ?? true), user);
        return 0;
    });

    public async Task<TimerInfo?> TimerAsync(DateTime now) => await db.Timers.AsNoTracking().Include(t => t.Project).SingleOrDefaultAsync() is { } t
        ? new(t.ProjectId, t.Project?.Name ?? "", t.ServiceId, t.Notes, DateTime.SpecifyKind(t.StartedAt, DateTimeKind.Utc), (int)Math.Max(0, (now - t.StartedAt).TotalSeconds), now - t.StartedAt > LongTimer) : null;

    public Task StartAsync(TimerInput input, DateTime now) => ledger.InTransactionAsync(async () =>
    {
        if (await db.Timers.AnyAsync()) throw new LedgerException("A timer is already running.  Stop it first.");
        await CheckAsync(input);
        db.Timers.Add(new RunningTimer { ProjectId = input.ProjectId, ServiceId = input.ServiceId, Notes = input.Notes.Trim(), StartedAt = now });
        return await db.SaveChangesAsync();
    });

    /// <summary>Turns the timer into a time entry on the day it was started.</summary>
    public Task<int> StopAsync(TimerStop input, DateTime now, string user) => ledger.InTransactionAsync(async () =>
    {
        var timer = await db.Timers.SingleOrDefaultAsync() ?? throw new LedgerException("No timer is running.");
        var elapsed = now - timer.StartedAt;
        if (input.Minutes is null && elapsed > LongTimer) throw new LedgerException("This timer ran for more than 8 hours.  Enter how long you really worked.");
        var minutes = input.Minutes ?? Math.Max(1, (int)Math.Round(elapsed.TotalMinutes, MidpointRounding.AwayFromZero));
        var id = await SaveAsync(null, new(DateOnly.FromDateTime(DateTime.SpecifyKind(timer.StartedAt, DateTimeKind.Utc).ToLocalTime()), input.ProjectId, input.ServiceId, minutes, input.Notes, input.IsBillable), user);
        db.Timers.Remove(timer);
        await db.SaveChangesAsync();
        return id;
    });

    public async Task DiscardAsync() => await db.Timers.ExecuteDeleteAsync();

    public async Task<int> RoundingAsync() => await db.Company.Select(c => c.TimeRounding).SingleAsync();

    /// <summary>Applies to time saved from now on.  Earlier entries keep what they had.</summary>
    public async Task SetRoundingAsync(int minutes, string user)
    {
        if (!RoundingChoices.Contains(minutes)) throw new LedgerException("Choose exact time, 6 minutes, or 15 minutes.");
        (await db.Company.SingleAsync()).TimeRounding = minutes;
        db.Note(user, "Changed", "Company", 1, minutes == 0 ? "Bill exact time" : $"Round billed time up to {minutes} minutes");
        await db.SaveChangesAsync();
    }

    private async Task CheckAsync(TimerInput input)
    {
        if (input.ProjectId is not null && !await db.Projects.AnyAsync(p => p.Id == input.ProjectId)) throw new LedgerException("Choose a project from the list.");
        if (input.ServiceId is not null && !await db.Services.AnyAsync(s => s.Id == input.ServiceId)) throw new LedgerException("Choose a service from the list.");
    }

    private async Task<TimeEntry> LoadAsync(int id)
    {
        var entry = await db.Time.Include(t => t.Invoice).ThenInclude(i => i!.Transaction).SingleOrDefaultAsync(t => t.Id == id) ?? throw new RecordNotFoundException("time entry");
        return entry.InvoiceId is null ? entry : throw new LedgerException($"This time is on invoice {entry.Invoice!.Transaction.Number}, so it can't change.  Take it off the invoice first.");
    }
}
