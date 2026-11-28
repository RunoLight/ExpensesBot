using ExpensesBot.Api.Contracts.Transactions;

namespace ExpensesBot.Api.Contracts.Wallets;

public sealed record CreateWalletRequest(string? Name);

public sealed record RenameWalletRequest(string? Name);

public sealed record JoinWalletRequest(string? Code);

/// <param name="MembersEditAll">Members may edit and delete each other's entries in the wallet.</param>
public sealed record WalletSettingsRequest(bool MembersEditAll);

/// <summary>Who owes whom in a wallet whose spending is split, in one currency.</summary>
/// <param name="Enabled">Off: the numbers are shown for information, nothing is owed.</param>
/// <param name="Since">The day the count starts.</param>
/// <param name="ToSettle">The fewest payments that even everybody out.</param>
public sealed record WalletSplitResponse(
    bool Enabled,
    DateOnly? Since,
    string Currency,
    long TotalMinor,
    List<WalletSplitMemberResponse> Members,
    List<WalletSplitPaymentResponse> ToSettle,
    List<WalletSettlementResponse> Settlements,
    bool UsesFallbackRates);

/// <param name="PaidMinor">The shared spending this member recorded.</param>
/// <param name="ShareMinor">Their part of all of it, by weight.</param>
/// <param name="SettledMinor">Paid back to others minus received from them.</param>
/// <param name="BalanceMinor">Positive: the others owe them; negative: they owe.</param>
public sealed record WalletSplitMemberResponse(
    long UserId, string DisplayName, bool IsYou, int Weight, long PaidMinor, long ShareMinor, long SettledMinor, long BalanceMinor);

public sealed record WalletSplitPaymentResponse(long FromUserId, string FromName, long ToUserId, string ToName, long AmountMinor);

public sealed record WalletSettlementResponse(
    long Id, long FromUserId, string FromName, long ToUserId, string ToName, long AmountMinor, string Currency, DateTime OccurredAtUtc, bool CanDelete);

/// <param name="Weights">Member user id → their share weight (1–100); members left out keep theirs.</param>
/// <param name="Since">The day the count starts; today when turned on without one.</param>
public sealed record WalletSplitSettingsRequest(bool Enabled, Dictionary<long, int>? Weights = null, DateOnly? Since = null);

/// <param name="FromUserId">Who paid; you when omitted.</param>
public sealed record WalletSettlementRequest(long ToUserId, long AmountMinor, string Currency, long? FromUserId = null, DateOnly? Date = null);

/// <param name="Role">"Owner" or "Member".</param>
/// <param name="InviteCode">Only shown to the owner, who manages membership.</param>
public sealed record WalletResponse(
    long Id,
    string Name,
    string Role,
    int MemberCount,
    string? InviteCode,
    DateTime CreatedAtUtc,
    bool MembersEditAll = true);

public sealed record WalletMemberResponse(
    long UserId,
    string DisplayName,
    string Role,
    DateTime JoinedAtUtc,
    bool IsYou);

public sealed record WalletDetailsResponse(
    long Id,
    string Name,
    string Role,
    string? InviteCode,
    DateTime CreatedAtUtc,
    List<WalletMemberResponse> Members);

/// <summary>A transaction in a shared wallet, with its author.</summary>
public sealed record WalletTransactionResponse(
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

/// <summary>One member's share, converted to the summary currency.</summary>
public sealed record WalletMemberTotal(
    long UserId,
    string DisplayName,
    long IncomeMinor,
    long ExpenseMinor,
    int TransactionCount);

/// <summary>Expenses per category name (members' categories with the same name are merged).</summary>
public sealed record WalletCategoryTotal(
    string CategoryName,
    long ExpenseMinor);

public sealed record WalletSummaryResponse(
    string Currency,
    string Mode,
    long TotalIncomeMinor,
    long TotalExpenseMinor,
    long BalanceMinor,
    List<WalletMemberTotal> ByMember,
    List<WalletCategoryTotal> ByCategory,
    bool UsesFallbackRates);
