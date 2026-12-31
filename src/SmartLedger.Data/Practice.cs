using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <param name="StatementBalance">What the made-up bank statement says, for practicing a reconciliation.</param>
public record PracticeInfo(DateOnly StatementDate, decimal StatementBalance, int LinesToSort, bool IsReconciled, bool IsWorkBilled, bool IsEstimateAnswered, bool IsBudgetFixed, bool IsBillPaid, bool IsWrittenOff);

/// <summary>
/// A made-up company to explore.  The dates follow today's, but the amounts never change, so the
/// totals are known: see "Practice company" in docs/accounting-rules.md.
/// </summary>
public class PracticeCompany(DataPaths paths, BackupService backups)
{
    public const string User = "Practice";
    public const decimal StatementBalance = 21690.10m;
    /// <summary>A plain year before the three months, so there's something to compare with.</summary>
    private const int MonthsBefore = 12;
    private const string ZoningProject = "Zoning review";

    /// <summary>Three finished months, with the last one's bank lines and reconciliation left to do.</summary>
    public static DateOnly FirstMonth(DateOnly today) => new DateOnly(today.Year, today.Month, 1).AddMonths(-3);
    private static DateOnly EndOf(DateOnly month) => month.AddMonths(1).AddDays(-1);

    /// <summary>Builds new books beside the old ones, checks them, and only then swaps them in.</summary>
    public async Task StartOverAsync(DateOnly today)
    {
        var folder = Path.Combine(paths.Root, $"new-{Guid.NewGuid():N}");
        try
        {
            var made = new DataPaths(folder);
            Directory.CreateDirectory(folder);
            await new BackupService(made, new BooksGate()).PrepareBooksAsync();
            await FillAsync(made.Books, today);
            await backups.RestoreAsync(made.Books, User);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    public static async Task<PracticeInfo> InfoAsync(LedgerDb db)
    {
        var date = EndOf((await db.Company.Select(c => c.BooksBegin).SingleAsync()).AddMonths(MonthsBefore + 2));
        return new(date, StatementBalance, await db.BankLines.CountAsync(l => l.Status == BankLineStatus.ToReview), await db.Reconciliations.AnyAsync(r => r.CompletedAt != null && r.StatementDate == date),
            !await db.Time.AnyAsync(t => t.InvoiceId == null && t.Project.Name == ZoningProject), !await db.Estimates.AnyAsync(e => e.Answer == EstimateAnswer.Waiting),
            !await db.Budgets.AnyAsync(x => x.Account.Name == "Computer and Software" && x.Cents < 12000 && x.Month <= date) && await db.Budgets.AnyAsync(x => x.Account.Name == "Computer and Software"),
            (await BillService.OpenAsync(db)).All(b => b.IsCredit), await db.Transactions.AnyAsync(t => t.Type == TransactionType.WriteOff && !t.IsVoid));
    }

    private static async Task FillAsync(string file, DateOnly today)
    {
        // Not pooled, so the file is let go of as soon as this is done.
        await using var db = new LedgerDb(new DbContextOptionsBuilder<LedgerDb>().UseSqlite(DataPaths.ConnectionString(file) + ";Pooling=False").Options);
        // One connection the whole way, and no waiting on the disk: these books are thrown away if anything goes wrong.
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA synchronous = OFF");
        var ledger = new LedgerService(db);
        var (lists, sales, payments, spending) = (new ListService(db), new SalesService(db, ledger), new PaymentService(db, ledger), new SpendingService(db, ledger));
        var (bank, reconcile, starting) = (new BankService(db, ledger, spending, payments), new ReconcileService(db, ledger), new StartingService(db, ledger, sales));

        var (projects, time) = (new ProjectService(db, ledger), new TimeService(db, ledger));

        var first = FirstMonth(today);
        db.Company.Add(new CompanySettings { Name = "Harbor Lane Consulting (practice)", Address = "12 Harbor Lane\nPortland, ME 04101", Email = "hello@harborlane.example", Phone = "207-555-0100", BooksBegin = first.AddMonths(-MonthsBefore), InvoiceMessage = "Thank you for your business." });
        db.Accounts.AddRange(ChartOfAccounts.SCorporationServices.Select(t => new Account { Number = t.Number, Name = t.Name, Type = t.Type, Role = t.Role, Description = t.Description, TaxLine = t.Tax }));
        await db.SaveChangesAsync();
        var a = await db.Accounts.ToDictionaryAsync(x => x.Name, x => x.Id);
        var (checking, card, income) = (a["Checking"], a["Credit Card"], a["Consulting Income"]);

        var billTo = new Dictionary<int, string>();
        async Task<int> Customer(string name, string contact, string address)
        {
            var id = (await lists.SaveCustomerAsync(null, new(name, name, contact, $"{contact.Split(' ')[0].ToLowerInvariant()}@{name.Split(' ')[0].ToLowerInvariant()}.example", "207-555-0123", address, "", null), User)).Id;
            billTo[id] = $"{name}\n{address}";
            return id;
        }
        var summit = await Customer("Summit Dental Group", "Dana Whitfield", "400 Summit Ave\nPortland, ME 04102");
        var maple = await Customer("Maple Street Bakery", "Robin Ellis", "88 Maple St\nPortland, ME 04103");
        var riverside = await Customer("Riverside Arts Alliance", "Jordan Pike", "5 River Rd\nWestbrook, ME 04092");
        var cedar = await Customer("Cedar & Stone Architects", "Sam Okafor", "210 Cedar St\nSouth Portland, ME 04106");
        var consulting = (await lists.SaveServiceAsync(null, new("Consulting", "Consulting, per hour", 150m, income, false), User)).Id;
        var project = (await lists.SaveServiceAsync(null, new("Project management", "Project management, per hour", 125m, income, false), User)).Id;
        var workshop = (await lists.SaveServiceAsync(null, new("Workshop", "Half-day team workshop", 1200m, income, false), User)).Id;

        async Task<int> Vendor(string name, string category, bool is1099 = false, string address = "") => (await lists.SaveVendorAsync(null, new(name, "", "", address, "", a[category], is1099), User)).Id;
        var landlord = await Vendor("Lakeside Offices", "Rent");
        var helper = await Vendor("Pat Rivera", "Subcontractors", is1099: true, "17 Pine St\nPortland, ME 04101");
        var internet = await Vendor("Citywide Internet", "Telephone and Internet");
        var software = await Vendor("CloudDesk Software", "Computer and Software");
        var cafe = await Vendor("Corner Cafe", "Meals");
        var printer = await Vendor("Tidewater Printing", "Advertising and Marketing");

        // One project of each kind.
        Task<int> Project(int customer, string name, ProjectBilling billing, decimal? rate = null, decimal? fee = null, decimal? included = null, decimal? budget = null) => projects.SaveAsync(null, new(customer, name, billing, rate, fee, included, budget, ""), User);
        var operations = await Project(summit, "Operations consulting", ProjectBilling.Hourly, 150m, budget: 160);
        var festival = await Project(riverside, "Festival planning", ProjectBilling.Fixed, fee: 5000m);
        var support = await Project(maple, "Monthly support", ProjectBilling.Retainer, 150m, included: 8);
        var zoning = await Project(cedar, ZoningProject, ProjectBilling.Hourly, 150m);
        async Task<List<int>> Work(int on, DateOnly from, string notes, params decimal[] hours)
        {
            var ids = new List<int>();
            for (var d = 0; d < hours.Length; d++) ids.Add(await time.SaveAsync(null, new(from.AddDays(d), on, consulting, (int)(hours[d] * 60), notes), User));
            return ids;
        }

        // The old books, as of the day before these begin.
        await starting.SaveAsync(new([new(checking, 21273m), new(a["Savings"], 8000m), new(a["Furniture and Equipment"], 4200m), new(a["Accumulated Depreciation"], -1400m),
            new(card, 220m), new(a["Common Stock"], 1000m), new(a["Retained Earnings"], 30853m)], 0, []), User);
        // Bought two years earlier and spread over six, so 1,400.00 of it is already written off.
        var furniture = (await EquipmentService.UnlistedAsync(db)).Single();
        await new EquipmentService(db, ledger).SaveAsync(null, new("Office furniture", first.AddMonths(-MonthsBefore - 24), 4200m, furniture.SourceId, furniture.AssetAccountId, a["Accumulated Depreciation"], a["Depreciation"], 6, 0, 1400m, ""), User);

        // An outside payroll provider's summary for one payday.
        var payroll = new PayrollService(db, ledger);
        var payAccounts = new PayRunAccounts(a["Officer Compensation"], null, a["Payroll Taxes"], null, a["Payroll Liabilities"]);
        Task<int> Payday(DateOnly date, string number, string memo, decimal gross, decimal withheld, decimal employer) => payroll.CreateAsync(new(date, checking, gross, 0, withheld, 0, employer, 0, gross - withheld, false, payAccounts, number, memo), User);

        // A year of steady months.  It leaves 18,400.00 in Checking, 10,000.00 in Savings, and 640.00 owed on the card.
        var before = first.AddDays(-1);
        var old = 0;
        decimal[] hoursBefore = [28, 30, 32, 30, 34, 32, 30, 36, 34, 32, 36, 38];
        var atBank = 21273m;
        for (var i = 0; i < MonthsBefore; i++)
        {
            var month = first.AddMonths(i - MonthsBefore);
            var name = month.ToString("MMMM", CultureInfo.InvariantCulture);
            DateOnly On(int day) => new(month.Year, month.Month, day);
            async Task Buy(int day, int account, int? vendor, string category, decimal amount, string check = "")
            {
                await spending.CreateAsync(new ExpenseInput(On(day), vendor, account, false, check, "", [new(a[category], "", amount)]), User);
                if (account == checking && check == "") atBank -= amount;
            }
            async Task Paid(int customer, int day, int? service, string what, decimal quantity, decimal rate)
            {
                var invoice = await sales.CreateAsync(TransactionType.Invoice, new(customer, "", On(day), On(day).AddDays(15), "Net 15", billTo[customer], "Thank you for your business.", 0, [new(service, what, quantity, rate, income, false)]), User);
                await sales.MarkSentAsync(invoice, true, User);
                await payments.CreateAsync(new(customer, On(day + 15), quantity * rate, PaymentMethod.Ach, "", checking, "", [new(invoice, quantity * rate)]), User);
                atBank += quantity * rate;
            }
            async Task Shift(int day, int to, decimal amount) { await spending.CreateAsync(new TransferInput(On(day), checking, to, amount, "", ""), User); atBank -= amount; }

            await Buy(1, checking, landlord, "Rent", 800m);
            await Buy(3, card, internet, "Telephone and Internet", 85m);
            await Buy(3, card, software, "Computer and Software", 95m);
            await Paid(summit, 5, consulting, $"Operations consulting, {name}", hoursBefore[i], 140m);
            await Paid(maple, 10, null, $"Monthly support, {name}", 1, 1000m);
            await Shift(12, card, 220m);
            await Buy(18, checking, helper, "Subcontractors", 500m);
            await Buy(22, card, cafe, "Meals", 40m);
            await Payday(On(25), "", $"{name} payroll", 3500m, 787.25m, 267.75m);
            atBank -= 2712.75m;
            await Buy(28, checking, null, "Payroll Liabilities", 1055m);
            if (i % 3 == 2) { await Shift(27, a["Savings"], 500m); await Buy(27, checking, null, "Shareholder Distributions", 1000m); }
            if (i == MonthsBefore - 1)
            {
                await Buy(9, card, null, "Office Supplies", 420m);
                old = await sales.CreateAsync(TransactionType.Invoice, new(cedar, "", before.AddDays(-20), before.AddDays(10), "Net 30", billTo[cedar], "Thank you for your business.", 0, [new(consulting, "Studio workflow review", 16, 150m, income, false)]), User);
                await sales.MarkSentAsync(old, true, User);
                // Still on its way to the bank when these months begin.
                await Buy(before.Day - 3, checking, null, "Advertising and Marketing", 300m, "1041");
            }
            var work = await reconcile.StartAsync(new(checking, EndOf(month), atBank), User);
            await reconcile.FinishAsync(work.Id, new(EndOf(month), atBank, [.. work.Items.Where(x => x.Number != "1041").Select(x => x.TransactionId)]), User);
            db.ChangeTracker.Clear(); // Everything it still remembers makes the next month slower.
        }

        // Everything the bank has seen, for its file.
        var seen = new List<(DateOnly Date, string Text, decimal Amount, string Check)> { (first.AddDays(3), "CHECK 1041", -300m, "1041") };
        async Task Spend(DateOnly date, int account, int? vendor, string category, decimal amount, string check = "", string text = "")
        {
            await spending.CreateAsync(new ExpenseInput(date, vendor, account, false, check, "", [new(a[category], "", amount)]), User);
            if (account == checking) seen.Add((date, text == "" ? $"CHECK {check}" : text, -amount, check));
        }
        async Task Move(DateOnly date, int to, decimal amount, string text) { await spending.CreateAsync(new TransferInput(date, checking, to, amount, "", ""), User); seen.Add((date, text, -amount, "")); }
        async Task<int> Bill(int customer, DateOnly date, int days, int? service, string what, decimal quantity, decimal rate, bool sent = true, int? on = null, bool fee = false, List<int>? hours = null)
        {
            var id = await sales.CreateAsync(TransactionType.Invoice, new(customer, "", date, date.AddDays(days), days == 0 ? "Due on receipt" : $"Net {days}", billTo[customer], "Thank you for your business.", 0, [new(service, what, quantity, rate, income, false, on, fee, hours)]), User);
            if (sent) await sales.MarkSentAsync(id, true, User);
            return id;
        }
        async Task Ach(DateOnly date, int customer, int invoice, decimal amount, string text)
        {
            await payments.CreateAsync(new(customer, date, amount, PaymentMethod.Ach, "", checking, "", [new(invoice, amount)]), User);
            seen.Add((date, text, amount, ""));
        }

        int? summitInvoice = null;
        var check = 1042;
        for (var i = 0; i < 3; i++)
        {
            var month = first.AddMonths(i);
            var name = month.ToString("MMMM", CultureInfo.InvariantCulture);
            DateOnly On(int day) => new(month.Year, month.Month, day);

            await Spend(On(1), checking, landlord, "Rent", 850m, $"{check++}");
            await Spend(On(3), card, internet, "Telephone and Internet", 89m);
            await Spend(On(3), card, software, "Computer and Software", 120m);
            if (summitInvoice is { } due) await Ach(On(4), summit, due, 6000m, "ACH CREDIT SUMMIT DENTAL GROUP");
            summitInvoice = await Bill(summit, On(5), 30, consulting, $"Operations consulting, {name}", 40, 150m, on: operations, hours: await Work(operations, On(1), "Working sessions", 8, 8, 8, 8, 8));
            if (i == 0)
            {
                await Ach(On(9), cedar, old, 2400m, "ACH CREDIT CEDAR AND STONE");
                await Move(On(10), card, 640m, "CARD PAYMENT");
            }
            var bakery = await Bill(maple, On(12), 0, null, $"Monthly support, {name}", 1, 1200m, on: support);
            // Two hours over the eight included, but only in the last month.
            await Work(support, On(6), "Phone and email support", i == 0 ? [4, 4] : i == 1 ? [3, 4] : [5, 5]);
            await Spend(On(18), checking, helper, "Subcontractors", 600m, $"{check++}");

            // Checks from customers wait in Undeposited Funds, then go to the bank together.
            var checks = new List<int> { await payments.CreateAsync(new(maple, On(20), 1200m, PaymentMethod.Check, $"{3310 + i}", a["Undeposited Funds"], "", [new(bakery, 1200m)]), User) };
            if (i == 1)
            {
                var part = await Bill(riverside, On(10), 30, null, "Festival planning, 25% of the $5,000.00 fee", 1, 1250m, on: festival, fee: true);
                await Work(festival, On(7), "Site visits and permits", 4, 4, 6);
                checks.Add(await payments.CreateAsync(new(riverside, On(20), 500m, PaymentMethod.Check, "772", a["Undeposited Funds"], "Part now, the rest later", [new(part, 500m)]), User));
            }
            await payments.CreateDepositAsync(new(On(22), checking, "", checks, []), User);
            seen.Add((On(22), "DEPOSIT", i == 1 ? 1700m : 1200m, ""));
            await Spend(On(22), card, cafe, "Meals", 46.50m);

            await Payday(On(25), $"PR-{i + 1}", $"{name} payroll", 4000m, 900m, 306m);
            seen.Add((On(25), "PAYROLL DIRECT DEPOSIT", -3100m, ""));
            await Spend(On(28), checking, null, "Payroll Liabilities", 1206m, text: "PAYROLL TAX PAYMENT");
            await Move(On(28), card, 255.50m, "CARD PAYMENT");
            if (i == 1) await Move(On(15), a["Savings"], 500m, "TRANSFER TO SAVINGS");
            if (i == 2) await Spend(On(26), checking, null, "Shareholder Distributions", 2000m, text: "TRANSFER TO OWNER");
        }
        await Bill(cedar, new(today.Year, today.Month, 1), 30, project, "Office move planning", 15, 125m, sent: false);
        await Work(zoning, new DateOnly(first.AddMonths(2).Year, first.AddMonths(2).Month, 16), "Code research", 2.5m, 3.5m);
        var estimates = new EstimateService(db, ledger);
        var started = new DateOnly(today.Year, today.Month, 1);
        var estimate = await estimates.SaveAsync(null, new(riverside, "", started, started.AddDays(30), "", billTo[riverside], "Thank you for considering us.", 0, [new(project, "Volunteer program setup", 24, 125m, income, false), new(workshop, "Volunteer training workshop", 1, 1200m, income, false)]), User);
        await estimates.MarkSentAsync(estimate, true, User);
        await new RecurringService(db, ledger, sales).SaveAsync(null, new(Every.Month, null, true, new(maple, "Maple Street monthly support", started.AddMonths(1).AddDays(11), started.AddMonths(1).AddDays(11), "Due on receipt", billTo[maple], "Thank you for your business.", 0, [new(null, "Monthly support, {Month}", 1, 1200m, income, false, support)])), User);

        // One bill waiting to be paid.  The rest of what's bought every month is set up to come next month.
        await new BillService(db, ledger).CreateAsync(new(printer, false, "TP-208", started, started.AddDays(20), "", [new(a["Advertising and Marketing"], "Brochures", 450m)]), User);
        var repeating = new RecurringExpenseService(db, ledger, spending);
        async Task Repeat(string what, int vendor, int from, bool wait, int day, string category, decimal amount) => await repeating.SaveAsync(null, new(what, vendor, from, "", wait, Every.Month, started.AddMonths(1).AddDays(day - 1), null, true, [new(a[category], "", amount)]), User);
        await Repeat("Office rent", landlord, checking, false, 1, "Rent", 850m);
        await Repeat("CloudDesk Software", software, card, true, 3, "Computer and Software", 120m);
        await new SavedReportService(db, new(db)).SaveAsync(null, new("Last quarter, by month", ReportKind.ProfitAndLoss, ReportDates.LastQuarter, null, null, true, ReportCompare.ByMonth, false, null, []), User);

        // The same plan for each month.  Software goes over it.
        foreach (var (category, amount) in new[] { ("Consulting Income", 8000m), ("Subcontractors", 600m), ("Officer Compensation", 4000m), ("Payroll Taxes", 306m), ("Computer and Software", 100m), ("Meals", 50m), ("Rent", 850m), ("Telephone and Internet", 90m) })
            db.Budgets.AddRange(Enumerable.Range(0, 4).Select(i => new BudgetAmount { AccountId = a[category], Month = first.AddMonths(i), Cents = Money.ToCents(amount) }));
        await db.SaveChangesAsync();

        // Three lines that aren't in the books yet, for the user to sort out.
        var last = EndOf(first.AddMonths(2));
        seen.AddRange([(last, "ACH CREDIT SUMMIT DENTAL GROUP", 6000m, ""), (last, "MONTHLY SERVICE FEE", -12m, ""), (last, "CORNER CAFE PORTLAND ME", -23.40m, "")]);
        var csv = "Date,Description,Amount,Check Number\n" + string.Concat(seen.OrderBy(s => s.Date).Select(s => FormattableString.Invariant($"{s.Date:MM/dd/yyyy},{s.Text},{s.Amount:0.00},{s.Check}\n")));
        await bank.ImportAsync(checking, new("checking.csv", csv, null, true), User);
        var matches = (await bank.LinesAsync(checking, BankLineStatus.ToReview)).Where(l => l.Suggestion == SuggestionKind.Match).Select(l => l.Id).ToList();
        await bank.AcceptAsync(checking, matches, User);

        // The first two months are reconciled.  This refuses to finish unless every amount agrees.
        foreach (var (month, ending) in new[] { (first, 15348.50m), (first.AddMonths(1), 16537.00m) })
        {
            var work = await reconcile.StartAsync(new(checking, EndOf(month), ending), User);
            await reconcile.FinishAsync(work.Id, new(EndOf(month), ending, [.. work.Items.Select(i => i.TransactionId)]), User);
        }
    }
}
