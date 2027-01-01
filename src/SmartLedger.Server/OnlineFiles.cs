using System.Globalization;
using System.IO.Compression;
using System.Text;
using ClosedXML.Excel;
using SmartLedger.Core;

namespace SmartLedger.Server;

/// <summary>Opens what QuickBooks Online exports: one .zip of Excel files, or the files themselves.</summary>
public static class OnlineFiles
{
    /// <summary>Room for a large company, while a file made to fill up the computer's memory is turned away.</summary>
    private const long MaxUnpacked = 400_000_000;
    private const int MostFiles = 50, MostColumns = 60;

    public static OldCompany Read(IReadOnlyList<(string Name, byte[] Data)> files)
    {
        var (sheets, room) = (new List<OnlineSheet>(), MaxUnpacked);
        foreach (var (name, data) in files) Open(name, data, true);
        if (sheets.Count == 0) throw new LedgerException("There are no Excel files in that.  In QuickBooks Online, choose the gear, then Export data, and choose the file it gives you.");
        return OldOnline.Read(sheets);

        void Open(string name, byte[] data, bool canHoldMore)
        {
            if (sheets.Count >= MostFiles) throw new LedgerException("That's too many files.  Choose only the ones QuickBooks Online exported.");
            if (name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) { sheets.Add(new(name, Csv.Parse(Encoding.UTF8.GetString(data), OldBooks.MaxRows))); return; }
            if (name.EndsWith(".xls", StringComparison.OrdinalIgnoreCase)) throw new LedgerException($"{name} is in an older Excel format.  Open it in Excel, save it as an Excel Workbook (.xlsx), and choose that.");
            try
            {
                // An Excel file is a .zip too, with its own list of contents.
                using var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
                var isBook = zip.GetEntry("[Content_Types].xml") is not null;
                if (zip.Entries.Count > 2000 || zip.Entries.Sum(e => e.Length) is var size && (room -= size) < 0) throw new LedgerException("Those files are too big to read.");
                if (isBook) { Book(name, data); return; }
                if (!canHoldMore) return;
                foreach (var entry in zip.Entries.Where(e => e.Name.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) || e.Name.EndsWith(".xls", StringComparison.OrdinalIgnoreCase) || e.Name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)))
                {
                    using var stream = entry.Open();
                    using var copy = new MemoryStream();
                    stream.CopyTo(copy);
                    Open(entry.Name, copy.ToArray(), false);
                }
            }
            catch (Exception e) when (e is not LedgerException and not OutOfMemoryException) { throw new LedgerException($"{name} can't be opened.  Choose the .zip file QuickBooks Online gave you, or the Excel files inside it."); }
        }

        void Book(string name, byte[] data)
        {
            using var book = new XLWorkbook(new MemoryStream(data));
            foreach (var sheet in book.Worksheets)
            {
                var used = sheet.RangeUsed();
                if (used is null) continue;
                if (used.RowCount() > OldBooks.MaxRows) throw new LedgerException($"{name} has more than {OldBooks.MaxRows:N0} rows, which is more than Smart Ledger can read.");
                var (wide, rows) = (Math.Min(used.LastColumn().ColumnNumber(), MostColumns), new List<string[]>());
                foreach (var row in used.Rows())
                {
                    var cells = new string[wide];
                    for (var i = 0; i < wide; i++) cells[i] = Text(row.WorksheetRow().Cell(i + 1));
                    if (cells.Any(c => c != "")) rows.Add(cells);
                }
                sheets.Add(new(name, rows));
            }
        }
    }

    private static string Text(IXLCell cell)
    {
        // What it showed when it was saved.  Formulas are never worked out here.
        var v = cell.HasFormula ? cell.CachedValue : cell.Value;
        if (v.IsDateTime) return v.GetDateTime().ToString("M/d/yyyy", CultureInfo.InvariantCulture);
        // Adding up in a spreadsheet can leave a crumb far past the cents.  Anything more than a crumb stays, and is refused.
        if (v.IsNumber) return v.GetNumber() is var n && Math.Abs(n) < 1e13 && Math.Abs(n - Math.Round(n, 2)) < 1e-6 ? Math.Round((decimal)n, 2).ToString(CultureInfo.InvariantCulture) : n.ToString("R", CultureInfo.InvariantCulture);
        return v.IsError ? "an error" : v.IsBlank ? "" : v.ToString(CultureInfo.InvariantCulture).Trim();
    }
}
