using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Accounts;
using ExpensesBot.Api.Services;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Api.Application;

/// <summary>
/// Accounts (personal and the user's wallets'), their balances and the transfers
/// between them. Entries recorded to an account in another currency are counted
/// in the account's currency at the rate of their day; balances are shown in the
/// display currency at today's rate, because a balance is what the money is worth now.
/// </summary>
public sealed class AccountService(ExpensesDbContext db, ExchangeRateProvider exchangeRates, TimeProvider clock)
{
    public async Task<AccountsResponse> GetAllAsync(long userId, string? currency, CancellationToken ct)
    {
        var target = Currencies.TryNormalize(currency, out var requested)
            ? requested
            : await db.Users.Where(u => u.Id == userId).Select(u => u.DisplayCurrency).FirstAsync(ct);

        var accounts = await WalletBooks.VisibleAccounts(db, userId)
            .AsNoTracking()
            .OrderBy(a => a.IsArchived)
            .ThenBy(a => a.WalletId)
            .ThenBy(a => a.Name)
            .ToListAsync(ct);

        var balances = await BalancesAsync(accounts, ct);
        var today = await exchangeRates.GetAsync(ct);

        var responses = accounts
            .Select(a => ToResponse(a, balances[a.Id], today.Convert(balances[a.Id], a.Currency, target) ?? 0))
            .ToList();

        return new AccountsResponse(
            responses,
            responses.Where(a => !a.IsArchived).Sum(a => a.DisplayBalanceMinor),
            target,
            today.IsFallback && accounts.Any(a => a.Currency != target));
    }

    public async Task<Result<AccountResponse>> CreateAsync(long userId, CreateAccountRequest request, CancellationToken ct)
    {
        if (ValidateName(request.Name, out var name) is { } nameError)
            return nameError;

        if (!TryParseKind(request.Kind, out var kind))
            return Error.Validation(t => t.UnknownAccountKind);

        if (Rules.ValidateCurrency(request.Currency, out var currency) is { } currencyError)
            return currencyError;

        if (!await WalletBooks.CanUseAsync(db, userId, request.WalletId, ct))
            return Error.NotFound();

        if (ValidateCardSuffix(request.CardSuffix, out var cardSuffix) is { } cardError)
            return cardError;

        var account = new Account
        {
            UserId = userId,
            WalletId = request.WalletId,
            Name = name,
            Kind = kind,
            Currency = currency,
            OpeningBalanceMinor = request.OpeningBalanceMinor,
            CardSuffix = cardSuffix,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime
        };

        db.Accounts.Add(account);
        await db.SaveChangesAsync(ct);

        return await ResponseAsync(userId, account, ct);
    }

    public async Task<Result<AccountResponse>> UpdateAsync(long userId, long id, UpdateAccountRequest request, CancellationToken ct)
    {
        var account = await WalletBooks.VisibleAccounts(db, userId).FirstOrDefaultAsync(a => a.Id == id, ct);
        if (account is null)
            return Error.NotFound();

        if (ValidateName(request.Name, out var name) is { } nameError)
            return nameError;

        if (!TryParseKind(request.Kind, out var kind))
            return Error.Validation(t => t.UnknownAccountKind);

        if (ValidateCardSuffix(request.CardSuffix, out var cardSuffix) is { } cardError)
            return cardError;

        account.Name = name;
        account.Kind = kind;
        account.OpeningBalanceMinor = request.OpeningBalanceMinor;
        account.IsArchived = request.IsArchived;
        account.CardSuffix = cardSuffix;
        await db.SaveChangesAsync(ct);

        return await ResponseAsync(userId, account, ct);
    }

    /// <summary>Entries keep existing without an account; transfers keep their other side.</summary>
    public async Task<Result> DeleteAsync(long userId, long id, CancellationToken ct)
    {
        var deleted = await WalletBooks.VisibleAccounts(db, userId).Where(a => a.Id == id).ExecuteDeleteAsync(ct);
        return deleted == 0 ? Error.NotFound() : Result.Success();
    }

    /// <summary>Records the difference between the actual and the counted balance as a correction.</summary>
    /// <summary>
    /// The balance at the end of each day from <paramref name="from"/> to <paramref name="to"/>
    /// (the last 90 days by default; a single day answers "how much was there on the 1st").
    /// </summary>
    public async Task<Result<AccountHistoryResponse>> GetHistoryAsync(long userId, long id, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var account = await WalletBooks.VisibleAccounts(db, userId).AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct);
        if (account is null)
            return Error.NotFound();

        var now = clock.GetUtcNow().UtcDateTime;
        var last = to ?? DateOnly.FromDateTime(now);
        var first = from ?? last.AddDays(-89);
        if (first > last)
            return Error.Validation(t => t.EndBeforeStart);

        if (last.DayNumber - first.DayNumber >= AccountHistory.MaxDays)
            first = last.AddDays(-(AccountHistory.MaxDays - 1));

        var days = await AccountHistory.DailyAsync(db, account, first, last, now, ct);
        return new AccountHistoryResponse(
            account.Id,
            account.Currency,
            days.Select(d => new AccountBalancePoint(d.Date, d.BalanceMinor)).ToList(),
            days.Min(d => d.BalanceMinor),
            days.Max(d => d.BalanceMinor));
    }

    public async Task<Result<AccountResponse>> ReconcileAsync(long userId, long id, ReconcileAccountRequest request, CancellationToken ct)
    {
        var account = await WalletBooks.VisibleAccounts(db, userId).FirstOrDefaultAsync(a => a.Id == id, ct);
        if (account is null)
            return Error.NotFound();

        if (ValidateNote(request.Note, out var note) is { } noteError)
            return noteError;

        var balance = (await BalancesAsync([account], ct))[account.Id];
        var difference = request.BalanceMinor - balance;

        if (difference != 0)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            db.Transfers.Add(new Transfer
            {
                UserId = userId,
                FromAccountId = difference < 0 ? account.Id : null,
                ToAccountId = difference > 0 ? account.Id : null,
                FromAmountMinor = Math.Abs(difference),
                ToAmountMinor = Math.Abs(difference),
                Note = note,
                OccurredAtUtc = now,
                CreatedAtUtc = now
            });
            await db.SaveChangesAsync(ct);
        }

        return await ResponseAsync(userId, account, ct);
    }

    public async Task<Result<TransferResponse>> CreateTransferAsync(long userId, CreateTransferRequest request, CancellationToken ct)
    {
        if (request.FromAccountId == request.ToAccountId)
            return Error.Validation(t => t.TransferToSameAccount);

        if (Rules.ValidateAmount(request.FromAmountMinor) is { } amountError)
            return amountError;

        if (request.ToAmountMinor is { } toAmount && Rules.ValidateAmount(toAmount) is { } toAmountError)
            return toAmountError;

        if (ValidateNote(request.Note, out var note) is { } noteError)
            return noteError;

        var accounts = await WalletBooks.VisibleAccounts(db, userId)
            .AsNoTracking()
            .Where(a => (a.Id == request.FromAccountId || a.Id == request.ToAccountId) && !a.IsArchived)
            .ToDictionaryAsync(a => a.Id, ct);

        if (!accounts.TryGetValue(request.FromAccountId, out var from) || !accounts.TryGetValue(request.ToAccountId, out var to))
            return Error.Validation(t => t.AccountUnavailable);

        var now = clock.GetUtcNow().UtcDateTime;
        var occurredAt = Rules.ToUtc(request.OccurredAtUtc) ?? now;

        // An exchange without the received amount: the central bank's rate of that day.
        var received = request.ToAmountMinor;
        if (received is null)
        {
            var rates = await RateHistory.LoadForAsync(db, [occurredAt], now, ct);
            received = rates.ConvertOrZero(request.FromAmountMinor, from.Currency, to.Currency, occurredAt);
        }

        var transfer = new Transfer
        {
            UserId = userId,
            FromAccountId = from.Id,
            ToAccountId = to.Id,
            FromAmountMinor = request.FromAmountMinor,
            ToAmountMinor = received.Value,
            Note = note,
            OccurredAtUtc = occurredAt,
            CreatedAtUtc = now
        };

        db.Transfers.Add(transfer);
        await db.SaveChangesAsync(ct);

        return ToResponse(transfer);
    }

    /// <summary>Transfers and corrections touching the user's accounts, newest first.</summary>
    public async Task<List<TransferResponse>> GetTransfersAsync(long userId, long? accountId, int limit, CancellationToken ct)
    {
        var visible = WalletBooks.VisibleAccounts(db, userId).Select(a => a.Id);

        var query = db.Transfers.AsNoTracking().Where(t =>
            (t.FromAccountId != null && visible.Contains(t.FromAccountId.Value)) ||
            (t.ToAccountId != null && visible.Contains(t.ToAccountId.Value)));

        if (accountId is { } id)
            query = query.Where(t => t.FromAccountId == id || t.ToAccountId == id);

        var transfers = await query
            .OrderByDescending(t => t.OccurredAtUtc)
            .ThenByDescending(t => t.Id)
            .Take(Math.Clamp(limit, 1, 100))
            .ToListAsync(ct);

        return transfers.Select(ToResponse).ToList();
    }

    public async Task<Result> DeleteTransferAsync(long userId, long id, CancellationToken ct)
    {
        var visible = WalletBooks.VisibleAccounts(db, userId).Select(a => a.Id);

        var deleted = await db.Transfers
            .Where(t => t.Id == id &&
                        (t.UserId == userId ||
                         (t.FromAccountId != null && visible.Contains(t.FromAccountId.Value)) ||
                         (t.ToAccountId != null && visible.Contains(t.ToAccountId.Value))))
            .ExecuteDeleteAsync(ct);

        return deleted == 0 ? Error.NotFound() : Result.Success();
    }

    /// <summary>Current balances in each account's own currency.</summary>
    private Task<Dictionary<long, long>> BalancesAsync(IReadOnlyCollection<Account> accounts, CancellationToken ct) =>
        AccountBalances.ComputeAsync(db, accounts, clock.GetUtcNow().UtcDateTime, ct);

    /// <summary>One account as <paramref name="userId"/> sees it: the display balance is in their currency, not the creator's.</summary>
    private async Task<AccountResponse> ResponseAsync(long userId, Account account, CancellationToken ct)
    {
        var balance = (await BalancesAsync([account], ct))[account.Id];
        var display = await db.Users.Where(u => u.Id == userId).Select(u => u.DisplayCurrency).FirstAsync(ct);
        var today = await exchangeRates.GetAsync(ct);
        return ToResponse(account, balance, today.Convert(balance, account.Currency, display) ?? 0);
    }

    private static AccountResponse ToResponse(Account account, long balance, long displayBalance) =>
        new(account.Id, account.Name, account.Kind.ToString().ToLowerInvariant(), account.Currency,
            account.OpeningBalanceMinor, balance, displayBalance, account.IsArchived, account.WalletId, account.CardSuffix);

    /// <summary>Four digits, or nothing.</summary>
    private static Error? ValidateCardSuffix(string? input, out string? suffix)
    {
        suffix = string.IsNullOrWhiteSpace(input) ? null : input.Trim().TrimStart('*');
        return suffix is null || (suffix.Length == 4 && suffix.All(char.IsAsciiDigit))
            ? null
            : Error.Validation(t => t.CardSuffixInvalid);
    }

    private static TransferResponse ToResponse(Transfer t) =>
        new(t.Id, t.FromAccountId, t.ToAccountId, t.FromAmountMinor, t.ToAmountMinor, t.Note, t.OccurredAtUtc);

    private static bool TryParseKind(string? value, out AccountKind kind)
    {
        kind = AccountKind.Card;
        return value is null ||
               (Enum.TryParse(value, ignoreCase: true, out kind) && Enum.IsDefined(kind));
    }

    private static Error? ValidateName(string? input, out string name)
    {
        name = input?.Trim() ?? string.Empty;
        return name.Length is 0 or > Account.MaxNameLength
            ? Error.Validation(t => t.NameLength(Account.MaxNameLength))
            : null;
    }

    private static Error? ValidateNote(string? input, out string? note)
    {
        note = string.IsNullOrWhiteSpace(input) ? null : input.Trim();
        return note is { Length: > Transfer.MaxNoteLength }
            ? Error.Validation(t => t.NoteTooLong(Transfer.MaxNoteLength))
            : null;
    }
}
