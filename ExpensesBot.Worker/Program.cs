using ExpensesBot.Data;
using ExpensesBot.ServiceDefaults;
using ExpensesBot.Worker;
using Microsoft.EntityFrameworkCore;

var builder = Host.CreateApplicationBuilder(args);

// Serilog, OpenTelemetry (traces, metrics, OTLP when configured).
builder.AddServiceDefaults();

builder.Services.AddHttpClient();

builder.Services.AddDbContext<ExpensesDbContext>(options =>
    options.UseSqlite(DatabaseConnection.Resolve(
        builder.Configuration.GetConnectionString("ExpensesDatabase"))));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<BotRateLimiter>();
builder.Services.AddSingleton<TelegramSender>();
builder.Services.AddSingleton<TelegramBotHandler>();
builder.Services.AddSingleton<SpeechToText>();
builder.Services.AddSingleton<ReceiptImageReader>();
builder.Services.AddSingleton<ReceiptReader>();
builder.Services.AddSingleton<ExchangeRateService>();
builder.Services.AddSingleton<SecurityQuoteService>();
builder.Services.AddHttpClient(MoexIss.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddSingleton<FeedbackForwarder>();
builder.Services.AddSingleton<ActivityTracker>();
builder.Services.AddHostedService<Worker>();
builder.Services.AddHostedService<OutboxDispatcher>();

var host = builder.Build();

// The API applies migrations too; EF Core takes a migration lock, so whichever
// process starts first creates the schema and the other one is a no-op.
using (var scope = host.Services.CreateScope())
{
    scope.ServiceProvider
        .GetRequiredService<ExpensesDbContext>()
        .Database.Migrate();
}

host.Run();
