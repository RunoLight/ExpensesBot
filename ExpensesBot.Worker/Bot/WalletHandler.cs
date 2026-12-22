using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Worker.Bot;

/// <summary>Shared wallets: joining one by its link, where new entries go, and moving a recorded one.</summary>
public sealed class WalletHandler(EntryRecorder recorder) : IBotCommands, IBotButtons
{
    public IReadOnlyCollection<string> Commands { get; } = ["/wallet"];

    public async Task<bool> HandleAsync(BotContext context, BotCommand command, CancellationToken ct)
    {
        await ShowChoiceAsync(context, ct);
        return true;
    }

    public async Task<bool> TryPressAsync(BotContext context, string data, CancellationToken ct)
    {
        if (BotWallets.TryParseMove(data, out var transactionId, out var target))
            await MoveAsync(context, transactionId, target, ct);
        else if (BotWallets.TryParseDefault(data, out var walletId))
            await SetDefaultAsync(context, walletId, ct);
        else if (BotWallets.TryParseAlerts(data, out var alerts))
            await SetAlertsAsync(context, alerts, ct);
        else
            return false;

        return true;
    }

    /// <summary>The invite code from "/start join_ABCD2345".</summary>
    public static bool TryReadJoinCode(string text, out string code)
    {
        var argument = BotCommand.Read(text).Argument;
        code = argument?.StartsWith(WalletInvites.DeepLinkPrefix, StringComparison.Ordinal) == true
            ? argument[WalletInvites.DeepLinkPrefix.Length..]
            : string.Empty;

        return WalletInvites.Normalize(code) is not null;
    }

    public async Task JoinAsync(BotContext context, string code, CancellationToken ct)
    {
        var t = context.Text;
        var user = await context.GetUserAsync(ct);
        var result = await WalletInvites.JoinAsync(context.Db, user.Id, code, context.Now, ct);

        var text = result.Status switch
        {
            JoinWalletStatus.Joined when result.BecameDefault =>
                t.JoinedWallet(result.Wallet!.Name) + "\n\n" + t.NowRecordingInto(result.Wallet.Name),
            JoinWalletStatus.Joined => t.JoinedWallet(result.Wallet!.Name),
            JoinWalletStatus.AlreadyMember => t.AlreadyWalletMember(result.Wallet!.Name),
            JoinWalletStatus.Full => t.WalletFull(result.Wallet!.Name, WalletInvites.MaxMembers),
            _ => t.InviteNotFound
        };

        await context.SendAppLinkAsync(text, t.WalletsButton, ct);
    }

    /// <summary>Personal or one of the user's shared wallets as the default for new entries.</summary>
    private static async Task ShowChoiceAsync(BotContext context, CancellationToken ct)
    {
        var t = context.Text;
        var user = await context.GetUserAsync(ct);
        var wallets = await context.Db.WalletMembers
            .AsNoTracking()
            .Where(m => m.UserId == user.Id)
            .OrderBy(m => m.JoinedAtUtc)
            .Select(m => new { m.WalletId, m.Wallet.Name })
            .ToListAsync(ct);

        if (wallets.Count == 0)
        {
            await context.SendAppLinkAsync(t.NoWalletsYet, t.WalletsButton, ct);
            return;
        }

        var current = await DefaultWallet.ResolveAsync(context.Db, user.Id, WalletChoice.Default, ct);

        Button Place(long? walletId, string name) =>
            Button.Press(BotText.Mark(current == walletId) + name, BotWallets.Default(walletId));
        Button Alert(WalletAlertMode mode, string name) =>
            Button.Press(BotText.Mark(user.WalletAlerts == mode) + name, BotWallets.Alerts(mode));

        var rows = new List<Button[]> { new[] { Place(null, t.PersonalPlace) } };
        rows.AddRange(wallets.Select(w => new[] { Place(w.WalletId, t.WalletPlace(w.Name)) }));

        // How the user hears about the other members' entries, on one row.
        rows.Add(
        [
            Alert(WalletAlertMode.Each, t.AlertEachButton),
            Alert(WalletAlertMode.Digest, t.AlertDigestButton),
            Alert(WalletAlertMode.Off, t.AlertOffButton)
        ]);

        var currentName = wallets.FirstOrDefault(w => w.WalletId == current) is { } selected
            ? t.WalletPlace(selected.Name)
            : t.PersonalPlace;
        await context.SendAsync(t.DefaultWalletPrompt(currentName) + "\n\n" + t.WalletAlertsTitle, ct, new Keyboard(rows));
    }

    private static async Task SetDefaultAsync(BotContext context, long? walletId, CancellationToken ct)
    {
        var t = context.Text;
        var user = await context.GetUserAsync(ct);
        if (!await DefaultWallet.SetAsync(context.Db, user.Id, walletId, ct))
        {
            await context.ShowAsync(t.WalletUnavailable, ct);
            return;
        }

        var place = walletId is { } id
            ? t.WalletPlace(await context.Db.Wallets.Where(w => w.Id == id).Select(w => w.Name).FirstAsync(ct))
            : t.PersonalPlace;
        await context.ShowAsync(t.DefaultWalletSet(place), ct);
    }

    private static async Task SetAlertsAsync(BotContext context, WalletAlertMode mode, CancellationToken ct)
    {
        var user = await context.GetUserAsync(ct);
        await context.Db.Users
            .Where(u => u.Id == user.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.WalletAlerts, mode), ct);

        await context.ShowAsync(context.Text.WalletAlertsSet(mode), ct);
    }

    /// <summary>The "→ 👤 Personal" / "→ 👥 Family" button under a recorded entry.</summary>
    private async Task MoveAsync(BotContext context, long transactionId, long? walletId, CancellationToken ct)
    {
        var db = context.Db;
        if (await recorder.FindOwnAsync(context, transactionId, ct) is not { } transaction)
        {
            await context.ShowAsync(context.Text.AlreadyDeleted, ct);
            return;
        }

        if (walletId is { } id && !await db.WalletMembers.AnyAsync(m => m.WalletId == id && m.UserId == transaction.UserId, ct))
        {
            await context.SendAsync(context.Text.WalletUnavailable, ct);
            return;
        }

        if (transaction.WalletId != walletId)
        {
            transaction.WalletId = walletId;
            transaction.CategoryId = await WalletBooks.MapCategoryAsync(db, transaction.CategoryId, transaction.UserId, walletId, ct);
            transaction.Category = transaction.CategoryId is { } categoryId
                ? await db.Categories.FirstAsync(c => c.Id == categoryId, ct)
                : null;
            await WalletNotifications.QueueTransactionAsync(db, transaction, transaction.Category?.Name, context.Now, ct);
            await db.SaveChangesAsync(ct);
        }

        await recorder.ShowRecordedAsync(context, transaction, ct);
    }
}
