using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace ExpensesBot.ServiceDefaults;

/// <summary>
/// The developer's Telegram account (<c>Telegram:AdminChatId</c>, <c>ADMIN_CHAT_ID</c> in
/// compose): it receives feedback and may see usage statistics. Shared by the API and the Worker.
/// </summary>
public static class AdminAccess
{
    /// <summary>Read as text: docker-compose passes an empty string when the variable isn't set.</summary>
    public static long? TelegramUserId(IConfiguration configuration) =>
        long.TryParse(configuration["Telegram:AdminChatId"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;

    public static bool IsAdmin(IConfiguration configuration, long? telegramUserId) =>
        telegramUserId is { } id && TelegramUserId(configuration) == id;
}
