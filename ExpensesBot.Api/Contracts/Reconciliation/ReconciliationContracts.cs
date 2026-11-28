namespace ExpensesBot.Api.Contracts.Reconciliation;

/// <summary>
/// Everything of one book whose numbers drift from reality and are checked now and then:
/// account balances, what assets are worth, what is still owed, and the amounts in the plan.
/// </summary>
/// <param name="LastReconciledAtUtc">When the user last saved a reconciliation; null if never.</param>
public sealed record ReconciliationResponse(
    IReadOnlyList<ReconcileAccountItem> Accounts,
    IReadOnlyList<ReconcileAssetItem> Assets,
    IReadOnlyList<ReconcileLiabilityItem> Liabilities,
    IReadOnlyList<ReconcileReserveItem> Reserves,
    IReadOnlyList<ReconcileRecurringItem> Recurring,
    IReadOnlyList<ReconcileBudgetItem> Budgets,
    DateTime? LastReconciledAtUtc);

public sealed record ReconcileAccountItem(long Id, string Name, string Kind, string Currency, long BalanceMinor);

public sealed record ReconcileAssetItem(long Id, string Name, string Kind, string Currency, long ValueMinor, DateOnly? ValueDate);

public sealed record ReconcileLiabilityItem(long Id, string Name, string Kind, string Currency, long BalanceMinor, long MonthlyPaymentMinor);

public sealed record ReconcileReserveItem(long Id, string Name, string Currency, long AmountMinor, long SavedMinor, int IntervalMonths, DateOnly NextDueDate);

/// <param name="Name">The note, or the category's name.</param>
/// <param name="Type">"Expense" or "Income".</param>
public sealed record ReconcileRecurringItem(long Id, string Name, string Currency, long AmountMinor, string Pattern, string Type, DateOnly NextRunDate);

public sealed record ReconcileBudgetItem(long Id, string Name, string Currency, long AmountMinor, string Period);

/// <summary>
/// The new numbers, only for what changed (sending an unchanged one does nothing).
/// Applied together: either everything is saved or nothing is.
/// </summary>
/// <param name="WalletId">The book: a wallet's, or the user's own when null.</param>
/// <param name="NewAccounts">Money that isn't in any account yet ("30 000 drams in cash").</param>
public sealed record ReconcileRequest(
    long? WalletId = null,
    IReadOnlyList<AccountBalanceChange>? Accounts = null,
    IReadOnlyList<NewAccountBalance>? NewAccounts = null,
    IReadOnlyList<AssetValueChange>? Assets = null,
    IReadOnlyList<LiabilityChange>? Liabilities = null,
    IReadOnlyList<ReserveChange>? Reserves = null,
    IReadOnlyList<AmountChange>? Recurring = null,
    IReadOnlyList<AmountChange>? Budgets = null);

public sealed record AccountBalanceChange(long Id, long BalanceMinor);

/// <param name="Kind">"cash", "card", "deposit" or "other".</param>
public sealed record NewAccountBalance(string Name, string? Kind, string Currency, long BalanceMinor);

public sealed record AssetValueChange(long Id, long ValueMinor);

/// <param name="MonthlyPaymentMinor">A new payment; null keeps it.</param>
public sealed record LiabilityChange(long Id, long BalanceMinor, long? MonthlyPaymentMinor = null);

/// <param name="AmountMinor">The payment's new size (insurance is 29 000 now, not 30 000).</param>
/// <param name="SavedMinor">What is actually set aside.</param>
public sealed record ReserveChange(long Id, long AmountMinor, long SavedMinor);

public sealed record AmountChange(long Id, long AmountMinor);

/// <param name="Changed">How many numbers changed.</param>
/// <param name="NetWorthMinor">The book's net worth after it, in the display currency.</param>
public sealed record ReconcileResult(int Changed, long NetWorthMinor, string Currency);
