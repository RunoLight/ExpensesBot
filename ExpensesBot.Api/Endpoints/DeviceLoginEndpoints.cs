using ExpensesBot.Api.Application;
using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.DeviceLogin;

namespace ExpensesBot.Api.Endpoints;

public static class DeviceLoginEndpoints
{
    /// <summary>
    /// The Android app signs in through the bot: start a login, open the bot link, poll until the user
    /// confirms. Anonymous by nature; the rate limiter's per-address bucket keeps it in check.
    /// </summary>
    public static IEndpointRouteBuilder MapDeviceLoginEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/device-login").WithTags("Device login").AllowAnonymous();

        group.MapPost("/", async (StartDeviceLoginRequest request, DeviceLoginService service, CancellationToken ct) =>
            (await service.StartAsync(request, ct)).ToOk());

        group.MapPost("/poll", (PollDeviceLoginRequest request, DeviceLoginService service, CancellationToken ct) =>
            service.PollAsync(request, ct));

        return app;
    }
}
