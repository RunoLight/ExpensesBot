using System.Net;
using System.Text;
using Bunit;
using ExpensesBot.UI.Components;
using ExpensesBot.UI.Services;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace ExpensesBot.UI.Tests.Components;

/// <summary>The Android app's own screens: signing in through the bot and the phone's capture settings.</summary>
public class DeviceSignInTests : BunitContext
{
    private readonly Queue<string> _answers = new();

    public DeviceSignInTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddScoped<TelegramService>();
        Services.AddSingleton(new ExpensesApiClient(new HttpClient(new Scripted(_answers)) { BaseAddress = new Uri("http://api/") }));
    }

    [Fact]
    public async Task ItShowsTheCode_OpensTheBot_AndHandsOverTheToken()
    {
        _answers.Enqueue("""{"pollSecret":"s","linkCode":"LINK","checkCode":"4821","expiresAtUtc":"2030-01-01T00:00:00Z"}""");
        _answers.Enqueue("""{"status":"pending"}""");
        _answers.Enqueue("""{"status":"approved","token":"eb_device"}""");
        var token = new TaskCompletionSource<string>();

        var cut = Render<DeviceSignIn>(p => p
            .Add(x => x.BotUsername, "@my_bot")
            .Add(x => x.PollEvery, TimeSpan.FromMilliseconds(10))
            .Add(x => x.OnSignedIn, (string t) => { token.TrySetResult(t); }));

        await cut.Find("button").ClickAsync(new());

        cut.WaitForAssertion(() => cut.Find(".sign-in__code").TextContent.Should().Be("4821"));
        JSInterop.VerifyInvoke("telegramApp.openLink").Arguments[0].Should().Be("https://t.me/my_bot?start=login_LINK");
        (await token.Task.WaitAsync(TimeSpan.FromSeconds(3))).Should().Be("eb_device");
    }

    [Fact]
    public async Task ARefusedLogin_OffersToStartAgain()
    {
        _answers.Enqueue("""{"pollSecret":"s","linkCode":"LINK","checkCode":"0001","expiresAtUtc":"2030-01-01T00:00:00Z"}""");
        _answers.Enqueue("""{"status":"gone"}""");

        var cut = Render<DeviceSignIn>(p => p
            .Add(x => x.BotUsername, "my_bot")
            .Add(x => x.PollEvery, TimeSpan.FromMilliseconds(10)));
        await cut.Find("button").ClickAsync(new());

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("expired"), TimeSpan.FromSeconds(3));
    }

    private sealed class Scripted(Queue<string> answers) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(answers.Count > 0 ? answers.Dequeue() : """{"status":"pending"}""", Encoding.UTF8, "application/json")
            });
    }
}

public class PhoneCapturePanelTests : BunitContext
{
    private sealed class FakePhone : IPhoneCapture
    {
        public bool NotificationAccessGranted { get; set; }
        public int SettingsOpened { get; private set; }
        public void OpenNotificationAccessSettings() => SettingsOpened++;

        public Task<IReadOnlyList<PhoneApp>> GetAppsAsync() => Task.FromResult<IReadOnlyList<PhoneApp>>(
        [
            new("com.idram.bank", "Idram"), new("am.ameriabank.mobile", "Ameriabank"), new("com.whatsapp", "WhatsApp")
        ]);

        public HashSet<string> Watched { get; } = ["com.idram.bank"];
        public IReadOnlyCollection<string> WatchedApps => Watched;

        public void SetWatched(string packageName, bool watched)
        {
            if (watched) Watched.Add(packageName); else Watched.Remove(packageName);
            Changed?.Invoke();
        }

        public IReadOnlyList<CapturedNotification> Recent { get; set; } = [];
        public string DeviceName => "Pixel";
        public bool SignedOut { get; private set; }
        public Task SignOutAsync() { SignedOut = true; return Task.CompletedTask; }
        public event Action? Changed;
    }

    [Fact]
    public void BanksAreOffered_OtherAppsOnlyOnRequest_AndTickingWatchesThem()
    {
        var phone = new FakePhone();
        var cut = Render<PhoneCapturePanel>(p => p.Add(x => x.Phone, phone));

        cut.Markup.Should().Contain("Notification access is off").And.Contain("Ameriabank").And.NotContain("WhatsApp");
        cut.Find("button.btn--primary").Click();
        phone.SettingsOpened.Should().Be(1);

        var ameria = cut.FindAll(".phone__apps input").Single(i => i.Parent!.TextContent.Contains("Ameriabank"));
        ameria.Change(true);
        phone.Watched.Should().BeEquivalentTo(["com.idram.bank", "am.ameriabank.mobile"]);

        cut.FindAll("button").Single(b => b.TextContent.Contains("Show all apps")).Click();
        cut.Markup.Should().Contain("WhatsApp");
    }

    [Fact]
    public void RecentNotifications_SayWhatTheServerDid_AndSigningOutAsksFirst()
    {
        JSInterop.Setup<bool>("telegramApp.confirm", _ => true).SetResult(true);
        var phone = new FakePhone
        {
            NotificationAccessGranted = true,
            Recent = [new CapturedNotification(new DateTime(2026, 11, 29, 9, 30, 0), "Idram", "Payment 5000 AMD", "created", "5000 AMD · SAS")]
        };

        var cut = Render<PhoneCapturePanel>(p => p.Add(x => x.Phone, phone));
        cut.Markup.Should().Contain("Notification access is on").And.Contain("5000 AMD · SAS").And.Contain("recorded");

        cut.Find(".phone__signout").Click();
        cut.WaitForAssertion(() => phone.SignedOut.Should().BeTrue());
    }
}
