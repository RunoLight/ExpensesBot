using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Profile;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Api.Application;

public sealed class ProfileService(ExpensesDbContext db)
{
    public async Task<Result<UserProfileResponse>> GetAsync(long userId, CancellationToken ct)
    {
        var profile = await db.Users
            .AsNoTracking()
            .Where(x => x.Id == userId)
            .Select(x => new UserProfileResponse(
                x.Id,
                x.DisplayName,
                x.DisplayCurrency,
                x.EntryCurrency,
                x.Transactions.Count,
                x.Categories.Count(c => !c.IsArchived),
                x.Language,
                x.DefaultWalletId,
                x.WalletAlerts == WalletAlertMode.Digest ? "digest" : x.WalletAlerts == WalletAlertMode.Off ? "off" : "each",
                x.DefaultAccountId,
                false,
                x.WeeklyReport,
                x.MonthlyReport))
            .FirstOrDefaultAsync(ct);

        return profile is null ? Error.NotFound() : profile;
    }

    /// <summary>Which summaries the bot sends: the week's on Sundays, the month's on the 1st.</summary>
    public async Task<Result<SetReportsRequest>> SetReportsAsync(long userId, SetReportsRequest request, CancellationToken ct)
    {
        var updated = await db.Users
            .Where(x => x.Id == userId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.WeeklyReport, request.Weekly)
                .SetProperty(x => x.MonthlyReport, request.Monthly), ct);

        return updated == 0 ? Error.NotFound() : request;
    }

    /// <summary>The first steps and which of them the data shows as done.</summary>
    public async Task<Result<OnboardingResponse>> GetOnboardingAsync(long userId, CancellationToken ct)
    {
        var hidden = await db.Users.Where(u => u.Id == userId).Select(u => u.OnboardingHidden).FirstOrDefaultAsync(ct);
        var steps = await Onboarding.StepsAsync(db, userId, ct);
        return new OnboardingResponse(steps.Select(s => new OnboardingStepResponse(s.Step, s.Done)).ToList(), hidden);
    }

    public async Task<Result<OnboardingResponse>> SetOnboardingAsync(long userId, SetOnboardingRequest request, CancellationToken ct)
    {
        await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.OnboardingHidden, request.Hidden), ct);
        return await GetOnboardingAsync(userId, ct);
    }

    /// <summary>The currency totals, conversions and notifications are shown in.</summary>
    public Task<Result<string>> SetDisplayCurrencyAsync(long userId, SetCurrencyRequest request, CancellationToken ct) =>
        SetCurrencyAsync(userId, request, display: true, entry: false, ct);

    /// <summary>The currency new transactions get when none is named.</summary>
    public Task<Result<string>> SetEntryCurrencyAsync(long userId, SetCurrencyRequest request, CancellationToken ct) =>
        SetCurrencyAsync(userId, request, display: false, entry: true, ct);

    /// <summary>Sets both currencies: the single "main currency" of Mini App builds from before the split.</summary>
    public Task<Result<string>> SetBothCurrenciesAsync(long userId, SetCurrencyRequest request, CancellationToken ct) =>
        SetCurrencyAsync(userId, request, display: true, entry: true, ct);

    private async Task<Result<string>> SetCurrencyAsync(
        long userId, SetCurrencyRequest request, bool display, bool entry, CancellationToken ct)
    {
        if (Rules.ValidateCurrency(request.Currency, out var currency) is { } error)
            return error;

        var updated = await db.Users
            .Where(x => x.Id == userId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.DisplayCurrency, x => display ? currency : x.DisplayCurrency)
                .SetProperty(x => x.EntryCurrency, x => entry ? currency : x.EntryCurrency), ct);

        return updated == 0 ? Error.NotFound() : currency;
    }

    /// <summary>The shared wallet new entries go into in the bot and the add form; null for personal.</summary>
    public async Task<Result<long?>> SetDefaultWalletAsync(long userId, SetDefaultWalletRequest request, CancellationToken ct) =>
        await DefaultWallet.SetAsync(db, userId, request.WalletId, ct)
            ? request.WalletId
            : Error.NotFound();

    /// <summary>The account new entries go to in the bot and the add form; null for none.</summary>
    public async Task<Result<long?>> SetDefaultAccountAsync(long userId, SetDefaultAccountRequest request, CancellationToken ct)
    {
        if (request.AccountId is { } accountId &&
            !await WalletBooks.VisibleAccounts(db, userId).AnyAsync(a => a.Id == accountId && !a.IsArchived, ct))
        {
            return Error.NotFound();
        }

        await db.Users
            .Where(x => x.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.DefaultAccountId, request.AccountId), ct);

        return request.AccountId;
    }

    /// <summary>How the user hears about other members' entries in shared wallets.</summary>
    public async Task<Result<string>> SetWalletAlertsAsync(long userId, SetWalletAlertsRequest request, CancellationToken ct)
    {
        WalletAlertMode? mode = request.Mode?.Trim().ToLowerInvariant() switch
        {
            "each" => WalletAlertMode.Each,
            "digest" => WalletAlertMode.Digest,
            "off" => WalletAlertMode.Off,
            _ => null
        };

        if (mode is not { } value)
            return Error.Validation(t => t.UnknownWalletAlertMode);

        var updated = await db.Users
            .Where(x => x.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.WalletAlerts, value), ct);

        return updated == 0 ? Error.NotFound() : request.Mode!.Trim().ToLowerInvariant();
    }

    /// <summary>Sets the language of the Mini App, the bot and notifications.</summary>
    public async Task<Result<string>> SetLanguageAsync(long userId, SetLanguageRequest request, CancellationToken ct)
    {
        if (!Languages.TryNormalize(request.Language, out var language))
            return Error.Validation(t => t.UnsupportedLanguage);

        var updated = await db.Users
            .Where(x => x.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Language, language), ct);

        return updated == 0 ? Error.NotFound() : language;
    }

    /// <summary>
    /// Deletes the user. Categories, transactions, budgets, goals, tags,
    /// recurring rules and wallet memberships go with it through ON DELETE
    /// CASCADE foreign keys. Wallets the user owns are deleted too (nobody
    /// could manage them otherwise); other members keep their transactions.
    /// </summary>
    public async Task<Result> DeleteAccountAsync(long userId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var owned = await db.Wallets
            .Where(w => w.Members.Any(m => m.UserId == userId && m.Role == WalletRole.Owner))
            .Select(w => new { w.Id, Members = w.Members.Where(m => m.UserId != userId).Select(m => m.UserId).ToList() })
            .ToListAsync(ct);

        // Other members keep their entries from the deleted wallets, in their own categories.
        foreach (var wallet in owned)
        foreach (var member in wallet.Members)
            await WalletBooks.MoveToPersonalAsync(db, wallet.Id, member, ct);

        await db.Wallets
            .Where(w => w.Members.Any(m => m.UserId == userId && m.Role == WalletRole.Owner))
            .ExecuteDeleteAsync(ct);

        // The deleted wallets' net worth history goes with them.
        var walletKeys = owned.Select(w => NetWorthSnapshot.KeyFor(userId, w.Id)).ToList();
        await db.NetWorthSnapshots.Where(s => walletKeys.Contains(s.BookKey)).ExecuteDeleteAsync(ct);

        // Categories the user added to other people's wallets stay there, now the owner's.
        var sharedCategories = await db.Categories
            .Where(c => c.UserId == userId && c.WalletId != null)
            .Select(c => new
            {
                c.Id,
                OwnerId = db.WalletMembers.Where(m => m.WalletId == c.WalletId && m.Role == WalletRole.Owner).Select(m => m.UserId).First()
            })
            .ToListAsync(ct);

        foreach (var category in sharedCategories)
        {
            await db.Categories
                .Where(c => c.Id == category.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.UserId, category.OwnerId), ct);
        }

        // And the reserves they set up for other people's wallets: the family keeps saving for them.
        var sharedReserves = await db.Reserves
            .Where(r => r.UserId == userId && r.WalletId != null)
            .Select(r => new
            {
                r.Id,
                OwnerId = db.WalletMembers.Where(m => m.WalletId == r.WalletId && m.Role == WalletRole.Owner).Select(m => m.UserId).First()
            })
            .ToListAsync(ct);

        foreach (var reserve in sharedReserves)
        {
            await db.Reserves
                .Where(r => r.Id == reserve.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.UserId, reserve.OwnerId), ct);
        }

        // Likewise their accounts in other people's wallets, and every transfer touching a wallet's
        // account: deleting those with the user would change the family's balances.
        var sharedAccounts = await db.Accounts
            .Where(a => a.UserId == userId && a.WalletId != null)
            .Select(a => new
            {
                a.Id,
                OwnerId = db.WalletMembers.Where(m => m.WalletId == a.WalletId && m.Role == WalletRole.Owner).Select(m => m.UserId).First()
            })
            .ToListAsync(ct);

        foreach (var account in sharedAccounts)
        {
            await db.Accounts
                .Where(a => a.Id == account.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.UserId, account.OwnerId), ct);
        }

        var sharedTransfers = await db.Transfers
            .Where(t => t.UserId == userId &&
                        ((t.FromAccount != null && t.FromAccount.WalletId != null) ||
                         (t.ToAccount != null && t.ToAccount.WalletId != null)))
            .Select(t => new
            {
                t.Id,
                OwnerId = db.WalletMembers
                    .Where(m => m.Role == WalletRole.Owner &&
                                (m.WalletId == t.FromAccount!.WalletId || m.WalletId == t.ToAccount!.WalletId))
                    .Select(m => m.UserId)
                    .First()
            })
            .ToListAsync(ct);

        foreach (var transfer in sharedTransfers)
        {
            await db.Transfers
                .Where(t => t.Id == transfer.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.UserId, transfer.OwnerId), ct);
        }

        // The family's assets and debts the user added stay with the family too.
        var sharedAssets = await db.Assets
            .Where(a => a.UserId == userId && a.WalletId != null)
            .Select(a => new
            {
                a.Id,
                OwnerId = db.WalletMembers.Where(m => m.WalletId == a.WalletId && m.Role == WalletRole.Owner).Select(m => m.UserId).First()
            })
            .ToListAsync(ct);

        foreach (var asset in sharedAssets)
            await db.Assets.Where(a => a.Id == asset.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.UserId, asset.OwnerId), ct);

        var sharedDebts = await db.Liabilities
            .Where(l => l.UserId == userId && l.WalletId != null)
            .Select(l => new
            {
                l.Id,
                OwnerId = db.WalletMembers.Where(m => m.WalletId == l.WalletId && m.Role == WalletRole.Owner).Select(m => m.UserId).First()
            })
            .ToListAsync(ct);

        foreach (var debt in sharedDebts)
        {
            await db.Liabilities.Where(l => l.Id == debt.Id).ExecuteUpdateAsync(s => s.SetProperty(l => l.UserId, debt.OwnerId), ct);

            // Its regular payment keeps paying it down for the family.
            await db.RecurringTransactions.Where(r => r.LiabilityId == debt.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.UserId, debt.OwnerId), ct);
        }

        // The history of the user's own net worth goes with them.
        var bookKey = NetWorthSnapshot.KeyFor(userId, null);
        await db.NetWorthSnapshots.Where(s => s.BookKey == bookKey).ExecuteDeleteAsync(ct);

        var deleted = await db.Users
            .Where(x => x.Id == userId)
            .ExecuteDeleteAsync(ct);

        await transaction.CommitAsync(ct);

        return deleted == 0 ? Error.NotFound() : Result.Success();
    }
}
