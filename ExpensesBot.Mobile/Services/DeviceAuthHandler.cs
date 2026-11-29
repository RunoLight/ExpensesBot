using System.Net;
using System.Net.Http.Headers;

namespace ExpensesBot.Mobile.Services;

/// <summary>
/// Sends the device token as <c>Authorization: Bearer eb_…</c>. A 401 means it was revoked (from the
/// token list, or the account is gone): the phone forgets it and shows the sign-in screen.
/// </summary>
public sealed class DeviceAuthHandler(DeviceSession session) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await session.LoadAsync();
        if (session.Token is { } token)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await base.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized && session.Token is not null)
            session.SignOut();

        return response;
    }
}
