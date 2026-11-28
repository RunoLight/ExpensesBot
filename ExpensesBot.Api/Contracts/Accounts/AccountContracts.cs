namespace ExpensesBot.Api.Contracts.Accounts;

/// <summary>An account's balance at the end of each day of a period, in its own currency.</summary>
/// <param name="MinMinor">The lowest end-of-day balance in the period.</param>
/// <param name="MaxMinor">The highest.</param>
public sealed record AccountHistoryResponse(long AccountId, string Currency, IReadOnlyList<AccountBalancePoint> Days, long MinMinor, long MaxMinor);

public sealed record AccountBalancePoint(DateOnly Date, long BalanceMinor);

/// <param name="Kind">"cash", "card", "deposit" or "other".</param>
/// <param name="BalanceMinor">Now, in the account's currency.</param>
/// <param name="DisplayBalanceMinor">The same, converted into the display currency at today's rate.</param>
/// <param name="WalletId">A shared wallet's account; null for a personal one.</param>
public sealed record AccountResponse(
    long Id,
    string Name,
    string Kind,
    string Currency,
    long OpeningBalanceMinor,
    long BalanceMinor,
    long DisplayBalanceMinor,
    bool IsArchived,
    long? WalletId,
    string? CardSuffix = null);

/// <param name="TotalMinor">Active accounts together, in <paramref name="Currency"/>.</param>
/// <param name="UsesFallbackRates">Today's rates weren't available: the conversion is approximate.</param>
public sealed record AccountsResponse(
    List<AccountResponse> Accounts,
    long TotalMinor,
    string Currency,
    bool UsesFallbackRates);

public sealed record CreateAccountRequest(
    string? Name,
    string? Kind,
    string Currency,
    long OpeningBalanceMinor = 0,
    long? WalletId = null,
    string? CardSuffix = null);

/// <summary>The currency is fixed: entries and transfers are counted in it. <c>CardSuffix</c>: the card's last four digits, empty to clear.</summary>
public sealed record UpdateAccountRequest(
    string? Name,
    string? Kind,
    long OpeningBalanceMinor,
    bool IsArchived = false,
    string? CardSuffix = null);

/// <param name="BalanceMinor">What the bank or the wallet actually shows; the difference is recorded as a correction.</param>
public sealed record ReconcileAccountRequest(long BalanceMinor, string? Note = null);

/// <param name="ToAmountMinor">What arrived, for an exchange between currencies; by default the same amount, converted at the day's rate when the currencies differ.</param>
public sealed record CreateTransferRequest(
    long FromAccountId,
    long ToAccountId,
    long FromAmountMinor,
    long? ToAmountMinor = null,
    DateTime? OccurredAtUtc = null,
    string? Note = null);

/// <param name="FromAccountId">Null for a correction that added money.</param>
/// <param name="ToAccountId">Null for a correction that removed money.</param>
public sealed record TransferResponse(
    long Id,
    long? FromAccountId,
    long? ToAccountId,
    long FromAmountMinor,
    long ToAmountMinor,
    string? Note,
    DateTime OccurredAtUtc);
