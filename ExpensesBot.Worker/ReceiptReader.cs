using ExpensesBot.Data;
using Newtonsoft.Json.Linq;

namespace ExpensesBot.Worker;

/// <summary>A receipt photo sent to the bot: downloaded from Telegram, then read by <see cref="ReceiptImageReader"/>.</summary>
public sealed class ReceiptReader(IHttpClientFactory httpClientFactory, ReceiptImageReader images, ILogger<ReceiptReader> logger)
{
    public bool VisionEnabled => images.VisionEnabled;

    /// <summary>What the photo says, or null when neither the QR nor the model made sense of it.</summary>
    public async Task<Receipt?> ReadAsync(string botToken, string fileId, CancellationToken ct)
    {
        byte[] photo;
        try
        {
            var http = httpClientFactory.CreateClient();
            var file = JObject.Parse(await http.GetStringAsync(
                $"https://api.telegram.org/bot{botToken}/getFile?file_id={Uri.EscapeDataString(fileId)}", ct));
            if (file["result"]?["file_path"]?.Value<string>() is not { } path ||
                file["result"]?["file_size"]?.Value<long>() > ReceiptImageReader.MaxBytes)
                return null;

            photo = await http.GetByteArrayAsync($"https://api.telegram.org/file/bot{botToken}/{path}", ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or Newtonsoft.Json.JsonException)
        {
            logger.LogWarning(ex, "Downloading a receipt photo failed");
            return null;
        }

        return await images.ReadAsync(photo, ct);
    }
}
