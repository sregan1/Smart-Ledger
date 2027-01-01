using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SmartLedger.Core;

/// <summary>One account as the bank connection describes it.  Its lines are only those that have posted.</summary>
/// <param name="Key">Which account it is, and never the account number.</param>
/// <param name="BalanceCents">Negative when you owe it, as on a card.</param>
public record FeedAccount(string Key, string ConnectionId, string AccountId, string Name, string Bank, string Currency, long? BalanceCents, DateOnly? BalanceDate, IReadOnlyList<BankFileLine> Lines, IReadOnlyList<string> Problems);
/// <param name="ConnectionId">The bank sign-in it's about, if it names one.</param>
/// <param name="AccountId">The account it's about, if it names one.</param>
public record FeedError(string Code, string Text, string ConnectionId, string AccountId)
{
    public bool IsAbout(FeedAccount a) => ConnectionId == "" && AccountId == "" || (ConnectionId == "" || ConnectionId == a.ConnectionId) && (AccountId == "" || AccountId == a.AccountId);
}
public record FeedAnswer(IReadOnlyList<FeedAccount> Accounts, IReadOnlyList<FeedError> Errors);

/// <summary>
/// Reads what SimpleFIN Bridge sends: https://www.simplefin.org/protocol.html.  Everything in it comes from outside, so
/// anything unclear is reported and never guessed.
/// </summary>
public static partial class SimpleFin
{
    /// <summary>The longest span one request may cover.</summary>
    public const int MaxDays = 90;

    [GeneratedRegex(@"\d(?:[ -]?\d){4,}")]
    private static partial Regex LongNumber();

    /// <summary>The address inside a setup code.  It works once.</summary>
    public static Uri ReadCode(string code)
    {
        var text = Regex.Replace(code, @"\s", "");
        try
        {
            if (Uri.TryCreate(Encoding.UTF8.GetString(Convert.FromBase64String(text)), UriKind.Absolute, out var address)) return address;
        }
        catch (FormatException) { /* explained below */ }
        throw new LedgerException("That isn't a SimpleFIN setup code.  Copy the whole code from SimpleFIN Bridge and paste it here.  It's one long run of letters and numbers.");
    }

    public static FeedAnswer Read(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("accounts", out var list) || list.ValueKind != JsonValueKind.Array) throw Unclear();
            var banks = Items(root, "connections").Where(c => c.ValueKind == JsonValueKind.Object).GroupBy(c => Text(c, "conn_id")).ToDictionary(g => g.Key, g => Text(g.First(), "name"));
            var accounts = list.EnumerateArray().Select(a => ReadAccount(a, banks)).ToList();
            if (accounts.GroupBy(a => a.Key).Any(g => g.Count() > 1)) throw Unclear();
            var errors = Items(root, "errlist").Where(e => e.ValueKind == JsonValueKind.Object).Select(e => new FeedError(Text(e, "code"), Clean(Text(e, "msg"), 300), Text(e, "conn_id"), Text(e, "account_id"))).ToList();
            // The older way of listing them.
            if (errors.Count == 0) errors.AddRange(Items(root, "errors").Where(e => e.ValueKind == JsonValueKind.String).Select(e => new FeedError("", Clean(e.GetString()!, 300), "", "")));
            return new(accounts, [.. errors.Select(e => e.Text != "" ? e : e with { Text = "Something went wrong at the bank connection." })]);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { throw Unclear(); }
    }

    /// <summary>Puts together the answers for spans that follow each other, oldest first.</summary>
    public static FeedAnswer Join(IReadOnlyList<FeedAnswer> answers) => new(
        [.. answers.SelectMany(a => a.Accounts).GroupBy(a => a.Key).Select(g => g.Last() with { Lines = [.. g.SelectMany(a => a.Lines).DistinctBy(l => l.BankId)], Problems = [.. g.SelectMany(a => a.Problems).Distinct()] })],
        [.. answers.SelectMany(a => a.Errors).Distinct()]);

    private static FeedAccount ReadAccount(JsonElement a, Dictionary<string, string> banks)
    {
        var (id, connection) = (Text(a, "id"), Text(a, "conn_id"));
        if (id == "") throw Unclear();
        var bank = banks.GetValueOrDefault(connection, "");
        if (a.TryGetProperty("org", out var org) && org.ValueKind == JsonValueKind.Object)
        {
            if (connection == "") connection = new[] { "id", "sfin-url", "domain" }.Select(n => Text(org, n)).FirstOrDefault(x => x != "") ?? "";
            if (bank == "") bank = new[] { "name", "domain" }.Select(n => Text(org, n)).FirstOrDefault(x => x != "") ?? "";
        }
        var lines = new List<BankFileLine>();
        var problems = new List<string>();
        var row = 0;
        foreach (var t in Items(a, "transactions"))
        {
            row++;
            // One that's still pending can change or vanish.  It comes again once it has posted.
            if (t.TryGetProperty("pending", out var pending) && pending.ValueKind == JsonValueKind.True || Seconds(t, "posted") == 0) continue;
            var description = Clean(Text(t, "description"), 300);
            if (description == "") description = "No description";
            if (Text(t, "id") is not { Length: > 0 } key) problems.Add($"{description}: it has no ID.");
            else if (Date(t, "posted") is not { } date) problems.Add($"{description}: the date couldn't be read.");
            else if (BankFiles.ReadAmount(Text(t, "amount")) is not { } cents) problems.Add($"{description}: the amount couldn't be read.");
            else if (cents != 0) lines.Add(new(row, date, cents, description, "", key));
        }
        // The same line sent twice is one line.  Two different ones with one ID can't both be right.
        foreach (var twice in lines.GroupBy(l => l.BankId).Where(g => g.DistinctBy(l => (l.Date, l.Cents)).Count() > 1)) problems.Add($"{twice.First().Description}: two different lines have the same ID.");
        lines = [.. lines.DistinctBy(l => l.BankId)];
        var name = LongNumber().Replace(Clean(Text(a, "name"), 120), m => "ending " + string.Concat(m.Value.Where(char.IsAsciiDigit))[^4..]);
        return new($"{connection}|{id}", connection, id, name == "" ? "Account" : name, Clean(bank, 120), Clean(Text(a, "currency"), 60), BankFiles.ReadAmount(Text(a, "balance")), Date(a, "balance-date"), lines, problems);
    }

    private static LedgerException Unclear() => new("The bank connection sent something that couldn't be read.  Nothing was brought in.  It will be tried again.");
    private static IEnumerable<JsonElement> Items(JsonElement e, string name) => e.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : [];
    private static string Text(JsonElement e, string name) => !e.TryGetProperty(name, out var v) ? "" : v.ValueKind switch { JsonValueKind.String => v.GetString()!.Trim(), JsonValueKind.Number => v.GetRawText(), _ => "" };
    private static long? Seconds(JsonElement e, string name) => long.TryParse(Text(e, name), out var n) ? n : null;

    /// <summary>Banks give a day, and it's sent as a moment in UTC.  Using this computer's own time zone could move it to the day before.</summary>
    private static DateOnly? Date(JsonElement e, string name) =>
        Seconds(e, name) is { } n and > 315_532_800 and < 4_102_444_800 ? DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(n).UtcDateTime) : null;

    private static string Clean(string text, int most)
    {
        var one = Regex.Replace(string.Concat(text.Select(c => char.IsControl(c) ? ' ' : c)), @"\s+", " ").Trim();
        return one.Length <= most ? one : one[..most];
    }
}
