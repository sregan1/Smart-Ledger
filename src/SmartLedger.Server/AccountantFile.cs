using System.Globalization;
using System.IO.Compression;
using System.Security.Claims;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

/// <summary>The workbook an accountant fills in and sends back.  It opens in Excel, so they don't need Smart Ledger.</summary>
public static class AccountantFile
{
    public const string Name = "Changes to send back.xlsx";
    private const string ChangesSheet = "Changes", QuestionsSheet = "Questions", AccountsSheet = "Accounts", StampSheet = "Smart Ledger", Version = "Smart Ledger changes 1";
    private const int FirstRow = 4, Rows = 300;
    /// <summary>Room for a busy year, while a file made to fill up the computer's memory is turned away.</summary>
    private const long MaxUnpacked = 60_000_000;
    private const int MostRows = 5000;

    public static byte[] Write(string company, DateOnly yearEnd, IReadOnlyList<Account> accounts, IReadOnlyDictionary<int, decimal> shown, string basis, IReadOnlyDictionary<int, long> balances, IReadOnlyList<AccountantQuestionInfo> questions)
    {
        using var book = new XLWorkbook();
        var year = yearEnd.ToString("MMMM d, yyyy", CultureInfo.GetCultureInfo("en-US"));
        void Title(IXLWorksheet sheet, string title, string text, int across)
        {
            sheet.Cell(1, 1).SetValue(title).Style.Font.SetBold().Font.FontSize = 14;
            sheet.Cell(2, 1).SetValue(text).Style.Alignment.SetWrapText().Alignment.Vertical = XLAlignmentVerticalValues.Top;
            sheet.Range(2, 1, 2, across).Merge();
        }
        void Heads(IXLWorksheet sheet, int row, params (string Text, double Width)[] heads)
        {
            for (var i = 0; i < heads.Length; i++) { sheet.Cell(row, i + 1).SetValue(heads[i].Text); sheet.Column(i + 1).Width = heads[i].Width; }
            sheet.Range(row, 1, row, heads.Length).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#DDEFE6")).Border.SetBottomBorder(XLBorderStyleValues.Thin);
            sheet.SheetView.FreezeRows(row);
        }

        var changes = book.AddWorksheet(ChangesSheet);
        Title(changes, $"{company}: changes for the year ended {year}", "Give each entry its own number, and use as many rows as it needs.  Pick accounts from the list.  Leave the date blank for the last day of the year.  Then save this file and send it back.  Your client sees what each entry does before adding it.", 7);
        changes.Row(2).Height = 46;
        Heads(changes, FirstRow - 1, ("Entry", 8), ("Date", 12), ("Account", 38), ("Debit", 14), ("Credit", 14), ("Why", 50), ("Off by", 12));
        changes.Range(FirstRow, 2, FirstRow + Rows - 1, 2).Style.DateFormat.Format = "m/d/yyyy";
        changes.Range(FirstRow, 4, FirstRow + Rows - 1, 5).Style.NumberFormat.Format = "#,##0.00";
        changes.Range(FirstRow, 7, FirstRow + Rows - 1, 7).Style.NumberFormat.SetFormat("#,##0.00;-#,##0.00;").Font.SetFontColor(XLColor.Red);
        var last = FirstRow + Rows - 1;
        for (var r = FirstRow; r <= last; r++) changes.Cell(r, 7).FormulaA1 = $"IF(A{r}=\"\",\"\",ROUND(SUMIF($A${FirstRow}:$A${last},A{r},$D${FirstRow}:$D${last})-SUMIF($A${FirstRow}:$A${last},A{r},$E${FirstRow}:$E${last}),2))";

        var asked = book.AddWorksheet(QuestionsSheet);
        Title(asked, "Questions", "Ask anything here, one question on each row.  Answers come back in the next file.", 2);
        Heads(asked, FirstRow - 1, ("Question", 70), ("Answer", 70));
        for (var i = 0; i < questions.Count; i++) { asked.Cell(FirstRow + i, 1).SetValue(questions[i].Text); asked.Cell(FirstRow + i, 2).SetValue(questions[i].Answer); }
        asked.Columns(1, 2).Style.Alignment.SetWrapText().Alignment.Vertical = XLAlignmentVerticalValues.Top;

        var list = book.AddWorksheet(AccountsSheet);
        Title(list, $"Accounts on {year}", $"{basis}.  Above zero is a debit, and below zero is a credit.  What customers owe, and checks not yet deposited, can't be changed by an entry, so they aren't here.  Ask about those under Questions.", 4);
        list.Row(2).Height = 46;
        Heads(list, FirstRow - 1, ("Account", 42), ("Number", 10), ("Type", 24), ("Balance", 16));
        for (var i = 0; i < accounts.Count; i++)
        {
            var (a, r) = (accounts[i], FirstRow + i);
            // Set as text, so a name that begins with "=" can't run as a formula.
            list.Cell(r, 1).SetValue(a.Name);
            list.Cell(r, 2).SetValue(a.Number);
            list.Cell(r, 3).SetValue(Words(a.Type));
            list.Cell(r, 4).SetValue(shown.GetValueOrDefault(a.Id)).Style.NumberFormat.Format = "#,##0.00;-#,##0.00";
        }
        if (accounts.Count > 0)
        {
            var choice = changes.Range(FirstRow, 3, last, 3).CreateDataValidation();
            choice.List(list.Range(FirstRow, 1, FirstRow + accounts.Count - 1, 1), true);
            // A typed account number works too, so this only warns.
            (choice.ErrorStyle, choice.ErrorTitle, choice.ErrorMessage) = (XLErrorStyle.Warning, "Not on the list", "That isn't one of the accounts on the Accounts sheet.  Use it anyway?");
        }

        // How Smart Ledger knows what this is when it comes back.
        var stamp = book.AddWorksheet(StampSheet);
        stamp.Cell(1, 1).SetValue(Version);
        stamp.Cell(2, 1).SetValue(yearEnd.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        stamp.Cell(3, 1).SetValue(DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        stamp.Cell(4, 1).SetValue(company);
        var n = 5;
        foreach (var (id, cents) in balances.OrderBy(b => b.Key)) { stamp.Cell(n, 1).SetValue(id.ToString(CultureInfo.InvariantCulture)); stamp.Cell(n++, 2).SetValue(cents.ToString(CultureInfo.InvariantCulture)); }
        stamp.Visibility = XLWorksheetVisibility.VeryHidden;
        changes.SetTabActive();

        using var output = new MemoryStream();
        book.SaveAs(output);
        return output.ToArray();
    }

    private static string Words(AccountType type) => System.Text.RegularExpressions.Regex.Replace(type.ToString(), "(?<=[a-z])([A-Z])", m => " " + m.Value.ToLowerInvariant());

    public static ChangeFile Read(byte[] data)
    {
        LedgerException Wrong() => new($"This isn't the file Smart Ledger made for your accountant.  Choose the one named \"{Name}\" that they filled in and sent back.");
        try
        {
            using (var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read))
                if (zip.Entries.Count > 1000 || zip.Entries.Sum(e => e.Length) > MaxUnpacked) throw new LedgerException("That file is too big to be your accountant's changes.");
            using var book = new XLWorkbook(new MemoryStream(data));
            if (!book.TryGetWorksheet(StampSheet, out var stamp) || Text(stamp.Cell(1, 1)) != Version || !book.TryGetWorksheet(ChangesSheet, out var changes)) throw Wrong();
            if (!DateOnly.TryParseExact(Text(stamp.Cell(2, 1)), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var yearEnd)
                || !DateTime.TryParse(Text(stamp.Cell(3, 1)), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var made)) throw Wrong();
            var balances = new Dictionary<int, long>();
            for (var r = 5; Text(stamp.Cell(r, 1)) is { Length: > 0 } id; r++) balances[int.Parse(id, CultureInfo.InvariantCulture)] = long.Parse(Text(stamp.Cell(r, 2)), CultureInfo.InvariantCulture);

            var rows = new List<ChangeRow>();
            var end = changes.LastRowUsed()?.RowNumber() ?? 0;
            if (end > MostRows) throw new LedgerException("The Changes sheet has too many rows to read.");
            for (var r = FirstRow; r <= end; r++)
            {
                var (entry, account, debit, credit, why) = (Text(changes.Cell(r, 1)), Text(changes.Cell(r, 3)), Text(changes.Cell(r, 4)), Text(changes.Cell(r, 5)), Text(changes.Cell(r, 6)));
                var (date, dateText) = Day(changes.Cell(r, 2));
                // A number filled down the column with nothing beside it isn't an entry.
                if (account == "" && debit == "" && credit == "" && why == "" && dateText == "") continue;
                rows.Add(new(r, entry, date, dateText, account, debit, credit, why));
            }
            var questions = new List<string>();
            if (book.TryGetWorksheet(QuestionsSheet, out var asked))
                for (var r = FirstRow; r <= Math.Min(asked.LastRowUsed()?.RowNumber() ?? 0, MostRows); r++) if (Text(asked.Cell(r, 1)) is { Length: > 0 } q) questions.Add(q);
            return new(yearEnd, Text(stamp.Cell(4, 1)), made, balances, rows, questions);
        }
        catch (Exception e) when (e is not LedgerException and not OutOfMemoryException) { throw Wrong(); }
    }

    /// <summary>What the cell shows when it was last saved.  A formula gives its answer, and is never worked out here.</summary>
    private static XLCellValue Value(IXLCell cell) => cell.HasFormula ? cell.CachedValue : cell.Value;
    private static string Text(IXLCell cell)
    {
        var v = Value(cell);
        if (cell.HasFormula && v.IsBlank) return "a formula with no answer";
        // A formula such as =0.1+0.2 leaves a stray crumb far past the cents.  Fifteen digits is what Excel itself shows.
        return v.IsNumber ? ((decimal)v.GetNumber()).ToString(CultureInfo.InvariantCulture) : v.IsError ? "an error" : v.ToString(CultureInfo.InvariantCulture).Trim();
    }
    private static (DateOnly?, string) Day(IXLCell cell)
    {
        var v = Value(cell);
        if (v.IsDateTime) return (DateOnly.FromDateTime(v.GetDateTime()), "date");
        if (v.IsNumber) return v.GetNumber() is > 20000 and < 80000 and var n ? (DateOnly.FromDateTime(DateTime.FromOADate(n)), "date") : (null, Text(cell));
        var text = Text(cell);
        return (DateOnly.TryParse(text, CultureInfo.GetCultureInfo("en-US"), out var day) ? day : null, text);
    }

    /// <summary>A file for a finished year, with your answers so far.</summary>
    public static async Task<byte[]> MakeAsync(LedgerDb db, ReportService reports, AccountantService accountant, DateOnly yearEnd)
    {
        var shown = await reports.TrialBalanceAsync(yearEnd);
        return Write(await db.Company.Select(c => c.Name).SingleAsync(), yearEnd, await accountant.AccountsAsync(), shown.Rows.ToDictionary(r => r.AccountId, r => r.Debit - r.Credit), shown.CashBasis ? "Cash basis" : "Accrual basis",
            await accountant.BalancesAsync(yearEnd), await accountant.QuestionsAsync(yearEnd));
    }

    public static void MapAccountant(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/accountant");
        // The body is the file itself.
        group.MapPost("/changes", async (HttpRequest request, AccountantService service, ClaimsPrincipal user) => await service.ReadAsync(Read(await SpendingApi.ReadBodyAsync(request)), user.UserName()));
        group.MapGet("/questions", (AccountantService service) => service.QuestionsAsync());
        group.MapPut("/questions/{id:int}", async (int id, AnswerInput input, AccountantService service, ClaimsPrincipal user) => { await service.AnswerAsync(id, input.Answer, user.UserName()); return await service.QuestionsAsync(); });
    }
}
