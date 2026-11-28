namespace ExpensesBot.UI.Services;

/// <summary>
/// What a phone can do for the app beyond the screens: watch bank apps' notifications and send them to
/// the API as they arrive. Registered only by the Android app (ExpensesBot.Mobile); in the Telegram
/// Mini App there is none, and the screens that use it hide themselves.
/// </summary>
public interface IPhoneCapture
{
    /// <summary>The user allowed the app to read notifications (Android: Settings → Notification access).</summary>
    bool NotificationAccessGranted { get; }

    /// <summary>Opens the system screen where that access is given.</summary>
    void OpenNotificationAccessSettings();

    /// <summary>Apps on the phone a notification could come from, by name.</summary>
    Task<IReadOnlyList<PhoneApp>> GetAppsAsync();

    /// <summary>Package names whose notifications are sent; nothing else ever leaves the phone.</summary>
    IReadOnlyCollection<string> WatchedApps { get; }

    void SetWatched(string packageName, bool watched);

    /// <summary>The last notifications sent, newest first, with what the server made of them.</summary>
    IReadOnlyList<CapturedNotification> Recent { get; }

    /// <summary>"Pixel 8".</summary>
    string DeviceName { get; }

    /// <summary>Forgets the device token; the app shows the sign-in screen again.</summary>
    Task SignOutAsync();

    /// <summary>Something above changed (access granted in settings, a notification sent).</summary>
    event Action? Changed;
}

public sealed record PhoneApp(string PackageName, string Label);

/// <param name="Status">The API's answer: "created", "duplicate", "not_understood", or "queued" while offline.</param>
public sealed record CapturedNotification(DateTime AtLocal, string App, string Text, string Status, string? Summary);
