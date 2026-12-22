using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Worker.Bot;

/// <summary>Which account new entries are paid from, and changing the account of a recorded one.</summary>
public sealed class AccountHandler(EntryRecorder recorder) : IBotCommands, IBotButtons
{
    public IReadOnlyCollection<string> Commands { get; } = ["/account", "/счёт", "/счет"];

    public async Task<bool> HandleAsync(BotContext context, BotCommand command, CancellationToken ct)
    {
        await ShowDefaultChoiceAsync(context, ct);
        return true;
    }

    public async Task<bool> TryPressAsync(BotContext context, string data, CancellationToken ct)
    {
        if (BotAccounts.TryParsePick(data, out var pickFor))
            await ShowPickerAsync(context, pickFor, ct);
        else if (BotAccounts.TryParseSet(data, out var transactionId, out var accountId))
            await SetAsync(context, transactionId, accountId, ct);
        else if (BotAccounts.TryParseDefault(data, out var defaultAccount))
            await SetDefaultAsync(context, defaultAccount, ct);
        else if (BotAccounts.TryParseBalance(data, out var entryId, out var balanceMinor))
            await ReconcileToBankAsync(context, entryId, balanceMinor, ct);
        else
            return false;

        return true;
    }

    private static async Task ShowDefaultChoiceAsync(BotContext context, CancellationToken ct)
    {
        var t = context.Text;
        var user = await context.GetUserAsync(ct);
        var accounts = await BotAccounts.UsableAsync(context.Db, user.Id, null, ct, includeWallets: true);
        if (accounts.Count == 0)
        {
            await context.SendAppLinkAsync(t.NoAccountsYet, t.AccountsButton, ct);
            return;
        }

        await context.SendAsync(t.DefaultAccountPrompt, ct, Choice(t, accounts, user.DefaultAccountId, BotAccounts.Default));
    }

    private static async Task SetDefaultAsync(BotContext context, long? accountId, CancellationToken ct)
    {
        var user = await context.GetUserAsync(ct);
        var account = accountId is { } id
            ? (await BotAccounts.UsableAsync(context.Db, user.Id, null, ct, includeWallets: true)).FirstOrDefault(a => a.Id == id)
            : null;
        if (accountId is not null && account is null)
        {
            await context.SendAsync(context.Text.AccountUnavailable, ct);
            return;
        }

        await context.Db.Users
            .Where(u => u.Id == user.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.DefaultAccountId, accountId), ct);
        await context.ShowAsync(context.Text.DefaultAccountSet(account?.Name), ct);
    }

    /// <summary>"💳 Account" under a recorded entry: the accounts of its book as buttons.</summary>
    private async Task ShowPickerAsync(BotContext context, long transactionId, CancellationToken ct)
    {
        if (await recorder.FindOwnAsync(context, transactionId, ct) is not { } transaction)
        {
            await context.ShowAsync(context.Text.AlreadyDeleted, ct);
            return;
        }

        var accounts = await BotAccounts.UsableAsync(context.Db, transaction.UserId, transaction.WalletId, ct);
        await context.ShowKeyboardAsync(
            Choice(context.Text, accounts, transaction.AccountId, id => BotAccounts.Set(transactionId, id)), ct);
    }

    private async Task SetAsync(BotContext context, long transactionId, long? accountId, CancellationToken ct)
    {
        if (await recorder.FindOwnAsync(context, transactionId, ct) is not { } transaction)
        {
            await context.ShowAsync(context.Text.AlreadyDeleted, ct);
            return;
        }

        if (accountId is { } id &&
            !(await BotAccounts.UsableAsync(context.Db, transaction.UserId, transaction.WalletId, ct)).Any(a => a.Id == id))
        {
            await context.SendAsync(context.Text.AccountUnavailable, ct);
            return;
        }

        transaction.AccountId = accountId;
        await context.Db.SaveChangesAsync(ct);
        await recorder.ShowRecordedAsync(context, transaction, ct);
    }

    /// <summary>
    /// "⚖️ Bank says 12 345 — set it": the entry's account takes the balance the bank reported right after
    /// that entry; whatever was recorded later still counts on top.
    /// </summary>
    private async Task ReconcileToBankAsync(BotContext context, long transactionId, long balanceMinor, CancellationToken ct)
    {
        var t = context.Text;
        var user = await context.GetUserAsync(ct);
        var entry = await recorder.FindOwnAsync(context, transactionId, ct);
        var account = entry?.AccountId is { } accountId
            ? await WalletBooks.VisibleAccounts(context.Db, user.Id).AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId && !a.IsArchived, ct)
            : null;
        if (entry is null || account is null)
        {
            await context.SendAsync(t.AccountUnavailable, ct);
            return;
        }

        await Capture.ReconcileAsync(context.Db, account, balanceMinor, user.Id, MessageText.For(user.Language).ReconcileNote,
            entry.OccurredAtUtc, context.Now, ct);
        await context.Db.SaveChangesAsync(ct);

        await context.ShowKeyboardAsync(Keyboard.Empty, ct);
        await context.SendAsync(t.ReconciledToBank(account.Name, BotText.AmountOf(balanceMinor), account.Currency), ct);
    }

    /// <summary>One account per row, the current one ticked, and "no account" last.</summary>
    private static Keyboard Choice(BotText t, IEnumerable<Account> accounts, long? current, Func<long?, string> data) =>
        new(accounts
            .Select(a => new[] { Button.Press($"{BotText.Mark(a.Id == current)}{BotAccounts.Icon(a.Kind)} {a.Name} ({a.Currency})", data(a.Id)) })
            .Append([Button.Press(BotText.Mark(current is null) + t.NoAccountButton, data(null))])
            .ToArray());
}
