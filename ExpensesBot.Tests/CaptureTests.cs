using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Tests;

/// <summary>What a bank message borrows from earlier entries: the category, and whether it's already there.</summary>
public sealed class CaptureTests : IDisposable
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private readonly ExpensesDbContext db;

    public CaptureTests()
    {
        connection.Open();
        db = new ExpensesDbContext(new DbContextOptionsBuilder<ExpensesDbContext>().UseSqlite(connection).Options);
        db.Database.Migrate();
    }

    public void Dispose()
    {
        db.Dispose();
        connection.Dispose();
    }

    private async Task<(User User, Category Category)> SeedAsync()
    {
        var user = new User { TelegramUserId = 42 };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var category = new Category { UserId = user.Id, Name = "Продукты" };
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        return (user, category);
    }

    [Fact]
    public async Task TheCategoryIsRemembered_WhateverTheCase_InCyrillic()
    {
        var (user, category) = await SeedAsync();
        db.Transactions.Add(new Transaction { UserId = user.Id, CategoryId = category.Id, AmountMinor = 100, Note = "ПЯТЁРОЧКА" });
        await db.SaveChangesAsync();

        (await Capture.RememberedCategoryAsync(db, user.Id, null, "пятёрочка", TransactionType.Expense, default))
            .Should().Be(category.Id);
    }

    [Fact]
    public async Task APersonalMessage_DoesntLookIntoWallets()
    {
        var (user, category) = await SeedAsync();
        var wallet = new Wallet { Name = "Family", InviteCode = "abc" };
        db.Wallets.Add(wallet);
        await db.SaveChangesAsync();
        db.WalletMembers.Add(new WalletMember { WalletId = wallet.Id, UserId = user.Id, Role = WalletRole.Owner });
        var at = new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
        db.Transactions.Add(new Transaction { UserId = user.Id, WalletId = wallet.Id, CategoryId = category.Id, AmountMinor = 150000, Currency = "RUB", Note = "MAGNIT", OccurredAtUtc = at });
        await db.SaveChangesAsync();

        (await Capture.RememberedCategoryAsync(db, user.Id, null, "MAGNIT", TransactionType.Expense, default)).Should().BeNull();
        (await Capture.FindDuplicateAsync(db, user.Id, null, 150000, "RUB", TransactionType.Expense, at, default)).Should().BeNull();
        (await Capture.FindDuplicateAsync(db, user.Id, wallet.Id, 150000, "RUB", TransactionType.Expense, at, default)).Should().NotBeNull();
    }
}
