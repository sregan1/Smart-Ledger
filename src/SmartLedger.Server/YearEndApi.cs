using System.IO.Compression;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

/// <summary>Budgets, and the year's reports for an accountant.</summary>
public static class YearEndApi
{
    public static void MapBudgets(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/budgets/{year:int}");
        group.MapGet("", (int year, BudgetService budgets) => budgets.GetAsync(year));
        group.MapGet("/suggest", (int year, BudgetSource source, decimal percent, BudgetService budgets) => budgets.SuggestAsync(year, source, percent));
        group.MapPut("", async (int year, BudgetInput input, BudgetService budgets, ClaimsPrincipal user) => { await budgets.SaveAsync(year, input, user.UserName()); return TypedResults.NoContent(); });
    }

    public static void MapYearEnd(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/year-end/{year:int}");
        group.MapGet("", (int year, ReportService reports) => reports.YearEndAsync(year, DateOnly.FromDateTime(DateTime.Today)));
        group.MapGet("/package", async (int year, LedgerDb db, ReportService reports) =>
        {
            var about = await SubjectAsync(db, reports, year);
            return TypedResults.File(await about.File(), "application/zip", about.FileName);
        });
        group.MapPost("/sent", async (int year, LedgerDb db, ReportService reports, ClaimsPrincipal user) =>
        {
            await SubjectAsync(db, reports, year);
            await reports.MarkYearSentAsync(year, null, user.UserName());
            return TypedResults.NoContent();
        });
        group.MapGet("/email", async (int year, LedgerDb db, ReportService reports, EmailSender sender, EmailSecrets secrets) =>
            await EmailApi.DraftAsync(await SubjectAsync(db, reports, year), await EmailApi.WordingAsync(db, EmailKind.Accountant), sender, secrets));
        group.MapPost("/email", async (int year, EmailRequest input, LedgerDb db, ReportService reports, EmailSender sender, ClaimsPrincipal user) =>
        {
            var record = new EmailRecord { YearEnd = await EndAsync(db, year) };
            await EmailApi.SendAsync(db, sender, record, await SubjectAsync(db, reports, year), input, user.UserName(), "Year", year);
            await reports.MarkYearSentAsync(year, record.To, user.UserName());
            return TypedResults.NoContent();
        });
        group.MapGet("/emails", async (int year, LedgerDb db) => { var end = await EndAsync(db, year); return await EmailApi.HistoryAsync(db.Emails.Where(e => e.YearEnd == end), null); });
    }

    private static async Task<DateOnly> EndAsync(LedgerDb db, int year)
    {
        if (year is < 1980 or > 2199) throw new LedgerException("Choose a year.");
        return new DateOnly(year, await db.Company.Select(c => c.FiscalYearStartMonth).SingleAsync(), 1).AddYears(1).AddDays(-1);
    }

    private static async Task<EmailApi.Subject> SubjectAsync(LedgerDb db, ReportService reports, int year)
    {
        var end = await EndAsync(db, year);
        if (end >= DateOnly.FromDateTime(DateTime.Today)) throw new LedgerException("That year isn't over yet.");
        var company = await db.Company.AsNoTracking().SingleAsync();
        var name = SalesApi.FileName($"{company.Name} reports for {end:yyyy-MM-dd}").Replace(".pdf", ".zip");
        return new($"Reports for the year ended {EmailApi.Long(end)}", 0, new() { Name = "Accountant", Email = company.AccountantEmail }, name,
            new() { ["CompanyName"] = company.Name, ["YearEnd"] = EmailApi.Long(end) }, async () => Pack(await reports.YearPackageAsync(year)));
    }

    /// <summary>A name you chose may hold characters that mean something in a path.</summary>
    private static string Safe(string name) => string.Concat(name.Select(c => char.IsControl(c) || @"\/:*?""<>|".Contains(c) ? '_' : c));

    /// <summary>One file with each report twice: a PDF to read, and an Excel file to work with.</summary>
    public static byte[] Pack(IReadOnlyList<Report> reports)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            for (var i = 0; i < reports.Count; i++)
                foreach (var (folder, end, bytes) in new[] { ("PDF", "pdf", ReportFiles.Pdf(reports[i])), ("Excel", "xlsx", ReportFiles.Excel(reports[i])) })
                {
                    using var file = zip.CreateEntry($"{folder}/{i + 1} {Safe(reports[i].FileName)}.{end}", CompressionLevel.Fastest).Open();
                    file.Write(bytes);
                }
        return output.ToArray();
    }
}
