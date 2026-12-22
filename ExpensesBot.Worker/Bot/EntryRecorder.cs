using System.Globalization;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using ExpensesBot.ServiceDefaults;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Worker.Bot;

/// <summary>Saves an entry the user confirmed, and shows a recorded one with the buttons that change it.</summary>
public sealed class EntryRecorder
{
    /// <summary>Null when the amount rounds to nothing.</summary>
    public async Task<Transaction?> RecordAsync(BotContext context, RecordCallback request, EntryQuestion question, CancellationToken ct)
    {
        var amountMinor = decimal.ToInt64(decimal.Round(request.Amount * 100m, 0, MidpointRounding.AwayFromZero));
        if (amountMinor <= 0)
            return null;

        var db = context.Db;
        var user = await context.GetUserAsync(ct);
        var key = QuestionKey(context);
        if (await FindRecordedAsync(db, user.Id, key, ct) is { } earlier)
            return earlier;

        // A bank's message goes to the account of its card, and into that account's book.
        var bank = question.Bank;
        var bankAccount = bank is null ? null : await Capture.AccountForCardAsync(db, user.Id, bank.CardSuffix, ct);
        var walletId = bankAccount is not null
            ? bankAccount.WalletId
            : await DefaultWallet.ResolveAsync(db, user.Id, question.Wallet, ct);

        var now = context.Now;
        var transaction = new Transaction
        {
            UserId = user.Id,
            CategoryId = await FindCategoryAsync(db, user.Id, walletId, request.CategoryId, ct),
            AmountMinor = amountMinor,
            Currency = request.Currency ?? user.EntryCurrency,
            Type = request.Type,
            Note = question.Note ?? context.Text.DefaultNote(request.Type),
            OccurredAtUtc = bank is null ? now : Capture.OccurredAt(bank, now),
            CreatedAtUtc = now,
            Source = question.Source,
            WalletId = walletId,
            IdempotencyKey = key,
            AccountId = bankAccount?.Id ?? await UsableDefaultAccountAsync(db, user, ct)
        };

        // The very first entry: a word on what makes the next ones worth it, after the confirmation.
        if (!await db.Transactions.AnyAsync(x => x.UserId == user.Id && x.Source != TransactionSource.Recurring, ct))
        {
            var texts = MessageText.For(user.Language);
            db.OutboxMessages.Add(OutboxMessage.Create(user.Id, OutboxKind.Onboarding, texts.FirstEntryTip, now.AddSeconds(2))
                .WithButton(texts.FirstEntryButton, MiniAppLinks.Accounts));
        }

        db.Transactions.Add(transaction);

        // The other members hear about it in the same commit, as with entries from the app.
        transaction.Category = transaction.CategoryId is { } id ? await db.Categories.FirstAsync(c => c.Id == id, ct) : null;
        await WalletNotifications.QueueTransactionAsync(db, transaction, transaction.Category?.Name, now, ct);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Another Worker handled the same question first (the unique index): answer with its entry.
            db.ChangeTracker.Clear();
            if (await FindRecordedAsync(db, user.Id, key, ct) is { } recorded)
                return recorded;

            throw;
        }

        Telemetry.TransactionsCreated.Add(1,
            new KeyValuePair<string, object?>("source", "bot"),
            new KeyValuePair<string, object?>("type", transaction.Type.ToString()));

        return transaction;
    }

    /// <summary>
    /// The user's own entry with its category. Scoped to the one who pressed the button, so an id
    /// taken from its data can't touch someone else's entry.
    /// </summary>
    public Task<Transaction?> FindOwnAsync(BotContext context, long transactionId, CancellationToken ct) =>
        context.Db.Transactions
            .Include(x => x.Category)
            .FirstOrDefaultAsync(x => x.Id == transactionId && x.User.TelegramUserId == context.Sender.Id, ct);

    /// <summary>
    /// The "recorded" message: what was recorded and where it went, with "undo" and, where there is a
    /// choice, buttons for the entry's account and for moving it between personal and shared.
    /// It replaces the question, whose buttons are gone with it.
    /// </summary>
    public async Task ShowRecordedAsync(BotContext context, Transaction transaction, CancellationToken ct, BankMessage? bank = null)
    {
        var db = context.Db;
        var t = context.Text;
        var userId = transaction.UserId;

        var wallets = await db.WalletMembers
            .AsNoTracking()
            .Where(m => m.UserId == userId)
            .OrderBy(m => m.JoinedAtUtc)
            .Select(m => new { m.WalletId, m.Wallet.Name })
            .ToListAsync(ct);
        var current = wallets.FirstOrDefault(w => w.WalletId == transaction.WalletId);
        var account = transaction.AccountId is { } accountId
            ? await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId, ct)
            : null;

        var place = string.Join(" · ", new[]
        {
            current is not null ? t.WalletPlace(current.Name) : wallets.Count > 0 ? t.PersonalPlace : null,
            account is not null ? $"💳 {account.Name}" : null
        }.OfType<string>());

        var text = t.Recorded(
            transaction.Type,
            $"{BotText.AmountOf(transaction.AmountMinor)} {transaction.Currency}",
            transaction.Category is { } c ? $"{c.Icon} {c.Name}" : null,
            transaction.Note == t.DefaultNote(transaction.Type) ? null : transaction.Note,
            place.Length > 0 ? place : null);

        var buttons = new List<Button> { Button.Press(t.UndoButton, BotUndo.BuildCallback(transaction.Id)) };

        if (await BotAccounts.UsableAsync(db, userId, transaction.WalletId, ct) is { Count: > 1 })
            buttons.Add(Button.Press(t.AccountButton, BotAccounts.Pick(transaction.Id)));

        if (current is not null)
        {
            buttons.Add(Button.Press(t.MoveToPersonalButton, BotWallets.Move(transaction.Id, null)));
        }
        else if (wallets.Count > 0)
        {
            var targetId = await DefaultWallet.ResolveAsync(db, userId, WalletChoice.Shared, ct);
            var target = wallets.FirstOrDefault(w => w.WalletId == targetId) ?? wallets[0];
            buttons.Add(Button.Press(t.MoveToWalletButton(target.Name), BotWallets.Move(transaction.Id, target.WalletId)));
        }

        var rows = new List<IReadOnlyList<Button>> { buttons };
        if (account is not null && await BankDisagreesAsync(context, transaction, account, bank, ct) is { } balance)
            rows.Add([Button.Press(t.ReconcileToBankButton(BotText.AmountOf(balance), account.Currency), BotAccounts.Balance(transaction.Id, balance))]);

        await context.ShowAsync(text, ct, new Keyboard(rows));
    }

    /// <summary>The balance the bank named after the entry, when the account's own differs from it.</summary>
    private static async Task<long?> BankDisagreesAsync(
        BotContext context, Transaction transaction, Account account, BankMessage? bank, CancellationToken ct) =>
        bank?.BalanceMinor is { } balance &&
        (bank.BalanceCurrency ?? account.Currency) == account.Currency &&
        await AccountBalances.AtAsync(context.Db, account, transaction.OccurredAtUtc, context.Now, ct) != balance
            ? balance
            : null;

    /// <summary>
    /// The id comes from a button, so check that the user can still see the category and it's active;
    /// one from another book (the default wallet changed meanwhile) follows by name.
    /// </summary>
    private static async Task<long?> FindCategoryAsync(
        ExpensesDbContext db, long userId, long? walletId, long? requested, CancellationToken ct)
    {
        var visible = requested is { } id
            ? await WalletBooks.VisibleCategories(db, userId)
                .Where(c => c.Id == id && !c.IsArchived)
                .Select(c => (long?)c.Id)
                .FirstOrDefaultAsync(ct)
            : null;

        return await WalletBooks.MapCategoryAsync(db, visible, userId, walletId, ct);
    }

    /// <summary>The default account, if it's still active and the user can still use it (not one of a wallet they left).</summary>
    private static async Task<long?> UsableDefaultAccountAsync(ExpensesDbContext db, User user, CancellationToken ct) =>
        user.DefaultAccountId is { } id &&
        await WalletBooks.VisibleAccounts(db, user.Id).AnyAsync(a => a.Id == id && !a.IsArchived, ct)
            ? id
            : null;

    /// <summary>
    /// One question, one entry. Telegram repeats an update the Worker didn't get to confirm (a deploy
    /// restarts it), and people tap twice; the buttons disappear only after the entry is saved.
    /// </summary>
    private static string QuestionKey(BotContext context) =>
        string.Create(CultureInfo.InvariantCulture, $"tg:{context.ChatId}:{context.Message.MessageId}");

    private static Task<Transaction?> FindRecordedAsync(ExpensesDbContext db, long userId, string questionKey, CancellationToken ct) =>
        db.Transactions.AsNoTracking()
            .Include(x => x.Category)
            .FirstOrDefaultAsync(x => x.UserId == userId && x.IdempotencyKey == questionKey, ct);
}
