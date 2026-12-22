using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Worker.Bot;

/// <summary>/start and its links, /help, /menu, and the commands that only open a screen of the Mini App.</summary>
public sealed class MenuHandler(DeviceLoginHandler deviceLogins, WalletHandler wallets, ReportHandler reports, UndoHandler undo)
    : IBotCommands, IBotButtons
{
    public IReadOnlyCollection<string> Commands { get; } =
        ["/start", "/help", "/menu", "/expenses", "/income", "/capital", "/reconcile", "/сверка"];

    public async Task<bool> HandleAsync(BotContext context, BotCommand command, CancellationToken ct)
    {
        var t = context.Text;
        await (command.Name switch
        {
            "/start" => StartAsync(context, command, ct),
            "/menu" => ShowMenuAsync(context, ct),
            "/expenses" => context.SendAppLinkAsync(t.OpenAppPrompt, t.OpenAppButton, ct),
            "/income" => context.SendAppLinkAsync(t.RecordIncomePrompt, t.RecordIncomeButton, ct),
            "/capital" => context.SendAppLinkAsync(t.CapitalInApp, t.CapitalButton, ct, MiniAppLinks.Capital),
            "/reconcile" or "/сверка" => context.SendAppLinkAsync(t.ReconcileInApp, t.ReconcileButton, ct, MiniAppLinks.Reconcile),
            _ => context.SendAsync(t.Start(context.Sender.FirstName), ct)
        });
        return true;
    }

    public async Task<bool> TryPressAsync(BotContext context, string data, CancellationToken ct)
    {
        switch (data)
        {
            case "menu_stats":
                await reports.SendWeekAsync(context, ct);
                return true;

            case "menu_undo":
                await undo.OfferAsync(context, ct);
                return true;

            case "menu_income" or "menu_expense":
                await context.SendAsync(context.Text.EntryHint, ct);
                return true;

            case "menu_goals" or "menu_categories":
                await context.SendAppLinkAsync(context.Text.GoalsInApp, context.Text.OpenAppButton, ct);
                return true;

            default:
                return false;
        }
    }

    /// <summary>t.me/&lt;bot&gt;?start=join_CODE arrives as "/start join_CODE".</summary>
    private async Task StartAsync(BotContext context, BotCommand command, CancellationToken ct)
    {
        if (DeviceLogins.TryReadLinkCode(command.Text, out var loginCode))
            await deviceLogins.AskAsync(context, loginCode, ct);
        else if (WalletHandler.TryReadJoinCode(command.Text, out var inviteCode))
            await wallets.JoinAsync(context, inviteCode, ct);
        else if (await IsNewcomerAsync(context, ct))
            await context.SendAppLinkAsync(context.Text.Welcome(context.Sender.FirstName), context.Text.OpenAppButton, ct);
        else
            await context.SendAsync(context.Text.Start(context.Sender.FirstName), ct);
    }

    /// <summary>Someone who hasn't recorded anything yet gets the first steps rather than every command.</summary>
    private static async Task<bool> IsNewcomerAsync(BotContext context, CancellationToken ct) =>
        !await context.Db.Transactions.AnyAsync(
            t => t.User.TelegramUserId == context.Sender.Id && t.Source != TransactionSource.Recurring, ct);

    private static Task ShowMenuAsync(BotContext context, CancellationToken ct)
    {
        var t = context.Text;
        return context.SendAsync(t.MenuTitle, ct, new Keyboard(
        [
            [Button.Press(t.MenuSummary, "menu_stats"), Button.Press(t.MenuRecord, "menu_expense")],
            [Button.Press(t.MenuGoals, "menu_goals"), Button.Press(t.MenuCategories, "menu_categories")],
            [Button.Press(t.MenuUndo, "menu_undo")],
            [Button.Open(t.MenuOpenApp, context.WebAppUrl)]
        ]));
    }
}
