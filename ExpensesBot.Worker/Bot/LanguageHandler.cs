using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Worker.Bot;

/// <summary>
/// /language switches between English and Russian; "/language en" or "/language ru"
/// picks one. Saved in the profile, so the Mini App and notifications follow.
/// </summary>
public sealed class LanguageHandler : IBotCommands
{
    public IReadOnlyCollection<string> Commands { get; } = ["/language"];

    public async Task<bool> HandleAsync(BotContext context, BotCommand command, CancellationToken ct)
    {
        var user = await context.GetUserAsync(ct);
        var language = Languages.TryNormalize(command.Argument, out var requested)
            ? requested
            : user.Language == Languages.Russian ? Languages.English : Languages.Russian;

        await context.Db.Users
            .Where(u => u.Id == user.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.Language, language), ct);

        await context.SendAsync(BotText.For(language).LanguageChanged, ct);
        return true;
    }
}
