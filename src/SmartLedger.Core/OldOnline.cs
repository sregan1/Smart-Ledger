using System.Globalization;
using System.Text.RegularExpressions;

namespace SmartLedger.Core;

/// <summary>One sheet from an exported file, as plain text: dates as month/day/year, and amounts with a decimal point.</summary>
/// <param name="Name">The file's name, which usually says what the report is.</param>
public record OnlineSheet(string Name, IReadOnlyList<string[]> Rows);

/// <summary>
/// Reads the Excel files QuickBooks Online exports: the Journal for every transaction, and the Balance Sheet, the Profit
/// and Loss, and the lists around it.  The reports say what kind each account is, and they're the proof: unless the
/// Journal adds up to what they show, to the cent, nothing is used.
/// </summary>
public static partial class OldOnline
{
    /// <summary>A report gives its transactions no lasting number, so these are told apart from a portable file's and a Desktop report's.</summary>
    public const char KeyStart = '~';

    private enum Kind { Unknown, Journal, BalanceSheet, ProfitAndLoss, Accounts, Customers, Vendors, Services }
    private sealed record Sheet(Kind Kind, string Name, IReadOnlyList<string[]> Rows, int Top);
    /// <param name="Name">With its parents, as "Office:Postage".</param>
    private sealed record Listed(string Name, AccountType Type, long Cents);

    /// <summary>The headings on the Balance Sheet and the Profit and Loss, and the types on the Account List.</summary>
    private static readonly Dictionary<string, AccountType> Types = new()
    {
        ["bank"] = AccountType.Bank, ["bankaccount"] = AccountType.Bank, ["accountsreceivable"] = AccountType.AccountsReceivable, ["accountsreceivablear"] = AccountType.AccountsReceivable,
        ["othercurrentasset"] = AccountType.OtherCurrentAsset, ["fixedasset"] = AccountType.FixedAsset, ["otherasset"] = AccountType.OtherCurrentAsset,
        ["accountspayable"] = AccountType.AccountsPayable, ["accountspayableap"] = AccountType.AccountsPayable, ["creditcard"] = AccountType.CreditCard, ["othercurrentliability"] = AccountType.CurrentLiability,
        ["longtermliability"] = AccountType.LongTermLiability, ["equity"] = AccountType.Equity, ["income"] = AccountType.Income, ["costofgoodssold"] = AccountType.CostOfServices, ["costofsale"] = AccountType.CostOfServices,
        ["expense"] = AccountType.Expense, ["otherincome"] = AccountType.OtherIncome, ["otherexpense"] = AccountType.OtherExpense,
    };

    /// <summary>The same words QuickBooks Desktop uses, so every way of importing follows the same rules.</summary>
    private static readonly Dictionary<string, string> TypeNames = new()
    {
        ["journalentry"] = "General Journal", ["billpaymentcheck"] = "Bill Pmt -Check", ["billpayment"] = "Bill Pmt -Check", ["billpaymentcreditcard"] = "Bill Pmt -CCard", ["creditcardpayment"] = "Transfer",
        ["payrollcheck"] = "Paycheck", ["creditcardexpense"] = "Credit Card Charge", ["salesreceipts"] = "Sales Receipt", ["refundreceipt"] = "Refund", ["charge"] = "Statement Charge",
    };

    private static LedgerException Refuse(string why) => new($"Smart Ledger can't use these files, because {why}  Nothing was changed.");

    public static OldCompany Read(IReadOnlyList<OnlineSheet> files)
    {
        var sheets = files.Select(Sort).ToList();
        List<Sheet> Of(Kind kind) => [.. sheets.Where(s => s.Kind == kind)];
        if (Of(Kind.Journal) is not [var journal]) throw Refuse(Of(Kind.Journal).Count == 0 ? "the Journal isn't one of them.  In QuickBooks Online, choose the gear, then Export data, and include the Journal." : "there's more than one Journal.  Export one Journal for all dates.");
        if (Of(Kind.BalanceSheet).Count == 0) throw Refuse("the Balance Sheet isn't one of them, and it's how Smart Ledger checks that nothing is missing.  In QuickBooks Online, choose the gear, then Export data, and include the Balance Sheet.");

        var book = OldBooks.Read([.. journal.Rows]);
        if (book.Entries.Count == 0) throw Refuse("the Journal doesn't have the columns it needs: date, transaction type, account, debit, and credit.");
        if (book.Entries.FirstOrDefault(e => e.Problem != "") is { } bad) throw Refuse($"one {(bad.Type == "" ? "transaction" : bad.Type.ToLowerInvariant())}{(bad.Date == default ? "" : $" from {bad.Date:MMMM d, yyyy}")} in the Journal isn't clear.  {bad.Problem}");

        // With account numbers turned on, they're part of every name.
        var spelled = book.Entries.SelectMany(e => e.Lines).Select(l => l.Account).Distinct().ToList();
        var numbered = spelled.Count(n => Number().IsMatch(n)) * 2 > spelled.Count;
        string Plain(string name) => OldCompany.Hide(string.Join(":", name.Split(':').Select(p => Spaces().Replace(numbered ? Number().Replace(p.Trim(), "") : p, " ").Trim())));
        static string KeyOf(string plain) => plain.ToLowerInvariant();

        // What kind each account is: the Account List says so outright, and otherwise it's the heading it's under.
        var (types, names, numbers) = (new Dictionary<string, AccountType>(), new Dictionary<string, string>(), new Dictionary<string, string>());
        var roles = new Dictionary<string, SystemRole>();
        void Know(string name, AccountType type) { if (types.TryAdd(KeyOf(name), type)) names.TryAdd(KeyOf(name), name); }
        foreach (var list in Of(Kind.Accounts))
            foreach (var r in Table(list))
            {
                var name = Plain(r("fullname", "accountfullname", "accountname", "account", "name"));
                if (name == "" || !Types.TryGetValue(One(r("type", "accounttype")), out var type)) continue;
                Know(name, type);
                if (r("account#", "accountnumber", "number", "accountno") is { Length: > 0 and <= 20 } number) numbers[KeyOf(name)] = number;
                if (RoleOf(r("detailtype")) is not SystemRole.None and var role) roles[KeyOf(name)] = role;
            }
        var reports = Of(Kind.BalanceSheet).Concat(Of(Kind.ProfitAndLoss)).Select(s => (Sheet: s, Rows: Listing(s, Plain))).ToList();
        foreach (var row in reports.SelectMany(r => r.Rows)) Know(row.Name, row.Type);

        // A newer Journal can leave out the parents.
        var leaves = names.Values.GroupBy(n => KeyOf(n.Split(':')[^1])).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
        var found = new Dictionary<string, string>();
        foreach (var s in spelled)
        {
            var plain = Plain(s);
            var name = names.GetValueOrDefault(KeyOf(plain)) ?? leaves.GetValueOrDefault(KeyOf(plain)) ?? plain;
            found[s] = name;
            if (numbered && Number().Match(s.Split(':')[^1].Trim()) is { Success: true } m) numbers.TryAdd(KeyOf(name), m.Groups["number"].Value);
            if (types.ContainsKey(KeyOf(name))) continue;
            // A sub-account is always the same kind as its parent.
            for (var at = name.LastIndexOf(':'); at > 0; at = name.LastIndexOf(':', at - 1)) if (types.TryGetValue(KeyOf(name[..at]), out var same)) { Know(name, same); break; }
        }
        var strange = found.Values.Distinct().Where(n => !types.ContainsKey(KeyOf(n))).ToList();
        if (strange.Count > 0) throw Refuse($"they don't say what kind of account {(strange.Count == 1 ? $"{strange[0]} is" : $"{string.Join(", ", strange.Take(5))}{(strange.Count > 5 ? $", and {strange.Count - 5} more" : "")} are")}.  In QuickBooks Online, choose Reports, then Account List, export it to Excel, and include it too.");

        // The transactions.
        var entries = new List<OldEntry>();
        foreach (var e in book.Entries)
        {
            var lines = e.Lines.Select(l => l with { Account = found[l.Account], Name = OldCompany.Hide(l.Name != "" ? l.Name : e.Name), Memo = OldCompany.Hide(l.Memo) }).ToList();
            // Using a credit on an invoice is recorded as a payment of nothing.
            if (lines.GroupBy(l => (KeyOf(l.Account), l.Name)).All(g => g.Sum(l => l.Cents) == 0)) continue;
            AccountType TypeOf(OldLine l) => types[KeyOf(l.Account)];
            // The account it was paid from, or what's owed, comes first, the way QuickBooks Desktop has it.
            var type = OldBooks.TypeOf(e.Type);
            var first = lines.FindIndex(l => type is "invoice" or "creditmemo" ? TypeOf(l) == AccountType.AccountsReceivable : type is "bill" or "vendorcredit" ? TypeOf(l) == AccountType.AccountsPayable : type is not "journalentry" && TypeOf(l) is AccountType.Bank or AccountType.CreditCard);
            if (first > 0) { var line = lines[first]; lines.RemoveAt(first); lines.Insert(0, line); }
            var word = type is "expense" or "expenditure" ? (TypeOf(lines[0]) == AccountType.CreditCard ? "Credit Card Charge" : "Check") : TypeNames.GetValueOrDefault(type, e.Type);
            entries.Add(e with { Key = KeyStart + e.Key, Type = word, Name = OldCompany.Hide(e.Name), Memo = OldCompany.Hide(e.Memo), Lines = lines });
        }
        if (entries.Count == 0) throw Refuse("there are no transactions in the Journal.");
        entries = [.. entries.OrderBy(e => e.Date)];

        // The proof.
        var checks = new List<string>();
        foreach (var (sheet, rows) in reports) checks.Add(Check(sheet, rows));

        var ends = entries.SelectMany(e => e.Lines).GroupBy(l => KeyOf(l.Account)).ToDictionary(g => g.Key, g => g.Sum(l => l.Cents));
        var accounts = names.Select(n => new OldAccount(n.Value, numbers.GetValueOrDefault(n.Key, ""), types[n.Key], roles.GetValueOrDefault(n.Key) is not SystemRole.None and var role ? role : RoleOf(n.Value), ends.GetValueOrDefault(n.Key), n.Value.EndsWith("(deleted)", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(a => a.Type).ThenBy(a => a.Number, StringComparer.Ordinal).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return new(accounts, People(Of(Kind.Customers), "customer"), People(Of(Kind.Vendors), "vendor"), Services(), entries, null, Deposited(entries, [.. accounts.Where(a => a.Role == SystemRole.UndepositedFunds).Select(a => a.Name)])) { Checks = checks };

        string Check(Sheet sheet, List<Listed> rows)
        {
            var isBalance = sheet.Kind == Kind.BalanceSheet;
            var title = isBalance ? "Balance Sheet" : "Profit and Loss";
            var (from, to) = Period(sheet, title, entries[0].Date, entries[^1].Date);
            var when = isBalance ? $"for {to:MMMM d, yyyy}" : $"for {from:MMMM d, yyyy} to {to:MMMM d, yyyy}";
            var isCash = sheet.Rows.SelectMany(r => r).Any(c => c.Contains("cash basis", StringComparison.OrdinalIgnoreCase) && Footer().IsMatch(c.Trim()));
            if (isCash && !isBalance) return $"The {title} {when} is on the cash basis, and the Journal isn't, so its totals weren't compared.";
            bool Counts(AccountType t) => AccountRules.IsProfitAndLoss(t) != isBalance && (!isCash || t is AccountType.Bank or AccountType.CreditCard or AccountType.FixedAsset or AccountType.LongTermLiability);

            var sums = entries.Where(e => e.Date <= to && (isBalance || e.Date >= from)).SelectMany(e => e.Lines).GroupBy(l => KeyOf(l.Account)).ToDictionary(g => g.Key, g => g.Sum(l => l.Cents));
            var there = new Dictionary<string, long>();
            foreach (var r in rows.Where(r => Counts(r.Type))) there[Kept(KeyOf(r.Name))] = there.GetValueOrDefault(Kept(KeyOf(r.Name))) + (AccountRules.IsDebitNormal(r.Type) ? r.Cents : -r.Cents);
            var here = new Dictionary<string, long>();
            foreach (var (key, cents) in sums)
            {
                // Each year's profit is part of equity, though nothing is ever posted there.
                if (isBalance && AccountRules.IsProfitAndLoss(types[key])) { if (!isCash) here[Profit] = here.GetValueOrDefault(Profit) + cents; continue; }
                if (!Counts(types[key])) continue;
                // A report with its sub-accounts folded away shows them as part of the parent.
                var place = Kept(key);
                for (var at = key.LastIndexOf(':'); at > 0 && !there.ContainsKey(place); at = key.LastIndexOf(':', at - 1)) if (there.ContainsKey(key[..at])) place = key[..at];
                here[place] = here.GetValueOrDefault(place) + cents;
            }
            var off = there.Keys.Union(here.Keys).Where(k => there.GetValueOrDefault(k) != here.GetValueOrDefault(k)).Order(StringComparer.Ordinal).ToList();
            if (off.Count > 0)
            {
                string Say(long cents) => Money.Format(types.TryGetValue(off[0], out var t) && AccountRules.IsDebitNormal(t) ? cents : -cents);
                throw Refuse($"the Journal doesn't agree with the {title} {when}.  {(off.Count == 1 ? "One account is" : $"{off.Count} accounts are")} different, starting with {(off[0] == Profit ? "profit and Retained Earnings" : names.GetValueOrDefault(off[0], off[0]))}: {Say(here.GetValueOrDefault(off[0]))} in the Journal, and {Say(there.GetValueOrDefault(off[0]))} there.  Export them again on the same day, with all dates for the Journal.");
            }
            return $"The Journal matches the {title} {when}, in every {(isCash ? "bank account, card, loan, and fixed asset.  It's on the cash basis, so the rest wasn't compared" : "account")}.";
        }

        // Profit that's been kept is one amount here, whichever years it came from.
        string Kept(string key) => key == Profit || (types.GetValueOrDefault(key) == AccountType.Equity && (roles.GetValueOrDefault(key) == SystemRole.RetainedEarnings || RoleOf(key) == SystemRole.RetainedEarnings)) ? Profit : key;

        List<OldService> Services()
        {
            var sold = entries.Where(e => OldBooks.TypeOf(e.Type) is "invoice" or "salesreceipt").SelectMany(e => e.Lines).Where(l => types[KeyOf(l.Account)] == AccountType.Income).GroupBy(l => l.Account).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key
                ?? names.Where(n => types[n.Key] == AccountType.Income).Select(n => n.Value).FirstOrDefault();
            var list = new List<OldService>();
            foreach (var r in Of(Kind.Services).SelectMany(Table))
            {
                var name = OldCompany.Hide(r("productservicename", "productservicefullname", "productservice", "itemname", "name"));
                // Goods, groups, and headings aren't services.
                if (name == "" || One(r("type", "itemtype", "productservicetype")) is not ("" or "service" or "noninventory")) continue;
                var account = Plain(r("incomeaccount", "salesaccount")) is { Length: > 0 } said && names.GetValueOrDefault(KeyOf(said)) is { } real ? real : sold;
                if (account is null) break;
                list.Add(new(name, OldCompany.Hide(r("salesdescription", "description", "memodescription")), BankFiles.ReadAmount(r("salesprice", "salespricerate", "price", "rate")) is { } cents and > 0 ? Money.FromCents(cents) : 0, account, name.EndsWith("(deleted)", StringComparison.OrdinalIgnoreCase)));
            }
            return [.. list.DistinctBy(s => s.Name, StringComparer.OrdinalIgnoreCase).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)];
        }
    }

    private const string Profit = "\u0001profit";

    /// <summary>Which payments went to the bank.  QuickBooks doesn't say, so each line of a deposit takes the earliest payment of the same amount from the same customer.</summary>
    private static Dictionary<string, DateOnly> Deposited(List<OldEntry> entries, HashSet<string> drawer)
    {
        var went = new Dictionary<string, DateOnly>();
        var waiting = new List<(OldEntry Entry, long Cents)>();
        foreach (var e in entries.OrderBy(e => e.Date).ThenBy(e => OldBooks.TypeOf(e.Type) == "deposit"))
        {
            if (OldBooks.TypeOf(e.Type) is "payment" or "salesreceipt") { if (e.Lines.Where(l => drawer.Contains(l.Account)).Sum(l => l.Cents) is > 0 and var cents) waiting.Add((e, cents)); continue; }
            if (OldBooks.TypeOf(e.Type) != "deposit") continue;
            foreach (var line in e.Lines.Where(l => l.Cents < 0 && drawer.Contains(l.Account)))
            {
                var same = waiting.FindIndex(w => w.Cents == -line.Cents && string.Equals(w.Entry.Name, line.Name, StringComparison.OrdinalIgnoreCase));
                if (same < 0) same = waiting.FindIndex(w => w.Cents == -line.Cents);
                if (same < 0) continue;
                went[waiting[same].Entry.Key] = e.Date;
                waiting.RemoveAt(same);
            }
            // Some versions show what came out of Undeposited Funds as one amount.
            if (waiting.Count > 0 && e.Lines.Where(l => l.Cents < 0 && drawer.Contains(l.Account)).ToList() is [var only] && waiting.Where(w => w.Entry.Date <= e.Date).ToList() is { Count: > 1 } all && all.Sum(w => w.Cents) == -only.Cents && !went.ContainsValue(e.Date))
                foreach (var w in all) { went[w.Entry.Key] = e.Date; waiting.Remove(w); }
        }
        return went;
    }

    private static List<OldPerson> People(List<Sheet> lists, string what)
    {
        var people = new List<OldPerson>();
        foreach (var r in lists.SelectMany(Table))
        {
            var name = OldCompany.Hide(r($"{what}fullname", what, $"{what}name", "displayname", "name"));
            if (name == "") continue;
            var (street, city, state, zip) = (r("billingaddress", "address", "streetaddress", "billingstreet", "billaddress"), r("city", "billingcity"), r("state", "billingstate", "stateprovince"), r("zip", "zipcode", "billingzip", "postalcode"));
            var town = $"{city}{(city != "" && state != "" ? ", " : "")}{state} {zip}".Trim();
            var address = string.Join("\n", new[] { street.Replace("\r", ""), town != "" && !street.Contains(town, StringComparison.OrdinalIgnoreCase) ? town : "" }.Where(l => l != ""));
            var (terms, contact) = (r("terms"), r("fullname", "contact", "contactname") is { Length: > 0 } full ? full : $"{r("firstname")} {r("lastname")}".Trim());
            people.Add(new(name, r("companyname", "company"), contact == name ? "" : contact, r("email", "emailaddress"), PhoneLabel().Replace(r("phone", "phonenumber", "phonenumbers", "mobile"), "").Split('\n')[0].Trim(), address, terms,
                terms.Equals("Due on receipt", StringComparison.OrdinalIgnoreCase) ? 0 : Net().Match(terms) is { Success: true } net ? int.Parse(net.Groups["days"].Value, CultureInfo.InvariantCulture) : null,
                r("1099tracking", "track1099", "trackpaymentsfor1099", "1099") is { Length: > 0 } t && t.ToLowerInvariant() is not ("no" or "false" or "n" or "0"), name.EndsWith("(deleted)", StringComparison.OrdinalIgnoreCase)));
        }
        return [.. people.DistinctBy(p => p.Name, StringComparer.OrdinalIgnoreCase).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Says what a sheet is from its columns and title, because people rename files.</summary>
    private static Sheet Sort(OnlineSheet file)
    {
        var (rows, heads) = (file.Rows, file.Rows.Take(15).Select(r => r.Select(Head).ToList()).ToList());
        int Row(Func<List<string>, bool> has) => heads.FindIndex(r => has(r));
        bool Any(List<string> r, params string[] names) => names.Any(r.Contains);
        var title = string.Join("\n", rows.Take(6).SelectMany(r => r).Where(c => c.Length <= 200).Append(file.Name)).ToLowerInvariant();
        if (Row(r => Any(r, "date", "transactiondate") && r.Any(h => h.Contains("account")) && r.Contains("debit") && r.Contains("credit")) is >= 0 and var j) return new(Kind.Journal, file.Name, [.. rows.Skip(j)], 0);
        if (Row(r => r.Contains("detailtype") && Any(r, "type", "accounttype")) is >= 0 and var a) return new(Kind.Accounts, file.Name, rows, a);
        if (Row(r => Any(r, "productservice", "productservicename", "productservicefullname")) is >= 0 and var s && !heads[s].Contains("date") && !heads[s].Contains("amount")) return new(Kind.Services, file.Name, rows, s);
        if (Row(r => Any(r, "email", "phone", "phonenumbers", "phonenumber", "emailaddress")) is >= 0 and var p)
        {
            if (Any(heads[p], "vendor", "vendorname", "vendorfullname") || title.Contains("vendor") || title.Contains("supplier")) return new(Kind.Vendors, file.Name, rows, p);
            if (Any(heads[p], "customer", "customername", "customerfullname") || title.Contains("customer")) return new(Kind.Customers, file.Name, rows, p);
        }
        var isDetail = title.Contains("detail") || title.Contains("summary");
        if (title.Contains("balance sheet") && !isDetail && Row(r => r.Contains("date")) < 0) return new(Kind.BalanceSheet, file.Name, rows, 0);
        if ((title.Contains("profit and loss") || title.Contains("profit & loss")) && !isDetail && Row(r => r.Contains("date")) < 0) return new(Kind.ProfitAndLoss, file.Name, rows, 0);
        return new(Kind.Unknown, file.Name, rows, 0);
    }

    /// <summary>Each row of a list, as a way to ask for the first of several headings that has something in it.</summary>
    private static IEnumerable<Func<string[], string>> TableRows(Sheet sheet)
    {
        var heads = sheet.Rows[sheet.Top].Select(Head).ToArray();
        foreach (var row in sheet.Rows.Skip(sheet.Top + 1))
        {
            // The total, and the line that says when the report was made.
            var filled = row.Where(c => c.Trim() != "").ToList();
            if (filled.Count == 0 || filled.Count == 1 && Footer().IsMatch(filled[0]) || filled[0].Trim().Equals("total", StringComparison.OrdinalIgnoreCase)) continue;
            yield return names =>
            {
                foreach (var name in names) for (var i = 0; i < heads.Length && i < row.Length; i++) if (heads[i] == name && row[i].Trim() != "") return row[i].Trim();
                return "";
            };
        }
    }
    private delegate string Cell(params string[] headings);
    private static IEnumerable<Cell> Table(Sheet sheet) => TableRows(sheet).Select(r => new Cell(r));

    /// <summary>The accounts on a Balance Sheet or a Profit and Loss.  A group is anything that has its own total further down.</summary>
    private static List<Listed> Listing(Sheet sheet, Func<string, string> plain)
    {
        var title = sheet.Kind == Kind.BalanceSheet ? "Balance Sheet" : "Profit and Loss";
        var rows = sheet.Rows.Select(r => (Name: r.Select(c => c.Trim()).FirstOrDefault(c => c != "") ?? "", Cells: r)).Where(r => r.Name != "").ToList();
        var start = rows.FindIndex(r => One(r.Name) is "asset" or "bankaccount" or "currentasset" or "income" or "expense" or "ordinaryincomeexpense" or "costofgoodssold" or "liabilitiesandequity" or "otherincome");
        if (start < 0) return [];
        var columns = rows.Skip(start).SelectMany(r => r.Cells.Select((c, i) => (c, i)).Skip(1).Where(x => x.c.Trim() != "" && BankFiles.ReadAmount(x.c) is not null).Select(x => x.i)).Distinct().Order().ToList();
        if (columns.Count == 0) return [];
        var column = columns[0];
        if (columns.Count > 1)
        {
            column = rows.Take(start).SelectMany(r => r.Cells.Select((c, i) => (c, i))).Where(x => x.i > 0 && Head(x.c) == "total").Select(x => x.i).DefaultIfEmpty(-1).Last();
            if (column < 0) throw Refuse($"the {title} has more than one column of amounts.  Show it for one period, with no comparisons, and export it again.");
        }
        var found = new List<Listed>();
        Walk(start, rows.Count, null, "");
        return found;

        void Walk(int from, int to, AccountType? type, string path)
        {
            for (var i = from; i < to; i++)
            {
                var (name, cells) = rows[i];
                var (head, text) = (Head(name), column < cells.Length ? cells[column].Trim() : "");
                long? cents = text == "" ? null : BankFiles.ReadAmount(text) ?? throw Refuse($"the amount beside {name} on the {title} can't be read.");
                var end = rows.FindIndex(i + 1, to - i - 1, r => Head(r.Name) is var t && (t == "total" + head || t == "totalfor" + head));
                if (end > 0)
                {
                    if (type is null) Walk(i + 1, end, Types.TryGetValue(One(name), out var t) ? t : null, "");
                    else
                    {
                        var full = path + plain(name);
                        found.Add(new(full, type.Value, cents ?? 0));
                        Walk(i + 1, end, type, full + ":");
                    }
                    i = end;
                }
                // Outside a group it's worked out, such as gross profit.
                else if (type is not null && cents is { } amount && !Footer().IsMatch(name))
                    found.Add(type == AccountType.Equity && head is "netincome" or "netloss" or "profitfortheyear" ? new("Retained Earnings", AccountType.Equity, amount) : new(path + plain(name), type.Value, amount));
            }
        }
    }

    /// <summary>The dates a report covers, from under its title.</summary>
    private static (DateOnly From, DateOnly To) Period(Sheet sheet, string title, DateOnly first, DateOnly last)
    {
        static DateOnly Last(int year, int month) => new(year, month, DateTime.DaysInMonth(year, month));
        foreach (var cell in sheet.Rows.Take(8).SelectMany(r => r).Select(c => c.Trim()).Where(c => c is { Length: > 3 and < 80 }))
        {
            if (cell.Equals("all dates", StringComparison.OrdinalIgnoreCase)) return (first, last);
            var m = Dates().Match(cell);
            if (m.Success)
            {
                int? Of(string group) => m.Groups[group] is { Success: true } g ? int.Parse(g.Value, CultureInfo.InvariantCulture) : null;
                static int Month(string text) => "janfebmaraprmayjunjulaugsepoctnovdec".IndexOf(text[..3].ToLowerInvariant(), StringComparison.Ordinal) / 3 + 1;
                var isRange = m.Groups["dash"].Success;
                if ((Of("y2") ?? Of("y1")) is not { } end) continue;
                var (begin, m1) = (Of("y1") ?? end, Month(m.Groups["m1"].Value));
                var m2 = m.Groups["m2"].Success ? Month(m.Groups["m2"].Value) : m1;
                try
                {
                    var to = (isRange ? Of("d2") : Of("d1")) is { } day ? new DateOnly(end, m2, day) : Last(end, m2);
                    var from = new DateOnly(begin, m1, Of("d1") ?? 1);
                    return from <= to ? (from, to) : (from.AddYears(-1), to);
                }
                catch (ArgumentOutOfRangeException) { continue; }
            }
            var parts = AsOf().Replace(cell, "").Split(" - ").Select(BankFiles.ReadDate).ToList();
            if (parts.Count is 1 or 2 && parts.All(p => p is not null)) return (parts[0]!.Value, parts[^1]!.Value);
        }
        throw Refuse($"there's no telling which dates the {title} covers.  Export it again with its dates showing under the title.");
    }

    private static SystemRole RoleOf(string name) => Head(name.Split(':')[^1]) switch
    {
        "undepositedfunds" or "paymentstodeposit" => SystemRole.UndepositedFunds,
        "retainedearnings" => SystemRole.RetainedEarnings,
        "openingbalanceequity" => SystemRole.OpeningBalanceEquity,
        "uncategorizedexpense" => SystemRole.UncategorizedExpense,
        "uncategorizedincome" => SystemRole.UncategorizedIncome,
        _ => SystemRole.None,
    };

    private static string Head(string text) => NotHead().Replace(text.ToLowerInvariant(), "");
    /// <summary>"Other Current Liabilities" and "Other Current Liability" are the same.</summary>
    private static string One(string text) => Head(text) switch { var h when h.EndsWith("ies", StringComparison.Ordinal) => h[..^3] + "y", var h when h.EndsWith('s') && !h.EndsWith("ss", StringComparison.Ordinal) => h[..^1], var h => h };

    [GeneratedRegex("[^a-z0-9#]")] private static partial Regex NotHead();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"^(?<number>\d[\d.\-]*)\s+(?=\S)")] private static partial Regex Number();
    [GeneratedRegex(@"^net\s*(?<days>\d{1,3})$", RegexOptions.IgnoreCase)] private static partial Regex Net();
    [GeneratedRegex(@"^\s*(phone|mobile|work)\s*:\s*", RegexOptions.IgnoreCase)] private static partial Regex PhoneLabel();
    [GeneratedRegex(@"GMT\s*[+-]|^(accrual|cash) basis|^(mon|tues|wednes|thurs|fri|satur|sun)day, .+\d:\d\d", RegexOptions.IgnoreCase)] private static partial Regex Footer();
    [GeneratedRegex(@"^as of\s+", RegexOptions.IgnoreCase)] private static partial Regex AsOf();
    private const string MonthName = "(?:jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\\.?";
    [GeneratedRegex($@"^(?:as of\s+)?(?<m1>{MonthName})(?:\s+(?<d1>\d{{1,2}})(?!\d))?(?:,?\s+(?<y1>\d{{4}}))?(?<dash>\s*[-\u2013\u2014]\s*(?:(?<m2>{MonthName})\s*)?(?:(?<d2>\d{{1,2}})(?!\d))?(?:,?\s*(?<y2>\d{{4}}))?)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Dates();
}
