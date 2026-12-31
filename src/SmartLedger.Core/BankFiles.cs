using System.Globalization;
using System.Net;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SmartLedger.Core;

/// <summary>One line from a bank.  Positive cents is money in; negative is money out, including card purchases.</summary>
public record BankFileLine(int Row, DateOnly Date, long Cents, string Description, string CheckNumber, string BankId);
public record BankFileProblem(int Row, string Text, string Reason);
public record BankFile(IReadOnlyList<BankFileLine> Lines, IReadOnlyList<BankFileProblem> Problems, string AccountEnding = "", long? BalanceCents = null, DateOnly? BalanceDate = null);

/// <summary>Which CSV column holds what.  Use either Amount, or MoneyIn and MoneyOut.</summary>
/// <param name="FlipSign">For cards that list purchases as positive numbers.</param>
public record CsvColumns(int? Date = null, int? Description = null, int? Amount = null, int? MoneyIn = null, int? MoneyOut = null, int? CheckNumber = null, bool FlipSign = false)
{
    [JsonIgnore]
    public bool IsComplete => Date is not null && Description is not null && (Amount is not null || MoneyIn is not null || MoneyOut is not null);
}

/// <summary>A CSV file split into column names and rows.  Row numbers match the file's own.</summary>
public record CsvTable(IReadOnlyList<string> Headers, bool HasHeaders, IReadOnlyList<(int Row, string[] Cells)> Rows);

/// <summary>Reads files downloaded from a bank.  Anything unclear is reported, never guessed.</summary>
public static partial class BankFiles
{
    private static readonly string[] DateFormats =
        ["M/d/yyyy", "M/d/yy", "yyyy-M-d", "M-d-yyyy", "M-d-yy", "yyyy/M/d", "yyyyMMdd", "MMM d, yyyy", "MMMM d, yyyy", "d-MMM-yyyy", "d-MMM-yy", "d MMM yyyy", "M/d/yyyy H:mm", "M/d/yyyy H:mm:ss", "M/d/yyyy h:mm tt", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss"];

    public static bool IsOfx(string text) => text.AsSpan(0, Math.Min(text.Length, 4000)).Contains("<OFX>", StringComparison.OrdinalIgnoreCase) || text.TrimStart('\uFEFF', ' ', '\r', '\n').StartsWith("OFXHEADER", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"<STMTTRN>(.*?)(?=</STMTTRN>|<STMTTRN>|</BANKTRANLIST>|</OFX>|\z)", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Transactions();

    /// <summary>Covers OFX, QFX (Quicken), and QBO (QuickBooks), in the old style without closing tags and the newer XML style.</summary>
    public static BankFile ReadOfx(string text)
    {
        var accounts = Values(text, "ACCTID").Distinct().ToList();
        if (accounts.Count > 1) throw new LedgerException("That file covers more than one account.  Download one account at a time.");
        var currency = Values(text, "CURDEF").FirstOrDefault();
        if (currency is not null && !currency.Equals("USD", StringComparison.OrdinalIgnoreCase)) throw new LedgerException($"That file is in {currency}.  Smart Ledger works in US dollars only for now.");

        var lines = new List<BankFileLine>();
        var problems = new List<BankFileProblem>();
        var row = 0;
        foreach (Match match in Transactions().Matches(text))
        {
            row++;
            var block = match.Groups[1].Value;
            string Get(string tag) => Values(block, tag).FirstOrDefault() ?? "";
            var (name, memo) = (Get("NAME"), Get("MEMO"));
            // Banks often cut the name short and repeat it in full in the memo.
            var description = memo.StartsWith(name, StringComparison.OrdinalIgnoreCase) ? memo : memo.Length == 0 || name.StartsWith(memo, StringComparison.OrdinalIgnoreCase) ? name : $"{name} {memo}";
            var posted = Get("DTPOSTED");
            if (posted.Length < 8 || !DateOnly.TryParseExact(posted[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) problems.Add(new(row, description, "The date couldn't be read."));
            else if (ReadAmount(Get("TRNAMT")) is not { } cents) problems.Add(new(row, description, "The amount couldn't be read."));
            else if (cents == 0) problems.Add(new(row, description, "The amount is zero."));
            else lines.Add(new(row, date, cents, Clean(description), Get("CHECKNUM"), Get("FITID")));
        }
        if (row == 0 && !text.Contains("<BANKTRANLIST>", StringComparison.OrdinalIgnoreCase)) throw new LedgerException("No transactions were found in that file.  Download it from your bank again.");

        long? balance = null;
        DateOnly? balanceDate = null;
        var ledger = text.IndexOf("<LEDGERBAL>", StringComparison.OrdinalIgnoreCase);
        if (ledger >= 0)
        {
            balance = ReadAmount(Values(text[ledger..], "BALAMT").FirstOrDefault() ?? "");
            var asOf = Values(text[ledger..], "DTASOF").FirstOrDefault() ?? "";
            if (asOf.Length >= 8 && DateOnly.TryParseExact(asOf[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var on)) balanceDate = on;
        }
        // Only the end of the account number is ever kept.
        return new(lines, problems, accounts.Count == 1 ? accounts[0][^Math.Min(4, accounts[0].Length)..] : "", balance, balanceDate);
    }

    private static IEnumerable<string> Values(string text, string tag) =>
        Regex.Matches(text, $@"<{tag}>([^<\r\n]*)", RegexOptions.IgnoreCase).Select(m => WebUtility.HtmlDecode(m.Groups[1].Value).Trim()).Where(v => v.Length > 0);

    /// <summary>Finds the row that names the columns.  Some banks put a summary above it, and some leave it out.</summary>
    public static CsvTable ReadTable(string text)
    {
        var all = Csv.Parse(text);
        if (all.Count == 0) throw new LedgerException("That file is empty.");
        var header = all.Take(20).ToList().FindIndex(r => r.Any(c => c.Contains("date", StringComparison.OrdinalIgnoreCase)) && r.Length > 1 && !r.Any(c => ReadDate(c) is not null));
        if (header >= 0) return new(all[header], true, [.. all.Skip(header + 1).Select((r, i) => (header + i + 2, r))]);
        if (!all[0].Any(c => ReadDate(c) is not null)) throw new LedgerException("No dates were found in that file.  Choose a QFX, QBO, OFX, or CSV file downloaded from your bank.");
        return new([.. Enumerable.Range(1, all.Max(r => r.Length)).Select(n => $"Column {n}")], false, [.. all.Select((r, i) => (i + 1, r))]);
    }

    /// <summary>A starting point the user can correct.</summary>
    public static CsvColumns Guess(CsvTable table, bool isCard)
    {
        CsvColumns columns;
        if (table.HasHeaders)
        {
            int? Find(params string[] names)
            {
                foreach (var name in names)
                    for (var i = 0; i < table.Headers.Count; i++)
                        if (table.Headers[i].Equals(name, StringComparison.OrdinalIgnoreCase)) return i;
                return null;
            }
            columns = new(Find("Posting Date", "Posted Date", "Post Date", "Date Posted", "Date", "Transaction Date", "Trans. Date", "Trans Date"),
                Find("Description", "Payee", "Name", "Merchant", "Original Description", "Transaction Description", "Details", "Memo"), Find("Amount", "Transaction Amount", "Amount (USD)"),
                Find("Credit", "Credits", "Deposit", "Deposits", "Credit Amount", "Money In", "Paid In"), Find("Debit", "Debits", "Withdrawal", "Withdrawals", "Debit Amount", "Money Out", "Paid Out"),
                Find("Check Number", "Check or Slip #", "Check #", "Check No.", "Check"));
            if (columns.Amount is not null) columns = columns with { MoneyIn = null, MoneyOut = null };
        }
        else
        {
            var sample = table.Rows.Take(20).Select(r => r.Cells).ToList();
            var width = table.Headers.Count;
            bool All(int c, Func<string, bool> test) => sample.All(r => c < r.Length && test(r[c]));
            int? First(Func<string, bool> test, params int?[] except) => Enumerable.Range(0, width).Where(c => !except.Contains(c) && All(c, test)).Select(c => (int?)c).FirstOrDefault();
            var date = First(c => ReadDate(c) is not null);
            var amount = First(c => ReadAmount(c) is not null, date);
            var text = Enumerable.Range(0, width).Where(c => c != date && c != amount).OrderByDescending(c => sample.Sum(r => c < r.Length ? r[c].Length : 0)).Select(c => (int?)c).FirstOrDefault();
            columns = new(date, text, amount);
        }
        // Card statements are mostly purchases.  If most amounts are positive, positive must mean a purchase.
        if (isCard && columns.Amount is { } at)
        {
            var amounts = table.Rows.Select(r => at < r.Cells.Length ? ReadAmount(r.Cells[at]) : null).Where(a => a is not null and not 0).ToList();
            columns = columns with { FlipSign = amounts.Count(a => a > 0) * 2 > amounts.Count };
        }
        return columns;
    }

    public static BankFile ReadCsv(CsvTable table, CsvColumns columns)
    {
        if (!columns.IsComplete) throw new LedgerException("Choose which columns hold the date, description, and amount.");
        var status = table.Headers.ToList().FindIndex(h => h.Equals("Status", StringComparison.OrdinalIgnoreCase));
        var lines = new List<BankFileLine>();
        var problems = new List<BankFileProblem>();
        foreach (var (row, cells) in table.Rows)
        {
            string Get(int? column) => column is { } c && c >= 0 && c < cells.Length ? cells[c] : "";
            var description = Clean(Get(columns.Description));
            void Problem(string reason) => problems.Add(new(row, description.Length > 0 ? description : string.Join(", ", cells.Where(c => c.Length > 0)), reason));

            if (status >= 0 && Get(status).Equals("Pending", StringComparison.OrdinalIgnoreCase)) { Problem("Still pending.  It will be in a later download."); continue; }
            if (ReadDate(Get(columns.Date)) is not { } date) { Problem("The date couldn't be read."); continue; }
            long? cents;
            if (columns.Amount is not null) cents = ReadAmount(Get(columns.Amount)) * (columns.FlipSign ? -1 : 1);
            else
            {
                var (inText, outText) = (Get(columns.MoneyIn), Get(columns.MoneyOut));
                var (moneyIn, moneyOut) = (inText.Length == 0 ? 0 : ReadAmount(inText), outText.Length == 0 ? 0 : ReadAmount(outText));
                if (moneyIn is not 0 && moneyOut is not 0 && moneyIn is not null && moneyOut is not null) { Problem("It has both money in and money out."); continue; }
                // Banks differ on whether money out is written with a minus sign.  The column already says which it is.
if (inText.Length == 0 && outText.Length == 0 || moneyIn is null || moneyOut is null) cents = null;
                else cents = Math.Abs(moneyIn.Value) - Math.Abs(moneyOut.Value);
            }
            if (cents is null) Problem("The amount couldn't be read.");
            else if (cents == 0) Problem("The amount is zero.");
            else lines.Add(new(row, date, cents.Value, description.Length > 0 ? description : "No description", Get(columns.CheckNumber), ""));
        }
        return new(lines, problems);
    }

    public static DateOnly? ReadDate(string text) =>
        DateTime.TryParseExact(text.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && date.Year is >= 1980 and <= 2100 ? DateOnly.FromDateTime(date) : null;

    [GeneratedRegex(@"^\d{1,3}(,\d{3})+(\.\d{1,4})?$|^\d*\.?\d+$|^\d+\.$")]
    private static partial Regex Number();

    /// <summary>Understands $1,234.56, -12.34, 12.34-, (12.34), and +5.  Anything else is null.</summary>
    public static long? ReadAmount(string text)
    {
        var t = text.Trim().Replace("$", "").Replace(" ", "").Replace('\u2212', '-');
        var negative = false;
        if (t.StartsWith('(') && t.EndsWith(')')) { negative = true; t = t[1..^1]; }
        if (t.StartsWith('-')) { negative = !negative; t = t[1..]; }
        else if (t.StartsWith('+')) t = t[1..];
        else if (t.EndsWith('-')) { negative = !negative; t = t[..^1]; }
        if (!Number().IsMatch(t) || !decimal.TryParse(t, NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var value)) return null;
        if (decimal.Round(value, 2) != value || value > 999_999_999_999m) return null;
        var cents = Money.ToCents(value);
        return negative ? -cents : cents;
    }

    private static string Clean(string text) => Regex.Replace(text, @"\s+", " ").Trim();
}
