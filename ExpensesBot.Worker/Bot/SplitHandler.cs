using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Worker.Bot;

/// <summary>
/// /split: in every wallet that splits its spending, who owes whom, in the user's display currency,
/// with a "✅ I paid them back" button for each payment the user owes.
/// </summary>
public sealed class SplitHandler : IBotCommands, IBotButtons
{
    public IReadOnlyCollection<string> Commands { get; } = ["/split"];

    public async Task<bool> HandleAsync(BotContext context, BotCommand command, CancellationToken ct)
    {
        await ShowAsync(context, ct);
        return true;
    }

    /// <summary>"✅ I paid them back": the settlement is recorded, the other side told, the count redrawn.</summary>
    public async Task<bool> TryPressAsync(BotContext context, string data, CancellationToken ct)
    {
        if (!BotAccounts.TryParseSettle(data, out var walletId, out var toUserId, out var amountMinor, out var currency))
            return false;

        var db = context.Db;
        var user = await context.GetUserAsync(ct);
        var members = await db.WalletMembers
            .Where(m => m.WalletId == walletId && m.Wallet.SplitEnabled)
            .Select(m => m.UserId)
            .ToListAsync(ct);

        if (members.Contains(user.Id) && members.Contains(toUserId) && toUserId != user.Id && await context.TryMarkPressAsync(ct))
        {
            var now = context.Now;
            var settlement = new WalletSettlement
            {
                WalletId = walletId, FromUserId = user.Id, ToUserId = toUserId, AmountMinor = amountMinor, Currency = currency,
                OccurredAtUtc = now, CreatedByUserId = user.Id, CreatedAtUtc = now
            };
            db.WalletSettlements.Add(settlement);
            await WalletNotifications.QueueSettlementAsync(db, settlement, now, ct);
            await db.SaveChangesAsync(ct);
        }

        await ShowAsync(context, ct);
        return true;
    }

    private static async Task ShowAsync(BotContext context, CancellationToken ct)
    {
        var t = context.Text;
        var user = await context.GetUserAsync(ct);
        var wallets = await context.Db.Wallets.AsNoTracking()
            .Where(w => w.SplitEnabled && w.Members.Any(m => m.UserId == user.Id))
            .OrderBy(w => w.Name)
            .Select(w => new { w.Id, w.Name })
            .ToListAsync(ct);

        if (wallets.Count == 0)
        {
            await context.SendAppLinkAsync(t.NoSplitWallets, t.SplitButton, ct);
            return;
        }

        var lines = new List<string> { t.SplitTitle };
        var buttons = new List<Button[]>();
        foreach (var wallet in wallets)
        {
            var split = (await WalletSplit.ComputeAsync(context.Db, wallet.Id, user.DisplayCurrency, context.Now, ct))!;
            string Name(long id) => split.Members.FirstOrDefault(m => m.UserId == id)?.Name is { Length: > 0 } n ? n : $"#{id}";

            lines.Add(t.SplitWallet(wallet.Name));
            if (split.ToSettle.Count == 0)
                lines.Add(t.SplitEven);

            foreach (var p in split.ToSettle)
            {
                var amount = BotText.AmountOf(p.AmountMinor);
                if (p.FromUserId == user.Id)
                {
                    lines.Add(t.SplitYouOwe(Name(p.ToUserId), amount, split.Currency));
                    buttons.Add([Button.Press(t.SettleButton(Name(p.ToUserId), amount, split.Currency),
                        BotAccounts.Settle(wallet.Id, p.ToUserId, p.AmountMinor, split.Currency))]);
                }
                else if (p.ToUserId == user.Id)
                {
                    lines.Add(t.SplitOwesYou(Name(p.FromUserId), amount, split.Currency));
                }
                else
                {
                    lines.Add(t.SplitOthers(Name(p.FromUserId), Name(p.ToUserId), amount, split.Currency));
                }
            }
        }

        await context.ShowAsync(string.Join("\n", lines), ct, new Keyboard(buttons));
    }
}
