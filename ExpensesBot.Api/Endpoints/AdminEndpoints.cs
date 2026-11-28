using System.Security.Claims;
using ExpensesBot.Api.Authentication;
using ExpensesBot.Data;
using ExpensesBot.ServiceDefaults;

namespace ExpensesBot.Api.Endpoints;

/// <summary>
/// For the developer only (<c>Telegram:AdminChatId</c>). Everyone else gets 404,
/// so the endpoint's existence isn't revealed.
/// </summary>
public static class AdminEndpoints
{
    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/admin")
            .WithTags("Admin")
            .RequireAuthorization()
            .AppOnly();

        // Aggregate counts of users and activity; nothing anyone wrote.
        group.MapGet("/stats", async (ClaimsPrincipal user, IConfiguration configuration, ExpensesDbContext db,
            TimeProvider clock, CancellationToken ct) =>
            IsAdmin(user, configuration)
                ? Results.Ok(await UsageStats.BuildAsync(db, clock.GetUtcNow().UtcDateTime, ct))
                : Results.NotFound());

        return app;
    }

    public static bool IsAdmin(ClaimsPrincipal user, IConfiguration configuration) =>
        long.TryParse(user.FindFirstValue(TelegramAuthenticationDefaults.TelegramIdClaim), out var telegramId) &&
        AdminAccess.IsAdmin(configuration, telegramId);
}
