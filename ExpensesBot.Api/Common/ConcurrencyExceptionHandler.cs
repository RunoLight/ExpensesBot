using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Api.Common;

/// <summary>
/// An edit that lost to a concurrent one (<see cref="Data.Entities.IVersioned"/>) and wasn't retried by its
/// service is the caller's to resolve: 409 with a reason, not 500.
/// </summary>
public sealed class ConcurrencyExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not DbUpdateConcurrencyException)
            return false;

        await Error.Conflict(t => t.ChangedMeanwhile).ToProblem().ExecuteAsync(httpContext);
        return true;
    }
}
