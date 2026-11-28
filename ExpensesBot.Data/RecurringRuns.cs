using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Data;

/// <summary>
/// Recording one payment of a recurring rule, on schedule (Worker) or early from the app:
/// the entry goes into the rule's book and account, the members of a wallet hear about it,
/// and the rule moves on to its next date, ending after its last payment. The caller saves.
/// </summary>
public static class RecurringRuns
{
    /// <summary>At most this many missed payments are caught up in one pass (a Worker that was down for months).</summary>
    public const int MaxCatchUp = 24;

    /// <param name="rule">With <see cref="RecurringTransaction.Category"/> loaded.</param>
    /// <param name="occurredAtUtc">When the entry happened: the payment's day, or now when paid early.</param>
    /// <param name="language">The auto note's language: the recording user's.</param>
    /// <param name="recordedBy">Who records it: the rule's creator on schedule, the user who tapped "pay now".</param>
    public static async Task<Transaction> RecordAsync(
        ExpensesDbContext db,
        RecurringTransaction rule,
        DateTime occurredAtUtc,
        long recordedBy,
        string language,
        TransactionSource source,
        DateTime nowUtc,
        CancellationToken ct)
    {
        // An archived or deleted account isn't recorded to any more.
        var accountId = rule.AccountId is { } id && await db.Accounts.AnyAsync(a => a.Id == id && !a.IsArchived, ct)
            ? rule.AccountId
            : null;

        var transaction = new Transaction
        {
            UserId = recordedBy,
            CategoryId = rule.CategoryId,
            AmountMinor = rule.AmountMinor,
            Currency = rule.Currency,
            Type = rule.Type,
            Note = MessageText.For(language).AutoNote(rule.Note, rule.Type),
            OccurredAtUtc = occurredAtUtc,
            CreatedAtUtc = nowUtc,
            WalletId = rule.WalletId,
            AccountId = accountId,
            Source = source
        };

        db.Transactions.Add(transaction);

        // A wallet's rule records into the wallet, and its members hear about it like any entry.
        await WalletNotifications.QueueTransactionAsync(db, transaction, rule.Category?.Name, nowUtc, ct);

        rule.TimesExecuted++;
        rule.LastExecutedAtUtc = nowUtc;
        rule.NextRunDate = PaymentSchedule.After(rule.Pattern, rule.StartDate, rule.NextRunDate, rule.Interval);

        if (PaymentSchedule.HasEnded(rule) || (rule.MaxOccurrences is { } max && rule.TimesExecuted >= max))
            rule.IsActive = false;

        if (rule.LiabilityId is { } liabilityId)
        {
            await LiabilityPayments.ApplyScheduledAsync(db, liabilityId, rule.AmountMinor, rule.Currency,
                DateOnly.FromDateTime(occurredAtUtc), nowUtc, ct);

            // The debt is repaid: nothing more to pay.
            if (db.Liabilities.Local.FirstOrDefault(l => l.Id == liabilityId) is { IsClosed: true })
                rule.IsActive = false;
        }

        return transaction;
    }

    /// <summary>A payment day in the past is recorded at noon UTC, safely inside that day everywhere; today's at the current time.</summary>
    public static DateTime OccurredAt(DateOnly date, DateTime nowUtc) =>
        date >= DateOnly.FromDateTime(nowUtc)
            ? nowUtc
            : date.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc);
}
