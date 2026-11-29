using Android.App;
using Android.Runtime;

namespace ExpensesBot.Mobile.Platforms.Android;

/// <summary>
/// Also started on its own when a notification arrives and the app isn't running: the listener service
/// then finds the same services (the queue, the session) through <see cref="IPlatformApplication.Current"/>.
/// </summary>
[Application]
public sealed class MainApplication(IntPtr handle, JniHandleOwnership ownership) : MauiApplication(handle, ownership)
{
    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
