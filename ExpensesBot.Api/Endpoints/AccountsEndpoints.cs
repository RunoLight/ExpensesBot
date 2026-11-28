using System.Security.Claims;
using ExpensesBot.Api.Application;
using ExpensesBot.Api.Authentication;
using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Accounts;

namespace ExpensesBot.Api.Endpoints;

public static class AccountsEndpoints
{
    public static IEndpointRouteBuilder MapAccountsEndpoints(this IEndpointRouteBuilder app)
    {
        var accounts = app.MapGroup("/accounts")
            .WithTags("Accounts")
            .RequireAuthorization();

        accounts.MapGet("/", (ClaimsPrincipal user, AccountService service, CancellationToken ct, string? currency = null) =>
            service.GetAllAsync(user.GetUserId(), currency, ct));

        accounts.MapPost("/", async (CreateAccountRequest request, ClaimsPrincipal user, AccountService service, CancellationToken ct) =>
            (await service.CreateAsync(user.GetUserId(), request, ct)).ToCreated(a => $"/api/v1/accounts/{a.Id}"));

        accounts.MapPut("/{id:long}", async (long id, UpdateAccountRequest request, ClaimsPrincipal user, AccountService service, CancellationToken ct) =>
            (await service.UpdateAsync(user.GetUserId(), id, request, ct)).ToOk());

        accounts.MapDelete("/{id:long}", async (long id, ClaimsPrincipal user, AccountService service, CancellationToken ct) =>
            (await service.DeleteAsync(user.GetUserId(), id, ct)).ToNoContent());

        // ?from=2026-09-01&to=2026-11-28 (the last 90 days by default, up to a year); from=to gives one day's balance.
        accounts.MapGet("/{id:long}/history", async (long id, ClaimsPrincipal user, AccountService service, CancellationToken ct,
                DateOnly? from = null, DateOnly? to = null) =>
            (await service.GetHistoryAsync(user.GetUserId(), id, from, to, ct)).ToOk());

        accounts.MapPost("/{id:long}/reconcile", async (long id, ReconcileAccountRequest request, ClaimsPrincipal user, AccountService service, CancellationToken ct) =>
            (await service.ReconcileAsync(user.GetUserId(), id, request, ct)).ToOk());

        var transfers = app.MapGroup("/transfers")
            .WithTags("Accounts")
            .RequireAuthorization();

        transfers.MapGet("/", (ClaimsPrincipal user, AccountService service, CancellationToken ct, long? accountId = null, int limit = 50) =>
            service.GetTransfersAsync(user.GetUserId(), accountId, limit, ct));

        transfers.MapPost("/", async (CreateTransferRequest request, ClaimsPrincipal user, AccountService service, CancellationToken ct) =>
            (await service.CreateTransferAsync(user.GetUserId(), request, ct)).ToCreated(t => $"/api/v1/transfers/{t.Id}"));

        transfers.MapDelete("/{id:long}", async (long id, ClaimsPrincipal user, AccountService service, CancellationToken ct) =>
            (await service.DeleteTransferAsync(user.GetUserId(), id, ct)).ToNoContent());

        return app;
    }
}
