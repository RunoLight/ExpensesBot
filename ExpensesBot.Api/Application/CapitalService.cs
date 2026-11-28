using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Capital;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Api.Application;

/// <summary>
/// Capital: what a book owns (accounts, assets) and owes (mortgages, loans, cards), its net
/// worth and how that changed month by month. A debt's monthly payment is a regular payment
/// in the plan; each payment lowers the balance by its principal part, and early repayments
/// shorten the term or lower the payment.
/// </summary>
public sealed class CapitalService(ExpensesDbContext db, TimeProvider clock)
{
    /// <summary>Months of history drawn on the capital screen.</summary>
    public const int HistoryMonths = 24;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private DateOnly Today => DateOnly.FromDateTime(Now);

    // Overview

    public async Task<Result<CapitalResponse>> GetAsync(long userId, long? walletId, string? currency, CancellationToken ct)
    {
        if (!await WalletBooks.CanUseAsync(db, userId, walletId, ct))
            return Error.NotFound();

        var now = Now;
        var target = Currencies.TryNormalize(currency, out var requested)
            ? requested
            : await db.Users.Where(u => u.Id == userId).Select(u => u.DisplayCurrency).FirstAsync(ct);

        var book = await CapitalBook.LoadAsync(db, userId, walletId, now, ct);

        // Looking at the capital keeps this month's point of the history current.
        await book.SnapshotAsync(db, now, ct);
        await db.SaveChangesAsync(ct);

        var payments = await PaymentRulesAsync(book.Liabilities.Select(l => l.Id).ToList(), ct);
        var history = await HistoryAsync(book.BookKey, target, now, ct);

        var usesFallback = book.Rates.IsFallback &&
                           (book.Accounts.Any(a => a.Account.Currency != target) ||
                            book.Assets.Any(a => a.Asset.Currency != target) ||
                            book.Liabilities.Any(l => l.Currency != target));

        return new CapitalResponse(
            target,
            book.AccountsIn(target),
            book.AssetsIn(target),
            book.LiabilitiesIn(target),
            book.NetWorthIn(target),
            book.Liabilities.Sum(l => book.Rates.Convert(l.MonthlyPaymentMinor, l.Currency, target) ?? 0),
            book.Assets.OrderBy(a => a.Asset.Kind).ThenBy(a => a.Asset.Name)
                .Select(a => ToResponse(a.Asset, a.Latest, a.Previous, book.Rates, target)).ToList(),
            book.Liabilities.OrderBy(l => l.Kind).ThenBy(l => l.Name)
                .Select(l => ToResponse(l, payments.GetValueOrDefault(l.Id), book.Rates, target)).ToList(),
            history,
            usesFallback);
    }

    /// <summary>The month-end net worth of a book, converted at each month's own rate.</summary>
    public async Task<List<NetWorthPoint>> HistoryAsync(string bookKey, string currency, DateTime now, CancellationToken ct)
    {
        var since = new DateOnly(now.Year, now.Month, 1).AddMonths(-(HistoryMonths - 1));
        var snapshots = await db.NetWorthSnapshots.AsNoTracking()
            .Where(s => s.BookKey == bookKey && s.Month >= since)
            .OrderBy(s => s.Month)
            .ToListAsync(ct);

        var rates = await RateHistory.LoadForAsync(db, snapshots.Select(s => s.UpdatedAtUtc), now, ct);

        return snapshots.Select(s =>
        {
            long Convert(long minor) => rates.ConvertOrZero(minor, Currencies.Default, currency, s.UpdatedAtUtc);
            var accounts = Convert(s.AccountsMinor);
            var assets = Convert(s.AssetsMinor);
            var liabilities = Convert(s.LiabilitiesMinor);
            return new NetWorthPoint(s.Month, accounts, assets, liabilities, accounts + assets - liabilities);
        }).ToList();
    }

    /// <summary>Refreshes this month's snapshot after a change, so the history follows at once.</summary>
    private async Task SnapshotAsync(long userId, long? walletId, CancellationToken ct)
    {
        var book = await CapitalBook.LoadAsync(db, userId, walletId, Now, ct);
        await book.SnapshotAsync(db, Now, ct);
        await db.SaveChangesAsync(ct);
    }

    // Assets

    public async Task<Result<AssetResponse>> CreateAssetAsync(long userId, CreateAssetRequest request, CancellationToken ct)
    {
        if (ValidateName(request.Name, Asset.MaxNameLength, out var name) is { } nameError)
            return nameError;

        if (!TryParse(request.Kind, AssetKind.Other, out AssetKind kind))
            return Error.Validation(t => t.UnknownAssetKind);

        if (Rules.ValidateCurrency(request.Currency, out var currency) is { } currencyError)
            return currencyError;

        if (ValidateValue(request.ValueMinor) is { } valueError)
            return valueError;

        if (!await WalletBooks.CanUseAsync(db, userId, request.WalletId, ct))
            return Error.NotFound();

        var asset = new Asset
        {
            UserId = userId,
            WalletId = request.WalletId,
            Name = name,
            Kind = kind,
            Currency = currency,
            CreatedAtUtc = Now,
            Valuations = [new AssetValuation { Date = request.Date ?? Today, ValueMinor = request.ValueMinor }]
        };

        db.Assets.Add(asset);
        await db.SaveChangesAsync(ct);
        await SnapshotAsync(userId, asset.WalletId, ct);

        return await AssetResponseAsync(userId, asset.Id, ct);
    }

    public async Task<Result<AssetResponse>> UpdateAssetAsync(long userId, long id, UpdateAssetRequest request, CancellationToken ct)
    {
        var asset = await VisibleAssets(userId).FirstOrDefaultAsync(a => a.Id == id, ct);
        if (asset is null)
            return Error.NotFound();

        if (ValidateName(request.Name, Asset.MaxNameLength, out var name) is { } nameError)
            return nameError;

        if (!TryParse(request.Kind, asset.Kind, out AssetKind kind))
            return Error.Validation(t => t.UnknownAssetKind);

        asset.Name = name;
        asset.Kind = kind;
        asset.IsArchived = request.IsArchived;
        await db.SaveChangesAsync(ct);
        await SnapshotAsync(userId, asset.WalletId, ct);

        return await AssetResponseAsync(userId, id, ct);
    }

    /// <summary>What the asset is worth now (or was on a day): a valuation on the same day is replaced.</summary>
    public async Task<Result<AssetResponse>> ValueAssetAsync(long userId, long id, ValueAssetRequest request, CancellationToken ct)
    {
        var asset = await VisibleAssets(userId).Include(a => a.Valuations).FirstOrDefaultAsync(a => a.Id == id, ct);
        if (asset is null)
            return Error.NotFound();

        if (ValidateValue(request.ValueMinor) is { } valueError)
            return valueError;

        if (request.Note is { Length: > AssetValuation.MaxNoteLength })
            return Error.Validation(t => t.NoteTooLong(AssetValuation.MaxNoteLength));

        var date = request.Date ?? Today;
        var valuation = asset.Valuations.FirstOrDefault(v => v.Date == date);
        if (valuation is null)
        {
            valuation = new AssetValuation { Date = date };
            asset.Valuations.Add(valuation);
        }

        valuation.ValueMinor = request.ValueMinor;
        valuation.Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        await db.SaveChangesAsync(ct);
        await SnapshotAsync(userId, asset.WalletId, ct);

        return await AssetResponseAsync(userId, id, ct);
    }

    public async Task<Result<List<AssetValuationResponse>>> GetValuationsAsync(long userId, long id, CancellationToken ct)
    {
        if (!await VisibleAssets(userId).AnyAsync(a => a.Id == id, ct))
            return Error.NotFound();

        return await db.AssetValuations.AsNoTracking()
            .Where(v => v.AssetId == id)
            .OrderByDescending(v => v.Date)
            .Select(v => new AssetValuationResponse(v.Id, v.Date, v.ValueMinor, v.Note))
            .ToListAsync(ct);
    }

    public async Task<Result> DeleteAssetAsync(long userId, long id, CancellationToken ct)
    {
        var asset = await VisibleAssets(userId).AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct);
        if (asset is null)
            return Error.NotFound();

        await db.Assets.Where(a => a.Id == id).ExecuteDeleteAsync(ct);
        await SnapshotAsync(userId, asset.WalletId, ct);
        return Result.Success();
    }

    private IQueryable<Asset> VisibleAssets(long userId) =>
        db.Assets.Where(x =>
            (x.WalletId == null && x.UserId == userId) ||
            (x.WalletId != null && db.WalletMembers.Any(m => m.WalletId == x.WalletId && m.UserId == userId)));

    private async Task<AssetResponse> AssetResponseAsync(long userId, long id, CancellationToken ct)
    {
        var asset = await db.Assets.AsNoTracking().Include(a => a.Valuations).FirstAsync(a => a.Id == id, ct);
        var latest = asset.Valuations.OrderByDescending(v => v.Date).Take(2).ToList();
        var (rates, display) = await DisplayAsync(userId, ct);
        return ToResponse(asset, latest.ElementAtOrDefault(0), latest.ElementAtOrDefault(1), rates, display);
    }

    private static AssetResponse ToResponse(Asset a, AssetValuation? latest, AssetValuation? previous, ExchangeRateTable rates, string display)
    {
        var value = latest?.ValueMinor ?? 0;
        return new AssetResponse(
            a.Id, a.Name, a.Kind.ToString().ToLowerInvariant(), a.Currency, value,
            rates.Convert(value, a.Currency, display) ?? 0,
            latest?.Date,
            previous is null ? null : value - previous.ValueMinor,
            a.IsArchived, a.WalletId);
    }

    // Liabilities

    public async Task<Result<LiabilityResponse>> CreateLiabilityAsync(long userId, CreateLiabilityRequest request, CancellationToken ct)
    {
        if (ValidateName(request.Name, Liability.MaxNameLength, out var name) is { } nameError)
            return nameError;

        if (!TryParse(request.Kind, LiabilityKind.Loan, out LiabilityKind kind))
            return Error.Validation(t => t.UnknownLiabilityKind);

        if (Rules.ValidateCurrency(request.Currency, out var currency) is { } currencyError)
            return currencyError;

        if (Rules.ValidateAmount(request.PrincipalMinor) is { } principalError)
            return principalError;

        if (ValidateRate(request.AnnualRate) is { } rateError)
            return rateError;

        if (request.TermMonths is < 0 or > LoanMath.MaxPayments)
            return Error.Validation(t => t.LiabilityTermInvalid(LoanMath.MaxPayments));

        if (request.FirstPaymentDate == default)
            return Error.Validation(t => t.RecurringStartInvalid);

        if (!await WalletBooks.CanUseAsync(db, userId, request.WalletId, ct))
            return Error.NotFound();

        var payment = request.MonthlyPaymentMinor ?? LoanMath.Payment(request.PrincipalMinor, request.AnnualRate, request.TermMonths);
        if (payment < 0 || payment > Rules.MaxAmountMinor)
            return Error.Validation(t => t.AmountInvalid);

        // Payments whose day has passed are made: a loan taken a year ago owes what is left after them.
        var today = Today;
        var paid = request.FirstPaymentDate < today
            ? Math.Min(request.TermMonths > 0 ? request.TermMonths : int.MaxValue,
                PaymentSchedule.IndexOf(RecurrencePattern.Monthly, request.FirstPaymentDate, today.AddDays(-1)) + 1)
            : 0;

        var balance = request.BalanceMinor ?? LoanMath.BalanceAfter(request.PrincipalMinor, request.AnnualRate, payment, paid);
        if (balance < 0 || balance > Rules.MaxAmountMinor)
            return Error.Validation(t => t.AmountInvalid);

        var liability = new Liability
        {
            UserId = userId,
            WalletId = request.WalletId,
            Name = name,
            Kind = kind,
            Currency = currency,
            PrincipalMinor = request.PrincipalMinor,
            AnnualRate = request.AnnualRate,
            TermMonths = request.TermMonths,
            FirstPaymentDate = request.FirstPaymentDate,
            MonthlyPaymentMinor = payment,
            BalanceMinor = balance,
            BalanceDate = today,
            IsClosed = balance == 0,
            CreatedAtUtc = Now
        };

        db.Liabilities.Add(liability);

        if (request.AddPayment && payment > 0 && balance > 0)
        {
            if (request.AccountId is { } accountId &&
                !await WalletBooks.VisibleAccounts(db, userId).AnyAsync(a => a.Id == accountId && !a.IsArchived, ct))
                return Error.Validation(t => t.AccountUnavailable);

            Category? category;
            if (request.CategoryId is { } categoryId)
            {
                category = await WalletBooks.CategoriesOf(db, userId, request.WalletId)
                    .FirstOrDefaultAsync(c => c.Id == categoryId && !c.IsArchived, ct);
                if (category is null)
                    return Error.Validation(t => t.CategoryNotFound);
            }
            else
            {
                category = new Category { UserId = userId, WalletId = request.WalletId, Name = name, Icon = kind == LiabilityKind.Mortgage ? "🏠" : "🏦" };
                db.Categories.Add(category);
            }

            var rule = new RecurringTransaction
            {
                UserId = userId,
                WalletId = request.WalletId,
                Category = category,
                AccountId = request.AccountId,
                Liability = liability,
                Type = TransactionType.Expense,
                AmountMinor = payment,
                Currency = currency,
                Note = name,
                Pattern = RecurrencePattern.Monthly,
                StartDate = request.FirstPaymentDate,
                NextRunDate = PaymentSchedule.FirstOnOrAfter(RecurrencePattern.Monthly, request.FirstPaymentDate, today),
                TimesExecuted = paid,
                IsActive = true
            };
            rule.MaxOccurrences = PaymentsTotal(rule, liability);
            db.RecurringTransactions.Add(rule);
        }

        await db.SaveChangesAsync(ct);
        await SnapshotAsync(userId, liability.WalletId, ct);

        return await LiabilityResponseAsync(userId, liability.Id, ct);
    }

    /// <summary>
    /// Renames, changes the rate, or takes the balance and payment from the bank: the payment
    /// stays (unless given) and the number of payments left is recounted.
    /// </summary>
    public async Task<Result<LiabilityResponse>> UpdateLiabilityAsync(long userId, long id, UpdateLiabilityRequest request, CancellationToken ct)
    {
        var liability = await VisibleLiabilities(userId).FirstOrDefaultAsync(l => l.Id == id, ct);
        if (liability is null)
            return Error.NotFound();

        if (ValidateName(request.Name, Liability.MaxNameLength, out var name) is { } nameError)
            return nameError;

        if (!TryParse(request.Kind, liability.Kind, out LiabilityKind kind))
            return Error.Validation(t => t.UnknownLiabilityKind);

        if (ValidateRate(request.AnnualRate) is { } rateError)
            return rateError;

        if (request.BalanceMinor is < 0 or > Rules.MaxAmountMinor || request.MonthlyPaymentMinor is < 0 or > Rules.MaxAmountMinor)
            return Error.Validation(t => t.AmountInvalid);

        liability.Name = name;
        liability.Kind = kind;
        liability.AnnualRate = request.AnnualRate;

        if (request.BalanceMinor is { } balance && balance != liability.BalanceMinor)
        {
            liability.BalanceMinor = balance;
            liability.BalanceDate = Today;
        }

        if (request.MonthlyPaymentMinor is { } payment)
            liability.MonthlyPaymentMinor = payment;

        liability.IsClosed = request.IsClosed || liability.BalanceMinor == 0;

        await SyncRuleAsync(liability, ct);
        await db.SaveChangesAsync(ct);
        await SnapshotAsync(userId, liability.WalletId, ct);

        return await LiabilityResponseAsync(userId, id, ct);
    }

    /// <summary>
    /// Pays part of the debt ahead of time. "term" keeps the payment and ends sooner; "payment"
    /// keeps the end and lowers the payment. With an account the money is recorded as leaving it
    /// (a transfer out, not an expense: paying a debt down isn't spending).
    /// </summary>
    public async Task<Result<LiabilityResponse>> RepayAsync(long userId, long id, RepayLiabilityRequest request, CancellationToken ct)
    {
        var liability = await VisibleLiabilities(userId).FirstOrDefaultAsync(l => l.Id == id, ct);
        if (liability is null)
            return Error.NotFound();

        if (liability.IsClosed)
            return Error.Conflict(t => t.LiabilityClosed);

        if (Rules.ValidateAmount(request.AmountMinor) is { } amountError)
            return amountError;

        if (request.Mode is not (null or "term" or "payment"))
            return Error.Validation(t => t.RepayModeUnknown);

        // The rule may have paused (its count ran out before the balance did): it's still this debt's payment.
        var rule = await db.RecurringTransactions.OrderByDescending(r => r.IsActive)
            .FirstOrDefaultAsync(r => r.LiabilityId == id, ct);
        var paymentsLeftBefore = rule is null ? null : RemainingOf(rule);

        var now = Now;
        if (request.FromAccountId is { } fromId)
        {
            var account = await WalletBooks.VisibleAccounts(db, userId).AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == fromId && !a.IsArchived, ct);
            if (account is null)
                return Error.Validation(t => t.AccountUnavailable);

            var rates = await RateHistory.LoadForAsync(db, [now], now, ct);
            db.Transfers.Add(new Transfer
            {
                UserId = userId,
                FromAccountId = fromId,
                FromAmountMinor = rates.ConvertOrZero(request.AmountMinor, liability.Currency, account.Currency, now),
                ToAmountMinor = rates.ConvertOrZero(request.AmountMinor, liability.Currency, account.Currency, now),
                Note = (await db.TextForAsync(userId, ct)).EarlyRepaymentNote(liability.Name),
                OccurredAtUtc = now,
                CreatedAtUtc = now
            });
        }

        liability.BalanceMinor = Math.Max(0, liability.BalanceMinor - request.AmountMinor);
        liability.BalanceDate = Today;

        if (liability.BalanceMinor == 0)
            liability.IsClosed = true;
        else if (request.Mode == "payment" && paymentsLeftBefore is > 0)
            liability.MonthlyPaymentMinor = LoanMath.Payment(liability.BalanceMinor, liability.AnnualRate, paymentsLeftBefore.Value);

        await SyncRuleAsync(liability, ct);
        await db.SaveChangesAsync(ct);
        await SnapshotAsync(userId, liability.WalletId, ct);

        return await LiabilityResponseAsync(userId, id, ct);
    }

    public async Task<Result<LiabilityScheduleResponse>> GetScheduleAsync(long userId, long id, CancellationToken ct)
    {
        var liability = await VisibleLiabilities(userId).AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, ct);
        if (liability is null)
            return Error.NotFound();

        var rule = await db.RecurringTransactions.AsNoTracking().FirstOrDefaultAsync(r => r.LiabilityId == id, ct);
        var next = NextPayment(liability, rule);

        var rows = liability.IsClosed || next is null
            ? []
            : LoanMath.Schedule(liability.BalanceMinor, liability.AnnualRate, liability.MonthlyPaymentMinor,
                rule?.StartDate ?? liability.FirstPaymentDate, next.Value);

        return new LiabilityScheduleResponse(
            rows.Select(r => new LiabilityScheduleRow(r.Date, r.Payment, r.Interest, r.Principal, r.BalanceAfter)).ToList(),
            rows.Sum(r => r.Interest),
            liability.Currency);
    }

    /// <summary>The debt and its regular payment go; the entries already recorded stay.</summary>
    public async Task<Result> DeleteLiabilityAsync(long userId, long id, CancellationToken ct)
    {
        var liability = await VisibleLiabilities(userId).AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, ct);
        if (liability is null)
            return Error.NotFound();

        await db.RecurringTransactions.Where(r => r.LiabilityId == id).ExecuteDeleteAsync(ct);
        await db.Liabilities.Where(l => l.Id == id).ExecuteDeleteAsync(ct);
        await SnapshotAsync(userId, liability.WalletId, ct);
        return Result.Success();
    }

    private IQueryable<Liability> VisibleLiabilities(long userId) =>
        db.Liabilities.Where(x =>
            (x.WalletId == null && x.UserId == userId) ||
            (x.WalletId != null && db.WalletMembers.Any(m => m.WalletId == x.WalletId && m.UserId == userId)));

    /// <summary>The regular payment follows the debt: its amount, how many payments are left, stopped once repaid.</summary>
    private async Task SyncRuleAsync(Liability liability, CancellationToken ct)
    {
        var rule = await db.RecurringTransactions.OrderByDescending(r => r.IsActive)
            .FirstOrDefaultAsync(r => r.LiabilityId == liability.Id, ct);
        if (rule is null)
            return;

        if (liability.IsClosed || liability.MonthlyPaymentMinor == 0)
        {
            rule.IsActive = false;
            return;
        }

        // An open debt with a payment keeps being paid, even if the rule had stopped
        // (a balance corrected upwards after the last counted payment).
        rule.AmountMinor = liability.MonthlyPaymentMinor;
        rule.MaxOccurrences = PaymentsTotal(rule, liability);
        rule.EndDate = null;
        rule.IsActive = true;
    }

    /// <summary>All the payments of the rule: those made plus those still needed for the balance (null if they never repay it).</summary>
    private static int? PaymentsTotal(RecurringTransaction rule, Liability liability) =>
        LoanMath.PaymentsLeft(liability.BalanceMinor, liability.AnnualRate, liability.MonthlyPaymentMinor) is { } left
            ? Math.Max(1, rule.TimesExecuted + left)
            : null;

    private static int? RemainingOf(RecurringTransaction rule) =>
        rule.MaxOccurrences is { } max ? Math.Max(0, max - rule.TimesExecuted) : null;

    private static DateOnly? NextPayment(Liability liability, RecurringTransaction? rule) =>
        liability.IsClosed || liability.MonthlyPaymentMinor == 0 ? null
        : rule is { IsActive: true } ? rule.NextRunDate
        : null;

    private async Task<Dictionary<long, RecurringTransaction>> PaymentRulesAsync(List<long> liabilityIds, CancellationToken ct) =>
        (await db.RecurringTransactions.AsNoTracking()
            .Where(r => r.LiabilityId != null && liabilityIds.Contains(r.LiabilityId.Value))
            .ToListAsync(ct))
        .GroupBy(r => r.LiabilityId!.Value)
        .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.IsActive).First());

    private async Task<LiabilityResponse> LiabilityResponseAsync(long userId, long id, CancellationToken ct)
    {
        var liability = await db.Liabilities.AsNoTracking().FirstAsync(l => l.Id == id, ct);
        var rules = await PaymentRulesAsync([id], ct);
        var (rates, display) = await DisplayAsync(userId, ct);
        return ToResponse(liability, rules.GetValueOrDefault(id), rates, display);
    }

    private static LiabilityResponse ToResponse(Liability l, RecurringTransaction? rule, ExchangeRateTable rates, string display)
    {
        var next = NextPayment(l, rule);
        var left = l.IsClosed ? 0 : LoanMath.PaymentsLeft(l.BalanceMinor, l.AnnualRate, l.MonthlyPaymentMinor);
        // Counted along the rule's own schedule, so a payment day of the 31st stays at the month's end.
        DateOnly? payoff = next is { } n && left is > 0
            ? rule is not null
                ? PaymentSchedule.Occurrence(RecurrencePattern.Monthly, rule.StartDate,
                    PaymentSchedule.IndexOf(RecurrencePattern.Monthly, rule.StartDate, n, rule.Interval) + left.Value - 1, rule.Interval)
                : PaymentSchedule.Occurrence(RecurrencePattern.Monthly, n, left.Value - 1)
            : null;

        return new LiabilityResponse(
            l.Id, l.Name, l.Kind.ToString().ToLowerInvariant(), l.Currency, l.PrincipalMinor, l.AnnualRate, l.TermMonths,
            l.FirstPaymentDate, l.MonthlyPaymentMinor, l.BalanceMinor,
            rates.Convert(l.BalanceMinor, l.Currency, display) ?? 0,
            l.BalanceDate,
            l.PrincipalMinor > 0 ? Math.Clamp(100.0 * (l.PrincipalMinor - l.BalanceMinor) / l.PrincipalMinor, 0, 100) : 0,
            next, left, payoff, rule?.Id, rule?.AccountId, l.IsClosed, l.WalletId);
    }

    // Shared

    private async Task<(ExchangeRateTable Rates, string Display)> DisplayAsync(long userId, CancellationToken ct)
    {
        var now = Now;
        var display = await db.Users.Where(u => u.Id == userId).Select(u => u.DisplayCurrency).FirstAsync(ct);
        return ((await RateHistory.LoadForAsync(db, [now], now, ct)).At(now), display);
    }

    private static bool TryParse<T>(string? value, T fallback, out T result) where T : struct, Enum
    {
        result = fallback;
        return value is null || (Enum.TryParse(value, ignoreCase: true, out result) && Enum.IsDefined(result));
    }

    private static Error? ValidateName(string? input, int max, out string name)
    {
        name = input?.Trim() ?? string.Empty;
        return name.Length is 0 || name.Length > max ? Error.Validation(t => t.NameLength(max)) : null;
    }

    private static Error? ValidateValue(long valueMinor) =>
        valueMinor < 0 || valueMinor > Rules.MaxAmountMinor ? Error.Validation(t => t.AmountInvalid) : null;

    private static Error? ValidateRate(decimal rate) =>
        rate < 0 || rate > Liability.MaxAnnualRate ? Error.Validation(t => t.RateInvalid(Liability.MaxAnnualRate)) : null;
}
