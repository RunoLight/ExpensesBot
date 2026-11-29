using ExpensesBot.Mobile.Services;
using ExpensesBot.UI.Localization;
using ExpensesBot.UI.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.LifecycleEvents;

namespace ExpensesBot.Mobile;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();

        // ApiBaseUrl and BotUsername, the same keys as the Mini App's wwwroot/appsettings.json.
        using (var settings = FileSystem.OpenAppPackageFileAsync("appsettings.json").GetAwaiter().GetResult())
            builder.Configuration.AddJsonStream(CopyOf(settings));

        var apiBaseUrl = builder.Configuration["ApiBaseUrl"] is { Length: > 0 } url ? url : "https://expensesbot.redlightforge.com/";

        builder.Services.AddMauiBlazorWebView();

        // The shared screens' services.
        builder.Services.AddScoped<TelegramService>();
        builder.Services.AddScoped<LanguageState>();
        builder.Services.AddSingleton<DeviceSession>();
        builder.Services.AddTransient<DeviceAuthHandler>();
        builder.Services
            .AddHttpClient<ExpensesApiClient>(client =>
            {
                client.BaseAddress = new Uri(apiBaseUrl);
                client.Timeout = TimeSpan.FromSeconds(30);
            })
            .AddHttpMessageHandler<DeviceAuthHandler>();

        // What only the phone does.
        builder.Services.AddSingleton(sp =>
        {
            var session = sp.GetRequiredService<DeviceSession>();
            return new CaptureQueue(() => sp.GetRequiredService<ExpensesApiClient>(), new FileCaptureStore(),
                () => session.IsSignedIn, TimeProvider.System);
        });
        builder.Services.AddSingleton<ReceiptUpload>();
#if ANDROID
        builder.Services.AddSingleton<Platforms.Android.AndroidPhoneCapture>();
        builder.Services.AddSingleton<IPhoneCapture>(sp => sp.GetRequiredService<Platforms.Android.AndroidPhoneCapture>());

        // Back from the settings screen (notification access granted?) or the bot (signed in?): look again.
        builder.ConfigureLifecycleEvents(events => events.AddAndroid(android => android.OnResume(activity =>
        {
            IPlatformApplication.Current?.Services.GetService<Platforms.Android.AndroidPhoneCapture>()?.Refresh();
            _ = IPlatformApplication.Current?.Services.GetService<CaptureQueue>()?.SendPendingAsync();
        })));
#endif

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }

    // The package stream can't seek; the JSON provider reads it after this method returns.
    private static MemoryStream CopyOf(Stream stream)
    {
        var copy = new MemoryStream();
        stream.CopyTo(copy);
        copy.Position = 0;
        return copy;
    }
}
