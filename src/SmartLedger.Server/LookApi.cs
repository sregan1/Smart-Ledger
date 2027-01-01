using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

/// <param name="Color">Such as #047857, or blank for plain black and gray.</param>
/// <param name="QuantityName">The heading over quantities, such as Hours.</param>
public record DocumentLook(DocumentLayout Layout, string Color, bool ShowQuantity, bool ShowRate, string QuantityName);

/// <summary>How invoices, estimates, and statements look.  It never changes an amount.</summary>
public static class LookApi
{
    public static void MapLook(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/company/look");
        group.MapGet("/", async (LedgerDb db) => await db.Company.Select(c => new DocumentLook(c.LookLayout, c.LookColor, c.ShowQuantity, c.ShowRate, c.QuantityName)).SingleAsync());
        group.MapPut("/", async (DocumentLook input, LedgerDb db, ClaimsPrincipal user) =>
        {
            Apply(await db.Company.SingleAsync(), input);
            db.Note(user.UserName(), "Changed", "Company", CompanySettings.SingletonId, "The look of invoices changed");
            await db.SaveChangesAsync();
            return TypedResults.NoContent();
        });
        // A made-up invoice, so nothing private is needed to see the difference.
        group.MapPost("/preview", async (DocumentLook input, LedgerDb db, PdfPreviews previews) =>
        {
            var company = await db.Company.AsNoTracking().SingleAsync();
            Apply(company, input);
            return previews.Hold(SalesPdf.Invoice(company, Sample(company), 0, [], own: [.. (await db.OwnFields.Where(f => f.Prints && f.IsActive).OrderBy(f => f.Id).Select(f => f.Name).ToListAsync()).Select(f => new OwnFact(f, "Example"))]));
        });
    }

    private static void Apply(CompanySettings c, DocumentLook input)
    {
        if (!Enum.IsDefined(input.Layout)) throw new LedgerException("Choose one of the layouts.");
        var name = input.QuantityName.Trim();
        if (name.Length > 20) throw new LedgerException("Keep the heading to 20 characters or fewer.");
        (c.LookLayout, c.LookColor, c.ShowQuantity, c.ShowRate, c.QuantityName) = (input.Layout, Looks.Check(input.Color), input.ShowQuantity, input.ShowRate, name == "" ? "Quantity" : name);
    }

    private static SalesDocument Sample(CompanySettings company)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        SalesLine Line(int n, string text, decimal quantity, decimal rate) => new() { LineNumber = n, Description = text, QuantityE4 = Money.ToE4(quantity), RateE4 = Money.ToE4(rate), Cents = Money.ToCents(quantity * rate) };
        SalesLine[] lines = [Line(1, "Planning workshop\nHalf a day, with a written summary", 4, 175), Line(2, "Project management", 12.5m, 150), Line(3, "Travel", 1, 86.4m)];
        return new()
        {
            Transaction = new() { Type = TransactionType.Invoice, Number = "1001", Date = today }, DueDate = today.AddDays(30), TermName = "Net 30", BillTo = "Example Customer\n100 Main Street\nSpringfield, ST 00000", Message = company.InvoiceMessage,
            TotalCents = lines.Sum(l => l.Cents), Lines = [.. lines],
        };
    }
}
