using System.Net;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Tests;

public class TemplateTests
{
    [Fact]
    public async Task Templates_are_saved_replaced_and_deleted_without_touching_the_books()
    {
        await using var b = await TestBooks.CreateAsync();
        await using var db = b.Open();
        var templates = new TemplateService(db);
        await templates.SaveAsync(new("Payroll from a provider", "Payroll", [new(b.Id("Officer Compensation"), false, 0, "Gross pay"), new(b.Id("Payroll Liabilities"), true, 0, "Taxes"), new(b.Id("Checking"), true, 0, "Take-home pay")]), "t");
        var payroll = Assert.Single(await templates.ListAsync());
        Assert.Equal([(b.Id("Officer Compensation"), false), (b.Id("Payroll Liabilities"), true), (b.Id("Checking"), true)], payroll.Lines.Select(l => (l.AccountId, l.IsCredit)));

        await templates.SaveAsync(new("PAYROLL from a provider", "Monthly", [new(b.Id("Rent"), false, 850.55m, "Rent"), new(b.Id("Checking"), true, 850.55m, "")]), "t");
        var replaced = Assert.Single(await templates.ListAsync());
        Assert.Equal((payroll.Id, "Monthly", 2, 850.55m), (replaced.Id, replaced.Memo, replaced.Lines.Count, replaced.Lines[1].Amount));
        Assert.Equal(2, await db.Set<EntryTemplateLine>().CountAsync());
        Assert.Empty(await b.BalancesAsync("2026-12-31"));

        TemplateLine ok = new(b.Id("Rent"), false, 1m, "");
        foreach (var bad in new TemplateInput[] { new(" ", "", [ok, ok]), new("x", "", [ok]), new("x", "", [ok, ok with { Amount = -1m }]), new("x", "", [ok, ok with { AccountId = 0 }]), new("x", "", [ok, ok with { AccountId = b.Id("Accounts Receivable") }]) })
            await Assert.ThrowsAnyAsync<LedgerException>(() => templates.SaveAsync(bad, "t"));
        await templates.DeleteAsync(replaced.Id, "t");
        Assert.Empty(await templates.ListAsync());
        await Assert.ThrowsAsync<RecordNotFoundException>(() => templates.DeleteAsync(replaced.Id, "t"));
    }

    [Fact]
    public async Task Only_the_owner_sees_templates()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        Assert.Empty((await owner.GetAsync("/api/journal-templates")).EnumerateArray());
        await (await server.NewClientAsync()).ExpectAsync(HttpStatusCode.Unauthorized, HttpMethod.Get, "/api/journal-templates");
    }
}
