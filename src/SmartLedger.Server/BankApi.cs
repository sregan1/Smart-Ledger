using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

/// <param name="BookBalance">What the books say today.  For a card, a positive number is what you owe.</param>
/// <param name="ConnectionProblem">Why its bank connection isn't bringing everything in.</param>
public record BankAccountInfo(int Id, string Name, bool IsCard, decimal BookBalance, int ToReview, DateTime? LastImport, decimal? BankBalance, DateOnly? BankBalanceDate, bool IsConnected, string ConnectionProblem);
public record UndoRequest(string? OverrideReason = null);
public record AcceptRequest(IReadOnlyList<int> LineIds);
public record AcceptResult(int Done, IReadOnlyList<string> Problems);
public record BankRuleInfo(int Id, string Text, bool MoneyIn, int? VendorId, string? VendorName, int AccountId, string AccountName, bool IsAutomatic);
public record AutomaticUpdate(bool Automatic);
/// <param name="Others">Other lines an automatic rule added at the same time.</param>
public record SortResult(int Others);

public static class BankApi
{
    private const int MaxFileBytes = 12 * 1024 * 1024;

    public static void MapBank(this RouteGroupBuilder api)
    {
        var bank = api.MapGroup("/bank");
        bank.MapGet("/accounts", async (LedgerDb db) =>
        {
            var rows = await db.Accounts.Where(a => a.IsActive && (a.Type == AccountType.Bank || a.Type == AccountType.CreditCard)).OrderBy(a => a.Number).ThenBy(a => a.Name).Select(a => new
            {
                a.Id, a.Name, a.Type, Balance = db.Lines.Where(l => l.AccountId == a.Id && !l.Transaction.IsVoid).Sum(l => l.Cents), ToReview = db.BankLines.Count(l => l.AccountId == a.Id && l.Status == BankLineStatus.ToReview),
                Last = db.BankImports.Where(i => i.AccountId == a.Id).Max(i => (DateTime?)i.At),
                Bank = db.BankImports.Where(i => i.AccountId == a.Id && i.BalanceCents != null && i.BalanceDate != null).OrderByDescending(i => i.BalanceDate).Select(i => new { i.BalanceCents, i.BalanceDate }).FirstOrDefault(),
                Feed = db.BankFeeds.Where(f => f.AccountId == a.Id).Select(f => new { f.BalanceCents, f.BalanceDate, f.Problem }).FirstOrDefault(),
            }).ToListAsync();
            return rows.Select(r =>
            {
                var sign = r.Type == AccountType.CreditCard ? -1 : 1;
                // Whichever is newer: what the last file said, or the connection.
                var (cents, day) = r.Feed is { BalanceCents: not null } f && !(r.Bank?.BalanceDate > f.BalanceDate) ? (f.BalanceCents, f.BalanceDate) : (r.Bank?.BalanceCents, r.Bank?.BalanceDate);
                return new BankAccountInfo(r.Id, r.Name, sign < 0, Money.FromCents(sign * r.Balance), r.ToReview, r.Last is null ? null : DateTime.SpecifyKind(r.Last.Value, DateTimeKind.Utc),
                    cents is { } b ? Money.FromCents(sign * b) : null, day, r.Feed is not null, r.Feed?.Problem ?? "");
            });
        });
        bank.MapPost("/accounts/{id:int}/import", (int id, BankImportRequest input, BankService service, ClaimsPrincipal user) => service.ImportAsync(id, input, Name(user))).WithMetadata(new RequestSizeLimitAttribute(MaxFileBytes));
        bank.MapGet("/accounts/{id:int}/lines", (int id, BankLineStatus status, BankService service) => service.LinesAsync(id, status));
        bank.MapPost("/accounts/{id:int}/accept", async (int id, AcceptRequest input, BankService service, ClaimsPrincipal user) =>
        {
            var (done, problems) = await service.AcceptAsync(id, input.LineIds, Name(user));
            return new AcceptResult(done, problems);
        });
        bank.MapPost("/lines/{id:int}/match", async (int id, MatchRequest input, BankService service, ClaimsPrincipal user) => { await service.MatchAsync(id, input.TransactionId, Name(user)); return TypedResults.NoContent(); });
        bank.MapPost("/lines/{id:int}/add", async (int id, AddCategoryRequest input, BankService service, ClaimsPrincipal user) => new SortResult(await service.AddAsync(id, input, Name(user))));
        bank.MapPost("/lines/{id:int}/expected", async (int id, UndoRequest input, BankService service, ClaimsPrincipal user) => { await service.AddExpectedAsync(id, Name(user), input.OverrideReason); return TypedResults.NoContent(); });
        bank.MapPost("/lines/{id:int}/payment", async (int id, AddPaymentRequest input, BankService service, ClaimsPrincipal user) => { await service.AddPaymentAsync(id, input, Name(user)); return TypedResults.NoContent(); });
        bank.MapPost("/lines/{id:int}/bill", async (int id, AddBillPaymentRequest input, BankService service, ClaimsPrincipal user) => { await service.AddBillPaymentAsync(id, input, Name(user)); return TypedResults.NoContent(); });
        bank.MapPost("/lines/{id:int}/loan", async (int id, AddLoanPaymentRequest input, BankService service, ClaimsPrincipal user) => { await service.AddLoanPaymentAsync(id, input, Name(user)); return TypedResults.NoContent(); });
        bank.MapPost("/lines/{id:int}/transfer", async (int id, AddTransferRequest input, BankService service, ClaimsPrincipal user) => { await service.AddTransferAsync(id, input, Name(user)); return TypedResults.NoContent(); });
        bank.MapPost("/lines/{id:int}/exclude", async (int id, BankService service, ClaimsPrincipal user) => { await service.ExcludeAsync(id, Name(user)); return TypedResults.NoContent(); });
        bank.MapPost("/lines/{id:int}/undo", async (int id, UndoRequest input, BankService service, ClaimsPrincipal user) => { await service.UndoAsync(id, Name(user), input.OverrideReason); return TypedResults.NoContent(); });

        bank.MapGet("/rules", async (LedgerDb db) => await db.BankRules.OrderBy(r => r.Text)
            .Select(r => new BankRuleInfo(r.Id, r.Text, r.MoneyIn, r.VendorId, r.Vendor == null ? null : r.Vendor.Name, r.AccountId, r.Account.Name, r.IsAutomatic)).ToListAsync());
        bank.MapPut("/rules/{id:int}/automatic", async (int id, AutomaticUpdate input, BankService service, ClaimsPrincipal user) => new SortResult(await service.SetAutomaticAsync(id, input.Automatic, Name(user))));
        bank.MapDelete("/rules/{id:int}", async (int id, BankService service, ClaimsPrincipal user) => { await service.DeleteRuleAsync(id, Name(user)); return TypedResults.NoContent(); });
    }

    private static string Name(ClaimsPrincipal user) => user.Identity?.Name ?? "unknown";
}
