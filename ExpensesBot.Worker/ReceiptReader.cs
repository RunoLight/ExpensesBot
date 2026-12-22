using System.Text.Json;
using ExpensesBot.Data;
using ExpensesBot.Worker.Bot;

namespace ExpensesBot.Worker;

/// <summary>A receipt photo sent to the bot: downloaded from Telegram, then read by <see cref="ReceiptImageReader"/>.</summary>
public sealed class ReceiptReader(TelegramApi telegram, ReceiptImageReader images, ILogger<ReceiptReader> logger)
{
    public bool VisionEnabled => images.VisionEnabled;

    /// <summary>What the photo says, or null when neither the QR nor the model made sense of it.</summary>
    public async Task<Receipt?> ReadAsync(string fileId, CancellationToken ct)
    {
        try
        {
            return await telegram.DownloadAsync(fileId, ReceiptImageReader.MaxBytes, ct) is { } photo
                ? await images.ReadAsync(photo, ct)
                : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(ex, "Downloading a receipt photo failed");
            return null;
        }
    }
}
