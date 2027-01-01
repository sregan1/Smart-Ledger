using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>One import of older transactions, so that it can be taken out again as a whole.</summary>
public class HistoryImport
{
    public int Id { get; set; }
    public DateTime At { get; set; }
    public string User { get; set; } = "";
    public string FileName { get; set; } = "";
    public List<ImportedEntry> Entries { get; set; } = [];
}

/// <summary>Marks a transaction that came from the old books.</summary>
public class ImportedEntry
{
    /// <summary>Same as the ledger transaction's Id.</summary>
    public int Id { get; set; }
    public LedgerTransaction Transaction { get; set; } = null!;
    public int HistoryImportId { get; set; }
    public HistoryImport Import { get; set; } = null!;
    /// <summary>Which transaction it was in the old books.  The same one can't come in twice.</summary>
    public string Key { get; set; } = "";
}

public enum HistorySection { Sales, Expenses, Other }
/// <summary>Invoice lines need an income account.  Anything else can use any category, or be left out.</summary>
public enum HistoryUse { Sales, Costs }

/// <param name="NewType">Set to add a new account with this name.</param>
/// <param name="Leave">It's your own bank account, card, or loan, or some other balance that starting balances cover.</param>
public record HistoryChoice(string Name, HistoryUse Use, int? AccountId = null, AccountType? NewType = null, bool Leave = false);
/// <param name="FileId">A portable file already opened, in place of a report.</param>
public record HistoryRequest(string FileName, string Csv, IReadOnlyDictionary<string, int>? Columns, IReadOnlyList<HistorySection> Sections, IReadOnlyList<HistoryChoice> Choices, bool Apply = false, string? OverrideReason = null, string? FileId = null);
/// <param name="NeedsChoice">Nothing is imported until this is settled.</param>
public record HistoryAccount(string Name, HistoryUse Use, int Lines, decimal Amount, HistoryChoice Choice, bool NeedsChoice);
/// <param name="Section">Empty for something that only moves money between your own accounts.</param>
public record HistoryRow(DateOnly Date, string Type, string Number, string Name, decimal Amount, HistorySection? Section, bool WillImport, string Note, bool NeedsLook);
public record HistoryOwed(string Customer, decimal OldBooks, decimal Here);
public record HistoryYear(DateOnly From, DateOnly To, decimal Income, decimal Costs, decimal Profit);
public record HistoryDifference(string Account, decimal QuickBooks, decimal Here);
/// <summary>One year's profit, counted when invoices and bills are dated, in both programs.</summary>
/// <param name="Differences">Empty when every account is the same.</param>
public record HistoryCompare(DateOnly From, DateOnly To, decimal QuickBooks, decimal Here, IReadOnlyList<HistoryDifference> Differences);
/// <param name="Compare">Not after importing a Desktop report, because a report doesn't say what QuickBooks' own totals are.</param>
public record HistoryResult(IReadOnlyList<string> Headers, IReadOnlyDictionary<string, int> Columns, IReadOnlyList<OldColumn> Fields, bool CanRead, DateOnly AsOf,
    IReadOnlyList<HistoryAccount> Accounts, IReadOnlyList<string> OwnAccounts, IReadOnlyList<HistoryRow> Rows, int Importing, int Skipping, IReadOnlyList<string> NewCustomers, IReadOnlyList<string> NewVendors,
    IReadOnlyList<HistoryOwed> Owed, IReadOnlyList<HistoryYear> Years, bool Applied, IReadOnlyList<HistoryCompare> Compare);
public record HistoryImportInfo(int Id, DateTime At, string FileName, int Entries, DateOnly From, DateOnly To);

/// <summary>
/// Brings in invoices, payments, and expenses from before the books begin, for looking back and comparing years.
/// Starting balances already include what these did to the bank and everything else, so one balancing entry on the last
/// day of the old books takes that part out again.  Only income, costs, and what customers still owe remain.
/// </summary>
public partial class QuickBooksService(LedgerDb db, LedgerService ledger, SalesService sales, PaymentService payments, SpendingService spending, OldCompanyStore files)
{
    public const string BalancingMemo = "Imported history, already counted in the starting balances";
    private const string PlaceName = "Paid in the old books";
    private const int DefaultDays = 30;

    private static readonly HashSet<string> SalesTypes = ["invoice", "creditmemo", "payment", "salesreceipt"];
    private static readonly HashSet<string> CostTypes = ["check", "creditcardcharge", "creditcardcredit", "bill", "credit", "billcredit", "vendorcredit", "billpmtcheck", "billpmtccard", "billpmt"];
    /// <summary>The first line of these is the bank account or card that was used.</summary>
    private static readonly Dictionary<string, int> FromOwnAccount = new()
    {
        ["check"] = -1, ["creditcardcharge"] = -1, ["billpmtcheck"] = -1, ["billpmtccard"] = -1, ["billpmt"] = -1, ["paycheck"] = -1, ["liabilitycheck"] = -1,
        ["creditcardcredit"] = 1, ["deposit"] = 1, ["payment"] = 1, ["salesreceipt"] = 1, ["transfer"] = 0,
    };

    /// <summary>Words that suggest a balance and not income or a cost, so the user is asked.</summary>
    [GeneratedRegex(@"distribut|\bdraw|equity|earnings|\bloan|note payable|payable|receivable|\basset|equipment|furniture|vehicle|accumulated|prepaid|\bstock\b|capital|\bdeposits?\b|due (to|from)|line of credit|credit card payment|transfer|undeposited|clearing", RegexOptions.IgnoreCase)]
    private static partial Regex BalanceWords();
    [GeneratedRegex(@"\btax(es)?\b|\bdep(ar)?t\b|\brevenue\b", RegexOptions.IgnoreCase)]
    private static partial Regex TaxWords();
    [GeneratedRegex(@"^\s*(?<number>[0-9][0-9.\-]*)\s*[·\-–:]\s*(?<name>.+)$")]
    private static partial Regex Numbered();

    [GeneratedRegex(@"^(?<bill>.+) paid by (?<payment>.+) for (?<cents>\d+)$", RegexOptions.Singleline)]
    private static partial Regex BillPart();

    private enum Kind { Invoice, CreditMemo, Payment, Expense, Journal }
    private sealed record Line(string Account, HistoryUse Use, long Cents, string Memo, decimal? Quantity = null, decimal? Rate = null);
    /// <summary>One transaction to make here.  Several can come from one in the old books, such as a bill paid in two parts.</summary>
    private sealed class Item(Kind kind, string key, OldEntry from, DateOnly date)
    {
        public Kind Kind => kind;
        public string Key => key;
        public OldEntry From => from;
        public DateOnly Date => date;
        public string Party = "", Number = "";
        /// <summary>Positive adds to an invoice, credit memo, or cost.</summary>
        public List<Line> Lines = [];
        public long Tax, Cents;
        public List<(string InvoiceKey, long Cents)> Pays = [];
    }
    private sealed class Row(OldEntry entry, HistorySection? section, long cents)
    {
        public OldEntry Entry => entry;
        public HistorySection? Section => section;
        public long Cents = cents;
        public List<string> Notes = [];
        public string Reason = "";
        public bool NeedsLook;
        public void Skip(string reason, bool look = false) => (Reason, NeedsLook) = (reason, NeedsLook || look);
    }

    public Task<HistoryResult> RunAsync(HistoryRequest input, string user) => ledger.InTransactionAsync<HistoryResult>(async () =>
    {
        var company = await db.Company.AsNoTracking().Select(c => new { c.BooksBegin, c.FiscalYearStartMonth }).SingleAsync();
        var asOf = company.BooksBegin.AddDays(-1);
        if (ReportService.FiscalYearStart(company.BooksBegin, company.FiscalYearStartMonth) != company.BooksBegin)
            throw new LedgerException("Your books begin partway through a year, so your starting balances already include this year's income and costs, and importing them would count them twice.  If you haven't entered starting balances yet, change the date your books begin to the first day of a year.");
        var old = input.FileId is { } fileId ? files.Get(fileId).Company : null;
        var file = old is not null ? new([], new Dictionary<string, int>(), old.Entries) : OldBooks.Read(input.Csv, input.Columns);
        if (file.Entries.Count == 0) return new(file.Headers, file.Columns, OldBooks.Fields, false, asOf, [], [], [], 0, 0, [], [], [], [], false, []);

        var plan = await PlanAsync(file.Entries, input, asOf, old);
        var waiting = plan.Accounts.Where(a => a.NeedsChoice).ToList();
        if (input.Apply && waiting.Count > 0) throw new LedgerException($"Choose where {waiting[0].Name} belongs before importing.");
        if (input.Apply && plan.Items.Count == 0) throw new LedgerException("There's nothing to import.");
        var (years, compare) = (new List<HistoryYear>(), new List<HistoryCompare>());
        if (input.Apply)
        {
            var accounts = await ApplyAsync(plan, input, asOf, user, old);
            years = await new ReportService(db).HistoryYearsAsync(plan.Items.Min(i => i.Date), asOf);
            if (old is not null) compare = await CompareAsync(old, accounts, asOf, company.FiscalYearStartMonth);
        }
        return new(file.Headers, file.Columns, OldBooks.Fields, true, asOf, plan.Accounts, plan.OwnAccounts,
            [.. plan.Rows.OrderBy(r => r.Entry.Date).Select(r => new HistoryRow(r.Entry.Date, r.Entry.Type, r.Entry.Number, r.Entry.Name, Money.FromCents(r.Cents), r.Section, r.Reason == "", r.Reason == "" ? string.Join("  ", r.Notes) : r.Reason, r.NeedsLook))],
            plan.Rows.Count(r => r.Reason == ""), plan.Rows.Count(r => r.Reason != ""), plan.NewCustomers, plan.NewVendors, plan.Owed, years, input.Apply, compare);
    });

    private sealed record Plan(List<Item> Items, List<Row> Rows, List<HistoryAccount> Accounts, List<string> NewCustomers, List<string> NewVendors, List<HistoryOwed> Owed, Dictionary<string, int> ExistingInvoices, List<string> OwnAccounts);

    private async Task<Plan> PlanAsync(IReadOnlyList<OldEntry> entries, HistoryRequest input, DateOnly asOf, OldCompany? old)
    {
        var accounts = await db.Accounts.AsNoTracking().ToListAsync();
        var customers = (await db.Customers.AsNoTracking().Select(c => c.Name).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var vendors = (await db.Vendors.AsNoTracking().Select(v => v.Name).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var have = await db.ImportedEntries.AsNoTracking().Select(e => new { e.Key, e.Id }).ToDictionaryAsync(e => e.Key, e => e.Id);
        // Each kind of file numbers its transactions differently, so the same ones could come in twice.
        static char StartOf(string key) => key[0] is OldCompany.KeyStart or OldOnline.KeyStart ? key[0] : ' ';
        static string Named(char start) => start switch { OldCompany.KeyStart => "a portable file", OldOnline.KeyStart => "QuickBooks Online", _ => "a report" };
        var start = old is null ? ' ' : StartOf(old.Entries[0].Key);
        if (have.Keys.Select(StartOf).FirstOrDefault(k => k != start) is not default(char) and var other)
            throw new LedgerException($"You've already imported history from {Named(other)}, and this is from {Named(start)}.  The same transactions could come in twice, so take the earlier import out first, at the bottom of this page.");
        // Parts of bills that are already here: which bill, which payment, and how much.
        var haveBills = have.Keys.Select(k => BillPart().Match(k)).Where(m => m.Success).Select(m => (Bill: m.Groups["bill"].Value, Payment: m.Groups["payment"].Value, Cents: long.Parse(m.Groups["cents"].Value, CultureInfo.InvariantCulture))).ToList();

        // Which of the old accounts are receivable, payable, and your own.
        static string TypeOf(OldEntry e) => OldBooks.TypeOf(e.Type);
        var good = entries.Where(e => e.Problem == "" && e.Lines.Count > 0).ToList();
        HashSet<string> receivable = new(StringComparer.OrdinalIgnoreCase), payable = new(StringComparer.OrdinalIgnoreCase), own = new(StringComparer.OrdinalIgnoreCase);
        var known = old?.Accounts.ToDictionary(a => a.Name, StringComparer.OrdinalIgnoreCase);
        if (known is not null)
            foreach (var a in known.Values) (a.Type switch { AccountType.AccountsReceivable => receivable, AccountType.AccountsPayable => payable, AccountType.Bank or AccountType.CreditCard => own, _ => a.Role == SystemRole.UndepositedFunds ? own : null })?.Add(a.Name);
        else foreach (var name in good.SelectMany(e => e.Lines).Select(l => l.Account).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (name.Contains("accounts receivable", StringComparison.OrdinalIgnoreCase)) receivable.Add(name);
            if (name.Contains("accounts payable", StringComparison.OrdinalIgnoreCase)) payable.Add(name);
            if (name.Contains("undeposited funds", StringComparison.OrdinalIgnoreCase)) own.Add(name);
        }
        foreach (var e in known is null ? good : [])
        {
            if (TypeOf(e) is "invoice" or "creditmemo" && !e.Lines.Any(l => receivable.Contains(l.Account))) receivable.Add(e.Lines[0].Account);
            if (TypeOf(e) is "bill" && !e.Lines.Any(l => payable.Contains(l.Account))) payable.Add(e.Lines[0].Account);
        }
        foreach (var e in known is null ? good : [])
        {
            // Money in raises a bank account, and money out lowers it or raises a card.  If it's the other way around, the report isn't laid out as expected, so nothing is assumed.
            var (first, type) = (e.Lines[0], TypeOf(e));
            if (FromOwnAccount.TryGetValue(type, out var sign) && (sign == 0 || Math.Sign(first.Cents) == sign) && !receivable.Contains(first.Account) && !payable.Contains(first.Account)) own.Add(first.Account);
        }

        var chosen = input.Choices.GroupBy(c => (c.Name.ToLowerInvariant(), c.Use)).ToDictionary(g => g.Key, g => g.Last());
        var uses = new Dictionary<(string, HistoryUse), HistoryAccount>();
        HistoryChoice Choice(Line line)
        {
            var key = (line.Account.ToLowerInvariant(), line.Use);
            if (!uses.TryGetValue(key, out var use))
            {
                var pick = chosen.GetValueOrDefault(key) ?? Suggest(line.Account, line.Use, line.Cents);
                use = new(line.Account, line.Use, 0, 0, pick, !IsValid(pick));
            }
            uses[key] = use with { Lines = use.Lines + 1, Amount = use.Amount + Money.FromCents(line.Cents) };
            return use.Choice;
        }
        bool IsValid(HistoryChoice c) => c.Leave ? c.Use == HistoryUse.Costs
            : c.NewType is { } type ? (c.Use == HistoryUse.Sales ? type == AccountType.Income : AccountRules.IsProfitAndLoss(type))
            : accounts.FirstOrDefault(a => a.Id == c.AccountId) is { } a && a.IsActive && (c.Use == HistoryUse.Sales ? AccountRules.ClassOf(a.Type) == AccountClass.Income
                : a.Type is not (AccountType.Bank or AccountType.CreditCard or AccountType.AccountsReceivable) && a.Role is not (SystemRole.UndepositedFunds or SystemRole.OpeningBalanceEquity or SystemRole.RetainedEarnings));
        HistoryChoice Suggest(string name, HistoryUse use, long cents)
        {
            var blank = new HistoryChoice(name, use);
            if (use == HistoryUse.Costs && (own.Contains(name) || receivable.Contains(name) || payable.Contains(name))) return blank with { Leave = true };
            // The old books say what kind of account it is, so there's nothing to guess.
            if (known?.GetValueOrDefault(name) is { } told)
            {
                if (!AccountRules.IsProfitAndLoss(told.Type)) return use == HistoryUse.Costs ? blank with { Leave = true } : blank;
                var title = name.Split(':')[^1];
                if (accounts.FirstOrDefault(a => string.Equals(a.Name, title, StringComparison.OrdinalIgnoreCase) && AccountRules.ClassOf(a.Type) == AccountRules.ClassOf(told.Type)) is { } twin && IsValid(blank with { AccountId = twin.Id })) return blank with { AccountId = twin.Id };
                if (use == HistoryUse.Costs) return blank with { NewType = told.Type };
                if (AccountRules.ClassOf(told.Type) == AccountClass.Income) return blank with { NewType = AccountType.Income };
                // A cost passed on to a customer.  QuickBooks can take it off the cost account; here it's always income.
                return accounts.FirstOrDefault(a => a.Name == "Reimbursed Expense Income" && IsValid(blank with { AccountId = a.Id })) is { } passed ? blank with { AccountId = passed.Id } : blank;
            }
            var (_, leaf) = Clean(name);
            if (accounts.FirstOrDefault(a => string.Equals(a.Name, leaf, StringComparison.OrdinalIgnoreCase)) is { } same)
                return IsValid(blank with { AccountId = same.Id }) ? blank with { AccountId = same.Id } : use == HistoryUse.Costs && !AccountRules.IsProfitAndLoss(same.Type) ? blank with { Leave = true } : blank;
            // Taxes held back from pay, and the like.  They're owed, so paying them isn't a cost.
            if (use == HistoryUse.Costs && name.Contains("liabilities", StringComparison.OrdinalIgnoreCase)) return blank with { Leave = true };
            if (BalanceWords().IsMatch(name)) return blank;
            return blank with { NewType = use == HistoryUse.Sales || cents < 0 ? AccountType.Income : AccountType.Expense };
        }

        string Customer(string name) => customers.Contains(name) ? name : name.Split(':')[0].Trim();
        long On(OldEntry e, HashSet<string> which) => e.Lines.Where(l => which.Contains(l.Account)).Sum(l => l.Cents);
        // QuickBooks Online names each one after the place it's paid to, such as "Department of Revenue Payable".
        bool IsTax(string account) => account.Contains("sales tax payable", StringComparison.OrdinalIgnoreCase) || (known?.GetValueOrDefault(account)?.Type == AccountType.CurrentLiability && TaxWords().IsMatch(account));

        var (rows, items) = (new Dictionary<OldEntry, Row>(), new List<Item>());
        var (invoices, bills) = (new Dictionary<string, Owed>(), new Dictionary<string, Owed>());
        var (received, paidBills) = (new List<Paid>(), new List<Paid>());
        var straight = new List<(OldEntry From, Paid Paid, long Cents)>();
        var (fromInvoice, fromReceived, fromBill, fromPaid) = (new Dictionary<string, OldEntry>(), new Dictionary<string, OldEntry>(), new Dictionary<string, OldEntry>(), new Dictionary<string, OldEntry>());
        var existingInvoices = new Dictionary<string, int>();
        var typed = new Dictionary<string, string>();
        var oldOwed = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var numbers = (await db.Transactions.AsNoTracking().Where(t => t.Type == TransactionType.Invoice || t.Type == TransactionType.CreditMemo).Select(t => new { t.Type, t.Number, t.Id, t.IsVoid }).ToListAsync());
        var used = new Dictionary<Kind, HashSet<string>>
        {
            [Kind.Invoice] = numbers.Where(n => n.Type == TransactionType.Invoice).Select(n => n.Number).ToHashSet(StringComparer.OrdinalIgnoreCase),
            [Kind.CreditMemo] = numbers.Where(n => n.Type == TransactionType.CreditMemo).Select(n => n.Number).ToHashSet(StringComparer.OrdinalIgnoreCase),
        };
        var importedIds = have.Values.ToHashSet();
        var byHand = numbers.Where(n => n.Type == TransactionType.Invoice && !n.IsVoid && !importedIds.Contains(n.Id)).Select(n => n.Number).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var leftHere = await db.Sales.AsNoTracking().Where(s => s.Transaction.Type == TransactionType.Invoice && !s.Transaction.IsVoid && db.ImportedEntries.Any(i => i.Id == s.Id))
            .Select(s => new { s.Id, Left = s.TotalCents - db.Applications.Where(a => a.InvoiceId == s.Id).Sum(a => a.Cents) }).ToDictionaryAsync(s => s.Id, s => s.Left);

        string Unique(Kind kind, string number, Row row)
        {
            var wanted = number;
            for (var n = 2; !used[kind].Add(number); n++) number = $"{wanted}-{n}";
            if (number != wanted) row.Notes.Add($"Number {wanted} is already used, so this one becomes {number}.");
            return number;
        }

        foreach (var e in entries)
        {
            var type = TypeOf(e);
            HistorySection? section = SalesTypes.Contains(type) ? HistorySection.Sales : CostTypes.Contains(type) ? HistorySection.Expenses : type == "transfer" ? null : HistorySection.Other;
            var row = rows[e] = new(e, section, e.Lines.Where(l => l.Cents > 0).Sum(l => l.Cents));
            if (e.Problem != "") { row.Skip(e.Problem, true); continue; }
            if (e.Lines.Count == 0) { row.Skip("It's for $0.00, or was voided."); continue; }
            if (e.Date > asOf) { row.Skip($"It's dated after {asOf:MMMM d, yyyy}, when these books take over.  Enter it here, or bring it in from your bank."); continue; }
            var customer = Customer(e.Name);
            var ar = On(e, receivable);
            // Money recorded on the deposit itself, as what a customer owed, instead of with Receive Payments.  One deposit can be from several customers.
            var direct = type == "deposit" && ar < 0 ? e.Lines.Where(l => receivable.Contains(l.Account)).GroupBy(l => Customer(l.Name != "" ? l.Name : e.Name), StringComparer.OrdinalIgnoreCase).Select(g => (Customer: g.Key, Cents: -g.Sum(l => l.Cents))).Where(g => g.Cents > 0).ToList() : [];
            if (direct.Count > 0) foreach (var (name, cents) in direct) oldOwed[name] = oldOwed.GetValueOrDefault(name) - cents;
            else if (ar != 0) oldOwed[customer] = oldOwed.GetValueOrDefault(customer) + ar;
            if (direct.Count > 0 && input.Sections.Contains(HistorySection.Sales))
            {
                row = rows[e] = new(e, HistorySection.Sales, direct.Sum(x => x.Cents));
                if (direct.Any(x => have.ContainsKey($"{e.Key} from {x.Customer}"))) row.Notes.Add("Already imported.");
                foreach (var (name, cents) in direct)
                {
                    if (name is "" or { Length: > 200 }) { row.Notes.Add("It has no customer name."); row.NeedsLook = true; }
                    else if (!have.ContainsKey($"{e.Key} from {name}")) straight.Add((e, new(e.Key, name, name, e.Date, e.Memo, cents), cents));
                }
                var rest = e.Lines.Where(l => !receivable.Contains(l.Account) && !payable.Contains(l.Account) && !own.Contains(l.Account)).Select(l => new Line(l.Account, HistoryUse.Costs, l.Cents, l.Memo)).ToList();
                if (rest.Count > 0 && !have.ContainsKey(e.Key))
                {
                    if (input.Sections.Contains(HistorySection.Other)) items.Add(new(Kind.Journal, e.Key, e, e.Date) { Number = e.Number, Lines = rest });
                    else row.Notes.Add($"Part of it was for {string.Join(", ", rest.Select(l => l.Account).Distinct())}, which you chose to leave out.");
                }
                continue;
            }
            if (section is null || (section != HistorySection.Sales && e.Lines.All(l => own.Contains(l.Account)))) { row.Skip("It moves money between your own accounts, so your starting balances cover it."); continue; }
            if (section is { } s && !input.Sections.Contains(s)) { row.Skip("You chose to leave these out."); continue; }

            var party = section == HistorySection.Sales ? customer : e.Name;
            if (party.Length > 200) { row.Skip("The name is longer than 200 characters.", true); continue; }
            var others = e.Lines.Where(l => !receivable.Contains(l.Account)).ToList();
            switch (type)
            {
                case "invoice" or "creditmemo" or "salesreceipt":
                {
                    if (party == "") { row.Skip("It has no customer name.", true); break; }
                    var sign = type == "creditmemo" ? 1 : -1;
                    var sold = others.Where(l => !(type == "salesreceipt" && own.Contains(l.Account))).ToList();
                    var item = new Item(type == "creditmemo" ? Kind.CreditMemo : Kind.Invoice, e.Key, e, e.Date)
                    {
                        Party = party, Tax = sold.Where(l => IsTax(l.Account)).Sum(l => sign * l.Cents),
                        Lines = [.. sold.Where(l => !IsTax(l.Account)).Select(l => new Line(l.Account, HistoryUse.Sales, sign * l.Cents, l.Memo, l.Quantity, l.Rate))],
                    };
                    item.Cents = item.Lines.Sum(l => l.Cents) + item.Tax;
                    row.Cents = item.Cents;
                    if (item.Cents <= 0 || item.Tax < 0 || item.Lines.Sum(l => l.Cents) <= 0) { row.Skip("Its total is zero or less, so it isn't a usual invoice or credit.", true); break; }
                    if (have.TryGetValue(e.Key, out var id))
                    {
                        row.Skip("Already imported.");
                        if (type == "invoice") { existingInvoices[e.Key] = id; invoices[e.Key] = new(e.Key, party, e.Name, e.Date, e.Number, leftHere.GetValueOrDefault(id)); fromInvoice[e.Key] = e; }
                        break;
                    }
                    if (type == "invoice" && e.Number != "" && byHand.Contains(e.Number))
                    {
                        row.Skip($"You already have an invoice {e.Number}.");
                        typed[e.Key] = e.Number;
                        invoices[e.Key] = new(e.Key, party, e.Name, e.Date, e.Number, item.Cents);
                        break;
                    }
                    item.Number = Unique(item.Kind, (type == "salesreceipt" ? "SR-" : "") + (e.Number != "" ? e.Number : "QB-" + e.Key.TrimStart('#', OldCompany.KeyStart, OldOnline.KeyStart)).Split('|')[0], row);
                    if (item.Number.Length > 40) { row.Skip("Its number is too long.", true); break; }
                    items.Add(item);
                    if (type == "invoice") { invoices[e.Key] = new(e.Key, party, e.Name, e.Date, e.Number, item.Cents); fromInvoice[e.Key] = e; }
                    else if (type == "creditmemo") { received.Add(new(e.Key, party, e.Name, e.Date, e.Memo, item.Cents)); fromReceived[e.Key] = e; }
                    else items.Add(new(Kind.Payment, e.Key + " paid", e, e.Date) { Party = party, Number = e.Number, Cents = item.Cents, Pays = [(e.Key, item.Cents)] });
                    break;
                }
                case "payment":
                {
                    var total = -On(e, receivable);
                    row.Cents = total;
                    if (party == "") { row.Skip("It has no customer name.", true); break; }
                    if (have.ContainsKey(e.Key)) { row.Skip("Already imported."); break; }
                    var extras = others.Where(l => !own.Contains(l.Account)).ToList();
                    if (total <= 0 || extras.Sum(l => l.Cents) is var off && (off < 0 || off > total)) { row.Skip("It isn't a usual payment, so enter it by hand if it matters.", true); break; }
                    received.Add(new(e.Key, party, e.Name, e.Date, e.Memo, total));
                    fromReceived[e.Key] = e;
                    var discount = extras.Sum(l => l.Cents);
                    if (total > discount) items.Add(new(Kind.Payment, e.Key, e, e.Date) { Party = party, Number = e.Number, Cents = total - discount });
                    if (discount > 0)
                    {
                        // A discount given with the payment is a credit of its own.
                        items.Add(new(Kind.CreditMemo, e.Key + (total > discount ? " discount" : ""), e, e.Date) { Party = party, Cents = discount, Number = Unique(Kind.CreditMemo, $"DISC-{(e.Number != "" ? e.Number : e.Key.TrimStart('#', OldCompany.KeyStart, OldOnline.KeyStart).Split('|')[0])}", row), Lines = [.. extras.Select(l => new Line(l.Account, HistoryUse.Sales, l.Cents, l.Memo == "" ? "Discount" : l.Memo))] });
                        row.Notes.Add($"Includes a discount of {Money.Format(discount)}, which comes in as a credit memo.");
                    }
                    break;
                }
                case "bill" when On(e, payable) < 0:
                    fromBill[e.Key] = e;
                    bills[e.Key] = new(e.Key, e.Name, "", e.Date, e.Number, -On(e, payable));
                    row.Cents = -On(e, payable);
                    break;
                default:
                {
                    var ap = On(e, payable);
                    if (ap > 0) { paidBills.Add(new(e.Key, e.Name, "", e.Date, $"{e.Memo} {(type.StartsWith("billpmt", StringComparison.Ordinal) ? "" : e.Number)}", ap)); fromPaid[e.Key] = e; }
                    if (type.StartsWith("billpmt", StringComparison.Ordinal))
                    {
                        row.Cents = Math.Abs(ap);
                        row.Skip("It paid a bill.  The cost comes in with the bill.");
                        break;
                    }
                    if (section == HistorySection.Expenses && On(e, receivable) != 0) { row.Skip("It gave money back to a customer.  If they still have a balance, record a refund here.", true); break; }
                    if (have.ContainsKey(e.Key)) { row.Skip("Already imported."); break; }
                    // Left-out accounts are dropped when the choices are applied, below.
                    var lines = e.Lines.Where(l => !receivable.Contains(l.Account) && !payable.Contains(l.Account) && !own.Contains(l.Account)).Select(l => new Line(l.Account, HistoryUse.Costs, l.Cents, l.Memo)).ToList();
                    if (section == HistorySection.Expenses && lines.Count == 0) { row.Skip(ap != 0 ? "It paid a bill.  The cost comes in with the bill." : "It moves money between your own accounts, so your starting balances cover it."); break; }
                    if (On(e, receivable) != 0) { row.Notes.Add($"It also changed what {(customer == "" ? "a customer" : customer)} owed, and that part isn't included."); row.NeedsLook = true; }
                    if (lines.Count == 0) { row.Skip(row.NeedsLook ? $"It only changed what {(customer == "" ? "a customer" : customer)} owed.  If they still have a balance, enter a credit memo or an invoice for the difference." : "Nothing in it is income or a cost."); break; }
                    items.Add(new(section == HistorySection.Expenses ? Kind.Expense : Kind.Journal, e.Key, e, e.Date) { Party = party, Number = e.Number, Lines = lines });
                    break;
                }
            }
        }

        // Which payment went to which invoice.
        var links = old?.Links?.ToLookup(l => l.PaidKey);
        var parts = links is null ? OldBooks.Match(invoices.Values, received) : OldBooks.Match(invoices, received, links);
        // Where a deposit repeats the same money, the deposit would take the invoice and leave the real payment as extra credit.  So an unused payment goes first.
        if (links is not null)
        {
            var twice = straight.Select(x => x.Paid.Party).ToHashSet(StringComparer.OrdinalIgnoreCase);
            parts.AddRange(OldBooks.Match(invoices.Values, received.Where(p => p.Left > 0 && twice.Contains(p.Party))));
        }
        foreach (var group in parts.GroupBy(p => p.Paid.Key))
        {
            var mine = items.Where(i => i.From.Key == group.Key && i.Kind is Kind.Payment or Kind.CreditMemo).OrderByDescending(i => i.Kind == Kind.Payment).ToList();
            var row = rows[fromReceived[group.Key]];
            foreach (var part in group)
            {
                var left = part.Cents;
                foreach (var item in mine)
                {
                    var take = Math.Min(left, item.Cents - item.Pays.Sum(p => p.Cents));
                    if (take > 0) item.Pays.Add((part.Owed.Key, take));
                    left -= take;
                }
            }
            if (group.Any(p => !p.IsSure))
            {
                row.Notes.Add($"Used on {(group.Count() == 1 ? "invoice" : "invoices")} {string.Join(", ", group.Select(p => p.Owed.Number))}.  More than one answer was possible, so check it if it matters.");
                row.NeedsLook = true;
            }
        }
        // A payment that never went to the bank, and then a deposit of the same amount straight from the customer, is the same money for certain.
        if (old is not null)
        {
            var never = received.Where(p => !old.Deposited.ContainsKey(p.Key) && TypeOf(fromReceived[p.Key]) == "payment").Select(p => (p.Party, p.Date, Cents: -On(fromReceived[p.Key], receivable))).ToList();
            foreach (var one in straight.OrderBy(x => x.Paid.Date).ToList())
            {
                var near = never.Where(p => p.Cents == one.Cents && Math.Abs(p.Date.DayNumber - one.From.Date.DayNumber) <= OldConcerns.LateDays && string.Equals(p.Party, one.Paid.Party, StringComparison.OrdinalIgnoreCase)).OrderBy(p => Math.Abs(p.Date.DayNumber - one.From.Date.DayNumber)).ToList();
                if (near.Count == 0) continue;
                never.Remove(near[0]);
                straight.Remove(one);
                rows[one.From].Notes.Add("There's also a payment for the same amount, so this is a second copy, and it isn't counted twice.");
            }
        }
        // Many people also record the payment itself, so the deposit is a second copy.  It counts only toward invoices that no payment covered.
        var (usual, second) = (rows.Keys.Where(e => TypeOf(e) == "payment").Select(e => (Party: Customer(e.Name), e.Date, Cents: -On(e, receivable))).ToList(), OldBooks.Match(invoices.Values, straight.Select(x => x.Paid)).ToLookup(p => p.Paid));
        foreach (var (e, paid, cents) in straight)
        {
            var (row, parts2) = (rows[e], second[paid].ToList());
            if (parts2.Count > 0) items.Add(new(Kind.Payment, $"{e.Key} from {paid.Party}", e, e.Date) { Party = paid.Party, Number = e.Number, Cents = cents - paid.Left, Pays = [.. parts2.Select(p => (p.Owed.Key, p.Cents))] });
            if (paid.Left == 0) { row.Notes.Add($"Paid {(parts2.Count == 1 ? "invoice" : "invoices")} {string.Join(", ", parts2.Select(p => p.Owed.Number))}."); continue; }
            var copy = usual.Any(p => p.Cents == cents && Math.Abs(p.Date.DayNumber - e.Date.DayNumber) <= 45 && string.Equals(p.Party, paid.Party, StringComparison.OrdinalIgnoreCase));
            row.Notes.Add(parts2.Count == 0 && copy ? "There's also a payment for the same amount, so this is a second copy, and it isn't counted twice."
                : $"{Money.Format(paid.Left)} isn't included, because every invoice from {paid.Party} up to then is already paid.  It may be in the old books twice.");
            if (parts2.Count > 0 || !copy) row.NeedsLook = true;
        }
        foreach (var row in rows.Values.Where(r => r.Section == HistorySection.Sales && TypeOf(r.Entry) == "deposit" && items.All(i => i.From != r.Entry)).ToList()) row.Skip(string.Join("  ", row.Notes.Distinct()));

        foreach (var item in items.Where(i => i.Kind is Kind.Payment or Kind.CreditMemo).ToList())
        {
            var row = rows[item.From];
            // The part that paid an invoice you typed in is already reflected in what you typed.
            var covered = item.Pays.Where(p => typed.ContainsKey(p.InvoiceKey)).ToList();
            if (covered.Count > 0 && item.Kind == Kind.Payment)
            {
                item.Cents -= covered.Sum(p => p.Cents);
                var names = string.Join(", ", covered.Select(p => typed[p.InvoiceKey]));
                if (item.Cents == 0) { items.Remove(item); row.Skip($"It paid invoice {names}, which you already have here."); continue; }
                row.Notes.Add($"Only {Money.Format(item.Cents)} of it, because the rest paid invoice {names}, which you already have here.");
                row.NeedsLook = true;
            }
            item.Pays.RemoveAll(p => typed.ContainsKey(p.InvoiceKey));
            var unused = item.Cents - item.Pays.Sum(p => p.Cents);
            if (unused > 0) { row.Notes.Add($"{Money.Format(unused)} {(links is null ? "doesn't match an invoice in the file, so it becomes credit the customer can use.  If the invoice is older, export the report again for all dates." : "wasn't used on an invoice in QuickBooks, so it becomes credit the customer can use.")}"); row.NeedsLook = true; }
        }

        // A bill counts when it was paid, like any other cost here.
        foreach (var (bill, payment, cents) in haveBills)
        {
            if (bills.TryGetValue(bill, out var owed)) owed.Left -= cents;
            if (paidBills.FirstOrDefault(p => p.Key == payment) is { } paid) paid.Left -= cents;
        }
        // Every bill payment in QuickBooks is for particular bills, so without any links they're worked out as for a report.
        var billParts = links is not null && paidBills.Any(p => links.Contains(p.Key)) ? OldBooks.Match(bills, paidBills, links) : OldBooks.Match(bills.Values, paidBills);
        foreach (var (key, bill) in bills)
        {
            var (e, row) = (fromBill[key], rows[fromBill[key]]);
            var mine = billParts.Where(p => p.Owed.Key == key).ToList();
            var lines = e.Lines.Where(l => !payable.Contains(l.Account)).ToList();
            var total = lines.Sum(l => l.Cents);
            var before = haveBills.Where(h => h.Bill == key).Sum(h => h.Cents);
            if (mine.Count == 0)
            {
                row.Skip(before > 0 ? "Already imported." : $"It wasn't paid by {asOf:MMMM d, yyyy}.  Record it here when you pay it.");
                continue;
            }
            foreach (var part in mine)
            {
                var shares = CashBasis.Allocate([.. lines.Select(l => l.Cents)], before, part.Cents);
                before += part.Cents;
                items.Add(new(Kind.Expense, $"{key} paid by {part.Paid.Key} for {part.Cents}", e, part.Paid.Date > e.Date ? part.Paid.Date : e.Date)
                {
                    Party = e.Name, Number = e.Number, Lines = [.. lines.Select((l, i) => new Line(l.Account, HistoryUse.Costs, shares[i], l.Memo)).Where(l => l.Cents != 0)],
                });
            }
            row.Notes.Add(mine.Count == 1 ? $"Dated {(mine[0].Paid.Date > e.Date ? mine[0].Paid.Date : e.Date):MMMM d, yyyy}, when it was paid." : $"Comes in as {mine.Count} expenses, one for each time you paid part of it.");
            if (bill.Left > 0) { row.Notes.Add($"{Money.Format(bill.Left)} of it wasn't paid by {asOf:MMMM d, yyyy}.  Record that when you pay it."); row.NeedsLook = true; }
        }
        foreach (var paid in paidBills.Where(p => p.Left > 0 && !TypeOf(fromPaid[p.Key]).EndsWith("credit", StringComparison.Ordinal)))
        {
            var row = rows[fromPaid[paid.Key]];
            var note = $"{Money.Format(paid.Left)} of it paid a bill that isn't in the file, so there's no telling what it was for.{(links is null ? "  Export the report again for all dates." : "")}";
            if (row.Reason != "") row.Skip(note, true); else { row.Notes.Add(note); row.NeedsLook = true; }
        }

        // Where each account goes, and what's left once the left-out ones are gone.
        foreach (var item in items.ToList())
        {
            var row = rows[item.From];
            if (item.Kind is Kind.Payment) continue;
            var kept = item.Lines.Where(l => !Choice(l).Leave).ToList();
            if (item.Kind is Kind.Invoice or Kind.CreditMemo) continue;
            var (all, now) = (item.Lines.Sum(l => l.Cents), kept.Sum(l => l.Cents));
            if (kept.Count == 0)
            {
                items.Remove(item);
                if (items.All(i => i.From != item.From)) row.Skip($"It's for {string.Join(", ", item.Lines.Select(l => l.Account).Distinct())}, which you chose to leave out, so your starting balances cover it.");
                continue;
            }
            if (item.Kind == Kind.Expense && kept.Count < item.Lines.Count) row.Notes.Add($"Only {Money.Format(Math.Abs(now))} of {Money.Format(Math.Abs(all))}.  The rest was for {string.Join(", ", item.Lines.Except(kept).Select(l => l.Account).Distinct())}, which your starting balances cover.");
            if (item.Kind == Kind.Expense && now == 0) { items.Remove(item); row.Skip("Its costs cancel out to zero."); continue; }
            item.Lines = kept;
            item.Cents = now;
        }
        foreach (var row in rows.Values.Where(r => r.Section == HistorySection.Expenses && r.Reason == "" && items.All(i => i.From != r.Entry) && r.Notes.Count == 0)) row.Skip("Nothing in it is a cost.");

        // What each customer owed, as a check on everything above.
        var owedRows = new List<HistoryOwed>();
        if (input.Sections.Contains(HistorySection.Sales))
        {
            var here = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            void Add(string name, long cents) => here[name] = here.GetValueOrDefault(name) + cents;
            foreach (var s in await db.Sales.AsNoTracking().Where(s => !s.Transaction.IsVoid && s.Transaction.Date <= asOf).Select(s => new { s.Customer.Name, s.Transaction.Type, s.TotalCents }).ToListAsync()) Add(s.Name, s.Type == TransactionType.Invoice ? s.TotalCents : -s.TotalCents);
            foreach (var p in await db.Payments.AsNoTracking().Where(p => !p.Transaction.IsVoid && p.Transaction.Date <= asOf).Select(p => new { p.Customer.Name, p.Cents }).ToListAsync()) Add(p.Name, -p.Cents);
            foreach (var r in await db.Refunds.AsNoTracking().Where(r => !r.Transaction.IsVoid && r.Transaction.Date <= asOf).Select(r => new { r.Customer.Name, r.Cents }).ToListAsync()) Add(r.Name, r.Cents);
            foreach (var i in items.Where(i => i.Kind is Kind.Invoice or Kind.Payment or Kind.CreditMemo)) Add(i.Party, i.Kind == Kind.Invoice ? i.Cents : -i.Cents);
            owedRows = [.. here.Keys.Union(oldOwed.Keys, StringComparer.OrdinalIgnoreCase).Select(n => new HistoryOwed(n == "" ? "No name" : n, Money.FromCents(oldOwed.GetValueOrDefault(n)), Money.FromCents(here.GetValueOrDefault(n))))
                .Where(o => o.OldBooks != 0 || o.Here != 0).OrderBy(o => o.OldBooks == o.Here).ThenBy(o => o.Customer, StringComparer.OrdinalIgnoreCase)];
        }
        List<string> New(HashSet<string> known, Func<Item, bool> which) => [.. items.Where(which).Select(i => i.Party).Where(n => n != "" && !known.Contains(n)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
        return new([.. items.OrderBy(i => i.Date)], [.. rows.Values], [.. uses.Values.OrderByDescending(a => a.NeedsChoice).ThenBy(a => a.Use).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)],
            New(customers, i => i.Kind is Kind.Invoice or Kind.CreditMemo or Kind.Payment), New(vendors, i => i.Kind == Kind.Expense), owedRows, existingInvoices, [.. own.Order(StringComparer.OrdinalIgnoreCase)]);
    }

    /// <summary>"6000 · Office:Postage" is number 6000, named Postage.</summary>
    private static (string Number, string Name) Clean(string name)
    {
        var leaf = name.Split(':')[^1].Trim();
        var match = Numbered().Match(leaf);
        return match.Success ? (match.Groups["number"].Value, match.Groups["name"].Value.Trim()) : ("", leaf);
    }

    /// <returns>Where each of the old accounts went.</returns>
    private async Task<Dictionary<(string, HistoryUse), int>> ApplyAsync(Plan plan, HistoryRequest input, DateOnly asOf, string user, OldCompany? old)
    {
        var reason = await ledger.CheckPeriodAsync(input.OverrideReason, [asOf, .. plan.Items.Select(i => i.Date)]) ?? input.OverrideReason;
        var batch = new HistoryImport { At = DateTime.UtcNow, User = user, FileName = input.FileName.Trim() is { Length: > 200 } name ? name[..200] : input.FileName.Trim() };
        db.HistoryImports.Add(batch);

        // Accounts and names that are new here.
        var accounts = new Dictionary<(string, HistoryUse), int>();
        var added = new Dictionary<(string, AccountType), Account>();
        foreach (var a in plan.Accounts.Where(a => !a.Choice.Leave))
        {
            if (a.Choice.AccountId is { } id) { accounts[(a.Name.ToLowerInvariant(), a.Use)] = id; continue; }
            var (number, leaf) = old?.Accounts.FirstOrDefault(o => string.Equals(o.Name, a.Name, StringComparison.OrdinalIgnoreCase)) is { } told ? (told.Number, a.Name.Split(':')[^1]) : Clean(a.Name);
            if (!added.TryGetValue((a.Name.ToLowerInvariant(), a.Choice.NewType!.Value), out var account))
            {
                account = added[(a.Name.ToLowerInvariant(), a.Choice.NewType.Value)] = await AddAccountAsync(db, leaf, a.Name, number, a.Choice.NewType.Value, user);
            }
            accounts[(a.Name.ToLowerInvariant(), a.Use)] = account.Id;
        }
        var lists = new OldLists(db);
        foreach (var customer in plan.NewCustomers) await lists.AddCustomerAsync(old?.Customers.FirstOrDefault(x => string.Equals(x.Name, customer, StringComparison.OrdinalIgnoreCase)) is { } c ? c with { IsHidden = false } : OldLists.OnlyName(customer));
        foreach (var vendor in plan.NewVendors) lists.AddVendor(old?.Vendors.FirstOrDefault(x => string.Equals(x.Name, vendor, StringComparison.OrdinalIgnoreCase)) is { } v ? v with { IsHidden = false } : OldLists.OnlyName(vendor));
        var place = await db.Accounts.SingleOrDefaultAsync(a => a.Role == SystemRole.OldBooks);
        if (place is null) db.Accounts.Add(place = new Account { Name = await db.Accounts.AnyAsync(a => a.Name == PlaceName) ? PlaceName + " (QuickBooks)" : PlaceName, Type = AccountType.Bank, Role = SystemRole.OldBooks, Description = "Stands in for the bank accounts and cards your old books used.  Its balance is always zero from the day these books begin." });
        place.IsActive = true;
        await db.SaveChangesAsync();
        Log(user, "Imported", "History", batch.Id, $"{plan.Items.Count} older transactions imported from {batch.FileName}", reason);
        await db.SaveChangesAsync();
        var (placeId, batchId) = (place.Id, batch.Id);
        var customers = await db.Customers.AsNoTracking().Include(c => c.Term).ToDictionaryAsync(c => c.Name, StringComparer.OrdinalIgnoreCase);
        var vendors = await db.Vendors.AsNoTracking().ToDictionaryAsync(v => v.Name, v => v.Id, StringComparer.OrdinalIgnoreCase);
        db.ChangeTracker.Clear();

        ledger.IsImporting = true;
        var made = new Dictionary<string, int>(plan.ExistingInvoices);
        static bool IsReceipt(Item i) => OldBooks.TypeOf(i.From.Type) == "salesreceipt";
        // Invoices first, so that payments have something to pay.
        foreach (var item in plan.Items.OrderBy(i => i.Kind).ThenBy(i => !IsReceipt(i)).ThenBy(i => i.Date))
        {
            int AccountOf(Line l) => accounts[(l.Account.ToLowerInvariant(), l.Use)];
            var id = 0;
            switch (item.Kind)
            {
                case Kind.Invoice or Kind.CreditMemo:
                {
                    var c = customers[item.Party];
                    var type = item.Kind == Kind.Invoice ? TransactionType.Invoice : TransactionType.CreditMemo;
                    var sold = item.Lines.Sum(l => l.Cents);
                    var due = IsReceipt(item) ? item.Date : item.From.Due is { } d && d >= item.Date ? d : item.Date.AddDays(c.Term?.DueDays ?? DefaultDays);
                    id = await sales.CreateAsync(type, new(c.Id, item.Number, item.Date, due, "", c.BillingAddress == "" ? c.Name : $"{c.Name}\n{c.BillingAddress}", "", item.Tax == 0 ? 0 : decimal.Round(item.Tax * 100m / sold, 4),
                        [.. item.Lines.Select(l => new SalesLineInput(null, l.Memo != "" ? l.Memo : Clean(l.Account).Name, l.Quantity is { } q && l.Cents > 0 ? q : 1, l.Quantity is not null && l.Cents > 0 ? l.Rate!.Value : Money.FromCents(l.Cents), AccountOf(l), item.Tax != 0))], 0, reason, Tax: Money.FromCents(item.Tax)), user);
                    if (await db.Sales.Where(s => s.Id == id).Select(s => s.TotalCents).SingleAsync() != item.Cents) throw new LedgerException($"{item.From.Type} {item.Number} can't be copied exactly, so nothing was imported.  Leave invoices out, or enter that one by hand.");
                    // It went out long ago, so don't nag about sending it.
                    if (item.Kind == Kind.Invoice) { made[item.Key] = id; await db.Sales.Where(s => s.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.SentAt, DateTime.UtcNow)); }
                    else foreach (var (invoice, cents) in item.Pays) await PayAsync(id, item.Date, invoice, cents);
                    break;
                }
                case Kind.Payment:
                    id = await payments.CreateAsync(new(customers[item.Party].Id, item.Date, Money.FromCents(item.Cents), PaymentMethod.Other, Short(item.Number, 40), placeId, Short(item.From.Memo, 500),
                        [.. item.Pays.Select(p => new PaymentShare(made[p.InvoiceKey], Money.FromCents(p.Cents)))], 0, reason), user);
                    break;
                case Kind.Expense:
                {
                    var sign = item.Cents < 0 ? -1 : 1;
                    id = await spending.CreateAsync(new ExpenseInput(item.Date, item.Party == "" ? null : vendors[item.Party], placeId, sign < 0, Short(item.Number, 40), Short(item.From.Memo, 500),
                        [.. item.Lines.Select(l => new ExpenseLineInput(AccountOf(l), l.Memo, Money.FromCents(sign * l.Cents)))], 0, reason), user);
                    break;
                }
                default:
                {
                    var lines = item.Lines.Select(l => new PostingLine(AccountOf(l), l.Cents, l.Memo)).ToList();
                    if (item.Cents != 0) lines.Add(new(placeId, -item.Cents, ""));
                    id = (await ledger.PostAsync(new(TransactionType.Journal, item.Date, Short(item.Number, 40), string.Join(", ", new[] { item.From.Type, item.Party, item.From.Memo }.Where(x => x != "")), lines), user, reason)).Id;
                    break;
                }
            }
            db.ImportedEntries.Add(new ImportedEntry { Id = id, HistoryImportId = batchId, Key = item.Key });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }
        ledger.IsImporting = false;
        await ledger.BalanceHistoryAsync(user, reason);
        // Names QuickBooks no longer uses stay out of the lists here too, unless there's still something to collect.
        if (old is not null)
        {
            var (gone, stopped) = (old.Customers.Where(c => c.IsHidden).Select(c => c.Name).Intersect(plan.NewCustomers, StringComparer.OrdinalIgnoreCase).Except(plan.Owed.Where(o => o.Here != 0).Select(o => o.Customer), StringComparer.OrdinalIgnoreCase).ToList(),
                old.Vendors.Where(v => v.IsHidden).Select(v => v.Name).Intersect(plan.NewVendors, StringComparer.OrdinalIgnoreCase).ToList());
            await db.Customers.Where(c => gone.Contains(c.Name)).ExecuteUpdateAsync(s => s.SetProperty(c => c.IsActive, false));
            await db.Vendors.Where(v => stopped.Contains(v.Name)).ExecuteUpdateAsync(s => s.SetProperty(v => v.IsActive, false));
        }
        // Only history belongs here, so keep it out of the lists for new entries.
        await db.Accounts.Where(a => a.Id == placeId).ExecuteUpdateAsync(s => s.SetProperty(a => a.IsActive, false));
        db.ChangeTracker.Clear();
        return accounts;

        async Task PayAsync(int credit, DateOnly date, string invoice, long cents)
        {
            var invoiced = await db.Transactions.Where(t => t.Id == made[invoice]).Select(t => t.Date).SingleAsync();
            await sales.ApplyCreditAsync(credit, made[invoice], Money.FromCents(cents), PaymentService.CountsOn(date, invoiced), user, reason);
        }
    }

    /// <summary>
    /// What imported history did to balances that the starting balances already cover, as of the last day of the old books.
    /// Sales tax on the unpaid part of an invoice isn't covered yet, because on the cash basis it counts when the customer pays.
    /// </summary>
    public static async Task<Dictionary<int, long>> MovedAsync(LedgerDb db)
    {
        var begin = await db.Company.Select(c => c.BooksBegin).SingleAsync();
        var moved = (await db.Lines.AsNoTracking().Where(l => !l.Transaction.IsVoid && db.ImportedEntries.Any(i => i.Id == l.TransactionId)).GroupBy(l => new { l.AccountId, l.Account.Type }).Select(g => new { g.Key.AccountId, g.Key.Type, Cents = g.Sum(l => l.Cents) }).ToListAsync())
            .Where(m => m.Type != AccountType.AccountsReceivable && !AccountRules.IsProfitAndLoss(m.Type)).ToDictionary(m => m.AccountId, m => m.Cents);
        var taxed = await db.Sales.AsNoTracking().Where(s => s.TaxCents != 0 && !s.Transaction.IsVoid && db.ImportedEntries.Any(i => i.Id == s.Id)).Select(s => new
        {
            Lines = s.Transaction.Lines.Where(l => l.Account.Type != AccountType.AccountsReceivable).Select(l => new { l.AccountId, l.Account.Role, l.Cents }).ToList(),
            Used = db.Applications.Where(a => (a.InvoiceId == s.Id || a.SourceId == s.Id) && a.Date < begin).Sum(a => a.Cents),
        }).ToListAsync();
        foreach (var s in taxed)
        {
            var cents = s.Lines.Select(l => l.Cents).ToList();
            var counted = CashBasis.Allocate(cents, 0, Math.Sign(cents.Sum()) * s.Used);
            for (var i = 0; i < cents.Count; i++) if (s.Lines[i].Role == SystemRole.SalesTaxPayable) moved[s.Lines[i].AccountId] += counted[i] - cents[i];
        }
        return moved;
    }

    /// <summary>Adds an account from the old books, under a name that isn't taken.</summary>
    internal static async Task<Account> AddAccountAsync(LedgerDb db, string leaf, string full, string number, AccountType type, string user)
    {
        var title = leaf;
        foreach (var tryName in new[] { leaf, full, $"{leaf} (QuickBooks)", $"{leaf} (QuickBooks {type})" }) { title = tryName; if (!await db.Accounts.AnyAsync(x => x.Name == tryName)) break; }
        var account = new Account { Name = title, Number = number != "" && !await db.Accounts.AnyAsync(x => x.Number == number) ? number : "", Type = type, Description = "Added from QuickBooks" };
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = user, Action = "Created", EntityType = "Account", EntityId = account.Id, Summary = $"Account {account.Name} (active)" });
        return account;
    }

    /// <summary>Each year's profit in both programs, and the accounts that explain any difference.</summary>
    private async Task<List<HistoryCompare>> CompareAsync(OldCompany old, Dictionary<(string, HistoryUse), int> went, DateOnly asOf, int startMonth)
    {
        var here = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id);
        var theirs = old.Accounts.Where(a => AccountRules.IsProfitAndLoss(a.Type)).ToDictionary(a => a.Name, StringComparer.OrdinalIgnoreCase);
        // An account that nothing was brought in from has no place here, so it stands under its own name.
        string Place(string name) => (went.TryGetValue((name.ToLowerInvariant(), HistoryUse.Sales), out var id) || went.TryGetValue((name.ToLowerInvariant(), HistoryUse.Costs), out id)) && AccountRules.IsProfitAndLoss(here[id].Type) ? here[id].Name : name;
        var years = new List<HistoryCompare>();
        for (var from = ReportService.FiscalYearStart(old.Entries[0].Date, startMonth); from <= asOf; from = from.AddYears(1))
        {
            var to = from.AddYears(1).AddDays(-1);
            var quickBooks = old.Entries.Where(e => e.Date >= from && e.Date <= to).SelectMany(e => e.Lines).Where(l => theirs.ContainsKey(l.Account)).GroupBy(l => Place(l.Account), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => -g.Sum(l => l.Cents), StringComparer.OrdinalIgnoreCase);
            var ours = (await new ReportService(db).SumBetweenAsync(from, to, false)).Where(s => AccountRules.IsProfitAndLoss(here[s.Key].Type)).GroupBy(s => here[s.Key].Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => -g.Sum(s => s.Value), StringComparer.OrdinalIgnoreCase);
            var all = quickBooks.Keys.Union(ours.Keys, StringComparer.OrdinalIgnoreCase).Select(n => (Name: n, Old: quickBooks.GetValueOrDefault(n), Here: ours.GetValueOrDefault(n))).ToList();
            years.Add(new(from, to, Money.FromCents(quickBooks.Values.Sum()), Money.FromCents(ours.Values.Sum()),
                [.. all.Where(a => a.Old != a.Here).OrderByDescending(a => Math.Abs(a.Old - a.Here)).Select(a => new HistoryDifference(a.Name, Money.FromCents(a.Old), Money.FromCents(a.Here)))]));
        }
        return years;
    }

    private static string Short(string text, int max) => text.Length <= max ? text : text[..max];

    public async Task<List<HistoryImportInfo>> ListAsync() =>
        [.. (await db.HistoryImports.AsNoTracking().OrderByDescending(i => i.At).Select(i => new { i.Id, i.At, i.FileName, Count = i.Entries.Count, From = i.Entries.Min(e => e.Transaction.Date), To = i.Entries.Max(e => e.Transaction.Date) }).ToListAsync())
            .Select(i => new HistoryImportInfo(i.Id, i.At, i.FileName, i.Count, i.From, i.To))];

    /// <summary>
    /// Takes a whole import out again.  This is the one place where ledger entries are deleted and not voided: they were
    /// copied from another program, which still has them, and leaving them would keep their numbers in use.
    /// </summary>
    public Task RemoveAsync(int id, string user, string? overrideReason) => ledger.InTransactionAsync(async () =>
    {
        var batch = await db.HistoryImports.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id) ?? throw new RecordNotFoundException("import");
        var mine = db.ImportedEntries.Where(e => e.HistoryImportId == id).Select(e => e.Id);
        var dates = await db.Transactions.Where(t => mine.Contains(t.Id)).Select(t => t.Date).ToListAsync();
        var asOf = (await db.Company.Select(c => c.BooksBegin).SingleAsync()).AddDays(-1);
        var reason = await ledger.CheckPeriodAsync(overrideReason, [asOf, .. dates]);
        var links = await db.Applications.AsNoTracking().Where(a => mine.Contains(a.SourceId) || (a.InvoiceId != null && mine.Contains(a.InvoiceId.Value)))
            .Select(a => new { a.Id, Inside = mine.Contains(a.SourceId) && a.InvoiceId != null && db.ImportedEntries.Any(e => e.Id == a.InvoiceId), Number = a.Invoice == null ? null : a.Invoice.Transaction.Number, a.Source.Date }).ToListAsync();
        if (links.FirstOrDefault(l => !l.Inside) is { } outside)
            throw new LedgerException(outside.Number is null ? "A refund was made from one of these payments or credits, so they can't be taken out.  Void the refund first."
                : $"Invoice {outside.Number} and a payment or credit from {outside.Date:MMMM d, yyyy} go together, but only one of them is in this import.  Take the payment off the invoice, or remove the later import first.");
        if (await db.Attachments.AnyAsync(a => mine.Contains(a.TransactionId)) || await db.Emails.AnyAsync(e => e.TransactionId != null && mine.Contains(e.TransactionId.Value)))
            throw new LedgerException("You've attached a file to one of these, or emailed it, so they can't be taken out as a group.  You can still void them one at a time.");

        var ids = await mine.ToListAsync();
        try
        {
            await db.Applications.Where(a => mine.Contains(a.SourceId)).ExecuteDeleteAsync();
            await db.ImportedEntries.Where(e => e.HistoryImportId == id).ExecuteDeleteAsync();
            foreach (var some in ids.Chunk(500))
            {
                await db.Sales.Where(s => some.Contains(s.Id)).ExecuteDeleteAsync();
                await db.Payments.Where(p => some.Contains(p.Id)).ExecuteDeleteAsync();
                await db.Expenses.Where(e => some.Contains(e.Id)).ExecuteDeleteAsync();
                await db.Transactions.Where(t => some.Contains(t.Id)).ExecuteDeleteAsync();
            }
        }
        // The database refuses to delete anything that something else points to.
        catch (SqliteException e) when (e.SqliteErrorCode == 19) { throw new LedgerException("Something you've added since depends on one of these, so they can't be taken out as a group.  You can still void them one at a time."); }
        await db.HistoryImports.Where(i => i.Id == id).ExecuteDeleteAsync();
        db.ChangeTracker.Clear();
        Log(user, "Removed", "History", id, $"{ids.Count} older transactions from {batch.FileName} taken out", reason);
        await ledger.BalanceHistoryAsync(user, reason);
        return await db.SaveChangesAsync();
    });

    private void Log(string user, string action, string type, int id, string summary, string? reason) => db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = user, Action = action, EntityType = type, EntityId = id, Summary = summary, OverrideReason = reason });
}
