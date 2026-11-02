using System.Security.Claims;
using ExpensesBot.Api.Authentication;
using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Feedback;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;

namespace ExpensesBot.Api.Endpoints;

public static class FeedbackEndpoints
{
    public static IEndpointRouteBuilder MapFeedbackEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/feedback")
            .WithTags("Feedback")
            .RequireAuthorization();

        // Saved here; the Worker forwards it to the developer's Telegram chat.
        group.MapPost("/", async (SendFeedbackRequest request, ClaimsPrincipal user, ExpensesDbContext db,
            TimeProvider clock, CancellationToken ct) =>
        {
            var status = await FeedbackInbox.SubmitAsync(db, user.GetUserId(), request.Kind, request.Text, "app",
                request.AppVersion, clock.GetUtcNow().UtcDateTime, ct);

            Result result = status switch
            {
                FeedbackStatus.Saved => Result.Success(),
                FeedbackStatus.Empty => Error.Validation(t => t.FeedbackEmpty),
                FeedbackStatus.TooLong => Error.Validation(t => t.FeedbackTooLong(Feedback.MaxTextLength)),
                _ => Error.Conflict(t => t.FeedbackTooMany)
            };

            return result.ToNoContent();
        });

        return app;
    }
}
