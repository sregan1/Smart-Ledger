using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

public record CustomerInfo(int Id, string Name, string CompanyName, string ContactName, string Email, string Phone,
    string BillingAddress, string Notes, int? TermId, string? TermName, bool IsActive, bool SendReminders, Dictionary<int, string> Own);
public record ServiceInfo(int Id, string Name, string Description, decimal Rate, int IncomeAccountId, string IncomeAccountName, bool Taxable, bool IsActive);
public record TermInfo(int Id, string Name, int DueDays);
public record ImportRequest(string Csv, Dictionary<string, int>? Mapping, bool Apply);

/// <summary>Customers, services, payment terms, and list imports.</summary>
public static class ListsApi
{
    private const int MaxImportBytes = 5 * 1024 * 1024;

    public static void MapLists(this RouteGroupBuilder api)
    {
        api.MapGet("/customers", async (LedgerDb db) => (await db.Customers.AsNoTracking().Include(c => c.Term).OrderBy(c => c.Name).ToListAsync()).Select(ToInfo));
        api.MapPost("/customers", async (CustomerInput input, ListService lists, LedgerDb db, ClaimsPrincipal user) =>
            await CustomerAsync(db, (await lists.SaveCustomerAsync(null, input, Name(user))).Id));
        api.MapPut("/customers/{id:int}", async (int id, CustomerInput input, ListService lists, LedgerDb db, ClaimsPrincipal user) =>
            await CustomerAsync(db, (await lists.SaveCustomerAsync(id, input, Name(user))).Id));

        api.MapGet("/services", async (LedgerDb db) => (await db.Services.AsNoTracking().Include(s => s.IncomeAccount).OrderBy(s => s.Name).ToListAsync()).Select(ToInfo));
        api.MapPost("/services", async (ServiceInput input, ListService lists, LedgerDb db, ClaimsPrincipal user) =>
            await ServiceAsync(db, (await lists.SaveServiceAsync(null, input, Name(user))).Id));
        api.MapPut("/services/{id:int}", async (int id, ServiceInput input, ListService lists, LedgerDb db, ClaimsPrincipal user) =>
            await ServiceAsync(db, (await lists.SaveServiceAsync(id, input, Name(user))).Id));

        api.MapGet("/tags", (TagService tags) => tags.ListAsync());
        api.MapPost("/tags", async (TagInput input, TagService tags, ClaimsPrincipal user) => { await tags.SaveAsync(null, input, Name(user)); return await tags.ListAsync(); });
        api.MapPut("/tags/{id:int}", async (int id, TagInput input, TagService tags, ClaimsPrincipal user) => { await tags.SaveAsync(id, input, Name(user)); return await tags.ListAsync(); });
        api.MapDelete("/tags/{id:int}", async (int id, TagService tags, ClaimsPrincipal user) => { await tags.DeleteAsync(id, Name(user)); return await tags.ListAsync(); });
        api.MapGet("/own-fields", (OwnFieldService fields) => fields.ListAsync());
        api.MapPost("/own-fields", async (OwnFieldInput input, OwnFieldService fields, ClaimsPrincipal user) => { await fields.SaveAsync(null, input, Name(user)); return await fields.ListAsync(); });
        api.MapPut("/own-fields/{id:int}", async (int id, OwnFieldInput input, OwnFieldService fields, ClaimsPrincipal user) => { await fields.SaveAsync(id, input, Name(user)); return await fields.ListAsync(); });
        api.MapDelete("/own-fields/{id:int}", async (int id, OwnFieldService fields, ClaimsPrincipal user) => { await fields.DeleteAsync(id, Name(user)); return await fields.ListAsync(); });
        api.MapGet("/terms", async (LedgerDb db) => await db.Terms.OrderBy(t => t.DueDays).ThenBy(t => t.Name)
            .Select(t => new TermInfo(t.Id, t.Name, t.DueDays)).ToListAsync());
        api.MapPost("/terms", async (TermInput input, ListService lists, ClaimsPrincipal user) => ToInfo(await lists.SaveTermAsync(null, input, Name(user))));
        api.MapPut("/terms/{id:int}", async (int id, TermInput input, ListService lists, ClaimsPrincipal user) => ToInfo(await lists.SaveTermAsync(id, input, Name(user))));

        api.MapPost("/import/{kind}", (ImportKind kind, ImportRequest input, ImportService imports, ClaimsPrincipal user) =>
        {
            if (!Enum.IsDefined(kind)) throw new LedgerException("Choose what to import.");
            return imports.RunAsync(kind, input.Csv, input.Mapping, input.Apply, Name(user));
        }).WithMetadata(new RequestSizeLimitAttribute(MaxImportBytes));
    }

    private static string Name(ClaimsPrincipal user) => user.Identity?.Name ?? "unknown";
    private static async Task<CustomerInfo> CustomerAsync(LedgerDb db, int id) => ToInfo(await db.Customers.AsNoTracking().Include(c => c.Term).SingleAsync(c => c.Id == id));
    private static async Task<ServiceInfo> ServiceAsync(LedgerDb db, int id) => ToInfo(await db.Services.AsNoTracking().Include(s => s.IncomeAccount).SingleAsync(s => s.Id == id));

    private static CustomerInfo ToInfo(Customer c) => new(c.Id, c.Name, c.CompanyName, c.ContactName, c.Email, c.Phone, c.BillingAddress, c.Notes, c.TermId, c.Term?.Name, c.IsActive, c.SendReminders, OwnValues.Read(c.Own));
    private static ServiceInfo ToInfo(Service s) => new(s.Id, s.Name, s.Description, Money.FromE4(s.RateE4), s.IncomeAccountId, s.IncomeAccount.Name, s.Taxable, s.IsActive);
    private static TermInfo ToInfo(PaymentTerm t) => new(t.Id, t.Name, t.DueDays);
}
