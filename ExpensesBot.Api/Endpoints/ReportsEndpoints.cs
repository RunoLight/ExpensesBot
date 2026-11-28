using System.Security.Claims;
using ExpensesBot.Api.Application;
using ExpensesBot.Api.Authentication;
using ExpensesBot.Api.Common;

namespace ExpensesBot.Api.Endpoints;

public static class ReportsEndpoints
{
    public static IEndpointRouteBuilder MapReportsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/reports").WithTags("Reports").RequireAuthorization();

        // ?walletId= for a wallet's reports; ?months= how far back (12 by default, up to 36).
        group.MapGet("/", async (ClaimsPrincipal user, ReportService service, CancellationToken ct,
                long? walletId = null, string? currency = null, int months = ReportService.DefaultMonths) =>
            (await service.GetAsync(user.GetUserId(), walletId, currency, months, ct)).ToOk());

        return app;
    }
}
