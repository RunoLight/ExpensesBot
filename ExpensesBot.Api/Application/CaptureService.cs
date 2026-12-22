using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Capture;
using ExpensesBot.Api.Contracts.Transactions;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;
using ContractTransactionType = ExpensesBot.Api.Contracts.Transactions.TransactionType;
using TransactionType = ExpensesBot.Data.Entities.TransactionType;

namespace ExpensesBot.Api.Application;

/// <summary>
/// Entries straight from a bank's SMS or push, sent by a phone automation (an iOS Shortcut on
/// "message received", MacroDroid or Tasker on Android) with a personal access token. Nobody
/// confirms them, so what can be decided is decided from history — the card's account, the
/// category this merchant had last time — and a likely duplicate is not recorded.
/// </summary>
public sealed class CaptureService(ExpensesDbContext db, TimeProvider clock, ReceiptImageReader receipts)
{
    public async Task<Result<CaptureResponse>> CaptureAsync(long userId, CaptureBankMessageRequest request, CancellationToken ct)
    {
        if (!BankMessageParser.TryParse(request.Text, out var bank))
            return new CaptureResponse("not_understood", null, null, null);

        var account = await Capture.AccountForCardAsync(db, userId, bank.CardSuffix, ct);
        return await RecordAsync(userId, bank, account, request.RecordDuplicate, request.ReconcileBalance, request.Notify, ct);
    }

    /// <summary>
    /// A card payment as the phone itself reports it — the iPhone's "Transaction" automation in
    /// Shortcuts passes the amount ("₽1,500.00"), the merchant and the card's name. The card is
    /// matched by its last four digits, else by an account whose name it contains or that contains it.
    /// </summary>
    public async Task<Result<CaptureResponse>> CapturePaymentAsync(long userId, CapturePaymentRequest request, CancellationToken ct)
    {
        if (!BankMessageParser.TryParseAmount(request.Amount, out var amountMinor, out var currency))
            return new CaptureResponse("not_understood", null, null, null);

        var merchant = string.IsNullOrWhiteSpace(request.Merchant) ? null : request.Merchant.Trim();
        if (merchant is { Length: > Rules.MaxNoteLength })
            merchant = merchant[..Rules.MaxNoteLength];

        var card = request.Card?.Trim();
        var suffix = card is null ? null : System.Text.RegularExpressions.Regex.Match(card, @"(?<!\d)\d{4}(?!\d)") is { Success: true } m ? m.Value : null;
        var account = await Capture.AccountForCardAsync(db, userId, suffix, ct) ?? await AccountNamedAsync(userId, card, ct);

        var bank = new BankMessage(amountMinor, currency, request.Income ? TransactionType.Income : TransactionType.Expense,
            merchant, suffix, null, null, null, null);
        return await RecordAsync(userId, bank, account, request.RecordDuplicate, false, request.Notify, ct);
    }

    /// <summary>
    /// A photo of a receipt shared to the Android app: the fiscal QR (or the vision model, when set up)
    /// gives the total, the shop and the time; from there it is recorded like a bank message.
    /// </summary>
    public async Task<Result<CaptureResponse>> CaptureReceiptAsync(long userId, CaptureReceiptRequest request, CancellationToken ct)
    {
        byte[] image;
        try
        {
            image = Convert.FromBase64String(request.Image ?? "");
        }
        catch (FormatException)
        {
            return Error.Validation(t => t.ReceiptImageInvalid);
        }

        if (image.Length is 0 or > ReceiptImageReader.MaxBytes)
            return Error.Validation(t => t.ReceiptImageInvalid);

        if (await receipts.ReadAsync(image, ct) is not { } receipt)
            return new CaptureResponse("not_understood", null, null, null);

        var bank = Receipts.AsBankMessage(receipt);
        return await RecordAsync(userId, bank, null, request.RecordDuplicate, false, request.Notify, ct, TransactionSource.Receipt);
    }

    private async Task<Account?> AccountNamedAsync(long userId, string? card, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(card))
            return null;

        var accounts = await WalletBooks.VisibleAccounts(db, userId).AsNoTracking().Where(a => !a.IsArchived).ToListAsync(ct);
        return accounts
            .Where(a => a.Name.Length >= 3 && (card.Contains(a.Name, StringComparison.OrdinalIgnoreCase) ||
                                               a.Name.Contains(card, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(a => a.WalletId == null ? 0 : 1)
            .FirstOrDefault();
    }

    private async Task<Result<CaptureResponse>> RecordAsync(long userId, BankMessage bank, Account? account,
        bool recordDuplicate, bool reconcileBalance, bool notify, CancellationToken ct,
        TransactionSource source = TransactionSource.BankMessage)
    {
        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == userId, ct);
        var parsed = new ParsedBankMessage(bank.AmountMinor, bank.Currency, (ContractTransactionType)bank.Type, bank.Merchant,
            bank.CardSuffix, bank.BalanceMinor, bank.OccurredAt, bank.Bank, account?.Id);

        if (!Currencies.TryNormalize(bank.Currency ?? account?.Currency ?? user.EntryCurrency, out var currency))
            return Error.Validation(t => t.UnsupportedCurrency);

        var now = clock.GetUtcNow().UtcDateTime;
        var walletId = account is not null ? account.WalletId : await DefaultWallet.ResolveAsync(db, userId, WalletChoice.Default, ct);
        var occurredAt = Capture.OccurredAt(bank, now);

        if (!recordDuplicate &&
            await Capture.FindDuplicateAsync(db, userId, walletId, bank.AmountMinor, currency, bank.Type, occurredAt, ct) is { } duplicate)
            return new CaptureResponse("duplicate", null, duplicate.Id, parsed);

        var categoryId = await Capture.RememberedCategoryAsync(db, userId, walletId, bank.Merchant, bank.Type, ct);
        var category = categoryId is { } id ? await db.Categories.AsNoTracking().FirstAsync(c => c.Id == id, ct) : null;
        var texts = MessageText.For(user.Language);

        var transaction = new Transaction
        {
            UserId = userId,
            WalletId = walletId,
            AccountId = account?.Id,
            CategoryId = categoryId,
            AmountMinor = bank.AmountMinor,
            Currency = currency,
            Type = bank.Type,
            Note = bank.Merchant ?? texts.AutoNote(null, bank.Type),
            OccurredAtUtc = occurredAt,
            CreatedAtUtc = now,
            Source = source
        };
        db.Transactions.Add(transaction);
        await WalletNotifications.QueueTransactionAsync(db, transaction, category?.Name, now, ct);
        await db.SaveChangesAsync(ct);

        var reconciled = false;
        if (reconcileBalance && account is not null && bank.BalanceMinor is { } balance &&
            (bank.BalanceCurrency ?? account.Currency) == account.Currency)
        {
            reconciled = await Capture.ReconcileAsync(db, account, balance, userId, texts.ReconcileNote, transaction.OccurredAtUtc, now, ct) is not null;
        }

        if (notify)
        {
            db.OutboxMessages.Add(OutboxMessage.Create(userId, OutboxKind.BankMessage,
                texts.CapturedFromBank($"{Money(transaction.AmountMinor)} {currency}", bank.Merchant,
                    category is null ? null : $"{category.Icon} {category.Name}", account?.Name), now));
        }

        await db.SaveChangesAsync(ct);

        return new CaptureResponse("created", new TransactionResponse(
            transaction.Id, transaction.AmountMinor, transaction.Currency, transaction.CategoryId, category?.Name,
            transaction.OccurredAtUtc, transaction.CreatedAtUtc, transaction.Note, (ContractTransactionType)transaction.Type, [],
            transaction.WalletId, AuthorId: userId, AccountId: transaction.AccountId), null, parsed, reconciled);
    }

    private static string Money(long minor) => (minor / 100m).ToString("#,0.##", System.Globalization.CultureInfo.InvariantCulture);
}
