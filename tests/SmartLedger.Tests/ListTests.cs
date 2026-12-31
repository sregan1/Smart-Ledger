using System.Net;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Tests;

public class CsvTests
{
    [Fact]
    public void Handles_quotes_commas_line_breaks_and_a_byte_order_mark()
    {
        var rows = Csv.Parse("\uFEFFName,Address,Note\r\n\"Acme, Inc.\",\"1 Main St\nSuite 2\",\"says \"\"hi\"\"\"\r\n\r\nBeta,,  padded  \r\n");
        Assert.Equal(3, rows.Count); // the blank line is skipped
        Assert.Equal(["Name", "Address", "Note"], rows[0]);
        Assert.Equal(["Acme, Inc.", "1 Main St\nSuite 2", "says \"hi\""], rows[1]);
        Assert.Equal(["Beta", "", "padded"], rows[2]);
    }

    [Fact]
    public void Reads_a_last_line_without_a_line_break_and_an_inch_mark_mid_field() =>
        Assert.Equal(["6\" pipe", "b"], Assert.Single(Csv.Parse("6\" pipe,b")));

    [Fact]
    public void Rejects_an_unclosed_quote() => Assert.Throws<LedgerException>(() => Csv.Parse("a,b\n\"open,c"));
}

public class ImportTests
{
    private const string Customers =
        "\"\",\"Customer\",\"Company\",\"First Name\",\"Last Name\",\"Main Email\",\"Bill to 1\",\"Bill to 2\",\"Terms\",\"Active Status\"\r\n" +
        "\"\",\"Acme\",\"Acme Corp\",\"Ann\",\"Lee\",\"ap@acme.test\",\"1 Main St\",\"Boston, MA 02110\",\"Net 30\",\"Active\"\r\n" +
        "\"\",\"Beta\",\"\",\"\",\"\",\"\",\"\",\"\",\"Net 10\",\"Not-active\"\r\n" +
        "\"\",\"acme\",\"\",\"\",\"\",\"\",\"\",\"\",\"\",\"\"\r\n" +
        "\"\",\"\",\"No Name Co\",\"\",\"\",\"\",\"\",\"\",\"\",\"\"\r\n" +
        "\"\",\"Gamma\",\"\",\"\",\"\",\"\",\"\",\"\",\"2% 10 Net 30\",\"Active\"\r\n";

    private static async Task<ImportResult> RunAsync(TestBooks b, ImportKind kind, string csv, bool apply)
    {
        await using var db = b.Open();
        return await new ImportService(db).RunAsync(kind, csv, null, apply, "tester");
    }

    [Fact]
    public async Task A_preview_saves_nothing_and_matches_what_is_then_imported()
    {
        await using var b = await TestBooks.CreateAsync();
        var preview = await RunAsync(b, ImportKind.Customers, Customers, apply: false);
        await using (var db = b.Open()) Assert.Equal((0, 5, 0), (await db.Customers.CountAsync(), await db.Terms.CountAsync(), await db.Audit.CountAsync()));

        var result = await RunAsync(b, ImportKind.Customers, Customers, apply: true);
        Assert.Equal(preview.Rows, result.Rows);
        Assert.Equal((3, 2), (result.Importing, result.Skipping));

        await using var saved = b.Open();
        var acme = await saved.Customers.Include(c => c.Term).SingleAsync(c => c.Name == "Acme");
        Assert.Equal(("Acme Corp", "Ann Lee", "ap@acme.test", "1 Main St\nBoston, MA 02110", 30, true),
            (acme.CompanyName, acme.ContactName, acme.Email, acme.BillingAddress, acme.Term!.DueDays, acme.IsActive));
        var beta = await saved.Customers.Include(c => c.Term).SingleAsync(c => c.Name == "Beta");
        Assert.Equal((10, false), (beta.Term!.DueDays, beta.IsActive));
        Assert.Null((await saved.Customers.SingleAsync(c => c.Name == "Gamma")).TermId);
        Assert.Contains("weren't recognized", result.Rows.Single(r => r.Name == "Gamma").Note);
    }

    [Fact]
    public async Task Importing_twice_adds_nothing_and_changes_nothing()
    {
        await using var b = await TestBooks.CreateAsync();
        await RunAsync(b, ImportKind.Customers, Customers, apply: true);
        var again = await RunAsync(b, ImportKind.Customers, Customers.Replace("Acme Corp", "Overwritten"), apply: true);
        Assert.Equal((0, false), (again.Importing, again.Applied));
        await using var db = b.Open();
        Assert.Equal("Acme Corp", (await db.Customers.SingleAsync(c => c.Name == "Acme")).CompanyName);
    }

    [Fact]
    public async Task Rates_are_read_exactly_or_the_row_is_skipped()
    {
        await using var b = await TestBooks.CreateAsync();
        const string csv = "Item,Type,Price,Account\n" +
            "Consulting,Service,\"1,234.56\",Consulting Income\n" +
            "Travel,Other Charge,$0.625,Income:Reimbursed Expense Income\n" +
            "Markup,Service,10%,Consulting Income\n" +
            "Refund,Service,-5,Consulting Income\n" +
            "Fine,Service,1.23456,Consulting Income\n" +
            "Widget,Inventory Part,5,Sales\n" +
            "Other,Service,,Nonexistent\n";
        var result = await RunAsync(b, ImportKind.Services, csv, apply: true);
        Assert.Equal((3, 4), (result.Importing, result.Skipping));

        await using var db = b.Open();
        var saved = await db.Services.Include(s => s.IncomeAccount).ToDictionaryAsync(s => s.Name, s => (Money.FromE4(s.RateE4), s.IncomeAccount.Name));
        Assert.Equal((1234.56m, "Consulting Income"), saved["Consulting"]);
        Assert.Equal((0.625m, "Reimbursed Expense Income"), saved["Travel"]);
        Assert.Equal((0m, "Consulting Income"), saved["Other"]);
    }

    [Fact]
    public async Task A_file_without_a_name_column_asks_for_one()
    {
        await using var b = await TestBooks.CreateAsync();
        const string csv = "Who,Mail\nAcme,a@acme.test\n";
        var preview = await RunAsync(b, ImportKind.Customers, csv, apply: false);
        Assert.Empty(preview.Rows);
        await Assert.ThrowsAsync<LedgerException>(() => RunAsync(b, ImportKind.Customers, csv, apply: true));
        await using var db = b.Open();
        var chosen = await new ImportService(db).RunAsync(ImportKind.Customers, csv, new Dictionary<string, int> { ["name"] = 0, ["email"] = 1 }, true, "tester");
        Assert.Equal(1, chosen.Importing);
    }
}

public class UpgradeTests
{
    /// <summary>Books as the first version left them, with an entry in them.</summary>
    private static async Task<string> FirstVersionBooksAsync(string folder)
    {
        Directory.CreateDirectory(folder);
        var file = new DataPaths(folder).Books;
        await using var db = new LedgerDb(new DbContextOptionsBuilder<LedgerDb>().UseSqlite($"Data Source={file};Pooling=False").Options);
        await db.GetService<IMigrator>().MigrateAsync("Initial");
        await db.Database.ExecuteSqlRawAsync("""
            PRAGMA application_id = 1397507143;
            INSERT INTO Company (Id, Name, Address, Email, Phone, Website, BooksBegin, FiscalYearStartMonth, CashBasis) VALUES (1,'Old','','','','','2027-01-01',1,1);
            """);
        return file;
    }

    [Fact]
    public async Task Upgrading_backs_up_first_and_keeps_the_data()
    {
        var folder = Path.Combine(Path.GetTempPath(), "SmartLedger.Tests", Guid.NewGuid().ToString("N"));
        var file = await FirstVersionBooksAsync(folder);
        var paths = new DataPaths(folder);
        var backups = new BackupService(paths, new BooksGate());
        await backups.PrepareBooksAsync();
        await backups.PrepareBooksAsync(); // nothing left to upgrade, so no second backup

        Assert.Single(backups.List(), x => x.Kind == BackupKind.BeforeUpdate);
        await using (var db = new LedgerDb(new DbContextOptionsBuilder<LedgerDb>().UseSqlite($"Data Source={file};Pooling=False").Options))
        {
            Assert.Equal("Old", (await db.Company.SingleAsync()).Name);
            Assert.Equal(5, await db.Terms.CountAsync());
        }
        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public async Task A_backup_from_the_first_version_can_still_be_restored()
    {
        var folder = Path.Combine(Path.GetTempPath(), "SmartLedger.Tests", Guid.NewGuid().ToString("N"));
        var old = await FirstVersionBooksAsync(folder);
        // The old file needs the built-in accounts, or it wouldn't pass the health check.
        await using (var db = new LedgerDb(new DbContextOptionsBuilder<LedgerDb>().UseSqlite($"Data Source={old};Pooling=False").Options))
        {
            // Written the old way, because accounts have gained a column since then.  The equipment account came later.
            foreach (var t in ChartOfAccounts.SCorporationServices.Where(t => t.Tax != TaxLine.EquipmentSales))
                await db.Database.ExecuteSqlAsync($"INSERT INTO Accounts (Number, Name, Type, Role, Description, IsActive) VALUES ({t.Number}, {t.Name}, {t.Type.ToString()}, {t.Role.ToString()}, '', 1)");
        }
        await using var b = await TestBooks.CreateAsync();
        await b.Backups.RestoreAsync(old, "tester");
        await using var restored = b.Open();
        Assert.Equal("Old", (await restored.Company.SingleAsync()).Name);
        Assert.Equal(5, await restored.Terms.CountAsync());
        // The update gives every standard account the same tax line that new books start with.
        var lines = await restored.Accounts.ToDictionaryAsync(a => a.Name, a => a.TaxLine);
        Assert.All(ChartOfAccounts.SCorporationServices.Where(t => t.Tax != TaxLine.EquipmentSales), t => Assert.Equal(t.Tax, lines[t.Name]));
        Directory.Delete(folder, recursive: true);
    }
}

public class ListApiTests
{
    [Fact]
    public async Task Customers_and_services_are_saved_and_protected()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var income = await owner.AccountAsync("Consulting Income");
        var customer = new { name = "Acme", companyName = "", contactName = "", email = "", phone = "", billingAddress = "", notes = "", termId = 3, isActive = true };
        Assert.Equal("Net 30", (await owner.PostAsync("/api/customers", customer)).GetProperty("termName").GetString());
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/customers", customer); // same name

        var service = new { name = "Advice", description = "", rate = 185.5m, incomeAccountId = income, taxable = false, isActive = true };
        Assert.Equal(185.5m, (await owner.PostAsync("/api/services", service)).GetProperty("rate").GetDecimal());
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/services", service with { name = "Bad", incomeAccountId = await owner.AccountAsync("Checking") });

        // An account a service uses can't stop being an income account.
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Put, $"/api/accounts/{income}", new { number = "4000", name = "Consulting Income", type = "Income", description = "", isActive = false });
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Put, $"/api/accounts/{income}", new { number = "4000", name = "Consulting Income", type = "Expense", description = "", isActive = true });

        var imported = await owner.PostAsync("/api/import/Customers", new { csv = "Customer\nZed\n", mapping = (object?)null, apply = true });
        Assert.Equal(1, imported.GetProperty("importing").GetInt32());
    }

    [Fact]
    public async Task An_unreadable_request_is_refused_politely()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/import/Vendors", new { csv = "a\nb", apply = false });
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/journal", new { date = "not a date" });
    }
}
