using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.RecurringTransactions;
using ExpensesBot.Api.Contracts.Transactions;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;
using ContractTransactionType = ExpensesBot.Api.Contracts.Transactions.TransactionType;
using TransactionType = ExpensesBot.Data.Entities.TransactionType;

namespace ExpensesBot.Api.Application;

/// <summary>
/// Personal rules and those of the user's wallets: a wallet's rule records into
/// the wallet, and any member may change, run or delete it.
/// </summary>
public sealed class RecurringTransactionService(ExpensesDbContext db, TimeProvider clock)
{
    public async Task<List<RecurringTransactionResponse>> GetAllAsync(long userId, CancellationToken ct)
    {
        var rules = await WalletBooks.VisibleRecurring(db, userId)
            .AsNoTracking()
            .Include(x => x.Category)
            .ToListAsync(ct);

        return rules
            .OrderByDescending(x => x.IsActive)
            .ThenBy(x => x.NextRunDate)
            .ThenByDescending(x => x.CreatedAtUtc)
            .Select(x => ToResponse(x, x.Category?.Name))
            .ToList();
    }

    public async Task<Result<RecurringTransactionResponse>> CreateAsync(
        long userId,
        CreateRecurringTransactionRequest request,
        CancellationToken ct)
    {
        if (Rules.ValidateAmount(request.AmountMinor) is { } amountError)
            return amountError;

        if (Rules.ValidateCurrency(request.Currency, out var currency) is { } currencyError)
            return currencyError;

        if (!Enum.IsDefined(request.Type))
            return Error.Validation(t => t.UnknownTransactionType);

        if (!TryParsePattern(request.Pattern, out var pattern))
            return Error.Validation(t => t.UnknownPattern);

        if (Rules.ValidateNote(request.Note, out var note) is { } noteError)
            return noteError;

        if (!await WalletBooks.CanUseAsync(db, userId, request.WalletId, ct))
            return Error.NotFound();

        var category = await FindCategoryAsync(userId, request.WalletId, request.CategoryId, ct);
        if (request.CategoryId.HasValue && category is null)
            return Error.Validation(t => t.CategoryNotFound);

        var today = Today;

        // Without a date the first payment comes one period from now, as before dates could be picked.
        if (request.Interval is < 1 or > PaymentSchedule.MaxInterval)
            return Error.Validation(t => t.RecurringIntervalInvalid(PaymentSchedule.MaxInterval));

        var every = request.Interval;
        var start = request.StartDate ?? PaymentSchedule.Occurrence(pattern, today, 1, every);

        if (ValidateEnd(start, request.MaxOccurrences, request.EndDate) is { } endError)
            return endError;

        if (await ValidateAccountAsync(userId, request.AccountId, ct) is { } accountError)
            return accountError;

        var recurring = new RecurringTransaction
        {
            UserId = userId,
            WalletId = request.WalletId,
            CategoryId = category?.Id,
            AmountMinor = request.AmountMinor,
            Currency = currency,
            Note = note,
            Pattern = pattern,
            Type = (TransactionType)request.Type,
            StartDate = start,
            // A first date in the past isn't recorded backwards: the schedule starts from today.
            Interval = every,
            NextRunDate = PaymentSchedule.FirstOnOrAfter(pattern, start, today, every),
            MaxOccurrences = request.MaxOccurrences,
            EndDate = request.EndDate,
            AccountId = request.AccountId,
            LastExecutedAtUtc = DateTime.MinValue,
            IsActive = true
        };

        // Payments before today count as made, so "30 payments" started a year ago has 18 left.
        recurring.TimesExecuted = PaymentSchedule.IndexOf(pattern, start, recurring.NextRunDate, every);
        if (PaymentSchedule.HasEnded(recurring))
            recurring.IsActive = false;

        db.RecurringTransactions.Add(recurring);
        await db.SaveChangesAsync(ct);

        return ToResponse(recurring, category?.Name);
    }

    /// <summary>Partial update: amount/currency only when AmountMinor &gt; 0; note, schedule and type only when provided.</summary>
    public async Task<Result<RecurringTransactionResponse>> UpdateAsync(
        long userId,
        long id,
        UpdateRecurringTransactionRequest request,
        CancellationToken ct)
    {
        var recurring = await WalletBooks.VisibleRecurring(db, userId)
            .Include(x => x.Category)
            .FirstOrDefaultAsync(x => x.Id == id, ct);

        if (recurring is null)
            return Error.NotFound();

        var pattern = recurring.Pattern;
        if (request.Pattern is not null && !TryParsePattern(request.Pattern, out pattern))
            return Error.Validation(t => t.UnknownPattern);

        if (request.Type is { } type)
        {
            if (!Enum.IsDefined(type))
                return Error.Validation(t => t.UnknownTransactionType);

            recurring.Type = (TransactionType)type;
        }

        if (request.AmountMinor > 0)
        {
            if (Rules.ValidateAmount(request.AmountMinor) is { } amountError)
                return amountError;

            if (Rules.ValidateCurrency(request.Currency, out var currency) is { } currencyError)
                return currencyError;

            recurring.AmountMinor = request.AmountMinor;
            recurring.Currency = currency;
        }

        if (request.CategoryId.HasValue)
        {
            var category = await FindCategoryAsync(recurring.UserId, recurring.WalletId, request.CategoryId, ct);
            if (category is null)
                return Error.Validation(t => t.CategoryNotFound);

            recurring.CategoryId = category.Id;
            recurring.Category = category;
        }

        if (request.Note is not null)
        {
            if (Rules.ValidateNote(request.Note, out var note) is { } noteError)
                return noteError;

            recurring.Note = note;
        }

        var (maxOccurrences, endDate) = request.End switch
        {
            null => (recurring.MaxOccurrences, recurring.EndDate),
            "count" => (request.MaxOccurrences, (DateOnly?)null),
            "date" => ((int?)null, request.EndDate),
            _ => ((int?)null, (DateOnly?)null)
        };

        var every = request.Interval ?? recurring.Interval;
        if (every is < 1 or > PaymentSchedule.MaxInterval)
            return Error.Validation(t => t.RecurringIntervalInvalid(PaymentSchedule.MaxInterval));

        var start = request.StartDate ?? recurring.StartDate;
        if (ValidateEnd(start, maxOccurrences, endDate) is { } endError)
            return endError;

        if (request.AccountId is { } accountId)
        {
            if (accountId != 0 && await ValidateAccountAsync(userId, accountId, ct) is { } accountError)
                return accountError;

            recurring.AccountId = accountId == 0 ? null : accountId;
        }

        // A new day or frequency: the next payment is the first one of the new schedule that is still ahead.
        if (start != recurring.StartDate || pattern != recurring.Pattern || every != recurring.Interval)
        {
            var lastRun = recurring.LastExecutedAtUtc > DateTime.MinValue
                ? DateOnly.FromDateTime(recurring.LastExecutedAtUtc).AddDays(1)
                : DateOnly.MinValue;
            var from = Today > lastRun ? Today : lastRun;
            recurring.StartDate = start;
            recurring.Pattern = pattern;
            recurring.Interval = every;
            recurring.NextRunDate = PaymentSchedule.FirstOnOrAfter(pattern, start, from, every);
        }

        recurring.MaxOccurrences = maxOccurrences;
        recurring.EndDate = endDate;

        // Resuming a rule that has payments left, or one whose end was moved on.
        recurring.IsActive = request.IsActive &&
                             !PaymentSchedule.HasEnded(recurring) &&
                             (recurring.MaxOccurrences is not { } max || recurring.TimesExecuted < max);
        await db.SaveChangesAsync(ct);

        return ToResponse(recurring, recurring.Category?.Name);
    }

    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    private static Error? ValidateEnd(DateOnly start, int? maxOccurrences, DateOnly? endDate)
    {
        if (start == default)
            return Error.Validation(t => t.RecurringStartInvalid);

        if (maxOccurrences is { } count && count is < 1 or > PaymentSchedule.MaxOccurrences)
            return Error.Validation(t => t.RecurringCountInvalid(PaymentSchedule.MaxOccurrences));

        return endDate is { } end && end < start ? Error.Validation(t => t.RecurringEndBeforeStart) : null;
    }

    private async Task<Error?> ValidateAccountAsync(long userId, long? accountId, CancellationToken ct) =>
        accountId is { } id && !await WalletBooks.VisibleAccounts(db, userId).AnyAsync(a => a.Id == id && !a.IsArchived, ct)
            ? Error.Validation(t => t.AccountUnavailable)
            : null;

    private static bool TryParsePattern(string? value, out RecurrencePattern pattern) =>
        Enum.TryParse(value, ignoreCase: true, out pattern) &&
        Enum.IsDefined(pattern) &&
        pattern != RecurrencePattern.None;

    public async Task<Result> DeleteAsync(long userId, long id, CancellationToken ct)
    {
        var deleted = await WalletBooks.VisibleRecurring(db, userId)
            .Where(x => x.Id == id)
            .ExecuteDeleteAsync(ct);

        return deleted == 0 ? Error.NotFound() : Result.Success();
    }

    /// <summary>
    /// Pays the next payment now, ahead of its date: it is recorded today and the rule moves on
    /// to the payment after it (a loan paid on the 10th instead of the 15th isn't paid twice).
    /// </summary>
    public async Task<Result<TransactionResponse>> ExecuteNowAsync(long userId, long id, CancellationToken ct)
    {
        var recurring = await WalletBooks.VisibleRecurring(db, userId)
            .Include(x => x.Category)
            .FirstOrDefaultAsync(x => x.Id == id, ct);

        if (recurring is null)
            return Error.NotFound();

        if (!recurring.IsActive)
            return Error.Conflict(t => t.RecurringInactive);

        var now = clock.GetUtcNow().UtcDateTime;

        await RecurringRuns.SkipRecordedAsync(db, recurring, ct);
        if (!recurring.IsActive)
        {
            await db.SaveChangesAsync(ct);
            return Error.Conflict(t => t.RecurringEnded);
        }

        // Run by hand from the app: the user did it, unlike the scheduled runs.
        var language = await db.Users.Where(u => u.Id == userId).Select(u => u.Language).FirstAsync(ct);
        var dueDate = recurring.NextRunDate;
        var transaction = await RecurringRuns.RecordAsync(db, recurring, now, userId, language, TransactionSource.App, now, ct);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            // The Worker or another member got there first. Trying again would pay the payment after it,
            // which nobody asked for: the user looks at the list again and decides.
            db.ChangeTracker.Clear();
            if (ex is DbUpdateConcurrencyException ||
                await db.Transactions.AnyAsync(t => t.RecurringTransactionId == id && t.DueDate == dueDate, ct))
                return Error.Conflict(t => t.ChangedMeanwhile);

            throw;
        }

        return new TransactionResponse(
            transaction.Id,
            transaction.AmountMinor,
            transaction.Currency,
            transaction.CategoryId,
            recurring.Category?.Name,
            transaction.OccurredAtUtc,
            transaction.CreatedAtUtc,
            transaction.Note,
            (ContractTransactionType)transaction.Type,
            [],
            transaction.WalletId,
            AuthorId: transaction.UserId,
            AccountId: transaction.AccountId);
    }

    /// <summary>An active category of the rule's book.</summary>
    private async Task<Category?> FindCategoryAsync(long userId, long? walletId, long? categoryId, CancellationToken ct) =>
        categoryId is null
            ? null
            : await WalletBooks.CategoriesOf(db, userId, walletId).FirstOrDefaultAsync(
                x => x.Id == categoryId.Value && !x.IsArchived, ct);

    private static RecurringTransactionResponse ToResponse(RecurringTransaction r, string? categoryName) =>
        new(
            r.Id,
            r.AmountMinor,
            r.Currency,
            r.CategoryId,
            categoryName,
            r.Note,
            r.Pattern.ToString(),
            r.StartDate,
            r.NextRunDate,
            r.MaxOccurrences,
            r.EndDate,
            PaymentSchedule.LastDate(r.Pattern, r.StartDate, r.MaxOccurrences, r.EndDate, r.Interval),
            r.IsActive ? RemainingOf(r) : 0,
            r.TimesExecuted,
            r.LastExecutedAtUtc,
            r.IsActive,
            r.CreatedAtUtc,
            (ContractTransactionType)r.Type,
            r.WalletId,
            r.AccountId,
            r.LiabilityId,
            r.Interval);

    /// <summary>Payments left: by the schedule's last date, and never more than the count allows.</summary>
    private static int? RemainingOf(RecurringTransaction r)
    {
        var bySchedule = PaymentSchedule.Remaining(r.Pattern, r.StartDate, r.NextRunDate, r.MaxOccurrences, r.EndDate, r.Interval);
        return r.MaxOccurrences is { } max && bySchedule is { } left ? Math.Min(left, Math.Max(0, max - r.TimesExecuted)) : bySchedule;
    }
}
