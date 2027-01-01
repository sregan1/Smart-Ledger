using System.Globalization;
using System.Reflection;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting.WindowsServices;
using SmartLedger.Data;
using SmartLedger.Server;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en-US");

// The build runs this program briefly to describe the API.  It must not touch any data then.
var describingApi = Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";

var resettingPassword = args is [PasswordReset.Command];
var practicePort = 0;

// As a Mac app.  Opening it hands over to a copy the Mac keeps running, and shows that one in the browser.
var showWhenStarted = false;
if (MacApp.IsBundled && args.Length == 0)
{
    var opening = await MacApp.OpenAsync(DataFolder.Usual, UpdateChecker.Current);
    if (opening != MacApp.Opening.RunHere) return opening == MacApp.Opening.Done ? 0 : 1;
    showWhenStarted = true;
}
// Someone else on the same Mac may be using the usual port.
int? macPort = null;
if (MacApp.IsBundled && !resettingPassword)
{
    DataFolder.Prepare(new DataPaths(DataFolder.Usual));
    var last = MacApp.Read(DataFolder.Usual);
    MacApp.Forget(DataFolder.Usual);
    macPort = MacApp.ChoosePort(last?.Port, 5185, MacApp.IsFree);
}

var app = await BuildAsync(practice: false);
if (resettingPassword) return await PasswordReset.RunAsync(app.Services);
await app.StartAsync();
if (macPort is { } taken)
{
    MacApp.Note(DataFolder.Usual, new(taken, Environment.ProcessId, UpdateChecker.Current));
    if (showWhenStarted) MacApp.Show(taken);
}
var practiceSite = describingApi || practicePort == 0 ? null : await StartPracticeAsync();
await app.WaitForShutdownAsync();
if (practiceSite is not null) await practiceSite.StopAsync();
return Environment.ExitCode;

// The real books are already running by now.  A problem here must never get in their way.
async Task<WebApplication?> StartPracticeAsync()
{
    try
    {
        var site = await BuildAsync(practice: true);
        await site.StartAsync();
        app.Services.GetRequiredService<Site>().PracticeUrl = $"http://localhost:{practicePort}";
        return site;
    }
    catch (Exception e)
    {
        app.Logger.LogWarning(e, "The practice company couldn't start.  Your own books aren't affected.");
        return null;
    }
}

async Task<WebApplication> BuildAsync(bool practice)
{
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions
    {
        Args = args,
        ContentRootPath = WindowsServiceHelpers.IsWindowsService() || MacApp.IsBundled ? AppContext.BaseDirectory : null,
    });
    if (!practice) builder.Services.AddWindowsService(o => o.ServiceName = "SmartLedger");
    // A browser can hold its connection open long after its last request.  Anything really being saved is done well before this.
    builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(practice ? 2 : 10));
    // It warns every time that replies aren't cached, which is what we want.
    builder.Logging.AddFilter("Microsoft.AspNetCore.Antiforgery", LogLevel.Error);

    var port = macPort ?? builder.Configuration.GetValue("SmartLedger:Port", 5185);
    // Zero turns the practice company off.
    practicePort = builder.Configuration.GetValue("SmartLedger:PracticePort", port + 1);

    // Only this computer can connect.  Listening here overrides any other URL setting.
    builder.WebHost.ConfigureKestrel(k =>
    {
        k.AddServerHeader = false;
        k.ListenLocalhost(practice ? practicePort : port);
    });

    var configured = builder.Configuration["SmartLedger:DataPath"];
    var paths = new DataPaths(string.IsNullOrWhiteSpace(configured)
        ? DataFolder.Usual
        : Path.Combine(builder.Environment.ContentRootPath, configured));
    if (practice) paths = new DataPaths(Path.Combine(paths.Root, "practice"));
    if (resettingPassword) builder.Logging.ClearProviders();
    if (!describingApi && !resettingPassword) DataFolder.Prepare(paths);

    builder.Services.AddSingleton(paths);
    builder.Services.AddSingleton(new Site { IsPractice = practice });
    builder.Services.AddSingleton<PracticeCompany>();
    builder.Services.AddSingleton<BooksGate>();
    builder.Services.AddSingleton<BackupService>();
    builder.Services.AddScoped<BackupCopier>();
    builder.Services.AddScoped<UpdateChecker>();
    if (!describingApi && !practice) {
        builder.Services.AddHostedService<DailyBackup>();
        builder.Services.AddHostedService<RecurringJob>();
        builder.Services.AddHostedService<UpdateJob>();
        builder.Services.AddHostedService<BankConnectionJob>();
        if (MacApp.IsBundled && args is [MacApp.Background]) builder.Services.AddHostedService<MacAppWatch>();
    }
    builder.Services.AddDbContext<AppDb>(o => o.UseSqlite(DataPaths.ConnectionString(paths.App)));
    builder.Services.AddDbContext<LedgerDb>(o => o.UseSqlite(DataPaths.ConnectionString(paths.Books)));
    builder.Services.AddScoped<LedgerService>();
    builder.Services.AddScoped<ReportService>();
    builder.Services.AddScoped<BudgetService>();
    builder.Services.AddScoped<ListService>();
    builder.Services.AddScoped<ImportService>();
    builder.Services.AddScoped<SalesService>();
    builder.Services.AddScoped<SalesReceiptService>();
    builder.Services.AddScoped<UncollectedService>();
    builder.Services.AddScoped<CleanUpService>();
    builder.Services.AddScoped<AccountantService>();
    builder.Services.AddScoped<PaymentService>();
    builder.Services.AddScoped<SpendingService>();
    builder.Services.AddScoped<BankService>();
    builder.Services.AddScoped<BankFeedService>();
    builder.Services.AddScoped<BankConnection>();
    builder.Services.AddScoped<ReconcileService>();
    builder.Services.AddScoped<StartingService>();
    builder.Services.AddSingleton(_ => new OldCompanyStore());
    builder.Services.AddScoped<QuickBooksService>();
    builder.Services.AddScoped<PortableService>();
    builder.Services.AddScoped<MovingService>();
    builder.Services.AddScoped<ReceiptService>();
    builder.Services.AddSingleton<ReceiptReader>();
    builder.Services.AddScoped<RefundService>();
    builder.Services.AddScoped<ProjectService>();
    builder.Services.AddScoped<TagService>();
    builder.Services.AddScoped<OwnFieldService>();
    builder.Services.AddScoped<TimeService>();
    builder.Services.AddScoped<BillingService>();
    builder.Services.AddScoped<EstimateService>();
    builder.Services.AddScoped<RecurringService>();
    builder.Services.AddScoped<RecurringExpenseService>();
    builder.Services.AddScoped<PayrollService>();
    builder.Services.AddScoped<EquipmentService>();
    builder.Services.AddScoped<LoanService>();
    builder.Services.AddScoped<BillService>();
    builder.Services.AddScoped<SavedReportService>();
    builder.Services.AddScoped<ReminderService>();
    builder.Services.AddScoped<CustomerStatementService>();
    builder.Services.AddSingleton<PdfPreviews>();
    builder.Services.AddScoped<TemplateService>();
    builder.Services.AddSingleton<EmailSecrets>();
    builder.Services.AddSingleton<PendingSignIns>();
    builder.Services.AddScoped<MicrosoftMail>();
    builder.Services.AddScoped<EmailSender>();
    builder.Services.AddHttpClient(MicrosoftMail.ClientName, c => c.Timeout = TimeSpan.FromSeconds(60));
    // GitHub wants a name for whoever asks.  This one is the same for everybody.
    builder.Services.AddHttpClient(UpdateChecker.ClientName, c => { c.Timeout = TimeSpan.FromSeconds(15); c.MaxResponseContentBufferSize = 1 << 20; c.DefaultRequestHeaders.UserAgent.ParseAdd("SmartLedger"); });

    // Redirects are followed by hand, so the sign-in never goes anywhere else.  The address of a setup code works like a password, so it isn't logged.
    builder.Services.AddHttpClient(BankConnection.ClientName, c => { c.Timeout = TimeSpan.FromSeconds(90); c.MaxResponseContentBufferSize = 32 << 20; c.DefaultRequestHeaders.UserAgent.ParseAdd("SmartLedger"); })
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = System.Net.DecompressionMethods.All });
    builder.Logging.AddFilter("System.Net.Http.HttpClient." + BankConnection.ClientName, LogLevel.Warning);

    var keys = builder.Services.AddDataProtection().SetApplicationName("SmartLedger");
    if (!describingApi)
    {
        keys.PersistKeysToFileSystem(new DirectoryInfo(paths.Keys));
        if (OperatingSystem.IsWindows()) keys.ProtectKeysWithDpapi(protectToLocalMachine: true);
        // Resetting a password reads nothing that's saved, so it has no need to open the keychain.
        else if (OperatingSystem.IsMacOS()) KeychainEncryptor.Use(builder.Services, resettingPassword ? null : MacKeychain.Key());
    }

    builder.Services.AddIdentityCore<IdentityUser>(o =>
    {
        // Length is what makes a password strong; symbol rules mostly make it forgettable.
        o.Password.RequiredLength = 12;
        o.Password.RequireDigit = o.Password.RequireLowercase = o.Password.RequireUppercase = o.Password.RequireNonAlphanumeric = false;
        o.Password.RequiredUniqueChars = 5;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    }).AddEntityFrameworkStores<AppDb>().AddSignInManager();
    builder.Services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(1));
    builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
    builder.Services.ConfigureApplicationCookie(o =>
    {
        o.Cookie.Name = practice ? "SmartLedger.Practice.Auth" : "SmartLedger.Auth";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Strict;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        o.ExpireTimeSpan = TimeSpan.FromHours(12);
        o.SlidingExpiration = true;
        o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
        o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
    });
    // Everything needs a login unless it explicitly says otherwise.
    builder.Services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
    builder.Services.AddAntiforgery(o =>
    {
        o.HeaderName = RequestProtection.HeaderName;
        o.Cookie.Name = practice ? "SmartLedger.Practice.Csrf" : "SmartLedger.Csrf";
        o.Cookie.SameSite = SameSiteMode.Strict;
    });

    builder.Services.ConfigureHttpJsonOptions(o =>
    {
        o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
        o.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
        // A request with something missing is refused instead of being read as blank or zero.
        o.SerializerOptions.RespectNullableAnnotations = true;
        o.SerializerOptions.RespectRequiredConstructorParameters = true;
    });
    builder.Services.AddProblemDetails();
    builder.Services.AddExceptionHandler<LedgerErrors>();
    builder.Services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
    {
        // An enum used as optional anywhere would otherwise be described as optional everywhere.
        foreach (var schema in document.Components?.Schemas?.Values ?? []) if (schema.Enum is { } values) for (var i = values.Count - 1; i >= 0; i--) if (values[i] is null || values[i].GetValueKind() == System.Text.Json.JsonValueKind.Null) values.RemoveAt(i);
        return Task.CompletedTask;
    }));

    var app = builder.Build();
    if (resettingPassword) return app;

    if (!describingApi)
    {
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDb>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<BackupService>().PrepareBooksAsync();
        if (practice && !await scope.ServiceProvider.GetRequiredService<LedgerDb>().Company.AnyAsync()) await scope.ServiceProvider.GetRequiredService<PracticeCompany>().StartOverAsync(DateOnly.FromDateTime(DateTime.Today));
    }

    app.UseExceptionHandler();
    app.UseMiddleware<SecurityHeaders>();
    app.UseDefaultFiles();
    app.UseStaticFiles();
    app.UseAuthentication();
    if (practice) app.UseMiddleware<PracticeSite>();
    app.UseAuthorization();
    app.UseMiddleware<RequestProtection>();

    if (app.Environment.IsDevelopment()) app.MapOpenApi().AllowAnonymous();
    app.MapSmartLedgerApi();
    app.Map("/api/{**rest}", () => Results.NotFound()).ExcludeFromDescription();
    app.MapFallbackToFile("index.html").AllowAnonymous();
    return app;
}
