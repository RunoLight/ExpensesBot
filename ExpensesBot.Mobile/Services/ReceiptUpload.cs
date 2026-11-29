using ExpensesBot.UI.Services;

namespace ExpensesBot.Mobile.Services;

/// <summary>
/// A photo shared to the app ("Share" → ExpensesBot in the gallery or camera): sent to /capture/receipt,
/// which reads the fiscal QR (or asks a vision model) and records the entry; the answer goes to the
/// phone panel's list and to a short message on screen.
/// </summary>
public sealed class ReceiptUpload(IServiceProvider services, DeviceSession session, CaptureQueue queue)
{
    public const string AppName = "🧾";

    /// <summary>What to tell the user, in a line.</summary>
    public async Task<string> SendAsync(byte[] image, bool russian)
    {
        await session.LoadAsync();
        if (!session.IsSignedIn)
            return russian ? "Сначала войдите в приложение." : "Sign in to the app first.";

        try
        {
            var answer = await services.GetRequiredService<ExpensesApiClient>().CaptureReceiptAsync(image);
            queue.Remember(AppName, russian ? "Чек" : "Receipt", answer);
            return answer.Status switch
            {
                "created" => (russian ? "Записано: " : "Recorded: ") + CaptureQueue.Summary(answer),
                "duplicate" => russian ? "Этот чек уже записан." : "This receipt is already recorded.",
                _ => russian
                    ? "Не нашёл на фото QR-кода чека. Запишите сумму в боте или в приложении."
                    : "No receipt QR code on this photo. Record the amount in the bot or the app."
            };
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            return (russian ? "Не отправилось: " : "Couldn't send it: ") + ex.Message;
        }
    }
}
