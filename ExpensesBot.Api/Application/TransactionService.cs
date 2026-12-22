using System.Globalization;
using System.Text;
using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Transactions;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using ExpensesBot.ServiceDefaults;
using Microsoft.EntityFrameworkCore;
using ContractTransactionType = ExpensesBot.Api.Contracts.Transactions.TransactionType;
using EntityTransactionType = ExpensesBot.Data.Entities.TransactionType;

namespace ExpensesBot.Api.Application;

public sealed class TransactionService(ExpensesDbContext db, TimeProvider clock)
{
    public const int MaxBulkSize = 100;

    public const int MaxPageSize = 100;

    /// <summary>
    /// One page of the history, filtered and sorted in the database: the user's
    /// own transactions, or with <paramref name="walletId"/> every member's
    /// transactions in that wallet (null when the user isn't a member). With a
    /// <paramref name="currency"/>, foreign amounts also come converted into it
    /// at the rate of the transaction's day.
    /// </summary>
    public async Task<List<TransactionResponse>?> GetPageAsync(
        long userId, TransactionQuery filter, int limit, int offset, CancellationToken ct,
        string? currency = null, long? walletId = null)
    {
        if (walletId is { } id && !await db.WalletMembers.AnyAsync(m => m.WalletId == id && m.UserId == userId, ct))
            return null;

        var query = db.Transactions.AsNoTracking();
        query = walletId is { } wallet
            ? query.Where(x => x.WalletId == wallet)
            : query.Where(x => x.UserId == userId);

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var search = filter.Search.Trim().ToLowerInvariant();
            query = query.Where(x =>
                (x.Note != null && ExpensesDbContext.Fold(x.Note)!.Contains(search)) ||
                (x.Category != null && ExpensesDbContext.Fold(x.Category.Name)!.Contains(search)));
        }

        if (filter.CategoryId is { } categoryId)
            query = query.Where(x => x.CategoryId == categoryId);

        if (filter.TagIds is { Count: > 0 } tagIds)
            query = query.Where(x => x.TransactionTags.Any(tt => tagIds.Contains(tt.TagId)));

        // Order and page on the entity, then project: EF cannot translate
        // ordering by members of a record created with a constructor.
        IOrderedQueryable<Transaction> ordered = filter.Sort switch
        {
            "date-asc" => query.OrderBy(x => x.OccurredAtUtc).ThenBy(x => x.Id),
            "amount-desc" => query.OrderByDescending(x => x.AmountMinor).ThenByDescending(x => x.Id),
            "amount-asc" => query.OrderBy(x => x.AmountMinor).ThenBy(x => x.Id),
            "name-asc" => query.OrderBy(x => x.Category != null ? x.Category.Name : "").ThenBy(x => x.Id),
            "name-desc" => query.OrderByDescending(x => x.Category != null ? x.Category.Name : "").ThenByDescending(x => x.Id),
            _ => query.OrderByDescending(x => x.OccurredAtUtc).ThenByDescending(x => x.Id)
        };

        var page = ordered
            .Skip(Math.Max(offset, 0))
            .Take(Math.Clamp(limit, 1, MaxPageSize));

        var items = await Project(page).ToListAsync(ct);

        if (!Currencies.TryNormalize(currency, out var target) || items.All(x => x.Currency == target))
            return items;

        var rates = await RateHistory.LoadForAsync(db, items.Select(x => x.OccurredAtUtc), clock.GetUtcNow().UtcDateTime, ct);

        return items
            .Select(x => x.Currency == target
                ? x
                : x with
                {
                    ConvertedAmountMinor = rates.Convert(x.AmountMinor, x.Currency, target, x.OccurredAtUtc),
                    ConvertedCurrency = target
                })
            .ToList();
    }

    public async Task<Result<TransactionResponse>> GetAsync(long userId, long id, CancellationToken ct)
    {
        var transaction = await Project(db.Transactions.AsNoTracking().Where(x => x.Id == id && x.UserId == userId))
            .FirstOrDefaultAsync(ct);

        return transaction is null ? Error.NotFound() : transaction;
    }

    /// <param name="idempotencyKey">
    /// Optional client-generated key. Repeating a request with the same key returns the
    /// transaction created the first time instead of recording a duplicate; reusing the
    /// key for a different amount, currency, type, category or wallet is rejected.
    /// </param>
    public async Task<Result<TransactionResponse>> CreateAsync(
        long userId,
        CreateTransactionRequest request,
        CancellationToken ct,
        string? idempotencyKey = null)
    {
        if (idempotencyKey is not null)
        {
            if (Rules.ValidateIdempotencyKey(idempotencyKey) is { } keyError)
                return keyError;

            if (await FindReplayAsync(userId, idempotencyKey, request, ct) is { } replay)
                return replay;
        }

        var built = await BuildAsync(userId, request, TransactionSource.App, ct);
        if (!built.IsSuccess)
            return built.Error!;

        var (transaction, categoryName) = built.Value;
        transaction.IdempotencyKey = idempotencyKey;
        db.Transactions.Add(transaction);
        await WalletNotifications.QueueTransactionAsync(db, transaction, categoryName, transaction.CreatedAtUtc, ct);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException) when (idempotencyKey is not null)
        {
            // A concurrent request with the same key won the unique index: answer with its result.
            db.ChangeTracker.Clear();
            if (await FindReplayAsync(userId, idempotencyKey, request, ct) is { } replay)
                return replay;

            throw;
        }

        Telemetry.TransactionsCreated.Add(1,
            new KeyValuePair<string, object?>("source", "api"),
            new KeyValuePair<string, object?>("type", transaction.Type.ToString()));

        // Read back the way GET and a replayed Idempotency-Key read it, so all three answer alike
        // (author name, category icon), not a shape built from the entity in memory.
        return await ReadBackAsync(transaction.Id, ct);
    }

    /// <summary>The earlier result for this key, a mismatch error, or null when the key is new.</summary>
    private async Task<Result<TransactionResponse>?> FindReplayAsync(
        long userId,
        string idempotencyKey,
        CreateTransactionRequest request,
        CancellationToken ct)
    {
        var existing = await db.Transactions
            .AsNoTracking()
            .Where(x => x.UserId == userId && x.IdempotencyKey == idempotencyKey)
            .Select(x => new { x.Id, x.AmountMinor, x.Currency, x.Type, x.CategoryId, x.WalletId })
            .FirstOrDefaultAsync(ct);

        if (existing is null)
            return null;

        var sameRequest = existing.AmountMinor == request.AmountMinor &&
                          string.Equals(existing.Currency, request.Currency?.Trim(), StringComparison.OrdinalIgnoreCase) &&
                          existing.Type == (EntityTransactionType)request.Type &&
                          existing.CategoryId == request.CategoryId &&
                          existing.WalletId == request.WalletId;

        if (!sameRequest)
            return Error.Unprocessable(t => t.IdempotencyKeyReused);

        return await GetAsync(userId, existing.Id, ct);
    }

    /// <summary>
    /// Validates every row; valid rows are saved together in one transaction and
    /// invalid ones are reported by index.
    /// </summary>
    /// <param name="text">Language of the per-row error messages.</param>
    public async Task<Result<BulkCreateResponse>> BulkCreateAsync(
        long userId,
        List<CreateTransactionRequest>? requests,
        ErrorText text,
        CancellationToken ct)
    {
        if (requests is null || requests.Count == 0)
            return Error.Validation(t => t.NoTransactions);

        if (requests.Count > MaxBulkSize)
            return Error.Validation(t => t.TooManyTransactions(MaxBulkSize));

        var accepted = new List<(Transaction Transaction, string? CategoryName)>();
        var errors = new List<BulkError>();

        for (var i = 0; i < requests.Count; i++)
        {
            var built = await BuildAsync(userId, requests[i], TransactionSource.Import, ct);
            if (built.IsSuccess)
                accepted.Add(built.Value);
            else
                errors.Add(new BulkError(i, built.Error!.Describe(text)));
        }

        db.Transactions.AddRange(accepted.Select(x => x.Transaction));
        await db.SaveChangesAsync(ct);

        var created = accepted.Select(x => ToResponse(x.Transaction, x.CategoryName)).ToList();
        return new BulkCreateResponse(created, errors, created.Count, errors.Count);
    }

    public async Task<Result<TransactionResponse>> UpdateAsync(
        long userId,
        long id,
        UpdateTransactionRequest request,
        CancellationToken ct)
    {
        if (Rules.ValidateAmount(request.AmountMinor) is { } amountError)
            return amountError;

        if (Rules.ValidateCurrency(request.Currency, out var currency) is { } currencyError)
            return currencyError;

        if (Rules.ValidateNote(request.Note, out var note) is { } noteError)
            return noteError;

        if (request.OccurredAtUtc?.Kind == DateTimeKind.Local)
            return Error.Validation(t => t.DateNotUtc);

        var transaction = await WalletBooks.EditableTransactions(db, userId)
            .Include(x => x.TransactionTags)
            .FirstOrDefaultAsync(x => x.Id == id, ct);

        if (transaction is null)
            return Error.NotFound();

        // Another member fixing an entry may change what it says, not whose it is or where it lives.
        var isAuthor = transaction.UserId == userId;

        // 0 moves it out of any wallet; another id moves it into a wallet the user belongs to.
        var movedIntoWallet = false;
        if (request.WalletId is { } requestedWallet && isAuthor)
        {
            long? targetWallet = requestedWallet == 0 ? null : requestedWallet;

            if (targetWallet is { } walletId &&
                !await db.WalletMembers.AnyAsync(m => m.WalletId == walletId && m.UserId == userId, ct))
            {
                return Error.Validation(t => t.NotWalletMember);
            }

            movedIntoWallet = targetWallet is not null && targetWallet != transaction.WalletId;
            transaction.WalletId = targetWallet;
        }

        // The category comes from the transaction's (possibly new) book; an archived
        // one may be kept if the transaction already uses it.
        Category? category = null;
        if (request.CategoryId is { } categoryId)
        {
            category = await ResolveCategoryAsync(userId, categoryId, transaction.WalletId, keepId: transaction.CategoryId, ct);

            if (category is null)
                return Error.Validation(t => t.CategoryUnavailable);
        }

        if (request.AccountId is { } requestedAccount)
        {
            long? account = requestedAccount == 0 ? null : requestedAccount;
            if (account is { } accountId && !await IsUsableAccountAsync(userId, accountId, transaction.AccountId, ct))
                return Error.Validation(t => t.AccountUnavailable);

            transaction.AccountId = account;
        }

        transaction.AmountMinor = request.AmountMinor;
        transaction.Currency = currency;
        transaction.CategoryId = category?.Id;
        transaction.Note = note;

        if (request.Type.HasValue)
            transaction.Type = (EntityTransactionType)request.Type.Value;

        if (request.OccurredAtUtc is { } occurredAt)
            transaction.OccurredAtUtc = DateTime.SpecifyKind(occurredAt, DateTimeKind.Utc);

        // Tags are personal: only the author's own can be set.
        if (request.TagIds is not null && isAuthor)
        {
            var tagIds = await db.Tags
                .Where(t => t.UserId == userId && request.TagIds.Contains(t.Id))
                .Select(t => t.Id)
                .ToListAsync(ct);

            transaction.TransactionTags.RemoveAll(tt => !tagIds.Contains(tt.TagId));
            transaction.TransactionTags.AddRange(tagIds
                .Where(tagId => transaction.TransactionTags.All(tt => tt.TagId != tagId))
                .Select(tagId => new TransactionTag { TagId = tagId }));
        }

        // New to the wallet's other members, just like a freshly recorded entry.
        if (movedIntoWallet)
            await WalletNotifications.QueueTransactionAsync(db, transaction, category?.Name, clock.GetUtcNow().UtcDateTime, ct);

        await db.SaveChangesAsync(ct);
        return await ReadBackAsync(transaction.Id, ct);
    }

    /// <summary>
    /// A transaction just saved, in the same shape GET gives. Access was checked by the caller: a
    /// wallet member may have edited someone else's entry, which GET by author wouldn't find.
    /// </summary>
    private async Task<TransactionResponse> ReadBackAsync(long id, CancellationToken ct) =>
        await Project(db.Transactions.AsNoTracking().Where(x => x.Id == id)).FirstAsync(ct);

    /// <summary>
    /// The category to file a transaction under in the given book (personal or a
    /// wallet's): the requested one when it's in that book, or its same-named twin
    /// there when the client sent one from another book the user can see — the
    /// form of an older client, or an entry moving between books. Null when the
    /// user can't see the category or it's archived (unless it's <paramref name="keepId"/>).
    /// </summary>
    private async Task<Category?> ResolveCategoryAsync(long userId, long categoryId, long? walletId, long? keepId, CancellationToken ct)
    {
        var category = await WalletBooks.VisibleCategories(db, userId)
            .FirstOrDefaultAsync(x => x.Id == categoryId && (!x.IsArchived || x.Id == keepId), ct);

        if (category is null || category.WalletId == walletId)
            return category;

        var twinId = await WalletBooks.MapCategoryAsync(db, category.Id, userId, walletId, ct);
        return await db.Categories.FirstAsync(x => x.Id == twinId, ct);
    }

    /// <summary>An active account the user can see; an archived one may stay where it already is.</summary>
    private Task<bool> IsUsableAccountAsync(long userId, long accountId, long? keepId, CancellationToken ct) =>
        WalletBooks.VisibleAccounts(db, userId).AnyAsync(a => a.Id == accountId && (!a.IsArchived || a.Id == keepId), ct);

    public async Task<Result> DeleteAsync(long userId, long id, CancellationToken ct)
    {
        // In one transaction, so of two deletions at once only one gives the payment back.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (!await WalletBooks.EditableTransactions(db, userId).AnyAsync(x => x.Id == id, ct))
            return Error.NotFound();

        // A regular payment's entry: the rule and its debt take the payment back.
        await RecurringRuns.UndoAsync(db, id, ct);
        await db.SaveChangesAsync(ct);

        var deleted = await WalletBooks.EditableTransactions(db, userId)
            .Where(x => x.Id == id)
            .ExecuteDeleteAsync(ct);

        await transaction.CommitAsync(ct);
        return deleted == 0 ? Error.NotFound() : Result.Success();
    }

    /// <summary>
    /// CSV export in the user's language. The column layout matches what the client's import expects:
    /// Date (UTC, yyyy-MM-dd HH:mm), Type, Category, Amount, Currency, Note.
    /// UTF-8 with BOM so Excel shows Cyrillic correctly.
    /// </summary>
    public async Task<byte[]> ExportCsvAsync(long userId, DateTime? from, DateTime? to, CancellationToken ct)
    {
        var text = await db.TextForAsync(userId, ct);
        var query = db.Transactions.AsNoTracking().Where(x => x.UserId == userId);

        if (Rules.ToUtc(from) is { } fromUtc)
            query = query.Where(x => x.OccurredAtUtc >= fromUtc);

        if (Rules.ToUtc(to) is { } toUtc)
            query = query.Where(x => x.OccurredAtUtc <= toUtc);

        var rows = await query
            .OrderByDescending(x => x.OccurredAtUtc)
            .Select(x => new
            {
                x.OccurredAtUtc,
                x.Currency,
                x.AmountMinor,
                CategoryName = x.Category != null ? x.Category.Name : null,
                x.Note,
                x.Type
            })
            .ToListAsync(ct);

        var csv = new StringBuilder();
        csv.AppendLine(text.CsvHeader);

        foreach (var row in rows)
        {
            csv.Append(row.OccurredAtUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append(',')
               .Append(text.TransactionTypeName(row.Type)).Append(',')
               .Append(CsvField(row.CategoryName ?? text.NoCategory)).Append(',')
               .Append((row.AmountMinor / 100m).ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
               .Append(row.Currency).Append(',')
               .Append(CsvField(row.Note))
               .AppendLine();
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv.ToString())];
    }

    private async Task<Result<(Transaction Transaction, string? CategoryName)>> BuildAsync(
        long userId,
        CreateTransactionRequest request,
        TransactionSource source,
        CancellationToken ct)
    {
        if (Rules.ValidateAmount(request.AmountMinor) is { } amountError)
            return amountError;

        if (Rules.ValidateCurrency(request.Currency, out var currency) is { } currencyError)
            return currencyError;

        if (!Enum.IsDefined(request.Type))
            return Error.Validation(t => t.UnknownTransactionType);

        if (Rules.ValidateNote(request.Note, out var note) is { } noteError)
            return noteError;

        var occurredAt = request.OccurredAtUtc ?? clock.GetUtcNow().UtcDateTime;
        if (occurredAt.Kind == DateTimeKind.Local)
            return Error.Validation(t => t.DateNotUtc);

        // Recording into a shared wallet requires being its member.
        if (request.WalletId is { } walletId &&
            !await db.WalletMembers.AnyAsync(m => m.WalletId == walletId && m.UserId == userId, ct))
        {
            return Error.Validation(t => t.NotWalletMember);
        }

        Category? category = null;
        if (request.CategoryId is { } categoryId)
        {
            category = await ResolveCategoryAsync(userId, categoryId, request.WalletId, keepId: null, ct);

            if (category is null)
                return Error.Validation(t => t.CategoryUnavailable);
        }

        // Any account the user can use: a family expense may well be paid from a personal card.
        if (request.AccountId is { } accountId && !await IsUsableAccountAsync(userId, accountId, keepId: null, ct))
            return Error.Validation(t => t.AccountUnavailable);

        var transaction = new Transaction
        {
            UserId = userId,
            CategoryId = category?.Id,
            AmountMinor = request.AmountMinor,
            Currency = currency,
            OccurredAtUtc = DateTime.SpecifyKind(occurredAt, DateTimeKind.Utc),
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            Note = note,
            Type = (EntityTransactionType)request.Type,
            WalletId = request.WalletId,
            AccountId = request.AccountId,
            Source = source
        };

        if (request.TagIds is { Count: > 0 })
        {
            var tagIds = await db.Tags
                .Where(t => t.UserId == userId && request.TagIds.Contains(t.Id))
                .Select(t => t.Id)
                .ToListAsync(ct);

            transaction.TransactionTags.AddRange(tagIds.Select(tagId => new TransactionTag { TagId = tagId }));
        }

        return (transaction, category?.Name);
    }

    private static IQueryable<TransactionResponse> Project(IQueryable<Transaction> query) =>
        query.Select(x => new TransactionResponse(
            x.Id,
            x.AmountMinor,
            x.Currency,
            x.CategoryId,
            x.Category != null ? x.Category.Name : null,
            x.OccurredAtUtc,
            x.CreatedAtUtc,
            x.Note,
            (ContractTransactionType)x.Type,
            x.TransactionTags
                .Select(tt => new TransactionTagResponse(tt.TransactionId, tt.TagId))
                .ToList(),
            x.WalletId,
            null,
            null,
            x.UserId,
            x.User.DisplayName,
            x.Category != null ? x.Category.Icon : null,
            x.AccountId));

    private static TransactionResponse ToResponse(Transaction transaction, string? categoryName) =>
        new(
            transaction.Id,
            transaction.AmountMinor,
            transaction.Currency,
            transaction.CategoryId,
            categoryName,
            transaction.OccurredAtUtc,
            transaction.CreatedAtUtc,
            transaction.Note,
            (ContractTransactionType)transaction.Type,
            transaction.TransactionTags
                .Select(tt => new TransactionTagResponse(transaction.Id, tt.TagId))
                .ToList(),
            transaction.WalletId,
            AuthorId: transaction.UserId,
            AccountId: transaction.AccountId);

    /// <summary>
    /// Quotes a CSV field and neutralises spreadsheet formulas
    /// (cells starting with = + - @ are executed by Excel).
    /// </summary>
    private static string CsvField(string? value)
    {
        value ??= string.Empty;

        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
            value = "'" + value;

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
