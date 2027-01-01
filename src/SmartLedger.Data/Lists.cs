using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

public record CustomerInput(string Name, string CompanyName, string ContactName, string Email, string Phone,
    string BillingAddress, string Notes, int? TermId, bool IsActive = true, bool SendReminders = true, Dictionary<int, string>? Own = null);

public record ServiceInput(string Name, string Description, decimal Rate, int IncomeAccountId, bool Taxable, bool IsActive = true);

public record TermInput(string Name, int DueDays);

/// <summary>Saving customers, services, and payment terms.  Screens and imports both come through here.</summary>
public class ListService(LedgerDb db)
{
    private const int MaxName = 200;
    private const decimal MaxRate = 1_000_000_000m;

    public async Task<Customer> SaveCustomerAsync(int? id, CustomerInput input, string user)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var customer = id is null ? db.Customers.Add(new Customer()).Entity
            : await db.Customers.FindAsync(id) ?? throw new RecordNotFoundException("customer");
        var name = CleanName(input.Name, "customer");
        if (await db.Customers.AnyAsync(c => c.Id != id && c.Name == name)) throw new LedgerException($"You already have a customer named {name}.");
        if (input.TermId is not null && !await db.Terms.AnyAsync(t => t.Id == input.TermId)) throw new LedgerException("Choose payment terms from the list.");

        customer.Name = name;
        (customer.CompanyName, customer.ContactName, customer.Email, customer.Phone) =
            (input.CompanyName.Trim(), input.ContactName.Trim(), input.Email.Trim(), input.Phone.Trim());
        (customer.BillingAddress, customer.Notes, customer.TermId, customer.IsActive, customer.SendReminders) =
            (input.BillingAddress.Trim(), input.Notes.Trim(), input.TermId, input.IsActive, input.SendReminders);
        customer.Own = await OwnValues.SaveAsync(db, OwnFieldOn.Customer, customer.Own, input.Own);
        await db.SaveChangesAsync();
        Log(user, id, "Customer", customer.Id, name, customer.IsActive);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return customer;
    }

    public async Task<Service> SaveServiceAsync(int? id, ServiceInput input, string user)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var service = id is null ? new Service() : await db.Services.FindAsync(id) ?? throw new RecordNotFoundException("service");
        var name = CleanName(input.Name, "service");
        if (await db.Services.AnyAsync(s => s.Id != id && s.Name == name)) throw new LedgerException($"You already have a service named {name}.");
        CheckRate(input.Rate);
        var account = await db.Accounts.FindAsync(input.IncomeAccountId);
        if (account is null || AccountRules.ClassOf(account.Type) != AccountClass.Income) throw new LedgerException("Choose an income account for this service.");
        if (!account.IsActive && service.IncomeAccountId != account.Id) throw new LedgerException($"{account.Name} is inactive.  Choose another account.");

        (service.Name, service.Description, service.RateE4) = (name, input.Description.Trim(), Money.ToE4(input.Rate));
        (service.IncomeAccountId, service.Taxable, service.IsActive) = (account.Id, input.Taxable, input.IsActive);
        if (id is null) db.Services.Add(service);
        await db.SaveChangesAsync();
        Log(user, id, "Service", service.Id, name, service.IsActive);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return service;
    }

    public async Task<Vendor> SaveVendorAsync(int? id, VendorInput input, string user)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var vendor = id is null ? new Vendor() : await db.Vendors.FindAsync(id) ?? throw new RecordNotFoundException("vendor");
        var name = CleanName(input.Name, "vendor");
        if (await db.Vendors.AnyAsync(v => v.Id != id && v.Name == name)) throw new LedgerException($"You already have a vendor named {name}.");
        if (input.AccountId is not null && !await db.Accounts.AnyAsync(a => a.Id == input.AccountId && a.Type != AccountType.Bank && a.Type != AccountType.CreditCard && a.Type != AccountType.AccountsReceivable && a.Role != SystemRole.UndepositedFunds))
            throw new LedgerException("Choose a spending category for this vendor.");
        (vendor.Name, vendor.Email, vendor.Phone, vendor.Address, vendor.Notes) = (name, input.Email.Trim(), input.Phone.Trim(), input.Address.Trim(), input.Notes.Trim());
        (vendor.AccountId, vendor.Is1099, vendor.IsActive) = (input.AccountId, input.Is1099, input.IsActive);
        if (id is null) db.Vendors.Add(vendor);
        await db.SaveChangesAsync();
        Log(user, id, "Vendor", vendor.Id, name, vendor.IsActive);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return vendor;
    }

    public async Task<PaymentTerm> SaveTermAsync(int? id, TermInput input, string user)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var term = id is null ? db.Terms.Add(new PaymentTerm()).Entity
            : await db.Terms.FindAsync(id) ?? throw new RecordNotFoundException("payment term");
        var name = CleanName(input.Name, "payment term");
        if (await db.Terms.AnyAsync(t => t.Id != id && t.Name == name)) throw new LedgerException($"You already have terms named {name}.");
        if (input.DueDays is < 0 or > 365) throw new LedgerException("Days until due must be between 0 and 365.");
        (term.Name, term.DueDays) = (name, input.DueDays);
        await db.SaveChangesAsync();
        Log(user, id, "PaymentTerm", term.Id, name, true);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return term;
    }

    public static void CheckRate(decimal rate)
    {
        if (rate is < 0 or > MaxRate) throw new LedgerException("A rate must be zero or more.");
        if (decimal.Round(rate, 4) != rate) throw new LedgerException("A rate can have at most four decimal places.");
    }

    private static string CleanName(string name, string what)
    {
        name = name.Trim();
        if (name.Length == 0) throw new LedgerException($"Enter a name for the {what}.");
        if (name.Length > MaxName) throw new LedgerException($"That name is too long.  Use {MaxName} characters or fewer.");
        return name;
    }

    private void Log(string user, int? requestedId, string type, int id, string name, bool active) => db.Audit.Add(new AuditEntry
    {
        At = DateTime.UtcNow, User = user, Action = requestedId is null ? "Created" : "Changed", EntityType = type, EntityId = id,
        Summary = $"{(type == "PaymentTerm" ? "Payment term" : type)} {name}{(active ? "" : " (inactive)")}",
    });
}
