using ExpensesBot.Api.Common;

namespace ExpensesBot.Api.Authentication;

/// <summary>
/// Actions a personal access token can't take, only the user in the Mini App: deleting the account,
/// deleting or leaving wallets, inviting and removing members, managing tokens, the developer's
/// statistics. A leaked token (a phone automation, an MCP client) can then read and record, but
/// can't destroy the account or let anyone in.
/// </summary>
public static class AppOnlyEndpoints
{
    public static TBuilder AppOnly<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
            context.HttpContext.User.IsTokenLogin()
                ? Error.Forbidden(t => t.TokensFromAppOnly).ToProblem()
                : await next(context));
}
