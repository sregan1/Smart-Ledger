using System.Globalization;
using ClosedXML.Excel;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

/// <summary>Turns any report into a PDF or an Excel workbook.</summary>
public static class ReportFiles
{
    private static readonly Color Muted = Color.FromRgb(90, 100, 115);
    private static readonly Color Rule = Color.FromRgb(205, 212, 222);

    static ReportFiles() => SalesPdf.UseFonts();

    public static byte[] Pdf(Report report)
    {
        var document = new Document { Info = { Title = report.Title, Author = report.Company } };
        var normal = document.Styles[StyleNames.Normal]!;
        normal.Font.Name = "Arial";
        // Wide reports turn sideways and use smaller type to fit.
        var (texts, values) = (report.TextColumns.Count, report.Columns.Count);
        var wide = values > 4 || texts > 1;
        normal.Font.Size = values > 8 ? 6.5 : wide ? 8 : 9.5;
        var section = document.AddSection();
        section.PageSetup = document.DefaultPageSetup.Clone();
        section.PageSetup.PageWidth = Unit.FromInch(wide ? 11 : 8.5);
        section.PageSetup.PageHeight = Unit.FromInch(wide ? 8.5 : 11);
        section.PageSetup.LeftMargin = section.PageSetup.RightMargin = section.PageSetup.TopMargin = Unit.FromInch(0.6);
        section.PageSetup.BottomMargin = Unit.FromInch(0.8);

        void Heading(string text, double size, bool bold, Color? color = null)
        {
            if (text == "") return;
            var p = section.AddParagraph(text);
            p.Format.Alignment = ParagraphAlignment.Center;
            p.Format.Font.Size = size;
            p.Format.Font.Bold = bold;
            p.Format.SpaceAfter = 2;
            if (color is not null) p.Format.Font.Color = color.Value;
        }
        Heading(report.Company, 11, false);
        Heading(report.Title, 16, true);
        Heading(string.Join("  ·  ", new[] { report.Period, report.Basis }.Where(t => t != "")), 9, false, Muted);
        section.AddParagraph().Format.SpaceAfter = 4;

        var width = wide ? 9.8 : 7.3;
        var valueWidth = Math.Min(1.25, width * 0.78 / values);
        // Dates and numbers need little room.  Names and notes share the rest.
        double?[] known = [.. report.TextColumns.Select(t => texts == 1 ? null : t switch { "Date" or "Payday" => 0.9, "Type" => 1.0, "Number" => 0.8, _ => (double?)null })];
        var left = width - (values * valueWidth) - known.Sum(w => w ?? 0);
        double[] textWidths = [.. known.Select(w => w ?? left / known.Count(k => k is null))];
        var table = section.AddTable();
        table.LeftPadding = table.RightPadding = 3;
        table.TopPadding = table.BottomPadding = 2;
        foreach (var w in textWidths) table.AddColumn(Unit.FromInch(w));
        for (var i = 0; i < values; i++) table.AddColumn(Unit.FromInch(valueWidth)).Format.Alignment = ParagraphAlignment.Right;

        var header = table.AddRow();
        header.HeadingFormat = true;
        header.Format.Font.Bold = true;
        header.VerticalAlignment = VerticalAlignment.Bottom;
        header.Borders.Bottom = new Border { Color = Muted, Width = 1 };
        for (var i = 0; i < texts; i++) header.Cells[i].AddParagraph(report.TextColumns[i]);
        for (var i = 0; i < values; i++) header.Cells[texts + i].AddParagraph(report.Columns[i].Label);

        foreach (var row in report.Rows)
        {
            var r = table.AddRow();
            var strong = row.Kind is ReportRowKind.Section or ReportRowKind.Subtotal or ReportRowKind.Total;
            r.Format.Font.Bold = strong;
            if (row.Kind == ReportRowKind.Detail && texts == 1) r.Format.Font.Color = Muted;
            // A heading alone at the bottom of a page helps no one.
            if (row.Kind == ReportRowKind.Section) { r.KeepWith = 1; r.TopPadding = 6; }
            if (row.Kind is ReportRowKind.Subtotal or ReportRowKind.Total) r.Borders.Top = new Border { Color = row.Kind == ReportRowKind.Total ? Muted : Rule, Width = row.Kind == ReportRowKind.Total ? 1 : 0.5 };
            if (strong && texts > 1)
            {
                // The account name runs across all the text columns.
                r.Cells[0].MergeRight = texts - 1;
                r.Cells[0].AddParagraph(row.Texts[^1]);
            }
            else
                for (var i = 0; i < texts; i++) r.Cells[i].AddParagraph(row.Texts[i]);
            if (texts == 1) r.Cells[0].Format.LeftIndent = Unit.FromInch(0.15 * row.Level);
            for (var i = 0; i < values; i++) if (row.Values[i] is { } v) r.Cells[texts + i].AddParagraph(report.Columns[i].Kind switch
            {
                ReportValueKind.Percent => v.ToString("#,##0.0", CultureInfo.InvariantCulture) + "%",
                ReportValueKind.Hours => Hours.Format((int)v),
                _ => Money.Format(Money.ToCents(v)),
            });
        }
        if (report.Rows.Count == 0) section.AddParagraph("Nothing to report for these dates.");

        var footer = section.Footers.Primary.AddParagraph($"{report.Company}  ·  {report.Title}  ·  Made {DateTime.Now.ToString("MMM d, yyyy h:mm tt", CultureInfo.GetCultureInfo("en-US"))}  ·  Page ");
        footer.AddPageField();
        footer.AddText(" of ");
        footer.AddNumPagesField();
        footer.Format.Alignment = ParagraphAlignment.Center;
        footer.Format.Font.Size = 7.5;
        footer.Format.Font.Color = Muted;

        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        using var output = new MemoryStream();
        renderer.PdfDocument.Save(output, closeStream: false);
        return output.ToArray();
    }

    public static byte[] Excel(Report report)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet(report.Title.Length > 31 ? report.Title[..31] : string.Concat(report.Title.Where(c => !@":\/?*[]".Contains(c))));
        var (texts, values) = (report.TextColumns.Count, report.Columns.Count);
        var line = 1;
        foreach (var text in new[] { report.Company, report.Title, report.Period, report.Basis }.Where(t => t != "")) sheet.Cell(line++, 1).SetValue(text).Style.Font.Bold = line == 3;
        line++;
        for (var i = 0; i < texts; i++) sheet.Cell(line, i + 1).SetValue(report.TextColumns[i]);
        for (var i = 0; i < values; i++) sheet.Cell(line, texts + i + 1).SetValue(report.Columns[i].Label).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        sheet.Range(line, 1, line, texts + values).Style.Font.SetBold().Border.SetBottomBorder(XLBorderStyleValues.Medium);
        sheet.SheetView.FreezeRows(line);
        var first = line;
        foreach (var row in report.Rows)
        {
            line++;
            // Set as text, so a name that begins with "=" can't run as a formula.
            for (var i = 0; i < texts; i++) sheet.Cell(line, i + 1).SetValue(row.Texts[i]);
            if (texts == 1) sheet.Cell(line, 1).Style.Alignment.Indent = row.Level;
            for (var i = 0; i < values; i++)
                if (row.Values[i] is { } v)
                {
                    // Excel keeps hours as a part of a day, so they still add up there.
                    var (value, format) = report.Columns[i].Kind switch { ReportValueKind.Percent => (v / 100, "0.0%"), ReportValueKind.Hours => (v / Hours.DayMinutes, "[h]:mm"), _ => (v, "#,##0.00;-#,##0.00") };
                    sheet.Cell(line, texts + i + 1).SetValue(value).Style.NumberFormat.Format = format;
                }
            var range = sheet.Range(line, 1, line, texts + values);
            if (row.Kind is ReportRowKind.Section or ReportRowKind.Subtotal or ReportRowKind.Total) range.Style.Font.Bold = true;
            if (row.Kind is ReportRowKind.Subtotal or ReportRowKind.Total) range.Style.Border.TopBorder = row.Kind == ReportRowKind.Total ? XLBorderStyleValues.Medium : XLBorderStyleValues.Thin;
        }
        sheet.Columns().AdjustToContents(first, line, 8, 60);
        sheet.PageSetup.PageOrientation = texts > 1 || values > 4 ? XLPageOrientation.Landscape : XLPageOrientation.Portrait;
        sheet.PageSetup.FitToPages(1, 0);
        using var output = new MemoryStream();
        book.SaveAs(output);
        return output.ToArray();
    }
}
