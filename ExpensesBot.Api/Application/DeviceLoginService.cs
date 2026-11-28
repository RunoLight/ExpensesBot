using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.DeviceLogin;
using ExpensesBot.Data;

namespace ExpensesBot.Api.Application;

/// <summary>Signing in to the Android app through the bot; the steps are in <see cref="DeviceLogins"/>.</summary>
public sealed class DeviceLoginService(ExpensesDbContext db, TimeProvider clock)
{
    public async Task<Result<DeviceLoginStartedResponse>> StartAsync(StartDeviceLoginRequest request, CancellationToken ct) =>
        await DeviceLogins.StartAsync(db, request.DeviceName, clock.GetUtcNow().UtcDateTime, ct) is { } started
            ? new DeviceLoginStartedResponse(started.PollSecret, started.LinkCode, started.CheckCode, started.ExpiresAtUtc)
            : Error.Conflict(t => t.TooManyRequests);

    public async Task<DeviceLoginPollResponse> PollAsync(PollDeviceLoginRequest request, CancellationToken ct)
    {
        var result = await DeviceLogins.PollAsync(db, request.PollSecret, clock.GetUtcNow().UtcDateTime, ct);
        return result.State switch
        {
            DeviceLogins.PollState.Approved => new DeviceLoginPollResponse("approved", result.Token),
            DeviceLogins.PollState.Pending => new DeviceLoginPollResponse("pending"),
            _ => new DeviceLoginPollResponse("gone")
        };
    }
}
