using System.Net;
using SmartLedger.Core;
using static SmartLedger.Tests.PayLinkTests;

namespace SmartLedger.Tests;

/// <summary>How documents look.  A look may hide a column, and never an amount.</summary>
public class LookTests
{
    private static object Look(string layout = "Classic", string color = "", bool quantity = true, bool rate = true, string name = "Quantity") => new { layout, color, showQuantity = quantity, showRate = rate, quantityName = name };
    private static Task SetAsync(ApiClient owner, object look) => owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Put, "/api/company/look", look);

    [Fact]
    public void Words_can_be_read_on_every_color()
    {
        for (var r = 0; r < 256; r += 15) for (var g = 0; g < 256; g += 15) for (var b = 0; b < 256; b += 15)
        {
            var color = new Rgb((byte)r, (byte)g, (byte)b);
            Assert.True(Looks.Contrast(Looks.Ink(color), new(255, 255, 255)) >= Looks.Enough, $"{color} as words");
            Assert.True(Looks.Contrast(Looks.On(color), color) >= 4, $"words on {color}");
            Assert.True(Looks.Contrast(new(0, 0, 0), Looks.Tint(color)) >= 7, $"words on a tint of {color}");
        }
        // A color that already reads well isn't changed.
        Assert.Equal(new Rgb(4, 120, 87), Looks.Ink(Looks.Parse("#047857")));
        Assert.Equal(21, Looks.Contrast(new(0, 0, 0), new(255, 255, 255)), 3);
    }

    [Fact]
    public void Only_a_color_is_taken()
    {
        Assert.Equal("", Looks.Check(" "));
        Assert.Equal("#a1b2c3", Looks.Check(" #A1B2C3 "));
        foreach (var bad in new[] { "red", "#fff", "#12345g", "047857", "#0478571" }) Assert.Throws<LedgerException>(() => Looks.Check(bad));
    }

    [Fact]
    public async Task Books_start_with_the_look_they_always_had()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        Assert.Equal("""{"layout":"Classic","color":"","showQuantity":true,"showRate":true,"quantityName":"Quantity"}""", (await owner.GetAsync("/api/company/look")).GetRawText());
    }

    [Theory]
    [InlineData("Classic")]
    [InlineData("Modern")]
    [InlineData("Compact")]
    public async Task Every_layout_shows_every_fact_and_amount(string layout)
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var (customer, id) = await InvoiceAsync(owner, po: "PO-5");
        await SetAsync(owner, Look(layout, "#1d4ed8", name: "Hours"));
        var pdf = await PdfAsync(owner, $"/api/invoices/{id}/pdf");
        foreach (var part in new[] { "INVOICE", "Number", "YourPOPO-5", "Due", "Billto", "Acme", "Advice", "Hours", "Rate", "$200.00", "Amountdue" }) Assert.Contains(part, pdf);
        Assert.DoesNotContain("Quantity", pdf);
        var statement = await PdfAsync(owner, $"/api/statements/pdf?customers={customer}&kind=Unpaid&to=2027-01-31");
        foreach (var part in new[] { "STATEMENT", "Asof", "Balancedue", "$200.00" }) Assert.Contains(part, statement);
    }

    [Fact]
    public async Task Hours_and_rates_can_be_hidden_but_not_the_amount()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var (_, id) = await InvoiceAsync(owner);
        var before = (await owner.GetAsync($"/api/invoices/{id}")).GetRawText();
        await SetAsync(owner, Look(rate: false));
        var pdf = await PdfAsync(owner, $"/api/invoices/{id}/pdf");
        Assert.Contains("DescriptionQuantityAmount", pdf);
        Assert.Contains("Advice1$200.00", pdf);
        await SetAsync(owner, Look(quantity: false));
        Assert.Contains("DescriptionRateAmountAdvice$200.00$200.00", await PdfAsync(owner, $"/api/invoices/{id}/pdf"));
        await SetAsync(owner, Look(quantity: false, rate: false));
        Assert.Contains("DescriptionAmountAdvice$200.00", await PdfAsync(owner, $"/api/invoices/{id}/pdf"));
        Assert.Equal(before, (await owner.GetAsync($"/api/invoices/{id}")).GetRawText());
    }

    [Fact]
    public async Task An_example_changes_nothing()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        await SetAsync(owner, Look("Compact"));
        var saved = (await owner.GetAsync("/api/company/look")).GetRawText();
        var url = (await owner.PostAsync("/api/company/look/preview", Look("Modern", "#FDE047", rate: false, name: " "))).GetProperty("url").GetString()!;
        var pdf = await PdfAsync(owner, url);
        Assert.Contains("DescriptionQuantityAmount", pdf);
        Assert.Contains("$2,661.40", pdf); // 4 × 175 + 12.5 × 150 + 86.40
        Assert.Equal(saved, (await owner.GetAsync("/api/company/look")).GetRawText());
        Assert.Empty((await owner.GetAsync("/api/invoices")).EnumerateArray());
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Put, "/api/company/look", Look(color: "red"));
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Put, "/api/company/look", Look(name: new('x', 21)));
    }
}
