using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

public record ReminderStages(IReadOnlyList<StageInput> Stages, IReadOnlyList<string> Placeholders, bool IsStandard);
public record ReminderStagesUpdate(IReadOnlyList<StageInput> Stages);
/// <param name="Days">Which reminder this is.</param>
public record ReminderSkip(int Days);
public record ReminderDraft(ReminderDue About, EmailDraft Email);

public static class ReminderApi
{
    public static void MapReminders(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/reminders");
        group.MapGet("", async (ReminderService reminders) => await reminders.DueAsync(Today));

        group.MapGet("/{invoiceId:int}", async (int invoiceId, LedgerDb db, ReminderService reminders, EmailSender sender, EmailSecrets secrets) =>
        {
            var about = await reminders.ForAsync(invoiceId, Today);
            return new ReminderDraft(about, await EmailApi.DraftAsync(await SubjectAsync(db, about), await reminders.WordingAsync(about.StageDays), sender, secrets));
        });

        group.MapPost("/{invoiceId:int}", async (int invoiceId, EmailRequest input, LedgerDb db, ReminderService reminders, SalesService sales, EmailSender sender, ClaimsPrincipal user) =>
        {
            // Checked again now, in case it was paid while the message was open.
            var about = await reminders.ForAsync(invoiceId, Today);
            var subject = await SubjectAsync(db, about);
            await EmailApi.SendAsync(db, sender, new() { TransactionId = invoiceId, ReminderDays = about.StageDays }, subject, input, user.UserName(), "Invoice", invoiceId);
            await reminders.DoneAsync(invoiceId, about.StageDays, false, user.UserName());
            if (!subject.IsSent) await sales.MarkSentAsync(invoiceId, true, user.UserName());
            return TypedResults.NoContent();
        });

        group.MapPost("/{invoiceId:int}/skip", async (int invoiceId, ReminderSkip input, ReminderService reminders, ClaimsPrincipal user) =>
        {
            await reminders.DoneAsync(invoiceId, input.Days, true, user.UserName());
            return TypedResults.NoContent();
        });

        api.MapGet("/reminder-stages", async (LedgerDb db) =>
        {
            var stages = await db.ReminderStages.AsNoTracking().OrderBy(s => s.Days).Select(s => new StageInput(s.Days, s.Subject, s.Body)).ToListAsync();
            return new ReminderStages(stages, EmailTemplates.Placeholders(EmailKind.Reminder), stages.SequenceEqual(Standard));
        });
        api.MapPut("/reminder-stages", async (ReminderStagesUpdate input, ReminderService reminders, ClaimsPrincipal user) =>
        {
            await reminders.SaveStagesAsync(input.Stages, user.UserName());
            return TypedResults.NoContent();
        });
        api.MapDelete("/reminder-stages", async (ReminderService reminders, ClaimsPrincipal user) =>
        {
            await reminders.SaveStagesAsync([.. Standard], user.UserName());
            return TypedResults.NoContent();
        });
    }

    private static IEnumerable<StageInput> Standard => EmailTemplates.Reminders.Select(r => new StageInput(r.Days, r.Text.Subject, r.Text.Body));
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private static async Task<EmailApi.Subject> SubjectAsync(LedgerDb db, ReminderDue about)
    {
        var subject = await EmailApi.SubjectAsync(db, EmailKind.Invoice, about.InvoiceId);
        subject.Values["DaysLate"] = about.DaysLate == 1 ? "1 day" : $"{about.DaysLate} days";
        return subject;
    }
}
