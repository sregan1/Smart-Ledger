using System.Globalization;
using System.Text.RegularExpressions;

namespace SmartLedger.Core;

/// <param name="Name">With its parents, such as "Office:Postage".</param>
/// <param name="Cents">What QuickBooks says its balance is.  Positive for a debit.</param>
public record OldAccount(string Name, string Number, AccountType Type, SystemRole Role, long Cents, bool IsHidden);
/// <param name="DueDays">From its payment terms.  Empty when it has none, or they aren't a number of days.</param>
public record OldPerson(string Name, string Company, string Contact, string Email, string Phone, string Address, string Terms, int? DueDays, bool Is1099, bool IsHidden);
public record OldService(string Name, string Description, decimal Rate, string Account, bool IsHidden);
/// <summary>QuickBooks' own record of which invoice or bill a payment or credit paid.</summary>
public record OldLink(string PaidKey, string OwedKey, long Cents);

/// <summary>Everything read from a QuickBooks portable company file, or from what QuickBooks Online exports.</summary>
/// <param name="Links">Null when the old books don't say, as with QuickBooks Online, so they're worked out.</param>
/// <param name="Deposited">Payments that went to the bank in a deposit, and when.</param>
public partial record OldCompany(IReadOnlyList<OldAccount> Accounts, IReadOnlyList<OldPerson> Customers, IReadOnlyList<OldPerson> Vendors, IReadOnlyList<OldService> Services,
    IReadOnlyList<OldEntry> Entries, IReadOnlyList<OldLink>? Links, IReadOnlyDictionary<string, DateOnly> Deposited)
{
    /// <summary>What was compared with QuickBooks Online's own reports, in words.  Null for a portable file.</summary>
    public IReadOnlyList<string>? Checks { get; init; }

    /// <summary>Entries from a portable file are numbered differently from a report's, so their keys start differently.</summary>
    public const char KeyStart = '@';

    private static readonly Dictionary<string, AccountType> AccountTypes = new()
    {
        ["0"] = AccountType.Bank, ["1"] = AccountType.AccountsReceivable, ["2"] = AccountType.OtherCurrentAsset, ["3"] = AccountType.FixedAsset, ["4"] = AccountType.OtherCurrentAsset,
        ["5"] = AccountType.AccountsPayable, ["6"] = AccountType.CreditCard, ["7"] = AccountType.CurrentLiability, ["8"] = AccountType.LongTermLiability, ["9"] = AccountType.Equity,
        ["10"] = AccountType.Income, ["11"] = AccountType.CostOfServices, ["12"] = AccountType.Expense, ["13"] = AccountType.OtherIncome, ["14"] = AccountType.OtherExpense,
    };
    /// <summary>Estimates and purchase orders.  They never change a balance.</summary>
    private const string NotPosting = "15";

    private static readonly Dictionary<string, SystemRole> Roles = new()
    {
        ["1"] = SystemRole.OpeningBalanceEquity, ["2"] = SystemRole.AccountsReceivable, ["5"] = SystemRole.UndepositedFunds, ["7"] = SystemRole.UncategorizedExpense, ["8"] = SystemRole.RetainedEarnings,
    };

    /// <summary>The same words the Journal report uses, so both ways of importing follow the same rules.</summary>
    private static readonly Dictionary<string, string> TypeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CC_CHARGE"] = "Credit Card Charge", ["CC_CREDIT"] = "Credit Card Credit", ["DEPOSIT"] = "Deposit", ["CHECK"] = "Check", ["REFUND_CHECK"] = "Check", ["INVOICE"] = "Invoice",
        ["SALES_RECEIPT"] = "Sales Receipt", ["CREDIT_MEMO"] = "Credit Memo", ["PAYMENT"] = "Payment", ["JOURNAL"] = "General Journal", ["BILL"] = "Bill", ["ITEM_RECEIPT"] = "Item Receipt", ["VENDOR_CREDIT"] = "Bill Credit",
        ["BILL_PAYMENT_CHECK"] = "Bill Pmt -Check", ["EFT_BILL_PAYMENT"] = "Bill Pmt -Check", ["BILL_PAYMENT_CC"] = "Bill Pmt -CCard", ["SALES_TAX_PAYMENT_CHECK"] = "Sales Tax Payment", ["AR_REFUND_CC"] = "CCard Refund",
        ["PAYCHECK"] = "Paycheck", ["PAYROLL_LIAB_CHECK"] = "Liability Check", ["EFP_LIAB_CHECK"] = "Liability Check", ["YTD_ADJ"] = "YTD Adjust", ["LIAB_ADJ"] = "Liability Adjust", ["CHARGE"] = "Statement Charge",
        ["TRANSFER"] = "Transfer", ["INVENTORY_ADJ"] = "Inventory Adjust", ["BUILD_ASSEMBLY"] = "Build Assembly",
    };
    private static readonly string[] PaidWith = ["payment", "creditmemo", "billpmtcheck", "billpmtccard", "billcredit"], CanBeOwed = ["invoice", "statementcharge", "bill"];

    /// <summary>Reads the whole file, and refuses it unless every transaction balances and every account ends at the balance QuickBooks has for it.</summary>
    public static OldCompany Read(byte[] bytes)
    {
        PortableFile file;
        try { file = new(bytes); }
        // A file made to confuse the reader ends up here.
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException) { throw PortableFile.Unreadable("it's damaged"); }

        // Accounts.
        var inside = file.Read("abmc_account_internal", ["account_id", "ending_balance_amt"], "special_type").ToDictionary(r => r[0]);
        var rows = file.Read("abmc_account_user", ["account_id", "name", "parent_id", "type", "account_num"], "is_hidden_bool").ToDictionary(r => r[0]);
        var accounts = new Dictionary<string, OldAccount>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, r) in rows.Where(r => r.Value[3] != NotPosting))
        {
            if (!AccountTypes.TryGetValue(r[3], out var type)) throw PortableFile.Unreadable("it has a kind of account that isn't known here");
            var (name, had) = (FullName(rows, id, 1, 2), inside.GetValueOrDefault(id));
            var unique = name;
            for (var n = 2; !taken.Add(unique); n++) unique = $"{name} ({n})";
            accounts[id] = new(unique, r[4], type, Roles.GetValueOrDefault(had?[2] ?? ""), Cents(had?[1] ?? ""), IsTrue(r[5]));
        }

        // Customers, vendors, and everyone else share one set of numbers.
        var terms = Optional("abmc_terms", ["terms_id", "name", "standard_due_days", "terms_type"]).ToDictionary(r => r[0]);
        var contacts = Optional("abmc_contacts", ["name_id", "expired_date", "company_name", "first_name", "last_name", "telephone_num1", "email", "address_line1", "address_line2", "address_line3", "address_line4", "address_line5", "city", "state", "postal_code"])
            .Where(r => r[1] == "").GroupBy(r => r[0]).ToDictionary(g => g.Key, g => g.First());
        var channels = Optional("abmc_contacts_info", ["name_id", "channel_category_id", "field_value", "is_deleted_bool"]).Where(r => !IsTrue(r[3]) && r[2] != "").GroupBy(r => (r[0], r[1])).ToDictionary(g => g.Key, g => g.First()[2]);
        var customerRows = file.Read("abmc_customer_user", ["customer_id", "name", "parent_id"], "terms_id", "is_hidden_bool").ToDictionary(r => r[0]);
        var vendorRows = file.Read("abmc_vendor_user", ["vendor_id", "name", "parent_id"], "terms_id", "is_hidden_bool", "is_1099_vendor_bool").ToDictionary(r => r[0]);
        var otherRows = Optional("abmc_other_user", ["other_id", "name", "parent_id"]).ToDictionary(r => r[0]);
        var names = new Dictionary<string, string>();
        foreach (var list in new[] { customerRows, vendorRows, otherRows }) foreach (var id in list.Keys) names[id] = FullName(list, id, 1, 2);
        OldPerson Person(string[] r)
        {
            var (c, term) = (contacts.GetValueOrDefault(r[0]), terms.GetValueOrDefault(r[3]));
            string Of(int i) => c?[i] ?? "";
            string Channel(params string[] kinds) => kinds.Select(k => channels.GetValueOrDefault((r[0], k))).FirstOrDefault(v => v is not null) ?? "";
            var (name, company) = (names[r[0]], Of(2));
            var town = $"{Of(12)}{(Of(12) != "" && Of(13) != "" ? ", " : "")}{Of(13)} {Of(14)}".Trim();
            // The first lines are usually the name again, which goes above the address anyway.
            var address = Enumerable.Range(7, 5).Select(Of).Where(l => l != "").SkipWhile(l => l.Equals(name, StringComparison.OrdinalIgnoreCase) || l.Equals(company, StringComparison.OrdinalIgnoreCase)).ToList();
            if (town != "" && !address.Any(l => Of(12) != "" && l.Contains(Of(12), StringComparison.OrdinalIgnoreCase) && (Of(14) == "" || l.Contains(Of(14), StringComparison.Ordinal)))) address.Add(town);
            return new(name, company, $"{Of(3)} {Of(4)}".Trim(), Of(6) is { Length: > 0 } mail ? mail : Channel("9"), Of(5) is { Length: > 0 } phone ? phone : Channel("1", "2"), string.Join("\n", address),
                term?[1] ?? "", term is not null && term[3] is "" or "0" && int.TryParse(term![2], NumberStyles.None, CultureInfo.InvariantCulture, out var days) && days <= 365 ? days : null, r.Length > 5 && IsTrue(r[5]), IsTrue(r[4]));
        }

        // What was sold.  Type 0 is a service and 5 an other charge; the rest are goods, groups, discounts, and taxes.
        var itemRows = Optional("abmc_item_user", ["item_id", "name", "parent_id", "item_type", "post_account_id", "sales_price_amt", "description", "is_hidden_bool"]).ToDictionary(r => r[0]);
        var services = itemRows.Values.Where(r => r[3] is "0" or "5" && accounts.ContainsKey(r[4])).Select(r => new OldService(FullName(itemRows, r[0], 1, 2), r[6], Number(r[5]) is { } rate && Fits(rate) ? rate : 0, accounts[r[4]].Name, IsTrue(r[7]))).ToList();

        // Transactions.
        var typeNames = file.Read("abmc_lookup_txn_type", ["id", "name"]).ToDictionary(r => r[0], r => r[1]);
        static bool Posts(string table) => !table.Contains("audit", StringComparison.OrdinalIgnoreCase) && !table.Contains("estimate", StringComparison.OrdinalIgnoreCase) && !table.Contains("purchase_order", StringComparison.OrdinalIgnoreCase) && !table.Contains("sales_order", StringComparison.OrdinalIgnoreCase);
        var heads = new Dictionary<string, string[]>();
        foreach (var table in file.Tables.Where(t => t.EndsWith("_header", StringComparison.OrdinalIgnoreCase) && Posts(t) && file.Has(t, "transaction_id")))
            foreach (var r in file.Read(table, ["transaction_id"], "doc_num", "memo", "due_date", "customer_id", "vendor_id", "other_id", "exchange_rate")) heads.TryAdd(r[0], r);
        var lines = new Dictionary<string, List<string[]>>();
        foreach (var table in file.Tables.Where(t => t.EndsWith("_lineitem", StringComparison.OrdinalIgnoreCase) && Posts(t) && file.Has(t, "transaction_id", "account_id", "amount_amt", "transaction_date", "transaction_view_type")))
            foreach (var r in file.Read(table, ["transaction_id", "account_id", "amount_amt", "transaction_date", "transaction_view_type"], "is_source_bool", "txn_line_order", "target_id", "is_no_post_bool", "is_memorized_transaction_bool",
                "customer_id", "vendor_id", "other_id", "doc_num", "memo", "due_date", "quantity_qnty", "unit_price_amt", "cleared_type", "item_id"))
            {
                if (IsTrue(r[8]) || IsTrue(r[9])) continue;
                if (!lines.TryGetValue(r[0], out var list)) lines[r[0]] = list = [];
                list.Add(r);
            }

        var (entries, ends) = (new List<OldEntry>(), accounts.Keys.ToDictionary(k => k, _ => 0L));
        string NameOf(string[] r, int from) => Enumerable.Range(from, 3).Select(i => names.GetValueOrDefault(r[i])).FirstOrDefault(n => n is not null) ?? "";
        foreach (var (id, list) in lines)
        {
            var sorted = list.OrderByDescending(r => IsTrue(r[5])).ThenBy(r => Order(r[6])).ThenBy(r => Order(r[7])).ToList();
            var (first, head) = (sorted[0], heads.GetValueOrDefault(id));
            if (!DateOnly.TryParseExact(first[3].Length >= 10 ? first[3][..10] : "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) throw PortableFile.Unreadable("one of its dates isn't clear");
            if (head is not null && Number(head[7]) is { } rate && rate is not (0 or 1)) throw PortableFile.Unreadable("it uses more than one currency");
            var whose = head is null ? "" : NameOf(head, 4);
            if (whose == "") whose = NameOf(first, 10);
            var result = new List<OldLine>();
            foreach (var r in sorted)
            {
                var cents = Cents(r[2]);
                if (!accounts.TryGetValue(r[1], out var account)) { if (cents != 0) throw PortableFile.Unreadable("one of its transactions uses an account that isn't listed"); continue; }
                ends[r[1]] += cents;
                if (cents == 0) continue;
                var (quantity, price) = (Number(r[16]), Number(r[17]));
                var exact = quantity is { } q && price is { } p && q != 0 && Fits(q) && Fits(p) && Math.Abs(Money.Extend(Money.ToE4(q), Money.ToE4(p))) == Math.Abs(cents);
                var memo = r[14] != "" ? r[14] : itemRows.GetValueOrDefault(r[19])?[1] ?? "";
                result.Add(new(account.Name, cents, Hide(memo), NameOf(r, 10) is { Length: > 0 } own ? own : whose, exact ? Math.Abs(quantity!.Value) : null, exact ? Math.Abs(price!.Value) : null, r[18] is "2" or "3"));
            }
            if (result.Sum(l => l.Cents) != 0) throw PortableFile.Unreadable($"its transaction from {date:MMMM d, yyyy} doesn't balance");
            var type = typeNames.GetValueOrDefault(first[4]) ?? "";
            var due = head?[3] is { Length: >= 10 } text ? text : sorted.Select(r => r[15]).FirstOrDefault(t => t.Length >= 10) ?? "";
            entries.Add(new($"{KeyStart}{id}", TypeNames.GetValueOrDefault(type) ?? (type == "" ? "Other" : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(type.Replace('_', ' ').ToLowerInvariant())), date,
                head?[1] is { Length: > 0 } number ? number : first[13], whose, Hide(head?[2] is { Length: > 0 } said ? said : first[14]),
                DateOnly.TryParseExact(due.Length >= 10 ? due[..10] : "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var on) ? on : null, result, ""));
        }
        if (entries.Count == 0) throw PortableFile.Unreadable("there are no transactions in it");
        var off = accounts.Where(a => ends[a.Key] != a.Value.Cents).ToList();
        if (off.Count > 0) throw PortableFile.Unreadable($"{(off.Count == 1 ? "an account doesn't" : $"{off.Count} accounts don't")} add up to the balance QuickBooks has, starting with {off[0].Value.Name}");

        // Which payment paid what.  Each link is stored from both ends.
        var types = entries.ToDictionary(e => e.Key, e => (Type: OldBooks.TypeOf(e.Type), e.Date));
        var (links, deposited) = (new Dictionary<(string, string), long>(), new Dictionary<string, DateOnly>());
        foreach (var r in Optional("abmc_transaction_link", ["transaction_id", "transaction_2_id", "amount_amt", "is_memorized_transaction_bool"]).Where(r => !IsTrue(r[3])))
        {
            var (one, two) = ($"{KeyStart}{r[0]}", $"{KeyStart}{r[1]}");
            if (!types.TryGetValue(one, out var a) || !types.TryGetValue(two, out var b)) continue;
            if (PaidWith.Contains(a.Type) && CanBeOwed.Contains(b.Type)) links[(one, two)] = links.GetValueOrDefault((one, two)) + Math.Abs(Cents(r[2]));
            else if (b.Type == "deposit") deposited.TryAdd(one, b.Date);
        }

        return new([.. accounts.Values.OrderBy(a => a.Type).ThenBy(a => a.Number, StringComparer.Ordinal).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)],
            [.. customerRows.Values.Select(Person).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)], [.. vendorRows.Values.Select(Person).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)],
            [.. services.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)], [.. entries.OrderBy(e => e.Date).ThenBy(e => Order(e.Key[1..]))], [.. links.Where(l => l.Value != 0).Select(l => new OldLink(l.Key.Item1, l.Key.Item2, l.Value))], deposited);

        List<string[]> Optional(string table, string[] columns) => file.Has(table, columns[0]) ? file.Read(table, [columns[0]], columns[1..]) : [];
    }

    private static bool IsTrue(string text) => text is not ("" or "0");
    private static long Order(string text) => long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : 0;
    private static decimal? Number(string text) => text == "" ? null : decimal.TryParse(text, NumberStyles.Number | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var n) ? n : throw PortableFile.Unreadable("one of its amounts isn't a number");
    private static long Cents(string text)
    {
        var amount = Number(text) ?? 0;
        return decimal.Round(amount, 2) == amount && Math.Abs(amount) < 1_000_000_000_000m ? Money.ToCents(amount) : throw PortableFile.Unreadable("one of its amounts isn't in whole cents");
    }
    private static bool Fits(decimal n) => decimal.Round(n, 4) == n && Math.Abs(n) < 1_000_000m;

    private static string FullName(Dictionary<string, string[]> list, string id, int name, int parent)
    {
        var parts = new List<string>();
        for (var at = id; list.TryGetValue(at, out var row) && parts.Count < 10; at = row[parent]) parts.Insert(0, Hide(row[name]));
        return string.Join(":", parts);
    }

    [GeneratedRegex(@"(?<!\d)\d(?:[ -]?\d){12,18}(?!\d)")]
    private static partial Regex LongNumber();

    /// <summary>People sometimes name an account after a whole card number.  Keep only the last four digits, and never store the rest.</summary>
    internal static string Hide(string text) => LongNumber().Replace(text, m =>
    {
        var digits = m.Value.Where(char.IsDigit).Select(c => c - '0').Reverse().ToList();
        var sum = digits.Select((d, i) => i % 2 == 0 ? d : d * 2 > 9 ? d * 2 - 9 : d * 2).Sum();
        return sum % 10 != 0 ? m.Value : $"{(m.Index == 0 ? "Card" : "card")} ending {string.Concat(Enumerable.Reverse(digits.Take(4)))}";
    });
}
