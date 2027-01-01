using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartLedger.Core;
using SmartLedger.Data;

namespace SmartLedger.Server;

public record Session(bool SetupNeeded, string? UserName, string? CompanyName, string Token, bool IsPractice, string? PracticeUrl, string? Version, DateTime? BuiltAt, bool IsOwner, bool OnMac);
public record Credentials(string UserName, string Password);
public record SetupRequest(string UserName, string Password, string CompanyName, DateOnly BooksBegin, BusinessKind Kind = BusinessKind.SCorporation);
public record PasswordChange(string CurrentPassword, string NewPassword);
public record CompanyInfo(string Name, string Address, string Email, string Phone, string Website, DateOnly BooksBegin, bool CashBasis, DateOnly? ClosingDate, bool HasLogo,
    string SalesTaxName, decimal SalesTaxPercent, string InvoiceMessage, int FiscalYearStartMonth, string PayLink, BusinessKind Kind, string TaxForm);
public record CompanyUpdate(string Name, string Address, string Email, string Phone, string Website, bool CashBasis);
public record ClosingDateUpdate(DateOnly? ClosingDate);
public record AccountInfo(int Id, string Number, string Name, AccountType Type, SystemRole Role, string Description, bool IsActive, TaxLine? TaxLine);
public record AccountInput(string Number, string Name, AccountType Type, string Description, bool IsActive = true, TaxLine? TaxLine = null);
/// <param name="AccountIds">Several at once.</param>
public record KindUpdate(BusinessKind Kind, bool Apply = false);
/// <param name="Adds">Accounts this kind of business usually has, and these books don't.</param>
/// <param name="Unsure">Categories with no clear line on the new form.</param>
public record KindChange(string Form, IReadOnlyList<string> Adds, IReadOnlyList<string> Unsure);
public record TaxLineUpdate(IReadOnlyList<int> AccountIds, TaxLine? TaxLine);
public record JournalLineInput(int AccountId, decimal Debit, decimal Credit, string Memo, int? TagId = null);
public record JournalInput(DateOnly Date, string Number, string Memo, IReadOnlyList<JournalLineInput> Lines, int Version = 0, string? OverrideReason = null, bool IsAdjusting = false);
public record VoidRequest(int Version, string? OverrideReason = null);
public record JournalLineInfo(int AccountId, string AccountName, decimal Debit, decimal Credit, string Memo, int? TagId, string TagName);
public record JournalInfo(int Id, int Version, DateOnly Date, string Number, string Memo, bool IsVoid, bool IsAdjusting, decimal Total, IReadOnlyList<JournalLineInfo> Lines);
public record AuditInfo(DateTime At, string User, string Action, string EntityType, int? EntityId, string Summary, string? OverrideReason);

public static class Api
{
    private const int MaxLogoBytes = 2 * 1024 * 1024;
    /// <summary>Tells two builds of the same version apart.</summary>
    private static readonly DateTime BuiltAt = File.GetLastWriteTimeUtc(typeof(Session).Assembly.Location);
    private const long MaxBackupBytes = 2L * 1024 * 1024 * 1024;
    private static readonly SemaphoreSlim SetupOnce = new(1, 1);

    public static void MapSmartLedgerApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        MapSession(api);
        MapCompany(api);
        MapAccounts(api);
        MapJournal(api);
        MapTemplates(api);
        MapReports(api);
        MapBackups(api);
        api.MapLists();
        api.MapSales();
        api.MapPayments();
        api.MapSpending();
        api.MapBank();
        api.MapBankConnection();
        api.MapCleanUp();
        api.MapReconcile();
        api.MapStarting();
        api.MapQuickBooks();
        api.MapMoving();
        api.MapReceipts();
        api.MapUpdates();
        api.MapRecurringExpenses();
        api.MapPayroll();
        api.MapEquipment();
        api.MapLoans();
        api.MapBills();
        api.MapSavedReports();
        api.MapRefunds();
        api.MapProjects();
        api.MapTime();
        api.MapBilling();
        api.MapEstimates();
        api.MapRecurring();
        api.MapReminders();
        api.MapStatements();
        api.MapBudgets();
        api.MapYearEnd();
        api.MapAccountant();
        api.MapLook();
        api.MapGet("/pdf-previews/{id:guid}", (Guid id, PdfPreviews previews, HttpContext http) => PdfPreviews.Show(http, previews.Get(id), "Preview.pdf"));
        PracticeSite.Map(api);
        api.MapEmail();
        api.MapUsers();
    }

    /// <summary>A date the calendar can still add years to.</summary>
    internal static DateOnly? Near(DateOnly? date) => date is { Year: < 1900 or > 2200 } ? throw new LedgerException("That date is too far away.") : date;

    internal static string UserName(this ClaimsPrincipal user) => user.Identity?.Name ?? "unknown";

    private static void MapSession(RouteGroupBuilder api)
    {
        api.MapGet("/health", () => new { status = "ok" }).AllowAnonymous().ExcludeFromDescription();

        // The token is in the reply body, which other sites can't read.
        api.MapGet("/session", async (HttpContext http, IAntiforgery antiforgery, Site site, AppDb app, LedgerDb db, UserManager<IdentityUser> users) =>
        {
            var signedIn = http.User.Identity?.IsAuthenticated == true;
            return new Session(!site.IsPractice && !await app.Users.AnyAsync(), signedIn ? http.User.UserName() : null,
                signedIn ? await db.Company.Select(c => c.Name).SingleOrDefaultAsync() : null,
                antiforgery.GetAndStoreTokens(http).RequestToken!, site.IsPractice, signedIn ? site.PracticeUrl : null, signedIn ? typeof(Session).Assembly.GetName().Version!.ToString(3) : null, signedIn ? BuiltAt : null,
                signedIn && !site.IsPractice && (await UsersApi.OwnerAsync(users))?.Id == users.GetUserId(http.User), OperatingSystem.IsMacOS());
        }).AllowAnonymous();

        api.MapPost("/setup", async (SetupRequest input, AppDb app, LedgerDb db, UserManager<IdentityUser> users, SignInManager<IdentityUser> signIn) =>
        {
            await SetupOnce.WaitAsync();
            try
            {
                if (await app.Users.AnyAsync()) throw new LedgerException("Setup is already finished.  Sign in instead.");
                var name = Required(input.CompanyName, "your company's name");
                if (!Enum.IsDefined(input.Kind)) throw new LedgerException("Choose what kind of business it is.");
                if (input.BooksBegin.Year is < 1980 or > 2100) throw new LedgerException("Check the date your books begin.");

                // The books come first: the login is what marks setup as finished, so a failure can be retried.
                var user = new IdentityUser(input.UserName.Trim());
                foreach (var validator in users.PasswordValidators) Check(await validator.ValidateAsync(users, user, input.Password));

                await using (var transaction = await db.Database.BeginTransactionAsync())
                {
                    var company = await db.Company.SingleOrDefaultAsync();
                    if (company is null) db.Company.Add(company = new CompanySettings());
                    company.Name = name;
                    company.BooksBegin = input.BooksBegin;
                    company.Kind = input.Kind;
                    var isNew = !await db.Accounts.AnyAsync();
                    if (isNew)
                        db.Accounts.AddRange(ChartOfAccounts.For(input.Kind).Select(t => new Account
                        {
                            Number = t.Number, Name = t.Name, Type = t.Type, Role = t.Role, Description = t.Description, TaxLine = t.Tax,
                        }));
                    Log(db, user.UserName!, "Created", "Company", null, $"Company {name} set up");
                    await db.SaveChangesAsync();
                    await transaction.CommitAsync();
                }
                Check(await users.CreateAsync(user, input.Password));
                await signIn.SignInAsync(user, isPersistent: false);
                return TypedResults.NoContent();
            }
            finally { SetupOnce.Release(); }
        }).AllowAnonymous();

        api.MapPost("/login", async (Credentials input, SignInManager<IdentityUser> signIn) =>
        {
            var result = await signIn.PasswordSignInAsync(input.UserName.Trim(), input.Password, isPersistent: false, lockoutOnFailure: true);
            if (result.IsLockedOut) throw new LedgerException("Too many tries.  Wait five minutes, then try again.");
            if (!result.Succeeded) throw new LedgerException("That user name and password don't match.");
            return TypedResults.NoContent();
        }).AllowAnonymous();

        api.MapPost("/logout", async (SignInManager<IdentityUser> signIn) => { await signIn.SignOutAsync(); return TypedResults.NoContent(); });

        api.MapPost("/password", async (PasswordChange input, ClaimsPrincipal me, UserManager<IdentityUser> users, SignInManager<IdentityUser> signIn) =>
        {
            var user = await users.GetUserAsync(me) ?? throw new RecordNotFoundException("user");
            Check(await users.ChangePasswordAsync(user, input.CurrentPassword, input.NewPassword));
            await signIn.RefreshSignInAsync(user);
            return TypedResults.NoContent();
        });
    }

    private static void MapCompany(RouteGroupBuilder api)
    {
        api.MapGet("/company", async (LedgerDb db) => (await db.Company.Select(c => new { Company = new CompanySettings
        {
            Name = c.Name, Address = c.Address, Email = c.Email, Phone = c.Phone, Website = c.Website, BooksBegin = c.BooksBegin, CashBasis = c.CashBasis,
            ClosingDate = c.ClosingDate, SalesTaxName = c.SalesTaxName, SalesTaxPercentE4 = c.SalesTaxPercentE4, InvoiceMessage = c.InvoiceMessage, PayLink = c.PayLink, FiscalYearStartMonth = c.FiscalYearStartMonth, Kind = c.Kind,
        }, HasLogo = c.Logo != null }).ToListAsync()).Select(x => new CompanyInfo(x.Company.Name, x.Company.Address, x.Company.Email, x.Company.Phone, x.Company.Website,
            x.Company.BooksBegin, x.Company.CashBasis, x.Company.ClosingDate, x.HasLogo, x.Company.SalesTaxName, Money.FromE4(x.Company.SalesTaxPercentE4), x.Company.InvoiceMessage, x.Company.FiscalYearStartMonth, x.Company.PayLink, x.Company.Kind, TaxForm.For(x.Company.Kind).Name)).Single());

        api.MapPut("/company", async (CompanyUpdate input, LedgerDb db, ClaimsPrincipal user) =>
        {
            var c = await db.Company.SingleAsync();
            c.Name = Required(input.Name, "your company's name");
            (c.Address, c.Email, c.Phone, c.Website, c.CashBasis) = (input.Address.Trim(), input.Email.Trim(), input.Phone.Trim(), input.Website.Trim(), input.CashBasis);
            Log(db, user.UserName(), "Changed", "Company", null, "Company details changed");
            await db.SaveChangesAsync();
            return TypedResults.NoContent();
        });

        // Another tax form, and other names for the owners' accounts.  Nothing in the books changes.
        api.MapPut("/company/kind", async (KindUpdate input, LedgerDb db, ClaimsPrincipal user) =>
        {
            if (!Enum.IsDefined(input.Kind)) throw new LedgerException("Choose what kind of business it is.");
            var c = await db.Company.SingleAsync();
            var accounts = await db.Accounts.ToListAsync();
            var (before, missing) = (ChartOfAccounts.For(c.Kind).Select(t => t.Name).ToHashSet(), new List<string>());
            foreach (var t in ChartOfAccounts.For(input.Kind).Where(t => c.Kind != input.Kind && !before.Contains(t.Name) && !accounts.Any(a => string.Equals(a.Name, t.Name, StringComparison.OrdinalIgnoreCase))))
            {
                missing.Add(t.Name);
                if (!input.Apply) continue;
                db.Accounts.Add(new Account { Number = accounts.Any(a => a.Number == t.Number) ? "" : t.Number, Name = t.Name, Type = t.Type, Role = t.Role, Description = t.Description, TaxLine = t.Tax });
            }
            var unsure = new List<string>();
            foreach (var a in accounts.Where(a => c.Kind != input.Kind && a.Role == SystemRole.None))
            {
                var line = TaxForm.Move(a.TaxLine, a.Name, a.Type, input.Kind);
                if (line is null && a.TaxLine is not null && AccountRules.IsProfitAndLoss(a.Type)) unsure.Add(a.Name);
                if (input.Apply) a.TaxLine = line;
            }
            if (input.Apply && c.Kind != input.Kind)
            {
                c.Kind = input.Kind;
                Log(db, user.UserName(), "Changed", "Company", null, $"Kind of business changed to {TaxForm.For(input.Kind).Owner}, which files {TaxForm.For(input.Kind).Name}");
                await db.SaveChangesAsync();
            }
            return new KindChange(TaxForm.For(input.Kind).Name, missing, unsure);
        });

        api.MapPut("/company/closing-date", async (ClosingDateUpdate input, LedgerDb db, ClaimsPrincipal user) =>
        {
            if (input.ClosingDate > DateOnly.FromDateTime(DateTime.Today)) throw new LedgerException("The closing date can't be in the future.");
            var c = await db.Company.SingleAsync();
            Log(db, user.UserName(), "Changed", "ClosingDate", null, $"Closing date changed from {Show(c.ClosingDate)} to {Show(input.ClosingDate)}");
            c.ClosingDate = input.ClosingDate;
            await db.SaveChangesAsync();
            return TypedResults.NoContent();
            static string Show(DateOnly? d) => d?.ToString("yyyy-MM-dd") ?? "none";
        });

        api.MapGet("/company/logo", async (LedgerDb db) =>
        {
            var c = await db.Company.AsNoTracking().SingleAsync();
            return c.Logo is null ? throw new RecordNotFoundException("logo") : Results.File(c.Logo, c.LogoContentType!);
        });

        // The body is the image itself.
        api.MapPut("/company/logo", async (HttpRequest request, LedgerDb db, ClaimsPrincipal user) =>
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            for (int read; (read = await request.Body.ReadAsync(chunk)) > 0;)
            {
                if (buffer.Length + read > MaxLogoBytes) throw new LedgerException("That logo is larger than 2 MB.  Choose a smaller image.");
                buffer.Write(chunk, 0, read);
            }
            var bytes = buffer.ToArray();
            // Judge by content, not by what the browser claims.  SVG is excluded because it can carry scripts.
            var type = bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) ? "image/png"
                : bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "image/jpeg"
                : throw new LedgerException("Choose a PNG or JPEG image for your logo.");
            SalesPdf.CheckLogo(bytes);
            var c = await db.Company.SingleAsync();
            (c.Logo, c.LogoContentType) = (bytes, type);
            Log(db, user.UserName(), "Changed", "Company", null, "Logo changed");
            await db.SaveChangesAsync();
            return TypedResults.NoContent();
        });

        api.MapDelete("/company/logo", async (LedgerDb db, ClaimsPrincipal user) =>
        {
            var c = await db.Company.SingleAsync();
            (c.Logo, c.LogoContentType) = (null, null);
            Log(db, user.UserName(), "Changed", "Company", null, "Logo removed");
            await db.SaveChangesAsync();
            return TypedResults.NoContent();
        });
    }

    private static void MapAccounts(RouteGroupBuilder api)
    {
        api.MapGet("/accounts", async (LedgerDb db) => await db.Accounts.OrderBy(a => a.Number).ThenBy(a => a.Name)
            .Select(a => new AccountInfo(a.Id, a.Number, a.Name, a.Type, a.Role, a.Description, a.IsActive, a.TaxLine)).ToListAsync());
        api.MapGet("/tax-lines", async (LedgerDb db) => (await FormAsync(db)).Lines);
        api.MapPut("/accounts/tax-line", async (TaxLineUpdate input, LedgerDb db, ClaimsPrincipal user) =>
        {
            var accounts = await db.Accounts.Where(a => input.AccountIds.Contains(a.Id)).ToListAsync();
            if (accounts.Count != input.AccountIds.Distinct().Count()) throw new RecordNotFoundException("account");
            var form = await FormAsync(db);
            foreach (var account in accounts)
            {
                SetTaxLine(account, input.TaxLine, form);
                Log(db, user.UserName(), "Changed", "Account", account.Id, $"Account {account.Name} {(input.TaxLine is { } line ? $"goes on tax line {form.Of(line)!.Number}, {form.Of(line)!.Name}" : "taken off its tax line")}");
            }
            await db.SaveChangesAsync();
            return TypedResults.NoContent();
        });

        api.MapPost("/accounts", (AccountInput input, LedgerDb db, ClaimsPrincipal user) => SaveAccountAsync(null, input, db, user));
        api.MapPut("/accounts/{id:int}", (int id, AccountInput input, LedgerDb db, ClaimsPrincipal user) => SaveAccountAsync(id, input, db, user));
    }

    private static async Task<AccountInfo> SaveAccountAsync(int? id, AccountInput input, LedgerDb db, ClaimsPrincipal user)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var name = Required(input.Name, "a name for the account");
        var number = input.Number.Trim();
        if (!Enum.IsDefined(input.Type)) throw new LedgerException("Choose an account type.");
        if (await db.Accounts.AnyAsync(a => a.Id != id && a.Name == name)) throw new LedgerException($"You already have an account named {name}.");
        if (number != "" && await db.Accounts.AnyAsync(a => a.Id != id && a.Number == number)) throw new LedgerException($"Another account already uses number {number}.");

        var account = id is null ? new Account { Type = input.Type } : await db.Accounts.FindAsync(id) ?? throw new RecordNotFoundException("account");
        if (id is null)
        {
            if (input.Type == AccountType.AccountsReceivable) throw new LedgerException("You already have Accounts Receivable, and one is all you need.");
            db.Accounts.Add(account);
        }
        else
        {
            if (account.Type != input.Type)
            {
                if (account.Role != SystemRole.None) throw new LedgerException("Smart Ledger relies on this account, so its type can't change.  You can still rename it.");
                if (input.Type == AccountType.AccountsReceivable) throw new LedgerException("You already have Accounts Receivable, and one is all you need.");
                if (await db.Lines.AnyAsync(l => l.AccountId == id))
                    throw new LedgerException("This account has transactions, so changing its type would alter past reports.  Create a new account instead.");
            }
            if (await db.Services.AnyAsync(s => s.IncomeAccountId == id))
            {
                if (AccountRules.ClassOf(input.Type) != AccountClass.Income) throw new LedgerException("A service records its income here.  Point that service at another account first.");
                if (!input.IsActive && await db.Services.AnyAsync(s => s.IncomeAccountId == id && s.IsActive))
                    throw new LedgerException("An active service records its income here.  Point that service at another account first.");
            }
            if (account.IsActive && !input.IsActive)
            {
                if (account.Role != SystemRole.None) throw new LedgerException("Smart Ledger relies on this account, so it has to stay active.");
                if (!AccountRules.IsProfitAndLoss(account.Type) && await db.Lines.Where(l => l.AccountId == id && !l.Transaction.IsVoid).SumAsync(l => l.Cents) != 0)
                    throw new LedgerException("This account still has a balance.  Move the balance to another account first.");
            }
        }
        (account.Name, account.Number, account.Type, account.Description, account.IsActive) = (name, number, input.Type, input.Description.Trim(), input.IsActive);
        SetTaxLine(account, input.TaxLine, await FormAsync(db));
        await db.SaveChangesAsync();
        Log(db, user.UserName(), id is null ? "Created" : "Changed", "Account", account.Id, $"Account {name} ({(account.IsActive ? "active" : "inactive")})");
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return new AccountInfo(account.Id, account.Number, account.Name, account.Type, account.Role, account.Description, account.IsActive, account.TaxLine);
    }

    private static async Task<TaxFormInfo> FormAsync(LedgerDb db) => TaxForm.For(await db.Company.Select(c => c.Kind).SingleAsync());
    private static void SetTaxLine(Account account, TaxLine? line, TaxFormInfo form)
    {
        if (line is { } chosen && (!Enum.IsDefined(chosen) || !form.Fits(chosen, account.Type))) throw new LedgerException($"{account.Name} can't go on that line of the tax return.  Income and expense accounts go on the return, and owner accounts go on the owners' lines.");
        account.TaxLine = line;
    }

    private static void MapJournal(RouteGroupBuilder api)
    {
        api.MapGet("/journal", async (LedgerDb db, [Range(1, 500)] int take = 100, int skip = 0) =>
            (await Journals(db).OrderByDescending(t => t.Date).ThenByDescending(t => t.Id).Skip(Math.Max(skip, 0)).Take(Math.Clamp(take, 1, 500)).ToListAsync()).Select(ToInfo));

        api.MapGet("/journal/{id:int}", async (int id, LedgerDb db) =>
            ToInfo(await Journals(db).SingleOrDefaultAsync(t => t.Id == id) ?? throw new RecordNotFoundException("journal entry")));

        api.MapPost("/journal/preview", async (JournalInput input, LedgerService ledger) => await ledger.PreviewAsync(ToDraft(input)));

        api.MapPost("/journal", async (JournalInput input, LedgerService ledger, LedgerDb db, ClaimsPrincipal user) =>
            await ReloadAsync(db, (await ledger.PostAsync(ToDraft(input), user.UserName(), input.OverrideReason)).Id));

        api.MapPut("/journal/{id:int}", async (int id, JournalInput input, LedgerService ledger, LedgerDb db, ClaimsPrincipal user) =>
            await ReloadAsync(db, (await ledger.UpdateAsync(id, input.Version, ToDraft(input), user.UserName(), input.OverrideReason)).Id));

        api.MapPost("/journal/{id:int}/void", async (int id, VoidRequest input, LedgerService ledger, LedgerDb db, ClaimsPrincipal user) =>
            await ReloadAsync(db, (await ledger.VoidAsync(id, input.Version, TransactionType.Journal, user.UserName(), input.OverrideReason)).Id));
    }

    private static void MapTemplates(RouteGroupBuilder api)
    {
        api.MapGet("/journal-templates", (TemplateService templates) => templates.ListAsync());
        api.MapPost("/journal-templates", async (TemplateInput input, TemplateService templates, ClaimsPrincipal user) => { await templates.SaveAsync(input, user.UserName()); return await templates.ListAsync(); });
        api.MapDelete("/journal-templates/{id:int}", async (int id, TemplateService templates, ClaimsPrincipal user) => { await templates.DeleteAsync(id, user.UserName()); return await templates.ListAsync(); });
    }

    private static IQueryable<LedgerTransaction> Journals(LedgerDb db) => db.Transactions.AsNoTracking()
        .Where(t => t.Type == TransactionType.Journal).Include(t => t.Lines.OrderBy(l => l.LineNumber)).ThenInclude(l => l.Account).Include(t => t.Lines).ThenInclude(l => l.Tag);

    private static async Task<JournalInfo> ReloadAsync(LedgerDb db, int id) => ToInfo(await Journals(db).SingleAsync(t => t.Id == id));

    private static EntryDraft ToDraft(JournalInput input) => new(TransactionType.Journal, input.Date, input.Number, input.Memo, [.. input.Lines.Select(l =>
    {
        if (l.Debit < 0 || l.Credit < 0) throw new LedgerException("Enter amounts as positive numbers.  Use the other column to reverse direction.");
        if (l.Debit != 0 && l.Credit != 0) throw new LedgerException("A line can have a debit or a credit, but not both.");
        return new PostingLine(l.AccountId, Money.ToCents(l.Debit) - Money.ToCents(l.Credit), l.Memo, l.TagId);
    })], input.IsAdjusting);

    private static JournalInfo ToInfo(LedgerTransaction t) => new(t.Id, t.Version, t.Date, t.Number, t.Memo, t.IsVoid, t.IsAdjusting,
        Money.FromCents(t.Lines.Where(l => l.Cents > 0).Sum(l => l.Cents)),
        [.. t.Lines.Select(l => new JournalLineInfo(l.AccountId, l.Account.Name, Money.FromCents(Math.Max(l.Cents, 0)), Money.FromCents(Math.Max(-l.Cents, 0)), l.Memo, l.TagId, l.Tag?.Name ?? ""))]);

    private static void MapReports(RouteGroupBuilder api)
    {
        api.MapGet("/reports/trial-balance", (DateOnly asOf, bool? cashBasis, ReportService reports) => reports.TrialBalanceAsync(asOf, cashBasis));
        // One address per report, for the screen, a PDF, or a spreadsheet.
        api.MapGet("/reports/{kind}", (ReportKind kind, [AsParameters] ReportOptions options, [AsParameters] ReportDesign design, ReportService reports) => reports.CreateAsync(kind, options with { Design = design }));
        api.MapGet("/reports/{kind}/pdf", async (ReportKind kind, [AsParameters] ReportOptions options, [AsParameters] ReportDesign design, ReportService reports) =>
        {
            var report = await reports.CreateAsync(kind, options with { Design = design });
            return TypedResults.File(ReportFiles.Pdf(report), "application/pdf", report.FileName + ".pdf");
        });
        api.MapGet("/reports/{kind}/excel", async (ReportKind kind, [AsParameters] ReportOptions options, [AsParameters] ReportDesign design, ReportService reports) =>
        {
            var report = await reports.CreateAsync(kind, options with { Design = design });
            return TypedResults.File(ReportFiles.Excel(report), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", report.FileName + ".xlsx");
        });
        api.MapGet("/overview", async (DateOnly? today, ReportService reports, BackupCopier copier) =>
        {
            var overview = await reports.OverviewAsync(Near(today) ?? DateOnly.FromDateTime(DateTime.Today));
            return await copier.TaskAsync() is { Count: > 0 } task && (await copier.GetAsync()).Folder != "" ? overview with { Tasks = [.. overview.Tasks, task] } : overview;
        });
        api.MapGet("/month-end/{year:int}/{month:int}", async (int year, int month, ReportService reports, BackupCopier copier) =>
        {
            var monthEnd = await reports.MonthEndAsync(year, month);
            return await copier.TaskAsync() is { } task ? monthEnd with { Tasks = [.. monthEnd.Tasks, task] } : monthEnd;
        });
        api.MapGet("/verify", (ReportService reports) => reports.VerifyAsync());
        api.MapGet("/audit", async (LedgerDb db, string? entityType, int? entityId, int skip = 0) => await db.Audit
            .Where(a => (entityType == null || a.EntityType == entityType) && (entityId == null || a.EntityId == entityId))
            .OrderByDescending(a => a.Id).Skip(Math.Max(skip, 0)).Take(200)
            .Select(a => new AuditInfo(a.At, a.User, a.Action, a.EntityType, a.EntityId, a.Summary, a.OverrideReason)).ToListAsync());
    }

    private static void MapBackups(RouteGroupBuilder api)
    {
        api.MapGet("/backups", (BackupService backups) => backups.List());
        api.MapPost("/backups", async (BackupService backups, BackupCopier copier) => { var made = backups.Create(BackupKind.Manual); await copier.CatchUpAsync(); return made; });
        api.MapGet("/backup-copy", (BackupCopier copier) => copier.GetAsync());
        api.MapPut("/backup-copy", (BackupCopyInput input, BackupCopier copier) => copier.SetAsync(input));
        api.MapPost("/backup-copy/run", async (BackupCopier copier) => { await copier.CatchUpAsync(again: true); return await copier.GetAsync(); });
        api.MapPost("/backup-copy/pick", async () => new PickedFolder(await MacFolder.PickAsync()));
        api.MapDelete("/backup-copy", async (BackupCopier copier) => { await copier.StopAsync(); return TypedResults.NoContent(); });
        api.MapGet("/backups/{name}", (string name, BackupService backups) =>
            Results.File(backups.PathOf(name), "application/octet-stream", name));
        api.MapPost("/backups/{name}/restore", (string name, BackupService backups, ClaimsPrincipal user) =>
            backups.RestoreAsync(backups.PathOf(name), user.UserName())).WithMetadata(new LocksBooks());

        // The body is the backup file itself.
        api.MapPost("/backups/restore-upload", async (HttpRequest request, BackupService backups, DataPaths paths, ClaimsPrincipal user) =>
        {
            var temp = Path.Combine(paths.Root, $"upload-{Guid.NewGuid():N}.tmp");
            try
            {
                await using (var file = File.Create(temp)) await request.Body.CopyToAsync(file);
                return await backups.RestoreAsync(temp, user.UserName(), Uri.UnescapeDataString(request.Headers["X-Backup-Password"].ToString()));
            }
            finally { File.Delete(temp); }
        }).WithMetadata(new LocksBooks(), new RequestSizeLimitAttribute(MaxBackupBytes));
    }

    private static string Required(string value, string what) =>
        string.IsNullOrWhiteSpace(value) ? throw new LedgerException($"Enter {what}.") : value.Trim();

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded) throw new LedgerException(string.Join("  ", result.Errors.Select(e => e.Description)));
    }

    private static void Log(LedgerDb db, string user, string action, string type, int? id, string summary) =>
        db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = user, Action = action, EntityType = type, EntityId = id, Summary = summary });
}
