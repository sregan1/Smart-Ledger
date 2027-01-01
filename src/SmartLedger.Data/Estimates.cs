using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

public enum EstimateAnswer { Waiting, Accepted, Declined }
public enum EstimateStatus { Draft, Sent, Accepted, Declined, Expired, Invoiced }

/// <summary>A price offered to a customer.  It never touches the ledger; only the invoices made from it do.</summary>
public class Estimate
{
    public int Id { get; set; }
    public int Version { get; set; } = 1;
    public string Number { get; set; } = "";
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public DateOnly Date { get; set; }
    /// <summary>The last day the price holds.</summary>
    public DateOnly ExpiresOn { get; set; }
    public string BillTo { get; set; } = "";
    public string Message { get; set; } = "";
    public string PoNumber { get; set; } = "";
    /// <summary>Your own fields.  See <see cref="OwnValues"/>.</summary>
    public string Own { get; set; } = "";
    public string TaxName { get; set; } = "";
    public long TaxPercentE4 { get; set; }
    public long TaxCents { get; set; }
    public long TotalCents { get; set; }
    public DateTime? SentAt { get; set; }
    public EstimateAnswer Answer { get; set; }
    public DateOnly? AnsweredOn { get; set; }
    /// <summary>The project it became.  It's then billed from the project, not from here.</summary>
    public int? ProjectId { get; set; }
    public Project? Project { get; set; }
    public List<EstimateLine> Lines { get; set; } = [];
}

public class EstimateLine
{
    public int Id { get; set; }
    public int EstimateId { get; set; }
    public int LineNumber { get; set; }
    public int? ServiceId { get; set; }
    public Service? Service { get; set; }
    public string Description { get; set; } = "";
    public long QuantityE4 { get; set; }
    public long RateE4 { get; set; }
    public long Cents { get; set; }
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public bool Taxable { get; set; }
}

/// <param name="Amount">Before sales tax.  Leave out both this and the percentage to bill all that's left.</param>
/// <param name="Percent">A share of the whole estimate, before sales tax.</param>
public record EstimateStage(decimal? Amount, decimal? Percent);
/// <param name="Tax">What the sales tax should come to, so that the stages add up to the estimate.</param>
public record EstimateDraft(int CustomerId, int EstimateId, IReadOnlyList<SalesLineInput> Lines, decimal TaxPercent, decimal? Tax, string PoNumber, Dictionary<int, string> Own);

public class EstimateService(LedgerDb db, LedgerService ledger)
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    public static EstimateStatus StatusOf(Estimate e, bool isBilled, DateOnly today) =>
        isBilled ? EstimateStatus.Invoiced
        : e.Answer == EstimateAnswer.Accepted ? EstimateStatus.Accepted
        : e.Answer == EstimateAnswer.Declined ? EstimateStatus.Declined
        : e.ExpiresOn < today ? EstimateStatus.Expired
        : e.SentAt is not null ? EstimateStatus.Sent : EstimateStatus.Draft;

    /// <summary>Saves an estimate from the same form as an invoice.  The due date is the day it expires.</summary>
    public Task<int> SaveAsync(int? id, SalesInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var estimate = id is null ? new Estimate() : await LoadAsync(id.Value, input.Version);
        if (id is not null) await CheckFreeAsync(estimate, "changed");
        var number = input.Number.Trim();
        if (number == "") number = id is null ? await NextNumberAsync() : throw new LedgerException("Enter a number.");
        if (number.Length > 40) throw new LedgerException("That number is too long.  Use 40 characters or fewer.");
        if (await db.Estimates.AnyAsync(e => e.Id != estimate.Id && e.Number == number)) throw new LedgerException($"Number {number} is already used by another estimate.");
        db.RemoveRange(estimate.Lines);
        await FillAsync(estimate, input with { Number = number });
        // The customer hasn't agreed to the new version yet.
        (estimate.Answer, estimate.AnsweredOn) = (EstimateAnswer.Waiting, null);
        if (id is null) db.Estimates.Add(estimate); else estimate.Version++;
        await db.SaveChangesAsync();
        db.Note(user, id is null ? "Created" : "Changed", "Estimate", estimate.Id, $"Estimate {number}, {Money.Format(estimate.TotalCents)}");
        await db.SaveChangesAsync();
        return estimate.Id;
    });

    /// <summary>The estimate as it would be saved, for showing what the PDF will look like.  Nothing is saved.</summary>
    public async Task<Estimate> BuildAsync(SalesInput input)
    {
        var estimate = new Estimate();
        await FillAsync(estimate, input with { Number = input.Number.Trim() is { Length: > 0 } number ? number : await NextNumberAsync() });
        var names = await db.Services.AsNoTracking().ToDictionaryAsync(s => s.Id);
        foreach (var line in estimate.Lines.Where(l => l.ServiceId is not null)) line.Service = names[line.ServiceId!.Value];
        return estimate;
    }

    /// <summary>Checks the form and copies it onto the estimate.</summary>
    private async Task FillAsync(Estimate estimate, SalesInput input)
    {
        if (!await db.Customers.AnyAsync(c => c.Id == input.CustomerId)) throw new LedgerException("Choose a customer.");
        if (input.Lines.Count == 0) throw new LedgerException("Add at least one line to the estimate.");
        if (input.DueDate < input.Date) throw new LedgerException("The expiration date can't be before the estimate's date.");
        await SalesService.CheckLinesAsync(db, input.Lines);
        var totals = SalesRules.Calculate([.. input.Lines.Select(l => new SalesAmount(l.Quantity, l.Rate, l.Taxable))], input.TaxPercent);
        if (totals.TotalCents <= 0) throw new LedgerException("An estimate must total more than zero.");

        (estimate.Number, estimate.CustomerId, estimate.Date, estimate.ExpiresOn, estimate.BillTo, estimate.Message) = (input.Number, input.CustomerId, input.Date, input.DueDate, input.BillTo.Trim(), input.Message.Trim());
        estimate.PoNumber = SalesService.CheckPo(input.PoNumber);
        estimate.Own = await OwnValues.SaveAsync(db, OwnFieldOn.Invoice, estimate.Own, input.Own);
        estimate.TaxName = totals.TaxCents == 0 ? "" : await db.Company.Select(c => c.SalesTaxName).SingleAsync();
        (estimate.TaxPercentE4, estimate.TaxCents, estimate.TotalCents) = (Money.ToE4(input.TaxPercent), totals.TaxCents, totals.TotalCents);
        estimate.Lines = [.. input.Lines.Select((l, i) => new EstimateLine
        {
            LineNumber = i + 1, ServiceId = l.ServiceId, Description = l.Description.Trim(), QuantityE4 = Money.ToE4(l.Quantity), RateE4 = Money.ToE4(l.Rate), Cents = totals.LineCents[i], AccountId = l.AccountId, Taxable = l.Taxable,
        })];
    }

    public Task DeleteAsync(int id, int version, string user) => ledger.InTransactionAsync(async () =>
    {
        var estimate = await LoadAsync(id, version);
        await CheckFreeAsync(estimate, "deleted");
        if (await db.Sales.AnyAsync(s => s.EstimateId == id) || await db.Emails.AnyAsync(e => e.EstimateId == id)) throw new LedgerException("This estimate was emailed or invoiced, so it's kept on file.  Mark it declined instead.");
        db.Estimates.Remove(estimate);
        db.Note(user, "Deleted", "Estimate", id, $"Estimate {estimate.Number}, {Money.Format(estimate.TotalCents)}");
        return await db.SaveChangesAsync();
    });

    public Task MarkSentAsync(int id, bool sent, string user) => ledger.InTransactionAsync(async () =>
    {
        var estimate = await LoadAsync(id, null);
        estimate.SentAt = sent ? DateTime.UtcNow : null;
        db.Note(user, sent ? "Sent" : "Marked not sent", "Estimate", id, $"Estimate {estimate.Number}");
        return await db.SaveChangesAsync();
    });

    public Task AnswerAsync(int id, int version, EstimateAnswer answer, DateOnly date, string user) => ledger.InTransactionAsync(async () =>
    {
        var estimate = await LoadAsync(id, version);
        if (!Enum.IsDefined(answer)) throw new LedgerException("Choose accepted or declined.");
        if (answer != EstimateAnswer.Accepted) await CheckFreeAsync(estimate, "changed");
        Answer(estimate, answer, date, user);
        estimate.Version++;
        return await db.SaveChangesAsync();
    });

    /// <summary>Sets up a project for the work.  From then on it is billed from the project.</summary>
    public Task<int> MakeProjectAsync(int id, int version, ProjectInput input, DateOnly today, string user) => ledger.InTransactionAsync(async () =>
    {
        var estimate = await LoadAsync(id, version);
        await CheckFreeAsync(estimate, "turned into a project");
        if (input.CustomerId != estimate.CustomerId) throw new LedgerException("The project has to be for the estimate's customer.");
        if (estimate.Answer != EstimateAnswer.Accepted) Answer(estimate, EstimateAnswer.Accepted, today, user);
        estimate.ProjectId = await new ProjectService(db, ledger).SaveAsync(null, input, user);
        estimate.Version++;
        db.Note(user, "Turned into a project", "Estimate", id, $"Estimate {estimate.Number}: {input.Name.Trim()}");
        await db.SaveChangesAsync();
        return estimate.ProjectId.Value;
    });

    /// <summary>Invoice lines for all or part of the estimate, to be checked in the invoice editor.  Nothing is saved yet.</summary>
    public async Task<EstimateDraft> DraftAsync(int id, EstimateStage stage)
    {
        var estimate = await db.Estimates.AsNoTracking().Include(e => e.Lines).Include(e => e.Project).SingleOrDefaultAsync(e => e.Id == id) ?? throw new RecordNotFoundException("estimate");
        CheckBillable(estimate);
        var lines = estimate.Lines.OrderBy(l => l.LineNumber).ToList();
        var billed = await BilledAsync(db, id);
        long[] left = [.. lines.Select(l => l.Cents - billed.GetValueOrDefault(l.LineNumber))];
        var (total, rest) = (lines.Sum(l => l.Cents), left.Sum());
        if (rest <= 0) throw new LedgerException("This estimate is already fully invoiced.");
        if (stage.Amount is not null && stage.Percent is not null) throw new LedgerException("Enter an amount or a percentage, not both.");
        var cents = stage.Percent is { } percent ? BillingRules.Stage(total, total - rest, percent) : stage.Amount is { } amount ? Money.ToCents(amount) : rest;
        if (cents <= 0) throw new LedgerException("Enter an amount above zero.");
        if (cents > rest) throw new LedgerException($"Only {Money.Format(rest)} of the estimate is left, before sales tax.");

        var whole = billed.Values.All(c => c == 0) && cents == total;
        var shares = BillingRules.Split(left, cents);
        var result = new List<SalesLineInput>();
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (whole) { result.Add(new(l.ServiceId, l.Description, Money.FromE4(l.QuantityE4), Money.FromE4(l.RateE4), l.AccountId, l.Taxable, EstimateLine: l.LineNumber)); continue; }
            if (shares[i] == 0) continue;
            var isShare = stage.Percent is { } p && Math.Abs(shares[i] - l.Cents * p / 100m) <= 1;
            var part = shares[i] == l.Cents ? "" : shares[i] == left[i] ? $", final part of {Money.Format(l.Cents)}" : isShare ? $", {stage.Percent!.Value.ToString("0.####", English)}% of {Money.Format(l.Cents)}" : $", part of {Money.Format(l.Cents)}";
            result.Add(new(l.ServiceId, l.Description + part, 1, Money.FromCents(shares[i]), l.AccountId, l.Taxable, EstimateLine: l.LineNumber));
        }

        // Tax is rounded on each invoice.  The last one takes the odd cent, so the stages add up to the estimate.
        decimal? tax = null;
        if (cents == rest && !whole && estimate.TaxCents != 0)
        {
            var before = await db.Sales.Where(s => s.EstimateId == id && !s.Transaction.IsVoid).ToListAsync();
            if (before.All(s => s.TaxPercentE4 == estimate.TaxPercentE4)) tax = Money.FromCents(estimate.TaxCents - before.Sum(s => s.TaxCents));
        }
        return new(estimate.CustomerId, id, result, Money.FromE4(estimate.TaxPercentE4), tax, estimate.PoNumber, OwnValues.Read(estimate.Own));
    }

    /// <summary>What live invoices have billed for each line of an estimate.</summary>
    public static Task<Dictionary<int, long>> BilledAsync(LedgerDb db, int id) => db.Sales.Where(s => s.EstimateId == id && !s.Transaction.IsVoid)
        .SelectMany(s => s.Lines.Where(l => l.EstimateLine != null)).GroupBy(l => l.EstimateLine!.Value).Select(g => new { g.Key, Cents = g.Sum(l => l.Cents) }).ToDictionaryAsync(g => g.Key, g => g.Cents);

    /// <summary>Checks an invoice that was just saved against the estimate it came from.  Runs in the same database transaction.</summary>
    public static async Task CheckInvoiceAsync(LedgerDb db, TransactionType type, SalesDocument document)
    {
        if (document.EstimateId is not { } id)
        {
            if (document.Lines.Any(l => l.EstimateLine is not null)) throw new LedgerException("A line can't bill for an estimate the invoice isn't part of.");
            return;
        }
        if (type != TransactionType.Invoice) throw new LedgerException("Only an invoice can bill for an estimate.");
        var estimate = await db.Estimates.Include(e => e.Lines).Include(e => e.Project).SingleOrDefaultAsync(e => e.Id == id) ?? throw new StaleRecordException();
        if (estimate.CustomerId != document.CustomerId) throw new LedgerException("The estimate belongs to a different customer.");
        CheckBillable(estimate);
        var billed = await BilledAsync(db, id);
        foreach (var (number, cents) in billed)
        {
            var line = estimate.Lines.SingleOrDefault(l => l.LineNumber == number) ?? throw new StaleRecordException();
            if (cents * Math.Sign(line.Cents) < 0 || Math.Abs(cents) > Math.Abs(line.Cents))
                throw new LedgerException($"Invoices for this estimate would come to {Money.Format(cents)} for \"{line.Description}\", but the estimate says {Money.Format(line.Cents)}.  To charge for something extra, add a separate line.");
        }
        if (estimate.Answer != EstimateAnswer.Accepted) (estimate.Answer, estimate.AnsweredOn) = (EstimateAnswer.Accepted, document.Transaction.Date);
        await db.SaveChangesAsync();
    }

    public async Task<string> NextNumberAsync()
    {
        var last = await db.Estimates.OrderByDescending(e => e.Id).Select(e => e.Number).FirstOrDefaultAsync();
        var next = last is null ? "E-1001" : SalesRules.NextNumber(last);
        while (await db.Estimates.AnyAsync(e => e.Number == next)) next = SalesRules.NextNumber(next);
        return next;
    }

    private void Answer(Estimate estimate, EstimateAnswer answer, DateOnly date, string user)
    {
        (estimate.Answer, estimate.AnsweredOn) = (answer, answer == EstimateAnswer.Waiting ? null : date);
        db.Note(user, answer switch { EstimateAnswer.Accepted => "Accepted", EstimateAnswer.Declined => "Declined", _ => "Reopened" }, "Estimate", estimate.Id, $"Estimate {estimate.Number}");
    }

    private static void CheckBillable(Estimate estimate)
    {
        if (estimate.Project is { } project) throw new LedgerException($"This estimate became the project {project.Name}, so bill it from there.");
        if (estimate.Answer == EstimateAnswer.Declined) throw new LedgerException("This estimate was declined.  If the customer changed their mind, mark it accepted first.");
    }

    /// <summary>Once work is billed or planned from an estimate, the estimate has to stay as it was agreed.</summary>
    private async Task CheckFreeAsync(Estimate estimate, string action)
    {
        if (estimate.ProjectId is not null) throw new LedgerException($"This estimate became a project, so it can't be {action}.");
        if (await db.Sales.AnyAsync(s => s.EstimateId == estimate.Id && !s.Transaction.IsVoid)) throw new LedgerException($"This estimate has been invoiced, so it can't be {action}.  Void its invoices first.");
    }

    private async Task<Estimate> LoadAsync(int id, int? version)
    {
        var estimate = await db.Estimates.Include(e => e.Lines).Include(e => e.Project).SingleOrDefaultAsync(e => e.Id == id) ?? throw new RecordNotFoundException("estimate");
        return version is null || estimate.Version == version ? estimate : throw new StaleRecordException();
    }
}
