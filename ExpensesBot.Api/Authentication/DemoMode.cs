using System.Security.Claims;
using ExpensesBot.Api.Common;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;

namespace ExpensesBot.Api.Authentication;

/// <summary>
/// The public demo: with <c>Demo:Enabled</c>, anyone may look around a made-up household by
/// sending <c>Authorization: demo en</c> (or <c>demo ru</c>) — no Telegram needed. It's read-only:
/// the household is rebuilt every day and nothing anyone sends changes it.
/// </summary>
public sealed class DemoMode(IConfiguration configuration, TimeProvider clock)
{
    public const string AuthorizationPrefix = "demo";
    public const string Method = "demo";

    // Two first visitors of a day must not both rebuild the household.
    private readonly SemaphoreSlim _building = new(1, 1);

    public bool Enabled => configuration.GetValue("Demo:Enabled", false);

    public async Task<User> UserAsync(ExpensesDbContext db, string? language, CancellationToken ct)
    {
        var supported = Languages.TryNormalize(language, out var normalized) ? normalized : Languages.Default;
        await _building.WaitAsync(ct);
        try
        {
            return await DemoData.EnsureAsync(db, supported, clock.GetUtcNow().UtcDateTime, ct);
        }
        finally
        {
            _building.Release();
        }
    }
}

public static class DemoModeExtensions
{
    public static bool IsDemo(this ClaimsPrincipal principal) =>
        principal.FindFirstValue(TelegramAuthenticationDefaults.MethodClaim) == DemoMode.Method;

    /// <summary>The demo only reads: anything that would change data is refused, in the visitor's language.</summary>
    public static IApplicationBuilder UseReadOnlyDemo(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (context.User.IsDemo() && !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method) &&
                !HttpMethods.IsOptions(context.Request.Method))
            {
                await Error.Forbidden(t => t.DemoReadOnly).ToProblem().ExecuteAsync(context);
                return;
            }

            await next(context);
        });
}
