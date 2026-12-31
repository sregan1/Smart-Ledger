using System.Net;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Tests;

public class BillTests
{
    private sealed class Desk : IAsyncDisposable
    {
        public TestBooks Books { get; private set; } = null!;
        public int Acme { get; private set; }
        public int Zed { get; private set; }

        public static async Task<Desk> OpenAsync()
        {
            var d = new Desk { Books = await TestBooks.CreateAsync() };
            await using var db = d.Books.Open();
            var (acme, zed) = (new Vendor { Name = "Acme Design" }, new Vendor { Name = "Zed Supply" });
            db.Vendors.AddRange(acme, zed);
            await db.SaveChangesAsync();
            (d.Acme, d.Zed) = (acme.Id, zed.Id);
            return d;
        }
        public async Task<T> DoAsync<T>(Func<BillService, Task<T>> work) { await using var db = Books.Open(); return await work(new BillService(db, new LedgerService(db))); }
        public Task DoAsync(Func<BillService, Task> work) => DoAsync(async s => { await work(s); return 0; });
        public VendorBillInput Input(string date, params (string Account, decimal Amount)[] lines) => new(Acme, false, "", DateOnly.Parse(date), DateOnly.Parse(date).AddDays(30), "", [.. lines.Select(l => new VendorBillLineInput(Books.Id(l.Account), "", l.Amount))]);
        public Task<int> BillAsync(string date, params (string Account, decimal Amount)[] lines) => DoAsync(s => s.CreateAsync(Input(date, lines), "t"));
        public Task<int> CreditAsync(string date, params (string Account, decimal Amount)[] lines) => DoAsync(s => s.CreateAsync(Input(date, lines) with { IsCredit = true }, "t"));
        public Task<int> PayAsync(string date, params (int Bill, decimal Amount)[] bills) => PayFromAsync("Checking", date, bills);
        public Task<int> PayFromAsync(string account, string date, params (int Bill, decimal Amount)[] bills) => DoAsync(s => s.PayAsync(new(DateOnly.Parse(date), Books.Id(account), "", "", [.. bills.Select(b => new BillShareInput(b.Bill, b.Amount))]), "t"));
        public Task UseAsync(int bill, int credit, string date, decimal amount, string? reason = null) => DoAsync(s => s.UseCreditAsync(bill, new(credit, amount, DateOnly.Parse(date), reason), "t"));
        public async Task<decimal> LeftAsync(int id) { await using var db = Books.Open(); return Money.FromCents((await BillService.OpenAsync(db)).SingleOrDefault(b => b.Id == id)?.Left ?? 0); }
        public async Task<int> VersionAsync(int id) { await using var db = Books.Open(); return await db.Transactions.Where(t => t.Id == id).Select(t => t.Version).SingleAsync(); }
        public async Task<Report> ReportAsync(ReportKind kind, string from, string to, bool cash, bool detail = false) { await using var db = Books.Open(); return await new ReportService(db).CreateAsync(kind, new(DateOnly.Parse(to), DateOnly.Parse(from), cash, Detail: detail)); }
        /// <summary>One account on both bases: cash first.</summary>
        public async Task<(decimal, decimal)> BothAsync(string account, string asOf) => ((await Books.BalancesAsync(asOf, true)).GetValueOrDefault(account), (await Books.BalancesAsync(asOf, false)).GetValueOrDefault(account));
        public async Task CheckAsync()
        {
            await using var db = Books.Open();
            var report = await new ReportService(db).VerifyAsync();
            Assert.True(report.Passed, string.Join("; ", report.Checks.Where(c => !c.Passed).Select(c => c.Detail)));
        }
        public ValueTask DisposeAsync() => Books.DisposeAsync();
    }

    [Fact]
    public async Task A_bill_counts_when_dated_or_when_paid()
    {
        await using var d = await Desk.OpenAsync();
        var bill = await d.BillAsync("2026-12-10", ("Subcontractors", 900));
        Assert.Equal((0, 900), await d.BothAsync("Subcontractors", "2026-12-31"));
        Assert.Equal((0, -900), await d.BothAsync("Accounts Payable", "2026-12-31"));
        await d.PayAsync("2027-01-08", (bill, 900));
        // Accrual keeps it in 2026.  Cash moves it to 2027.
        Assert.Equal((900, 0), await d.BothAsync("Subcontractors", "2027-12-31"));
        Assert.Equal((0, 0), await d.BothAsync("Accounts Payable", "2027-12-31"));
        Assert.Equal((0, 900), await d.BothAsync("Retained Earnings", "2027-12-31"));
        Assert.Equal((-900, -900), await d.BothAsync("Checking", "2027-12-31"));
        await d.CheckAsync();
    }

    [Fact]
    public async Task Partial_payments_are_shared_across_the_lines_to_the_cent()
    {
        await using var d = await Desk.OpenAsync();
        // $100: a third, a third, and the rest.  Paid $10, $33.33, then $56.67.
        var bill = await d.BillAsync("2027-01-05", ("Rent", 33.33m), ("Insurance", 33.33m), ("Office Supplies", 33.34m));
        await d.PayAsync("2027-02-01", (bill, 10));
        // 3.333 rounds to 3.33 for the first two, and 3.334 to 3.33; the odd cent goes to the largest.
        Assert.Equal((3.33m, 3.33m, 3.34m), ((await d.BothAsync("Rent", "2027-02-28")).Item1, (await d.BothAsync("Insurance", "2027-02-28")).Item1, (await d.BothAsync("Office Supplies", "2027-02-28")).Item1));
        Assert.Equal(90, await d.LeftAsync(bill));
        await d.CheckAsync();
        await d.PayAsync("2027-03-01", (bill, 33.33m));
        await d.PayFromAsync("Credit Card", "2027-04-01", (bill, 56.67m));
        foreach (var (account, amount) in new[] { ("Rent", 33.33m), ("Insurance", 33.33m), ("Office Supplies", 33.34m) }) Assert.Equal((amount, amount), await d.BothAsync(account, "2027-12-31"));
        Assert.Equal((-56.67m, -56.67m), await d.BothAsync("Credit Card", "2027-12-31"));
        await d.CheckAsync();
    }

    [Fact]
    public async Task One_payment_can_cover_several_bills()
    {
        await using var d = await Desk.OpenAsync();
        var (a, b) = (await d.BillAsync("2027-01-05", ("Rent", 500), ("Insurance", -50)), await d.BillAsync("2027-01-10", ("Insurance", 200)));
        await d.PayAsync("2027-01-20", (a, 450), (b, 120));
        Assert.Equal((0m, 80m), (await d.LeftAsync(a), await d.LeftAsync(b)));
        Assert.Equal((500, 500), await d.BothAsync("Rent", "2027-12-31"));
        Assert.Equal((70, 150), await d.BothAsync("Insurance", "2027-12-31"));
        Assert.Equal((0, -80), await d.BothAsync("Accounts Payable", "2027-12-31"));
        await d.CheckAsync();
    }

    [Fact]
    public async Task A_credit_lowers_a_bill_without_moving_money()
    {
        await using var d = await Desk.OpenAsync();
        var (bill, credit) = (await d.BillAsync("2027-01-05", ("Office Supplies", 300)), await d.CreditAsync("2027-01-20", ("Office Supplies", 100)));
        Assert.Equal((0, 200), await d.BothAsync("Office Supplies", "2027-12-31"));
        await d.UseAsync(bill, credit, "2027-02-01", 60);
        Assert.Equal((240m, 40m), (await d.LeftAsync(bill), await d.LeftAsync(credit)));
        // The part of the bill it covered, less the same part of the credit.
        Assert.Equal((0, 200), await d.BothAsync("Office Supplies", "2027-12-31"));
        await d.PayAsync("2027-02-02", (bill, 240));
        Assert.Equal((240, 200), await d.BothAsync("Office Supplies", "2027-12-31"));
        Assert.Equal((0, 40), await d.BothAsync("Accounts Payable", "2027-12-31"));
        await d.CheckAsync();

        await Assert.ThrowsAsync<LedgerException>(() => d.UseAsync(bill, credit, "2027-02-03", 1)); // paid in full
        await Assert.ThrowsAsync<LedgerException>(async () => await d.DoAsync(async s => await s.VoidAsync(credit, await d.VersionAsync(credit), "t", null)));
        await using (var db = d.Books.Open()) { var share = await db.BillShares.SingleAsync(s => s.SourceId == credit); await d.DoAsync(s => s.RemoveCreditAsync(share.Id, "t", null)); }
        Assert.Equal((60m, 100m), (await d.LeftAsync(bill), await d.LeftAsync(credit)));
        await d.DoAsync(async s => await s.VoidAsync(credit, await d.VersionAsync(credit), "t", null));
        Assert.Equal((240, 300), await d.BothAsync("Office Supplies", "2027-12-31"));
        await d.CheckAsync();
    }

    [Fact]
    public async Task Voiding_and_changing_payments_puts_bills_back()
    {
        await using var d = await Desk.OpenAsync();
        var bill = await d.BillAsync("2027-01-05", ("Rent", 500));
        var payment = await d.PayAsync("2027-01-20", (bill, 500));
        await Assert.ThrowsAsync<LedgerException>(async () => await d.DoAsync(async s => await s.VoidAsync(bill, await d.VersionAsync(bill), "t", null)));
        await d.DoAsync(async s => await s.UpdatePaymentAsync(payment, new(new(2027, 1, 25), d.Books.Id("Credit Card"), "99", "", [new(bill, 200)], await d.VersionAsync(payment)), "t"));
        Assert.Equal((300m, (0m, 0m), (-200m, -200m)), (await d.LeftAsync(bill), await d.BothAsync("Checking", "2027-12-31"), await d.BothAsync("Credit Card", "2027-12-31")));
        Assert.Equal((0, 500), await d.BothAsync("Rent", "2027-01-24"));
        await d.CheckAsync();
        await d.DoAsync(async s => await s.VoidPaymentAsync(payment, await d.VersionAsync(payment), "t", null));
        Assert.Equal(500, await d.LeftAsync(bill));
        await d.CheckAsync();
        await d.DoAsync(async s => await s.VoidAsync(bill, await d.VersionAsync(bill), "t", null));
        Assert.Empty(await d.Books.BalancesAsync("2027-12-31", false));
        await d.CheckAsync();
    }

    [Fact]
    public async Task Refuses_what_cant_be_right()
    {
        await using var d = await Desk.OpenAsync();
        var b = d.Books;
        var good = d.Input("2027-01-05", ("Rent", 500)) with { Number = "A-1" };
        var bill = await d.DoAsync(s => s.CreateAsync(good, "t"));
        foreach (var bad in new[]
        {
            good, good with { Number = "2", VendorId = 999 }, good with { Number = "2", DueDate = new(2027, 1, 4) }, good with { Number = new('x', 41) }, good with { Number = "2", Lines = [] }, good with { Number = "2", Lines = [new(b.Id("Rent"), "", -5)] },
            good with { Number = "2", Lines = [new(b.Id("Rent"), "", 5), new(b.Id("Rent"), "", 0)] }, good with { Number = "2", Lines = [new(b.Id("Checking"), "", 5)] }, good with { Number = "2", Lines = [new(b.Id("Accounts Payable"), "", 5)] }, good with { Number = "2", Lines = [new(b.Id("Rent"), "", 5, 99)] },
        }) await Assert.ThrowsAnyAsync<LedgerException>(() => d.DoAsync(s => s.CreateAsync(bad, "t")));
        // The same number from someone else, or as a credit, is fine.
        var other = await d.DoAsync(s => s.CreateAsync(good with { VendorId = d.Zed }, "t"));
        var credit = await d.DoAsync(s => s.CreateAsync(good with { VendorId = d.Zed, IsCredit = true, Lines = [new(b.Id("Rent"), "", 50)] }, "t"));

        foreach (var bad in new (int, decimal)[][] { [], [(bill, 500.01m)], [(bill, 0)], [(bill, -5)], [(bill, 1), (bill, 1)], [(bill, 1), (other, 1)], [(credit, 1)], [(999, 1)] }) await Assert.ThrowsAnyAsync<LedgerException>(() => d.PayAsync("2027-01-20", bad));
        await Assert.ThrowsAsync<LedgerException>(() => d.PayAsync("2027-01-04", (bill, 1)));
        await Assert.ThrowsAsync<LedgerException>(() => d.PayFromAsync("Rent", "2027-01-20", (bill, 1)));
        await Assert.ThrowsAsync<LedgerException>(() => d.UseAsync(bill, credit, "2027-02-01", 10)); // another vendor's
        await Assert.ThrowsAsync<LedgerException>(() => d.UseAsync(other, credit, "2027-01-04", 10));
        await Assert.ThrowsAsync<LedgerException>(() => d.UseAsync(other, credit, "2027-02-01", 50.01m));
        await Assert.ThrowsAsync<LedgerException>(() => d.UseAsync(other, other, "2027-02-01", 10));

        await d.PayAsync("2027-01-20", (bill, 300));
        var version = await d.VersionAsync(bill);
        foreach (var bad in new[] { good with { Lines = [new(b.Id("Rent"), "", 299.99m)] }, good with { VendorId = d.Zed, Number = "9" }, good with { Date = new(2027, 1, 21), DueDate = new(2027, 2, 21) }, good with { IsCredit = true } }) await Assert.ThrowsAsync<LedgerException>(() => d.DoAsync(s => s.UpdateAsync(bill, bad with { Version = version }, "t")));
        // A new category moves what's already counted, too.
        await d.DoAsync(s => s.UpdateAsync(bill, good with { Lines = [new(b.Id("Insurance"), "", 600)], Version = version }, "t"));
        Assert.Equal((300, 600), await d.BothAsync("Insurance", "2027-12-31"));
        await Assert.ThrowsAsync<StaleRecordException>(() => d.DoAsync(s => s.UpdateAsync(bill, good with { Version = version }, "t")));
        await d.CheckAsync();
    }

    [Fact]
    public async Task Locked_months_stay_locked()
    {
        await using var d = await Desk.OpenAsync();
        var (bill, credit) = (await d.BillAsync("2027-01-05", ("Rent", 500)), await d.CreditAsync("2027-01-05", ("Rent", 100)));
        await d.UseAsync(bill, credit, "2027-01-10", 40);
        await d.Books.CloseThroughAsync("2027-01-31");
        await Assert.ThrowsAsync<ClosedPeriodException>(() => d.UseAsync(bill, credit, "2027-01-31", 10));
        await Assert.ThrowsAsync<ClosedPeriodException>(() => d.PayAsync("2027-01-31", (bill, 10)));
        await using (var db = d.Books.Open()) { var share = await db.BillShares.SingleAsync(); await Assert.ThrowsAsync<ClosedPeriodException>(() => d.DoAsync(s => s.RemoveCreditAsync(share.Id, "t", null))); }
        await d.UseAsync(bill, credit, "2027-01-31", 10, "Accountant asked");
        await d.PayAsync("2027-02-01", (bill, 450));
        await d.CheckAsync();
    }

    [Fact]
    public async Task An_unpaid_bill_from_the_old_books_counts_in_the_new_ones_when_paid()
    {
        await using var d = await Desk.OpenAsync();
        var bill = await d.BillAsync("2025-12-15", ("Insurance", 750));
        await d.PayAsync("2026-01-12", (bill, 750));
        Assert.Equal((750, 0), await d.BothAsync("Insurance", "2026-12-31"));
        await d.CheckAsync();
    }

    [Fact]
    public async Task Reports_agree_on_both_bases()
    {
        await using var d = await Desk.OpenAsync();
        int project;
        await using (var db = d.Books.Open())
        {
            var p = new Project { Name = "Site", Customer = new Customer { Name = "Globex" } };
            db.Projects.Add(p);
            await db.SaveChangesAsync();
            project = p.Id;
        }
        var input = d.Input("2027-01-05", ("Subcontractors", 800), ("Rent", 200));
        var bill = await d.DoAsync(s => s.CreateAsync(input with { Number = "77", Lines = [input.Lines[0] with { ProjectId = project }, input.Lines[1]] }, "t"));
        var credit = await d.CreditAsync("2027-01-06", ("Rent", 40));
        await d.PayAsync("2027-02-10", (bill, 500));
        await d.UseAsync(bill, credit, "2027-02-11", 40);
        static decimal? Of(Report r, string label, int column = 0) => r.Rows.LastOrDefault(x => x.Texts[^1] == label)?.Values[column];
        foreach (var cash in new[] { false, true })
        {
            var profit = Of(await d.ReportAsync(ReportKind.ProfitAndLoss, "2027-01-01", "2027-12-31", cash), "Net income (profit)");
            // Cash: $540 of $1,000 paid is 432 and 108, less the $40 credit.
            Assert.Equal(cash ? -500 : -960, profit);
            Assert.Equal(-profit, Of(await d.ReportAsync(ReportKind.ExpensesByVendor, "2027-01-01", "2027-12-31", cash), "Acme Design"));
            Assert.Equal(cash ? 432 : 800, Of(await d.ReportAsync(ReportKind.ProjectProfit, "2027-01-01", "2027-12-31", cash), "Site", 1) ?? Of(await d.ReportAsync(ReportKind.ProjectProfit, "2027-01-01", "2027-12-31", cash), "Globex", 1));
            var ledger = await d.ReportAsync(ReportKind.GeneralLedger, "2027-01-01", "2027-12-31", cash);
            Assert.Equal((cash ? 432 : 800, cash ? 68 : 160), (Of(ledger, "Total Subcontractors"), Of(ledger, "Total Rent")));
            // On the cash basis nothing is owed, and it isn't listed twice over.
            Assert.Equal(cash ? null : 460m, Of(ledger, "Total Accounts Payable", 1));
            if (cash) Assert.Contains(ledger.Rows, r => r.Texts.Contains("For bill 77") && r.Texts.Contains("Acme Design") && r.TransactionType == TransactionType.BillPayment);
            Assert.Equal(-500, Of(await d.ReportAsync(ReportKind.CashFlow, "2027-01-01", "2027-12-31", cash), "Change in cash"));
        }
        await using (var db = d.Books.Open())
        {
            var details = await new ProjectService(db, new LedgerService(db)).GetAsync(project);
            Assert.Equal((800m, 800m, true), (details.Project.Costs, details.Costs.Single().Amount, details.Costs.Single().IsBill));
        }
        await d.CheckAsync();
    }

    [Fact]
    public async Task Unpaid_bills_are_sorted_by_age_as_of_any_day()
    {
        await using var d = await Desk.OpenAsync();
        // Due January 31 and March 2.
        var (a, b) = (await d.BillAsync("2027-01-01", ("Rent", 500)), await d.BillAsync("2027-01-31", ("Rent", 300)));
        await d.PayAsync("2027-02-20", (a, 200));
        await d.CreditAsync("2027-02-25", ("Rent", 25));
        async Task<decimal?[]> TotalAsync(string day) => [.. (await d.ReportAsync(ReportKind.UnpaidBills, "2027-01-01", day, true, true)).Rows[^1].Values];
        Assert.Equal([800, null, null, null, null, null, 800], await TotalAsync("2027-01-31"));
        Assert.Equal([300, 500, null, null, null, null, 800], await TotalAsync("2027-02-19"));
        Assert.Equal([null, 300, 300, null, null, -25, 575], await TotalAsync("2027-03-03"));
        await d.PayAsync("2027-03-04", (a, 300), (b, 300));
        Assert.Equal([null, 300, 300, null, null, -25, 575], await TotalAsync("2027-03-03"));
        Assert.Equal([null, null, null, null, null, -25, -25], await TotalAsync("2027-03-04"));

        async Task<BookTask?> HomeAsync(DateOnly day) { await using var db = d.Books.Open(); return (await new ReportService(db).OverviewAsync(day)).Tasks.SingleOrDefault(t => t.Kind == TaskKind.Bills); }
        var next = await d.BillAsync("2027-04-01", ("Rent", 90)); // due May 1
        Assert.Null(await HomeAsync(new(2027, 4, 23)));
        Assert.Equal(90, (await HomeAsync(new(2027, 4, 24)))!.Amount);
        await d.PayAsync("2027-04-24", (next, 90));
        Assert.Null(await HomeAsync(new(2027, 5, 5)));
    }

    private static async Task<T> BankAsync<T>(TestBooks b, Func<BankService, Task<T>> work)
    {
        await using var db = b.Open();
        var ledger = new LedgerService(db);
        return await work(new BankService(db, ledger, new SpendingService(db, ledger), new PaymentService(db, ledger)));
    }
    private static async Task<List<BankLineInfo>> ImportAsync(TestBooks b, string account, params string[] rows)
    {
        if (rows.Length > 0) await BankAsync(b, s => s.ImportAsync(b.Id(account), new("f.csv", "Date,Description,Amount\n" + string.Join("\n", rows), null, true), "t"));
        return [.. (await BankAsync(b, s => s.LinesAsync(b.Id(account), BankLineStatus.ToReview))).OrderBy(l => l.Date).ThenBy(l => l.Id)];
    }

    [Fact]
    public async Task A_bank_charge_that_pays_a_bill_is_counted_once()
    {
        await using var d = await Desk.OpenAsync();
        var b = d.Books;
        var (first, second, third) = (await d.BillAsync("2027-01-05", ("Rent", 500)), await d.BillAsync("2027-01-06", ("Rent", 120)), await d.BillAsync("2027-01-07", ("Rent", 80)));
        var recorded = await d.PayAsync("2027-01-10", (first, 500));
        var lines = await ImportAsync(b, "Checking", "2027-01-11,ACH ACME DESIGN,-500.00", "2027-01-12,ACH ACME DESIGN,-200.00", "2027-01-13,ACH ACME DESIGN,-30.00", "2027-01-14,COFFEE,-4.00");
        Assert.Equal([SuggestionKind.Match, SuggestionKind.Bill, SuggestionKind.None, SuggestionKind.None], lines.Select(l => l.Suggestion));
        Assert.Equal(recorded, lines[0].Matches[0].TransactionId);
        Assert.Equal([second, third], lines[1].Bills!.Select(x => x.BillId));
        // Once those two are spoken for, nothing is left to warn about.
        Assert.Equal(["", "", "", ""], lines.Select(l => l.Warning));

        await Assert.ThrowsAsync<LedgerException>(() => BankAsync(b, async s => { await s.AddBillPaymentAsync(lines[1].Id, new([new(second, 120)]), "t"); return 0; }));
        // Bills are never paid in bulk without a look.
        Assert.Equal(0, (await BankAsync(b, s => s.AcceptAsync(b.Id("Checking"), [lines[1].Id], "t"))).Done);
        await BankAsync(b, async s => { await s.MatchAsync(lines[0].Id, recorded, "t"); await s.AddBillPaymentAsync(lines[1].Id, new([new(second, 120), new(third, 80)]), "t"); return 0; });
        Assert.Equal((700, 700), await d.BothAsync("Rent", "2027-12-31"));
        Assert.Equal((-700, -700), await d.BothAsync("Checking", "2027-12-31"));
        await d.CheckAsync();
        await BankAsync(b, async s => { await s.UndoAsync(lines[1].Id, "t", null); return 0; });
        Assert.Equal((120m, 80m), (await d.LeftAsync(second), await d.LeftAsync(third)));
        Assert.Equal(SuggestionKind.Bill, (await ImportAsync(b, "Checking"))[0].Suggestion);
        await d.CheckAsync();
    }

    [Fact]
    public async Task A_rule_never_counts_a_billed_cost_again()
    {
        await using var d = await Desk.OpenAsync();
        var b = d.Books;
        await d.BillAsync("2027-01-05", ("Rent", 500));
        await BankAsync(b, async s => { await s.SaveRuleAsync("ACME DESIGN", false, d.Acme, b.Id("Rent"), "t", true); await s.SaveRuleAsync("UTILITY CO", false, null, b.Id("Rent"), "t", true); return 0; });
        var lines = await ImportAsync(b, "Checking", "2027-01-12,ACME DESIGN 1,-250.00", "2027-01-13,UTILITY CO,-500.00", "2027-01-14,ACME DESIGN 2,-500.00", "2027-01-15,UTILITY CO,-20.00");
        // The last is safe to add, and was.
        Assert.Equal(3, lines.Count);
        Assert.Contains("unpaid bill from Acme Design for $500.00", lines[0].Warning);
        Assert.Equal(SuggestionKind.Bill, lines[2].Suggestion);
        Assert.Equal((SuggestionKind.Category, "It may pay a bill you entered."), (lines[1].Suggestion, lines[1].Waiting));
        // An expense against what's owed would leave the bill looking unpaid.
        await Assert.ThrowsAsync<LedgerException>(() => BankAsync(b, s => s.AddAsync(lines[0].Id, new(d.Acme, "", [new(b.Id("Accounts Payable"), "", 250)]), "t")));
    }

    [Fact]
    public async Task Works_through_the_api()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var (rent, checking) = (await owner.AccountAsync("Rent"), await owner.AccountAsync("Checking"));
        var vendor = (await owner.PostAsync("/api/vendors", new { name = "Acme", email = "", phone = "", address = "", notes = "", accountId = (int?)null, is1099 = false, isActive = true })).GetProperty("id").GetInt32();
        object Body(decimal amount, bool isCredit = false) => new { vendorId = vendor, isCredit, number = "5", date = "2027-01-05", dueDate = "2027-02-04", memo = "", lines = new[] { new { accountId = rent, description = "January", amount } }, version = 0 };
        Assert.Equal(2, (await owner.PostAsync("/api/bills/preview", Body(100))).GetArrayLength());
        var bill = (await owner.PostAsync("/api/bills", Body(100))).GetProperty("summary").GetProperty("id").GetInt32();
        var credit = (await owner.PostAsync("/api/bills", Body(30, true))).GetProperty("summary").GetProperty("id").GetInt32();
        await owner.PostAsync($"/api/bills/{bill}/credit", new { creditId = credit, amount = 30, date = "2027-01-06" });
        var paid = await owner.PostAsync("/api/bill-payments", new { date = "2027-01-20", accountId = checking, reference = "101", memo = "", applied = new[] { new { billId = bill, amount = 70 } }, version = 0 });
        Assert.Equal(("Acme", 70m), (paid.GetProperty("vendorName").GetString(), paid.GetProperty("total").GetDecimal()));
        var info = await owner.GetAsync($"/api/bills/{bill}");
        Assert.Equal((0m, 2), (info.GetProperty("summary").GetProperty("left").GetDecimal(), info.GetProperty("uses").GetArrayLength()));
        Assert.Equal("Bill", (await owner.GetAsync($"/api/bills/{credit}")).GetProperty("uses")[0].GetProperty("type").GetString());
        await owner.ExpectAsync(HttpStatusCode.NotFound, HttpMethod.Get, "/api/bills/999");
        Assert.True((await owner.GetAsync("/api/verify")).GetProperty("passed").GetBoolean());
    }
}
