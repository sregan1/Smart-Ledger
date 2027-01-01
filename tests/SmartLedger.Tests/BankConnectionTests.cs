using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SmartLedger.Core;
using SmartLedger.Data;
using SmartLedger.Server;

namespace SmartLedger.Tests;

/// <summary>A made-up bank, in the form SimpleFIN sends it.</summary>
internal static class MadeUpBank
{
    public static long At(string day, int hour = 12) => new DateTimeOffset(DateOnly.Parse(day).ToDateTime(new(hour, 0)), TimeSpan.Zero).ToUnixTimeSeconds();
    public static object Line(string id, string day, string amount, string description, bool pending = false) => new Dictionary<string, object> { ["id"] = id, ["posted"] = pending ? 0 : At(day), ["amount"] = amount, ["description"] = description, ["pending"] = pending };
    public static object Account(string id, string name, string balance, string day, params object[] lines) => new Dictionary<string, object> { ["id"] = id, ["conn_id"] = "C1", ["name"] = name, ["currency"] = "USD", ["balance"] = balance, ["balance-date"] = At(day), ["transactions"] = lines };
    public static string Answer(object[] accounts, params object[] errors) => JsonSerializer.Serialize(new { errlist = errors, connections = new[] { new { conn_id = "C1", name = "First Example Bank", org_id = "x", sfin_url = "https://x" } }, accounts });
    public static object Error(string code, string msg, string? connection = null, string? account = null) => new { code, msg, conn_id = connection, account_id = account };
}

public class SimpleFinTests
{
    private static string Code(string address) => Convert.ToBase64String(Encoding.UTF8.GetBytes(address));

    [Fact]
    public void A_setup_code_holds_an_address()
    {
        // The example in the protocol's own documentation.
        Assert.Equal("https://bridge.simplefin.org/simplefin/claim/demo", SimpleFin.ReadCode(" aHR0cHM6Ly9icmlkZ2Uuc2ltcGxlZmluLm9yZy9z\r\naW1wbGVmaW4vY2xhaW0vZGVtbw== ").ToString());
        foreach (var bad in new[] { "", "hello", "1234", "https://bridge.simplefin.org/simplefin/claim/demo", Code("just words") })
            Assert.Contains("isn't a SimpleFIN setup code", Assert.Throws<LedgerException>(() => SimpleFin.ReadCode(bad)).Message);
    }

    [Fact]
    public void Only_what_has_posted_is_read_and_to_the_cent()
    {
        var a = SimpleFin.Read(MadeUpBank.Answer([MadeUpBank.Account("7", "Business Checking 1234 5678 9012", "1044.10", "2027-03-05",
            MadeUpBank.Line("a", "2027-03-01", "-4.50", "  COFFEE \n SHOP "), MadeUpBank.Line("b", "2027-03-02", "1000.0000", "ACH IN"), MadeUpBank.Line("c", "2027-03-03", "-9.99", "HOTEL", pending: true),
            new { id = "g", posted = MadeUpBank.At("2027-03-03"), amount = "-7.00", description = "PENDING WITH A DATE", pending = true },
            MadeUpBank.Line("d", "2027-03-04", "-1.005", "ODD"), MadeUpBank.Line("e", "2027-03-04", "0", "NOTHING"), MadeUpBank.Line("", "2027-03-04", "5", "NO ID"), new { id = "f", posted = "soon", amount = "3", description = "NO DATE" })])).Accounts.Single();
        Assert.Equal(("C1|7", "Business Checking ending 9012", "First Example Bank", 104410L, new DateOnly(2027, 3, 5)), (a.Key, a.Name, a.Bank, a.BalanceCents, a.BalanceDate));
        Assert.Equal([("a", new DateOnly(2027, 3, 1), -450L, "COFFEE SHOP"), ("b", new DateOnly(2027, 3, 2), 100000L, "ACH IN")], a.Lines.Select(l => (l.BankId, l.Date, l.Cents, l.Description)));
        Assert.Equal(["ODD: the amount couldn't be read.", "NO ID: it has no ID.", "NO DATE: the date couldn't be read."], a.Problems);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(23)]
    public void A_day_stays_the_banks_day(int hour) =>
        Assert.Equal(new DateOnly(2027, 1, 1), SimpleFin.Read($$"""{"accounts":[{"id":"1","currency":"USD","transactions":[{"id":"t","posted":{{MadeUpBank.At("2027-01-01", hour)}},"amount":"1"}]}]}""").Accounts.Single().Lines.Single().Date);

    [Fact]
    public void The_older_form_is_understood_too()
    {
        var a = SimpleFin.Read("""{"errors":["Connection to Old Bank may need attention"],"accounts":[{"org":{"domain":"old.example","sfin-url":"https://s"},"id":"9","name":"Card","currency":"USD","balance":"-20.00","balance-date":1798761600,"transactions":[]}]}""");
        Assert.Equal(("https://s|9", "old.example", -2000L), (a.Accounts.Single().Key, a.Accounts.Single().Bank, a.Accounts.Single().BalanceCents));
        Assert.True(a.Errors.Single().IsAbout(a.Accounts.Single()));
    }

    [Fact]
    public void An_error_is_tied_to_what_it_is_about()
    {
        var a = SimpleFin.Read(MadeUpBank.Answer([MadeUpBank.Account("1", "One", "0", "2027-01-01")], MadeUpBank.Error("gen.", "All"), MadeUpBank.Error("con.auth", "This bank", "C1"), MadeUpBank.Error("con.auth", "Other bank", "C2"), MadeUpBank.Error("act.failed", "This account", "C1", "1"), MadeUpBank.Error("act.failed", "Other account", "C1", "2"), MadeUpBank.Error("gen.", "")));
        Assert.Equal(["All", "This bank", "This account", "Something went wrong at the bank connection."], a.Errors.Where(e => e.IsAbout(a.Accounts[0])).Select(e => e.Text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>busy</html>")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"accounts":[{"name":"No ID"}]}""")]
    [InlineData("""{"accounts":[7]}""")]
    [InlineData("""{"accounts":[{"id":"1"},{"id":"1"}]}""")]
    public void Anything_else_brings_in_nothing(string text) => Assert.Contains("Nothing was brought in", Assert.Throws<LedgerException>(() => SimpleFin.Read(text)).Message);

    [Fact]
    public void Two_lines_with_one_id_are_noticed()
    {
        var a = SimpleFin.Read(MadeUpBank.Answer([MadeUpBank.Account("1", "One", "0", "2027-01-01", MadeUpBank.Line("x", "2027-01-01", "5", "A"), MadeUpBank.Line("x", "2027-01-01", "5", "A"), MadeUpBank.Line("y", "2027-01-01", "5", "B"), MadeUpBank.Line("y", "2027-01-01", "6", "B"))])).Accounts.Single();
        Assert.Equal(["x", "y"], a.Lines.Select(l => l.BankId));
        Assert.Equal(["B: two different lines have the same ID."], a.Problems);
    }

    [Fact]
    public void Spans_join_without_repeats()
    {
        FeedAnswer Part(string balance, params object[] lines) => SimpleFin.Read(MadeUpBank.Answer([MadeUpBank.Account("1", "One", balance, "2027-01-01", lines)], MadeUpBank.Error("gen.", "Same")));
        var all = SimpleFin.Join([Part("1", MadeUpBank.Line("a", "2026-10-01", "1", "A"), MadeUpBank.Line("b", "2026-10-02", "2", "B")), Part("3", MadeUpBank.Line("b", "2026-10-02", "2", "B"), MadeUpBank.Line("c", "2027-01-01", "3", "C"))]);
        Assert.Equal((300L, "a b c", 1), (all.Accounts.Single().BalanceCents, string.Join(' ', all.Accounts.Single().Lines.Select(l => l.BankId)), all.Errors.Count));
    }
}

public class BankFeedTests
{
    private static async Task<T> DoAsync<T>(TestBooks b, Func<BankFeedService, BankService, LedgerDb, Task<T>> work)
    {
        await using var db = b.Open();
        var ledger = new LedgerService(db);
        var bank = new BankService(db, ledger, new SpendingService(db, ledger), new PaymentService(db, ledger));
        return await work(new BankFeedService(db, ledger, bank), bank, db);
    }
    private static FeedAnswer Bank(string day, object[] lines, params object[] errors) => SimpleFin.Read(MadeUpBank.Answer([MadeUpBank.Account("1", "Business Checking", "100.00", day, lines), MadeUpBank.Account("2", "Card", "-25.00", day)], errors));
    private static object Line(string id, string day, string amount, string text = "SHOP") => MadeUpBank.Line(id, day, amount, text);
    private static Task<int> CheckAsync(TestBooks b, FeedAnswer answer, string today) => DoAsync(b, (f, _, _) => f.ApplyAsync(answer, DateOnly.Parse(today), "t"));
    private static Task<int> FeedAsync(TestBooks b, string today, params object[] lines) => CheckAsync(b, Bank(today, lines), today);
    private static Task<BankImportResult> FileAsync(TestBooks b, params string[] rows) => DoAsync(b, (_, s, _) => s.ImportAsync(b.Id("Checking"), new("f.csv", "Date,Description,Amount\n" + string.Join("\n", rows), null, true), "t"));
    private static Task<BankImportResult> OfxAsync(TestBooks b, params (string Id, string Day, string Amount)[] rows) => DoAsync(b, (_, s, _) => s.ImportAsync(b.Id("Checking"), new("f.qfx", "<OFX><BANKTRANLIST>" + string.Concat(rows.Select(r => $"<STMTTRN><DTPOSTED>{r.Day.Replace("-", "")}<TRNAMT>{r.Amount}<FITID>{r.Id}<NAME>SHOP</STMTTRN>")) + "</BANKTRANLIST></OFX>", null, true), "t"));
    private static Task<List<BankLineInfo>> LinesAsync(TestBooks b, BankLineStatus status = BankLineStatus.ToReview) => DoAsync(b, (_, s, _) => s.LinesAsync(b.Id("Checking"), status));
    private static async Task<string[]> HereAsync(TestBooks b) => [.. (await LinesAsync(b)).OrderBy(l => l.Date).ThenBy(l => l.Amount).Select(l => $"{l.Date:MMdd} {l.Amount:0.00}")];
    private static Task<BankFeed> StateAsync(TestBooks b, string key = "C1|1") => DoAsync(b, (_, _, db) => db.BankFeeds.AsNoTracking().SingleAsync(f => f.Key == key));
    private static Task<LedgerException> RefusedAsync(Func<Task> work) => Assert.ThrowsAnyAsync<LedgerException>(work);
    private static Task<int> UseAsync(TestBooks b, int? account, string? start = null, string key = "C1|1", string today = "2027-02-01") =>
        DoAsync(b, async (f, _, db) => await f.SetAsync((await db.BankFeeds.SingleAsync(x => x.Key == key)).Id, new(account, start is null ? null : DateOnly.Parse(start)), DateOnly.Parse(today), "t"));

    /// <summary>Connected, with the bank's checking account going to Checking.</summary>
    private static async Task<TestBooks> OpenAsync(string start = "2027-01-01")
    {
        var b = await TestBooks.CreateAsync();
        await DoAsync(b, async (f, _, _) => { await f.OfferAsync(Bank("2027-01-01", [])); return 0; });
        await UseAsync(b, b.Id("Checking"), start);
        return b;
    }

    [Fact]
    public async Task New_lines_wait_to_be_reviewed_and_come_in_once()
    {
        await using var b = await OpenAsync();
        Assert.Equal(3, await FeedAsync(b, "2027-02-01", Line("a", "2027-01-20", "-4.50"), Line("b", "2027-01-20", "-4.50"), Line("c", "2027-01-31", "900")));
        Assert.Equal(["0120 -4.50", "0120 -4.50", "0131 900.00"], await HereAsync(b));
        Assert.Empty(await b.BalancesAsync("2027-12-31")); // nothing is in the books until it's approved
        Assert.Equal(1, await FeedAsync(b, "2027-02-02", Line("b", "2027-01-20", "-4.50"), Line("c", "2027-01-31", "900"), Line("d", "2027-02-01", "-4.50")));
        Assert.Equal(4, (await LinesAsync(b)).Count);
        // The bank tells its own lines apart, so none of these is doubted, even the twins.
        Assert.All(await LinesAsync(b), l => Assert.Equal("", l.Warning));
        // Handling one doesn't bring it back.
        await DoAsync(b, async (_, s, db) => { await s.ExcludeAsync(await db.BankLines.Where(l => l.BankId == "a").Select(l => l.Id).SingleAsync(), "t"); return 0; });
        Assert.Equal(0, await FeedAsync(b, "2027-02-03", Line("a", "2027-01-20", "-4.50")));
    }

    [Fact]
    public async Task A_line_from_a_file_and_the_connection_counts_once_whichever_came_first()
    {
        await using var b = await OpenAsync();
        string[] file = ["01/20/2027,COFFEE SHOP 1,-4.50", "01/20/2027,COFFEE SHOP 1,-4.50", "01/21/2027,LUNCH,-12.00"];
        await FileAsync(b, file);
        // Three coffees that day, so one is new.
        Assert.Equal(1, await FeedAsync(b, "2027-02-01", Line("a", "2027-01-20", "-4.50"), Line("b", "2027-01-20", "-4.50"), Line("c", "2027-01-20", "-4.50"), Line("d", "2027-01-21", "-12")));
        Assert.Equal(0, await FeedAsync(b, "2027-02-02", Line("a", "2027-01-20", "-4.50"), Line("b", "2027-01-20", "-4.50"), Line("c", "2027-01-20", "-4.50"), Line("d", "2027-01-21", "-12")));
        Assert.Equal(0, (await FileAsync(b, file)).Adding);
        // Now the connection is first, and both kinds of file follow.
        Assert.Equal(2, await FeedAsync(b, "2027-02-10", Line("e", "2027-02-05", "-7"), Line("f", "2027-02-05", "-7")));
        var later = await FileAsync(b, [.. file, "02/05/2027,GAS,-7.00", "02/05/2027,GAS,-7.00", "02/06/2027,BOOK,-9.00"]);
        Assert.Equal((1, 2), (later.Adding, later.Lines.Count(l => l.Note == "Already here from your bank connection")));
        Assert.Equal(0, (await FileAsync(b, "02/05/2027,GAS,-7.00", "02/05/2027,GAS,-7.00", "02/06/2027,BOOK,-9.00")).Adding);
        Assert.Equal(3, await FeedAsync(b, "2027-02-20", Line("g", "2027-02-15", "-1"), Line("h", "2027-02-16", "-2"), Line("i", "2027-02-17", "-3")));
        Assert.Equal(1, (await OfxAsync(b, ("X1", "2027-02-15", "-1.00"), ("X2", "2027-02-16", "-2.00"), ("X3", "2027-02-18", "-4.00"))).Adding);
        Assert.Equal(0, (await OfxAsync(b, ("X1", "2027-02-15", "-1.00"), ("X2", "2027-02-16", "-2.00"), ("X3", "2027-02-18", "-4.00"))).Adding);
        Assert.Equal(["0120 -4.50", "0120 -4.50", "0120 -4.50", "0121 -12.00", "0205 -7.00", "0205 -7.00", "0206 -9.00", "0215 -1.00", "0216 -2.00", "0217 -3.00", "0218 -4.00"], await HereAsync(b));
    }

    [Fact]
    public async Task A_preview_of_a_file_remembers_nothing()
    {
        await using var b = await OpenAsync();
        await FeedAsync(b, "2027-02-01", Line("a", "2027-01-20", "-4.50"));
        Assert.Equal(0, (await DoAsync(b, (_, s, _) => s.ImportAsync(b.Id("Checking"), new("f.csv", "Date,Description,Amount\n01/20/2027,COFFEE,-4.50", null, false), "t"))).Adding);
        Assert.Equal(0, await DoAsync(b, (_, _, db) => db.BankLineCopies.CountAsync()));
    }

    [Fact]
    public async Task A_few_days_apart_is_kept_and_asked_about()
    {
        await using var b = await OpenAsync();
        await FileAsync(b, "01/18/2027,GYM,-30.00", "01/10/2027,GYM,-30.00");
        Assert.Equal(2, await FeedAsync(b, "2027-02-01", Line("a", "2027-01-20", "-30", "GYM CLUB"), Line("b", "2027-01-25", "-30", "GYM CLUB")));
        var lines = await LinesAsync(b);
        Assert.Equal(["You already have a line for this amount on Jan 18, from a file.  If it's the same one, choose Other, then \"Leave it out\"."], lines.Select(l => l.Warning).Where(w => w != ""));
        Assert.Equal(new DateOnly(2027, 1, 20), lines.Single(l => l.Warning != "").Date);
    }

    [Fact]
    public async Task An_automatic_rule_leaves_a_doubtful_line_alone()
    {
        await using var b = await OpenAsync();
        await FileAsync(b, "01/18/2027,GYM,-30.00");
        await DoAsync(b, async (_, _, db) => { db.BankRules.Add(new() { Text = "GYM", AccountId = b.Id("Meals"), IsAutomatic = true }); return await db.SaveChangesAsync(); });
        await FeedAsync(b, "2027-02-01", Line("a", "2027-01-19", "-30", "GYM"), Line("b", "2027-01-26", "-30", "GYM"), Line("c", "2027-01-26", "-30", "GYM"));
        Assert.Equal(["0119 -30.00"], await HereAsync(b)); // the file's own line, and the twins that are surely two, are in the books
        Assert.Equal(-90, (await b.BalancesAsync("2027-12-31"))["Checking"]);
    }

    [Fact]
    public async Task Nothing_before_the_start_comes_in_and_going_back_finds_it()
    {
        await using var b = await OpenAsync("2027-01-10");
        object[] all = [Line("a", "2027-01-05", "-5"), Line("b", "2027-01-10", "-6"), Line("c", "2026-12-31", "-7")];
        Assert.Equal(1, await FeedAsync(b, "2027-02-01", all));
        Assert.Equal(new DateOnly(2027, 1, 22), await DoAsync(b, (f, _, _) => f.AskFromAsync(new(2027, 2, 1))));
        await UseAsync(b, b.Id("Checking"), "2027-01-01");
        Assert.Equal(new DateOnly(2027, 1, 1), await DoAsync(b, (f, _, _) => f.AskFromAsync(new(2027, 2, 1))));
        Assert.Equal(1, await FeedAsync(b, "2027-02-01", all));
        Assert.Equal(["0105 -5.00", "0110 -6.00"], await HereAsync(b));
    }

    [Fact]
    public async Task Each_account_has_one_place_to_go()
    {
        await using var b = await OpenAsync();
        Assert.Contains("already gets its activity", (await RefusedAsync(() => UseAsync(b, b.Id("Checking"), key: "C1|2"))).Message);
        foreach (var bad in new int?[] { b.Id("Rent"), b.Id("Undeposited Funds"), 9999 }) await RefusedAsync(() => UseAsync(b, bad, key: "C1|2"));
        await RefusedAsync(() => UseAsync(b, b.Id("Savings"), "2025-12-31", "C1|2", "2026-02-01")); // before the books begin
        await RefusedAsync(() => UseAsync(b, b.Id("Savings"), "2027-01-01", "C1|2", "2028-02-01")); // more than a year back
        await DoAsync(b, async (_, _, db) => { (await db.BankFeeds.SingleAsync(f => f.Key == "C1|2")).Currency = "EUR"; return await db.SaveChangesAsync(); });
        Assert.Contains("US dollars", (await RefusedAsync(() => UseAsync(b, b.Id("Savings"), key: "C1|2"))).Message);
    }

    [Fact]
    public async Task It_carries_on_from_the_last_file_unless_told_otherwise()
    {
        await using var b = await OpenAsync();
        await UseAsync(b, null);
        await FileAsync(b, "01/18/2027,GYM,-30.00");
        await UseAsync(b, b.Id("Checking"));
        Assert.Equal(new DateOnly(2027, 1, 19), (await StateAsync(b)).StartFrom);
        await UseAsync(b, b.Id("Savings"));
        Assert.Equal(new DateOnly(2026, 2, 6), (await StateAsync(b)).StartFrom); // with no file, as far back as it goes
        await UseAsync(b, b.Id("Checking"), today: "2026-03-01");
        await UseAsync(b, b.Id("Savings"), today: "2026-03-01");
        Assert.Equal(new DateOnly(2026, 1, 1), (await StateAsync(b)).StartFrom); // but not before the books begin
    }

    [Fact]
    public async Task Trouble_at_the_bank_means_the_same_days_are_asked_for_again()
    {
        await using var b = await OpenAsync();
        await FeedAsync(b, "2027-02-01");
        Assert.Equal(new DateOnly(2027, 2, 1), (await StateAsync(b)).SyncedThrough);
        // What did arrive is kept.
        Assert.Equal(1, await CheckAsync(b, Bank("2027-02-20", [Line("a", "2027-02-10", "-5")], MadeUpBank.Error("con.auth", "Sign in to your bank again.", "C1")), "2027-02-20"));
        var state = await StateAsync(b);
        Assert.Equal((new DateOnly(2027, 2, 1), "Sign in to your bank again.", new DateOnly(2027, 2, 20)), (state.SyncedThrough, state.Problem, state.ProblemSince));
        Assert.Equal(new DateOnly(2027, 1, 22), await DoAsync(b, (f, _, _) => f.AskFromAsync(new(2027, 2, 25))));
        await CheckAsync(b, Bank("2027-02-21", [], MadeUpBank.Error("con.auth", "Sign in to your bank again.", "C1")), "2027-02-21");
        Assert.Equal(new DateOnly(2027, 2, 20), (await StateAsync(b)).ProblemSince);
        // Another bank's trouble isn't this one's.
        Assert.Equal(1, await CheckAsync(b, Bank("2027-02-25", [Line("a", "2027-02-10", "-5"), Line("b", "2027-02-04", "-6")], MadeUpBank.Error("con.auth", "Other", "C9")), "2027-02-25"));
        state = await StateAsync(b);
        Assert.Equal((new DateOnly(2027, 2, 25), "", (DateOnly?)null), (state.SyncedThrough, state.Problem, state.ProblemSince));
    }

    [Fact]
    public async Task A_bank_that_falls_behind_is_followed_from_its_own_day()
    {
        await using var b = await OpenAsync();
        await CheckAsync(b, Bank("2027-02-01", []), "2027-02-20");
        var state = await StateAsync(b);
        Assert.Equal(new DateOnly(2027, 2, 1), state.SyncedThrough);
        Assert.Contains("Nothing new has come from First Example Bank since Feb 1", state.Problem);
        await CheckAsync(b, Bank("2027-02-16", []), "2027-02-20"); // a long weekend is fine
        Assert.Equal("", (await StateAsync(b)).Problem);
    }

    [Fact]
    public async Task An_account_that_disappears_is_mentioned_and_comes_back_by_itself()
    {
        await using var b = await OpenAsync();
        await CheckAsync(b, SimpleFin.Read("""{"accounts":[]}"""), "2027-02-01");
        Assert.Contains("isn't in your bank connection any more", (await StateAsync(b)).Problem);
        Assert.Single(await DoAsync(b, (f, _, _) => f.ListAsync())); // the one in use stays on the list
        await FeedAsync(b, "2027-02-02");
        Assert.Equal("", (await StateAsync(b)).Problem);
        Assert.Equal(2, (await DoAsync(b, (f, _, _) => f.ListAsync())).Count);
    }

    [Fact]
    public async Task A_corrected_amount_changes_a_waiting_line_and_is_mentioned_for_a_finished_one()
    {
        await using var b = await OpenAsync();
        await FeedAsync(b, "2027-02-01", Line("a", "2027-01-20", "-40", "DINER"), Line("b", "2027-01-21", "-50", "HOTEL"), Line("c", "2027-01-22", "-60", "TAXI"));
        await DoAsync(b, async (_, s, db) =>
        {
            var ids = await db.BankLines.ToDictionaryAsync(l => l.BankId, l => l.Id);
            await s.AddAsync(ids["b"], new(null, "", [new(b.Id("Travel"), "", 50)]), "t");
            await s.ExcludeAsync(ids["c"], "t");
            return 0;
        });
        Assert.Equal(0, await FeedAsync(b, "2027-02-02", Line("a", "2027-01-20", "-48", "DINER"), Line("b", "2027-01-21", "-55", "HOTEL"), Line("c", "2027-01-22", "-66", "TAXI")));
        Assert.Equal(["0120 -48.00"], await HereAsync(b));
        Assert.Equal("Your bank changed HOTEL on Jan 21 from -$50.00 to -$55.00, after it was in your books.  Check that entry.", (await StateAsync(b)).Problem);
        Assert.Equal(-50, (await b.BalancesAsync("2027-12-31"))["Checking"]);
    }

    [Fact]
    public async Task Stopping_keeps_the_lines_and_starting_again_repeats_none()
    {
        await using var b = await OpenAsync();
        object[] lines = [Line("a", "2027-01-20", "-4.50"), Line("b", "2027-01-20", "-4.50")];
        await FeedAsync(b, "2027-02-01", lines);
        await DoAsync(b, async (f, _, _) => { await f.StopAsync("t"); return 0; });
        Assert.Empty(await DoAsync(b, (f, _, _) => f.ListAsync()));
        Assert.Null(await DoAsync(b, (f, _, _) => f.AskFromAsync(new(2027, 2, 1))));
        Assert.Equal(2, (await LinesAsync(b)).Count);
        await FeedAsync(b, "2027-02-01", lines); // nothing is chosen, so nothing comes in
        await UseAsync(b, b.Id("Checking"), "2027-01-01");
        Assert.Equal(0, await FeedAsync(b, "2027-02-01", lines));
        // A new sign-in at the bridge can give the same account new IDs all around.
        await UseAsync(b, null);
        var other = SimpleFin.Read(MadeUpBank.Answer([MadeUpBank.Account("77", "Business Checking", "1", "2027-02-01", Line("z1", "2027-01-20", "-4.50"), Line("z2", "2027-01-20", "-4.50"), Line("z3", "2027-01-30", "-8"))]));
        await CheckAsync(b, other, "2027-02-01");
        await UseAsync(b, b.Id("Checking"), "2027-01-01", "C1|77");
        Assert.Equal(1, await CheckAsync(b, other, "2027-02-01"));
        Assert.Equal(0, await CheckAsync(b, other, "2027-02-02"));
        Assert.Equal(["0120 -4.50", "0120 -4.50", "0130 -8.00"], await HereAsync(b));
    }

    [Fact]
    public async Task Home_mentions_it_only_after_a_day()
    {
        await using var b = await OpenAsync();
        await DoAsync(b, async (f, _, _) => { await f.FailAsync("Turned off.", new(2027, 2, 1)); return 0; });
        await using var db = b.Open();
        async Task<BookTask?> TaskAsync(string day) => (await new ReportService(db).OverviewAsync(DateOnly.Parse(day))).Tasks.SingleOrDefault(t => t.Kind == TaskKind.BankStopped);
        Assert.Null(await TaskAsync("2027-02-01"));
        Assert.Equal(["Checking"], (await TaskAsync("2027-02-02"))!.Names);
    }

    [Fact]
    public async Task Any_mix_of_files_and_checks_ends_with_every_line_once()
    {
        for (var seed = 0; seed < 12; seed++)
        {
            await using var b = await OpenAsync();
            var random = new Random(seed);
            var hasIds = seed % 2 == 0; // a bank's files either have IDs or don't
            // What really happened at the bank, with plenty of look-alikes on one day.
            var real = Enumerable.Range(0, 40).Select(i => (Id: $"t{i}", Day: new DateOnly(2027, 1, 1).AddDays(random.Next(30)), Amount: -random.Next(1, 4))).OrderBy(t => t.Day).ToList();
            for (var day = new DateOnly(2027, 1, 3); day < new DateOnly(2027, 2, 12); day = day.AddDays(random.Next(1, 8)))
            {
                var so = real.Where(t => t.Day < day).ToList();
                if (random.Next(3) == 0)
                {
                    var from = day.AddDays(-random.Next(5, 40)); // whole days, as a bank's download is
                    var rows = so.Where(t => t.Day >= from).ToList();
                    if (rows.Count > 0 && !hasIds) await FileAsync(b, [.. rows.Select(t => $"{t.Day:MM/dd/yyyy},SHOP,{t.Amount}.00")]);
                    else if (rows.Count > 0) await OfxAsync(b, [.. rows.Select(t => ("F" + t.Id, $"{t.Day:yyyy-MM-dd}", $"{t.Amount}.00"))]);
                }
                else
                {
                    var ask = (await DoAsync(b, (f, _, _) => f.AskFromAsync(day)))!.Value;
                    await FeedAsync(b, $"{day:yyyy-MM-dd}", [.. so.Where(t => t.Day >= ask).Select(t => Line(t.Id, $"{t.Day:yyyy-MM-dd}", $"{t.Amount}"))]);
                }
            }
            await FeedAsync(b, "2027-02-12", [.. real.Select(t => Line(t.Id, $"{t.Day:yyyy-MM-dd}", $"{t.Amount}"))]);
            var here = (await LinesAsync(b)).Select(l => (l.Date, (int)l.Amount)).Order().ToList();
            Assert.Equal(real.Select(t => (t.Day, t.Amount)).Order(), here.Distinct().SelectMany(x => Enumerable.Repeat(x, Math.Min(here.Count(h => h == x), real.Count(t => (t.Day, t.Amount) == x)))).Order());
            Assert.True(here.Count == real.Count, $"Seed {seed}: {here.Count} lines instead of {real.Count}");
        }
    }
}

public class BankConnectionTests
{
    private sealed class FakeBridge : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Reply = _ => new(HttpStatusCode.NotFound);
        public List<string> Asked { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            Asked.Add($"{request.Method} {request.RequestUri} {(request.Headers.Authorization is { } a ? $"{a.Scheme} {Encoding.UTF8.GetString(Convert.FromBase64String(a.Parameter!))}" : "no sign-in")} {request.Headers.UserAgent}");
            return Task.FromResult(Reply(request));
        }
    }

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);
    private static string Day(int ago) => Today.AddDays(-ago).ToString("yyyy-MM-dd");
    private static string Code(string address) => Convert.ToBase64String(Encoding.UTF8.GetBytes(address));
    private static HttpResponseMessage Say(string text, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(text) };
    private static HttpResponseMessage Go(string to, int status) => new((HttpStatusCode)status) { Headers = { Location = new Uri(to, UriKind.RelativeOrAbsolute) } };

    private static async Task<(ApiClient Client, IServiceProvider Services)> OpenAsync(TestServer server, FakeBridge bridge)
    {
        var app = server.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddHttpClient(BankConnection.ClientName).ConfigurePrimaryHttpMessageHandler(() => bridge)));
        var client = new ApiClient(app.CreateClient());
        await client.RefreshAsync();
        await client.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, "/api/setup", new { userName = "owner", password = TestServer.Password, companyName = "Secret Client Co", booksBegin = Day(300) });
        await client.RefreshAsync();
        return (client, app.Services);
    }

    private static string Shop(HttpRequestMessage r) => MadeUpBank.Answer([MadeUpBank.Account("1", "Business Checking", "55.00", Day(0), r.RequestUri!.Query.Contains("balances-only") ? [] : [MadeUpBank.Line("a", Day(2), "-5", "SHOP")])]);
    private static HttpResponseMessage Good(HttpRequestMessage r) => r.Method == HttpMethod.Post ? Say("https://me:se%40cret@bridge.simplefin.org/simplefin\n") : Say(Shop(r));

    private static async Task ChangeAsync(IServiceProvider services, Action<BankLink> change)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        change(await db.BankLink.SingleAsync());
        await db.SaveChangesAsync();
    }
    private static async Task<string> RefusedAsync(ApiClient client, string url, object? body = null) => (await client.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, url, body)).ToString();
    private static async Task CatchUpAsync(IServiceProvider services) { await using var scope = services.CreateAsyncScope(); await scope.ServiceProvider.GetRequiredService<BankConnection>().CatchUpAsync(default); }

    [Fact]
    public async Task A_code_connects_and_lines_arrive()
    {
        await using var server = new TestServer();
        var bridge = new FakeBridge { Reply = Good };
        var (client, services) = await OpenAsync(server, bridge);
        Assert.False((await client.GetAsync("/api/bank/connection")).GetProperty("isConnected").GetBoolean());
        await CatchUpAsync(services);
        Assert.Empty(bridge.Asked); // nobody is asked about anything until you connect

        var info = await client.PostAsync("/api/bank/connection", new { code = Code("https://bridge.simplefin.org/simplefin/claim/abc") });
        var account = info.GetProperty("accounts").EnumerateArray().Single();
        Assert.Equal(("Business Checking", "First Example Bank", 55m), (account.GetProperty("name").GetString(), account.GetProperty("bank").GetString(), account.GetProperty("balance").GetDecimal()));
        Assert.Equal(["POST https://bridge.simplefin.org/simplefin/claim/abc no sign-in SmartLedger", "GET https://bridge.simplefin.org/simplefin/accounts?version=2&balances-only=1 Basic me:se@cret SmartLedger"], bridge.Asked);
        Assert.DoesNotContain("cret", info.ToString());

        bridge.Asked.Clear();
        var checking = (await client.GetAsync("/api/bank/accounts")).EnumerateArray().First(a => a.GetProperty("name").GetString() == "Checking").GetProperty("id").GetInt32();
        await client.ExpectAsync(HttpStatusCode.OK, HttpMethod.Put, $"/api/bank/connection/accounts/{account.GetProperty("id").GetInt32()}", new { accountId = checking, startFrom = Day(200) });
        Assert.Equal(1, (await client.PostAsync("/api/bank/connection/check")).GetProperty("added").GetInt32());
        // 200 days is three spans of 90 or fewer, with no day left out between them.
        var spans = bridge.Asked.Select(a => a.Split("start-date=")[1].Split(' ')[0].Split("&end-date=").Select(n => DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(long.Parse(n)).UtcDateTime)).ToArray()).ToList();
        Assert.Equal([(Today.AddDays(-200), Today.AddDays(-110)), (Today.AddDays(-110), Today.AddDays(-20)), (Today.AddDays(-20), Today.AddDays(2))], spans.Select(s => (s[0], s[1])));
        var line = (await client.GetAsync($"/api/bank/accounts/{checking}/lines?status=ToReview")).EnumerateArray().Single();
        Assert.Equal(("SHOP", -5m), (line.GetProperty("description").GetString(), line.GetProperty("amount").GetDecimal()));
        var shown = (await client.GetAsync("/api/bank/accounts")).EnumerateArray().First(a => a.GetProperty("id").GetInt32() == checking);
        Assert.Equal((true, 55m), (shown.GetProperty("isConnected").GetBoolean(), shown.GetProperty("bankBalance").GetDecimal()));

        // A bank that wanted a new sign-in can be asked again a couple of minutes later, not in an hour.
        await ChangeAsync(services, l => (l.Notice, l.TriedAt) = ("Please sign in again.", DateTime.UtcNow));
        Assert.Contains("Wait a couple of minutes", await RefusedAsync(client, "/api/bank/connection/check"));
        await ChangeAsync(services, l => l.TriedAt = DateTime.UtcNow.AddMinutes(-3));
        Assert.Equal(0, (await client.PostAsync("/api/bank/connection/check")).GetProperty("added").GetInt32());

        // Once a day by itself, and no more than once an hour by hand.
        bridge.Asked.Clear();
        await CatchUpAsync(services);
        Assert.Contains("wait an hour", await RefusedAsync(client, "/api/bank/connection/check"));
        Assert.Empty(bridge.Asked);
        await ChangeAsync(services, l => l.CheckedAt = l.TriedAt = DateTime.UtcNow.AddHours(-21));
        await CatchUpAsync(services);
        Assert.Single(bridge.Asked); // only the last days this time

        // The sign-in is unreadable in the files, and gone once it's removed.
        foreach (var file in Directory.GetFiles(server.Root, "*.db*")) { await using var open = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); using var reader = new StreamReader(open, Encoding.Latin1); Assert.DoesNotContain("se%40cret", await reader.ReadToEndAsync()); }
        await client.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Delete, "/api/bank/connection");
        bridge.Asked.Clear();
        await CatchUpAsync(services);
        Assert.Empty(bridge.Asked);
        Assert.Single((await client.GetAsync($"/api/bank/accounts/{checking}/lines?status=ToReview")).EnumerateArray());
    }

    [Fact]
    public async Task The_sign_in_goes_only_to_the_bridge()
    {
        await using var server = new TestServer();
        var bridge = new FakeBridge { Reply = Good };
        var (client, _) = await OpenAsync(server, bridge);
        foreach (var bad in new[] { "http://bridge.simplefin.org/claim/a", "https://simplefin.org.example.com/a", "https://evilsimplefin.org/a", "http://localhost:5000/a", "https://127.0.0.1/a", "file:///c:/x" })
            Assert.Contains("isn't from SimpleFIN Bridge", await RefusedAsync(client, "/api/bank/connection", new { code = Code(bad) }));
        Assert.Empty(bridge.Asked);

        string home = "https://bridge.simplefin.org/claim/a";
        foreach (var answer in new[] { "nonsense", "http://a:b@bridge.simplefin.org/x", "https://a:b@example.com/x", "https://bridge.simplefin.org/x" })
        {
            bridge.Reply = _ => Say(answer);
            Assert.Contains("unexpected", await RefusedAsync(client, "/api/bank/connection", new { code = Code(home) }));
        }
        bridge.Reply = _ => Go("https://example.com/claim", 307);
        Assert.Contains("somewhere unexpected", await RefusedAsync(client, "/api/bank/connection", new { code = Code(home) }));
        Assert.DoesNotContain(bridge.Asked, a => a.Contains("example.com"));
        Assert.False((await client.GetAsync("/api/bank/connection")).GetProperty("isConnected").GetBoolean());

        // A move within the bridge is followed, with the sign-in, and a code is still handed over the same way.
        bridge.Asked.Clear();
        bridge.Reply = r => r.RequestUri!.Host == "beta-bridge.simplefin.org" ? Good(r) : Go("https://beta-bridge.simplefin.org" + r.RequestUri.PathAndQuery, 302);
        Assert.Single((await client.PostAsync("/api/bank/connection", new { code = Code(home) })).GetProperty("accounts").EnumerateArray());
        Assert.Equal("POST https://beta-bridge.simplefin.org/claim/a no sign-in SmartLedger", bridge.Asked[1]);
        Assert.StartsWith("GET https://beta-bridge.simplefin.org/simplefin/accounts?version=2&balances-only=1 Basic me:se@cret", bridge.Asked[3]);
    }

    [Fact]
    public async Task Each_kind_of_trouble_says_what_to_do()
    {
        await using var server = new TestServer();
        var bridge = new FakeBridge { Reply = _ => Say("", HttpStatusCode.Forbidden) };
        var (client, services) = await OpenAsync(server, bridge);
        var code = new { code = Code("https://bridge.simplefin.org/claim/a") };
        Assert.Contains("already been used", await RefusedAsync(client, "/api/bank/connection", code));
        bridge.Reply = Good;
        await client.PostAsync("/api/bank/connection", code);
        foreach (var (status, words, needsCode) in new[] { (HttpStatusCode.PaymentRequired, "subscription", false), (HttpStatusCode.InternalServerError, "isn't answering", false), (HttpStatusCode.Forbidden, "new setup code", true) })
        {
            await ChangeAsync(services, l => (l.CheckedAt, l.TriedAt, l.Problem) = (null, null, ""));
            bridge.Reply = _ => Say("", status);
            Assert.Contains(words, await RefusedAsync(client, "/api/bank/connection/check"));
            var info = await client.GetAsync("/api/bank/connection");
            Assert.Contains(words, info.GetProperty("problem").GetString());
            Assert.Equal(needsCode, info.GetProperty("needsNewCode").GetBoolean());
        }
        // Once it's been turned down, it doesn't keep knocking.
        await ChangeAsync(services, l => l.TriedAt = DateTime.UtcNow.AddDays(-2));
        bridge.Asked.Clear();
        await CatchUpAsync(services);
        Assert.Empty(bridge.Asked);
        bridge.Reply = Good;
        Assert.Equal("", (await client.PostAsync("/api/bank/connection", code)).GetProperty("problem").GetString());
    }
}
