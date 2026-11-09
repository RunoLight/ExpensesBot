using System.Security.Claims;
using ExpensesBot.Api.Application;
using ExpensesBot.Api.Authentication;
using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Reserves;

namespace ExpensesBot.Api.Endpoints;

public static class ReservesEndpoints
{
    public static IEndpointRouteBuilder MapReservesEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/reserves")
            .WithTags("Reserves")
            .RequireAuthorization();

        group.MapGet("/", (ClaimsPrincipal user, ReserveService service, CancellationToken ct) =>
            service.GetAllAsync(user.GetUserId(), ct));

        group.MapPost("/", async (CreateReserveRequest request, ClaimsPrincipal user, ReserveService service, CancellationToken ct) =>
            (await service.CreateAsync(user.GetUserId(), request, ct)).ToCreated(r => $"/api/v1/reserves/{r.Id}"));

        group.MapPut("/{id:long}", async (long id, UpdateReserveRequest request, ClaimsPrincipal user, ReserveService service, CancellationToken ct) =>
            (await service.UpdateAsync(user.GetUserId(), id, request, ct)).ToOk());

        group.MapDelete("/{id:long}", async (long id, ClaimsPrincipal user, ReserveService service, CancellationToken ct) =>
            (await service.DeleteAsync(user.GetUserId(), id, ct)).ToNoContent());

        group.MapPost("/{id:long}/set-aside", async (long id, SetAsideRequest request, ClaimsPrincipal user, ReserveService service, CancellationToken ct) =>
            (await service.SetAsideAsync(user.GetUserId(), id, request, ct)).ToOk());

        group.MapPost("/{id:long}/pay", async (long id, PayReserveRequest request, ClaimsPrincipal user, ReserveService service, CancellationToken ct) =>
            (await service.PayAsync(user.GetUserId(), id, request, ct)).ToOk());

        return app;
    }
}
