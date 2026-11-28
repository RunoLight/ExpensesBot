namespace ExpensesBot.UI.Models;

/// <summary>Used both for adding a new transaction and for editing an existing one.</summary>
public sealed class TransactionFormModel
{
    public double Amount { get; set; }
    public long? CategoryId { get; set; }
    public string Currency { get; set; } = "AMD";
    public string? Note { get; set; }
    public TransactionType Type { get; set; } = TransactionType.Expense;

    /// <summary>Day of the transaction in the user's time zone.</summary>
    public DateTime Date { get; set; } = DateTime.Today;

    /// <summary>Tags of the transaction being edited (the new-transaction form keeps its own selection).</summary>
    public HashSet<long> TagIds { get; init; } = [];

    /// <summary>
    /// The UTC time to send for <see cref="Date"/>, or null when the day hasn't changed:
    /// a new entry then gets the current time from the server, an edited one keeps its time.
    /// Another day is recorded at local noon, safely inside that day in any time zone.
    /// </summary>
    /// <param name="currentUtc">The edited transaction's time; null for a new one (today).</param>
    public DateTime? OccurredAtUtcFor(DateTime? currentUtc = null)
    {
        var currentDay = (currentUtc?.ToLocalTime() ?? DateTime.Now).Date;
        return Date.Date == currentDay
            ? null
            : DateTime.SpecifyKind(Date.Date.AddHours(12), DateTimeKind.Local).ToUniversalTime();
    }

    /// <summary>Shared wallet to record into; null records a personal transaction.</summary>
    public long? WalletId { get; set; }

    /// <summary>The account it was paid from or into; null for none.</summary>
    public long? AccountId { get; set; }

    /// <summary>
    /// Sent as the Idempotency-Key header. The form is replaced after a successful
    /// save, so a double tap or a retry of the same entry reuses the key.
    /// </summary>
    public string IdempotencyKey { get; } = Guid.NewGuid().ToString();
}

/// <summary>Used both for creating a category and for renaming one.</summary>
public sealed class NewCategoryForm
{
    public string Name { get; set; } = string.Empty;
    public string? Icon { get; set; }

    public static NewCategoryForm From(CategoryDto category) => new() { Name = category.Name, Icon = category.Icon };
}

/// <summary>Used both for creating a tag and for renaming/recolouring one.</summary>
public sealed class NewTagForm
{
    public string Name { get; set; } = string.Empty;
    public string Color { get; set; } = TagColors.Default;

    public static NewTagForm From(TagDto tag) => new() { Name = tag.Name, Color = tag.Color };
}

/// <summary>A tag edit: which tag and its new name and colour.</summary>
public sealed record TagEdit(long Id, NewTagForm Form);

public sealed class BudgetForm
{
    public double Amount { get; set; }
    public string Currency { get; set; } = "AMD";
    public long? CategoryId { get; set; }

    /// <summary>"monthly" (the same limit every month, the default) or "custom" (its own dates).</summary>
    public string Period { get; set; } = "monthly";

    /// <summary>A monthly budget starts with the current month.</summary>
    public DateTime StartDate { get; set; } = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    /// <summary>The last day; optional for a monthly budget.</summary>
    public DateTime? EndDate { get; set; }

    /// <summary>The budget's values as form input (dates as whole days).</summary>
    public static BudgetForm From(BudgetDto budget) => new()
    {
        Amount = budget.AmountMinor / 100.0,
        Currency = budget.Currency,
        CategoryId = budget.CategoryId,
        Period = budget.Period,
        StartDate = (budget.FirstDateUtc ?? budget.StartDateUtc).Date,
        EndDate = budget.IsMonthly ? budget.LastDateUtc?.Date : budget.EndDateUtc.Date
    };
}

public sealed class GoalForm
{
    public string Name { get; set; } = string.Empty;
    public double TargetAmount { get; set; }
    public string Currency { get; set; } = "AMD";
    public long? CategoryId { get; set; }
    public DateTime? TargetDate { get; set; }

    public static GoalForm From(GoalDto goal) => new()
    {
        Name = goal.Name,
        TargetAmount = goal.TargetAmountMinor / 100.0,
        Currency = goal.Currency,
        CategoryId = goal.CategoryId,
        TargetDate = goal.TargetDateUtc?.Date
    };
}

/// <summary>Used both for creating a reserve and for editing one.</summary>
public sealed class ReserveForm
{
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = "payment";
    public double Amount { get; set; }
    public string Currency { get; set; } = "AMD";
    public int IntervalMonths { get; set; } = 12;
    public DateTime? NextDueDate { get; set; }
    public double Saved { get; set; }
    public long? CategoryId { get; set; }
    public long? AccountId { get; set; }

    public static ReserveForm From(ReserveDto reserve) => new()
    {
        Name = reserve.Name,
        Kind = reserve.Kind,
        Amount = reserve.AmountMinor / 100.0,
        Currency = reserve.Currency,
        IntervalMonths = reserve.IntervalMonths,
        NextDueDate = reserve.NextDueDate.ToDateTime(TimeOnly.MinValue),
        Saved = reserve.SavedMinor / 100.0,
        CategoryId = reserve.CategoryId,
        AccountId = reserve.AccountId
    };
}

/// <summary>Used both for creating a recurring rule and for editing one.</summary>
public sealed class RecurringTransactionForm
{
    public const string EndNever = "never";
    public const string EndCount = "count";
    public const string EndDateMode = "date";

    public double Amount { get; set; }
    public long? CategoryId { get; set; }
    public string Currency { get; set; } = "AMD";
    public string? Note { get; set; }
    public string Pattern { get; set; } = "Monthly";
    public TransactionType Type { get; set; } = TransactionType.Expense;

    /// <summary>Every this many periods: 3 months is quarterly.</summary>
    public int Interval { get; set; } = 1;

    /// <summary>The first payment: its day is the day of every payment (the 15th of each month).</summary>
    public DateTime StartDate { get; set; } = DateTime.Today.AddDays(1);

    /// <summary>"never", "count" (after <see cref="Count"/> payments) or "date" (up to <see cref="EndDate"/>).</summary>
    public string End { get; set; } = EndNever;

    /// <summary>Payments in all, counting those already made (30 for a 30-month loan).</summary>
    public int Count { get; set; } = 12;

    public DateTime? EndDate { get; set; }

    public long? AccountId { get; set; }

    /// <summary>Paused rules record nothing until resumed.</summary>
    public bool Paused { get; set; }

    public DateOnly Start => DateOnly.FromDateTime(StartDate);

    public int? MaxOccurrences => End == EndCount ? Count : null;

    public DateOnly? EndDateOnly => End == EndDateMode && EndDate is { } end ? DateOnly.FromDateTime(end) : null;

    public static RecurringTransactionForm From(RecurringTransactionDto rule) => new()
    {
        Amount = rule.AmountMinor / 100.0,
        CategoryId = rule.CategoryId,
        Currency = rule.Currency,
        Note = rule.Note,
        Pattern = rule.Pattern,
        Type = rule.Type,
        Interval = rule.Interval,
        StartDate = rule.StartDate.ToDateTime(TimeOnly.MinValue),
        End = rule.MaxOccurrences is not null ? EndCount : rule.EndDate is not null ? EndDateMode : EndNever,
        Count = rule.MaxOccurrences ?? 12,
        EndDate = rule.EndDate?.ToDateTime(TimeOnly.MinValue),
        AccountId = rule.AccountId,
        Paused = !rule.IsActive
    };
}
