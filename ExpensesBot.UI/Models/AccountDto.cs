namespace ExpensesBot.UI.Models;

/// <param name="Kind">"cash", "card", "deposit" or "other".</param>
/// <param name="BalanceMinor">Now, in the account's currency.</param>
/// <param name="DisplayBalanceMinor">The same in the display currency, at today's rate.</param>
/// <param name="WalletId">A shared wallet's account; null for a personal one.</param>
public sealed record AccountDto(
    long Id,
    string Name,
    string Kind,
    string Currency,
    long OpeningBalanceMinor,
    long BalanceMinor,
    long DisplayBalanceMinor,
    bool IsArchived,
    long? WalletId,
    string? CardSuffix = null)
{
    public string Icon => Kind switch
    {
        "cash" => "💵",
        "card" => "💳",
        "deposit" => "🏦",
        _ => "📦"
    };
}

public sealed record AccountsDto(
    List<AccountDto> Accounts,
    long TotalMinor,
    string Currency,
    bool UsesFallbackRates)
{
    public static AccountsDto Empty(string currency) => new([], 0, currency, false);
}

/// <param name="FromAccountId">Null for a correction that added money.</param>
/// <param name="ToAccountId">Null for a correction that removed money.</param>
public sealed record TransferDto(
    long Id,
    long? FromAccountId,
    long? ToAccountId,
    long FromAmountMinor,
    long ToAmountMinor,
    string? Note,
    DateTime OccurredAtUtc);

public sealed class AccountForm
{
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "card";
    public string Currency { get; set; } = "AMD";
    public double OpeningBalance { get; set; }

    /// <summary>The card's last four digits: bank messages about "*1234" go to this account.</summary>
    public string? CardSuffix { get; set; }

    public static AccountForm From(AccountDto account) => new()
    {
        Name = account.Name,
        Kind = account.Kind,
        Currency = account.Currency,
        OpeningBalance = account.OpeningBalanceMinor / 100.0,
        CardSuffix = account.CardSuffix
    };
}

public sealed class TransferForm
{
    public long? FromAccountId { get; set; }
    public long? ToAccountId { get; set; }
    public double Amount { get; set; }

    /// <summary>What arrived, for an exchange between currencies; 0 uses the day's central bank rate.</summary>
    public double ReceivedAmount { get; set; }

    public string? Note { get; set; }
}

/// <summary>The balance the bank or the wallet actually shows, for one account.</summary>
public sealed record AccountReconcile(long AccountId, long BalanceMinor);

/// <summary>Changes to an account from its edit form.</summary>
public sealed record AccountUpdate(long AccountId, AccountForm Form);

/// <summary>An account's balance at the end of each day of a period, in its own currency.</summary>
public sealed record AccountHistoryDto(long AccountId, string Currency, List<AccountBalancePointDto> Days, long MinMinor, long MaxMinor);

public sealed record AccountBalancePointDto(DateOnly Date, long BalanceMinor);
