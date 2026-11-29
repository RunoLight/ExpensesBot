using Android.App;
using Android.Content;
using Android.Service.Notification;
using ExpensesBot.Mobile.Services;
using ExpensesBot.UI.Services;

namespace ExpensesBot.Mobile.Platforms.Android;

/// <summary>
/// Android hands every notification to a listener the user has allowed (Settings → Notification access).
/// Only those of the apps ticked in the phone panel go further: their title and text are queued for
/// /capture/bank-message, which records payments and ignores everything else ("not a payment").
/// </summary>
[Service(Label = "ExpensesBot", Exported = true, Permission = "android.permission.BIND_NOTIFICATION_LISTENER_SERVICE")]
[IntentFilter(["android.service.notification.NotificationListenerService"])]
public sealed class BankNotificationListener : NotificationListenerService
{
    // A bank may post the same notification again (an update, a re-sort): one entry per text and hour.
    private static readonly Dictionary<string, DateTime> Seen = [];

    public override void OnNotificationPosted(StatusBarNotification? posted)
    {
        if (posted?.Notification is not { } notification || posted.PackageName is not { } package)
            return;

        var services = IPlatformApplication.Current?.Services;
        var phone = services?.GetService<AndroidPhoneCapture>();
        if (services is null || phone is null || !phone.WatchedApps.Contains(package))
            return;

        // A group's summary repeats its children; an ongoing one (a download, a call) is no payment.
        if ((notification.Flags & (NotificationFlags.GroupSummary | NotificationFlags.OngoingEvent)) != 0)
            return;

        var extras = notification.Extras;
        var title = extras?.GetCharSequence(Notification.ExtraTitle)?.ToString();
        var text = extras?.GetCharSequence(Notification.ExtraBigText)?.ToString()
                   ?? extras?.GetCharSequence(Notification.ExtraText)?.ToString();
        if (string.IsNullOrWhiteSpace(text) || !text.Any(char.IsDigit))
            return;

        var message = string.IsNullOrWhiteSpace(title) ? text.Trim() : $"{title.Trim()}\n{text.Trim()}";
        if (!FirstTime(message))
            return;

        _ = SendAsync(services, phone.LabelOf(package), message);
    }

    private static async Task SendAsync(IServiceProvider services, string app, string message)
    {
        await services.GetRequiredService<DeviceSession>().LoadAsync();
        await services.GetRequiredService<CaptureQueue>().EnqueueAsync(app, message);
    }

    private static bool FirstTime(string message)
    {
        var now = DateTime.UtcNow;
        lock (Seen)
        {
            foreach (var old in Seen.Where(x => now - x.Value > TimeSpan.FromHours(1)).Select(x => x.Key).ToList())
                Seen.Remove(old);

            return Seen.TryAdd(message, now);
        }
    }
}
