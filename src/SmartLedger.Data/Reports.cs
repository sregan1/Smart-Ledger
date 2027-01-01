using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

public record TrialBalanceRow(int AccountId, string Number, string Name, AccountType Type, decimal Debit, decimal Credit);
public record TrialBalance(DateOnly AsOf, DateOnly YearStart, bool CashBasis, IReadOnlyList<TrialBalanceRow> Rows, decimal TotalDebit, decimal TotalCredit);

/// <param name="IsReminder">Something left to do.  The books are still sound, so backups and restores go ahead.</param>
public record BookCheck(string Name, bool Passed, string Detail, bool IsReminder = false);
public record BooksReport(bool Passed, IReadOnlyList<BookCheck> Checks);

public partial class ReportService(LedgerDb db)
{
    /// <param name="cashBasis">Leave out to use the company's usual basis.</param>
    public async Task<TrialBalance> TrialBalanceAsync(DateOnly asOf, bool? cashBasis = null)
    {
        var company = await db.Company.Select(c => new { c.FiscalYearStartMonth, c.CashBasis }).SingleAsync();
        var cash = cashBasis ?? company.CashBasis;
        var yearStart = FiscalYearStart(asOf, company.FiscalYearStartMonth);
        var accounts = await db.Accounts.AsNoTracking().ToListAsync();
        var lines = db.Lines.Where(l => !l.Transaction.IsVoid && l.Transaction.Date <= asOf);
        // On the cash basis, an invoice or bill counts only as it is paid.
        if (cash) lines = lines.Where(l => l.Transaction.Type != TransactionType.Invoice && l.Transaction.Type != TransactionType.CreditMemo && l.Transaction.Type != TransactionType.Bill && l.Transaction.Type != TransactionType.VendorCredit);
        var all = await SumAsync(lines);
        var earlier = await SumAsync(lines.Where(l => l.Transaction.Date < yearStart));
        if (cash)
            foreach (var (date, accountId, cents, _, _, _, _, _) in await CashLinesAsync(asOf))
            {
                all[accountId] = all.GetValueOrDefault(accountId) + cents;
                if (date < yearStart) earlier[accountId] = earlier.GetValueOrDefault(accountId) + cents;
            }

        // Profit from earlier years moves to Retained Earnings, so each year's income starts at zero.
        long rolled = 0;
        var balances = new Dictionary<int, long>();
        foreach (var a in accounts)
        {
            var balance = all.GetValueOrDefault(a.Id);
            if (AccountRules.IsProfitAndLoss(a.Type))
            {
                var prior = earlier.GetValueOrDefault(a.Id);
                rolled += prior;
                balance -= prior;
            }
            balances[a.Id] = balance;
        }
        balances[accounts.Single(a => a.Role == SystemRole.RetainedEarnings).Id] += rolled;

        var rows = accounts.Where(a => balances[a.Id] != 0)
            .OrderBy(a => a.Type).ThenBy(a => a.Number).ThenBy(a => a.Name)
            .Select(a => new TrialBalanceRow(a.Id, a.Number, a.Name, a.Type,
                Money.FromCents(Math.Max(balances[a.Id], 0)), Money.FromCents(Math.Max(-balances[a.Id], 0))))
            .ToList();
        return new(asOf, yearStart, cash, rows, rows.Sum(r => r.Debit), rows.Sum(r => r.Credit));
    }

    /// <param name="SourceId">The payment, credit memo, or refund that caused it.</param>
    /// <param name="InvoiceId">The invoice or bill it was for.</param>
    /// <param name="DocumentId">The invoice, bill, or credit being counted.  <paramref name="LineNumber"/> is its line in the ledger.</param>
    private record CashLine(DateOnly Date, int AccountId, long Cents, int SourceId, int? InvoiceId, int DocumentId = 0, int LineNumber = 0, int? TagId = null);

    /// <summary>
    /// What the cash basis recognizes when payments and credits are applied to invoices.  It reads the
    /// invoice's own ledger lines, so it can't drift from what was posted.
    /// </summary>
    private async Task<List<CashLine>> CashLinesAsync(DateOnly asOf)
    {
        var applications = await db.Applications.AsNoTracking().OrderBy(a => a.Date).ThenBy(a => a.Id)
            .Select(a => new { a.SourceId, SourceType = a.Source.Type, a.InvoiceId, a.RefundId, a.Date, a.Cents }).ToListAsync();
        var posted = (await db.Lines.AsNoTracking().Where(l => !l.Transaction.IsVoid
                && (l.Transaction.Type == TransactionType.Invoice || l.Transaction.Type == TransactionType.CreditMemo))
            .OrderBy(l => l.LineNumber).Select(l => new { l.TransactionId, l.AccountId, l.Account.Type, l.Cents, l.LineNumber, l.TagId }).ToListAsync()).ToLookup(l => l.TransactionId);
        var receivable = await db.Accounts.Where(a => a.Role == SystemRole.AccountsReceivable).Select(a => a.Id).SingleAsync();
        var used = new Dictionary<int, long>();
        var result = new List<CashLine>();

        // Recognizes part of a document.  Its lines keep their direction: income as a credit for an
        // invoice, as a debit for a credit memo.
        void Recognize(int documentId, DateOnly date, long cents, int direction, int sourceId, int? invoiceId)
        {
            var lines = posted[documentId].Where(l => l.Type != AccountType.AccountsReceivable).ToList();
            var before = used.GetValueOrDefault(documentId);
            used[documentId] = before + cents;
            if (date > asOf) return;
            var shares = CashBasis.Allocate([.. lines.Select(l => direction * l.Cents)], before, cents);
            for (var i = 0; i < lines.Count; i++) if (shares[i] != 0) result.Add(new(date, lines[i].AccountId, direction * shares[i], sourceId, invoiceId, documentId, lines[i].LineNumber, lines[i].TagId));
        }

        foreach (var a in applications)
        {
            if (a.RefundId is { } refund)
            {
                // Giving back a payment that was never income changes nothing.  Paying out a credit memo is when its reduction counts.
                if (a.SourceType != TransactionType.CreditMemo) continue;
                Recognize(a.SourceId, a.Date, a.Cents, 1, refund, null);
                if (a.Date <= asOf) result.Add(new(a.Date, receivable, -a.Cents, refund, null)); // cancels the refund's own receivable line
                continue;
            }
            Recognize(a.InvoiceId!.Value, a.Date, a.Cents, -1, a.SourceId, a.InvoiceId);
            if (a.SourceType == TransactionType.CreditMemo) Recognize(a.SourceId, a.Date, a.Cents, 1, a.SourceId, a.InvoiceId);
            else if (a.Date <= asOf) result.Add(new(a.Date, receivable, a.Cents, a.SourceId, a.InvoiceId)); // cancels the payment's own receivable line
        }
        await AddBillCashAsync(result, asOf);
        return result;
    }

    /// <summary>Checks the books for damage or bookkeeping errors that should never happen.</summary>
    public async Task<BooksReport> VerifyAsync()
    {
        var checks = new List<BookCheck>();
        void Add(string name, bool passed, string good, string bad) => checks.Add(new(name, passed, passed ? good : bad));

        var integrity = await db.Database.SqlQueryRaw<string>("SELECT integrity_check AS Value FROM pragma_integrity_check").ToListAsync();
        Add("The file is healthy", integrity is ["ok"], "No damage found.", "The file is damaged.  Restore your latest backup.");

        var broken = await db.Database.SqlQueryRaw<long>("SELECT COUNT(*) AS Value FROM pragma_foreign_key_check").SingleAsync();
        Add("Nothing is missing", broken == 0, "Every record points to something that exists.", $"{broken} records point to something missing.");

        var unbalanced = await db.Transactions.Where(t => t.Lines.Sum(l => l.Cents) != 0 || t.Lines.Count < 2)
            .OrderBy(t => t.Id).Select(t => t.Id).Take(20).ToListAsync();
        Add("Every entry balances", unbalanced.Count == 0, "Debits equal credits in every entry.",
            $"These entries don't balance: {string.Join(", ", unbalanced)}.");

        var roles = await db.Accounts.Where(a => a.Role != SystemRole.None).Select(a => a.Role).ToListAsync();
        // The one for imported history is added by the first import.
        var missing = Enum.GetValues<SystemRole>().Where(r => r is not (SystemRole.None or SystemRole.OldBooks)).Except(roles).ToList();
        Add("Required accounts exist", missing.Count == 0, "All built-in accounts are present.", $"Missing: {string.Join(", ", missing)}.");

        if (missing.Count == 0 && await db.Company.AnyAsync())
        {
            var last = await db.Transactions.MaxAsync(t => (DateOnly?)t.Date) ?? DateOnly.FromDateTime(DateTime.Today);
            await VerifySalesAsync(Add);
            foreach (var cash in new[] { false, true })
            {
                var name = $"The {(cash ? "cash" : "accrual")} trial balance balances";
                // The cash figures depend on sound invoices, so don't attempt them if a check above failed.
                if (cash && checks.Any(c => !c.Passed)) { checks.Add(new(name, false, "Not checked, because of the problems above.")); continue; }
                var tb = await TrialBalanceAsync(last, cash);
                Add(name, tb.TotalDebit == tb.TotalCredit, $"Both sides total {tb.TotalDebit:C}.", $"Debits are {tb.TotalDebit:C} but credits are {tb.TotalCredit:C}.");
            }
            if (checks.All(c => c.Passed)) await VerifyReportsAsync(last, Add);
            if (await db.Equipment.AnyAsync())
            {
                var t = await EquipmentService.TotalsAsync(db);
                checks.Add(new("The equipment list agrees with the Balance Sheet", t.Agrees, t.Agrees ? "Costs and what's been written off are the same in both."
                    : $"The list has {t.ListCost:C} of equipment with {t.ListWrittenOff:C} written off.  The Balance Sheet has {t.BooksCost:C} and {t.BooksWrittenOff:C}.  Open Equipment to see what's missing.", !t.Agrees));
            }
        }
        return new(checks.All(c => c.Passed || c.IsReminder), checks);
    }

    /// <summary>Reports built in different ways have to reach the same totals.</summary>
    private async Task VerifyReportsAsync(DateOnly last, Action<string, bool, string, string> add)
    {
        var from = FiscalYearStart(last, await db.Company.Select(c => c.FiscalYearStartMonth).SingleAsync());
        var wrong = new List<string>();
        foreach (var cash in new[] { false, true })
        {
            async Task<Report> Run(ReportKind kind, DateOnly to) => await CreateAsync(kind, new(to, kind == ReportKind.BalanceSheet ? null : from, cash));
            static decimal Of(Report r, string label, int column = 0) => r.Rows.LastOrDefault(x => x.Texts[0] == label)?.Values[column] ?? 0;
            var basis = cash ? "cash" : "accrual";
            var profit = Of(await Run(ReportKind.ProfitAndLoss, last), "Net income (profit)");
            if (Of(await Run(ReportKind.ProjectProfit, last), "Total, same as Profit & Loss", 2) != profit) wrong.Add($"Profit by Project ({basis})");
            if (Of(await CreateAsync(ReportKind.YourOwn, new(last, from, cash) { Design = new(Group: ReportGroup.Month) }), "Total", 2) != profit) wrong.Add($"A report you design ({basis})");
            if (Of(await Run(ReportKind.TaxSummary, last), "Net income (profit)") != profit) wrong.Add($"Tax Summary ({basis})");
            if (await db.Lines.AnyAsync(l => l.TagId != null))
            {
                var accounts = await db.Accounts.AsNoTracking().ToListAsync();
                var (_, sums) = await ByTagAsync(new("", 1, cash, accounts, default), from, last);
                var all = sums[^1];
                foreach (var s in sums.SkipLast(1)) foreach (var (account, cents) in s) all[account] = all.GetValueOrDefault(account) - cents;
                if (accounts.Any(a => AccountRules.IsProfitAndLoss(a.Type) && all.GetValueOrDefault(a.Id) != 0)) wrong.Add($"Profit & Loss by tag ({basis})");
            }
            var flow = await Run(ReportKind.CashFlow, last);
            var held = await db.Lines.Where(l => !l.Transaction.IsVoid && l.Transaction.Date <= last && (l.Account.Type == AccountType.Bank || l.Account.Role == SystemRole.UndepositedFunds)).SumAsync(l => l.Cents);
            if (Of(flow, "Net income (profit)") != profit || Of(flow, "Cash at the end") != Money.FromCents(held)) wrong.Add($"Cash Flow ({basis})");
        }
        add("The reports agree with each other", wrong.Count == 0, "Profit by Project, Cash Flow, Tax Summary, and ones you design all match Profit & Loss and your cash.", $"These don't match: {string.Join(", ", wrong)}.");
    }

    private async Task VerifySalesAsync(Action<string, bool, string, string> add)
    {
        var documents = await db.Sales.AsNoTracking().Select(s => new
        {
            s.Id, s.Transaction.Number, s.Transaction.Type, s.Transaction.IsVoid, s.Transaction.Date, s.TotalCents, s.TaxCents, LineCents = s.Lines.Sum(l => l.Cents),
            Receivable = s.Transaction.Lines.Where(l => l.Account.Type == AccountType.AccountsReceivable).Sum(l => l.Cents),
        }).ToListAsync();
        var applications = await db.Applications.AsNoTracking().Select(a => new { a.SourceId, a.InvoiceId, a.RefundId, a.Cents, a.Date, SourceVoid = a.Source.IsVoid, SourceDate = a.Source.Date }).ToListAsync();
        var missing = await db.Transactions.CountAsync(t => (t.Type == TransactionType.Invoice || t.Type == TransactionType.CreditMemo) && !db.Sales.Any(s => s.Id == t.Id));

        var wrong = documents.Where(d => d.LineCents + d.TaxCents != d.TotalCents
            || d.Receivable != (d.Type == TransactionType.Invoice ? d.TotalCents : -d.TotalCents)).Select(d => d.Number).ToList();
        add("Invoices match the ledger", wrong.Count == 0 && missing == 0, "Every invoice and credit memo agrees with its entry.",
            $"These don't agree: {string.Join(", ", wrong)}{(missing > 0 ? $" ({missing} missing)" : "")}.");

        // Money given up on can't turn into credit the customer could spend.
        var writeOffs = await db.Sales.AsNoTracking().Where(s => s.WritesOffId != null && !s.Transaction.IsVoid).Select(s => new { s.Id, s.Transaction.Number, s.WritesOffId, s.TotalCents }).ToListAsync();
        if (writeOffs.Count > 0)
        {
            var loose = writeOffs.Where(w => applications.Where(a => a.SourceId == w.Id && a.InvoiceId == w.WritesOffId).Sum(a => a.Cents) != w.TotalCents).Select(w => w.Number).ToList();
            add("Write-offs match their invoices", loose.Count == 0, "Each one clears exactly the invoice it was for.", $"These don't match: {string.Join(", ", loose)}.");
        }

        var payments = await db.Payments.AsNoTracking().Select(p => new
        {
            p.Id, p.Transaction.Date, p.Transaction.IsVoid, p.Cents, p.DepositId, DepositVoid = p.Deposit != null && p.Deposit.Transaction.IsVoid, p.Account.Role,
            Receivable = p.Transaction.Lines.Where(l => l.Account.Type == AccountType.AccountsReceivable).Sum(l => l.Cents), Received = p.Transaction.Lines.Where(l => l.AccountId == p.AccountId).Sum(l => l.Cents),
        }).ToListAsync();
        var strayPayments = await db.Transactions.CountAsync(t => (t.Type == TransactionType.Payment && !db.Payments.Any(p => p.Id == t.Id)) || (t.Type == TransactionType.Deposit && !db.Deposits.Any(p => p.Id == t.Id)));
        var badPayments = payments.Count(p => p.Receivable != -p.Cents || p.Received != p.Cents || (p.DepositId is not null && (p.IsVoid || p.DepositVoid || p.Role != SystemRole.UndepositedFunds)));
        var deposited = payments.Where(p => p.DepositId is not null).GroupBy(p => p.DepositId!.Value).ToDictionary(g => g.Key, g => g.Sum(p => p.Cents));
        var badDeposits = (await db.Deposits.AsNoTracking().Where(d => !d.Transaction.IsVoid).Select(d => new
        {
            d.Id, d.Cents, Banked = d.Transaction.Lines.Where(l => l.AccountId == d.AccountId).Sum(l => l.Cents), FromFunds = d.Transaction.Lines.Where(l => l.Account.Role == SystemRole.UndepositedFunds).Sum(l => l.Cents),
        }).ToListAsync()).Count(d => d.Banked != d.Cents || -d.FromFunds != deposited.GetValueOrDefault(d.Id));
        add("Payments and deposits match the ledger", badPayments + badDeposits + strayPayments == 0, "Every payment and deposit agrees with its entry.",
            $"{badPayments} payments and {badDeposits} deposits don't agree, and {strayPayments} are missing details.");
        await VerifyReceiptsAsync(add);
        var expenses = await db.Expenses.AsNoTracking().Select(e => new { e.IsRefund, e.Cents, Lines = e.Lines.Sum(l => l.Cents), Paid = e.Transaction.Lines.Where(l => l.AccountId == e.AccountId).Sum(l => l.Cents) }).ToListAsync();
        var badExpenses = expenses.Count(e => e.Lines != e.Cents || e.Paid != (e.IsRefund ? e.Cents : -e.Cents));
        var badTransfers = await db.Transfers.CountAsync(t => t.Transaction.Lines.Where(l => l.AccountId == t.ToAccountId).Sum(l => l.Cents) != t.Cents || t.Transaction.Lines.Where(l => l.AccountId == t.FromAccountId).Sum(l => l.Cents) != -t.Cents);
        var straySpending = await db.Transactions.CountAsync(t => (t.Type == TransactionType.Expense && !db.Expenses.Any(e => e.Id == t.Id)) || (t.Type == TransactionType.Transfer && !db.Transfers.Any(e => e.Id == t.Id)));
        add("Expenses and transfers match the ledger", badExpenses + badTransfers + straySpending == 0, "Every expense and transfer agrees with its entry.",
            $"{badExpenses} expenses and {badTransfers} transfers don't agree, and {straySpending} are missing details.");
        await VerifyBillsAsync(add);
        await VerifyTagsAsync(add);
        var badPayRuns = await BadPayRunsAsync();
        add("Pay runs match the ledger", badPayRuns == 0, "Every pay run agrees with its entry.", $"{badPayRuns} pay runs don't agree with their entries.");
        var badEquipment = await BadEquipmentAsync();
        add("Depreciation and equipment sales match the ledger", badEquipment == 0, "Every one agrees with its entry.", $"{badEquipment} don't agree with their entries.");
        var badMatches = await db.BankLines.CountAsync(b => b.TransactionId != null && (b.Transaction!.IsVoid || b.Transaction.Lines.Where(l => l.AccountId == b.AccountId).Sum(l => l.Cents) != b.Cents));
        add("Matched entries agree with the bank", badMatches == 0, "Every matched entry has the bank's amount.", $"{badMatches} matched entries differ from the bank.");
        var ticked = await db.ReconciledItems.AsNoTracking().Where(i => i.Reconciliation.CompletedAt != null)
            .Select(i => new { i.ReconciliationId, i.Cents, i.Transaction.IsVoid, Now = i.Transaction.Lines.Where(l => l.AccountId == i.AccountId).Sum(l => l.Cents) }).ToListAsync();
        var badStatements = ticked.Where(i => i.IsVoid || i.Now != i.Cents).Select(i => i.ReconciliationId).ToHashSet();
        var tickedTotal = ticked.GroupBy(i => i.ReconciliationId).ToDictionary(g => g.Key, g => g.Sum(i => i.Cents));
        foreach (var account in (await db.Reconciliations.AsNoTracking().Where(r => r.CompletedAt != null).OrderBy(r => r.StatementDate).ToListAsync()).GroupBy(r => r.AccountId))
        {
            var start = 0L;
            foreach (var r in account)
            {
                if (r.BeginningCents != start || r.EndingCents - r.BeginningCents != tickedTotal.GetValueOrDefault(r.Id)) badStatements.Add(r.Id);
                start = r.EndingCents;
            }
        }
        add("Finished reconciliations still hold", badStatements.Count == 0, "Nothing ticked off on a statement has changed.", $"{badStatements.Count} reconciliations no longer agree with the books.");
        var badItems = await db.StartingItems.CountAsync(i => i.Transaction.Lines.Where(l => l.AccountId == i.AccountId).Sum(l => l.Cents) != i.Cents);
        var mains = await db.Transactions.CountAsync(t => t.Type == TransactionType.OpeningBalance && !t.IsVoid && !db.StartingItems.Any(i => i.Id == t.Id) && !db.Company.Any(c => c.HistoryBalanceId == t.Id));
        var history = await QuickBooksService.MovedAsync(db);
        foreach (var l in await db.Lines.AsNoTracking().Where(l => !l.Transaction.IsVoid && l.Account.Role != SystemRole.RetainedEarnings && db.Company.Any(c => c.HistoryBalanceId == l.TransactionId)).Select(l => new { l.AccountId, l.Cents }).ToListAsync()) history[l.AccountId] = history.GetValueOrDefault(l.AccountId) + l.Cents;
        var moved = history.Count(h => h.Value != 0);
        add("Imported history leaves your balances alone", moved == 0, "It adds only income, costs, and unpaid invoices.", $"It changes {moved} balances that your starting balances already cover.");
        add("Starting balances were entered once", badItems == 0 && mains <= 1, "They agree with their entries.", mains > 1 ? $"There are {mains} sets of starting balances." : $"{badItems} items don't agree with their entries.");
        var live = await db.Sales.Where(s => s.Transaction.Type == TransactionType.Invoice && !s.Transaction.IsVoid).SelectMany(s => s.Lines, (s, l) => new { s.Id, s.CustomerId, l.LineNumber, l.ProjectId, l.IsFee }).ToListAsync();
        var liveLines = live.ToDictionary(l => (l.Id, l.LineNumber));
        var billedTime = await db.Time.Where(t => t.InvoiceId != null).Select(t => new { Key = new { Id = t.InvoiceId!.Value, Line = t.InvoiceLine!.Value }, ProjectId = (int?)t.ProjectId, t.IsBillable }).ToListAsync();
        var allCosts = await db.BillableCosts.Select(c => new { c.InvoiceId, c.InvoiceLine, c.ProjectId, c.CustomerId, c.CostCents, c.LineNumber, Voided = c.Expense != null ? c.Expense.Transaction.IsVoid : c.VendorBill!.Transaction.IsVoid || c.VendorBill.IsCredit,
            Actual = c.Expense != null ? c.Expense.Lines.Where(l => l.LineNumber == c.LineNumber).Select(l => (long?)l.Cents).FirstOrDefault() : c.VendorBill!.Lines.Where(l => l.LineNumber == c.LineNumber).Select(l => (long?)l.Cents).FirstOrDefault() }).ToListAsync();
        var badWork = billedTime.Count(t => !t.IsBillable || !liveLines.TryGetValue((t.Key.Id, t.Key.Line), out var l) || l.ProjectId != t.ProjectId)
            + allCosts.Count(c => c.Voided || c.Actual != c.CostCents || (c.InvoiceId is { } i && (!liveLines.TryGetValue((i, c.InvoiceLine!.Value), out var l) || l.ProjectId != c.ProjectId || l.CustomerId != c.CustomerId)));
        var feesOver = 0;
        var agreed = await db.Projects.Select(p => new { p.Id, p.FeeCents }).ToDictionaryAsync(p => p.Id, p => p.FeeCents);
        foreach (var (project, cents) in await BillingService.FeesBilledAsync(db)) if (cents > (agreed[project] ?? 0)) feesOver++;
        add("Billed work is on a live invoice", badWork + feesOver == 0, "Every billed hour and cost points to one invoice line, and no fee is over its total.", $"{badWork} time entries or costs, and {feesOver} fees, don't agree with their invoices.");
        var estimated = await db.Estimates.AsNoTracking().Include(e => e.Lines).Include(e => e.Project).ToListAsync();
        var badEstimates = 0;
        var fromEstimates = (await db.Sales.Where(s => s.EstimateId != null && !s.Transaction.IsVoid).SelectMany(s => s.Lines.Where(l => l.EstimateLine != null), (s, l) => new { Id = s.EstimateId!.Value, s.CustomerId, Line = l.EstimateLine!.Value, l.Cents }).ToListAsync()).ToLookup(l => l.Id);
        foreach (var e in estimated)
        {
            var byLine = fromEstimates[e.Id].GroupBy(l => l.Line).ToDictionary(g => g.Key, g => g.Sum(l => l.Cents));
            if (e.Lines.Sum(l => l.Cents) + e.TaxCents != e.TotalCents || fromEstimates[e.Id].Any(l => l.CustomerId != e.CustomerId) || (e.ProjectId is not null && byLine.Count > 0)
                || byLine.Any(b => e.Lines.SingleOrDefault(l => l.LineNumber == b.Key) is not { } line || b.Value * Math.Sign(line.Cents) < 0 || Math.Abs(b.Value) > Math.Abs(line.Cents))) badEstimates++;
        }
        add("Estimates aren't billed twice", badEstimates == 0, "No estimate has been invoiced for more than it says.", $"{badEstimates} estimates don't agree with their invoices.");
        var badRuns = await db.RecurringRuns.CountAsync(r => r.InvoiceId != null && r.Invoice!.Transaction.Type != TransactionType.Invoice) + (await db.RecurringRuns.Where(r => r.InvoiceId != null).GroupBy(r => r.InvoiceId).CountAsync(g => g.Count() > 1));
        add("Recurring invoices were made once", badRuns == 0, "Every scheduled date has at most one invoice.", $"{badRuns} scheduled dates don't agree with their invoices.");
        var badCharges = await db.RecurringExpenseRuns.CountAsync(r => r.ExpenseId != null && r.Expense!.Transaction.Type != TransactionType.Expense) + await db.RecurringExpenseRuns.Where(r => r.ExpenseId != null).GroupBy(r => r.ExpenseId).CountAsync(g => g.Count() > 1);
        add("Recurring expenses were counted once", badCharges == 0, "Every due date has at most one expense.", $"{badCharges} due dates don't agree with their expenses.");
        var refunded = applications.Where(a => a.RefundId is not null).GroupBy(a => a.RefundId!.Value).ToDictionary(g => g.Key, g => g.Sum(a => a.Cents));
        var badRefunds = (await db.Refunds.AsNoTracking().Select(r => new { r.Id, r.Cents, r.Transaction.IsVoid, Paid = r.Transaction.Lines.Where(l => l.AccountId == r.AccountId).Sum(l => l.Cents), Receivable = r.Transaction.Lines.Where(l => l.Account.Type == AccountType.AccountsReceivable).Sum(l => l.Cents) }).ToListAsync())
            .Count(r => r.Paid != -r.Cents || r.Receivable != r.Cents || refunded.GetValueOrDefault(r.Id) != (r.IsVoid ? 0 : r.Cents)) + await db.Transactions.CountAsync(t => t.Type == TransactionType.Refund && !db.Refunds.Any(r => r.Id == t.Id));
        add("Refunds match the credit they used", badRefunds == 0, "Every refund agrees with its entry and its credit.", $"{badRefunds} refunds don't agree.");
        var waiting = payments.Where(p => !p.IsVoid && p.Role == SystemRole.UndepositedFunds && p.DepositId is null).Sum(p => p.Cents);
        var funds = await db.Lines.Where(l => !l.Transaction.IsVoid && l.Account.Role == SystemRole.UndepositedFunds).SumAsync(l => l.Cents);
        add("Undeposited Funds matches the checks you're holding", waiting == funds, $"Both come to {Money.Format(funds)}.", $"The ledger says {Money.Format(funds)}, but payments waiting come to {Money.Format(waiting)}.");

        var used = applications.SelectMany(a => a.InvoiceId is { } invoice ? new[] { (Id: invoice, a.Cents), (Id: a.SourceId, a.Cents) } : [(Id: a.SourceId, a.Cents)]).GroupBy(u => u.Id).ToDictionary(g => g.Key, g => g.Sum(u => u.Cents));
        var byId = documents.ToDictionary(d => d.Id);
        var misused = documents.Where(d => used.GetValueOrDefault(d.Id) > (d.IsVoid ? 0 : d.TotalCents)).Select(d => d.Number)
            .Concat(applications.Where(a => a.SourceVoid || a.Date < a.SourceDate || (a.InvoiceId is { } i && a.Date < byId[i].Date)).Select(a => a.InvoiceId is { } i ? byId[i].Number : $"refund {a.RefundId}"))
            .Concat(payments.Where(p => used.GetValueOrDefault(p.Id) > (p.IsVoid ? 0 : p.Cents)).Select(p => $"payment {p.Id}")).Distinct().ToList();
        add("Payments and credits are applied correctly", misused.Count == 0, "Nothing is paid twice or overpaid.", $"Check these: {string.Join(", ", misused)}.");

        var owed = documents.Where(d => !d.IsVoid).Sum(d => (d.Type == TransactionType.Invoice ? 1 : -1) * (d.TotalCents - used.GetValueOrDefault(d.Id)))
            - payments.Where(p => !p.IsVoid).Sum(p => p.Cents - used.GetValueOrDefault(p.Id));
        var ledger = await db.Lines.Where(l => !l.Transaction.IsVoid && l.Account.Type == AccountType.AccountsReceivable).SumAsync(l => l.Cents);
        add("What customers owe matches their invoices", owed == ledger, $"Both come to {Money.Format(ledger)}.",
            $"The ledger says {Money.Format(ledger)}, but open invoices come to {Money.Format(owed)}.");
    }

    public static DateOnly FiscalYearStart(DateOnly date, int startMonth) =>
        new(date.Month >= startMonth ? date.Year : date.Year - 1, startMonth, 1);

    private static Task<Dictionary<int, long>> SumAsync(IQueryable<JournalLine> lines) =>
        lines.GroupBy(l => l.AccountId).Select(g => new { g.Key, Cents = g.Sum(l => l.Cents) }).ToDictionaryAsync(g => g.Key, g => g.Cents);
}
