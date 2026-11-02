namespace ExpensesBot.Api.Contracts.Categories;

/// <param name="WalletId">The shared wallet the category belongs to; null for a personal one.</param>
public sealed record CategoryResponse(
    long Id,
    string Name,
    string? Icon,
    bool IsArchived,
    long? WalletId = null);

/// <param name="WalletId">Create it in a shared wallet the user belongs to; null for personal.</param>
public sealed record CreateCategoryRequest(
    string Name,
    string? Icon,
    long? WalletId = null);

public sealed record UpdateCategoryRequest(
    string Name,
    string? Icon);