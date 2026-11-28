using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Accounts;
using ExpensesBot.Api.Contracts.Capital;
using ExpensesBot.Api.Contracts.Reconciliation;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Api.Application;

/// <summary>
/// Reconciliation: one place to bring every number of a book back in line with reality —
/// balances from the bank, what the flat is worth now, what the mortgage still is, and the
/// amounts in the plan (insurance is 29 000 this year, not 30 000). Only what differs is
/// changed, each the way its own screen would change it, and all of it in one transaction.
/// </summary>
public sealed class ReconciliationService(
    ExpensesDbContext db,
    AccountService accounts,
    CapitalService capital,
    TimeProvider clock)
{
    public async Task<Result<ReconciliationResponse>> GetAsync(long userId, long? walletId, CancellationToken ct)
    {
        if (!await WalletBooks.CanUseAsync(db, userId, walletId, ct))
            return Error.NotFound();

        var now = clock.GetUtcNow().UtcDateTime;
        var book = await CapitalBook.LoadAsync(db, userId, walletId, now, ct);

        var reserves = await WalletBooks.VisibleReserves(db, userId).AsNoTracking()
            .Where(r => r.WalletId == walletId)
            .OrderBy(r => r.NextDueDate)
            .Select(r => new ReconcileReserveItem(r.Id, r.Name, r.Currency, r.AmountMinor, r.SavedMinor, r.IntervalMonths, r.NextDueDate))
            .ToListAsync(ct);

        // A debt's payment follows the debt, so it is reconciled there, not here.
        var recurring = await WalletBooks.VisibleRecurring(db, userId).AsNoTracking()
            .Where(r => r.WalletId == walletId && r.IsActive && r.LiabilityId == null)
            .OrderBy(r => r.NextRunDate)
            .Select(r => new ReconcileRecurringItem(
                r.Id,
                r.Note ?? (r.Category != null ? r.Category.Name : "—"),
                r.Currency, r.AmountMinor, r.Pattern.ToString(), r.Type.ToString(), r.NextRunDate))
            .ToListAsync(ct);

        var budgets = await WalletBooks.VisibleBudgets(db, userId).AsNoTracking()
            .Where(b => b.WalletId == walletId && b.IsActive && b.EndDateUtc >= now)
            .Select(b => new ReconcileBudgetItem(
                b.Id,
                b.Category != null ? b.Category.Name : "",
                b.Currency, b.AmountMinor, b.Period == BudgetPeriod.Monthly ? "monthly" : "custom"))
            .ToListAsync(ct);

        var lastReconciled = await db.Users.Where(u => u.Id == userId).Select(u => u.LastReconciledAtUtc).FirstAsync(ct);

        return new ReconciliationResponse(
            book.Accounts.Where(a => !a.Account.IsArchived).OrderBy(a => a.Account.Name)
                .Select(a => new ReconcileAccountItem(a.Account.Id, a.Account.Name, a.Account.Kind.ToString().ToLowerInvariant(), a.Account.Currency, a.Balance))
                .ToList(),
            book.Assets.OrderBy(a => a.Asset.Name)
                .Select(a => new ReconcileAssetItem(a.Asset.Id, a.Asset.Name, a.Asset.Kind.ToString().ToLowerInvariant(), a.Asset.Currency, a.Latest?.ValueMinor ?? 0, a.Latest?.Date))
                .ToList(),
            book.Liabilities.OrderBy(l => l.Name)
                .Select(l => new ReconcileLiabilityItem(l.Id, l.Name, l.Kind.ToString().ToLowerInvariant(), l.Currency, l.BalanceMinor, l.MonthlyPaymentMinor))
                .ToList(),
            reserves,
            recurring,
            budgets,
            lastReconciled);
    }

    public async Task<Result<ReconcileResult>> ApplyAsync(long userId, ReconcileRequest request, CancellationToken ct)
    {
        if (!await WalletBooks.CanUseAsync(db, userId, request.WalletId, ct))
            return Error.NotFound();

        var current = (await GetAsync(userId, request.WalletId, ct)).Value!;
        var changed = 0;

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var note = (await db.TextForAsync(userId, ct)).ReconcileNote;

        foreach (var change in request.Accounts ?? [])
        {
            if (current.Accounts.FirstOrDefault(a => a.Id == change.Id) is not { } account)
                return Error.Validation(t => t.AccountUnavailable);
            if (account.BalanceMinor == change.BalanceMinor)
                continue;

            if ((await accounts.ReconcileAsync(userId, change.Id, new ReconcileAccountRequest(change.BalanceMinor, note), ct)).Error is { } error)
                return error;
            changed++;
        }

        foreach (var added in request.NewAccounts ?? [])
        {
            var result = await accounts.CreateAsync(userId,
                new CreateAccountRequest(added.Name, added.Kind, added.Currency, added.BalanceMinor, request.WalletId), ct);
            if (result.Error is { } error)
                return error;
            changed++;
        }

        foreach (var change in request.Assets ?? [])
        {
            if (current.Assets.FirstOrDefault(a => a.Id == change.Id) is not { } asset)
                return Error.NotFound();
            if (asset.ValueMinor == change.ValueMinor)
                continue;

            if ((await capital.ValueAssetAsync(userId, change.Id, new ValueAssetRequest(change.ValueMinor), ct)).Error is { } error)
                return error;
            changed++;
        }

        foreach (var change in request.Liabilities ?? [])
        {
            if (current.Liabilities.FirstOrDefault(l => l.Id == change.Id) is not { } item)
                return Error.NotFound();
            if (item.BalanceMinor == change.BalanceMinor && (change.MonthlyPaymentMinor ?? item.MonthlyPaymentMinor) == item.MonthlyPaymentMinor)
                continue;

            var debt = await db.Liabilities.AsNoTracking().FirstAsync(l => l.Id == change.Id, ct);
            var result = await capital.UpdateLiabilityAsync(userId, change.Id,
                new UpdateLiabilityRequest(debt.Name, debt.Kind.ToString(), debt.AnnualRate, change.BalanceMinor, change.MonthlyPaymentMinor), ct);
            if (result.Error is { } error)
                return error;
            changed++;
        }

        foreach (var change in request.Reserves ?? [])
        {
            var reserve = await WalletBooks.VisibleReserves(db, userId).FirstOrDefaultAsync(r => r.Id == change.Id && r.WalletId == request.WalletId, ct);
            if (reserve is null)
                return Error.NotFound();
            if (Rules.ValidateAmount(change.AmountMinor) is { } amountError)
                return amountError;
            if (change.SavedMinor < 0 || change.SavedMinor > Rules.MaxAmountMinor)
                return Error.Validation(t => t.AmountInvalid);
            if (reserve.AmountMinor == change.AmountMinor && reserve.SavedMinor == change.SavedMinor)
                continue;

            reserve.AmountMinor = change.AmountMinor;
            reserve.SavedMinor = change.SavedMinor;
            changed++;
        }

        foreach (var change in request.Recurring ?? [])
        {
            var rule = await WalletBooks.VisibleRecurring(db, userId)
                .FirstOrDefaultAsync(r => r.Id == change.Id && r.WalletId == request.WalletId && r.LiabilityId == null, ct);
            if (rule is null)
                return Error.NotFound();
            if (Rules.ValidateAmount(change.AmountMinor) is { } amountError)
                return amountError;
            if (rule.AmountMinor == change.AmountMinor)
                continue;

            rule.AmountMinor = change.AmountMinor;
            changed++;
        }

        foreach (var change in request.Budgets ?? [])
        {
            var budget = await WalletBooks.VisibleBudgets(db, userId).FirstOrDefaultAsync(b => b.Id == change.Id && b.WalletId == request.WalletId, ct);
            if (budget is null)
                return Error.NotFound();
            if (Rules.ValidateAmount(change.AmountMinor) is { } amountError)
                return amountError;
            if (budget.AmountMinor == change.AmountMinor)
                continue;

            budget.AmountMinor = change.AmountMinor;

            // A new limit may be crossed again: its members may hear about it again.
            var key = NotificationLog.BudgetKey(budget.Id);
            var monthly = key + ":";
            await db.NotificationLogs
                .Where(x => x.Kind == NotificationKind.BudgetAlert && (x.Key == key || x.Key.StartsWith(monthly)))
                .ExecuteDeleteAsync(ct);
            changed++;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.LastReconciledAtUtc, now), ct);
        await db.SaveChangesAsync(ct);

        var book = await CapitalBook.LoadAsync(db, userId, request.WalletId, now, ct);
        await book.SnapshotAsync(db, now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        var display = await db.Users.Where(u => u.Id == userId).Select(u => u.DisplayCurrency).FirstAsync(ct);
        return new ReconcileResult(changed, book.NetWorthIn(display), display);
    }
}
