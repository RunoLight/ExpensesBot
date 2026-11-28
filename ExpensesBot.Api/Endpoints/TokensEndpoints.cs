using System.Security.Claims;
using ExpensesBot.Api.Application;
using ExpensesBot.Api.Authentication;
using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Tokens;

namespace ExpensesBot.Api.Endpoints;

public static class TokensEndpoints
{
    public static IEndpointRouteBuilder MapTokensEndpoints(this IEndpointRouteBuilder app)
    {
        // Only from the Mini App: a token can't make or revoke tokens, so a leaked one can't entrench itself.
        var group = app.MapGroup("/profile/tokens")
            .WithTags("Profile")
            .RequireAuthorization()
            .AddEndpointFilter(async (context, next) =>
                context.HttpContext.User.IsTokenLogin()
                    ? Error.Forbidden(t => t.TokensFromAppOnly).ToProblem()
                    : await next(context));

        group.MapGet("/", (ClaimsPrincipal user, ApiTokenService service, CancellationToken ct) =>
            service.GetAllAsync(user.GetUserId(), ct));

        group.MapPost("/", async (CreateApiTokenRequest request, ClaimsPrincipal user, ApiTokenService service, CancellationToken ct) =>
            (await service.CreateAsync(user.GetUserId(), request, ct)).ToOk());

        group.MapDelete("/{id:long}", async (long id, ClaimsPrincipal user, ApiTokenService service, CancellationToken ct) =>
            (await service.DeleteAsync(user.GetUserId(), id, ct)).ToNoContent());

        return app;
    }
}
