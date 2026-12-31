using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Tests;

public class SpendingTests
{
    private static async Task<T> DoAsync<T>(TestBooks b, Func<SpendingService, Task<T>> work)
    {
        await using var db = b.Open();
        return await work(new SpendingService(db, new LedgerService(db)));
    }

    private static ExpenseInput Buy(TestBooks b, string date, string from, params (string Account, decimal Amount)[] lines) =>
        new(DateOnly.Parse(date), null, b.Id(from), false, "", "", [.. lines.Select(l => new ExpenseLineInput(b.Id(l.Account), "", l.Amount))]);
    private static TransferInput Move(TestBooks b, string from, string to, decimal amount) => new(new(2027, 1, 20), b.Id(from), b.Id(to), amount, "", "");

    private static async Task AssertSoundAsync(TestBooks b)
    {
        await using var db = b.Open();
        var report = await new ReportService(db).VerifyAsync();
        Assert.True(report.Passed, string.Join("; ", report.Checks.Where(c => !c.Passed).Select(c => c.Detail)));
    }

    [Fact]
    public async Task A_split_card_purchase_a_refund_and_paying_the_card()
    {
        await using var b = await TestBooks.CreateAsync();
        await DoAsync(b, s => s.CreateAsync(Buy(b, "2027-01-05", "Credit Card", ("Office Supplies", 40.10m), ("Computer and Software", 99.99m), ("Office Supplies", -5m)), "t"));
        await DoAsync(b, s => s.CreateAsync(Buy(b, "2027-01-08", "Credit Card", ("Computer and Software", 20m)) with { IsRefund = true }, "t"));
        var owed = await b.BalancesAsync("2027-01-19");
        Assert.Equal((-115.09m, 35.10m, 79.99m), (owed["Credit Card"], owed["Office Supplies"], owed["Computer and Software"]));

        // Paying the card isn't spending again.
        await DoAsync(b, s => s.CreateAsync(Move(b, "Checking", "Credit Card", 115.09m), "t"));
        var paid = await b.BalancesAsync("2027-01-31");
        Assert.Equal((-115.09m, false, 35.10m), (paid["Checking"], paid.ContainsKey("Credit Card"), paid["Office Supplies"]));
        Assert.Equal(await b.BalancesAsync("2027-01-31", cash: true), await b.BalancesAsync("2027-01-31", cash: false));
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task Editing_and_voiding_an_expense()
    {
        await using var b = await TestBooks.CreateAsync();
        var id = await DoAsync(b, s => s.CreateAsync(Buy(b, "2027-01-05", "Checking", ("Rent", 100m)), "t"));
        await DoAsync(b, s => s.UpdateAsync(id, Buy(b, "2027-01-06", "Credit Card", ("Travel", 60m), ("Meals", 15m)) with { Version = 1 }, "t"));
        var after = await b.BalancesAsync("2027-01-31");
        Assert.Equal((-75m, 60m, 15m, 3), (after["Credit Card"], after["Travel"], after["Meals"], after.Count));
        await AssertSoundAsync(b);
        await Assert.ThrowsAsync<StaleRecordException>(() => DoAsync(b, s => s.VoidAsync(id, 1, "t", null)));
        await DoAsync(b, s => s.VoidAsync(id, 2, "t", null));
        Assert.Empty(await b.BalancesAsync("2027-01-31"));
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task An_owner_distribution_is_a_transfer_not_an_expense()
    {
        await using var b = await TestBooks.CreateAsync();
        await DoAsync(b, s => s.CreateAsync(Move(b, "Checking", "Shareholder Distributions", 500m), "t"));
        var after = await b.BalancesAsync("2027-01-31");
        Assert.Equal((-500m, 500m, 2), (after["Checking"], after["Shareholder Distributions"], after.Count));
        await AssertSoundAsync(b);
    }

    [Fact]
    public async Task Mistakes_are_refused()
    {
        await using var b = await TestBooks.CreateAsync();
        var ok = Buy(b, "2027-01-05", "Checking", ("Rent", 100m));
        foreach (var bad in new[]
        {
            ok with { Lines = [] }, ok with { AccountId = b.Id("Rent") }, ok with { VendorId = 99 }, Buy(b, "2027-01-05", "Checking", ("Rent", -5m)), Buy(b, "2027-01-05", "Checking", ("Rent", 5m), ("Travel", -5m)),
            Buy(b, "2027-01-05", "Checking", ("Credit Card", 5m)), Buy(b, "2027-01-05", "Checking", ("Savings", 5m)), Buy(b, "2027-01-05", "Checking", ("Undeposited Funds", 5m)), Buy(b, "2027-01-05", "Checking", ("Rent", 1.001m)),
        }) await Assert.ThrowsAnyAsync<LedgerException>(() => DoAsync(b, s => s.CreateAsync(bad, "t")));
        foreach (var bad in new[]
        {
            Move(b, "Checking", "Checking", 5m), Move(b, "Checking", "Rent", 5m), Move(b, "Checking", "Savings", 0m), Move(b, "Checking", "Savings", -5m), Move(b, "Common Stock", "Loan from Shareholder", 5m),
            Move(b, "Checking", "Undeposited Funds", 5m),
        }) await Assert.ThrowsAnyAsync<LedgerException>(() => DoAsync(b, s => s.CreateAsync(bad, "t")));
        Assert.Empty(await b.BalancesAsync("2027-12-31"));
    }

    [Theory]
    [InlineData("UPDATE Expenses SET Cents = Cents + 1")]
    [InlineData("UPDATE Transfers SET Cents = Cents + 1")]
    [InlineData("DELETE FROM Transfers")]
    public async Task Verify_books_notices_damage(string damage)
    {
        await using var b = await TestBooks.CreateAsync();
        await DoAsync(b, s => s.CreateAsync(Buy(b, "2027-01-05", "Checking", ("Rent", 100m)), "t"));
        await DoAsync(b, s => s.CreateAsync(Move(b, "Checking", "Savings", 5m), "t"));
        await AssertSoundAsync(b);
        await using var db = b.Open();
        await db.Database.ExecuteSqlRawAsync(damage);
        Assert.Contains((await new ReportService(db).VerifyAsync()).Checks, c => c.Name.StartsWith("Expenses") && !c.Passed);
    }

    [Fact]
    public async Task Receipts_are_kept_with_the_expense_and_only_safe_files_are_accepted()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var vendor = await owner.PostAsync("/api/vendors", new { name = "Staples", email = "", phone = "", address = "", notes = "", accountId = await owner.AccountAsync("Office Supplies"), is1099 = false, isActive = true });
        var expense = await owner.PostAsync("/api/expenses", new
        {
            date = "2027-01-05", vendorId = vendor.GetProperty("id").GetInt32(), accountId = await owner.AccountAsync("Checking"), isRefund = false, reference = "101", memo = "",
            lines = new[] { new { accountId = await owner.AccountAsync("Office Supplies"), description = "Paper", amount = 12.5m } },
        });
        var id = expense.GetProperty("id").GetInt32();
        var files = $"/api/transactions/{id}/files";
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, $"{files}?name=a.pdf", Encoding.UTF8.GetBytes("<script>alert(1)</script>"));
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, $"{files}?name=big.png", (byte[])[.. ApiTests.TinyPng, .. new byte[SpendingService.MaxAttachmentBytes]]);
        await owner.ExpectAsync(HttpStatusCode.NotFound, HttpMethod.Post, "/api/transactions/999/files?name=a.png", ApiTests.TinyPng);
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, $"{files}?name={Uri.EscapeDataString("..\\..\\receipt.png")}", ApiTests.TinyPng);
        var file = Assert.Single((await owner.GetAsync(files)).EnumerateArray());
        Assert.Equal("receipt.png", file.GetProperty("name").GetString());
        using var download = await owner.SendAsync(HttpMethod.Get, $"/api/files/{file.GetProperty("id").GetInt32()}");
        Assert.Equal(ApiTests.TinyPng, await download.Content.ReadAsByteArrayAsync());
        var row = (await owner.GetAsync("/api/expenses"))[0];
        Assert.Equal(("Staples", "Office Supplies", 1), (row.GetProperty("vendorName").GetString(), row.GetProperty("category").GetString(), row.GetProperty("files").GetInt32()));
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Delete, $"/api/files/{file.GetProperty("id").GetInt32()}");
        Assert.Equal(0, (await owner.GetAsync(files)).GetArrayLength());
    }

    [Fact]
    public async Task Vendors_import_from_quickbooks()
    {
        await using var b = await TestBooks.CreateAsync();
        await using var db = b.Open();
        var result = await new ImportService(db).RunAsync(ImportKind.Vendors, "Vendor,Main Phone,Bill from 1,Bill from 2,Eligible for 1099,Active Status\nJo Smith,555,Jo Smith,1 Elm,Yes,Active\nJO SMITH,,,,,\nOld Co,,,,No,Not-active\n", null, true, "t");
        Assert.Equal((2, 1), (result.Importing, result.Skipping));
        var saved = await db.Vendors.OrderBy(v => v.Name).ToListAsync();
        Assert.Equal(("Jo Smith\n1 Elm", true, true), (saved[0].Address, saved[0].Is1099, saved[0].IsActive));
        Assert.Equal((false, false), (saved[1].Is1099, saved[1].IsActive));
    }
}
