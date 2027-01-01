using System.Net;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;
using SmartLedger.Server;

namespace SmartLedger.Tests;

/// <summary>Changes that come back from an accountant.</summary>
public class AccountantTests
{
    private static readonly DateOnly End = new(2026, 12, 31);
    private static async Task<T> DoAsync<T>(TestBooks b, Func<LedgerDb, AccountantService, Task<T>> work) { await using var db = b.Open(); return await work(db, new AccountantService(db, new LedgerService(db))); }
    private static ChangeRow Row(int row, string entry, string account, string debit, string credit, string why = "", DateOnly? date = null, string? dateText = null) => new(row, entry, date, dateText ?? (date is null ? "" : "date"), account, debit, credit, why);
    private static async Task<AccountantChanges> ReadAsync(TestBooks b, ChangeRow[] rows, params string[] questions) =>
        await DoAsync(b, async (_, s) => await s.ReadAsync(new(End, "Test Co", DateTime.UtcNow, await s.BalancesAsync(End), rows, questions), "t"));
    private static async Task<AccountantChange> OneAsync(TestBooks b, params ChangeRow[] rows) => Assert.Single((await ReadAsync(b, rows)).Entries);
    private static Task AddAsync(TestBooks b, AccountantChange e) => b.PostAsync(new(TransactionType.Journal, e.Date, "", e.Memo, [.. e.Lines.Select(l => new PostingLine(l.AccountId, Money.ToCents(l.Debit - l.Credit), l.Memo))], true));

    [Fact]
    public async Task An_entry_is_understood_and_nothing_is_added_by_itself()
    {
        await using var b = await TestBooks.CreateAsync();
        var before = await b.BalancesAsync("2027-12-31");
        var e = await OneAsync(b, Row(4, "1", " depreciation ", "1,200.00", "", "Year's depreciation"), Row(5, "1", "Accumulated  Depreciation", "", "$1,200", ""));
        Assert.Equal((ChangeState.Ready, End, "Year's depreciation", "", false), (e.State, e.Date, e.Memo, e.Problem, e.IsLocked));
        Assert.Equal([(b.Id("Depreciation"), 1200m, 0m), (b.Id("Accumulated Depreciation"), 0m, 1200m)], e.Lines.Select(l => (l.AccountId, l.Debit, l.Credit)));
        Assert.Equal(2, e.Effect.Count);
        Assert.Equal(before, await b.BalancesAsync("2027-12-31"));
    }

    [Fact]
    public async Task Rows_go_together_by_their_number()
    {
        await using var b = await TestBooks.CreateAsync();
        var read = await ReadAsync(b, [Row(4, "A", "Rent", "10", ""), Row(5, "B", "Travel", "7.5", "", "Trip", new(2026, 6, 1)), Row(6, "a", "Checking", "", "10"), Row(7, "B", "Checking", "", "7"), Row(8, "", "Meals", "", ".50", "Split"), Row(9, "", "", "", "", "Only a note")]);
        Assert.Equal([("A", 2, End), ("B", 3, new DateOnly(2026, 6, 1))], read.Entries.Select(e => (e.Name, e.Lines.Count, e.Date)));
        Assert.All(read.Entries, e => Assert.Equal(ChangeState.Ready, e.State));
        Assert.Equal(["", "", "Split"], read.Entries[1].Lines.Select(l => l.Memo)); // the entry's own note isn't repeated on its lines
    }

    [Theory]
    [InlineData("Rent", "10", "", "Checking", "", "9.99", "off by $0.01")]
    [InlineData("Rint", "10", "", "Checking", "", "10", "Row 4: you don't have an account called \"Rint\"")]
    [InlineData("", "10", "", "Checking", "", "10", "Row 4: it has an amount but no account")]
    [InlineData("Rent", "ten", "", "Checking", "", "10", "Row 4: \"ten\" isn't an amount")]
    [InlineData("Rent", "10.005", "", "Checking", "", "10.005", "isn't an amount")]
    [InlineData("Rent", "-10", "", "Checking", "", "-10", "below zero")]
    [InlineData("Rent", "10", "10", "Checking", "", "10", "both a debit and a credit")]
    [InlineData("Rent", "", "", "Checking", "", "10", "it has no amount")]
    [InlineData("Accounts Receivable", "10", "", "Checking", "", "10", "only through invoices")]
    [InlineData("Undeposited Funds", "10", "", "Checking", "", "10", "only through customer payments")]
    public async Task What_is_not_clear_is_explained_and_never_guessed(string a, string debit, string credit, string a2, string debit2, string credit2, string expected)
    {
        await using var b = await TestBooks.CreateAsync();
        var e = await OneAsync(b, Row(4, "1", a, debit, credit), Row(5, "1", a2, debit2, credit2));
        Assert.Equal((ChangeState.Problem, 0), (e.State, e.Effect.Count));
        Assert.Contains(expected, e.Problem);
    }

    [Fact]
    public async Task Dates_have_to_make_sense_for_the_year()
    {
        await using var b = await TestBooks.CreateAsync();
        async Task<string> ProblemAsync(DateOnly? first, string? text = null, DateOnly? second = null) => (await OneAsync(b, Row(4, "1", "Rent", "1", "", "", first, text), Row(5, "1", "Checking", "", "1", "", second))).Problem;
        Assert.Equal("", await ProblemAsync(new(2026, 1, 1)));
        Assert.Equal("", await ProblemAsync(null, null, new(2026, 3, 1)));
        Assert.Equal("", await ProblemAsync(new(2027, 1, 1))); // an entry that reverses on the first day of the next year
        Assert.Contains("before this year began", await ProblemAsync(new(2025, 12, 31)));
        Assert.Contains("more than a year after", await ProblemAsync(new(2028, 1, 1)));
        Assert.Contains("more than one date", await ProblemAsync(new(2026, 1, 1), null, new(2026, 1, 2)));
        Assert.Contains("\"soon\" isn't a date", await ProblemAsync(null, "soon"));
        await using var june = await TestBooks.CreateAsync(7);
        await Assert.ThrowsAsync<LedgerException>(() => ReadAsync(june, [])); // that company's year doesn't end in December
    }

    [Fact]
    public async Task What_was_added_is_not_offered_again()
    {
        await using var b = await TestBooks.CreateAsync();
        ChangeRow[] rows = [Row(4, "1", "Rent", "10", ""), Row(5, "1", "Checking", "", "10"), Row(6, "2", "Checking", "", "10"), Row(7, "2", "Rent", "4", ""), Row(8, "2", "Rent", "6", "")]; // two alike, written differently
        async Task<ChangeState[]> StatesAsync() => [.. (await ReadAsync(b, rows)).Entries.Select(e => e.State)];
        await b.PostAsync(b.Entry("2026-12-31", ("Rent", 10), ("Checking", -10))); // an ordinary one isn't from the accountant
        Assert.Equal([ChangeState.Ready, ChangeState.Ready], await StatesAsync());
        var entries = (await ReadAsync(b, rows)).Entries;
        await AddAsync(b, entries[0]);
        Assert.Equal([ChangeState.Added, ChangeState.Ready], await StatesAsync());
        await AddAsync(b, entries[1]);
        Assert.Equal([ChangeState.Added, ChangeState.Added], await StatesAsync());
        await using (var db = b.Open()) { var one = await db.Transactions.Where(t => t.IsAdjusting).FirstAsync(); await new LedgerService(db).VoidAsync(one.Id, one.Version, one.Type, "t"); }
        Assert.Equal([ChangeState.Added, ChangeState.Ready], await StatesAsync());
    }

    [Fact]
    public async Task It_says_when_the_books_moved_after_the_file_was_made()
    {
        await using var b = await TestBooks.CreateAsync();
        await b.PostAsync(b.Entry("2026-05-01", ("Rent", 100), ("Checking", -100)));
        var then = await DoAsync(b, (_, s) => s.BalancesAsync(End));
        Task<AccountantChanges> AgainAsync() => DoAsync(b, (_, s) => s.ReadAsync(new(End, "Somebody Else", DateTime.UtcNow, then, [], []), "t"));
        Assert.Equal((0, "Somebody Else"), ((await AgainAsync()).Since.Count, (await AgainAsync()).OtherCompany));
        await b.PostAsync(b.Entry("2026-12-31", ("Rent", 5), ("Checking", -5)) with { IsAdjusting = true }); // the accountant's own change
        await b.PostAsync(b.Entry("2027-01-01", ("Rent", 7), ("Checking", -7))); // next year
        Assert.Empty((await AgainAsync()).Since);
        await b.PostAsync(b.Entry("2026-12-31", ("Travel", 20), ("Checking", -20)));
        Assert.Equal([("Checking", -100m, -120m), ("Travel", 0m, 20m)], (await AgainAsync()).Since.Select(s => (s.Account, s.Then, s.Now)));
    }

    [Fact]
    public async Task The_workbook_makes_the_whole_trip()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        await owner.PostAsync("/api/journal", await owner.JournalAsync("2025-05-05", 1234.5m));
        using var book = new XLWorkbook(new MemoryStream(await owner.BytesAsync("/api/year-end/2025/changes")));
        var (changes, questions) = (book.Worksheet("Changes"), book.Worksheet("Questions"));
        Assert.Equal(XLWorksheetVisibility.VeryHidden, book.Worksheet("Smart Ledger").Visibility);
        var names = book.Worksheet("Accounts").Column(1).CellsUsed().Select(c => c.GetText()).ToList();
        Assert.Contains("Depreciation", names);
        Assert.DoesNotContain("Accounts Receivable", names);

        // What people really type: dates, text, and formulas.
        changes.Cell("A4").Value = 1; changes.Cell("B4").Value = new DateTime(2025, 12, 31); changes.Cell("C4").Value = "Depreciation"; changes.Cell("D4").FormulaA1 = "0.1+0.2"; changes.Cell("F4").Value = "Small tools";
        changes.Cell("A5").Value = 1; changes.Cell("C5").Value = "Accumulated Depreciation"; changes.Cell("E5").Value = "0.30";
        questions.Cell("A4").Value = "=What was the May entry for?";
        using var filled = new MemoryStream();
        book.SaveAs(filled, new SaveOptions { EvaluateFormulasBeforeSaving = true });
        // Some programs save a formula without its answer, and it isn't worked out here.
        using (var unanswered = new MemoryStream()) { book.SaveAs(unanswered); Assert.Contains("a formula with no answer", (await owner.PostAsync("/api/accountant/changes", unanswered.ToArray())).GetProperty("entries")[0].GetProperty("problem").GetString()); }
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Put, "/api/company/closing-date", new { closingDate = "2025-12-31" });

        var read = await owner.PostAsync("/api/accountant/changes", filled.ToArray());
        var e = Assert.Single(read.GetProperty("entries").EnumerateArray());
        Assert.Equal("", e.GetProperty("problem").GetString());
        Assert.Equal(("Ready", "2025-12-31", "Small tools", true, 0), (e.GetProperty("state").GetString(), e.GetProperty("date").GetString(), e.GetProperty("memo").GetString(), e.GetProperty("isLocked").GetBoolean(), read.GetProperty("newQuestions").GetInt32()));
        Assert.Equal(0.3m, e.GetProperty("lines")[0].GetProperty("debit").GetDecimal());
        Assert.Equal(("", 0), (read.GetProperty("otherCompany").GetString(), read.GetProperty("since").GetArrayLength()));
        var entry = new { date = "2025-12-31", number = "", memo = "Small tools", isAdjusting = true, overrideReason = "Change from our accountant", lines = e.GetProperty("lines") };
        await owner.PostAsync("/api/journal", entry);
        read = await owner.PostAsync("/api/accountant/changes", filled.ToArray());
        Assert.Equal(("Added", 0), (read.GetProperty("entries")[0].GetProperty("state").GetString(), read.GetProperty("newQuestions").GetInt32()));

        // The question waits on Home until it's answered, and the answer goes back.
        int Waiting(JsonElement home) => home.GetProperty("tasks").EnumerateArray().Count(t => t.GetProperty("kind").GetString() == "AccountantAsked");
        Assert.Equal(1, Waiting(await owner.GetAsync("/api/overview")));
        var id = (await owner.GetAsync("/api/accountant/questions"))[0].GetProperty("id").GetInt32();
        await owner.ExpectAsync(HttpStatusCode.OK, HttpMethod.Put, $"/api/accountant/questions/{id}", new { answer = " Our first sale " });
        Assert.Equal(0, Waiting(await owner.GetAsync("/api/overview")));
        using var next = new XLWorkbook(new MemoryStream(await owner.BytesAsync("/api/year-end/2025/changes")));
        Assert.Equal(("=What was the May entry for?", "Our first sale"), (next.Worksheet("Questions").Cell("A4").GetText(), next.Worksheet("Questions").Cell("B4").GetText()));
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Get, $"/api/year-end/{DateTime.Today.Year}/changes"); // not over yet
    }

    [Fact]
    public async Task Other_files_are_turned_away()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        using var other = new XLWorkbook(); other.AddWorksheet("Changes").Cell("A4").Value = 1;
        using var bytes = new MemoryStream(); other.SaveAs(bytes);
        foreach (var bad in new[] { bytes.ToArray(), "not a workbook"u8.ToArray(), [] })
            Assert.Contains("isn't the file Smart Ledger made", (await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/accountant/changes", bad)).ToString());
        // One that unpacks to far more than its size.
        using var bomb = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(bomb, System.IO.Compression.ZipArchiveMode.Create, true)) { using var s = zip.CreateEntry("x").Open(); for (var i = 0; i < 70; i++) s.Write(new byte[1_000_000]); }
        Assert.Contains("too big", (await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/accountant/changes", bomb.ToArray())).ToString());
    }
}
