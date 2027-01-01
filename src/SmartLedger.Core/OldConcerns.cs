namespace SmartLedger.Core;

public record OldConcernLine(DateOnly? Date, string Type, string Number, string Name, long Cents);
/// <summary>Something in the old books that's probably a mistake.</summary>
/// <param name="Lines">The first hundred.  <paramref name="Count"/> is how many there are.</param>
public record OldConcern(string Title, string Why, string Fix, int Count, long Cents, IReadOnlyList<OldConcernLine> Lines);

/// <summary>Looks through the old books for the usual mistakes, so they can be fixed there before the move.</summary>
public static class OldConcerns
{
    private const int MaxLines = 100;
    /// <summary>Longer than a check or a deposit usually takes.</summary>
    public const int LateDays = 60;

    public static IReadOnlyList<OldConcern> Find(OldCompany company, DateOnly asOf)
    {
        var found = new List<OldConcern>();
        void Add(string title, string why, string fix, IEnumerable<OldConcernLine> lines)
        {
            var all = lines.OrderByDescending(l => l.Date).ThenByDescending(l => Math.Abs(l.Cents)).ToList();
            if (all.Count > 0) found.Add(new(title, why, fix, all.Count, all.Sum(l => l.Cents), [.. all.Take(MaxLines)]));
        }
        var entries = company.Entries.Where(e => e.Date <= asOf && e.Lines.Count > 0).ToList();
        var accounts = company.Accounts.ToDictionary(a => a.Name);
        bool Is(OldLine l, AccountType type) => accounts[l.Account].Type == type;
        var ends = entries.SelectMany(e => e.Lines).GroupBy(l => l.Account).ToDictionary(g => g.Key, g => g.Sum(l => l.Cents));
        IEnumerable<OldConcernLine> Ends(Func<OldAccount, long, bool> which, int sign = 1) => company.Accounts.Where(a => ends.GetValueOrDefault(a.Name) is var end && end != 0 && which(a, end)).Select(a => new OldConcernLine(null, "", "", a.Name, sign * ends[a.Name]));

        // What each customer paid, and the same money recorded again on a deposit.
        var payments = entries.Where(e => OldBooks.TypeOf(e.Type) == "payment").Select(e => (Entry: e, Cents: -e.Lines.Where(l => Is(l, AccountType.AccountsReceivable)).Sum(l => l.Cents))).ToList();
        var byAmount = payments.ToLookup(p => (p.Entry.Name.Split(':')[0].ToLowerInvariant(), p.Cents));
        Add("Customer money that's probably in the books twice", "Receive Payments already recorded it, and then the deposit was entered as money from the customer again.  Your income isn't affected, but the customer looks as if they overpaid.",
            "In QuickBooks, open each deposit, take off the line for the customer, and choose the payment from Undeposited Funds instead.  If you don't, Smart Ledger counts it once.",
            entries.Where(e => OldBooks.TypeOf(e.Type) == "deposit").SelectMany(e => e.Lines.Where(l => l.Cents < 0 && Is(l, AccountType.AccountsReceivable) && byAmount[(l.Name.Split(':')[0].ToLowerInvariant(), -l.Cents)].Any(p => Math.Abs(p.Entry.Date.DayNumber - e.Date.DayNumber) <= 45)).Select(l => new OldConcernLine(e.Date, e.Type, e.Number, l.Name, -l.Cents))));

        Add("Payments that were never deposited", $"They've sat in Undeposited Funds for more than {LateDays} days, so the money is probably in the bank already, and was recorded some other way.",
            "In QuickBooks, match each one to its deposit, or ask your accountant to clear out Undeposited Funds.  They aren't copied into your starting balances.",
            Undeposited(company, asOf).Where(u => u.Entry.Date < asOf.AddDays(-LateDays)).Select(u => new OldConcernLine(u.Entry.Date, u.Entry.Type, u.Entry.Number, u.Entry.Name, u.Cents)));

        Add("Customers who look as if they overpaid", "More was taken in than billed.  Usually a payment was entered twice, or an invoice is missing.", "In QuickBooks, open the customer and compare their invoices with their payments.",
            entries.SelectMany(e => e.Lines).Where(l => Is(l, AccountType.AccountsReceivable)).GroupBy(l => l.Name.Split(':')[0], StringComparer.OrdinalIgnoreCase).Select(g => (g.Key, Cents: g.Sum(l => l.Cents))).Where(c => c.Cents < 0).Select(c => new OldConcernLine(null, "", "", c.Key == "" ? "No name" : c.Key, -c.Cents)));

        // The second of two that are the same in every way.
        Add("Entries that look the same", "The same kind, day, name, and amount, more than once.  It can be right, such as two identical tickets.", "Compare them with your bank statement, and delete any that are really one.",
            entries.Where(e => e.Name != "" && OldBooks.TypeOf(e.Type) is "check" or "creditcardcharge" or "payment" or "bill" or "invoice").GroupBy(e => (e.Type, e.Date, e.Name.ToLowerInvariant(), Total(e), e.Lines[0].Account)).SelectMany(g => g.Skip(1)).Select(e => new OldConcernLine(e.Date, e.Type, e.Number, e.Name, Total(e))));

        var paid = (company.Links ?? Guess(entries, l => Is(l, AccountType.AccountsReceivable))).GroupBy(l => l.OwedKey).ToDictionary(g => g.Key, g => g.Sum(l => l.Cents));
        Add("Invoices unpaid for more than a year", "They may never be paid, or the payment may be recorded somewhere else.", "If you've given up on one, ask your accountant how to write it off.  If it was paid, use Receive Payments in QuickBooks.",
            entries.Where(e => OldBooks.TypeOf(e.Type) == "invoice" && (e.Due ?? e.Date) < asOf.AddYears(-1)).Select(e => new OldConcernLine(e.Date, e.Type, e.Number, e.Name, e.Lines.Where(l => Is(l, AccountType.AccountsReceivable)).Sum(l => l.Cents) - paid.GetValueOrDefault(e.Key))).Where(l => l.Cents > 0));

        Add("Old transactions the bank never saw", $"They're more than {LateDays} days old and were never ticked off in a reconciliation, though later ones were.  A lost check, or something entered twice, looks like this.",
            "In QuickBooks, open the reconciliation for that account and look for each one on your statement.  Void any that never happened.",
            Waiting(company, asOf).Where(w => w.Entry.Date < asOf.AddDays(-LateDays)).Select(w => new OldConcernLine(w.Entry.Date, w.Entry.Type, w.Entry.Number, w.Entry.Name == "" ? w.Line.Account : w.Entry.Name, w.Line.Cents)));

        Add("Bank accounts below zero", "A bank account is rarely overdrawn for long, so a deposit is probably missing.", "Compare the account with your bank statement.", Ends((a, end) => a.Type == AccountType.Bank && end < 0));
        Add("Opening Balance Equity isn't zero", "QuickBooks puts amounts here when it doesn't know where else they belong.  It's meant to end up at zero.", "Ask your accountant to move it.  In your starting balances, it becomes part of Retained Earnings.", Ends((a, _) => a.Role == SystemRole.OpeningBalanceEquity, -1));
        Add("Income or costs without a category", "QuickBooks uses these accounts when nobody chose one.", "Open each account in QuickBooks, and choose where its entries really belong.",
            Ends((a, _) => AccountRules.IsProfitAndLoss(a.Type) && (a.Role is SystemRole.UncategorizedExpense or SystemRole.UncategorizedIncome || a.Name.StartsWith("Uncategorized", StringComparison.OrdinalIgnoreCase) || a.Name.StartsWith("Ask My Accountant", StringComparison.OrdinalIgnoreCase))));
        Add("Cost accounts with more in than out", "A cost account adds up what you spent, so more coming back than going out usually means something landed in the wrong account.", "Open each account in QuickBooks, and check the money coming in.", Ends((a, end) => AccountRules.ClassOf(a.Type) == AccountClass.Expense && end < 0, -1));
        Add("Income accounts with more out than in", "An income account adds up what you earned, so a total below zero usually means something landed in the wrong account.", "Open each account in QuickBooks, and check the money going out.", Ends((a, end) => AccountRules.ClassOf(a.Type) == AccountClass.Income && end > 0));
        return found;
    }

    private static List<OldLink> Guess(List<OldEntry> entries, Func<OldLine, bool> isOwed)
    {
        long On(OldEntry e) => e.Lines.Where(isOwed).Sum(l => l.Cents);
        static string Whose(OldEntry e) => e.Name.Split(':')[0];
        return [.. OldBooks.Match(entries.Where(e => OldBooks.TypeOf(e.Type) == "invoice").Select(e => new Owed(e.Key, Whose(e), e.Name, e.Date, e.Number, On(e))),
            entries.Where(e => OldBooks.TypeOf(e.Type) is "payment" or "creditmemo").Select(e => new Paid(e.Key, Whose(e), e.Name, e.Date, e.Memo, -On(e)))).Select(p => new OldLink(p.Paid.Key, p.Owed.Key, p.Cents))];
    }

    private static long Total(OldEntry e) => e.Lines.Where(l => l.Cents > 0).Sum(l => l.Cents);

    /// <summary>Money received that hadn't gone to the bank by this day.</summary>
    public static IReadOnlyList<(OldEntry Entry, long Cents)> Undeposited(OldCompany company, DateOnly asOf)
    {
        var drawer = company.Accounts.Where(a => a.Role == SystemRole.UndepositedFunds).Select(a => a.Name).ToHashSet();
        return [.. company.Entries.Where(e => e.Date <= asOf && OldBooks.TypeOf(e.Type) is "payment" or "salesreceipt" && !(company.Deposited.TryGetValue(e.Key, out var on) && on <= asOf))
            .Where(e => e.Date <= asOf).Select(e => (e, e.Lines.Where(l => drawer.Contains(l.Account)).Sum(l => l.Cents))).Where(u => u.Item2 > 0)];
    }

    /// <summary>Lines a bank or card hadn't shown yet, in accounts that were being reconciled.  Without that, nothing is ever ticked off, so it means nothing.</summary>
    public static IReadOnlyList<(OldEntry Entry, OldLine Line)> Waiting(OldCompany company, DateOnly asOf)
    {
        var money = company.Accounts.Where(a => a.Type is AccountType.Bank or AccountType.CreditCard).Select(a => a.Name).ToHashSet();
        var all = company.Entries.Where(e => e.Date <= asOf).SelectMany(e => e.Lines.Where(l => money.Contains(l.Account)).Select(l => (Entry: e, Line: l))).ToList();
        var checkedUp = all.Where(x => x.Line.Cleared == true).GroupBy(x => x.Line.Account).ToDictionary(g => g.Key, g => g.Max(x => x.Entry.Date));
        return [.. all.Where(x => x.Line.Cleared != true && checkedUp.TryGetValue(x.Line.Account, out var last) && last >= asOf.AddDays(-LateDays - 30))];
    }
}
