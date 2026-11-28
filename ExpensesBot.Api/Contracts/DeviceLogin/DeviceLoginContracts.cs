namespace ExpensesBot.Api.Contracts.DeviceLogin;

/// <param name="DeviceName">How the phone calls itself ("Pixel 8"); shown in the bot and in the token list.</param>
public sealed record StartDeviceLoginRequest(string? DeviceName);

/// <param name="PollSecret">Kept by the app and sent to /device-login/poll; never shown.</param>
/// <param name="LinkCode">For the bot link: t.me/&lt;bot&gt;?start=login_&lt;LinkCode&gt;.</param>
/// <param name="CheckCode">Four digits the app shows; the bot shows the same ones.</param>
public sealed record DeviceLoginStartedResponse(string PollSecret, string LinkCode, string CheckCode, DateTime ExpiresAtUtc);

public sealed record PollDeviceLoginRequest(string PollSecret);

/// <param name="Status">"pending" (ask again in a couple of seconds), "approved" (with <paramref name="Token"/>) or "gone".</param>
/// <param name="Token">The device token, sent once: <c>Authorization: Bearer eb_…</c> from then on.</param>
public sealed record DeviceLoginPollResponse(string Status, string? Token = null);
