using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;
using Shop = SmartLedger.Tests.PaymentTests.Shop;

namespace SmartLedger.Tests;

public class BillingTests
{
    private static readonly DateOnly Today = new(2027, 4, 10);
    private static async Task<T> DoAsync<T>(Shop s, Func<BillingService, Task<T>> work) { await using var db = s.Books.Open(); return await work(new BillingService(db)); }
    private static async Task<UnbilledWork?> UnbilledAsync(Shop s, int? customer = null) => (await DoAsync(s, b => b.UnbilledAsync(customer ?? s.Acme, Today))).SingleOrDefault();
    private static Task<List<SalesLineInput>> DraftAsync(Shop s, BillingDetail detail = BillingDetail.Service, int[]? time = null, int[]? costs = null, FeeShare[]? fees = null, ExtraShare[]? extras = null) =>
        DoAsync(s, b => b.DraftAsync(new(s.Acme, detail, time ?? [], costs ?? [], fees ?? [], extras ?? []), Today));
    private static SalesInput Sale(Shop s, IReadOnlyList<SalesLineInput> lines, string number = "", int version = 0) => new(s.Acme, number, new(2027, 4, 1), new(2027, 4, 1), "", "", "", 0, lines, version);
    private static Task<int> InvoiceAsync(Shop s, IReadOnlyList<SalesLineInput> lines) => s.SellAsync(x => x.CreateAsync(TransactionType.Invoice, Sale(s, lines), "t"));
    private static Task<int> EditAsync(Shop s, int id, IReadOnlyList<SalesLineInput> lines, int version = 1) => s.SellAsync(async x =>
    {
        await using var db = s.Books.Open();
        return await x.UpdateAsync(TransactionType.Invoice, id, Sale(s, lines, await db.Transactions.Where(t => t.Id == id).Select(t => t.Number).SingleAsync(), version), "t");
    });
    private static Task VoidAsync(Shop s, int id, int version = 1) => s.SellAsync(x => x.VoidAsync(TransactionType.Invoice, id, version, "t", null));
    private static Task<LedgerException> RefusedAsync(Func<Task> work) => Assert.ThrowsAnyAsync<LedgerException>(work);
    private static async Task<decimal> TotalAsync(Shop s, int id) { await using var db = s.Books.Open(); return Money.FromCents(await db.Sales.Where(x => x.Id == id).Select(x => x.TotalCents).SingleAsync()); }
    private static async Task<int> ServiceAsync(Shop s, string name, decimal rate, string account = "Consulting Income")
    {
        await using var db = s.Books.Open();
        return (await new ListService(db).SaveServiceAsync(null, new(name, "", rate, s.Books.Id(account), false), "t")).Id;
    }
    private static Task<int> BuyAsync(Shop s, decimal amount, int customer, int? project = null, decimal markup = 0, string category = "Travel") => ProjectTests.SpendAsync(s, x => x.CreateAsync(
        new ExpenseInput(new(2027, 3, 5), null, s.Books.Id("Checking"), false, "", "Train", [new(s.Books.Id(category), "", amount, project, new(null, customer, markup))]), "t"));
    private static async Task<List<BillableCost>> CostsAsync(Shop s) { await using var db = s.Books.Open(); return await db.BillableCosts.AsNoTracking().OrderBy(c => c.Id).ToListAsync(); }

    [Theory]
    [InlineData(10000.00, 0, 33.3333, 3333.33)]
    [InlineData(10000.00, 6666.66, 33.3333, 3333.34)] // the last stage takes the leftover cent
    [InlineData(100.01, 0, 50, 50.01)]
    [InlineData(100.01, 50.01, 50, 50.00)] // and never goes over
    [InlineData(100.00, 0, 100, 100.00)]
    [InlineData(100.00, 0, 99, 99.00)]
    public void Fee_stages_add_up_exactly(decimal fee, decimal billed, decimal percent, decimal stage) => Assert.Equal(Money.ToCents(stage), BillingRules.Stage(Money.ToCents(fee), Money.ToCents(billed), percent));

    [Fact]
    public void Fee_stages_that_make_no_sense_are_refused()
    {
        foreach (var percent in new[] { 0m, -1, 100.01m }) Assert.Throws<LedgerException>(() => BillingRules.Stage(10000, 0, percent));
        Assert.Throws<LedgerException>(() => BillingRules.Stage(10000, 6000, 50));
    }

    [Theory]
    [InlineData(600, 0, 600, 0), InlineData(601, 0, 600, 1), InlineData(900, 0, 600, 300)]
    [InlineData(1000, 900, 600, 100)] // 300 extra were billed before, so only the new 100
    [InlineData(700, 200, 600, 100)] // what was billed was within the included hours
    [InlineData(500, 0, 600, 0), InlineData(90, 60, 0, 30)]
    public void Extra_retainer_hours_are_billed_once(int total, int billed, int included, int extra) => Assert.Equal(extra, BillingRules.Extra(total, billed, included));

    [Fact]
    public async Task Minutes_are_added_up_before_they_become_hours()
    {
        await using var s = await Shop.OpenAsync();
        var web = await ProjectTests.ProjectAsync(s, rate: 140m);
        // Three times 20 minutes is exactly one hour.  Rounding each to 0.3333 hours first would lose two cents.
        var ids = new[] { await TimeTests.WorkAsync(s, web, "2027-03-01", 20), await TimeTests.WorkAsync(s, web, "2027-03-02", 20), await TimeTests.WorkAsync(s, web, "2027-03-03", 20) };
        var line = Assert.Single(await DraftAsync(s, time: ids));
        Assert.Equal((1m, 140m), (line.Quantity, line.Rate));
        Assert.Equal(140m, (await UnbilledAsync(s))!.Total);
        var more = await TimeTests.WorkAsync(s, web, "2027-03-04", 7);
        line = Assert.Single(await DraftAsync(s, time: [.. ids, more]));
        Assert.Equal(1.1167m, line.Quantity);
        Assert.Equal(156.34m, await TotalAsync(s, await InvoiceAsync(s, [line]))); // 1.1167 × 140
        Assert.Null(await UnbilledAsync(s));
        await s.CheckAsync();
    }

    [Fact]
    public async Task Lines_are_grouped_by_project_service_or_entry()
    {
        await using var s = await Shop.OpenAsync();
        var (design, advice) = (await ServiceAsync(s, "Design", 100), await ServiceAsync(s, "Advice", 200, "Reimbursed Expense Income"));
        var (own, web) = (await ProjectTests.ProjectAsync(s, "Own rate", rate: 150), await ProjectTests.ProjectAsync(s));
        var ids = new List<int>();
        foreach (var (project, service, minutes) in new (int, int?, int)[] { (web, design, 60), (web, advice, 30), (web, design, 60), (own, design, 60), (own, null, 30) }) ids.Add(await TimeTests.WorkAsync(s, project, "2027-03-01", minutes, service, notes: "Did it"));
        var perService = await DraftAsync(s, BillingDetail.Service, [.. ids]);
        Assert.Equal([(1m, 150m), (0.5m, 150m), (2m, 100m), (0.5m, 200m)], perService.Select(l => (l.Quantity, l.Rate)));
        Assert.Equal(["Own rate, Design", "Own rate", "Website, Design", "Website, Advice"], perService.Select(l => l.Description));
        var perProject = await DraftAsync(s, BillingDetail.Project, [.. ids]);
        // Different rates can't share a line.
        Assert.Equal([("Own rate", 1.5m, 150m), ("Website", 2m, 100m), ("Website", 0.5m, 200m)], perProject.Select(l => (l.Description, l.Quantity, l.Rate)));
        var perEntry = await DraftAsync(s, BillingDetail.Entry, [.. ids]);
        Assert.Equal((5, "Mar 1, Design, Did it"), (perEntry.Count, perEntry[2].Description));
        foreach (var way in new[] { perService, perProject, perEntry })
        {
            Assert.Equal(525m, way.Sum(l => l.Quantity * l.Rate));
            Assert.Equal(ids.Order(), way.SelectMany(l => l.TimeIds!).Order());
        }
        Assert.Equal(s.Books.Id("Reimbursed Expense Income"), perService[3].AccountId);
        Assert.Equal(525m, (await UnbilledAsync(s))!.Total);
    }

    [Fact]
    public async Task Work_is_billed_once_and_comes_back_when_it_is_let_go()
    {
        await using var s = await Shop.OpenAsync();
        var web = await ProjectTests.ProjectAsync(s, rate: 100);
        var (a, b) = (await TimeTests.WorkAsync(s, web, "2027-03-01", 60), await TimeTests.WorkAsync(s, web, "2027-03-02", 90));
        await BuyAsync(s, 50, s.Acme, web);
        var cost = (await CostsAsync(s)).Single().Id;
        var draft = await DraftAsync(s, BillingDetail.Entry, [a, b], [cost]);
        var first = await InvoiceAsync(s, draft);
        Assert.Equal(300m, await TotalAsync(s, first));
        Assert.Null(await UnbilledAsync(s));
        await RefusedAsync(() => DraftAsync(s, time: [a]));
        await RefusedAsync(() => InvoiceAsync(s, draft));
        await RefusedAsync(() => TimeTests.DoAsync(s, t => t.SaveAsync(a, new(new(2027, 3, 1), web, null, 61, ""), "t")));
        await RefusedAsync(() => TimeTests.DoAsync(s, async t => { await t.DeleteAsync(a, "t"); return 0; }));
        await RefusedAsync(() => TimeTests.DoAsync(s, async t => { await t.SaveCellAsync(new(new(2027, 3, 1), web, null, 0), "t"); return 0; }));

        // Taking a line off returns only its work, and putting it back takes it again.
        await EditAsync(s, first, [draft[0], draft[2]]);
        Assert.Equal([b], (await UnbilledAsync(s))!.Time.Select(t => t.Id));
        var second = await InvoiceAsync(s, [draft[1]]);
        await RefusedAsync(() => EditAsync(s, first, draft, 2));
        Assert.Equal(150m, await TotalAsync(s, first)); // the refused edit changed nothing
        await VoidAsync(s, second);
        await EditAsync(s, first, draft, 2);
        Assert.Null(await UnbilledAsync(s));
        await VoidAsync(s, first, 3);
        Assert.Equal((2, 1, 300m), (await UnbilledAsync(s)) is { } w ? (w.Time.Count, w.Costs.Count, w.Total) : default);
        await InvoiceAsync(s, draft);
        await s.CheckAsync();
    }

    [Fact]
    public async Task A_line_can_only_bill_its_own_customers_and_projects_work()
    {
        await using var s = await Shop.OpenAsync();
        var (web, other, theirs) = (await ProjectTests.ProjectAsync(s, rate: 100), await ProjectTests.ProjectAsync(s, "Other", rate: 100), await ProjectTests.ProjectAsync(s, rate: 100, customer: s.Globex));
        var (mine, else_, free) = (await TimeTests.WorkAsync(s, web, "2027-03-01", 60), await TimeTests.WorkAsync(s, theirs, "2027-03-01", 60), await TimeTests.WorkAsync(s, web, "2027-03-01", 60, billable: false));
        await BuyAsync(s, 10, s.Globex);
        var cost = (await CostsAsync(s)).Single().Id;
        SalesLineInput Line(int? project, int[]? time = null, int[]? costs = null, bool fee = false) => new(null, "x", 1, 1, s.Books.Id("Consulting Income"), false, project, fee, time, costs);
        await RefusedAsync(() => InvoiceAsync(s, [Line(other, [mine])]));
        await RefusedAsync(() => InvoiceAsync(s, [Line(null, [mine])]));
        await RefusedAsync(() => InvoiceAsync(s, [Line(web, [else_])]));
        await RefusedAsync(() => InvoiceAsync(s, [Line(web, [free])]));
        await RefusedAsync(() => InvoiceAsync(s, [Line(web, [999])]));
        await RefusedAsync(() => InvoiceAsync(s, [Line(null, costs: [cost])]));
        await RefusedAsync(() => InvoiceAsync(s, [Line(web, [mine]), Line(web, [mine])]));
        await RefusedAsync(() => InvoiceAsync(s, [Line(web, [mine, mine])]));
        await RefusedAsync(() => InvoiceAsync(s, [Line(web, fee: true)]));
        await RefusedAsync(() => InvoiceAsync(s, [Line(null, fee: true)]));
        await RefusedAsync(() => s.SellAsync(x => x.CreateAsync(TransactionType.CreditMemo, Sale(s, [Line(web, [mine])]), "t")));
        Assert.DoesNotContain("Accounts Receivable", (await s.Books.BalancesAsync("2027-12-31", false)).Keys);
        await InvoiceAsync(s, [Line(web, [mine])]);
        await s.CheckAsync();
    }

    [Fact]
    public async Task A_fixed_fee_in_three_uneven_stages_adds_up()
    {
        await using var s = await Shop.OpenAsync();
        var job = await ProjectTests.ProjectAsync(s, billing: ProjectBilling.Fixed, fee: 10_000.01m);
        await TimeTests.WorkAsync(s, job, "2027-03-01", 600); // tracked, but the fee covers it
        Assert.Equal(0m, (await UnbilledAsync(s))!.Total);
        var one = await InvoiceAsync(s, await DraftAsync(s, fees: [new(job, null, 33.3333m)]));
        var two = await InvoiceAsync(s, await DraftAsync(s, fees: [new(job, 3000, null)]));
        await RefusedAsync(() => DraftAsync(s, fees: [new(job, 3666.69m, null)]));
        await RefusedAsync(() => DraftAsync(s, fees: [new(job, 1, 1)]));
        await RefusedAsync(() => DraftAsync(s, fees: [new(job, -1, null)]));
        var rest = await DraftAsync(s, fees: [new(job, null, null)]);
        var three = await InvoiceAsync(s, rest);
        Assert.Equal((3333.33m, 3000m, 3666.68m), (await TotalAsync(s, one), await TotalAsync(s, two), await TotalAsync(s, three)));
        Assert.Null(await UnbilledAsync(s));
        await RefusedAsync(() => InvoiceAsync(s, rest));
        await RefusedAsync(() => EditAsync(s, three, [rest[0] with { Rate = 3666.69m }]));
        // The agreed fee can't drop below what was billed, or stop being a fee.
        ProjectInput As(ProjectBilling billing, decimal fee) => new(s.Acme, "Website", billing, null, fee, null, null, "");
        await RefusedAsync(() => ProjectTests.DoAsync(s, p => p.SaveAsync(job, As(ProjectBilling.Fixed, 10_000), "t")));
        await RefusedAsync(() => ProjectTests.DoAsync(s, p => p.SaveAsync(job, As(ProjectBilling.Hourly, 0), "t")));
        await VoidAsync(s, one);
        var project = (await ProjectTests.DoAsync(s, p => p.ListAsync())).Single();
        Assert.Equal(3333.33m, project.FeeLeft);
        await InvoiceAsync(s, await DraftAsync(s, fees: [new(job, null, null)]));
        await s.CheckAsync();
        Assert.Equal(-10_000.01m, (await s.Books.BalancesAsync("2027-12-31", false))["Consulting Income"]);
    }

    [Fact]
    public async Task A_retainer_bills_only_the_extra_hours_and_only_once()
    {
        await using var s = await Shop.OpenAsync();
        var job = await ProjectTests.ProjectAsync(s, "Support", ProjectBilling.Retainer, rate: 90, included: 10);
        await TimeTests.WorkAsync(s, job, "2027-02-28", 600);
        await TimeTests.WorkAsync(s, job, "2027-03-01", 500);
        await TimeTests.WorkAsync(s, job, "2027-03-31", 190);
        await TimeTests.WorkAsync(s, job, "2027-03-31", 100, billable: false);
        await TimeTests.WorkAsync(s, job, "2027-04-01", 660);
        var work = (await UnbilledAsync(s))!;
        Assert.Equal([(new DateOnly(2027, 3, 1), 690, 90, 135m, true), (new DateOnly(2027, 4, 1), 660, 60, 90m, false)], work.Extras.Select(x => (x.Month, x.Minutes, x.ExtraMinutes, x.Amount, x.IsOver)));
        Assert.Equal((225m, 0), (work.Total, work.Time.Count));
        await RefusedAsync(() => DraftAsync(s, extras: [new(job, new(2027, 2, 1))]));
        var draft = await DraftAsync(s, extras: [new(job, new(2027, 3, 1))]);
        Assert.Equal((1.5m, 90m, 2), (draft[0].Quantity, draft[0].Rate, draft[0].TimeIds!.Count));
        var invoice = await InvoiceAsync(s, draft);
        // Time remembered late is all extra, because the included hours are used up.
        await TimeTests.WorkAsync(s, job, "2027-03-15", 20);
        Assert.Equal([20, 60], (await UnbilledAsync(s))!.Extras.Select(x => x.ExtraMinutes));
        await VoidAsync(s, invoice);
        Assert.Equal([110, 60], (await UnbilledAsync(s))!.Extras.Select(x => x.ExtraMinutes));
        await s.CheckAsync();
    }

    [Fact]
    public async Task Billing_a_cost_changes_profit_only_by_the_markup()
    {
        await using var s = await Shop.OpenAsync();
        await BuyAsync(s, 33.33m, s.Acme, markup: 12.5m);
        Assert.Equal((3333, 3750), (await CostsAsync(s)).Select(c => (c.CostCents, c.BillCents)).Single());
        Assert.Equal((37.50m, "Train, Mar 5"), (await UnbilledAsync(s))!.Costs.Select(c => (c.Amount, c.Description)).Single());
        await InvoiceAsync(s, await DraftAsync(s, costs: [(await CostsAsync(s)).Single().Id]));
        var books = await s.Books.BalancesAsync("2027-12-31", false);
        Assert.Equal((33.33m, -37.50m), (books["Travel"], books["Reimbursed Expense Income"]));
        await s.CheckAsync();
    }

    [Fact]
    public async Task A_cost_keeps_its_link_while_its_expense_is_edited()
    {
        await using var s = await Shop.OpenAsync();
        var web = await ProjectTests.ProjectAsync(s);
        var expense = await BuyAsync(s, 100, s.Acme, web, 10);
        var cost = (await CostsAsync(s)).Single();
        var (travel, meals) = (s.Books.Id("Travel"), s.Books.Id("Meals"));
        ExpenseInput With(int version, bool refund, params ExpenseLineInput[] lines) => new(new(2027, 3, 6), null, s.Books.Id("Checking"), refund, "", "Train", lines, version);
        Task Edit(ExpenseInput input) => ProjectTests.SpendAsync(s, x => x.UpdateAsync(expense, input, "t"));
        await Edit(With(1, false, new(meals, "", 5), new(travel, "", 120, web, new(cost.Id, s.Acme, 10))));
        Assert.Equal((cost.Id, 2, 13200L), (await CostsAsync(s)).Select(c => (c.Id, c.LineNumber, c.BillCents)).Single());

        await InvoiceAsync(s, await DraftAsync(s, costs: [cost.Id]));
        // Once billed, only what the customer doesn't see can change.
        await RefusedAsync(() => Edit(With(2, false, new ExpenseLineInput(travel, "", 121, web, new(cost.Id, s.Acme, 10)))));
        await RefusedAsync(() => Edit(With(2, false, new ExpenseLineInput(travel, "", 120, web, new(cost.Id, s.Acme, 11)))));
        await RefusedAsync(() => Edit(With(2, false, new ExpenseLineInput(travel, "", 120, null, new(cost.Id, s.Acme, 10)))));
        await RefusedAsync(() => Edit(With(2, false, new ExpenseLineInput(travel, "", 120, null, new(cost.Id, s.Globex, 10)))));
        await RefusedAsync(() => Edit(With(2, false, new ExpenseLineInput(travel, "", 120))));
        await RefusedAsync(() => ProjectTests.SpendAsync(s, x => x.VoidAsync(expense, 2, "t", null)));
        await Edit(With(2, false, new ExpenseLineInput(meals, "Dinner", 120, web, new(cost.Id, s.Acme, 10)), new(travel, "", 7)));
        Assert.Equal((cost.Id, 1, true), (await CostsAsync(s)).Select(c => (c.Id, c.LineNumber, c.InvoiceId != null)).Single());
        await s.CheckAsync();
    }

    [Fact]
    public async Task Costs_that_cannot_be_billed_are_refused_or_removed()
    {
        await using var s = await Shop.OpenAsync();
        var (web, travel) = (await ProjectTests.ProjectAsync(s), s.Books.Id("Travel"));
        Task<int> Buy(bool refund, params ExpenseLineInput[] lines) => ProjectTests.SpendAsync(s, x => x.CreateAsync(new ExpenseInput(new(2027, 3, 6), null, s.Books.Id("Checking"), refund, "", "", lines), "t"));
        await RefusedAsync(() => Buy(true, new ExpenseLineInput(travel, "", 10, null, new(null, s.Acme, 0))));
        await RefusedAsync(() => Buy(false, new ExpenseLineInput(travel, "", 10), new(travel, "", -1, null, new(null, s.Acme, 0))));
        await RefusedAsync(() => Buy(false, new ExpenseLineInput(travel, "", 10, null, new(null, 999, 0))));
        await RefusedAsync(() => Buy(false, new ExpenseLineInput(travel, "", 10, web, new(null, s.Globex, 0))));
        await RefusedAsync(() => Buy(false, new ExpenseLineInput(travel, "", 10, null, new(null, s.Acme, -1))));
        await RefusedAsync(() => Buy(false, new ExpenseLineInput(travel, "", 10, null, new(5, s.Acme, 0))));
        Assert.Empty(await s.Books.BalancesAsync("2027-12-31"));
        var id = await Buy(false, new ExpenseLineInput(travel, "", 10, web, new(null, s.Acme, 0)), new(travel, "", 20, null, new(null, s.Globex, 0)));
        Assert.Equal((10m, 20m), ((await UnbilledAsync(s))!.Total, (await UnbilledAsync(s, s.Globex))!.Total));
        await ProjectTests.SpendAsync(s, x => x.VoidAsync(id, 1, "t", null));
        Assert.Empty(await CostsAsync(s));
        await s.CheckAsync();
    }

    private static async Task<T> OweAsync<T>(Shop s, Func<BillService, Task<T>> work) { await using var db = s.Books.Open(); return await work(new BillService(db, new LedgerService(db))); }
    private static async Task<int> VendorAsync(Shop s) { await using var db = s.Books.Open(); var v = new Vendor { Name = "Pat Design" }; db.Vendors.Add(v); await db.SaveChangesAsync(); return v.Id; }
    private static VendorBillInput Owe(int vendor, bool credit, int version, params VendorBillLineInput[] lines) => new(vendor, credit, "", new(2027, 3, 5), new(2027, 4, 5), "Logo", lines, version);

    [Fact]
    public async Task A_cost_on_a_bill_is_billed_once_and_counts_on_its_own_dates()
    {
        await using var s = await Shop.OpenAsync();
        var (web, vendor, help) = (await ProjectTests.ProjectAsync(s), await VendorAsync(s), s.Books.Id("Subcontractors"));
        var bill = await OweAsync(s, b => b.CreateAsync(Owe(vendor, false, 0, new(help, "", 40), new(help, "Design work", 90.05m, web, new(null, s.Acme, 10))), "t"));
        var cost = (await CostsAsync(s)).Single();
        Assert.Equal((bill, null, 2, 9906L), (cost.VendorBillId, cost.ExpenseId, cost.LineNumber, cost.BillCents)); // 99.055 rounds up
        var waiting = (await UnbilledAsync(s))!;
        Assert.Equal((99.06m, "Pat Design: Design work, Mar 5", bill, true), (waiting.Total, waiting.Costs.Single().Description, waiting.Costs.Single().EntryId, waiting.Costs.Single().IsBill));
        Assert.Equal((1, 9906L), await DoAsync(s, b => b.WaitingAsync(new(2027, 3, 5))));
        Assert.Equal((0, 0L), await DoAsync(s, b => b.WaitingAsync(new(2027, 3, 4))));

        var invoice = await InvoiceAsync(s, await DraftAsync(s, costs: [cost.Id]));
        Assert.Equal((99.06m, null), (await TotalAsync(s, invoice), await UnbilledAsync(s)));
        await RefusedAsync(() => InvoiceAsync(s, [new(null, "Again", 1, 99.06m, s.Books.Id("Consulting Income"), false, web, CostIds: [cost.Id])]));
        Task Edit(int version, params VendorBillLineInput[] lines) => OweAsync(s, b => b.UpdateAsync(bill, Owe(vendor, false, version, lines), "t"));
        // Billed already, so what the customer was charged for can't change, go away, or be added a second time.
        foreach (var bad in new VendorBillLineInput[] { new(help, "", 91, web, new(cost.Id, s.Acme, 10)), new(help, "", 90.05m, web, new(cost.Id, s.Acme, 11)), new(help, "", 90.05m, null, new(cost.Id, s.Acme, 10)), new(help, "", 90.05m, null, new(cost.Id, s.Globex, 10)), new(help, "", 90.05m, web) })
            Assert.Contains("of this bill is on invoice 1001", (await RefusedAsync(() => Edit(1, bad))).Message);
        Assert.Contains("Part of this bill is on invoice 1001", (await RefusedAsync(() => OweAsync(s, b => b.VoidAsync(bill, 1, "t", null)))).Message);
        await Edit(1, new(help, "Logo", 90.05m, web, new(cost.Id, s.Acme, 10)), new(help, "", 7));
        Assert.Equal((cost.Id, 1, invoice), (await CostsAsync(s)).Select(c => (c.Id, c.LineNumber, c.InvoiceId)).Single());

        // The customer pays in May.  The bill is paid in June.  Each side counts when its own money moves.
        await s.PayAsync(s.Money("2027-05-01", 99.06m, "Checking", (invoice, 99.06m)));
        var may = await s.Books.BalancesAsync("2027-05-31", true);
        Assert.Equal((-99.06m, 0m), (may["Reimbursed Expense Income"], may.GetValueOrDefault("Subcontractors")));
        await OweAsync(s, b => b.PayAsync(new(new(2027, 6, 1), s.Books.Id("Checking"), "", "", [new(bill, 97.05m)]), "t"));
        Assert.Equal(97.05m, (await s.Books.BalancesAsync("2027-06-30", true))["Subcontractors"]);
        await s.CheckAsync();

        // Voiding the invoice puts the cost back to waiting.
        await VoidAsync(s, invoice);
        Assert.Equal(99.06m, (await UnbilledAsync(s))!.Total);
        await s.CheckAsync();
    }

    [Fact]
    public async Task Bill_costs_that_cannot_be_billed_are_refused_or_removed()
    {
        await using var s = await Shop.OpenAsync();
        var (web, vendor, help) = (await ProjectTests.ProjectAsync(s), await VendorAsync(s), s.Books.Id("Subcontractors"));
        Task<int> Save(bool credit, params VendorBillLineInput[] lines) => OweAsync(s, b => b.CreateAsync(Owe(vendor, credit, 0, lines), "t"));
        await BuyAsync(s, 50, s.Acme);
        var other = (await CostsAsync(s)).Single().Id;
        await RefusedAsync(() => Save(true, new VendorBillLineInput(help, "", 10, null, new(null, s.Acme, 0))));
        await RefusedAsync(() => Save(false, new VendorBillLineInput(help, "", 10), new(help, "", -1, null, new(null, s.Acme, 0))));
        await RefusedAsync(() => Save(false, new VendorBillLineInput(help, "", 10, web, new(null, s.Globex, 0))));
        await RefusedAsync(() => Save(false, new VendorBillLineInput(help, "", 50, null, new(other, s.Acme, 0)))); // a cost that belongs to an expense
        Assert.Equal(other, (await CostsAsync(s)).Single().Id);
        var id = await Save(false, new VendorBillLineInput(help, "", 10, web, new(null, s.Acme, 0)), new(help, "", 20, null, new(null, s.Globex, 0)));
        Assert.Equal((60m, 20m), ((await UnbilledAsync(s))!.Total, (await UnbilledAsync(s, s.Globex))!.Total));
        Assert.Equal("Pat Design: Logo, Mar 5", (await UnbilledAsync(s, s.Globex))!.Costs.Single().Description);
        // A bill without a project still counts against the customer it's for.
        await using (var db = s.Books.Open())
        {
            var profit = await new ReportService(db).CreateAsync(ReportKind.ProjectProfit, new(new(2027, 3, 31), new(2027, 3, 1), false));
            Assert.Equal(20, profit.Rows.First(r => r.Texts[0] == "Globex").Values[1]);
        }
        await OweAsync(s, b => b.VoidAsync(id, 1, "t", null));
        Assert.Equal(other, (await CostsAsync(s)).Single().Id);
        await s.CheckAsync();
    }

    [Theory]
    [InlineData("UPDATE BillableCosts SET CostCents = CostCents - 1")]
    [InlineData("UPDATE BillableCosts SET LineNumber = 7")]
    [InlineData("UPDATE Transactions SET IsVoid = 1 WHERE Type = 'Bill'")]
    public async Task Verify_notices_bill_costs_that_do_not_agree(string damage)
    {
        await using var s = await Shop.OpenAsync();
        var (vendor, help) = (await VendorAsync(s), s.Books.Id("Subcontractors"));
        await OweAsync(s, b => b.CreateAsync(Owe(vendor, false, 0, new VendorBillLineInput(help, "", 50, null, new(null, s.Acme, 0))), "t"));
        await s.CheckAsync();
        await using var db = s.Books.Open();
        await db.Database.ExecuteSqlRawAsync(damage);
        Assert.Contains((await new ReportService(db).VerifyAsync()).Checks, c => !c.Passed && c.Name.StartsWith("Billed work"));
    }

    [Theory]
    [InlineData("UPDATE Time SET InvoiceLine = 9 WHERE InvoiceId IS NOT NULL")]
    [InlineData("UPDATE Time SET IsBillable = 0")]
    [InlineData("UPDATE BillableCosts SET CostCents = CostCents - 1")]
    [InlineData("UPDATE BillableCosts SET LineNumber = 7")]
    [InlineData("UPDATE Projects SET FeeCents = 1 WHERE Billing = 'Fixed'")]
    [InlineData("UPDATE Transactions SET IsVoid = 1 WHERE Type = 'Invoice'")]
    public async Task Verify_notices_billing_that_does_not_agree(string damage)
    {
        await using var s = await Shop.OpenAsync();
        var (web, job) = (await ProjectTests.ProjectAsync(s, rate: 100), await ProjectTests.ProjectAsync(s, "Job", ProjectBilling.Fixed, fee: 500));
        var time = await TimeTests.WorkAsync(s, web, "2027-03-01", 60);
        await BuyAsync(s, 50, s.Acme, web);
        await InvoiceAsync(s, await DraftAsync(s, time: [time], costs: [(await CostsAsync(s)).Single().Id], fees: [new(job, null, 50)]));
        await s.CheckAsync();
        await using var db = s.Books.Open();
        await db.Database.ExecuteSqlRawAsync(damage);
        Assert.Contains((await new ReportService(db).VerifyAsync()).Checks, c => !c.Passed && c.Name.StartsWith("Billed work"));
    }
}
