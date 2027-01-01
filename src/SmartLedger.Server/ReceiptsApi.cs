using System.Diagnostics;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace SmartLedger.Server;

/// <summary>Reads the words on a receipt.  Everything happens on this computer.</summary>
public class ReceiptReader(DataPaths paths, ILogger<ReceiptReader> log)
{
    private static readonly SemaphoreSlim TwoAtATime = new(2, 2);
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(30);

    /// <summary>Null when it can't be read.  The receipt is still kept, and you can choose its charge yourself.</summary>
    public async Task<string?> ReadAsync(byte[] data)
    {
        var isPdf = data.AsSpan().StartsWith("%PDF-"u8);
        if (isPdf && ReadPdf(data) is { } text) return text;
        return await ReadPictureAsync(data, isPdf);
    }

    private static ProcessStartInfo ReaderFor(string file, bool isPdf)
    {
        var windows = OperatingSystem.IsWindows();
        var script = Path.Combine(AppContext.BaseDirectory, "Reading", windows ? "read-receipt.ps1" : "read-receipt.js");
        var start = new ProcessStartInfo(windows ? Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe") : "/usr/bin/osascript")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
        foreach (var a in windows ? ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script, "-Path", file] : new[] { "-l", "JavaScript", script, file }) start.ArgumentList.Add(a);
        if (isPdf) start.ArgumentList.Add(windows ? "-Pdf" : "pdf");
        return start;
    }

    private string? ReadPdf(byte[] data)
    {
        try
        {
            using var pdf = PdfDocument.Open(data);
            var text = string.Join('\n', Enumerable.Range(1, Math.Min(pdf.NumberOfPages, 5)).Select(n => Rows(pdf.GetPage(n))));
            // A scan has pictures but no words.
            return text.Count(char.IsLetterOrDigit) >= 15 ? text : null;
        }
        catch (Exception e) { log.LogInformation(e, "This PDF's words couldn't be read directly."); return null; }
    }

    /// <summary>The words as they sit on the page.  A file can hold every label first and every amount after, which would part "Total" from its amount.</summary>
    private static string Rows(Page page)
    {
        var rows = new List<List<Word>>();
        foreach (var word in page.GetWords().Where(w => !string.IsNullOrWhiteSpace(w.Text)).OrderByDescending(Middle))
            if (rows.Count > 0 && Math.Abs(rows[^1].Average(Middle) - Middle(word)) <= Math.Max(2, rows[^1].Average(w => w.BoundingBox.Height) * 0.55)) rows[^1].Add(word);
            else rows.Add([word]);
        return string.Join('\n', rows.Select(r => string.Join(' ', r.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text))));
        static double Middle(Word w) => (w.BoundingBox.Bottom + w.BoundingBox.Top) / 2;
    }

    /// <summary>For a photo, or a PDF that's only a picture.</summary>
    public async Task<string?> ReadPictureAsync(byte[] data, bool isPdf)
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS()) return null;
        var file = Path.Combine(paths.Root, $"read-{Guid.NewGuid():N}{(isPdf ? ".pdf" : ".img")}");
        await TwoAtATime.WaitAsync();
        try
        {
            await File.WriteAllBytesAsync(file, data);
            var start = ReaderFor(file, isPdf);
            using var reader = Process.Start(start)!;
            using var limit = new CancellationTokenSource(Longest);
            try
            {
                var (words, problem) = (reader.StandardOutput.ReadToEndAsync(limit.Token), reader.StandardError.ReadToEndAsync(limit.Token));
                await reader.WaitForExitAsync(limit.Token);
                if (reader.ExitCode == 0) return await words;
                log.LogWarning("A receipt couldn't be read: {Problem}", await problem);
            }
            catch (OperationCanceledException) { reader.Kill(entireProcessTree: true); log.LogWarning("Reading a receipt took too long, so it was stopped."); }
            return null;
        }
        catch (Exception e) { log.LogWarning(e, "A receipt couldn't be read."); return null; }
        finally { TwoAtATime.Release(); File.Delete(file); }
    }
}

public static class ReceiptsApi
{
    public record AttachReceiptInput(int ExpenseId);
    public record ReceiptNeededInput(bool Needed);
    /// <param name="Amount">Charges smaller than this aren't listed as missing a receipt.</param>
    public record ReceiptLeast(decimal Amount);

    public static void MapReceipts(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/receipts");
        group.MapGet("/", (ReceiptService service) => service.ListAsync(DateOnly.FromDateTime(DateTime.Today)));
        // The body is the file itself.
        group.MapPost("/", async (string name, HttpRequest request, ReceiptService service, ReceiptReader reader) =>
        {
            var data = await SpendingApi.ReadBodyAsync(request);
            SpendingService.CheckFile(name, data);
            await service.AddAsync(name, data, await reader.ReadAsync(data));
            return TypedResults.NoContent();
        });
        group.MapGet("/{id:int}/file", async (int id, LedgerDb db) =>
        {
            var file = await db.Receipts.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id) ?? throw new RecordNotFoundException("receipt");
            return Results.File(file.Data, file.ContentType, file.Name);
        });
        group.MapPost("/{id:int}/attach", async (int id, AttachReceiptInput input, ReceiptService service, ClaimsPrincipal user) => { await service.AttachAsync(id, input.ExpenseId, user.Identity?.Name ?? "unknown"); return TypedResults.NoContent(); });
        group.MapDelete("/{id:int}", async (int id, ReceiptService service) => { await service.RemoveAsync(id); return TypedResults.NoContent(); });
        group.MapGet("/missing", (DateOnly from, DateOnly to, ReceiptService service) => service.MissingAsync(from, to));
        group.MapGet("/least", async (ReceiptService service) => new ReceiptLeast(await service.LeastAsync()));
        group.MapPut("/least", async (ReceiptLeast input, ReceiptService service) => { await service.SetLeastAsync(input.Amount); return TypedResults.NoContent(); });
        group.MapPut("/needed/{expenseId:int}", async (int expenseId, ReceiptNeededInput input, ReceiptService service) => { await service.SetNeededAsync(expenseId, input.Needed); return TypedResults.NoContent(); });
    }
}
