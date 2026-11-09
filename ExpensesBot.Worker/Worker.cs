using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using ExpensesBot.ServiceDefaults;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json.Linq;

namespace ExpensesBot.Worker;

/// <summary>
/// Background loop: Telegram long polling plus periodic maintenance
/// (recurring transactions, notifications, exchange rates).
/// </summary>
public class Worker(
    ILogger<Worker> logger,
    IServiceProvider serviceProvider,
    IConfiguration configuration,
    TimeProvider clock) : BackgroundService
{
    private static readonly TimeSpan MaintenanceInterval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);
    private const int LongPollTimeoutSeconds = 25;

    private long _lastUpdateId;
    private DateTime _lastMaintenanceUtc = DateTime.MinValue;

    private int DailyReminderHourUtc =>
        configuration.GetValue("Telegram:DailyReminderHourUtc", 17);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Worker started");

        var botToken = TelegramBotToken.Get(configuration);
        if (string.IsNullOrWhiteSpace(botToken))
        {
            logger.LogWarning(
                "Telegram bot token is not configured (Telegram:BotToken or TELEGRAM_BOT_TOKEN). " +
                "Only recurring transactions and exchange rates will be processed.");
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (clock.GetUtcNow().UtcDateTime - _lastMaintenanceUtc >= MaintenanceInterval)
                {
                    await RunMaintenanceAsync(botToken, stoppingToken);
                    _lastMaintenanceUtc = clock.GetUtcNow().UtcDateTime;
                }

                if (string.IsNullOrWhiteSpace(botToken))
                {
                    await Task.Delay(MaintenanceInterval, stoppingToken);
                }
                else if (!await PollTelegramUpdatesAsync(botToken, stoppingToken))
                {
                    await Task.Delay(RetryDelay, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error during worker cycle");
                await Task.Delay(RetryDelay, stoppingToken);
            }
        }

        logger.LogInformation("Worker stopped");
    }

    private async Task RunMaintenanceAsync(string? botToken, CancellationToken ct)
    {
        using var activity = Telemetry.ActivitySource.StartActivity("worker.maintenance");

        await ProcessRecurringTransactionsAsync(ct);

        await serviceProvider
            .GetRequiredService<ExchangeRateService>()
            .UpdateRatesAsync(ct);

        if (!string.IsNullOrWhiteSpace(botToken))
        {
            await QueueScheduledNotificationsAsync(ct);
            await serviceProvider.GetRequiredService<FeedbackForwarder>().ForwardAsync(botToken, ct);
        }
    }

    /// <summary>
    /// Long polling: Telegram holds the request open for up to
    /// <see cref="LongPollTimeoutSeconds"/> seconds and answers as soon as an
    /// update arrives, so messages are handled without extra delay.
    /// </summary>
    private async Task<bool> PollTelegramUpdatesAsync(string botToken, CancellationToken ct)
    {
        try
        {
            var http = serviceProvider.GetRequiredService<IHttpClientFactory>().CreateClient();
            var url = $"https://api.telegram.org/bot{botToken}/getUpdates" +
                      $"?offset={_lastUpdateId + 1}&timeout={LongPollTimeoutSeconds}";

            var json = JObject.Parse(await http.GetStringAsync(url, ct));

            if (json["ok"]?.Value<bool>() != true || json["result"] is not JArray results)
            {
                logger.LogWarning("Telegram getUpdates returned an error: {Response}", json.ToString());
                return false;
            }

            var handler = serviceProvider.GetRequiredService<TelegramBotHandler>();

            foreach (var result in results.OfType<JObject>())
            {
                _lastUpdateId = result["update_id"]?.Value<long>() ?? _lastUpdateId;
                await handler.ProcessUpdateAsync(botToken, result, ct);
            }

            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Error polling Telegram updates");
            return false;
        }
    }

    private async Task ProcessRecurringTransactionsAsync(CancellationToken ct)
    {
        using var scope = serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var now = clock.GetUtcNow().UtcDateTime;

        var recurring = await db.RecurringTransactions
            .Include(x => x.User)
            .Include(x => x.Category)
            .Where(x => x.IsActive && x.LastExecutedAtUtc < now)
            .ToListAsync(ct);

        var created = 0;

        foreach (var rt in recurring)
        {
            if (rt.EndsAfter.HasValue && rt.EndsAfter.Value <= now)
            {
                rt.IsActive = false;
                continue;
            }

            if (!RecurrenceSchedule.IsDue(rt.Pattern, rt.LastExecutedAtUtc, now))
                continue;

            var transaction = new Transaction
            {
                UserId = rt.UserId,
                CategoryId = rt.CategoryId,
                AmountMinor = rt.AmountMinor,
                Currency = rt.Currency,
                Type = rt.Type,
                Note = MessageText.For(rt.User.Language).AutoNote(rt.Note, rt.Type),
                OccurredAtUtc = now,
                CreatedAtUtc = now,
                WalletId = rt.WalletId,
                Source = TransactionSource.Recurring
            };

            db.Transactions.Add(transaction);

            // A wallet's rule records into the wallet, and its members hear about it like any entry.
            await WalletNotifications.QueueTransactionAsync(db, transaction, rt.Category?.Name, now, ct);

            rt.TimesExecuted++;
            rt.LastExecutedAtUtc = now;
            created++;
        }

        if (db.ChangeTracker.HasChanges())
            await db.SaveChangesAsync(ct);

        if (created > 0)
        {
            Telemetry.TransactionsCreated.Add(created, new KeyValuePair<string, object?>("source", "recurring"));
            logger.LogInformation("Created {Count} transactions from recurring rules", created);
        }
    }

    /// <summary>
    /// Queues the evening reminder, the Sunday report and budget alerts in the outbox;
    /// <see cref="OutboxDispatcher"/> delivers them. What was already queued is stored
    /// in the database (<see cref="NotificationLedger"/>), so this can run every few
    /// minutes and survive restarts without duplicates.
    /// </summary>
    private async Task QueueScheduledNotificationsAsync(CancellationToken ct)
    {
        using var scope = serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
        var ledger = new NotificationLedger(db);

        var now = clock.GetUtcNow().UtcDateTime;
        var today = now.Date;
        var tomorrow = today.AddDays(1);
        var todayKey = NotificationLedger.DateKey(today);
        var activeSince = now.AddDays(-7);
        var isReminderHour = now.Hour == DailyReminderHourUtc;
        var isReportDay = now.DayOfWeek == DayOfWeek.Sunday;

        if (isReminderHour)
        {
            // Users who recorded something during the last week.
            var activeUsers = await db.Users
                .AsNoTracking()
                .Where(u => u.Transactions.Any(t => t.CreatedAtUtc >= activeSince))
                .ToListAsync(ct);

            foreach (var user in activeUsers)
            {
                if (await ledger.WasSentAsync(user.Id, NotificationKind.DailyReminder, todayKey, ct))
                    continue;

                var spentMinor = await SumExpensesAsync(db, user, today, tomorrow, now, ct);
                var texts = MessageText.For(user.Language);
                var text = texts.DailyReminder(user.DisplayName ?? texts.FallbackName, spentMinor, user.DisplayCurrency);

                await ledger.EnqueueOnceAsync(user.Id, NotificationKind.DailyReminder, todayKey,
                    OutboxMessage.Create(user.Id, OutboxKind.DailyReminder, text, now), ct);
            }

            if (isReportDay)
            {
                var weekStart = tomorrow.AddDays(-7);

                foreach (var user in activeUsers)
                {
                    if (await ledger.WasSentAsync(user.Id, NotificationKind.WeeklyReport, todayKey, ct))
                        continue;

                    var week = await ConvertedTotals.LoadAsync(db,
                        db.Transactions.Where(t => t.UserId == user.Id &&
                                                   t.Type == TransactionType.Expense &&
                                                   t.OccurredAtUtc >= weekStart &&
                                                   t.OccurredAtUtc < tomorrow),
                        user.DisplayCurrency, now, ct);

                    var spentMinor = week.Sum(e => e.AmountMinor);
                    if (spentMinor <= 0)
                        continue;

                    var topCategories = ConvertedTotals.TopExpenseCategories(week, 5);

                    var texts = MessageText.For(user.Language);
                    var text = texts.WeeklyReport(
                        user.DisplayName ?? texts.FallbackName,
                        spentMinor,
                        user.DisplayCurrency,
                        topCategories.Select(x => (x.Name ?? texts.NoCategory, x.Total)).ToList());

                    await ledger.EnqueueOnceAsync(user.Id, NotificationKind.WeeklyReport, todayKey,
                        OutboxMessage.Create(user.Id, OutboxKind.WeeklyReport, text, now), ct);
                }
            }

            await QueueWalletDigestsAsync(db, ledger, today, tomorrow, now, ct);

            await ledger.PruneAsync(now, ct);
        }

        await QueueBudgetAlertsAsync(db, ledger, now, ct);

        if (isReminderHour)
            await QueueReserveRemindersAsync(db, now, ct);
    }

    /// <summary>
    /// A month before a reserve's payment is due, its owner (every member, for a wallet's)
    /// hears how much is set aside. Marked on the reserve in the same save as the messages,
    /// so each due date is announced once.
    /// </summary>
    public static async Task QueueReserveRemindersAsync(ExpensesDbContext db, DateTime now, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(now);
        var horizon = today.AddDays(ReservePlan.ReminderDays);

        var reserves = await db.Reserves
            .Include(r => r.User)
            .Include(r => r.Wallet)
            .Where(r => r.NextDueDate >= today && r.NextDueDate <= horizon &&
                        (r.RemindedForDate == null || r.RemindedForDate != r.NextDueDate))
            .ToListAsync(ct);

        foreach (var reserve in reserves)
        {
            var recipients = reserve.WalletId is { } walletId
                ? await db.WalletMembers.Where(m => m.WalletId == walletId)
                    .Select(m => new { m.UserId, m.User.Language }).ToListAsync(ct)
                : [new { reserve.UserId, reserve.User.Language }];

            var daysLeft = reserve.NextDueDate.DayNumber - today.DayNumber;
            foreach (var recipient in recipients)
            {
                var text = MessageText.For(recipient.Language).ReserveReminder(
                    reserve.Name, reserve.NextDueDate, daysLeft, reserve.SavedMinor, reserve.AmountMinor,
                    reserve.Currency, reserve.Wallet?.Name);
                db.OutboxMessages.Add(OutboxMessage.Create(recipient.UserId, OutboxKind.ReserveReminder, text, now));
            }

            reserve.RemindedForDate = reserve.NextDueDate;
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// For members who chose the evening digest: one message per wallet listing
    /// what the other members recorded into it today, if anything.
    /// </summary>
    public static async Task QueueWalletDigestsAsync(
        ExpensesDbContext db,
        NotificationLedger ledger,
        DateTime today,
        DateTime tomorrow,
        DateTime now,
        CancellationToken ct)
    {
        var readers = await db.WalletMembers
            .AsNoTracking()
            .Where(m => m.User.WalletAlerts == WalletAlertMode.Digest)
            .Select(m => new { m.UserId, m.WalletId, WalletName = m.Wallet.Name, m.User.Language, m.User.DisplayCurrency })
            .ToListAsync(ct);

        foreach (var reader in readers)
        {
            var key = NotificationLedger.WalletDigestKey(today, reader.WalletId);
            if (await ledger.WasSentAsync(reader.UserId, NotificationKind.WalletDigest, key, ct))
                continue;

            var othersToday = db.Transactions.Where(t => t.WalletId == reader.WalletId &&
                                                         t.UserId != reader.UserId &&
                                                         t.CreatedAtUtc >= today &&
                                                         t.CreatedAtUtc < tomorrow);

            var entries = await othersToday
                .AsNoTracking()
                .OrderBy(t => t.CreatedAtUtc)
                .Select(t => new
                {
                    t.UserId,
                    t.User.DisplayName,
                    t.Type,
                    t.AmountMinor,
                    t.Currency,
                    Category = t.Category != null ? t.Category.Name : null,
                    t.Note
                })
                .ToListAsync(ct);

            if (entries.Count == 0)
                continue;

            var expenses = await ConvertedTotals.LoadAsync(db,
                othersToday.Where(t => t.Type == TransactionType.Expense), reader.DisplayCurrency, now, ct);

            var texts = MessageText.For(reader.Language);
            var text = texts.WalletDigest(
                reader.WalletName,
                entries.Select(e => new MessageText.DigestEntry(
                    e.DisplayName ?? texts.MemberFallbackName(e.UserId), e.Type, e.AmountMinor, e.Currency, e.Category, e.Note)).ToList(),
                expenses.Sum(e => e.AmountMinor),
                reader.DisplayCurrency);

            await ledger.EnqueueOnceAsync(reader.UserId, NotificationKind.WalletDigest, key,
                OutboxMessage.Create(reader.UserId, OutboxKind.WalletDigest, text, now), ct);
        }
    }

    private static async Task QueueBudgetAlertsAsync(
        ExpensesDbContext db,
        NotificationLedger ledger,
        DateTime now,
        CancellationToken ct)
    {
        var activeBudgets = await db.Budgets
            .AsNoTracking()
            .Include(x => x.User)
            .Include(x => x.Category)
            .Where(x => x.IsActive && x.StartDateUtc <= now && x.EndDateUtc >= now)
            .ToListAsync(ct);

        foreach (var budget in activeBudgets)
        {
            var key = NotificationLedger.BudgetKey(budget.Id);

            // A personal budget alerts its owner; a wallet's alerts every member.
            var recipients = budget.WalletId is { } walletId
                ? await db.WalletMembers.Where(m => m.WalletId == walletId)
                    .Select(m => new { m.UserId, m.User.Language }).ToListAsync(ct)
                : [new { budget.UserId, budget.User.Language }];

            var pending = new List<(long UserId, string Language)>();
            foreach (var recipient in recipients)
            {
                if (!await ledger.WasSentAsync(recipient.UserId, NotificationKind.BudgetAlert, key, ct))
                    pending.Add((recipient.UserId, recipient.Language));
            }

            if (pending.Count == 0)
                continue;

            // Expenses in every currency count, converted at the rate of their day.
            var spent = await ConvertedTotals.LoadAsync(db,
                WalletBooks.CountedBy(db, budget.UserId, budget.WalletId)
                    .Where(t => t.Type == TransactionType.Expense &&
                                t.OccurredAtUtc >= budget.StartDateUtc &&
                                t.OccurredAtUtc <= budget.EndDateUtc &&
                                (!budget.CategoryId.HasValue || t.CategoryId == budget.CategoryId)),
                budget.Currency, now, ct);
            var spentMinor = spent.Sum(e => e.AmountMinor);

            if (budget.AmountMinor <= 0 || spentMinor < budget.AmountMinor * 0.9m)
                continue;

            foreach (var (userId, language) in pending)
            {
                var texts = MessageText.For(language);
                var text = texts.BudgetAlert(
                    budget.Category?.Name ?? texts.OverallBudget,
                    spentMinor,
                    budget.AmountMinor,
                    budget.Currency);

                await ledger.EnqueueOnceAsync(userId, NotificationKind.BudgetAlert, key,
                    OutboxMessage.Create(userId, OutboxKind.BudgetAlert, text, now), ct);
            }
        }
    }

    /// <summary>Expenses in every currency, converted into the user's display currency.</summary>
    private static async Task<long> SumExpensesAsync(
        ExpensesDbContext db,
        User user,
        DateTime fromUtc,
        DateTime toUtc,
        DateTime nowUtc,
        CancellationToken ct)
    {
        var entries = await ConvertedTotals.LoadAsync(db,
            db.Transactions.Where(t => t.UserId == user.Id &&
                                       t.Type == TransactionType.Expense &&
                                       t.OccurredAtUtc >= fromUtc &&
                                       t.OccurredAtUtc < toUtc),
            user.DisplayCurrency, nowUtc, ct);

        return entries.Sum(e => e.AmountMinor);
    }
}
