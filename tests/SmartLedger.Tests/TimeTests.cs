using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;
using Shop = SmartLedger.Tests.PaymentTests.Shop;

namespace SmartLedger.Tests;

public class TimeTests
{
    internal static async Task<T> DoAsync<T>(Shop s, Func<TimeService, Task<T>> work)
    {
        await using var db = s.Books.Open();
        return await work(new TimeService(db, new LedgerService(db)));
    }
    private static Task DoAsync(Shop s, Func<TimeService, Task> work) => DoAsync(s, async t => { await work(t); return 0; });
    internal static Task<int> WorkAsync(Shop s, int project, string date, int minutes, int? service = null, bool billable = true, string notes = "") => DoAsync(s, t => t.SaveAsync(null, new(DateOnly.Parse(date), project, service, minutes, notes, billable), "tester"));
    private static Task<List<TimeInfo>> ListAsync(Shop s) => DoAsync(s, t => t.ListAsync(null, null, null));
    private static Task<LedgerException> RefusedAsync(Func<Task> work) => Assert.ThrowsAnyAsync<LedgerException>(work);

    [Theory]
    [InlineData(0, 7, 7), InlineData(6, 7, 12), InlineData(6, 6, 6), InlineData(6, 1, 6), InlineData(15, 15, 15), InlineData(15, 16, 30), InlineData(15, 1439, 1440)]
    public void Billed_time_rounds_up_and_never_down(int step, int worked, int billed) => Assert.Equal(billed, Hours.RoundUp(worked, step));

    [Fact]
    public void Hours_convert_without_losing_a_minute()
    {
        for (var m = 0; m < 3000; m++) Assert.Equal(m, (int)Math.Round(Money.FromE4(Hours.ToE4(m)) * 60));
        Assert.Equal((75, "1:05", "-0:07", "100:00"), (Hours.ToMinutes(1.25m), Hours.Format(65), Hours.Format(-7), Hours.Format(6000)));
        Assert.Throws<LedgerException>(() => Hours.ToMinutes(1.33m));
        Assert.Throws<LedgerException>(() => Hours.ToMinutes(-1));
    }

    [Fact]
    public async Task Both_worked_and_billed_time_are_kept()
    {
        await using var s = await Shop.OpenAsync();
        var (web, own) = (await ProjectTests.ProjectAsync(s), await ProjectTests.ProjectAsync(s, "Marketing", ProjectBilling.NotBillable));
        var early = await WorkAsync(s, web, "2027-01-04", 20);
        await DoAsync(s, t => t.SetRoundingAsync(15, "t"));
        await WorkAsync(s, web, "2027-01-05", 20);
        await WorkAsync(s, own, "2027-01-05", 61);
        await DoAsync(s, t => t.SaveAsync(early, new(new(2027, 1, 6), web, null, 20, "Now with a note"), "t"));
        Assert.Equal([(20, 30, true), (61, 75, false), (20, 20, true)], (await ListAsync(s)).OrderBy(t => t.Id == early).ThenBy(t => t.Id).Select(t => (t.Minutes, t.BillMinutes, t.IsBillable)));
        await DoAsync(s, t => t.SaveAsync(early, new(new(2027, 1, 6), web, null, 21, ""), "t"));
        Assert.Equal(30, (await ListAsync(s)).Single(t => t.Id == early).BillMinutes);
        await RefusedAsync(() => DoAsync(s, t => t.SetRoundingAsync(10, "t")));
        // Tracking time never touches the books.
        Assert.Empty(await s.Books.BalancesAsync("2027-12-31"));
        var project = (await ProjectTests.DoAsync(s, p => p.ListAsync())).Single(p => p.Id == web);
        Assert.Equal((41, true), (project.Minutes, project.InUse));
    }

    [Fact]
    public async Task The_timesheet_changes_one_entry_and_never_guesses()
    {
        await using var s = await Shop.OpenAsync();
        var web = await ProjectTests.ProjectAsync(s);
        Task Cell(string date, int minutes) => DoAsync(s, t => t.SaveCellAsync(new(DateOnly.Parse(date), web, null, minutes), "t"));
        await Cell("2027-01-04", 90);
        await Cell("2027-01-04", 45);
        Assert.Equal(45, Assert.Single(await ListAsync(s)).Minutes);
        await Cell("2027-01-04", 0);
        await Cell("2027-01-04", 0);
        Assert.Empty(await ListAsync(s));
        var id = await WorkAsync(s, web, "2027-01-05", 30, billable: false, notes: "Free call");
        await Cell("2027-01-05", 60);
        Assert.Equal((id, 60, "Free call", false), (await ListAsync(s)).Select(t => (t.Id, t.Minutes, t.Notes, t.IsBillable)).Single());
        await WorkAsync(s, web, "2027-01-05", 15);
        await RefusedAsync(() => Cell("2027-01-05", 90));
        await RefusedAsync(() => Cell("2027-01-06", -5));
        await RefusedAsync(() => Cell("2027-01-06", 1441));
        Assert.Equal(75, (await ListAsync(s)).Sum(t => t.Minutes));
    }

    [Fact]
    public async Task One_timer_runs_until_it_is_stopped()
    {
        await using var s = await Shop.OpenAsync();
        var web = await ProjectTests.ProjectAsync(s);
        var start = new DateTime(2027, 1, 4, 15, 0, 0, DateTimeKind.Utc);
        await RefusedAsync(() => DoAsync(s, t => t.StopAsync(new(web, null, "", null), start, "t")));
        await DoAsync(s, t => t.StartAsync(new(null, null, "Call"), start));
        await RefusedAsync(() => DoAsync(s, t => t.StartAsync(new(web, null, ""), start)));
        var timer = await DoAsync(s, t => t.TimerAsync(start.AddMinutes(61)));
        Assert.Equal((3660, false, "Call", start), (timer!.Seconds, timer.NeedsCheck, timer.Notes, timer.StartedAt));
        await RefusedAsync(() => DoAsync(s, t => t.StopAsync(new(0, null, "", null), start.AddMinutes(61), "t")));
        Assert.NotNull(await DoAsync(s, t => t.TimerAsync(start)));
        await DoAsync(s, t => t.StopAsync(new(web, null, "Call", null), start.AddMinutes(61).AddSeconds(29), "t"));
        Assert.Null(await DoAsync(s, t => t.TimerAsync(start)));
        Assert.Equal((61, DateOnly.FromDateTime(start.ToLocalTime())), (await ListAsync(s)).Select(t => (t.Minutes, t.Date)).Single());

        // A few seconds still count as a minute, and a forgotten timer has to be confirmed.
        await DoAsync(s, t => t.StartAsync(new(web, null, ""), start));
        await DoAsync(s, t => t.StopAsync(new(web, null, "", null), start.AddSeconds(5), "t"));
        await DoAsync(s, t => t.StartAsync(new(web, null, ""), start));
        var late = start.AddHours(8).AddSeconds(1);
        Assert.True((await DoAsync(s, t => t.TimerAsync(late)))!.NeedsCheck);
        await RefusedAsync(() => DoAsync(s, t => t.StopAsync(new(web, null, "", null), late, "t")));
        await DoAsync(s, t => t.StopAsync(new(web, null, "", 120), late, "t"));
        Assert.Equal([120, 1, 61], (await ListAsync(s)).Select(t => t.Minutes));
        await DoAsync(s, t => t.StartAsync(new(web, null, ""), start));
        await DoAsync(s, t => t.DiscardAsync());
        Assert.Equal(3, (await ListAsync(s)).Count);
    }

    [Fact]
    public async Task Mistakes_are_refused()
    {
        await using var s = await Shop.OpenAsync();
        var web = await ProjectTests.ProjectAsync(s);
        await RefusedAsync(() => WorkAsync(s, web, "2027-01-04", 0));
        await RefusedAsync(() => WorkAsync(s, web, "2027-01-04", 1441));
        await RefusedAsync(() => WorkAsync(s, 999, "2027-01-04", 10));
        await RefusedAsync(() => WorkAsync(s, web, "2027-01-04", 10, service: 999));
        await RefusedAsync(() => WorkAsync(s, web, "1970-01-04", 10));
        await RefusedAsync(() => DoAsync(s, t => t.DeleteAsync(999, "t")));
        Assert.Empty(await ListAsync(s));
    }
}
