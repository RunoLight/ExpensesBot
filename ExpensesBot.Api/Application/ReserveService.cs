using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Reserves;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Api.Application;

/// <summary>
/// Reserves for expenses that come once in a while (sinking funds): how much to set
/// aside each month, what is set aside already, and paying out of the reserve when
/// the payment comes, which records the expense and moves the due date on.
/// </summary>
public sealed class ReserveService(ExpensesDbContext db, TimeProvider clock)
{
    public const string KindPayment = "payment";
    public const string KindReplacement = "replacement";

    public async Task<ReservesResponse> GetAllAsync(long userId, CancellationToken ct)
    {
        var reserves = await Query(userId).ToListAsync(ct);
        var display = await DisplayAsync(userId, ct);
        var items = reserves.Select(r => ToResponse(r, display)).ToList();

        return new ReservesResponse(items, items.Sum(r => r.MonthlyNowInDisplay), display.Currency);
    }

    public async Task<Result<ReserveResponse>> CreateAsync(long userId, CreateReserveRequest request, CancellationToken ct)
    {
        if (Validate(request.Name, request.Kind, request.AmountMinor, request.IntervalMonths, request.SavedMinor,
                out var name, out var kind) is { } error)
            return error;

        if (Rules.ValidateCurrency(request.Currency, out var currency) is { } currencyError)
            return currencyError;

        if (!await WalletBooks.CanUseAsync(db, userId, request.WalletId, ct))
            return Error.NotFound();

        var reserve = new Reserve
        {
            UserId = userId,
            WalletId = request.WalletId,
            Name = name,
            Kind = kind,
            AmountMinor = request.AmountMinor,
            Currency = currency,
            IntervalMonths = request.IntervalMonths,
            NextDueDate = request.NextDueDate,
            SavedMinor = request.SavedMinor,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime
        };

        if (await ApplyLinksAsync(userId, reserve, request.CategoryId, request.AccountId, createCategory: true, ct) is { } linkError)
            return linkError;

        db.Reserves.Add(reserve);
        await db.SaveChangesAsync(ct);

        return await GetOneAsync(userId, reserve.Id, ct);
    }

    public async Task<Result<ReserveResponse>> UpdateAsync(long userId, long id, UpdateReserveRequest request, CancellationToken ct)
    {
        var reserve = await WalletBooks.VisibleReserves(db, userId).FirstOrDefaultAsync(r => r.Id == id, ct);
        if (reserve is null)
            return Error.NotFound();

        if (Validate(request.Name, request.Kind, request.AmountMinor, request.IntervalMonths, request.SavedMinor,
                out var name, out var kind) is { } error)
            return error;

        if (await ApplyLinksAsync(userId, reserve, request.CategoryId, request.AccountId, createCategory: false, ct) is { } linkError)
            return linkError;

        // A new due date is a new payment to remind about.
        if (reserve.NextDueDate != request.NextDueDate)
            reserve.RemindedForDate = null;

        reserve.Name = name;
        reserve.Kind = kind;
        reserve.AmountMinor = request.AmountMinor;
        reserve.IntervalMonths = request.IntervalMonths;
        reserve.NextDueDate = request.NextDueDate;
        reserve.SavedMinor = request.SavedMinor;

        await db.SaveChangesAsync(ct);

        return await GetOneAsync(userId, id, ct);
    }

    public async Task<Result> DeleteAsync(long userId, long id, CancellationToken ct)
    {
        var deleted = await WalletBooks.VisibleReserves(db, userId)
            .Where(r => r.Id == id)
            .ExecuteDeleteAsync(ct);

        return deleted == 0 ? Error.NotFound() : Result.Success();
    }

    /// <summary>
    /// Adds to (or takes from) what is set aside. With a savings account and a source
    /// account the money also moves there, as a transfer at today's rate.
    /// </summary>
    public async Task<Result<ReserveResponse>> SetAsideAsync(long userId, long id, SetAsideRequest request, CancellationToken ct)
    {
        var saved = await ConcurrentWrites.RetryAsync(db, () => ApplySetAsideAsync(userId, id, request, ct));
        return saved.IsSuccess ? await GetOneAsync(userId, id, ct) : saved.Error!;
    }

    private async Task<Result> ApplySetAsideAsync(long userId, long id, SetAsideRequest request, CancellationToken ct)
    {
        var reserve = await WalletBooks.VisibleReserves(db, userId).FirstOrDefaultAsync(r => r.Id == id, ct);
        if (reserve is null)
            return Error.NotFound();

        if (request.AmountMinor == 0 || Math.Abs(request.AmountMinor) > Rules.MaxAmountMinor)
            return Error.Validation(t => t.AmountInvalid);

        if (request.FromAccountId is { } fromId && request.AmountMinor > 0)
        {
            if (reserve.AccountId is not { } toId || fromId == toId)
                return Error.Validation(t => t.AccountUnavailable);

            var accounts = await WalletBooks.VisibleAccounts(db, userId)
                .AsNoTracking()
                .Where(a => (a.Id == fromId || a.Id == toId) && !a.IsArchived)
                .ToDictionaryAsync(a => a.Id, ct);

            if (!accounts.TryGetValue(fromId, out var from) || !accounts.TryGetValue(toId, out var to))
                return Error.Validation(t => t.AccountUnavailable);

            var now = clock.GetUtcNow().UtcDateTime;
            var rates = await RateHistory.LoadForAsync(db, [now], now, ct);

            db.Transfers.Add(new Transfer
            {
                UserId = userId,
                FromAccountId = from.Id,
                ToAccountId = to.Id,
                FromAmountMinor = rates.ConvertOrZero(request.AmountMinor, reserve.Currency, from.Currency, now),
                ToAmountMinor = rates.ConvertOrZero(request.AmountMinor, reserve.Currency, to.Currency, now),
                Note = (await db.TextForAsync(userId, ct)).ReserveSetAsideNote(reserve.Name),
                OccurredAtUtc = now,
                CreatedAtUtc = now
            });
        }

        reserve.SavedMinor = Math.Max(0, reserve.SavedMinor + request.AmountMinor);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    /// <summary>
    /// The payment came: records it as an expense in the reserve's category, takes it
    /// out of what was set aside and moves the due date one interval on. Two at once: the second
    /// gets 409 rather than paying the next one.
    /// </summary>
    public async Task<Result<PayReserveResponse>> PayAsync(long userId, long id, PayReserveRequest request, CancellationToken ct)
    {
        var reserve = await WalletBooks.VisibleReserves(db, userId)
            .Include(r => r.Category)
            .FirstOrDefaultAsync(r => r.Id == id, ct);
        if (reserve is null)
            return Error.NotFound();

        var amount = request.AmountMinor ?? reserve.AmountMinor;
        if (Rules.ValidateAmount(amount) is { } amountError)
            return amountError;

        var accountId = request.AccountId ?? reserve.AccountId;
        if (accountId is { } paidFrom &&
            !await WalletBooks.VisibleAccounts(db, userId).AnyAsync(a => a.Id == paidFrom && !a.IsArchived, ct))
            return Error.Validation(t => t.AccountUnavailable);

        var now = clock.GetUtcNow().UtcDateTime;
        var transaction = new Transaction
        {
            UserId = userId,
            WalletId = reserve.WalletId,
            CategoryId = reserve.CategoryId,
            Category = reserve.Category,
            AccountId = accountId,
            AmountMinor = amount,
            Currency = reserve.Currency,
            Type = TransactionType.Expense,
            Note = reserve.Name,
            OccurredAtUtc = now,
            CreatedAtUtc = now,
            Source = TransactionSource.App
        };

        db.Transactions.Add(transaction);
        await WalletNotifications.QueueTransactionAsync(db, transaction, reserve.Category?.Name, now, ct);

        reserve.SavedMinor = Math.Max(0, reserve.SavedMinor - amount);
        reserve.NextDueDate = ReservePlan.NextAfter(reserve.NextDueDate, reserve.IntervalMonths);
        reserve.RemindedForDate = null;

        await db.SaveChangesAsync(ct);

        var response = await GetOneAsync(userId, id, ct);
        return new PayReserveResponse(transaction.Id, response.Value!);
    }

    private IQueryable<ReserveRow> Query(long userId, long? id = null) =>
        WalletBooks.VisibleReserves(db, userId)
            .AsNoTracking()
            .Where(r => id == null || r.Id == id)
            .OrderBy(r => r.NextDueDate)
            .ThenBy(r => r.Name)
            .Select(r => new ReserveRow(
                r.Id, r.Name, r.Kind, r.AmountMinor, r.Currency, r.IntervalMonths, r.NextDueDate, r.SavedMinor,
                r.CategoryId,
                r.Category != null ? r.Category.Name : null,
                r.Category != null ? r.Category.Icon : null,
                r.AccountId,
                r.Account != null ? r.Account.Name : null,
                r.WalletId));

    private async Task<Result<ReserveResponse>> GetOneAsync(long userId, long id, CancellationToken ct)
    {
        var row = await Query(userId, id).FirstAsync(ct);
        return ToResponse(row, await DisplayAsync(userId, ct));
    }

    /// <summary>The user's display currency and today's rates, for this month's set-asides in one currency.</summary>
    private async Task<Display> DisplayAsync(long userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var currency = await db.Users.Where(u => u.Id == userId).Select(u => u.DisplayCurrency).FirstAsync(ct);
        return new Display(currency, await RateHistory.LoadForAsync(db, [now], now, ct), now);
    }

    private sealed record Display(string Currency, RateHistory Rates, DateTime NowUtc)
    {
        public DateOnly Today => DateOnly.FromDateTime(NowUtc);

        public long Convert(long amountMinor, string currency) => Rates.ConvertOrZero(amountMinor, currency, Currency, NowUtc);
    }

    private static ReserveResponse ToResponse(ReserveRow r, Display display)
    {
        var plan = ReservePlan.For(r.AmountMinor, r.SavedMinor, r.IntervalMonths, r.NextDueDate, display.Today);
        var status = plan.IsFunded(r.SavedMinor, r.AmountMinor) ? "funded"
            : plan.DaysLeft <= ReservePlan.ReminderDays ? "due"
            : plan.IsBehind(r.SavedMinor) ? "behind"
            : "on-track";

        return new ReserveResponse(
            r.Id, r.Name, r.Kind == ReserveKind.Replacement ? KindReplacement : KindPayment,
            r.AmountMinor, r.Currency, r.IntervalMonths, r.NextDueDate, r.SavedMinor,
            plan.MonthlyEven, plan.MonthlyNow, plan.MonthsLeft, plan.DaysLeft, status,
            r.CategoryId, r.CategoryName, r.CategoryIcon, r.AccountId, r.AccountName, r.WalletId,
            display.Convert(plan.MonthlyNow, r.Currency));
    }

    private static Error? Validate(string? nameInput, string? kindInput, long amountMinor, int intervalMonths, long savedMinor,
        out string name, out ReserveKind kind)
    {
        name = nameInput?.Trim() ?? "";
        kind = kindInput == KindReplacement ? ReserveKind.Replacement : ReserveKind.Payment;

        if (name.Length is 0 or > Reserve.MaxNameLength)
            return Error.Validation(t => t.NameLength(Reserve.MaxNameLength));

        if (kindInput is not (null or KindPayment or KindReplacement))
            return Error.Validation(t => t.ReserveKindUnknown);

        if (Rules.ValidateAmount(amountMinor) is { } amountError)
            return amountError;

        if (intervalMonths is < 1 or > Reserve.MaxIntervalMonths)
            return Error.Validation(t => t.ReserveIntervalInvalid(Reserve.MaxIntervalMonths));

        if (savedMinor < 0 || savedMinor > Rules.MaxAmountMinor)
            return Error.Validation(t => t.AmountInvalid);

        return null;
    }

    /// <summary>The category and savings account must be in the reserve's own book.</summary>
    private async Task<Error?> ApplyLinksAsync(long userId, Reserve reserve, long? categoryId, long? accountId, bool createCategory, CancellationToken ct)
    {
        if (categoryId is { } catId)
        {
            var category = await WalletBooks.CategoriesOf(db, userId, reserve.WalletId)
                .FirstOrDefaultAsync(c => c.Id == catId && !c.IsArchived, ct);
            if (category is null)
                return Error.Validation(t => t.CategoryNotFound);
            reserve.Category = category;
        }
        else if (createCategory)
        {
            reserve.Category = new Category { UserId = userId, WalletId = reserve.WalletId, Name = reserve.Name, Icon = "🗓️" };
            db.Categories.Add(reserve.Category);
        }
        else
        {
            reserve.CategoryId = null;
            reserve.Category = null;
        }

        if (accountId is { } accId)
        {
            var usable = await WalletBooks.VisibleAccounts(db, userId)
                .AnyAsync(a => a.Id == accId && !a.IsArchived && a.WalletId == reserve.WalletId, ct);
            if (!usable)
                return Error.Validation(t => t.AccountUnavailable);
        }

        reserve.AccountId = accountId;
        return null;
    }

    private sealed record ReserveRow(
        long Id, string Name, ReserveKind Kind, long AmountMinor, string Currency, int IntervalMonths, DateOnly NextDueDate,
        long SavedMinor, long? CategoryId, string? CategoryName, string? CategoryIcon, long? AccountId, string? AccountName,
        long? WalletId);
}
