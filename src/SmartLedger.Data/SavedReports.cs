using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>A report with its choices, kept under a name.</summary>
public class SavedReport
{
    public int Id { get; set; }
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "";
    public ReportKind Kind { get; set; }
    public ReportDates Dates { get; set; }
    /// <summary>Only for dates that don't move.</summary>
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public bool CashBasis { get; set; }
    public ReportCompare Compare { get; set; }
    public bool Detail { get; set; }
    public int? AccountId { get; set; }
    /// <summary>Only what has this tag, or zero for what has none.</summary>
    public int? TagId { get; set; }
    /// <summary>Headings of the columns left out.</summary>
    public List<string> Hide { get; set; } = [];
    /// <summary>A <see cref="ReportDesign"/> as JSON, for one you designed.  Blank for the rest.</summary>
    public string Design { get; set; } = "";
    public ReportDesign? GetDesign() => Design == "" ? null : JsonSerializer.Deserialize<ReportDesign>(Design);
}

/// <summary>Saved reports that are downloaded together.</summary>
public class ReportSet
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>In the order they're put in the file.</summary>
    public List<int> ReportIds { get; set; } = [];
}

public record SavedReportInput(string Name, ReportKind Kind, ReportDates Dates, DateOnly? From, DateOnly? To, bool CashBasis, ReportCompare Compare, bool Detail, int? AccountId, IReadOnlyList<string> Hide, int Version = 0, int? TagId = null, ReportDesign? Design = null);
/// <param name="From">The first day it covers today.</param>
public record SavedReportInfo(int Id, int Version, string Name, ReportKind Kind, ReportDates Dates, DateOnly From, DateOnly To, bool CashBasis, ReportCompare Compare, bool Detail, int? AccountId, IReadOnlyList<string> Hide, int? TagId, ReportDesign? Design);
public record ReportSetInput(string Name, IReadOnlyList<int> ReportIds);
public record ReportSetInfo(int Id, string Name, IReadOnlyList<int> ReportIds);

public class SavedReportService(LedgerDb db, ReportService reports)
{
    public async Task<List<SavedReportInfo>> ListAsync(DateOnly today)
    {
        var company = await db.Company.AsNoTracking().Select(c => new { c.FiscalYearStartMonth, c.BooksBegin }).SingleAsync();
        return [.. (await db.SavedReports.AsNoTracking().OrderBy(r => r.Name).ToListAsync()).Select(r =>
        {
            var (from, to) = r.Dates == ReportDates.Fixed ? (r.From ?? r.To!.Value, r.To!.Value) : ReportPeriods.Resolve(r.Dates, today, company.FiscalYearStartMonth, company.BooksBegin);
            return new SavedReportInfo(r.Id, r.Version, r.Name, r.Kind, r.Dates, from, to, r.CashBasis, r.Compare, r.Detail, r.AccountId, r.Hide, r.TagId, r.GetDesign());
        })];
    }

    public async Task<int> SaveAsync(int? id, SavedReportInput input, string user)
    {
        var r = id is null ? new SavedReport() : await db.SavedReports.FindAsync(id) ?? throw new RecordNotFoundException("saved report");
        if (id is not null && r.Version != input.Version) throw new StaleRecordException();
        var name = NameOf(input.Name);
        if (await db.SavedReports.AnyAsync(x => x.Id != r.Id && x.Name == name)) throw new LedgerException($"You already have a saved report named {name}.");
        if (!Enum.IsDefined(input.Kind) || !Enum.IsDefined(input.Dates) || !Enum.IsDefined(input.Compare)) throw new LedgerException("Choose a report and its dates.");
        if (input.Dates == ReportDates.Fixed && (input.To is null || input.From > input.To)) throw new LedgerException("Check the report's dates.");
        if (input.AccountId is not null && !await db.Accounts.AnyAsync(a => a.Id == input.AccountId)) throw new LedgerException("Choose an account from the list.");
        if (input.TagId is not (null or 0)) await TagService.CheckAsync(db, [input.TagId]);
        if (input.Hide.Count > 20 || input.Hide.Any(h => h.Length is 0 or > 60)) throw new LedgerException("Choose the columns again.");
        var isFixed = input.Dates == ReportDates.Fixed;
        (r.Name, r.Kind, r.Dates, r.From, r.To, r.CashBasis, r.Compare, r.Detail, r.AccountId, r.TagId, r.Hide) = (name, input.Kind, input.Dates, isFixed ? input.From : null, isFixed ? input.To : null, input.CashBasis, input.Compare, input.Detail, input.AccountId, input.TagId, [.. input.Hide]);
        r.Design = input.Kind == ReportKind.YourOwn ? JsonSerializer.Serialize(input.Design ?? new()) : "";
        // Runs it once, so a choice that can't work is caught now and not when a set is sent.
        if (input.Kind == ReportKind.YourOwn) await reports.CreateAsync(input.Kind, new(DateOnly.FromDateTime(DateTime.Today), AccountId: input.AccountId, TagId: input.TagId) { Design = input.Design ?? new() });
        if (id is null) db.SavedReports.Add(r); else r.Version++;
        await db.SaveChangesAsync();
        db.Note(user, id is null ? "Added" : "Changed", "SavedReport", r.Id, name);
        await db.SaveChangesAsync();
        return r.Id;
    }

    public async Task DeleteAsync(int id, string user)
    {
        var r = await db.SavedReports.FindAsync(id) ?? throw new RecordNotFoundException("saved report");
        var sets = (await db.ReportSets.ToListAsync()).Where(s => s.ReportIds.Contains(id)).ToList();
        if (sets.FirstOrDefault(s => s.ReportIds.Count == 1) is { } only) throw new LedgerException($"{r.Name} is the only report in the set {only.Name}.  Delete the set first.");
        foreach (var s in sets) s.ReportIds = [.. s.ReportIds.Where(x => x != id)];
        db.SavedReports.Remove(r);
        db.Note(user, "Deleted", "SavedReport", id, r.Name);
        await db.SaveChangesAsync();
    }

    public async Task<List<ReportSetInfo>> SetsAsync() => [.. (await db.ReportSets.AsNoTracking().OrderBy(s => s.Name).ToListAsync()).Select(s => new ReportSetInfo(s.Id, s.Name, s.ReportIds))];

    public async Task SaveSetAsync(int? id, ReportSetInput input, string user)
    {
        var s = id is null ? new ReportSet() : await db.ReportSets.FindAsync(id) ?? throw new RecordNotFoundException("set of reports");
        var name = NameOf(input.Name);
        if (await db.ReportSets.AnyAsync(x => x.Id != s.Id && x.Name == name)) throw new LedgerException($"You already have a set named {name}.");
        if (input.ReportIds.Count == 0) throw new LedgerException("Tick at least one report.");
        if (input.ReportIds.Count > 30) throw new LedgerException("A set can hold up to 30 reports.");
        if (input.ReportIds.Distinct().Count() != input.ReportIds.Count || await db.SavedReports.CountAsync(r => input.ReportIds.Contains(r.Id)) != input.ReportIds.Count) throw new LedgerException("One of those reports is gone.  Reload the page and try again.");
        (s.Name, s.ReportIds) = (name, [.. input.ReportIds]);
        if (id is null) db.ReportSets.Add(s);
        await db.SaveChangesAsync();
        db.Note(user, id is null ? "Added" : "Changed", "ReportSet", s.Id, name);
        await db.SaveChangesAsync();
    }

    public async Task DeleteSetAsync(int id, string user)
    {
        var s = await db.ReportSets.FindAsync(id) ?? throw new RecordNotFoundException("set of reports");
        db.ReportSets.Remove(s);
        db.Note(user, "Deleted", "ReportSet", id, s.Name);
        await db.SaveChangesAsync();
    }

    /// <summary>Every report in a set, with today's figures.</summary>
    public async Task<(string Name, List<Report> Reports)> RunSetAsync(int id, DateOnly today)
    {
        var set = await db.ReportSets.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id) ?? throw new RecordNotFoundException("set of reports");
        var saved = (await ListAsync(today)).ToDictionary(r => r.Id);
        var result = new List<Report>();
        foreach (var r in set.ReportIds.Select(x => saved[x]))
        {
            var report = await reports.CreateAsync(r.Kind, new(r.To, r.From, r.CashBasis, r.Compare, r.AccountId, r.Detail, [.. r.Hide], r.TagId, r.Name) { Design = r.Design ?? new() });
            // One you designed is already called by its name.
            result.Add(r.Design is null ? report with { FileName = $"{r.Name}, {report.FileName}" } : report);
        }
        return (set.Name, result);
    }

    /// <summary>Stops something a saved report is about from being deleted out from under it.</summary>
    internal static async Task CheckUnusedAsync(LedgerDb db, string what, Func<ReportDesign, bool> uses)
    {
        if ((await db.SavedReports.AsNoTracking().Where(r => r.Design != "").ToListAsync()).FirstOrDefault(r => uses(r.GetDesign()!)) is { } r) throw new LedgerException($"Your saved report {r.Name} uses {what}.  Change or delete that report first.");
    }

    private static string NameOf(string name) => name.Trim() is { Length: > 0 and <= 80 } ok ? ok : throw new LedgerException("Enter a name of up to 80 characters.");
}
