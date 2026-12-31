using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

public enum ImportKind { Customers, Services, Vendors }

public record ImportField(string Key, string Label, bool Required);
public record ImportRow(int Line, string Name, bool WillImport, string Note);
public record ImportResult(IReadOnlyList<string> Headers, IReadOnlyDictionary<string, int> Mapping, IReadOnlyList<ImportField> Fields,
    IReadOnlyList<ImportRow> Rows, int Importing, int Skipping, bool Applied);

/// <summary>
/// Brings in customer and service lists exported from QuickBooks or a spreadsheet.  It only adds:
/// existing records are never changed, and anything unclear is skipped and reported, not guessed.
/// </summary>
public partial class ImportService(LedgerDb db)
{
    private record Column(string Key, string Label, bool Required, params string[] Names);

    private static readonly Column[] CustomerColumns =
    [
        new("name", "Customer name", true, "Customer", "Name", "Customer Name", "Customer:Job"),
        new("company", "Company", false, "Company", "Company Name"),
        new("contact", "Contact person", false, "Primary Contact", "Contact"),
        new("firstName", "First name", false, "First Name"),
        new("lastName", "Last name", false, "Last Name"),
        new("email", "Email", false, "Main Email", "Email", "E-mail"),
        new("phone", "Phone", false, "Main Phone", "Phone"),
        new("address1", "Address line 1", false, "Bill to 1", "Billing Address", "Address", "Street1"),
        new("address2", "Address line 2", false, "Bill to 2", "Street2"),
        new("address3", "Address line 3", false, "Bill to 3"),
        new("address4", "Address line 4", false, "Bill to 4"),
        new("address5", "Address line 5", false, "Bill to 5"),
        new("terms", "Payment terms", false, "Terms"),
        new("active", "Active status", false, "Active Status", "Active", "Status"),
    ];

    private static readonly Column[] ServiceColumns =
    [
        new("name", "Service name", true, "Item", "Name", "Service", "Item Name"),
        new("description", "Description", false, "Description", "Sales Description"),
        new("rate", "Rate", false, "Price", "Rate", "Sales Price"),
        new("account", "Income account", false, "Account", "Income Account"),
        new("type", "Item type", false, "Type"),
        new("active", "Active status", false, "Active Status", "Active", "Status"),
    ];

    private static readonly Column[] VendorColumns =
    [
        new("name", "Vendor name", true, "Vendor", "Name", "Vendor Name"),
        new("email", "Email", false, "Main Email", "Email", "E-mail"),
        new("phone", "Phone", false, "Main Phone", "Phone"),
        new("address1", "Address line 1", false, "Bill from 1", "Address", "Street1"),
        new("address2", "Address line 2", false, "Bill from 2", "Street2"),
        new("address3", "Address line 3", false, "Bill from 3"),
        new("address4", "Address line 4", false, "Bill from 4"),
        new("address5", "Address line 5", false, "Bill from 5"),
        new("is1099", "Gets a 1099", false, "Eligible for 1099", "1099"),
        new("active", "Active status", false, "Active Status", "Active", "Status"),
    ];

    private static readonly string[] SellableTypes = ["service", "other charge", "non-inventory part", "noninventory part"];

    [GeneratedRegex(@"^Net\s*(\d{1,3})$", RegexOptions.IgnoreCase)]
    private static partial Regex NetTerms();

    public async Task<ImportResult> RunAsync(ImportKind kind, string csv, IReadOnlyDictionary<string, int>? mapping, bool apply, string user)
    {
        var table = Csv.Parse(csv);
        if (table.Count < 2) throw new LedgerException("That file has no rows to import.  The first row should name the columns.");
        var headers = table[0];
        var columns = kind switch { ImportKind.Customers => CustomerColumns, ImportKind.Services => ServiceColumns, _ => VendorColumns };
        var map = mapping is null ? Guess(columns, headers)
            : mapping.Where(m => columns.Any(c => c.Key == m.Key) && m.Value >= 0 && m.Value < headers.Length).ToDictionary();

        var rows = new List<ImportRow>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var missing = columns.FirstOrDefault(c => c.Required && !map.ContainsKey(c.Key));
        if (missing is not null)
        {
            if (apply) throw new LedgerException($"Choose which column holds the {missing.Label.ToLowerInvariant()}.");
        }
        else
        {
            var add = kind switch { ImportKind.Customers => await CustomerAdderAsync(), ImportKind.Services => await ServiceAdderAsync(), _ => await VendorAdderAsync() };
            for (var i = 1; i < table.Count; i++)
            {
                var cells = table[i];
                string Get(string key) => map.TryGetValue(key, out var at) && at < cells.Length ? cells[at] : "";
                var (ok, note) = add(Get);
                rows.Add(new(i + 1, Get("name"), ok, note));
            }
        }

        var importing = rows.Count(r => r.WillImport);
        var applied = apply && importing > 0;
        if (applied)
        {
            db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = user, Action = "Imported", EntityType = kind.ToString(), Summary = $"Imported from a file: {kind.ToString().ToLowerInvariant()} ({importing})" });
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        db.ChangeTracker.Clear(); // A preview leaves nothing behind.
        return new(headers, map, [.. columns.Select(c => new ImportField(c.Key, c.Label, c.Required))], rows, importing, rows.Count - importing, applied);
    }

    private static Dictionary<string, int> Guess(Column[] columns, string[] headers)
    {
        var map = new Dictionary<string, int>();
        foreach (var column in columns)
            foreach (var name in column.Names)
            {
                var at = Array.FindIndex(headers, h => h.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (at < 0) continue;
                map[column.Key] = at;
                break;
            }
        return map;
    }

    private delegate (bool Ok, string Note) Adder(Func<string, string> get);

    private static bool IsInactive(string status) => status.ToLowerInvariant() is "not-active" or "not active" or "inactive" or "no" or "false";

    private async Task<Adder> CustomerAdderAsync()
    {
        var names = (await db.Customers.Select(c => c.Name).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var terms = (await db.Terms.ToListAsync()).ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);
        return get =>
        {
            var name = get("name");
            if (name.Length == 0) return (false, "No name.");
            if (name.Length > 200) return (false, "The name is longer than 200 characters.");
            if (!names.Add(name)) return (false, "Already in your list, or repeated in the file.");

            var notes = new List<string>();
            PaymentTerm? term = null;
            var termName = get("terms");
            if (termName.Length > 0 && !terms.TryGetValue(termName, out term))
            {
                var net = NetTerms().Match(termName);
                if (net.Success && int.Parse(net.Groups[1].Value, CultureInfo.InvariantCulture) <= 365)
                {
                    term = terms[termName] = new PaymentTerm { Name = termName, DueDays = int.Parse(net.Groups[1].Value, CultureInfo.InvariantCulture) };
                    db.Terms.Add(term);
                }
                else notes.Add($"Terms \"{termName}\" weren't recognized, so none are set.");
            }
            if (name.Contains(':')) notes.Add("Looks like a QuickBooks job; it comes in as its own customer.");

            var contact = get("contact");
            if (contact.Length == 0) contact = $"{get("firstName")} {get("lastName")}".Trim();
            var address = string.Join("\n", Enumerable.Range(1, 5).Select(n => get($"address{n}")).Where(line => line.Length > 0));
            db.Customers.Add(new Customer
            {
                Name = name, CompanyName = get("company"), ContactName = contact, Email = get("email"), Phone = get("phone"),
                BillingAddress = address, Term = term, IsActive = !IsInactive(get("active")),
            });
            return (true, string.Join("  ", notes));
        };
    }

    private async Task<Adder> VendorAdderAsync()
    {
        var names = (await db.Vendors.Select(v => v.Name).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return get =>
        {
            var name = get("name");
            if (name.Length == 0) return (false, "No name.");
            if (name.Length > 200) return (false, "The name is longer than 200 characters.");
            if (!names.Add(name)) return (false, "Already in your list, or repeated in the file.");
            db.Vendors.Add(new Vendor
            {
                Name = name, Email = get("email"), Phone = get("phone"), Address = string.Join("\n", Enumerable.Range(1, 5).Select(n => get($"address{n}")).Where(line => line.Length > 0)),
                Is1099 = get("is1099").ToLowerInvariant() is "yes" or "true" or "y", IsActive = !IsInactive(get("active")),
            });
            return (true, "");
        };
    }

    private async Task<Adder> ServiceAdderAsync()
    {
        var names = (await db.Services.Select(s => s.Name).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var income = await db.Accounts.Where(a => a.IsActive && (a.Type == AccountType.Income || a.Type == AccountType.OtherIncome))
            .OrderBy(a => a.Number).ToListAsync();
        var fallback = income.FirstOrDefault(a => a.Name == "Consulting Income") ?? income.FirstOrDefault(a => a.Type == AccountType.Income)
            ?? throw new LedgerException("Add an income account before importing services.");
        return get =>
        {
            var name = get("name");
            var type = get("type");
            if (name.Length == 0) return (false, "No name.");
            if (name.Length > 200) return (false, "The name is longer than 200 characters.");
            if (type.Length > 0 && !SellableTypes.Contains(type.ToLowerInvariant())) return (false, $"Type \"{type}\" isn't a service.");

            var rate = 0m;
            var text = get("rate").Replace("$", "");
            if (text.Length > 0)
            {
                if (!decimal.TryParse(text, NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out rate))
                    return (false, $"\"{get("rate")}\" isn't a rate.");
                try { ListService.CheckRate(rate); }
                catch (LedgerException e) { return (false, e.Message); }
            }
            if (!names.Add(name)) return (false, "Already in your list, or repeated in the file.");

            // QuickBooks writes subaccounts as "Parent:Child".
            var accountName = get("account").Split(':')[^1].Trim();
            var account = income.FirstOrDefault(a => a.Name.Equals(accountName, StringComparison.OrdinalIgnoreCase));
            var note = account is null && accountName.Length > 0 ? $"No income account named \"{accountName}\", so it uses {fallback.Name}." : "";
            db.Services.Add(new Service
            {
                Name = name, Description = get("description"), RateE4 = Money.ToE4(rate), IncomeAccountId = (account ?? fallback).Id,
                IsActive = !IsInactive(get("active")),
            });
            return (true, note);
        };
    }
}
