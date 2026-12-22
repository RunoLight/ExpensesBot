using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Data;

/// <summary>
/// Recording one payment of a recurring rule, on schedule (Worker) or early from the app:
/// the entry goes into the rule's book and account, the members of a wallet hear about it,
/// and the rule moves on to its next date, ending after its last payment. The caller saves.
/// The Worker and the app may record the same payment at the same moment: the rule's version and the
/// unique (rule, due date) index let only one of them through.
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
        // An archived or deleted account isn't recorded to any more, nor one the recorder can no longer use
        // (a wallet's card after leaving it, a former member's personal card).
        var accountId = rule.AccountId is { } id && await WalletBooks.VisibleAccounts(db, recordedBy).AnyAsync(a => a.Id == id && !a.IsArchived, ct)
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
            Source = source,
            RecurringTransactionId = rule.Id,
            DueDate = rule.NextRunDate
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
            transaction.PrincipalMinor = await LiabilityPayments.ApplyScheduledAsync(db, liabilityId, rule.AmountMinor, rule.Currency,
                DateOnly.FromDateTime(occurredAtUtc), nowUtc, ct);

            // The debt is repaid: nothing more to pay.
            if (db.Liabilities.Local.FirstOrDefault(l => l.Id == liabilityId) is { IsClosed: true })
                rule.IsActive = false;
        }

        return transaction;
    }

    /// <summary>
    /// Moves the rule past dates that already have an entry: after its schedule was edited it can
    /// come back to a day that is paid. The caller saves.
    /// </summary>
    public static async Task SkipRecordedAsync(ExpensesDbContext db, RecurringTransaction rule, CancellationToken ct)
    {
        while (await db.Transactions.AnyAsync(t => t.RecurringTransactionId == rule.Id && t.DueDate == rule.NextRunDate, ct))
            rule.NextRunDate = PaymentSchedule.After(rule.Pattern, rule.StartDate, rule.NextRunDate, rule.Interval);

        if (PaymentSchedule.HasEnded(rule))
            rule.IsActive = false;
    }

    /// <summary>
    /// Before a rule's entry is deleted: the payment counts as not made. The rule gets the payment back
    /// (and resumes if that was its last), a debt gets back what the payment paid down, and an entry paid
    /// early by hand puts the next date back where it was. A payment recorded on its day isn't recorded
    /// again — deleting it says it didn't happen. The caller saves.
    /// </summary>
    public static async Task UndoAsync(ExpensesDbContext db, long transactionId, CancellationToken ct)
    {
        var entry = await db.Transactions.AsNoTracking()
            .Where(t => t.Id == transactionId)
            .Select(t => new { t.RecurringTransactionId, t.PrincipalMinor, t.Source, t.OccurredAtUtc })
            .FirstOrDefaultAsync(ct);
        if (entry?.RecurringTransactionId is not { } ruleId)
            return;

        var rule = await db.RecurringTransactions.FirstOrDefaultAsync(r => r.Id == ruleId, ct);
        if (rule is null)
            return;

        rule.TimesExecuted = Math.Max(0, rule.TimesExecuted - 1);

        if (entry.Source == TransactionSource.App)
        {
            var index = PaymentSchedule.IndexOf(rule.Pattern, rule.StartDate, rule.NextRunDate, rule.Interval);
            if (index > 0)
                rule.NextRunDate = PaymentSchedule.Occurrence(rule.Pattern, rule.StartDate, index - 1, rule.Interval);
        }

        if (rule.LiabilityId is { } liabilityId &&
            await db.Liabilities.FirstOrDefaultAsync(l => l.Id == liabilityId, ct) is { } debt &&
            entry.PrincipalMinor is > 0 and var principal)
        {
            debt.BalanceMinor += principal;
            debt.IsClosed = false;
        }

        if (!PaymentSchedule.HasEnded(rule) && (rule.MaxOccurrences is not { } max || rule.TimesExecuted < max) &&
            (rule.LiabilityId is null || await db.Liabilities.AnyAsync(l => l.Id == rule.LiabilityId && !l.IsClosed, ct) ||
             db.Liabilities.Local.Any(l => l.Id == rule.LiabilityId && !l.IsClosed)))
            rule.IsActive = true;
    }

    /// <summary>A payment day in the past is recorded at noon UTC, safely inside that day everywhere; today's at the current time.</summary>
    public static DateTime OccurredAt(DateOnly date, DateTime nowUtc) =>
        date >= DateOnly.FromDateTime(nowUtc)
            ? nowUtc
            : date.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc);
}
