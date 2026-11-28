namespace ExpensesBot.Client.Models;

/// <summary>Every number of a book that is checked against reality now and then.</summary>
public sealed record ReconciliationDto(
    List<ReconcileAccountDto> Accounts,
    List<ReconcileAssetDto> Assets,
    List<ReconcileLiabilityDto> Liabilities,
    List<ReconcileReserveDto> Reserves,
    List<ReconcileRecurringDto> Recurring,
    List<ReconcileBudgetDto> Budgets,
    DateTime? LastReconciledAtUtc);

public sealed record ReconcileAccountDto(long Id, string Name, string Kind, string Currency, long BalanceMinor);

public sealed record ReconcileAssetDto(long Id, string Name, string Kind, string Currency, long ValueMinor, DateOnly? ValueDate);

public sealed record ReconcileLiabilityDto(long Id, string Name, string Kind, string Currency, long BalanceMinor, long MonthlyPaymentMinor);

public sealed record ReconcileReserveDto(long Id, string Name, string Currency, long AmountMinor, long SavedMinor, int IntervalMonths, DateOnly NextDueDate);

public sealed record ReconcileRecurringDto(long Id, string Name, string Currency, long AmountMinor, string Pattern, string Type, DateOnly NextRunDate);

public sealed record ReconcileBudgetDto(long Id, string Name, string Currency, long AmountMinor, string Period);

public sealed record ReconcileResultDto(int Changed, long NetWorthMinor, string Currency);

/// <summary>An amount being edited on the reconciliation screen, with the value it started from.</summary>
public sealed class EditedAmount(long id, long originalMinor)
{
    public long Id { get; } = id;
    public long OriginalMinor { get; } = originalMinor;
    public double Value { get; set; } = originalMinor / 100.0;
    public long ValueMinor => Money.ToMinor(Value);
    public bool Changed => ValueMinor != OriginalMinor;
}

/// <summary>Money that isn't in any account yet, added from the reconciliation screen.</summary>
public sealed class NewAccountRow
{
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "cash";
    public string Currency { get; set; } = "AMD";
    public double Balance { get; set; }
}
