using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using ExpensesBot.ServiceDefaults;

namespace ExpensesBot.Worker.Bot;

/// <summary>/report for the user's last 7 days, /stats for the developer.</summary>
public sealed class ReportHandler(IConfiguration configuration) : IBotCommands
{
    private const int TopCategoryCount = 5;

    public IReadOnlyCollection<string> Commands { get; } = ["/report", "/stats"];

    public async Task<bool> HandleAsync(BotContext context, BotCommand command, CancellationToken ct)
    {
        if (command.Name == "/report")
        {
            await SendWeekAsync(context, ct);
            return true;
        }

        if (!AdminAccess.IsAdmin(configuration, context.Sender.Id))
            return false;

        // Who uses the app and how much. The Mini App's More tab has the details.
        var usage = await UsageStats.BuildAsync(context.Db, context.Now, ct);
        await context.SendAppLinkAsync(context.Text.StatsReport(usage), context.Text.OpenAppButton, ct);
        return true;
    }

    public async Task SendWeekAsync(BotContext context, CancellationToken ct)
    {
        var t = context.Text;
        if (!context.IsKnownUser)
        {
            await context.SendAsync(t.NoDataYet, ct);
            return;
        }

        var user = await context.GetUserAsync(ct);
        var weekAgo = context.Now.AddDays(-7);
        var currency = user.DisplayCurrency;

        var week = await ConvertedTotals.LoadAsync(context.Db,
            context.Db.Transactions.Where(x => x.UserId == user.Id && x.OccurredAtUtc >= weekAgo),
            currency, context.Now, ct);

        long Total(TransactionType type) => week.Where(e => e.Type == type).Sum(e => e.AmountMinor);

        var lines = new List<string>
        {
            t.ReportTitle,
            "",
            t.ReportExpenses(t.Money(Total(TransactionType.Expense), currency)),
            t.ReportIncome(t.Money(Total(TransactionType.Income), currency))
        };

        var topCategories = ConvertedTotals.TopExpenseCategories(week, TopCategoryCount);
        if (topCategories.Count > 0)
        {
            lines.Add("");
            lines.Add(t.TopCategories);
            lines.AddRange(topCategories.Select(c => $"  • {c.Name ?? t.Shared.NoCategory}: {t.Money(c.Total, currency)}"));
        }

        lines.Add("");
        lines.Add(t.ReportFooter(currency));

        await context.SendAsync(string.Join("\n", lines), ct);
    }
}
