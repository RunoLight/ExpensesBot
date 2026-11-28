using System.Globalization;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Worker;

/// <summary>
/// Keeps securities held by ticker at the Moscow Exchange's price: once an hour every ticker someone
/// holds is asked for again and today's valuation of each holding follows it. A few days before a
/// dividend's or coupon's record date the holders hear how much to expect.
/// </summary>
public sealed class SecurityQuoteService(
    ILogger<SecurityQuoteService> logger,
    IHttpClientFactory httpClientFactory,
    IServiceProvider serviceProvider,
    TimeProvider clock)
{
    private static readonly TimeSpan RefreshInterval = Holdings.QuoteMaxAge;

    /// <summary>How long before the record date the reminder comes: time to buy more, or not to sell.</summary>
    public const int PayoutReminderDays = 7;

    private DateTime _lastRunUtc = DateTime.MinValue;

    public async Task UpdateAsync(bool notify, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (now - _lastRunUtc < RefreshInterval)
            return;
        _lastRunUtc = now;

        try
        {
            using var scope = serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
            using var http = httpClientFactory.CreateClient(MoexIss.HttpClientName);

            var revalued = await RefreshAsync(db, http, now, ct);
            if (revalued > 0)
                logger.LogInformation("Revalued {Count} holdings at the exchange's price", revalued);

            if (notify)
                await QueuePayoutRemindersAsync(db, new NotificationLedger(db), now, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "Updating security prices failed");
        }
    }

    /// <summary>Every held ticker's quote, and today's value of every holding. Returns the holdings revalued.</summary>
    public static async Task<int> RefreshAsync(ExpensesDbContext db, HttpClient http, DateTime now, CancellationToken ct)
    {
        var tickers = await db.Assets
            .Where(a => a.Ticker != null && !a.IsArchived && a.Quantity > 0)
            .Select(a => a.Ticker!)
            .Distinct()
            .ToListAsync(ct);

        var today = DateOnly.FromDateTime(now);
        var revalued = 0;
        foreach (var ticker in tickers)
        {
            var quote = await Holdings.QuoteAsync(db, http, ticker, now, ct);
            if (quote is null)
                continue;

            revalued += await Holdings.RevalueAsync(db, quote, today, ct);
            await db.SaveChangesAsync(ct);
        }

        return revalued;
    }

    /// <summary>
    /// A week before the record date: "SBER pays 34.84 per share, about 3 484 for yours". Once per
    /// holding and date; for a wallet's holding, every member hears it.
    /// </summary>
    public static async Task<int> QueuePayoutRemindersAsync(ExpensesDbContext db, NotificationLedger ledger, DateTime now, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(now);
        var horizon = today.AddDays(PayoutReminderDays);

        var holdings = await (
                from asset in db.Assets
                join quote in db.SecurityQuotes on asset.Ticker equals quote.Ticker
                where !asset.IsArchived && asset.Quantity > 0 && asset.Currency == quote.Currency &&
                      quote.NextPayoutDate != null && quote.NextPayoutDate >= today && quote.NextPayoutDate <= horizon &&
                      quote.NextPayout != null
                select new { asset.Id, asset.UserId, asset.WalletId, asset.Name, asset.Quantity, asset.Currency, quote.Ticker, quote.Market, quote.NextPayoutDate, quote.NextPayout })
            .ToListAsync(ct);

        var queued = 0;
        foreach (var holding in holdings)
        {
            var recipients = holding.WalletId is { } walletId
                ? await db.WalletMembers.Where(m => m.WalletId == walletId).Select(m => new { m.UserId, m.User.Language }).ToListAsync(ct)
                : await db.Users.Where(u => u.Id == holding.UserId).Select(u => new { UserId = u.Id, u.Language }).ToListAsync(ct);

            var date = holding.NextPayoutDate!.Value;
            var perUnit = holding.NextPayout!.Value;
            var key = string.Create(CultureInfo.InvariantCulture, $"{holding.Id}:{date:yyyy-MM-dd}");
            foreach (var recipient in recipients)
            {
                var texts = MessageText.For(recipient.Language);
                var text = texts.PayoutComing(holding.Name, holding.Ticker, holding.Market == "bonds", date,
                    perUnit, Holdings.ValueMinor(holding.Quantity, perUnit), holding.Currency);

                if (await ledger.EnqueueOnceAsync(recipient.UserId, NotificationKind.PayoutReminder, key,
                        OutboxMessage.Create(recipient.UserId, OutboxKind.PayoutReminder, text, now), ct))
                    queued++;
            }
        }

        return queued;
    }
}
