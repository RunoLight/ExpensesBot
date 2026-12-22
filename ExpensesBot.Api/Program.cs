using ExpensesBot.Api.Application;
using ExpensesBot.Api.Authentication;
using ExpensesBot.Api.Common;
using ExpensesBot.Api.Endpoints;
using ExpensesBot.Api.Services;
using System.Security.Claims;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using ExpensesBot.ServiceDefaults;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Serilog, OpenTelemetry (traces, metrics, OTLP when configured) and the base health check.
builder.AddServiceDefaults();

// Version in the URL (/api/v1/…), one OpenAPI document per version.
builder.Services.AddVersionedApi();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ConcurrencyExceptionHandler>();
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddDbContext<ExpensesDbContext>(options =>
    options.UseSqlite(DatabaseConnection.Resolve(
        builder.Configuration.GetConnectionString("ExpensesDatabase"))));

// Authentication: Telegram Mini App initData (plus X-Dev-User-Id in Development).
builder.Services.AddSingleton(services => new TelegramInitDataValidator(
    TimeSpan.FromHours(builder.Configuration.GetValue("Telegram:InitDataMaxAgeHours", 24)),
    services.GetRequiredService<TimeProvider>()));
builder.Services.AddScoped<UserProvisioning>();
builder.Services.AddSingleton<DemoMode>();
builder.Services
    .AddAuthentication(TelegramAuthenticationDefaults.Scheme)
    .AddScheme<AuthenticationSchemeOptions, TelegramAuthenticationHandler>(TelegramAuthenticationDefaults.Scheme, _ => { });
builder.Services.AddAuthorization();
builder.Services.AddApiRateLimiting(builder.Configuration);

// Application services: one per feature, endpoints only translate HTTP <-> service calls.
builder.Services.AddScoped<ExchangeRateProvider>();
builder.Services.AddScoped<TransactionService>();
builder.Services.AddScoped<SummaryService>();
builder.Services.AddScoped<CategoryService>();
builder.Services.AddScoped<BudgetService>();
builder.Services.AddScoped<GoalService>();
builder.Services.AddScoped<ReserveService>();
builder.Services.AddScoped<RecurringTransactionService>();
builder.Services.AddScoped<TagService>();
builder.Services.AddScoped<ProfileService>();
builder.Services.AddScoped<WalletService>();
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<CapitalService>();
builder.Services.AddScoped<ReconciliationService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<ApiTokenService>();
builder.Services.AddScoped<DeviceLoginService>();
builder.Services.AddSingleton<ReceiptImageReader>();
builder.Services.AddScoped<CaptureService>();
builder.Services.AddScoped<ImportService>();
builder.Services.AddSingleton<ActivityTracker>();

// MCP: the same services as tools for an assistant acting as the user, at /mcp
// (Streamable HTTP, stateless), signed in with a personal access token.
builder.Services.AddHttpContextAccessor();
builder.Services
    .AddMcpServer(options => options.ServerInfo = new() { Name = "ExpensesBot", Version = typeof(Program).Assembly.GetName().Version?.ToString() ?? "1.0" })
    .WithHttpTransport(options => options.Stateless = true)
    .WithTools([typeof(ExpensesBot.Api.Mcp.FinanceTools)]);

// /health reports the database, the Telegram Bot API and whether the demo is on; see MapDefaultEndpoints.
builder.Services.AddHttpClient(TelegramHealthCheck.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddSingleton<TelegramHealthCheck>();

// Prices of securities held by ticker, from the Moscow Exchange.
builder.Services.AddHttpClient(MoexIss.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddHealthChecks()
    .AddDbContextCheck<ExpensesDbContext>("database")
    .AddCheck<TelegramHealthCheck>("telegram")
    .AddCheck<DemoHealthCheck>("demo");

var allowedOrigins = builder.Configuration
    .GetSection("Cors:AllowedOrigins")
    .Get<string[]>() ?? [];

builder.Services.AddCors(options =>
{
    options.AddPolicy("Client", policy => policy
        .WithOrigins(allowedOrigins)
        .AllowAnyHeader()
        .AllowAnyMethod());
});

var app = builder.Build();

// Apply pending EF Core migrations on startup so a fresh clone (or container)
// works without running `dotnet ef database update` by hand.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
    db.Database.Migrate();

    // Wallets from before wallets had their own categories get them once.
    await WalletBooks.UpgradeWalletsAsync(db, CancellationToken.None);
}

app.UseSerilogRequestLogging();
// A body that isn't valid JSON (or a wrong type in it) is the caller's mistake: 400, not 500.
app.UseExceptionHandler(new ExceptionHandlerOptions
{
    StatusCodeSelector = exception => exception is BadHttpRequestException bad ? bad.StatusCode : StatusCodes.Status500InternalServerError
});
app.UseStatusCodePages();
app.UseCors("Client");
app.UseAuthentication();
app.UseReadOnlyDemo();
app.UseRateLimiter();
app.UseAuthorization();

// Usage statistics: the first authenticated request of a day marks the user active in the app.
// Counting must never break a request, so failures are only logged.
app.Use(async (context, next) =>
{
    await next(context);

    if (!long.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) || context.User.IsDemo())
        return;

    try
    {
        var services = context.RequestServices;
        await services.GetRequiredService<ActivityTracker>().MarkAsync(
            services.GetRequiredService<ExpensesDbContext>(), userId, ActivityChannel.App,
            services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime, CancellationToken.None);
    }
    catch (Exception ex)
    {
        app.Logger.LogWarning(ex, "Couldn't record activity of user {UserId}", userId);
    }
});

// /openapi/v1.json and the Scalar UI at /docs, in every environment: the API is public anyway,
// and with the demo on the docs can send real (read-only) requests.
app.MapApiDocumentation();

var api = app.MapVersionedApi();
api.MapTransactionsEndpoints();
api.MapCategoriesEndpoints();
api.MapRecurringTransactionsEndpoints();
api.MapBudgetsEndpoints();
api.MapGoalsEndpoints();
api.MapReservesEndpoints();
api.MapExchangeEndpoints();
api.MapProfileEndpoints();
api.MapTagEndpoints();
api.MapWalletsEndpoints();
api.MapFeedbackEndpoints();
api.MapAdminEndpoints();
api.MapAccountsEndpoints();
api.MapCapitalEndpoints();
api.MapReportsEndpoints();
api.MapTokensEndpoints();
api.MapCaptureEndpoints();
api.MapDeviceLoginEndpoints();

app.MapMcp("/mcp").RequireAuthorization();

app.MapDefaultEndpoints();

app.Run();

// Exposed for WebApplicationFactory<Program> in integration tests.
public partial class Program { }
