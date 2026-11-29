using System.Globalization;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Widget;
using ExpensesBot.Mobile.Services;

namespace ExpensesBot.Mobile.Platforms.Android;

/// <summary>
/// The app's only screen, and the target of "Share" for images: a photo of a receipt shared from the
/// gallery or the camera is sent to the API and the answer shown in a toast.
/// </summary>
[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode |
                           ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
[IntentFilter([Intent.ActionSend], Categories = [Intent.CategoryDefault], DataMimeType = "image/*", Label = "ExpensesBot")]
public sealed class MainActivity : MauiAppCompatActivity
{
    /// <summary>Phone photos are large; the QR code reads as well from this and the upload is a fraction.</summary>
    private const int MaxSide = 2560;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _ = HandleShareAsync(Intent);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        _ = HandleShareAsync(intent);
    }

    private async Task HandleShareAsync(Intent? intent)
    {
        if (intent?.Action != Intent.ActionSend || intent.Type?.StartsWith("image/", StringComparison.Ordinal) != true)
            return;

        var uri = OperatingSystem.IsAndroidVersionAtLeast(33)
            ? intent.GetParcelableExtra(Intent.ExtraStream, Java.Lang.Class.FromType(typeof(global::Android.Net.Uri))) as global::Android.Net.Uri
#pragma warning disable CA1422 // the old overload for Android 8–12
            : intent.GetParcelableExtra(Intent.ExtraStream) as global::Android.Net.Uri;
#pragma warning restore CA1422
        // Handled once: rotating the screen or coming back must not send it again.
        intent.SetAction(Intent.ActionMain);
        if (uri is null)
            return;

        var russian = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru";
        Toast.MakeText(this, russian ? "Читаю чек…" : "Reading the receipt…", ToastLength.Short)?.Show();

        var image = await Task.Run(() => ReadScaled(uri));
        var upload = IPlatformApplication.Current?.Services.GetService<ReceiptUpload>();
        var message = image is null || upload is null
            ? (russian ? "Не удалось открыть картинку." : "Couldn't open the picture.")
            : await upload.SendAsync(image, russian);

        Toast.MakeText(this, message, ToastLength.Long)?.Show();
    }

    /// <summary>The shared picture as JPEG, no larger than <see cref="MaxSide"/> on its longer side.</summary>
    private byte[]? ReadScaled(global::Android.Net.Uri uri)
    {
        try
        {
            var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
            using (var probe = ContentResolver!.OpenInputStream(uri))
                BitmapFactory.DecodeStream(probe, null, bounds);

            var sample = 1;
            while (Math.Max(bounds.OutWidth, bounds.OutHeight) / sample > MaxSide)
                sample *= 2;

            using var input = ContentResolver.OpenInputStream(uri);
            using var bitmap = BitmapFactory.DecodeStream(input, null, new BitmapFactory.Options { InSampleSize = sample });
            if (bitmap is null)
                return null;

            using var output = new MemoryStream();
            bitmap.Compress(Bitmap.CompressFormat.Jpeg!, 90, output);
            return output.ToArray();
        }
        catch (Exception ex) when (ex is Java.IO.IOException or Java.Lang.SecurityException or IOException)
        {
            return null;
        }
    }
}
