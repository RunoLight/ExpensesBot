using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Worker.Bot;

/// <summary>
/// /reserves: what each reserve asks to set aside this month, with a button that records it
/// as set aside (money moving into a savings account is done in the app).
/// </summary>
public sealed class ReserveHandler : IBotCommands, IBotButtons
{
    public IReadOnlyCollection<string> Commands { get; } = ["/reserves"];

    public async Task<bool> HandleAsync(BotContext context, BotCommand command, CancellationToken ct)
    {
        await ShowAsync(context, ct);
        return true;
    }

    /// <summary>"Set aside 2 500": this month's share counts as set aside.</summary>
    public async Task<bool> TryPressAsync(BotContext context, string data, CancellationToken ct)
    {
        if (!BotAccounts.TryParseSetAside(data, out var reserveId))
            return false;

        var user = await context.GetUserAsync(ct);
        var found = await ConcurrentWrites.RetryAsync(context.Db, async () =>
        {
            var reserve = await VisibleTo(context.Db, user.Id).FirstOrDefaultAsync(r => r.Id == reserveId, ct);
            if (reserve is null)
                return false;

            var share = PlanFor(reserve, context).MonthlyNow;
            if (share > 0 && await context.TryMarkPressAsync(ct))
            {
                reserve.SavedMinor += share;
                await context.Db.SaveChangesAsync(ct);
            }

            return true;
        });

        if (found)
            await ShowAsync(context, ct);
        else
            await context.SendAsync(context.Text.AlreadyDeleted, ct);
        return true;
    }

    private static async Task ShowAsync(BotContext context, CancellationToken ct)
    {
        var t = context.Text;
        var user = await context.GetUserAsync(ct);
        var reserves = await VisibleTo(context.Db, user.Id).AsNoTracking().OrderBy(r => r.NextDueDate).ToListAsync(ct);
        if (reserves.Count == 0)
        {
            await context.SendAppLinkAsync(t.NoReservesYet, t.ReservesButton, ct);
            return;
        }

        var lines = new List<string> { t.ReservesTitle };
        var buttons = new List<Button[]>();
        foreach (var r in reserves)
        {
            var share = PlanFor(r, context).MonthlyNow is > 0 and var minor ? BotText.AmountOf(minor) : null;
            lines.Add(t.ReserveLine(r.Name, BotText.AmountOf(r.SavedMinor), BotText.AmountOf(r.AmountMinor), r.Currency,
                r.NextDueDate.ToDateTime(TimeOnly.MinValue), share));
            if (share is not null)
                buttons.Add([Button.Press(t.SetAsideButton(r.Name, share, r.Currency), BotAccounts.SetAside(r.Id))]);
        }

        await context.ShowAsync(string.Join("\n", lines), ct, new Keyboard(buttons));
    }

    /// <summary>The user's own reserves and their wallets'.</summary>
    private static IQueryable<Reserve> VisibleTo(ExpensesDbContext db, long userId) =>
        db.Reserves.Where(r => (r.WalletId == null && r.UserId == userId) ||
                               (r.WalletId != null && db.WalletMembers.Any(m => m.WalletId == r.WalletId && m.UserId == userId)));

    private static ReservePlan PlanFor(Reserve reserve, BotContext context) =>
        ReservePlan.For(reserve, DateOnly.FromDateTime(context.Now));
}
