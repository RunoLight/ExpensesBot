using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Goals;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Api.Application;

/// <summary>
/// Savings goals. A goal is funded by income transactions in its own category
/// (created automatically with the goal), so ordinary income such as salary
/// does not count towards it.
/// </summary>
public sealed class GoalService(ExpensesDbContext db, TimeProvider clock)
{
    private const int MaxNameLength = 80;

    public async Task<List<GoalResponse>> GetAllAsync(long userId, CancellationToken ct)
    {
        var goals = await WalletBooks.VisibleGoals(db, userId)
            .AsNoTracking()
            .OrderByDescending(x => x.IsActive)
            .ThenByDescending(x => x.CreatedAtUtc)
            .Select(x => new
            {
                x.Id,
                x.Name,
                x.TargetAmountMinor,
                x.Currency,
                x.CategoryId,
                CategoryName = x.Category != null ? x.Category.Name : null,
                CategoryIcon = x.Category != null ? x.Category.Icon : null,
                x.TargetDateUtc,
                x.IsActive,
                x.CreatedAtUtc,
                x.WalletId
            })
            .ToListAsync(ct);

        if (goals.Count == 0)
            return [];

        // Savings per goal category, in one query. A goal's category is only used in its
        // own book, so this is the user's income for a personal goal and every member's
        // for a wallet's.
        var categoryIds = goals.Where(g => g.CategoryId.HasValue).Select(g => g.CategoryId!.Value).ToList();
        var savedByCategory = await db.Transactions
            .Where(t => t.Type == TransactionType.Income &&
                        t.CategoryId != null &&
                        categoryIds.Contains(t.CategoryId.Value))
            .Select(t => new { t.CategoryId, t.Currency, t.OccurredAtUtc, t.AmountMinor })
            .ToListAsync(ct);

        var rates = await RateHistory.LoadForAsync(db, savedByCategory.Select(t => t.OccurredAtUtc), clock.GetUtcNow().UtcDateTime, ct);

        return goals
            .Select(g =>
            {
                // Progress is the income in the goal's category, converted into the goal's
                // currency at the rate of each contribution's day; a goal whose category was
                // deleted starts again from zero.
                var saved = savedByCategory
                    .Where(x => x.CategoryId == g.CategoryId)
                    .Sum(x => rates.ConvertOrZero(x.AmountMinor, x.Currency, g.Currency, x.OccurredAtUtc));

                return new GoalResponse(
                    g.Id,
                    g.Name,
                    g.TargetAmountMinor,
                    g.Currency,
                    g.CategoryId,
                    g.CategoryName,
                    g.CategoryIcon,
                    g.TargetDateUtc,
                    saved,
                    ProgressMath.Percent(saved, g.TargetAmountMinor),
                    g.IsActive,
                    g.CreatedAtUtc,
                    g.WalletId);
            })
            .ToList();
    }

    public async Task<Result<GoalResponse>> CreateAsync(long userId, CreateGoalRequest request, CancellationToken ct)
    {
        var name = request.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > MaxNameLength)
            return Error.Validation(t => t.NameLength(MaxNameLength));

        if (Rules.ValidateAmount(request.TargetAmountMinor, t => t.TargetAmountInvalid) is { } amountError)
            return amountError;

        if (Rules.ValidateCurrency(request.Currency, out var currency) is { } currencyError)
            return currencyError;

        if (!await WalletBooks.CanUseAsync(db, userId, request.WalletId, ct))
            return Error.NotFound();

        Category? category;
        if (request.CategoryId.HasValue)
        {
            category = await WalletBooks.CategoriesOf(db, userId, request.WalletId).FirstOrDefaultAsync(
                x => x.Id == request.CategoryId.Value && !x.IsArchived, ct);

            if (category is null)
                return Error.Validation(t => t.CategoryNotFound);
        }
        else
        {
            category = NewGoalCategory(userId, name, request.WalletId);
        }

        var goal = new Goal
        {
            UserId = userId,
            WalletId = request.WalletId,
            Name = name,
            TargetAmountMinor = request.TargetAmountMinor,
            Currency = currency,
            Category = category,
            TargetDateUtc = Rules.ToUtc(request.TargetDateUtc),
            IsActive = true,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime
        };

        db.Goals.Add(goal);
        await db.SaveChangesAsync(ct);

        return new GoalResponse(
            goal.Id, goal.Name, goal.TargetAmountMinor, goal.Currency, goal.CategoryId,
            category.Name, category.Icon, goal.TargetDateUtc, 0, 0, goal.IsActive, goal.CreatedAtUtc, goal.WalletId);
    }

    /// <summary>Renames the goal or changes its target. Currency and category stay as they are.</summary>
    public async Task<Result<GoalResponse>> UpdateAsync(long userId, long id, UpdateGoalRequest request, CancellationToken ct)
    {
        var goal = await WalletBooks.VisibleGoals(db, userId).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (goal is null)
            return Error.NotFound();

        var name = request.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > MaxNameLength)
            return Error.Validation(t => t.NameLength(MaxNameLength));

        if (Rules.ValidateAmount(request.TargetAmountMinor, t => t.TargetAmountInvalid) is { } amountError)
            return amountError;

        goal.Name = name;
        goal.TargetAmountMinor = request.TargetAmountMinor;
        goal.TargetDateUtc = Rules.ToUtc(request.TargetDateUtc);
        goal.IsActive = request.IsActive;

        await db.SaveChangesAsync(ct);

        return (await GetAllAsync(userId, ct)).Single(g => g.Id == id);
    }

    public async Task<Result> DeleteAsync(long userId, long id, CancellationToken ct)
    {
        var deleted = await WalletBooks.VisibleGoals(db, userId)
            .Where(x => x.Id == id)
            .ExecuteDeleteAsync(ct);

        return deleted == 0 ? Error.NotFound() : Result.Success();
    }

    /// <summary>
    /// Records a contribution as income in the goal's category. A goal whose category
    /// was deleted gets a new one first, so the contribution counts towards it.
    /// </summary>
    public async Task<Result<ContributionResponse>> ContributeAsync(
        long userId,
        long goalId,
        ContributeToGoalRequest request,
        CancellationToken ct)
    {
        var goal = await WalletBooks.VisibleGoals(db, userId)
            .Include(x => x.Category)
            .FirstOrDefaultAsync(x => x.Id == goalId, ct);

        if (goal is null)
            return Error.NotFound();

        if (!goal.IsActive)
            return Error.Conflict(t => t.GoalInactive);

        if (Rules.ValidateAmount(request.AmountMinor, t => t.ContributionInvalid) is { } amountError)
            return amountError;

        var now = clock.GetUtcNow().UtcDateTime;

        if (goal.CategoryId is null)
            goal.Category = NewGoalCategory(userId, goal.Name, goal.WalletId);

        var transaction = new Transaction
        {
            UserId = userId,
            CategoryId = goal.CategoryId,
            Category = goal.Category,
            AmountMinor = request.AmountMinor,
            Currency = goal.Currency,
            Type = TransactionType.Income,
            Note = (await db.TextForAsync(userId, ct)).GoalContributionNote(goal.Name),
            OccurredAtUtc = now,
            CreatedAtUtc = now,
            WalletId = goal.WalletId,
            Source = TransactionSource.App
        };

        db.Transactions.Add(transaction);
        await WalletNotifications.QueueTransactionAsync(db, transaction, goal.Category?.Name, now, ct);
        await db.SaveChangesAsync(ct);

        return new ContributionResponse(transaction.Id, request.AmountMinor);
    }

    private Category NewGoalCategory(long userId, string goalName, long? walletId)
    {
        var category = new Category { UserId = userId, WalletId = walletId, Name = goalName, Icon = "🎯" };
        db.Categories.Add(category);
        return category;
    }
}
