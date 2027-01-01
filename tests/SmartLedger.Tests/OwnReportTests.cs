using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text.Json;
using MimeKit;

namespace SmartLedger.Tests;

/// <summary>Reports you design yourself.  Whatever is left out, what's shown has to add up.</summary>
public class OwnReportTests
{
    private const string Year = "From=2026-01-01&To=2026-12-31";

    /// <summary>Two customers, a project, two vendors, a tag, and an own field on invoices.  One invoice is half paid, and one bill isn't paid.</summary>
    private sealed class Office : IAsyncDisposable
    {
        public required TestServer Server { get; init; }
        public required ApiClient Owner { get; init; }
        public Dictionary<string, int> Ids { get; } = [];

        public static async Task<Office> OpenAsync()
        {
            var server = new TestServer();
            var o = new Office { Server = server, Owner = await server.SetUpAsync() };
            var (owner, ids) = (o.Owner, o.Ids);
            foreach (var a in new[] { "Consulting Income", "Rent", "Meals", "Checking" }) ids[a] = await owner.AccountAsync(a);
            foreach (var c in new[] { "Acme", "Globex" }) ids[c] = (await owner.PostAsync("/api/customers", new { name = c, companyName = "", contactName = "", email = "", phone = "", billingAddress = "", notes = "", termId = (int?)null, isActive = true })).GetProperty("id").GetInt32();
            foreach (var v in new[] { "Landlord", "Cafe" }) ids[v] = (await owner.PostAsync("/api/vendors", new { name = v, email = "", phone = "", address = "", notes = "", accountId = (int?)null, is1099 = false, isActive = true })).GetProperty("id").GetInt32();
            ids["Training"] = (await owner.PostAsync("/api/tags", new { name = "Training", isActive = true }))[0].GetProperty("id").GetInt32();
            ids["Department"] = (await owner.PostAsync("/api/own-fields", new { on = "Invoice", name = "Department", prints = false, isActive = true }))[0].GetProperty("id").GetInt32();
            ids["Move"] = (await owner.PostAsync("/api/projects", new { customerId = ids["Acme"], name = "Move", billing = "Hourly", rate = (decimal?)null, fee = (decimal?)null, includedHours = (decimal?)null, budgetHours = (decimal?)null, notes = "", isActive = true })).GetProperty("project").GetProperty("id").GetInt32();
            // $1,000 for Acme, of which $300 is for the project, and $500 for Globex.
            ids["First"] = await o.SaleAsync("Acme", "2026-03-10", "IT", ("Advice", 700m, null, null), ("Moving", 300m, "Move", "Training"));
            ids["Second"] = await o.SaleAsync("Globex", "2026-04-02", "", ("Class", 500m, null, "Training"));
            await owner.PostAsync("/api/payments", new { customerId = ids["Acme"], date = "2026-05-20", amount = 500m, method = "Ach", reference = "", accountId = ids["Checking"], memo = "", applied = new[] { new { invoiceId = ids["First"], amount = 500m } } });
            await owner.PostAsync("/api/expenses", new { date = "2026-03-15", vendorId = ids["Cafe"], accountId = ids["Checking"], isRefund = false, reference = "", memo = "Lunch", version = 0, lines = new[] { new { accountId = ids["Meals"], description = "", amount = 40.25m, projectId = (int?)ids["Move"] } } });
            await owner.PostAsync("/api/expenses", new { date = "2026-03-16", vendorId = (int?)null, accountId = ids["Checking"], isRefund = true, reference = "", memo = "Money back", version = 0, lines = new[] { new { accountId = ids["Meals"], description = "", amount = 10m } } });
            await owner.PostAsync("/api/bills", new { vendorId = ids["Landlord"], isCredit = false, number = "R-4", date = "2026-04-01", dueDate = "2026-05-01", termName = "", memo = "", version = 0, lines = new[] { new { accountId = ids["Rent"], description = "April rent", amount = 900m } } });
            return o;
        }
        private async Task<int> SaleAsync(string customer, string date, string department, params (string Text, decimal Rate, string? Project, string? Tag)[] lines) => (await Owner.PostAsync("/api/invoices", new
        {
            customerId = Ids[customer], number = "", date, dueDate = date, termName = "", billTo = "", message = "", taxPercent = 0m, version = 0, own = new Dictionary<string, string> { [Ids["Department"].ToString(CultureInfo.InvariantCulture)] = department },
            lines = lines.Select(l => new { serviceId = (int?)null, description = l.Text, quantity = 1m, rate = l.Rate, accountId = Ids["Consulting Income"], taxable = false, projectId = l.Project is null ? (int?)null : Ids[l.Project], tagId = l.Tag is null ? (int?)null : Ids[l.Tag] }),
        })).GetProperty("id").GetInt32();
        public Task<JsonElement> RunAsync(string choices, bool cash = false) => Owner.GetAsync($"/api/reports/YourOwn?{Year}&CashBasis={cash}&{choices}");
        public async ValueTask DisposeAsync() => await Server.DisposeAsync();
    }

    private static decimal?[] Values(JsonElement row) => [.. row.GetProperty("values").EnumerateArray().Select(v => v.ValueKind == JsonValueKind.Null ? (decimal?)null : v.GetDecimal())];
    private static string[] Texts(JsonElement row) => [.. row.GetProperty("texts").EnumerateArray().Select(t => t.GetString()!)];
    private static string[] Lines(JsonElement report, string kind = "Detail") => [.. report.GetProperty("rows").EnumerateArray().Where(r => r.GetProperty("kind").GetString() == kind).Select(r => string.Join("|", Texts(r).Concat(Values(r).Select(v => v?.ToString("0.00", CultureInfo.InvariantCulture) ?? "-"))))];
    private static decimal?[] Total(JsonElement report) => report.GetProperty("rows").EnumerateArray().LastOrDefault() is { ValueKind: JsonValueKind.Object } last ? Values(last) : [];

    [Fact]
    public async Task Everything_together_is_the_same_as_profit_and_loss()
    {
        await using var o = await Office.OpenAsync();
        foreach (var (cash, income, costs) in new[] { (false, 1500m, 930.25m), (true, 500m, 30.25m) })
        {
            var profit = (await o.Owner.GetAsync($"/api/reports/ProfitAndLoss?{Year}&CashBasis={cash}")).GetProperty("rows").EnumerateArray().Last();
            Assert.Equal(income - costs, Values(profit)[0]);
            foreach (var group in new[] { "None", "Customer", "Vendor", "Project", "Category", "Tag", "Month" })
                foreach (var detail in new[] { true, false })
                {
                    var report = await o.RunAsync($"Group={group}&Detail={detail}", cash);
                    Assert.Equal([income, costs, income - costs], Total(report));
                    // The groups add up to the total, and the lines to their groups.
                    var groups = report.GetProperty("rows").EnumerateArray().Where(r => r.GetProperty("kind").GetString() == (detail ? "Subtotal" : "Line")).Sum(r => Values(r)[2]);
                    if (group != "None") Assert.Equal(income - costs, groups);
                    if (detail || group == "None") Assert.Equal(income - costs, report.GetProperty("rows").EnumerateArray().Where(r => r.GetProperty("kind").GetString() == "Detail").Sum(r => (Values(r)[0] ?? 0) - (Values(r)[1] ?? 0)));
                }
        }
        Assert.True((await o.Owner.GetAsync("/api/verify")).GetProperty("passed").GetBoolean());
    }

    [Fact]
    public async Task Each_choice_leaves_out_only_what_does_not_fit()
    {
        await using var o = await Office.OpenAsync();
        async Task<decimal?[]> Sum(string choices) => Total(await o.RunAsync(choices));
        Assert.Equal([1500m], await Sum("Show=Income"));
        Assert.Equal([930.25m], await Sum("Show=Costs")); // money back counts against costs
        Assert.Equal([1000m, 40.25m, 959.75m], await Sum($"CustomerId={o.Ids["Acme"]}"));
        Assert.Equal([0m, 890m, -890m], await Sum("CustomerId=0"));
        Assert.Equal([0m, 900m, -900m], await Sum($"VendorId={o.Ids["Landlord"]}"));
        Assert.Equal([1500m, -10m, 1510m], await Sum("VendorId=0"));
        Assert.Equal([300m, 40.25m, 259.75m], await Sum($"ProjectId={o.Ids["Move"]}"));
        Assert.Equal([1200m, 890m, 310m], await Sum("ProjectId=0"));
        Assert.Equal([0m, 30.25m, -30.25m], await Sum($"AccountId={o.Ids["Meals"]}"));
        Assert.Equal([800m, 0m, 800m], await Sum($"TagId={o.Ids["Training"]}"));
        Assert.Equal([700m, 930.25m, -230.25m], await Sum("TagId=0"));
        Assert.Equal([1500m, 900m, 600m], await Sum("Least=300"));
        Assert.Equal([300m, 30.25m, 269.75m], await Sum("Most=300")); // both ends are included
        Assert.Equal([0m, 40.25m, -40.25m], await Sum("Least=40.25&Most=40.25"));
        Assert.Equal([1000m, 0m, 1000m], await Sum("Words=it&Show=Both&CustomerId=" + o.Ids["Acme"])); // found in your own field, and not in the lunch
        Assert.Equal([0m, 40.25m, -40.25m], await Sum("Words=LUNCH"));
        Assert.Equal([300m], await Sum($"Show=Income&CustomerId={o.Ids["Acme"]}&TagId={o.Ids["Training"]}"));
        Assert.Empty(await Sum("Words=nothing like this"));
        // What was left out is said in words.
        Assert.Equal("Accrual basis  ·  Customer: Acme  ·  No tag  ·  At least $50.00  ·  With \"adv\"", (await o.RunAsync($"CustomerId={o.Ids["Acme"]}&TagId=0&Least=50&Words=adv")).GetProperty("basis").GetString());
    }

    [Fact]
    public async Task Columns_come_in_the_order_chosen()
    {
        await using var o = await Office.OpenAsync();
        var dept = $"own:{o.Ids["Department"]}";
        var report = await o.RunAsync($"Show=Income&Columns=Customer&Columns={dept}&Columns=Date&Columns=Tag&Columns=Description&Order=Largest");
        Assert.Equal(["Customer", "Department", "Date", "Tag", "Description"], report.GetProperty("textColumns").EnumerateArray().Select(c => c.GetString()));
        Assert.Equal(["Acme|IT|Mar 10, 2026||Advice|700.00", "Globex||Apr 2, 2026|Training|Class|500.00", "Acme|IT|Mar 10, 2026|Training|Moving|300.00"], Lines(report));
        Assert.Equal(["Apr 2, 2026|500.00", "Mar 10, 2026|700.00", "Mar 10, 2026|300.00"], Lines(await o.RunAsync("Show=Income&Columns=Date&Order=Newest")));
        // On the cash basis, half of each line counts on the day it was paid.
        Assert.Equal(["May 20, 2026|Invoice|1001|Advice|350.00", "May 20, 2026|Invoice|1001|Moving|150.00"], Lines(await o.RunAsync("Show=Income&Columns=Date&Columns=Type&Columns=Number&Columns=Description", true)));
        Assert.Equal(["March 2026|1000.00|30.25|969.75", "April 2026|500.00|900.00|-400.00"], Lines(await o.RunAsync("Group=Month"), "Line"));
        Assert.Equal(["Acme|1000.00", "Globex|500.00"], Lines(await o.RunAsync("Group=Customer&Show=Income"), "Line"));
        foreach (var bad in new[] { "Columns=Profit", "Columns=own:99", "Columns=Date&Columns=Date", "Least=5&Most=4", "Least=-1", "CustomerId=99", "ProjectId=99", "TagId=99" })
            await o.Owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Get, $"/api/reports/YourOwn?{Year}&{bad}");
        Assert.True((await o.Owner.BytesAsync($"/api/reports/YourOwn/pdf?{Year}&Group=Customer&Detail=true")).Length > 1000);
        Assert.True((await o.Owner.BytesAsync($"/api/reports/YourOwn/excel?{Year}&Group=Customer&Detail=true")).Length > 1000);
    }

    [Fact]
    public async Task A_saved_design_goes_in_a_set_and_out_by_email()
    {
        await using var o = await Office.OpenAsync();
        using var smtp = new FakeSmtp();
        var owner = o.Owner;
        object Saved(string name, object? design, string kind = "YourOwn") => new { name, kind, dates = "Fixed", from = "2026-01-01", to = "2026-12-31", cashBasis = false, compare = "None", detail = true, accountId = (int?)null, tagId = (int?)null, hide = Array.Empty<string>(), version = 0, design };
        object Design(int? project = null, params string[] columns) => new { show = "Income", group = "Customer", order = "Largest", customerId = (int?)null, vendorId = (int?)null, projectId = project, least = 300m, most = (decimal?)null, words = "", columns };
        var id = (await owner.PostAsync("/api/saved-reports", Saved("Big sales", Design(o.Ids["Move"], "Date", $"own:{o.Ids["Department"]}")))).GetProperty("id").GetInt32();
        var back = (await owner.GetAsync("/api/saved-reports")).GetProperty("reports")[0].GetProperty("design");
        Assert.Equal(("Income", "Customer", "Largest", o.Ids["Move"], 300m, 2), (back.GetProperty("show").GetString(), back.GetProperty("group").GetString(), back.GetProperty("order").GetString(), back.GetProperty("projectId").GetInt32(), back.GetProperty("least").GetDecimal(), back.GetProperty("columns").GetArrayLength()));
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, "/api/saved-reports", Saved("Bad", Design(null, "Nothing")));
        // Another kind keeps none of this.
        await owner.PostAsync("/api/saved-reports", Saved("Profit", Design(), "ProfitAndLoss"));
        Assert.Equal(JsonValueKind.Null, (await owner.GetAsync("/api/saved-reports")).GetProperty("reports")[1].GetProperty("design").ValueKind);

        // What it's about can't be deleted from under it.
        var spare = (await owner.PostAsync("/api/projects", new { customerId = o.Ids["Acme"], name = "Spare", billing = "Hourly", rate = (decimal?)null, fee = (decimal?)null, includedHours = (decimal?)null, budgetHours = (decimal?)null, notes = "", isActive = true })).GetProperty("project").GetProperty("id").GetInt32();
        var other = (await owner.PostAsync("/api/saved-reports", Saved("Spare work", Design(spare)))).GetProperty("id").GetInt32();
        await owner.ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Delete, $"/api/projects/{spare}");
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Delete, $"/api/saved-reports/{other}");
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Delete, $"/api/projects/{spare}");

        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, "/api/report-sets", new { name = "Month end", reportIds = new[] { id } });
        var set = (await owner.GetAsync("/api/saved-reports")).GetProperty("sets")[0].GetProperty("id").GetInt32();
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Put, "/api/email/smtp", new { fromName = "Acme", fromAddress = "me@acme.test", copyToSelf = false, host = "127.0.0.1", port = smtp.Port, user = "me", password = "secret" });
        var draft = await owner.GetAsync($"/api/report-sets/{set}/email");
        Assert.Equal(("Test Co: Month end", ""), (draft.GetProperty("subject").GetString(), draft.GetProperty("to").GetString()));
        Assert.Empty(smtp.Messages); // nothing goes until it's sent
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, $"/api/report-sets/{set}/email", new { to = "cpa@books.test", cc = "", subject = "Hi", body = "Here you go." });
        var file = Assert.IsType<MimePart>(Assert.Single(Assert.Single(smtp.Messages).Attachments));
        using var bytes = new MemoryStream();
        await file.Content!.DecodeToAsync(bytes);
        using var zip = new ZipArchive(bytes);
        Assert.Equal(["PDF/1 Big sales 2026-01-01 to 2026-12-31.pdf", "Excel/1 Big sales 2026-01-01 to 2026-12-31.xlsx"], zip.Entries.Select(e => e.FullName));
        Assert.Equal("cpa@books.test", (await owner.GetAsync($"/api/report-sets/{set}/email")).GetProperty("to").GetString());
        await owner.ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Post, $"/api/report-sets/{set}/email", new { to = "partner@books.test", cc = "", subject = "Hi", body = "Here you go." });
        Assert.Equal("cpa@books.test", (await owner.GetAsync($"/api/report-sets/{set}/email")).GetProperty("to").GetString()); // not replaced
    }
}
