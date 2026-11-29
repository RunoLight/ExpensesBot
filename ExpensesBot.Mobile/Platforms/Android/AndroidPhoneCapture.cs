using Android.Content;
using Android.Content.PM;
using AndroidX.Core.App;
using ExpensesBot.Mobile.Services;
using ExpensesBot.UI.Services;
using Application = Android.App.Application;

namespace ExpensesBot.Mobile.Platforms.Android;

/// <summary>The phone panel's view of Android: notification access, installed apps, the ticked ones.</summary>
public sealed class AndroidPhoneCapture : IPhoneCapture
{
    private const string WatchedKey = "watched_apps";

    private readonly DeviceSession _session;
    private readonly CaptureQueue _queue;
    private HashSet<string> _watched;

    public AndroidPhoneCapture(DeviceSession session, CaptureQueue queue)
    {
        _session = session;
        _queue = queue;
        _watched = Preferences.Default.Get(WatchedKey, "").Split('|', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        _queue.Changed += () => Changed?.Invoke();
    }

    public event Action? Changed;

    private static Context Context => Application.Context;

    public bool NotificationAccessGranted =>
        NotificationManagerCompat.GetEnabledListenerPackages(Context)?.Contains(Context.PackageName!) == true;

    public void OpenNotificationAccessSettings()
    {
        var intent = new Intent(global::Android.Provider.Settings.ActionNotificationListenerSettings)
            .AddFlags(ActivityFlags.NewTask);
        Context.StartActivity(intent);
    }

    public Task<IReadOnlyList<PhoneApp>> GetAppsAsync() => Task.Run<IReadOnlyList<PhoneApp>>(() =>
    {
        var launcher = new Intent(Intent.ActionMain).AddCategory(Intent.CategoryLauncher);
        var packageManager = Context.PackageManager!;
        return packageManager.QueryIntentActivities(launcher, PackageInfoFlags.MatchAll)
            .Where(x => x.ActivityInfo?.PackageName is { } p && p != Context.PackageName)
            .Select(x => new PhoneApp(x.ActivityInfo!.PackageName!, x.LoadLabel(packageManager)?.ToString() ?? x.ActivityInfo.PackageName!))
            .DistinctBy(x => x.PackageName)
            .ToList();
    });

    public IReadOnlyCollection<string> WatchedApps => _watched;

    public void SetWatched(string packageName, bool watched)
    {
        var next = new HashSet<string>(_watched);
        if (watched)
            next.Add(packageName);
        else
            next.Remove(packageName);

        _watched = next;
        Preferences.Default.Set(WatchedKey, string.Join('|', next));
        Changed?.Invoke();
    }

    public IReadOnlyList<CapturedNotification> Recent => _queue.Recent;

    public string DeviceName => DeviceSession.DeviceName;

    public Task SignOutAsync()
    {
        _session.SignOut();
        return Task.CompletedTask;
    }

    /// <summary>An app's name for the list of sent notifications.</summary>
    public string LabelOf(string packageName)
    {
        try
        {
            var packageManager = Context.PackageManager!;
            return packageManager.GetApplicationLabel(packageManager.GetApplicationInfo(packageName, 0)) ?? packageName;
        }
        catch (PackageManager.NameNotFoundException)
        {
            return packageName;
        }
    }

    /// <summary>Back from the settings screen: access may have changed.</summary>
    public void Refresh() => Changed?.Invoke();
}
