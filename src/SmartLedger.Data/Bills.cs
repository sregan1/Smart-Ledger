using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;

namespace SmartLedger.Data;

/// <summary>A bill to pay later, or a credit from a vendor.</summary>
public class VendorBill
{
    /// <summary>Same as the ledger transaction's Id.</summary>
    public int Id { get; set; }
    public LedgerTransaction Transaction { get; set; } = null!;
    public int VendorId { get; set; }
    public Vendor Vendor { get; set; } = null!;
    /// <summary>The account that holds what's owed until it's paid.</summary>
    public int PayableId { get; set; }
    public bool IsCredit { get; set; }
    /// <summary>For a credit, its own date.</summary>
    public DateOnly DueDate { get; set; }
    public long Cents { get; set; }
    public List<VendorBillLine> Lines { get; set; } = [];
}

public class VendorBillLine
{
    public int Id { get; set; }
    public int BillId { get; set; }
    public int LineNumber { get; set; }
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public string Description { get; set; } = "";
    public long Cents { get; set; }
    public int? ProjectId { get; set; }
    public Project? Project { get; set; }
    public int? TagId { get; set; }
    public Tag? Tag { get; set; }
}

/// <summary>Money sent to a vendor for one or more bills.</summary>
public class BillPayment
{
    /// <summary>Same as the ledger transaction's Id.</summary>
    public int Id { get; set; }
    public LedgerTransaction Transaction { get; set; } = null!;
    public int VendorId { get; set; }
    public Vendor Vendor { get; set; } = null!;
    /// <summary>The bank account or credit card it was paid from.</summary>
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public long Cents { get; set; }
}

/// <summary>Part of a payment or credit, used on one bill.  On the cash basis, this is when the cost counts.</summary>
public class BillShare
{
    public int Id { get; set; }
    /// <summary>The payment, or the vendor credit.</summary>
    public int SourceId { get; set; }
    public LedgerTransaction Source { get; set; } = null!;
    public int BillId { get; set; }
    public VendorBill Bill { get; set; } = null!;
    public DateOnly Date { get; set; }
    public long Cents { get; set; }
}

public record VendorBillLineInput(int AccountId, string Description, decimal Amount, int? ProjectId = null, BillInput? Bill = null, int? TagId = null);
/// <param name="Number">The vendor's own invoice number, if there is one.</param>
public record VendorBillInput(int VendorId, bool IsCredit, string Number, DateOnly Date, DateOnly DueDate, string Memo, IReadOnlyList<VendorBillLineInput> Lines, int Version = 0, string? OverrideReason = null);
public record BillShareInput(int BillId, decimal Amount);
public record BillPaymentInput(DateOnly Date, int AccountId, string Reference, string Memo, IReadOnlyList<BillShareInput> Applied, int Version = 0, string? OverrideReason = null);
public record UseCreditInput(int CreditId, decimal Amount, DateOnly Date, string? OverrideReason = null);

/// <summary>A bill or credit with something left on it.</summary>
public record OpenBill(int Id, bool IsCredit, int VendorId, string Vendor, string Number, DateOnly Date, DateOnly DueDate, long Cents, long Left)
{
    public string Name => $"{(IsCredit ? "credit" : "bill")} {Number}".Trim();
}

/// <summary>Bills, vendor credits, and paying them.  All money goes through <see cref="LedgerService"/>.</summary>
public class BillService(LedgerDb db, LedgerService ledger)
{
    /// <summary>What was still unpaid, or unused, as things stood on one day.</summary>
    public static async Task<List<OpenBill>> OpenAsync(LedgerDb db, DateOnly? asOf = null)
    {
        var day = asOf ?? DateOnly.MaxValue;
        var rows = await db.Bills.AsNoTracking().Where(b => !b.Transaction.IsVoid && b.Transaction.Date <= day)
            .Select(b => new { b.Id, b.IsCredit, b.VendorId, b.Vendor.Name, b.Transaction.Number, b.Transaction.Date, b.DueDate, b.Cents, Used = db.BillShares.Where(s => (s.BillId == b.Id || s.SourceId == b.Id) && s.Date <= day).Sum(s => s.Cents) }).Where(b => b.Cents > b.Used).ToListAsync();
        return [.. rows.Select(b => new OpenBill(b.Id, b.IsCredit, b.VendorId, b.Name, b.Number, b.Date, b.DueDate, b.Cents, b.Cents - b.Used)).OrderBy(b => b.DueDate).ThenBy(b => b.Id)];
    }

    private async Task<VendorBill> LoadAsync(int id) => await db.Bills.Include(b => b.Transaction).Include(b => b.Vendor).Include(b => b.Lines).SingleOrDefaultAsync(b => b.Id == id) ?? throw new RecordNotFoundException("bill");
    private async Task<BillPayment> LoadPaymentAsync(int id) => await db.BillPayments.Include(p => p.Transaction).SingleOrDefaultAsync(p => p.Id == id) ?? throw new RecordNotFoundException("payment");
    private static TransactionType TypeOf(bool isCredit) => isCredit ? TransactionType.VendorCredit : TransactionType.Bill;
    private Task<List<BillShare>> UsesAsync(int id) => db.BillShares.Where(s => s.BillId == id || s.SourceId == id).ToListAsync();

    public async Task<List<EffectLine>> PreviewAsync(VendorBillInput input, int? id = null) => await ledger.PreviewAsync((await PrepareAsync(input, id, await PayableAsync(id, false))).Draft);

    public Task<int> CreateAsync(VendorBillInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var payable = await PayableAsync(null, true);
        var (draft, _) = await PrepareAsync(input, null, payable);
        var entry = await ledger.PostAsync(draft, user, input.OverrideReason, new(null, Describe(input)));
        var bill = new VendorBill { Id = entry.Id, PayableId = payable };
        Fill(bill, input);
        db.Bills.Add(bill);
        await db.SaveChangesAsync();
        await BillableCosts.SyncAsync(db, entry.Id, input);
        return entry.Id;
    });

    public Task<int> UpdateAsync(int id, VendorBillInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var bill = await LoadAsync(id);
        if (bill.IsCredit != input.IsCredit) throw new LedgerException("A bill can't turn into a credit.  Void it and enter the other one.");
        var (draft, total) = await PrepareAsync(input, id, bill.PayableId);
        var uses = await UsesAsync(id);
        var used = uses.Sum(s => s.Cents);
        var what = bill.IsCredit ? "used" : "paid";
        if (used > 0 && bill.VendorId != input.VendorId) throw new LedgerException($"Part of this has been {what}, so its vendor can't change.");
        if (total < used) throw new LedgerException($"{Money.Format(used)} of this has been {what}, so it can't total less than that.");
        if (uses.Any(s => s.Date < input.Date)) throw new LedgerException($"Part of this was {what} on {uses.Min(s => s.Date):MMMM d, yyyy}, so its date can't be after that.");
        var before = Describe(bill);
        db.RemoveRange(bill.Lines);
        bill.Lines = [];
        Fill(bill, input);
        await ledger.UpdateAsync(id, input.Version, draft, user, input.OverrideReason, new(before, Describe(input)));
        await BillableCosts.SyncAsync(db, id, input);
        return id;
    });

    public Task<int> VoidAsync(int id, int version, string user, string? overrideReason) => ledger.InTransactionAsync(async () =>
    {
        var bill = await LoadAsync(id);
        if ((await UsesAsync(id)).Count > 0) throw new LedgerException(bill.IsCredit ? "This credit has been used on a bill.  Take it off the bill first." : "This bill has been paid, or partly paid.  Void the payment, or take off the credit, first.");
        await BillableCosts.RemoveAsync(db, id);
        return (await ledger.VoidAsync(id, version, TypeOf(bill.IsCredit), user, overrideReason, new(Describe(bill), null))).Id;
    });

    private async Task<(EntryDraft Draft, long Total)> PrepareAsync(VendorBillInput input, int? id, int payable)
    {
        var what = input.IsCredit ? "credit" : "bill";
        if (!await db.Vendors.AnyAsync(v => v.Id == input.VendorId)) throw new LedgerException("Choose the vendor.");
        var number = input.Number.Trim();
        if (number.Length > 40) throw new LedgerException("That number is too long.  Use 40 characters or fewer.");
        if (number != "" && await db.Bills.AnyAsync(b => b.Id != id && b.VendorId == input.VendorId && b.IsCredit == input.IsCredit && !b.Transaction.IsVoid && b.Transaction.Number == number)) throw new LedgerException($"You already entered {what} {number} from this vendor.");
        if (!input.IsCredit && input.DueDate < input.Date) throw new LedgerException("The due date can't be before the bill's date.");
        if (input.DueDate > input.Date.AddYears(5)) throw new LedgerException("Check the due date.  It's too far in the future.");
        if (input.Lines.Count == 0) throw new LedgerException($"Add at least one line saying what the {what} was for.");
        if (input.Lines.Any(l => l.Amount == 0)) throw new LedgerException("Enter an amount on every line.");
        await ProjectService.CheckAsync(db, input.Lines.Select(l => l.ProjectId), null);
        var ids = input.Lines.Select(l => l.AccountId).Distinct().ToList();
        var categories = await db.Accounts.Where(a => ids.Contains(a.Id)).ToListAsync();
        if (categories.Count != ids.Count) throw new LedgerException("Choose a category for every line.");
        if (categories.FirstOrDefault(a => a.Type is AccountType.Bank or AccountType.CreditCard or AccountType.AccountsPayable or AccountType.AccountsReceivable) is { } wrong) throw new LedgerException($"{wrong.Name} can't be what a {what} was for.  Choose a category, such as Rent.");
        var total = input.Lines.Sum(l => Money.ToCents(l.Amount));
        if (total <= 0) throw new LedgerException(input.IsCredit ? "Enter the credit as a positive amount." : "A bill must total more than zero.  If the vendor owes you, enter a vendor credit.");
        var sign = input.IsCredit ? -1 : 1;
        return (new(TypeOf(input.IsCredit), input.Date, number, input.Memo, [new(payable, -sign * total), .. input.Lines.Select(l => new PostingLine(l.AccountId, sign * Money.ToCents(l.Amount), l.Description, l.TagId))]), total);
    }

    /// <summary>Accounts Payable, which is added if the chart doesn't have one.</summary>
    private async Task<int> PayableAsync(int? billId, bool add)
    {
        if (billId is not null) return await db.Bills.Where(b => b.Id == billId).Select(b => (int?)b.PayableId).SingleOrDefaultAsync() ?? throw new RecordNotFoundException("bill");
        if (await db.Accounts.Where(a => a.Type == AccountType.AccountsPayable && a.IsActive).OrderBy(a => a.Id).Select(a => (int?)a.Id).FirstOrDefaultAsync() is { } id) return id;
        if (!add) throw new LedgerException("Your chart of accounts has no active Accounts Payable account.  One is added when you save.");
        var template = ChartOfAccounts.SCorporationServices.Single(t => t.Type == AccountType.AccountsPayable);
        var taken = await db.Accounts.Select(a => new { a.Number, a.Name }).ToListAsync();
        var account = new Account { Number = taken.Any(a => a.Number == template.Number) ? "" : template.Number, Name = taken.Any(a => a.Name.Equals(template.Name, StringComparison.OrdinalIgnoreCase)) ? $"{template.Name} (new)" : template.Name, Type = template.Type, Description = template.Description };
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        return account.Id;
    }

    private static void Fill(VendorBill bill, VendorBillInput input)
    {
        (bill.VendorId, bill.IsCredit, bill.DueDate, bill.Cents) = (input.VendorId, input.IsCredit, input.IsCredit ? input.Date : input.DueDate, input.Lines.Sum(l => Money.ToCents(l.Amount)));
        bill.Lines.AddRange(input.Lines.Select((l, i) => new VendorBillLine { LineNumber = i + 1, AccountId = l.AccountId, Description = l.Description.Trim(), Cents = Money.ToCents(l.Amount), ProjectId = l.ProjectId, TagId = l.TagId }));
    }

    private static object Describe(VendorBill b) => new { b.VendorId, b.DueDate, Projects = b.Lines.OrderBy(l => l.LineNumber).Select(l => l.ProjectId).ToList() };
    private static object Describe(VendorBillInput b) => new { b.VendorId, b.DueDate, Projects = b.Lines.Select(l => l.ProjectId).ToList(), Billed = b.Lines.Select(l => l.Bill).ToList() };

    public async Task<List<EffectLine>> PreviewPaymentAsync(BillPaymentInput input, int? id = null) => await ledger.PreviewAsync((await PreparePaymentAsync(input, id)).Draft);

    public Task<int> PayAsync(BillPaymentInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var (draft, vendor, shares) = await PreparePaymentAsync(input, null);
        var entry = await ledger.PostAsync(draft, user, input.OverrideReason, new(null, new { input.Applied }));
        db.BillPayments.Add(new BillPayment { Id = entry.Id, VendorId = vendor, AccountId = input.AccountId, Cents = shares.Sum(s => s.Cents) });
        AddShares(entry.Id, input.Date, shares);
        await db.SaveChangesAsync();
        return entry.Id;
    });

    public Task<int> UpdatePaymentAsync(int id, BillPaymentInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var payment = await LoadPaymentAsync(id);
        var (draft, vendor, shares) = await PreparePaymentAsync(input, id);
        var old = await db.BillShares.Where(s => s.SourceId == id).ToListAsync();
        var before = new { Applied = old.Select(s => new { s.BillId, Amount = Money.FromCents(s.Cents) }).ToList() };
        db.BillShares.RemoveRange(old);
        await db.SaveChangesAsync();
        AddShares(id, input.Date, shares);
        (payment.VendorId, payment.AccountId, payment.Cents) = (vendor, input.AccountId, shares.Sum(s => s.Cents));
        await ledger.UpdateAsync(id, input.Version, draft, user, input.OverrideReason, new(before, new { input.Applied }));
        return id;
    });

    public Task<int> VoidPaymentAsync(int id, int version, string user, string? overrideReason) => ledger.InTransactionAsync(async () =>
    {
        await LoadPaymentAsync(id);
        var old = await db.BillShares.Where(s => s.SourceId == id).ToListAsync();
        db.BillShares.RemoveRange(old);
        return (await ledger.VoidAsync(id, version, TransactionType.BillPayment, user, overrideReason, new(new { Applied = old.Select(s => new { s.BillId, Amount = Money.FromCents(s.Cents) }).ToList() }, null))).Id;
    });

    private void AddShares(int sourceId, DateOnly date, IEnumerable<(VendorBill Bill, long Cents)> shares) => db.BillShares.AddRange(shares.Select(s => new BillShare { SourceId = sourceId, BillId = s.Bill.Id, Date = date, Cents = s.Cents }));

    private async Task<(EntryDraft Draft, int Vendor, List<(VendorBill Bill, long Cents)> Shares)> PreparePaymentAsync(BillPaymentInput input, int? id)
    {
        var from = await db.Accounts.Where(a => a.Id == input.AccountId).Select(a => (AccountType?)a.Type).SingleOrDefaultAsync();
        if (from is not (AccountType.Bank or AccountType.CreditCard)) throw new LedgerException("Choose the bank account or credit card it was paid from.");
        if (input.Reference.Trim().Length > 40) throw new LedgerException("That reference is too long.  Use 40 characters or fewer.");
        if (input.Applied.Count == 0) throw new LedgerException("Enter how much to pay on at least one bill.");
        if (input.Applied.Select(a => a.BillId).Distinct().Count() != input.Applied.Count) throw new LedgerException("The same bill is listed twice.");
        var shares = new List<(VendorBill Bill, long Cents)>();
        foreach (var a in input.Applied)
        {
            var bill = await LoadAsync(a.BillId);
            if (bill.IsCredit || bill.Transaction.IsVoid) throw new LedgerException("Choose bills that are still unpaid.");
            var (cents, name) = (Money.ToCents(a.Amount), $"{(bill.Transaction.Number == "" ? "that bill" : $"bill {bill.Transaction.Number}")}");
            if (cents <= 0) throw new LedgerException("Enter an amount greater than zero for each bill.");
            var left = bill.Cents - await db.BillShares.Where(s => s.BillId == bill.Id && s.SourceId != id).SumAsync(s => s.Cents);
            if (cents > left) throw new LedgerException($"Only {Money.Format(left)} is left to pay on {name}.");
            if (input.Date < bill.Transaction.Date) throw new LedgerException($"The payment can't be dated before {name}, {bill.Transaction.Date:MMMM d, yyyy}.");
            shares.Add((bill, cents));
        }
        if (shares.Select(s => s.Bill.VendorId).Distinct().Count() > 1) throw new LedgerException("One payment can only go to one vendor.");
        return (new(TransactionType.BillPayment, input.Date, input.Reference, input.Memo,
            [new(input.AccountId, -shares.Sum(s => s.Cents)), .. shares.Select(s => new PostingLine(s.Bill.PayableId, s.Cents, $"Bill {s.Bill.Transaction.Number}".Trim()))]), shares[0].Bill.VendorId, shares);
    }

    /// <summary>Uses a vendor's credit on one of their bills.  No money moves.</summary>
    public Task UseCreditAsync(int billId, UseCreditInput input, string user) => ledger.InTransactionAsync(async () =>
    {
        var (bill, credit) = (await LoadAsync(billId), await LoadAsync(input.CreditId));
        if (!credit.IsCredit || bill.IsCredit) throw new LedgerException("Choose a credit to use on a bill.");
        if (bill.Transaction.IsVoid || credit.Transaction.IsVoid) throw new LedgerException("Something void can't be used.");
        if (bill.VendorId != credit.VendorId) throw new LedgerException("The credit and the bill are from different vendors.");
        if (input.Date < bill.Transaction.Date || input.Date < credit.Transaction.Date) throw new LedgerException("The date can't be before the bill or the credit.");
        if (input.Date > DateOnly.FromDateTime(DateTime.Today).AddYears(5)) throw new LedgerException("Check the date.  It's too far in the future.");
        if (bill.PayableId != credit.PayableId) throw new LedgerException("The credit and the bill are kept in different Accounts Payable accounts.");
        var cents = Money.ToCents(input.Amount);
        if (cents <= 0) throw new LedgerException("Enter an amount greater than zero.");
        var (owed, left) = (bill.Cents - (await UsesAsync(billId)).Sum(s => s.Cents), credit.Cents - (await UsesAsync(credit.Id)).Sum(s => s.Cents));
        if (cents > left) throw new LedgerException($"This credit has only {Money.Format(left)} left.");
        if (cents > owed) throw new LedgerException($"This bill has only {Money.Format(owed)} left to pay.");
        var reason = await ledger.CheckPeriodAsync(input.OverrideReason, input.Date);
        db.BillShares.Add(new BillShare { SourceId = credit.Id, BillId = billId, Date = input.Date, Cents = cents });
        db.Note(user, "Applied", nameof(TransactionType.VendorCredit), credit.Id, $"{Money.Format(cents)} of a credit from {credit.Vendor.Name} used on bill {bill.Transaction.Number}".Trim(), reason);
        return await db.SaveChangesAsync();
    });

    public Task RemoveCreditAsync(int shareId, string user, string? overrideReason) => ledger.InTransactionAsync(async () =>
    {
        var share = await db.BillShares.Include(s => s.Bill).ThenInclude(b => b.Transaction).SingleOrDefaultAsync(s => s.Id == shareId && s.Source.Type == TransactionType.VendorCredit) ?? throw new RecordNotFoundException("credit");
        var reason = await ledger.CheckPeriodAsync(overrideReason, share.Date);
        db.BillShares.Remove(share);
        db.Note(user, "Unapplied", nameof(TransactionType.VendorCredit), share.SourceId, $"{Money.Format(share.Cents)} of a credit taken off bill {share.Bill.Transaction.Number}".Trim() + $" (used {share.Date:yyyy-MM-dd})", reason);
        return await db.SaveChangesAsync();
    });
}

public partial class ReportService
{
    /// <summary>What the cash basis counts when bills are paid.  Works just like <see cref="CashLinesAsync"/>, the other way around.</summary>
    private async Task AddBillCashAsync(List<CashLine> result, DateOnly asOf)
    {
        var shares = await db.BillShares.AsNoTracking().OrderBy(s => s.Date).ThenBy(s => s.Id).Select(s => new { s.SourceId, SourceType = s.Source.Type, s.BillId, s.Bill.PayableId, s.Date, s.Cents }).ToListAsync();
        if (shares.Count == 0) return;
        // Its first line is what's owed.  The rest are what it was for.
        var posted = (await db.Lines.AsNoTracking().Where(l => !l.Transaction.IsVoid && l.LineNumber > 1 && (l.Transaction.Type == TransactionType.Bill || l.Transaction.Type == TransactionType.VendorCredit))
            .OrderBy(l => l.LineNumber).Select(l => new { l.TransactionId, l.AccountId, l.Cents, l.LineNumber, l.TagId }).ToListAsync()).ToLookup(l => l.TransactionId);
        var used = new Dictionary<int, long>();
        foreach (var s in shares)
        {
            void Recognize(int documentId, int direction)
            {
                var lines = posted[documentId].ToList();
                var before = used.GetValueOrDefault(documentId);
                used[documentId] = before + s.Cents;
                if (s.Date > asOf) return;
                var parts = CashBasis.Allocate([.. lines.Select(l => direction * l.Cents)], before, s.Cents);
                for (var i = 0; i < lines.Count; i++) if (parts[i] != 0) result.Add(new(s.Date, lines[i].AccountId, direction * parts[i], s.SourceId, s.BillId, documentId, lines[i].LineNumber, lines[i].TagId));
            }
            Recognize(s.BillId, 1);
            if (s.SourceType == TransactionType.VendorCredit) Recognize(s.SourceId, -1);
            else if (s.Date <= asOf) result.Add(new(s.Date, s.PayableId, -s.Cents, s.SourceId, s.BillId)); // cancels the payment's own line for what's owed
        }
    }

    /// <summary>Who you owe, and how late it is, as things stood on one day.</summary>
    private async Task<Built> BillsAgingAsync(DateOnly asOf, bool detail)
    {
        var open = await BillService.OpenAsync(db, asOf);
        int Bucket(OpenBill b) => b.IsCredit ? 5 : (asOf.DayNumber - b.DueDate.DayNumber) switch { <= 0 => 0, <= 30 => 1, <= 60 => 2, <= 90 => 3, _ => 4 };
        List<decimal?> Values(IEnumerable<OpenBill> items)
        {
            var sums = new long[7];
            foreach (var b in items) { var cents = b.IsCredit ? -b.Left : b.Left; sums[Bucket(b)] += cents; sums[6] += cents; }
            return [.. sums.Select((s, i) => s == 0 && i < 6 ? (decimal?)null : Money.FromCents(s))];
        }
        var rows = new List<ReportRow>();
        foreach (var vendor in open.GroupBy(b => (b.VendorId, b.Vendor)).OrderBy(g => g.Key.Vendor, StringComparer.OrdinalIgnoreCase))
        {
            rows.Add(new(ReportRowKind.Line, 0, [vendor.Key.Vendor], Values(vendor)));
            if (detail) foreach (var b in vendor) rows.Add(new(ReportRowKind.Detail, 1, [$"{(b.IsCredit ? "Credit" : "Bill")} {b.Number}".Trim() + (b.IsCredit ? $", {Text(b.Date)}" : $", due {Text(b.DueDate)}")], Values([b]), null, b.Id, b.IsCredit ? TransactionType.VendorCredit : TransactionType.Bill));
        }
        if (rows.Count > 0) rows.Add(new(ReportRowKind.Total, 0, ["Total"], Values(open)));
        return new("Unpaid Bills by Age", ["Vendor"], [new("Not due yet"), new("1–30 days late"), new("31–60"), new("61–90"), new("Over 90"), new("Unused credit"), new("Total")], rows);
    }

    private async Task<BookTask> BillsDueAsync(DateOnly to, bool isHome)
    {
        // A week's notice on Home.  At month end, only what was due by then.
        var due = (await BillService.OpenAsync(db, to)).Where(b => !b.IsCredit && b.DueDate <= to.AddDays(isHome ? 7 : 0)).ToList();
        return new(TaskKind.Bills, due.Count, Money.FromCents(due.Sum(b => b.Left)), [.. due.Select(b => b.Vendor).Distinct()]);
    }

    private async Task VerifyBillsAsync(Action<string, bool, string, string> add)
    {
        var bills = await db.Bills.AsNoTracking().Include(b => b.Lines).Include(b => b.Transaction).ThenInclude(t => t.Lines).AsSplitQuery().ToListAsync();
        var payments = await db.BillPayments.AsNoTracking().Include(p => p.Transaction).ThenInclude(t => t.Lines).AsSplitQuery().ToListAsync();
        var shares = await db.BillShares.AsNoTracking().ToListAsync();
        var byId = bills.ToDictionary(b => b.Id);
        var stray = await db.Transactions.CountAsync(t => ((t.Type == TransactionType.Bill || t.Type == TransactionType.VendorCredit) && !db.Bills.Any(b => b.Id == t.Id)) || (t.Type == TransactionType.BillPayment && !db.BillPayments.Any(p => p.Id == t.Id)));
        var wrong = bills.Count(b =>
        {
            var (sign, lines) = (b.IsCredit ? -1 : 1, b.Transaction.Lines.OrderBy(l => l.LineNumber).ToList());
            return b.Lines.Sum(l => l.Cents) != b.Cents || lines[0].AccountId != b.PayableId || lines[0].Cents != -sign * b.Cents
                || !lines.Skip(1).Select(l => (l.AccountId, l.Cents)).SequenceEqual(b.Lines.OrderBy(l => l.LineNumber).Select(l => (l.AccountId, sign * l.Cents)));
        }) + payments.Count(p =>
        {
            var mine = shares.Where(s => s.SourceId == p.Id).ToList();
            return p.Transaction.Lines.Where(l => l.AccountId == p.AccountId).Sum(l => l.Cents) != -p.Cents || mine.Sum(s => s.Cents) != (p.Transaction.IsVoid ? 0 : p.Cents) || mine.Any(s => s.Date != p.Transaction.Date || byId[s.BillId].VendorId != p.VendorId);
        }) + stray;
        add("Bills match the ledger", wrong == 0, "Every bill, credit, and payment agrees with its entry.", $"{wrong} bills or payments don't agree with their entries.");

        long Used(VendorBill b) => shares.Where(s => s.BillId == b.Id || s.SourceId == b.Id).Sum(s => s.Cents);
        var misused = bills.Count(b => Used(b) > (b.Transaction.IsVoid ? 0 : b.Cents)) + shares.Count(s => byId[s.BillId].IsCredit || s.Date < byId[s.BillId].Transaction.Date);
        var owed = bills.Where(b => !b.Transaction.IsVoid).Sum(b => (b.IsCredit ? -1 : 1) * (b.Cents - Used(b)));
        var payable = bills.Select(b => b.PayableId).Distinct().ToList();
        // A journal entry can use the same account, so count only what bills put there.
        var held = -await db.Lines.Where(l => !l.Transaction.IsVoid && payable.Contains(l.AccountId) && (l.Transaction.Type == TransactionType.Bill || l.Transaction.Type == TransactionType.VendorCredit || l.Transaction.Type == TransactionType.BillPayment)).SumAsync(l => l.Cents);
        add("What you owe vendors matches your bills", misused == 0 && owed == held, $"Both come to {Money.Format(held)}, and no bill is paid twice.", misused > 0 ? $"{misused} bills or credits are used for more than they're worth." : $"The ledger says {Money.Format(held)}, but unpaid bills come to {Money.Format(owed)}.");
    }
}
