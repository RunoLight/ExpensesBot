using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Import;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;
using ContractTransactionType = ExpensesBot.Api.Contracts.Transactions.TransactionType;
using TransactionType = ExpensesBot.Data.Entities.TransactionType;

namespace ExpensesBot.Api.Application;

/// <summary>
/// Importing a bank statement: <see cref="StatementParser"/> reads the rows, each gets a
/// category (by the file's category name, or the one its description had last time) and is
/// compared with what the book already has — the same amount, currency and direction around
/// the same time is a duplicate, and each existing entry answers for one row only. A preview
/// shows all that; a commit records the new rows to the statement's account.
/// </summary>
public sealed class ImportService(ExpensesDbContext db, TimeProvider clock)
{
    public const int PreviewRows = 200;

    public async Task<Result<StatementImportResponse>> ImportAsync(long userId, StatementImportRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Content) || request.Content.Length > 5_000_000)
            return Error.Validation(t => t.StatementUnreadable);

        var rows = StatementParser.Parse(request.Content);
        if (rows is null)
            return Error.Validation(t => t.StatementUnreadable);

        Account? account = null;
        if (request.AccountId is { } accountId)
        {
            account = await WalletBooks.VisibleAccounts(db, userId).AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId && !a.IsArchived, ct);
            if (account is null)
                return Error.Validation(t => t.AccountUnavailable);
        }

        var walletId = account is not null ? account.WalletId : request.WalletId;
        if (!await WalletBooks.CanUseAsync(db, userId, walletId, ct))
            return Error.NotFound();

        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == userId, ct);
        var fallbackCurrency = account?.Currency ?? user.EntryCurrency;

        var categories = await WalletBooks.CategoriesOf(db, userId, walletId).AsNoTracking()
            .Where(c => !c.IsArchived)
            .Select(c => new { c.Id, c.Name })
            .ToListAsync(ct);
        var byName = categories.GroupBy(c => c.Name.Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());

        var valid = rows.Where(r => r.Error is null).ToList();
        var existing = valid.Count == 0
            ? []
            : await LoadExistingAsync(userId, walletId, valid.Min(r => r.OccurredAtUtc), valid.Max(r => r.OccurredAtUtc), ct);
        var remembered = await RememberedCategoriesAsync(userId, walletId, ct);

        var used = new HashSet<long>();
        var preview = new List<(StatementRow Row, string? Currency, long? CategoryId, string Status, string? Error, long? DuplicateOf)>();

        foreach (var row in rows)
        {
            if (row.Error is not null)
            {
                preview.Add((row, row.Currency, null, "error", row.Error, null));
                continue;
            }

            if (!Currencies.TryNormalize(row.Currency ?? fallbackCurrency, out var currency))
            {
                preview.Add((row, row.Currency, null, "error", "currency", null));
                continue;
            }

            var categoryId = row.Category is { } name && byName.TryGetValue(name.Trim().ToLowerInvariant(), out var named)
                ? named.Id
                : row.Description is { } description && remembered.TryGetValue((row.Type, description.Trim().ToLowerInvariant()), out var last)
                    ? last
                    : (long?)null;

            var duplicate = existing.FirstOrDefault(e =>
                !used.Contains(e.Id) && e.AmountMinor == row.AmountMinor && e.Currency == currency && e.Type == row.Type &&
                (e.OccurredAtUtc - row.OccurredAtUtc).Duration() <= Capture.DuplicateWindow);

            if (duplicate is not null)
            {
                used.Add(duplicate.Id);
                preview.Add((row, currency, categoryId, "duplicate", null, duplicate.Id));
            }
            else
            {
                preview.Add((row, currency, categoryId, "new", null, null));
            }
        }

        var created = 0;
        if (request.Commit)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            foreach (var item in preview.Where(p => p.Status == "new" || (p.Status == "duplicate" && !request.SkipDuplicates)))
            {
                db.Transactions.Add(new Transaction
                {
                    UserId = userId,
                    WalletId = walletId,
                    AccountId = account?.Id,
                    CategoryId = item.CategoryId,
                    AmountMinor = item.Row.AmountMinor,
                    Currency = item.Currency!,
                    Type = item.Row.Type,
                    Note = item.Row.Description,
                    OccurredAtUtc = item.Row.OccurredAtUtc,
                    CreatedAtUtc = now,
                    Source = TransactionSource.Import
                });
                created++;
            }

            await db.SaveChangesAsync(ct);
        }

        var names = categories.ToDictionary(c => c.Id, c => c.Name);
        return new StatementImportResponse(
            preview.Count,
            preview.Count(p => p.Status == "new"),
            preview.Count(p => p.Status == "duplicate"),
            preview.Count(p => p.Status == "error"),
            created,
            preview.Take(PreviewRows).Select(p => new StatementPreviewRow(
                p.Row.Line, p.Row.OccurredAtUtc, p.Row.AmountMinor, p.Currency, (ContractTransactionType)p.Row.Type, p.Row.Description,
                p.CategoryId, p.CategoryId is { } id ? names.GetValueOrDefault(id) : null, p.Status, p.Error, p.DuplicateOf)).ToList());
    }

    private Task<List<Transaction>> LoadExistingAsync(long userId, long? walletId, DateTime from, DateTime to, CancellationToken ct)
    {
        var start = from - Capture.DuplicateWindow;
        var end = to + Capture.DuplicateWindow;
        return WalletBooks.CountedBy(db, userId, walletId).AsNoTracking()
            .Where(t => t.OccurredAtUtc >= start && t.OccurredAtUtc <= end)
            .ToListAsync(ct);
    }

    /// <summary>The latest category the book gave each note: how a statement's "PYATEROCHKA" gets groceries.</summary>
    private async Task<Dictionary<(TransactionType, string), long>> RememberedCategoriesAsync(long userId, long? walletId, CancellationToken ct)
    {
        var since = clock.GetUtcNow().UtcDateTime.AddYears(-2);
        var notes = await WalletBooks.CountedBy(db, userId, walletId).AsNoTracking()
            .Where(t => t.CategoryId != null && t.Note != null && t.OccurredAtUtc >= since && !t.Category!.IsArchived)
            .OrderByDescending(t => t.OccurredAtUtc)
            .Select(t => new { t.Type, t.Note, t.CategoryId })
            .Take(20_000)
            .ToListAsync(ct);

        var result = new Dictionary<(TransactionType, string), long>();
        foreach (var n in notes)
            result.TryAdd((n.Type, n.Note!.Trim().ToLowerInvariant()), n.CategoryId!.Value);
        return result;
    }
}
