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

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = WindowsServiceHelpers.IsWindowsService() ? AppContext.BaseDirectory : null,
});
builder.Services.AddWindowsService(o => o.ServiceName = "SmartLedger");
// It warns every time that replies aren't cached, which is what we want.
builder.Logging.AddFilter("Microsoft.AspNetCore.Antiforgery", LogLevel.Error);

// Only this computer can connect.  Listening here overrides any other URL setting.
builder.WebHost.ConfigureKestrel(k =>
{
    k.AddServerHeader = false;
    k.ListenLocalhost(builder.Configuration.GetValue("SmartLedger:Port", 5185));
});

var configured = builder.Configuration["SmartLedger:DataPath"];
var paths = new DataPaths(string.IsNullOrWhiteSpace(configured)
    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SmartLedger")
    : Path.Combine(builder.Environment.ContentRootPath, configured));
var resettingPassword = args is [PasswordReset.Command];
if (resettingPassword) builder.Logging.ClearProviders();
if (!describingApi && !resettingPassword) DataFolder.Prepare(paths);

builder.Services.AddSingleton(paths);
builder.Services.AddSingleton<BooksGate>();
builder.Services.AddSingleton<BackupService>();
if (!describingApi) builder.Services.AddHostedService<DailyBackup>();
builder.Services.AddDbContext<AppDb>(o => o.UseSqlite(DataPaths.ConnectionString(paths.App)));
builder.Services.AddDbContext<LedgerDb>(o => o.UseSqlite(DataPaths.ConnectionString(paths.Books)));
builder.Services.AddScoped<LedgerService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<ListService>();
builder.Services.AddScoped<ImportService>();
builder.Services.AddScoped<SalesService>();
builder.Services.AddScoped<PaymentService>();
builder.Services.AddScoped<SpendingService>();
builder.Services.AddScoped<BankService>();
builder.Services.AddScoped<ReconcileService>();
builder.Services.AddScoped<StartingService>();
builder.Services.AddSingleton<EmailSecrets>();
builder.Services.AddSingleton<PendingSignIns>();
builder.Services.AddScoped<MicrosoftMail>();
builder.Services.AddScoped<EmailSender>();
builder.Services.AddHttpClient(MicrosoftMail.ClientName, c => c.Timeout = TimeSpan.FromSeconds(60));

var keys = builder.Services.AddDataProtection().SetApplicationName("SmartLedger");
if (!describingApi)
{
    keys.PersistKeysToFileSystem(new DirectoryInfo(paths.Keys));
    if (OperatingSystem.IsWindows()) keys.ProtectKeysWithDpapi(protectToLocalMachine: true);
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
    o.Cookie.Name = "SmartLedger.Auth";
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
    o.Cookie.Name = "SmartLedger.Csrf";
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
if (resettingPassword) return await PasswordReset.RunAsync(app.Services);

if (!describingApi)
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<AppDb>().Database.MigrateAsync();
    await scope.ServiceProvider.GetRequiredService<BackupService>().PrepareBooksAsync();
}

app.UseExceptionHandler();
app.UseMiddleware<SecurityHeaders>();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<RequestProtection>();

if (app.Environment.IsDevelopment()) app.MapOpenApi().AllowAnonymous();
app.MapSmartLedgerApi();
app.Map("/api/{**rest}", () => Results.NotFound()).ExcludeFromDescription();
app.MapFallbackToFile("index.html").AllowAnonymous();

app.Run();
return 0;
