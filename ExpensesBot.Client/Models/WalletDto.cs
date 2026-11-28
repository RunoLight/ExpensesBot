namespace ExpensesBot.Client.Models;

public sealed record WalletDto(
    long Id,
    string Name,
    string Role,
    int MemberCount,
    string? InviteCode,
    DateTime CreatedAtUtc,
    bool MembersEditAll = false)
{
    public bool IsOwner => Role == "Owner";
}

public sealed record WalletSettings(long WalletId, bool MembersEditAll);

public sealed record WalletMemberDto(
    long UserId,
    string DisplayName,
    string Role,
    DateTime JoinedAtUtc,
    bool IsYou);

public sealed record WalletDetailsDto(
    long Id,
    string Name,
    string Role,
    string? InviteCode,
    DateTime CreatedAtUtc,
    List<WalletMemberDto> Members);

public sealed record WalletTransactionDto(
    long Id,
    long AuthorUserId,
    string AuthorName,
    bool IsYours,
    long AmountMinor,
    string Currency,
    TransactionType Type,
    string? CategoryName,
    string? CategoryIcon,
    string? Note,
    DateTime OccurredAtUtc);

public sealed record WalletMemberTotalDto(
    long UserId,
    string DisplayName,
    long IncomeMinor,
    long ExpenseMinor,
    int TransactionCount);

public sealed record WalletCategoryTotalDto(string CategoryName, long ExpenseMinor);

public sealed record WalletSummaryDto(
    string Currency,
    string Mode,
    long TotalIncomeMinor,
    long TotalExpenseMinor,
    long BalanceMinor,
    List<WalletMemberTotalDto> ByMember,
    List<WalletCategoryTotalDto> ByCategory,
    bool UsesFallbackRates);

/// <summary>Everything the wallet panel shows for an opened wallet.</summary>
public sealed record WalletView(
    WalletDetailsDto Details,
    WalletSummaryDto Summary,
    List<WalletTransactionDto> Transactions);

/// <summary>A member the owner wants to remove.</summary>
public sealed record WalletMemberRemoval(long WalletId, long UserId);

/// <summary>Who owes whom in a wallet whose spending is split.</summary>
public sealed record WalletSplitDto(
    bool Enabled,
    DateOnly? Since,
    string Currency,
    long TotalMinor,
    List<WalletSplitMemberDto> Members,
    List<WalletSplitPaymentDto> ToSettle,
    List<WalletSettlementDto> Settlements,
    bool UsesFallbackRates);

/// <param name="BalanceMinor">Positive: the others owe this member; negative: they owe.</param>
public sealed record WalletSplitMemberDto(
    long UserId, string DisplayName, bool IsYou, int Weight, long PaidMinor, long ShareMinor, long SettledMinor, long BalanceMinor);

public sealed record WalletSplitPaymentDto(long FromUserId, string FromName, long ToUserId, string ToName, long AmountMinor);

public sealed record WalletSettlementDto(
    long Id, long FromUserId, string FromName, long ToUserId, string ToName, long AmountMinor, string Currency, DateTime OccurredAtUtc, bool CanDelete);

/// <summary>The owner's settings: on or off, and each member's share weight.</summary>
public sealed record WalletSplitSettings(long WalletId, bool Enabled, Dictionary<long, int> Weights);

/// <summary>A member paid another back.</summary>
public sealed record WalletSettlementInput(long WalletId, long FromUserId, long ToUserId, long AmountMinor, string Currency);
