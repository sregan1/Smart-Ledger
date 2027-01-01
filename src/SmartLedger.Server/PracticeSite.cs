using System.Security.Claims;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

/// <summary>Which books this is.  The real ones know where the practice company is, once it's running.</summary>
public class Site
{
    public bool IsPractice { get; init; }
    public string? PracticeUrl { get; set; }
}

/// <summary>
/// The practice company runs beside the real books, on the next port, with its own data folder.
/// It has no sign-in, so nothing real may get in or out: no email, no passwords, and no backup files.
/// </summary>
public class PracticeSite(RequestDelegate next)
{
    private static readonly ClaimsPrincipal Someone = new(new ClaimsIdentity([new Claim(ClaimTypes.Name, PracticeCompany.User), new Claim(ClaimTypes.NameIdentifier, "practice")], "Practice"));

    public async Task InvokeAsync(HttpContext context)
    {
        context.User = Someone;
        if (Refusal(context.Request) is { } reason)
        {
            await Results.Problem(title: reason, statusCode: 400, extensions: new Dictionary<string, object?> { ["code"] = "practice" }).ExecuteAsync(context);
            return;
        }
        await next(context);
    }

    private static string? Refusal(HttpRequest request)
    {
        var path = (request.Path.Value ?? "").TrimEnd('/').ToLowerInvariant();
        var reads = HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method);
        if (path is "/api/setup" or "/api/login" or "/api/logout" or "/api/password" || path.StartsWith("/api/users")) return "The practice company has no sign-in.";
        if (!reads && !path.StartsWith("/api/email/templates/") && (path.StartsWith("/api/email") || path.EndsWith("/email"))) return "The practice company can't send email, so nothing was sent.";
        if (!reads && path.StartsWith("/api/backup-copy") || path == "/api/backups/restore-upload" || reads && path.StartsWith("/api/backups/")) return "Backup files can't go in or out of the practice company, so it never mixes with your real books.";
        return null;
    }

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/practice", async (Site site, LedgerDb db) => site.IsPractice ? await PracticeCompany.InfoAsync(db) : throw new RecordNotFoundException("practice company"));
        api.MapPost("/practice/start-over", async (Site site, PracticeCompany practice) =>
        {
            // This replaces the books, so it must be impossible anywhere else.
            if (!site.IsPractice) throw new RecordNotFoundException("practice company");
            await practice.StartOverAsync(DateOnly.FromDateTime(DateTime.Today));
            return TypedResults.NoContent();
        }).WithMetadata(new LocksBooks());
    }
}
