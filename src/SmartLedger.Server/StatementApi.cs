using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

/// <summary>Customer statements, on screen, as PDFs, and by email.</summary>
public static class StatementApi
{
    public static void MapStatements(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/statements");
        group.MapGet("", async (StatementKind kind, DateOnly? from, DateOnly to, CustomerStatementService statements) => await statements.ListAsync(kind, from, to));
        group.MapGet("/{customerId:int}", async (int customerId, StatementKind kind, DateOnly? from, DateOnly to, CustomerStatementService statements) => await statements.CreateAsync(customerId, kind, from, to));

        // Several customers become one file, each starting on a new page.
        group.MapGet("/pdf", async (string customers, StatementKind kind, DateOnly? from, DateOnly to, LedgerDb db, CustomerStatementService statements) =>
        {
            var ids = customers.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => int.TryParse(x, out var id) ? id : 0).Distinct().ToList();
            if (ids.Count is 0 or > 500) throw new LedgerException("Choose at least one customer.");
            var files = new List<(string Name, byte[] Pdf)>();
            foreach (var id in ids)
            {
                var customer = await CustomerAsync(db, id);
                files.Add((customer.Name, await PdfAsync(db, customer, await statements.CreateAsync(id, kind, from, to))));
            }
            return TypedResults.File(files.Count == 1 ? files[0].Pdf : Join(files.Select(f => f.Pdf)), "application/pdf", files.Count == 1 ? FileName(files[0].Name, to) : $"Statements {to:yyyy-MM-dd}.pdf");
        });

        group.MapGet("/{customerId:int}/email", async (int customerId, StatementKind kind, DateOnly? from, DateOnly to, LedgerDb db, CustomerStatementService statements, EmailSender sender, EmailSecrets secrets) =>
            await EmailApi.DraftAsync(await SubjectAsync(db, statements, customerId, kind, from, to), await EmailApi.WordingAsync(db, EmailKind.Statement), sender, secrets));
        group.MapPost("/{customerId:int}/email", async (int customerId, StatementKind kind, DateOnly? from, DateOnly to, EmailRequest input, LedgerDb db, CustomerStatementService statements, EmailSender sender, ClaimsPrincipal user) =>
        {
            await EmailApi.SendAsync(db, sender, new() { CustomerId = customerId }, await SubjectAsync(db, statements, customerId, kind, from, to), input, user.UserName(), "Customer", customerId);
            return TypedResults.NoContent();
        });
        group.MapGet("/{customerId:int}/emails", async (int customerId, LedgerDb db) => await EmailApi.HistoryAsync(db.Emails.Where(e => e.CustomerId == customerId), null));
    }

    private static async Task<Customer> CustomerAsync(LedgerDb db, int id) => await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id) ?? throw new RecordNotFoundException("customer");

    private static async Task<EmailApi.Subject> SubjectAsync(LedgerDb db, CustomerStatementService statements, int customerId, StatementKind kind, DateOnly? from, DateOnly to)
    {
        var customer = await CustomerAsync(db, customerId);
        var statement = await statements.CreateAsync(customerId, kind, from, to);
        return new($"Statement for {customer.Name}", 0, customer, FileName(customer.Name, to), await EmailApi.ValuesAsync(db, customer, new()
        {
            ["Date"] = EmailApi.Long(to), ["Balance"] = Money.Format(Money.ToCents(statement.Balance)),
        }), () => PdfAsync(db, customer, statement));
    }

    private static async Task<byte[]> PdfAsync(LedgerDb db, Customer customer, CustomerStatement statement) => SalesPdf.Statement(await db.Company.AsNoTracking().SingleAsync(), customer, statement, await OwnFieldService.PrintedAsync(db, customer.Id, [], ""));

    private static string FileName(string customer, DateOnly to) => SalesApi.FileName($"Statement {customer} {to:yyyy-MM-dd}");

    private static byte[] Join(IEnumerable<byte[]> files)
    {
        using var all = new PdfDocument();
        foreach (var file in files)
        {
            using var stream = new MemoryStream(file);
            using var one = PdfReader.Open(stream, PdfDocumentOpenMode.Import);
            foreach (var page in one.Pages) all.AddPage(page);
        }
        using var output = new MemoryStream();
        all.Save(output, closeStream: false);
        return output.ToArray();
    }
}
