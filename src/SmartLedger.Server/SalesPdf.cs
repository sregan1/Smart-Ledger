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

/// <summary>Draws the documents sent to customers as PDFs.  They all share one look.</summary>
public static class SalesPdf
{
    private static readonly Color Muted = Color.FromRgb(90, 100, 115);
    private static readonly Color Rule = Color.FromRgb(205, 212, 222);
    private static readonly Color Shade = Color.FromRgb(241, 245, 249);

    static SalesPdf() => UseFonts();

    public static void UseFonts()
    {
        if (OperatingSystem.IsWindows()) GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        else GlobalFontSettings.FontResolver ??= new IncludedFont();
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

    /// <summary>What the company chose, worked out into colors.  Without a color, everything is black and gray.</summary>
    private sealed class Look(CompanySettings c)
    {
        private readonly Rgb? chosen = c.LookColor == "" ? null : Looks.Parse(c.LookColor);
        public DocumentLayout Layout => c.LookLayout;
        public bool Tight => c.LookLayout == DocumentLayout.Compact;
        public bool ShowQuantity => c.ShowQuantity;
        public bool ShowRate => c.ShowRate;
        public string QuantityName => c.QuantityName;
        /// <summary>Behind the title in the modern layout.</summary>
        public Color Band => Of(chosen ?? new(51, 65, 85));
        public Color OnBand => Of(Looks.On(chosen ?? new(51, 65, 85)));
        public Color Ink => chosen is { } color ? Of(Looks.Ink(color)) : Colors.Black;
        public Color Shade => chosen is { } color ? Of(Looks.Tint(color)) : SalesPdf.Shade;
        private static Color Of(Rgb x) => Color.FromRgb(x.R, x.G, x.B);
    }

    private sealed record Item(string Text, long QuantityE4, long RateE4, long Cents);
    private sealed record Figure(string Label, long Cents, bool Strong = false);

    /// <param name="applied">Payments and credits so far.</param>
    /// <param name="writtenOff">Closed without being paid, so it must not say so.</param>
    /// <param name="time">Listed on their own page.  Leave empty for none.</param>
    public static byte[] Invoice(CompanySettings company, SalesDocument sale, long applied, IReadOnlyList<TimeEntry> time, bool writtenOff = false, IReadOnlyList<OwnFact>? own = null)
    {
        var invoice = sale.Transaction.Type == TransactionType.Invoice;
        var receipt = sale.ReceiptPayment;
        var title = receipt is not null ? "Sales receipt" : invoice ? "Invoice" : "Credit memo";
        List<(string, string)> facts = [("Number", sale.Transaction.Number), ("Date", Date(sale.Transaction.Date))];
        var owed = sale.Transaction.IsVoid ? 0 : sale.TotalCents - applied;
        if (receipt is not null) facts.Add(("Paid by", $"{(receipt.Method == PaymentMethod.Ach ? "ACH" : receipt.Method.ToString())} {receipt.Transaction.Number}".Trim()));
        else if (invoice) facts.AddRange([("Terms", sale.TermName), ("Due", Date(sale.DueDate)), ("Amount due", Money.Format(owed))]);
        facts.Insert(2, ("Your PO", sale.PoNumber));
        var look = new Look(company);
        var (document, section) = Start(company, look, title, sale.Transaction.Number, facts, sale.Transaction.IsVoid ? "VOID" : invoice && owed == 0 && applied != 0 && !writtenOff ? "PAID" : "", receipt is not null ? "Received from" : invoice ? "Bill to" : "Credit to", sale.BillTo, own);
        Items(section, look, sale.Lines.OrderBy(l => l.LineNumber).Select(l => new Item(l.Description == "" ? l.Service?.Name ?? "" : l.Description, l.QuantityE4, l.RateE4, l.Cents)));
        List<Figure> figures = [.. Tax(sale.TaxName, sale.TaxPercentE4, sale.TaxCents, sale.TotalCents)];
        // The total and what's owed are the same until something is paid, so only one of them is shown.
        var same = applied == 0 && !sale.Transaction.IsVoid;
        if (!same || !invoice) figures.Add(new("Total", sale.TotalCents, same));
        if (applied != 0) figures.Add(new(receipt is not null ? "Paid" : invoice ? "Payments and credits" : "Used", -applied));
        if (invoice || !same) figures.Add(new(invoice ? "Amount due" : "Credit left", owed, true));
        Totals(section, look, figures);
        PayOnline(section, SalesApi.PayUrl(sale, company.PayLink, applied));
        Message(section, sale.Message);
        if (time.Count > 0) TimePage(section, look, $"Time billed on {title.ToLowerInvariant()} {sale.Transaction.Number}", time);
        return Finish(document, section, company, $"{title} {sale.Transaction.Number}");
    }

    public static byte[] Estimate(CompanySettings company, Estimate estimate, IReadOnlyList<OwnFact>? own = null)
    {
        var look = new Look(company);
        var (document, section) = Start(company, look, "Estimate", estimate.Number, [("Number", estimate.Number), ("Date", Date(estimate.Date)), ("Your PO", estimate.PoNumber), ("Good through", Date(estimate.ExpiresOn))], "", "Prepared for", estimate.BillTo, own);
        Items(section, look, estimate.Lines.OrderBy(l => l.LineNumber).Select(l => new Item(l.Description == "" ? l.Service?.Name ?? "" : l.Description, l.QuantityE4, l.RateE4, l.Cents)));
        Totals(section, look, [.. Tax(estimate.TaxName, estimate.TaxPercentE4, estimate.TaxCents, estimate.TotalCents), new("Total", estimate.TotalCents, true)]);
        Message(section, estimate.Message);
        var sign = section.AddParagraph("To accept, sign and return this page, or reply to the email it came with.");
        sign.Format.SpaceBefore = 24;
        sign.Format.KeepWithNext = true;
        sign.Format.Font.Color = Muted;
        var lines = Columns(section, 3.4, 0.4, 1.6);
        lines.Format.SpaceBefore = 26;
        var row = lines.AddRow();
        foreach (var (text, i) in new[] { ("Accepted by", 0), ("Date", 2) })
        {
            row.Cells[i].Borders.Bottom = new Border { Color = Muted, Width = 0.5 };
            row.Cells[i].AddParagraph();
        }
        var labels = lines.AddRow();
        row.KeepWith = 1;
        labels.Format.SpaceBefore = 0;
        labels.Format.Font.Color = Muted;
        Cell(labels.Cells[0], "Accepted by", false);
        Cell(labels.Cells[2], "Date", false);
        return Finish(document, section, company, $"Estimate {estimate.Number}");
    }

    public static byte[] Statement(CompanySettings company, Customer customer, CustomerStatement s, IReadOnlyList<OwnFact>? own = null)
    {
        var activity = s.Kind == StatementKind.Activity;
        var to = string.Join("\n", new[] { customer.CompanyName != "" ? customer.CompanyName : customer.Name, customer.ContactName, customer.BillingAddress }.Where(t => t != "").Distinct());
        var look = new Look(company);
        var (document, section) = Start(company, look, "Statement", "", activity ? [("From", Date(s.From!.Value)), ("To", Date(s.To))] : [("As of", Date(s.To))], "", "To", to, own);
        var list = List(section, look, [1.1, 2.4, 1.1, 1.2, 1.2], ["Date", activity ? "What happened" : "Unpaid", "Due", activity ? "Amount" : "Original amount", activity ? "Balance" : "Still owed"], rightFrom: 3);
        void Add(string date, string text, string due, string amount, decimal balance, bool late = false)
        {
            var r = list.AddRow();
            Cell(r.Cells[0], date, false);
            Cell(r.Cells[1], text, false);
            Cell(r.Cells[2], due, false);
            if (late) r.Cells[2].Format.Font.Bold = true;
            Cell(r.Cells[3], amount, true);
            Cell(r.Cells[4], Text(balance), true);
        }
        if (activity) Add(Short(s.From!.Value), "Balance before this", "", "", s.Opening);
        // Only an unpaid list can say what's late, because an activity list also shows invoices already paid.
        foreach (var l in s.Lines) Add(Short(l.Date), l.Name, l.DueDate is { } due ? Short(due) : "", Text(l.Amount), l.Balance, !activity && l.DueDate < s.To);
        if (!activity && s.Lines.Count == 0) Add("", "Nothing is owed", "", "", 0);
        section.AddParagraph().Format.SpaceAfter = 4;
        List<Figure> figures = [];
        if (s.Overdue > 0) figures.Add(new("Of this, past due", Money.ToCents(s.Overdue)));
        figures.Insert(0, new(s.Balance < 0 ? "Your credit" : "Balance due", Money.ToCents(Math.Abs(s.Balance)), true));
        Totals(section, look, figures);
        return Finish(document, section, company, $"Statement for {customer.Name}");

        static string Text(decimal amount) => Money.Format(Money.ToCents(amount));
    }

    private static IEnumerable<Figure> Tax(string name, long percentE4, long tax, long total) =>
        tax == 0 ? [] : [new("Subtotal", total - tax), new($"{name} ({Money.FromE4(percentE4):0.####}%)", tax)];

    /// <summary>Starts a page with the company, the title, and who it's for.</summary>
    private static (Document, Section) Start(CompanySettings company, Look look, string title, string number, IReadOnlyList<(string Label, string Value)> facts, string stampText, string toLabel, string to, IReadOnlyList<OwnFact>? own)
    {
        var document = new Document { Info = { Title = $"{title} {number}".Trim(), Author = company.Name } };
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

        if (look.Layout == DocumentLayout.Modern)
        {
            var band = Columns(section, 3.8, 3.2);
            band.LeftPadding = band.RightPadding = 10;
            band.Rows.LeftIndent = -4; // lines up with the tables below
            band.TopPadding = band.BottomPadding = 9;
            var across = band.AddRow();
            across.VerticalAlignment = VerticalAlignment.Center;
            across.Shading.Color = look.Band;
            across.Format.Font.Color = look.OnBand;
            across.Cells[0].AddParagraph().AddFormattedText(company.Name, TextFormat.Bold).Size = 14;
            Heading(across.Cells[1], 18, 0);
            section.AddParagraph().Format.SpaceAfter = 2;
        }
        if (look.Tight)
        {
            normal.Font.Size = 8.5;
            var (sides, r) = Row(2.6, 2.1, 2.3);
            Name(r.Cells[0], 1.8, 0.55, 10.5);
            r.Cells[1].AddParagraph(toLabel).Format.Font.Color = Muted;
            Lines(r.Cells[1], to, null);
            Heading(r.Cells[2], 14, 3);
            Facts(r.Cells[2], 1.15, 2.15, 10);
            Stamp(r.Cells[2], 13);
            sides.Borders.Bottom = new Border { Color = Rule, Width = 0.5 };
            sides.BottomPadding = 6;
        }
        else
        {
            var (_, r) = Row(3.8, 3.2);
            // The modern layout already has the name across the top.
            Name(r.Cells[0], 2.6, 0.9, look.Layout == DocumentLayout.Modern ? 0 : 12);
            if (look.Layout == DocumentLayout.Classic) Heading(r.Cells[1], 20, 6);
            Facts(r.Cells[1], 1.75, 3.05, 11);
            Stamp(r.Cells[1], 18);
            var billTo = section.AddParagraph(toLabel);
            billTo.Format.SpaceBefore = 16;
            billTo.Format.Font.Color = Muted;
            Lines(section, to, null);
        }
        if (own?.Count > 0)
        {
            section.AddParagraph().Format.Font.Size = 4;
            var list = Columns(section, 1.8, 5.2);
            foreach (var (label, value) in own)
            {
                var r = list.AddRow();
                r.Cells[0].Format.Font.Color = Muted;
                Cell(r.Cells[0], label, false);
                Cell(r.Cells[1], value, false);
            }
        }
        section.AddParagraph().Format.SpaceAfter = 4;
        return (document, section);

        (Table, Row) Row(params double[] inches) { var table = Columns(section, inches); return (table, table.AddRow()); }

        void Name(Cell cell, double wide, double tall, double size)
        {
            if (company.Logo is not null)
            {
                var logo = cell.AddParagraph().AddImage("base64:" + Convert.ToBase64String(company.Logo));
                logo.LockAspectRatio = true;
                // Fit inside the space, whatever the shape.
                using var stream = new MemoryStream(company.Logo);
                using var image = XImage.FromStream(stream);
                if ((double)image.PixelWidth / image.PixelHeight > wide / tall) logo.Width = Unit.FromInch(wide); else logo.Height = Unit.FromInch(tall);
            }
            if (size > 0)
            {
                var name = cell.AddParagraph();
                name.Format.SpaceBefore = company.Logo is null ? 0 : 6;
                name.AddFormattedText(company.Name, TextFormat.Bold).Size = size;
            }
            Lines(cell, string.Join("\n", new[] { company.Address, company.Phone, company.Email, company.Website }.Where(t => t != "")), Muted);
        }

        void Heading(Cell cell, double size, double after)
        {
            var heading = cell.AddParagraph(title.ToUpperInvariant());
            heading.Format.Alignment = ParagraphAlignment.Right;
            heading.Format.Font.Size = size;
            heading.Format.Font.Bold = true;
            heading.Format.SpaceAfter = after;
            if (look.Layout != DocumentLayout.Modern) heading.Format.Font.Color = look.Ink;
        }

        void Facts(Cell cell, double labelEnd, double valueEnd, double strongSize)
        {
            foreach (var (label, value) in facts.Where(f => f.Value != ""))
            {
                // Tab stops line the labels and the values up in two columns.
                var p = cell.AddParagraph();
                p.Format.AddTabStop(Unit.FromInch(labelEnd), TabAlignment.Right);
                p.Format.AddTabStop(Unit.FromInch(valueEnd), TabAlignment.Right);
                p.AddTab();
                p.AddFormattedText(label).Color = Muted;
                p.AddTab();
                var strong = label is "Amount due" or "Balance due";
                p.AddFormattedText(value, strong ? TextFormat.Bold : TextFormat.NotBold).Size = strong ? strongSize : normal.Font.Size;
            }
        }

        void Stamp(Cell cell, double size)
        {
            if (stampText == "") return;
            var stamp = cell.AddParagraph(stampText);
            stamp.Format.Alignment = ParagraphAlignment.Right;
            stamp.Format.Font = new Font { Size = size, Bold = true, Color = stampText == "PAID" ? Colors.SeaGreen : Colors.Firebrick };
        }
    }

    private static void Items(Section section, Look look, IEnumerable<Item> items)
    {
        // What's hidden gives its room to the description.  The amount always shows.
        List<(string Name, double Inches, Func<Item, string> Text)> columns = [("Amount", 1.2, l => Money.Format(l.Cents))];
        if (look.ShowRate) columns.Insert(0, ("Rate", 1.1, l => Rate(l.RateE4)));
        if (look.ShowQuantity) columns.Insert(0, (look.QuantityName, Math.Max(0.8, 0.09 * look.QuantityName.Length), l => Money.FromE4(l.QuantityE4).ToString("#,##0.####", CultureInfo.InvariantCulture)));
        var table = Columns(section, [7 - columns.Sum(c => c.Inches), .. columns.Select(c => c.Inches)]);
        table.TopPadding = table.BottomPadding = look.Tight ? 2 : 4;
        table.Borders.Bottom = new Border { Color = Rule, Width = 0.5 };
        var header = table.AddRow();
        header.HeadingFormat = true; // repeats on every page
        header.Shading.Color = look.Shade;
        header.Format.Font.Bold = true;
        Cell(header.Cells[0], "Description", false);
        for (var i = 0; i < columns.Count; i++) Cell(header.Cells[i + 1], columns[i].Name, true);
        foreach (var line in items)
        {
            var r = table.AddRow();
            Lines(r.Cells[0], line.Text, null);
            for (var i = 0; i < columns.Count; i++) Cell(r.Cells[i + 1], columns[i].Text(line), true);
        }
    }

    private static void Totals(Section section, Look look, IEnumerable<Figure> figures)
    {
        var totals = Columns(section, 4.2, 1.6, 1.2);
        totals.TopPadding = totals.BottomPadding = 3;
        Row? before = null;
        foreach (var (label, cents, strong) in figures)
        {
            var r = totals.AddRow();
            // The figures stay together on one page.
            if (before is not null) before.KeepWith = 1;
            before = r;
            r.Format.Font.Bold = strong;
            if (strong) { r.Format.Font.Size = 11.5; r.Cells[1].Shading.Color = r.Cells[2].Shading.Color = look.Shade; }
            Cell(r.Cells[1], label, true);
            Cell(r.Cells[2], Money.Format(cents), true);
        }
    }

    /// <summary>A link that works when clicked, and can be typed in from paper.</summary>
    private static void PayOnline(Section section, string link)
    {
        if (link == "") return;
        var p = section.AddParagraph();
        p.Format.SpaceBefore = 14;
        p.Format.Alignment = ParagraphAlignment.Right;
        p.AddFormattedText("Pay online: ", TextFormat.Bold);
        var text = p.AddHyperlink(link, HyperlinkType.Web).AddFormattedText(link.Length <= 90 ? link[8..] : "open this link to pay");
        text.Color = Color.FromRgb(4, 120, 87);
        text.Underline = Underline.Single;
    }

    private static void Message(Section section, string message)
    {
        if (message == "") return;
        section.AddParagraph().Format.SpaceBefore = 10;
        Lines(section, message, null);
    }

    private static void TimePage(Section section, Look look, string title, IReadOnlyList<TimeEntry> time)
    {
        section.AddPageBreak();
        var top = section.AddParagraph(title);
        top.Format.Font.Size = 14;
        top.Format.Font.Bold = true;
        top.Format.SpaceAfter = 8;
        var list = List(section, look, [1.1, 1.8, 3.2, 0.9], ["Date", "Project", "Work", "Hours"], rightFrom: 3);
        foreach (var t in time)
        {
            var r = list.AddRow();
            Cell(r.Cells[0], Short(t.Date), false);
            Cell(r.Cells[1], t.Project.Name, false);
            Lines(r.Cells[2], string.Join("\n", new[] { t.Service?.Name ?? "", t.Notes }.Where(x => x != "")), null);
            Cell(r.Cells[3], Hours.Format(t.BillMinutes), true);
        }
        var sum = list.AddRow();
        sum.Format.Font.Bold = true;
        Cell(sum.Cells[2], "Total", true);
        Cell(sum.Cells[3], Hours.Format(time.Sum(t => t.BillMinutes)), true);
    }

    /// <summary>A plain ruled list with a shaded heading that repeats on every page.</summary>
    private static Table List(Section section, Look look, double[] inches, string[] headings, int rightFrom)
    {
        var list = Columns(section, inches);
        list.TopPadding = list.BottomPadding = 3;
        list.Borders.Bottom = new Border { Color = Rule, Width = 0.5 };
        var head = list.AddRow();
        head.HeadingFormat = true;
        head.Shading.Color = look.Shade;
        head.Format.Font.Bold = true;
        for (var i = 0; i < headings.Length; i++) Cell(head.Cells[i], headings[i], i >= rightFrom);
        return list;
    }

    private static byte[] Finish(Document document, Section section, CompanySettings company, string name)
    {
        var footer = section.Footers.Primary.AddParagraph($"{company.Name}  ·  {name}  ·  Page ");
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
    private static string Short(DateOnly date) => date.ToString("MMM d, yyyy", CultureInfo.GetCultureInfo("en-US"));
    private static string Rate(long e4) => (e4 < 0 ? "-$" : "$") + Math.Abs(Money.FromE4(e4)).ToString("#,##0.00##", CultureInfo.InvariantCulture);
}
