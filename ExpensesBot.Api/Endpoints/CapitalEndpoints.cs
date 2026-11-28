using System.Security.Claims;
using ExpensesBot.Api.Application;
using ExpensesBot.Api.Authentication;
using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Capital;
using ExpensesBot.Api.Contracts.Reconciliation;

namespace ExpensesBot.Api.Endpoints;

public static class CapitalEndpoints
{
    public static IEndpointRouteBuilder MapCapitalEndpoints(this IEndpointRouteBuilder app)
    {
        var capital = app.MapGroup("/capital").WithTags("Capital").RequireAuthorization();

        // ?walletId= shows a wallet's capital; without it the user's own.
        capital.MapGet("/", async (ClaimsPrincipal user, CapitalService service, CancellationToken ct, long? walletId = null, string? currency = null) =>
            (await service.GetAsync(user.GetUserId(), walletId, currency, ct)).ToOk());

        // One screen to bring balances, valuations, debts and planned amounts in line with reality.
        var reconciliation = app.MapGroup("/reconciliation").WithTags("Capital").RequireAuthorization();

        reconciliation.MapGet("/", async (ClaimsPrincipal user, ReconciliationService service, CancellationToken ct, long? walletId = null) =>
            (await service.GetAsync(user.GetUserId(), walletId, ct)).ToOk());

        reconciliation.MapPost("/", async (ReconcileRequest request, ClaimsPrincipal user, ReconciliationService service, CancellationToken ct) =>
            (await service.ApplyAsync(user.GetUserId(), request, ct)).ToOk());

        var assets = app.MapGroup("/assets").WithTags("Capital").RequireAuthorization();

        assets.MapPost("/", async (CreateAssetRequest request, ClaimsPrincipal user, CapitalService service, CancellationToken ct) =>
            (await service.CreateAssetAsync(user.GetUserId(), request, ct)).ToCreated(a => $"/api/v1/assets/{a.Id}"));

        assets.MapPut("/{id:long}", async (long id, UpdateAssetRequest request, ClaimsPrincipal user, CapitalService service, CancellationToken ct) =>
            (await service.UpdateAssetAsync(user.GetUserId(), id, request, ct)).ToOk());

        assets.MapDelete("/{id:long}", async (long id, ClaimsPrincipal user, CapitalService service, CancellationToken ct) =>
            (await service.DeleteAssetAsync(user.GetUserId(), id, ct)).ToNoContent());

        assets.MapGet("/{id:long}/valuations", async (long id, ClaimsPrincipal user, CapitalService service, CancellationToken ct) =>
            (await service.GetValuationsAsync(user.GetUserId(), id, ct)).ToOk());

        assets.MapPost("/{id:long}/valuations", async (long id, ValueAssetRequest request, ClaimsPrincipal user, CapitalService service, CancellationToken ct) =>
            (await service.ValueAssetAsync(user.GetUserId(), id, request, ct)).ToOk());

        assets.MapPost("/{id:long}/trades", async (long id, TradeRequest request, ClaimsPrincipal user, CapitalService service, CancellationToken ct) =>
            (await service.TradeAsync(user.GetUserId(), id, request, ct)).ToOk());

        assets.MapPost("/{id:long}/payouts", async (long id, PayoutRequest request, ClaimsPrincipal user, CapitalService service, CancellationToken ct) =>
            (await service.RecordPayoutAsync(user.GetUserId(), id, request, ct)).ToOk());

        app.MapGroup("/securities").WithTags("Capital").RequireAuthorization()
            .MapGet("/{ticker}", async (string ticker, CapitalService service, CancellationToken ct) =>
                (await service.FindSecurityAsync(ticker, ct)).ToOk());

        var liabilities = app.MapGroup("/liabilities").WithTags("Capital").RequireAuthorization();

        liabilities.MapPost("/", async (CreateLiabilityRequest request, ClaimsPrincipal user, CapitalService service, CancellationToken ct) =>
            (await service.CreateLiabilityAsync(user.GetUserId(), request, ct)).ToCreated(l => $"/api/v1/liabilities/{l.Id}"));

        liabilities.MapPut("/{id:long}", async (long id, UpdateLiabilityRequest request, ClaimsPrincipal user, CapitalService service, CancellationToken ct) =>
            (await service.UpdateLiabilityAsync(user.GetUserId(), id, request, ct)).ToOk());

        liabilities.MapDelete("/{id:long}", async (long id, ClaimsPrincipal user, CapitalService service, CancellationToken ct) =>
            (await service.DeleteLiabilityAsync(user.GetUserId(), id, ct)).ToNoContent());

        liabilities.MapPost("/{id:long}/repay", async (long id, RepayLiabilityRequest request, ClaimsPrincipal user, CapitalService service, CancellationToken ct) =>
            (await service.RepayAsync(user.GetUserId(), id, request, ct)).ToOk());

        liabilities.MapGet("/{id:long}/schedule", async (long id, ClaimsPrincipal user, CapitalService service, CancellationToken ct) =>
            (await service.GetScheduleAsync(user.GetUserId(), id, ct)).ToOk());

        return app;
    }
}
