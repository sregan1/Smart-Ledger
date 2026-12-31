using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;
using Shop = SmartLedger.Tests.PaymentTests.Shop;

namespace SmartLedger.Tests;

public class ProjectTests
{
    internal static async Task<T> DoAsync<T>(Shop s, Func<ProjectService, Task<T>> work)
    {
        await using var db = s.Books.Open();
        return await work(new ProjectService(db, new LedgerService(db)));
    }
    internal static async Task<T> SpendAsync<T>(Shop s, Func<SpendingService, Task<T>> work)
    {
        await using var db = s.Books.Open();
        return await work(new SpendingService(db, new LedgerService(db)));
    }
    internal static Task<int> ProjectAsync(Shop s, string name = "Website", ProjectBilling billing = ProjectBilling.Hourly, decimal? rate = null, decimal? fee = null, decimal? included = null, decimal? budget = null, int? customer = null) =>
        DoAsync(s, p => p.SaveAsync(null, new(customer ?? s.Acme, name, billing, rate, fee, included, budget, ""), "tester"));
    private static Task<LedgerException> RefusedAsync(Func<Task> work) => Assert.ThrowsAnyAsync<LedgerException>(work);
    private static SalesInput Sale(Shop s, string number, params (decimal Amount, int? Project)[] lines) => new(s.Acme, number, new(2027, 1, 5), new(2027, 1, 5), "", "", "", 0,
        [.. lines.Select(l => new SalesLineInput(null, "Work", 1, l.Amount, s.Books.Id("Consulting Income"), false, l.Project))]);
    private static ExpenseInput Cost(Shop s, bool refund, params (decimal Amount, int? Project)[] lines) => new(new(2027, 1, 6), null, s.Books.Id("Checking"), refund, "", "", [.. lines.Select(l => new ExpenseLineInput(s.Books.Id("Subcontractors"), "", l.Amount, l.Project))]);

    [Fact]
    public async Task A_project_adds_up_its_live_invoices_and_costs()
    {
        await using var s = await Shop.OpenAsync();
        var (web, other) = (await ProjectAsync(s), await ProjectAsync(s, "Other"));
        var first = await s.SellAsync(x => x.CreateAsync(TransactionType.Invoice, Sale(s, "", (1000, web), (50, null), (200, other)), "t"));
        var second = await s.SellAsync(x => x.CreateAsync(TransactionType.Invoice, Sale(s, "", (70, web)), "t"));
        await s.SellAsync(x => x.CreateAsync(TransactionType.CreditMemo, Sale(s, "", (100.25m, web)), "t"));
        var paid = await SpendAsync(s, x => x.CreateAsync(Cost(s, false, (400, web), (10, null)), "t"));
        await SpendAsync(s, x => x.CreateAsync(Cost(s, true, (30.50m, web)), "t"));
        var details = await DoAsync(s, p => p.GetAsync(web));
        Assert.Equal((969.75m, 369.50m, true), (details.Project.Invoiced, details.Project.Costs, details.Project.InUse));
        Assert.Equal((details.Project.Invoiced, details.Project.Costs), (details.Sales.Sum(x => x.Amount), details.Costs.Sum(x => x.Amount)));

        // Voiding and editing move the figures too.
        await s.SellAsync(x => x.VoidAsync(TransactionType.Invoice, second, 1, "t", null));
        await s.SellAsync(x => x.UpdateAsync(TransactionType.Invoice, first, Sale(s, "1001", (900, web), (50, web)) with { Version = 1 }, "t"));
        await SpendAsync(s, x => x.VoidAsync(paid, 1, "t", null));
        var list = await DoAsync(s, p => p.ListAsync());
        Assert.Equal((849.75m, -30.50m), (list.Single(p => p.Id == web).Invoiced, list.Single(p => p.Id == web).Costs));
        Assert.Equal((0m, 0m, false), (list.Single(p => p.Id == other).Invoiced, list.Single(p => p.Id == other).Costs, list.Single(p => p.Id == other).InUse));
        await s.CheckAsync();
    }

    [Fact]
    public async Task Only_a_projects_own_customer_can_be_billed_for_it()
    {
        await using var s = await Shop.OpenAsync();
        var theirs = await ProjectAsync(s, customer: s.Globex);
        await RefusedAsync(() => s.SellAsync(x => x.CreateAsync(TransactionType.Invoice, Sale(s, "", (10, theirs)), "t")));
        await RefusedAsync(() => s.SellAsync(x => x.CreateAsync(TransactionType.Invoice, Sale(s, "", (10, 999)), "t")));
        await RefusedAsync(() => SpendAsync(s, x => x.CreateAsync(Cost(s, false, (10, 999)), "t")));
        Assert.Empty(await s.Books.BalancesAsync("2027-12-31"));
        await ProjectAsync(s); // the same name is fine for another customer
        await RefusedAsync(() => ProjectAsync(s, "WEBSITE"));
    }

    [Fact]
    public async Task Used_projects_keep_their_customer_and_cannot_be_deleted()
    {
        await using var s = await Shop.OpenAsync();
        var (used, spare) = (await ProjectAsync(s), await ProjectAsync(s, "Spare"));
        await SpendAsync(s, x => x.CreateAsync(Cost(s, false, (10, used)), "t"));
        ProjectInput To(int customer) => new(customer, "Moved", ProjectBilling.Hourly, null, null, null, null, "");
        await RefusedAsync(() => DoAsync(s, p => p.SaveAsync(used, To(s.Globex), "t")));
        await RefusedAsync(() => DoAsync(s, async p => { await p.DeleteAsync(used, "t"); return 0; }));
        await DoAsync(s, p => p.SaveAsync(spare, To(s.Globex), "t"));
        await DoAsync(s, async p => { await p.DeleteAsync(spare, "t"); return 0; });
        Assert.Equal([used], (await DoAsync(s, p => p.ListAsync())).Select(p => p.Id));
    }

    [Fact]
    public async Task Details_are_checked_and_only_the_ones_that_apply_are_kept()
    {
        await using var s = await Shop.OpenAsync();
        await RefusedAsync(() => ProjectAsync(s, " "));
        await RefusedAsync(() => ProjectAsync(s, billing: ProjectBilling.Fixed));
        await RefusedAsync(() => ProjectAsync(s, billing: ProjectBilling.Fixed, fee: -1));
        await RefusedAsync(() => ProjectAsync(s, billing: ProjectBilling.Fixed, fee: 10.005m));
        await RefusedAsync(() => ProjectAsync(s, rate: -1));
        await RefusedAsync(() => ProjectAsync(s, budget: 1.001m));
        await RefusedAsync(() => ProjectAsync(s, customer: 999));
        var id = await ProjectAsync(s, billing: ProjectBilling.Retainer, rate: 187.5m, fee: 900, included: 10.25m, budget: 100);
        var p = (await DoAsync(s, x => x.GetAsync(id))).Project;
        Assert.Equal((187.5m, null, 10.25m, 100m), (p.Rate, p.Fee, p.IncludedHours, p.BudgetHours));
        await DoAsync(s, x => x.SaveAsync(id, new(s.Acme, "Website", ProjectBilling.Fixed, 187.5m, 900, 10, null, ""), "t"));
        p = (await DoAsync(s, x => x.GetAsync(id))).Project;
        Assert.Equal((null, 900m, null, null), (p.Rate, p.Fee, p.IncludedHours, p.BudgetHours));
    }
}
