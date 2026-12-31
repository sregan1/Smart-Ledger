using System.Globalization;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Shapes;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

/// <summary>Draws an invoice or credit memo as a PDF.</summary>
public static class SalesPdf
{
    private static readonly Color Muted = Color.FromRgb(90, 100, 115);
    private static readonly Color Rule = Color.FromRgb(205, 212, 222);
    private static readonly Color Shade = Color.FromRgb(241, 245, 249);

    static SalesPdf() => UseFonts();

    internal static void UseFonts()
    {
        if (OperatingSystem.IsWindows()) GlobalFontSettings.UseWindowsFontsUnderWindows = true;
    }

    /// <summary>Makes sure a logo can actually be drawn, so a bad file is caught at upload and not on an invoice.</summary>
    public static void CheckLogo(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes);
            using var image = XImage.FromStream(stream);
            if (image.PixelWidth > 0 && image.PixelHeight > 0) return;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { /* explained below */ }
        throw new LedgerException("That image can't be used on invoices.  Save it again as a regular PNG or JPEG and retry.");
    }

    /// <param name="applied">Payments and credits so far.</param>
    /// <param name="time">Listed on their own page.  Leave empty for none.</param>
    public static byte[] Create(CompanySettings company, SalesDocument sale, long applied, IReadOnlyList<TimeEntry> time)
    {
        var invoice = sale.Transaction.Type == TransactionType.Invoice;
        var title = invoice ? "Invoice" : "Credit memo";
        var document = new Document { Info = { Title = $"{title} {sale.Transaction.Number}", Author = company.Name } };
        var normal = document.Styles[StyleNames.Normal]!;
        normal.Font.Name = "Arial";
        normal.Font.Size = 9.5;

        var section = document.AddSection();
        section.PageSetup = document.DefaultPageSetup.Clone();
        // US Letter.  Setting only the page format is ignored because the defaults already carry A4 sizes.
        section.PageSetup.PageWidth = Unit.FromInch(8.5);
        section.PageSetup.PageHeight = Unit.FromInch(11);
        section.PageSetup.LeftMargin = section.PageSetup.RightMargin = section.PageSetup.TopMargin = Unit.FromInch(0.75);
        section.PageSetup.BottomMargin = Unit.FromInch(0.85);

        var top = Columns(section, 3.8, 3.2);
        var row = top.AddRow();
        if (company.Logo is not null)
        {
            var logo = row.Cells[0].AddParagraph().AddImage("base64:" + Convert.ToBase64String(company.Logo));
            logo.LockAspectRatio = true;
            // Fit inside 2.6 by 0.9 inches, whatever the shape.
            using var stream = new MemoryStream(company.Logo);
            using var image = XImage.FromStream(stream);
            if ((double)image.PixelWidth / image.PixelHeight > 2.6 / 0.9) logo.Width = Unit.FromInch(2.6); else logo.Height = Unit.FromInch(0.9);
        }
        var name = row.Cells[0].AddParagraph();
        name.Format.SpaceBefore = company.Logo is null ? 0 : 6;
        name.AddFormattedText(company.Name, TextFormat.Bold).Size = 12;
        Lines(row.Cells[0], string.Join("\n", new[] { company.Address, company.Phone, company.Email, company.Website }.Where(t => t != "")), Muted);

        var heading = row.Cells[1].AddParagraph(title.ToUpperInvariant());
        heading.Format.Alignment = ParagraphAlignment.Right;
        heading.Format.Font.Size = 20;
        heading.Format.Font.Bold = true;
        heading.Format.SpaceAfter = 6;
        void Fact(string label, string value)
        {
            if (value == "") return;
            var p = row.Cells[1].AddParagraph();
            p.Format.Alignment = ParagraphAlignment.Right;
            p.AddFormattedText(label + "  ").Color = Muted;
            p.AddText(value);
        }
        Fact("Number", sale.Transaction.Number);
        Fact("Date", Date(sale.Transaction.Date));
        if (invoice)
        {
            Fact("Terms", sale.TermName);
            Fact("Due", Date(sale.DueDate));
        }
        if (sale.Transaction.IsVoid)
        {
            var stamp = row.Cells[1].AddParagraph("VOID");
            stamp.Format.Alignment = ParagraphAlignment.Right;
            stamp.Format.Font = new Font { Size = 18, Bold = true, Color = Colors.Firebrick };
        }

        var billTo = section.AddParagraph(invoice ? "Bill to" : "Credit to");
        billTo.Format.SpaceBefore = 16;
        billTo.Format.Font.Color = Muted;
        Lines(section, sale.BillTo, null);
        section.AddParagraph().Format.SpaceAfter = 4;

        var table = Columns(section, 3.9, 0.8, 1.1, 1.2);
        table.TopPadding = table.BottomPadding = 4;
        table.Borders.Bottom = new Border { Color = Rule, Width = 0.5 };
        var header = table.AddRow();
        header.HeadingFormat = true; // repeats on every page
        header.Shading.Color = Shade;
        header.Format.Font.Bold = true;
        foreach (var (text, i) in new[] { "Description", "Quantity", "Rate", "Amount" }.Select((t, i) => (t, i))) Cell(header.Cells[i], text, i > 0);
        foreach (var line in sale.Lines.OrderBy(l => l.LineNumber))
        {
            var r = table.AddRow();
            Lines(r.Cells[0], line.Description == "" ? line.Service?.Name ?? "" : line.Description, null);
            Cell(r.Cells[1], Money.FromE4(line.QuantityE4).ToString("#,##0.####", CultureInfo.InvariantCulture), true);
            Cell(r.Cells[2], Rate(line.RateE4), true);
            Cell(r.Cells[3], Money.Format(line.Cents), true);
        }

        var totals = Columns(section, 4.2, 1.6, 1.2);
        totals.TopPadding = totals.BottomPadding = 3;
        void Total(string label, long cents, bool strong = false)
        {
            var r = totals.AddRow();
            r.KeepWith = strong ? 0 : 1;
            r.Format.Font.Bold = strong;
            if (strong) { r.Format.Font.Size = 11.5; r.Cells[1].Shading.Color = r.Cells[2].Shading.Color = Shade; }
            Cell(r.Cells[1], label, true);
            Cell(r.Cells[2], Money.Format(cents), true);
        }
        if (sale.TaxCents != 0)
        {
            Total("Subtotal", sale.TotalCents - sale.TaxCents);
            Total($"{sale.TaxName} ({Money.FromE4(sale.TaxPercentE4):0.####}%)", sale.TaxCents);
        }
        Total("Total", sale.TotalCents, applied == 0 && !invoice);
        if (applied != 0) Total(invoice ? "Payments and credits" : "Used", -applied);
        if (invoice || applied != 0) Total(invoice ? "Balance due" : "Credit left", sale.Transaction.IsVoid ? 0 : sale.TotalCents - applied, strong: true);

        if (sale.Message != "")
        {
            section.AddParagraph().Format.SpaceBefore = 10;
            Lines(section, sale.Message, null);
        }

        if (time.Count > 0)
        {
            section.AddPageBreak();
            var top2 = section.AddParagraph($"Time billed on {title.ToLowerInvariant()} {sale.Transaction.Number}");
            top2.Format.Font.Size = 14;
            top2.Format.Font.Bold = true;
            top2.Format.SpaceAfter = 8;
            var list = Columns(section, 1.1, 1.8, 3.2, 0.9);
            list.TopPadding = list.BottomPadding = 3;
            list.Borders.Bottom = new Border { Color = Rule, Width = 0.5 };
            var head = list.AddRow();
            head.HeadingFormat = true;
            head.Shading.Color = Shade;
            head.Format.Font.Bold = true;
            foreach (var (text, i) in new[] { "Date", "Project", "Work", "Hours" }.Select((t, i) => (t, i))) Cell(head.Cells[i], text, i == 3);
            foreach (var t in time)
            {
                var r = list.AddRow();
                Cell(r.Cells[0], t.Date.ToString("MMM d, yyyy", CultureInfo.GetCultureInfo("en-US")), false);
                Cell(r.Cells[1], t.Project.Name, false);
                Lines(r.Cells[2], string.Join("\n", new[] { t.Service?.Name ?? "", t.Notes }.Where(x => x != "")), null);
                Cell(r.Cells[3], Hours.Format(t.BillMinutes), true);
            }
            var sum = list.AddRow();
            sum.Format.Font.Bold = true;
            Cell(sum.Cells[2], "Total", true);
            Cell(sum.Cells[3], Hours.Format(time.Sum(t => t.BillMinutes)), true);
        }

        var footer = section.Footers.Primary.AddParagraph($"{company.Name}  ·  {title} {sale.Transaction.Number}  ·  Page ");
        footer.AddPageField();
        footer.AddText(" of ");
        footer.AddNumPagesField();
        footer.Format.Alignment = ParagraphAlignment.Center;
        footer.Format.Font.Size = 8;
        footer.Format.Font.Color = Muted;

        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        using var output = new MemoryStream();
        renderer.PdfDocument.Save(output, closeStream: false);
        return output.ToArray();
    }

    private static Table Columns(Section section, params double[] inches)
    {
        var table = section.AddTable();
        table.LeftPadding = table.RightPadding = 4;
        foreach (var width in inches) table.AddColumn(Unit.FromInch(width));
        return table;
    }

    private static void Cell(Cell cell, string text, bool right)
    {
        var p = cell.AddParagraph(text);
        if (right) p.Format.Alignment = ParagraphAlignment.Right;
    }

    private static void Lines(Cell cell, string text, Color? color) => Fill(cell.AddParagraph(), text, color);
    private static void Lines(Section section, string text, Color? color) => Fill(section.AddParagraph(), text, color);
    private static void Fill(Paragraph p, string text, Color? color)
    {
        if (color is not null) p.Format.Font.Color = color.Value;
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) p.AddLineBreak();
            p.AddText(lines[i]);
        }
    }

    private static string Date(DateOnly date) => date.ToString("MMMM d, yyyy", CultureInfo.GetCultureInfo("en-US"));
    private static string Rate(long e4) => (e4 < 0 ? "-$" : "$") + Math.Abs(Money.FromE4(e4)).ToString("#,##0.00##", CultureInfo.InvariantCulture);
}
