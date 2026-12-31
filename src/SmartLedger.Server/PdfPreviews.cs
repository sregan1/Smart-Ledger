using System.Collections.Concurrent;
using SmartLedger.Core;

namespace SmartLedger.Server;

public record PdfPreview(string Url);

/// <summary>PDFs of documents that aren't saved yet.  They are held in memory for a few minutes, so the browser can show them.</summary>
public class PdfPreviews
{
    private static readonly TimeSpan Life = TimeSpan.FromMinutes(10);
    private readonly ConcurrentDictionary<Guid, (byte[] Pdf, DateTime At)> held = new();

    public PdfPreview Hold(byte[] pdf)
    {
        // Only the latest few are kept, so previewing over and over can't fill the memory.
        foreach (var old in held.OrderByDescending(h => h.Value.At).Skip(4).Concat(held.Where(h => h.Value.At < DateTime.UtcNow - Life)).ToList()) held.TryRemove(old.Key, out _);
        var id = Guid.NewGuid();
        held[id] = (pdf, DateTime.UtcNow);
        return new($"/api/pdf-previews/{id}");
    }

    public byte[] Get(Guid id) => held.TryGetValue(id, out var h) && h.At >= DateTime.UtcNow - Life ? h.Pdf : throw new RecordNotFoundException("preview");

    /// <summary>Shows a PDF in the page instead of downloading it.  Only Smart Ledger's own pages may hold it.</summary>
    public static IResult Show(HttpContext http, byte[] pdf, string fileName)
    {
        SecurityHeaders.AllowOwnFrame(http.Response.Headers);
        http.Response.Headers.ContentDisposition = new System.Net.Mime.ContentDisposition { Inline = true, FileName = fileName }.ToString();
        return Results.Bytes(pdf, "application/pdf");
    }
}
