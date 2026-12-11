using ExpensesBot.Api.Authentication;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ExpensesBot.Api.Services;

/// <summary>
/// Says in <c>/health</c> whether the public demo is switched on ("enabled" / "disabled"). It's a
/// setting, not a fault, so it's always Healthy; the deploy workflow reads the description and
/// fails when the demo the README links to is off on the server.
/// </summary>
public sealed class DemoHealthCheck(DemoMode demo) : IHealthCheck
{
    public const string Enabled = "enabled";
    public const string Disabled = "disabled";

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(HealthCheckResult.Healthy(demo.Enabled ? Enabled : Disabled));
}
