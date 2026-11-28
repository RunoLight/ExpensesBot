using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ExpensesBot.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using ZXing;
using ZXing.QrCode;

namespace ExpensesBot.Api.Tests.Endpoints;

/// <summary>The Android app signs in through the bot and then acts as the app; receipts shared to it are recorded.</summary>
public class DeviceLoginTests(CustomWebApplicationFactory factory) : IClassFixture<CustomWebApplicationFactory>
{
    private async Task<string> SignInAsync(long telegramUserId, string device)
    {
        // The user exists already (they use the bot).
        (await factory.CreateClientForDevUser(telegramUserId).GetAsync("/api/v1/profile")).EnsureSuccessStatusCode();

        var anonymous = factory.CreateClient();
        var started = await (await anonymous.PostAsJsonAsync("/api/v1/device-login", new { DeviceName = device }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var secret = started.GetProperty("pollSecret").GetString()!;
        started.GetProperty("checkCode").GetString().Should().MatchRegex(@"^\d{4}$");

        var waiting = await (await anonymous.PostAsJsonAsync("/api/v1/device-login/poll", new { PollSecret = secret }))
            .Content.ReadFromJsonAsync<JsonElement>();
        waiting.GetProperty("status").GetString().Should().Be("pending");

        // What the bot does when the user taps "Sign in".
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
            var login = await DeviceLogins.FindWaitingAsync(db, started.GetProperty("linkCode").GetString()!, DateTime.UtcNow, default);
            var userId = await db.Users.Where(u => u.TelegramUserId == telegramUserId).Select(u => u.Id).SingleAsync();
            (await DeviceLogins.AnswerAsync(db, login!.Id, userId, approve: true, DateTime.UtcNow, default)).Should().BeTrue();
        }

        var approved = await (await anonymous.PostAsJsonAsync("/api/v1/device-login/poll", new { PollSecret = secret }))
            .Content.ReadFromJsonAsync<JsonElement>();
        approved.GetProperty("status").GetString().Should().Be("approved");

        var again = await (await anonymous.PostAsJsonAsync("/api/v1/device-login/poll", new { PollSecret = secret }))
            .Content.ReadFromJsonAsync<JsonElement>();
        again.GetProperty("status").GetString().Should().Be("gone", "the token is handed out once");

        return approved.GetProperty("token").GetString()!;
    }

    private HttpClient WithToken(string token)
    {
        var http = factory.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return http;
    }

    [Fact]
    public async Task AConfirmedDevice_ActsAsTheApp_AndIsSignedOutByRevokingIt()
    {
        var token = await SignInAsync(770000111, "Pixel 8");
        var phone = WithToken(token);

        // Unlike a personal access token, the app may manage tokens.
        var tokens = await phone.GetFromJsonAsync<JsonElement>("/api/v1/profile/tokens");
        var mine = tokens.EnumerateArray().Single();
        mine.GetProperty("name").GetString().Should().Be("📱 Pixel 8");
        mine.GetProperty("isDevice").GetBoolean().Should().BeTrue();

        (await phone.DeleteAsync($"/api/v1/profile/tokens/{mine.GetProperty("id").GetInt64()}")).StatusCode
            .Should().Be(HttpStatusCode.NoContent);
        (await phone.GetAsync("/api/v1/profile")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ARefusedOrUnknownLogin_GivesNothing()
    {
        var anonymous = factory.CreateClient();
        var started = await (await anonymous.PostAsJsonAsync("/api/v1/device-login", new { DeviceName = "Stranger" }))
            .Content.ReadFromJsonAsync<JsonElement>();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
            var login = await DeviceLogins.FindWaitingAsync(db, started.GetProperty("linkCode").GetString()!, DateTime.UtcNow, default);
            await DeviceLogins.AnswerAsync(db, login!.Id, 1, approve: false, DateTime.UtcNow, default);
        }

        foreach (var secret in new[] { started.GetProperty("pollSecret").GetString(), "made-up", "" })
        {
            var poll = await (await anonymous.PostAsJsonAsync("/api/v1/device-login/poll", new { PollSecret = secret }))
                .Content.ReadFromJsonAsync<JsonElement>();
            poll.GetProperty("status").GetString().Should().Be("gone");
            poll.TryGetProperty("token", out var t).Should().BeTrue();
            t.ValueKind.Should().Be(JsonValueKind.Null);
        }
    }

    [Fact]
    public async Task AReceiptSharedToTheApp_IsRecordedFromItsQr()
    {
        var phone = WithToken(await SignInAsync(770000222, "Galaxy"));
        var qr = Convert.ToBase64String(QrPng("t=20261128T1830&s=1234.50&fn=7380440700000001&i=12345&fp=1234567890&n=1"));

        var captured = await (await phone.PostAsJsonAsync("/api/v1/capture/receipt", new { Image = qr }))
            .Content.ReadFromJsonAsync<JsonElement>();
        captured.GetProperty("status").GetString().Should().Be("created");
        captured.GetProperty("transaction").GetProperty("amountMinor").GetInt64().Should().Be(1_234_50);

        (await (await phone.PostAsJsonAsync("/api/v1/capture/receipt", new { Image = qr })).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("status").GetString().Should().Be("duplicate");

        (await (await phone.PostAsJsonAsync("/api/v1/capture/receipt", new { Image = Convert.ToBase64String([1, 2, 3]) }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString().Should().Be("not_understood");

        (await phone.PostAsJsonAsync("/api/v1/capture/receipt", new { Image = "not base64!" })).StatusCode
            .Should().Be(HttpStatusCode.BadRequest);
    }

    private static byte[] QrPng(string text)
    {
        var matrix = new QRCodeWriter().encode(text, BarcodeFormat.QR_CODE, 400, 400);
        using var bitmap = new SKBitmap(matrix.Width, matrix.Height);
        for (var y = 0; y < matrix.Height; y++)
            for (var x = 0; x < matrix.Width; x++)
                bitmap.SetPixel(x, y, matrix[x, y] ? SKColors.Black : SKColors.White);

        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }
}
