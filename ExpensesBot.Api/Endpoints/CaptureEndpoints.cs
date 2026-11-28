using System.Security.Claims;
using ExpensesBot.Api.Application;
using ExpensesBot.Api.Authentication;
using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Capture;
using ExpensesBot.Api.Contracts.Import;

namespace ExpensesBot.Api.Endpoints;

public static class CaptureEndpoints
{
    public static IEndpointRouteBuilder MapCaptureEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/capture").WithTags("Capture").RequireAuthorization();

        // For phone automations: the bank's SMS or push as text, signed in with a personal access token.
        group.MapPost("/bank-message", async (CaptureBankMessageRequest request, ClaimsPrincipal user, CaptureService service, CancellationToken ct) =>
            (await service.CaptureAsync(user.GetUserId(), request, ct)).ToOk());

        // For the iPhone's Apple Pay automation in Shortcuts: amount, merchant and card as separate fields.
        group.MapPost("/payment", async (CapturePaymentRequest request, ClaimsPrincipal user, CaptureService service, CancellationToken ct) =>
            (await service.CapturePaymentAsync(user.GetUserId(), request, ct)).ToOk());

        // A receipt photo shared to the Android app: the fiscal QR or, when set up, a vision model reads it.
        group.MapPost("/receipt", async (CaptureReceiptRequest request, ClaimsPrincipal user, CaptureService service, CancellationToken ct) =>
            (await service.CaptureReceiptAsync(user.GetUserId(), request, ct)).ToOk());

        // A bank statement (CSV): Commit=false previews new rows and duplicates, Commit=true imports them.
        var import = app.MapGroup("/import").WithTags("Capture").RequireAuthorization();
        import.MapPost("/statement", async (StatementImportRequest request, ClaimsPrincipal user, ImportService service, CancellationToken ct) =>
            (await service.ImportAsync(user.GetUserId(), request, ct)).ToOk());

        return app;
    }
}
