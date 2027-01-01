using System.Net;
using System.Text.Json;
using static SmartLedger.Tests.PayLinkTests;

namespace SmartLedger.Tests;

/// <summary>Fields you add yourself.  They're only words: kept, searched, and printed if you say so.</summary>
public class OwnFieldTests
{
    private static async Task<int> AddAsync(ApiClient owner, string on, string name, bool prints = true) =>
        (await owner.PostAsync("/api/own-fields", new { on, name, prints, isActive = true })).EnumerateArray().Single(f => f.GetProperty("name").GetString() == name && f.GetProperty("on").GetString() == on).GetProperty("id").GetInt32();
    private static Dictionary<string, string> Own(params (int Id, string Value)[] values) => values.ToDictionary(v => v.Id.ToString(), v => v.Value);
    private static object Customer(string name, object? own) => new { name, companyName = "", contactName = "", email = "", phone = "", billingAddress = "", notes = "", termId = (int?)null, isActive = true, own };
    private static async Task<object> SaleAsync(ApiClient owner, int customer, object? own, int? project = null, int version = 0, string number = "") => new
    {
        customerId = customer, number, date = "2027-01-05", dueDate = "2027-01-05", termName = "", billTo = "Acme", message = "", taxPercent = 0m, own, version,
        lines = new[] { new { serviceId = (int?)null, description = "Advice", quantity = 1m, rate = 200m, accountId = await owner.AccountAsync("Consulting Income"), taxable = false, projectId = project } },
    };
    private static string Text(JsonElement e, int id) => e.GetProperty("own").TryGetProperty(id.ToString(), out var v) ? v.GetString()! : "";

    [Fact]
    public async Task Up_to_five_show_for_each_kind_and_names_are_unique_there()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        for (var i = 1; i <= 5; i++) await AddAsync(owner, "Customer", $"Field {i}");
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/own-fields", new { on = "Customer", name = "Field 6", prints = false, isActive = true });
        await AddAsync(owner, "Project", "Field 1"); // another kind has its own five
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/own-fields", new { on = "Project", name = "field 1", prints = false, isActive = true });
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/own-fields", new { on = "Project", name = " ", prints = false, isActive = true });
        // Hiding one makes room, and showing it again needs room.
        var first = (await owner.GetAsync("/api/own-fields"))[0].GetProperty("id").GetInt32();
        await owner.ExpectAsync(HttpStatusCode.OK, HttpMethod.Put, $"/api/own-fields/{first}", new { on = "Customer", name = "Field 1", prints = false, isActive = false });
        await AddAsync(owner, "Customer", "Field 6");
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Put, $"/api/own-fields/{first}", new { on = "Customer", name = "Field 1", prints = false, isActive = true });
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Put, $"/api/own-fields/{first}", new { on = "Project", name = "Field 9", prints = false, isActive = false });
    }

    [Fact]
    public async Task What_is_filled_in_is_kept_until_it_is_changed()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var (vendor, dept) = (await AddAsync(owner, "Customer", "Vendor number"), await AddAsync(owner, "Invoice", "Department"));
        var c = await owner.PostAsync("/api/customers", Customer("Acme", Own((vendor, "  V-88 \"A\"  "))));
        Assert.Equal("V-88 \"A\"", Text(c, vendor));
        var id = c.GetProperty("id").GetInt32();
        // Something that doesn't know about the fields leaves them alone, and blank clears one.
        Assert.Equal("V-88 \"A\"", Text(await owner.ExpectAsync(HttpStatusCode.OK, HttpMethod.Put, $"/api/customers/{id}", Customer("Acme", null)), vendor));
        Assert.Equal("", Text(await owner.ExpectAsync(HttpStatusCode.OK, HttpMethod.Put, $"/api/customers/{id}", Customer("Acme", Own((vendor, " ")))), vendor));
        // A field belongs to one kind of record.
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Put, $"/api/customers/{id}", Customer("Acme", Own((dept, "IT"))));
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Put, $"/api/customers/{id}", Customer("Acme", Own((vendor, new string('x', 101)))));
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Put, $"/api/customers/{id}", Customer("Acme", Own((vendor, "two\nlines"))));

        // One in use can be hidden but not deleted, and nothing filled in is lost.
        var sale = await owner.PostAsync("/api/invoices", await SaleAsync(owner, id, Own((dept, "IT"))));
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Delete, $"/api/own-fields/{dept}");
        await owner.ExpectAsync(HttpStatusCode.OK, HttpMethod.Put, $"/api/own-fields/{dept}", new { on = "Invoice", name = "Department", prints = true, isActive = false });
        var invoice = sale.GetProperty("id").GetInt32();
        Assert.DoesNotContain("Department", await PdfAsync(owner, $"/api/invoices/{invoice}/pdf"));
        Assert.Equal("IT", Text(await owner.GetAsync($"/api/invoices/{invoice}"), dept));
        Assert.Equal("IT", (await owner.GetAsync("/api/invoices"))[0].GetProperty("ownWords").GetString()); // for searching
        await owner.ExpectAsync(HttpStatusCode.OK, HttpMethod.Delete, $"/api/own-fields/{vendor}");
        Assert.Single((await owner.GetAsync("/api/own-fields")).EnumerateArray());
    }

    [Fact]
    public async Task Only_the_ones_you_choose_print()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var (vendor, secret, contract, dept) = (await AddAsync(owner, "Customer", "Vendor number"), await AddAsync(owner, "Customer", "Mood", false), await AddAsync(owner, "Project", "Contract"), await AddAsync(owner, "Invoice", "Department"));
        var id = (await owner.PostAsync("/api/customers", Customer("Acme", Own((vendor, "V-88"), (secret, "grumpy"))))).GetProperty("id").GetInt32();
        async Task<int> ProjectAsync(string name, string value) => (await owner.PostAsync("/api/projects", new { customerId = id, name, billing = "Hourly", rate = (decimal?)null, fee = (decimal?)null, includedHours = (decimal?)null, budgetHours = (decimal?)null, notes = "", isActive = true, own = Own((contract, value)) })).GetProperty("project").GetProperty("id").GetInt32();
        var (one, _) = (await ProjectAsync("One", "C-1"), await ProjectAsync("Two", "C-2"));
        var sale = (await owner.PostAsync("/api/invoices", await SaleAsync(owner, id, Own((dept, "IT")), one))).GetProperty("id").GetInt32();
        var pdf = await PdfAsync(owner, $"/api/invoices/{sale}/pdf");
        Assert.Contains("DepartmentITContractC-1VendornumberV-88", pdf);
        Assert.DoesNotContain("grumpy", pdf);
        Assert.DoesNotContain("C-2", pdf); // another project's
        // The preview before saving is the same.
        var preview = await PdfAsync(owner, (await owner.PostAsync("/api/invoices/preview-pdf", await SaleAsync(owner, id, Own((dept, "IT")), one))).GetProperty("url").GetString()!);
        Assert.Contains("DepartmentITContractC-1VendornumberV-88", preview);
        Assert.Contains("VendornumberV-88", await PdfAsync(owner, $"/api/statements/pdf?customers={id}&kind=Unpaid&to=2027-01-31"));
    }

    [Fact]
    public async Task An_estimate_and_a_recurring_invoice_hand_them_on()
    {
        await using var server = new TestServer();
        var owner = await server.SetUpAsync();
        var dept = await AddAsync(owner, "Invoice", "Department");
        var id = (await owner.PostAsync("/api/customers", Customer("Acme", null))).GetProperty("id").GetInt32();
        var made = await owner.PostAsync("/api/estimates", await SaleAsync(owner, id, Own((dept, "IT"))));
        var estimate = made.GetProperty("summary").GetProperty("id").GetInt32();
        Assert.Contains("DepartmentIT", await PdfAsync(owner, $"/api/estimates/{estimate}/pdf"));
        await owner.ExpectAsync(HttpStatusCode.OK, HttpMethod.Put, $"/api/estimates/{estimate}/answer", new { version = made.GetProperty("version").GetInt32(), answer = "Accepted", date = "2027-01-06" });
        Assert.Equal("IT", Text(await owner.PostAsync($"/api/estimates/{estimate}/draft", new { percent = 100m, amount = (decimal?)null }), dept));

        var today = DateOnly.FromDateTime(DateTime.Today);
        await owner.PostAsync("/api/recurring", new { every = "Month", lastDate = (DateOnly?)null, isActive = true, invoice = new { customerId = id, number = "Care plan", date = today, dueDate = today, termName = "", billTo = "", message = "", taxPercent = 0m, own = Own((dept, "HR")), lines = new[] { new { serviceId = (int?)null, description = "Care", quantity = 1m, rate = 50m, accountId = await owner.AccountAsync("Consulting Income"), taxable = false } } } });
        Assert.Equal("HR", (await owner.GetAsync("/api/invoices"))[0].GetProperty("ownWords").GetString());
    }
}
