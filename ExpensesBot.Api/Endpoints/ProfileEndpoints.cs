using System.Security.Claims;
using ExpensesBot.Api.Application;
using ExpensesBot.Api.Authentication;
using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Profile;

namespace ExpensesBot.Api.Endpoints;

public static class ProfileEndpoints
{
    public static IEndpointRouteBuilder MapProfileEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/profile")
            .WithTags("Profile")
            .RequireAuthorization();

        // IsAdmin tells the Mini App to show the developer's usage statistics.
        group.MapGet("/", async (ClaimsPrincipal user, ProfileService service, IConfiguration configuration, CancellationToken ct) =>
        {
            var result = await service.GetAsync(user.GetUserId(), ct);
            return result.IsSuccess
                ? Results.Ok(result.Value! with { IsAdmin = AdminEndpoints.IsAdmin(user, configuration) })
                : result.Error!.ToProblem();
        });

        group.MapPut("/display-currency", async (SetCurrencyRequest request, ClaimsPrincipal user, ProfileService service, CancellationToken ct) =>
        {
            var result = await service.SetDisplayCurrencyAsync(user.GetUserId(), request, ct);
            return result.IsSuccess
                ? Results.Ok(new { DisplayCurrency = result.Value })
                : result.Error!.ToProblem();
        });

        group.MapPut("/entry-currency", async (SetCurrencyRequest request, ClaimsPrincipal user, ProfileService service, CancellationToken ct) =>
        {
            var result = await service.SetEntryCurrencyAsync(user.GetUserId(), request, ct);
            return result.IsSuccess
                ? Results.Ok(new { EntryCurrency = result.Value })
                : result.Error!.ToProblem();
        });

        // Before the split there was one "main currency": older Mini App builds still set it here.
        group.MapPut("/currency", async (SetCurrencyRequest request, ClaimsPrincipal user, ProfileService service, CancellationToken ct) =>
        {
            var result = await service.SetBothCurrenciesAsync(user.GetUserId(), request, ct);
            return result.IsSuccess
                ? Results.Ok(new { DefaultCurrency = result.Value })
                : result.Error!.ToProblem();
        });

        group.MapPut("/default-wallet", async (SetDefaultWalletRequest request, ClaimsPrincipal user, ProfileService service, CancellationToken ct) =>
        {
            var result = await service.SetDefaultWalletAsync(user.GetUserId(), request, ct);
            return result.IsSuccess
                ? Results.Ok(new { DefaultWalletId = result.Value })
                : result.Error!.ToProblem();
        });

        group.MapPut("/default-account", async (SetDefaultAccountRequest request, ClaimsPrincipal user, ProfileService service, CancellationToken ct) =>
        {
            var result = await service.SetDefaultAccountAsync(user.GetUserId(), request, ct);
            return result.IsSuccess
                ? Results.Ok(new { DefaultAccountId = result.Value })
                : result.Error!.ToProblem();
        });

        group.MapPut("/wallet-alerts", async (SetWalletAlertsRequest request, ClaimsPrincipal user, ProfileService service, CancellationToken ct) =>
        {
            var result = await service.SetWalletAlertsAsync(user.GetUserId(), request, ct);
            return result.IsSuccess
                ? Results.Ok(new { WalletAlerts = result.Value })
                : result.Error!.ToProblem();
        });

        group.MapPut("/reports", async (SetReportsRequest request, ClaimsPrincipal user, ProfileService service, CancellationToken ct) =>
            (await service.SetReportsAsync(user.GetUserId(), request, ct)).ToOk());

        group.MapGet("/onboarding", async (ClaimsPrincipal user, ProfileService service, CancellationToken ct) =>
            (await service.GetOnboardingAsync(user.GetUserId(), ct)).ToOk());

        group.MapPut("/onboarding", async (SetOnboardingRequest request, ClaimsPrincipal user, ProfileService service, CancellationToken ct) =>
            (await service.SetOnboardingAsync(user.GetUserId(), request, ct)).ToOk());

        group.MapPut("/language", async (SetLanguageRequest request, ClaimsPrincipal user, ProfileService service, CancellationToken ct) =>
        {
            var result = await service.SetLanguageAsync(user.GetUserId(), request, ct);
            return result.IsSuccess
                ? Results.Ok(new { Language = result.Value })
                : result.Error!.ToProblem();
        });

        group.MapDelete("/", async (ClaimsPrincipal user, ProfileService service, CancellationToken ct) =>
            (await service.DeleteAccountAsync(user.GetUserId(), ct)).ToNoContent())
            .AppOnly();

        return app;
    }
}
