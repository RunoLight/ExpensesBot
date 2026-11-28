using System.Globalization;
using System.Net.Http.Headers;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Newtonsoft.Json.Linq;
using SkiaSharp;
using ZXing;
using ZXing.Common;

namespace ExpensesBot.Worker;

/// <summary>
/// A photo of a receipt to an entry. First the QR code: a Russian fiscal receipt's holds the total,
/// the date and whether it's a refund — exact, offline, free. Without one (or a QR of another kind),
/// an OpenAI-compatible vision model reads the total, the shop and the date off the paper, when
/// <c>Vision:ApiKey</c> (or the speech key) is set; <c>Vision:Endpoint</c> and <c>Vision:Model</c> pick it.
/// </summary>
public sealed class ReceiptReader(IHttpClientFactory httpClientFactory, IConfiguration configuration, ILogger<ReceiptReader> logger)
{
    /// <summary>Telegram sends photos up to 1280 px; anything bigger than this isn't a photo of a receipt.</summary>
    public const int MaxBytes = 10 * 1024 * 1024;

    private string? ApiKey => configuration["Vision:ApiKey"] is { Length: > 0 } key ? key
        : configuration["Speech:ApiKey"] is { Length: > 0 } speech ? speech : null;

    public bool VisionEnabled => ApiKey is not null;

    private string Endpoint => configuration["Vision:Endpoint"] ?? "https://api.openai.com/v1/chat/completions";
    private string Model => configuration["Vision:Model"] ?? "gpt-4o-mini";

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
                file["result"]?["file_size"]?.Value<long>() > MaxBytes)
                return null;

            photo = await http.GetByteArrayAsync($"https://api.telegram.org/file/bot{botToken}/{path}", ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or Newtonsoft.Json.JsonException)
        {
            logger.LogWarning(ex, "Downloading a receipt photo failed");
            return null;
        }

        if (DecodeQr(photo) is { } qr && Receipts.TryParseFnsQr(qr, out var fromQr))
            return fromQr;

        return VisionEnabled ? await AskModelAsync(photo, ct) : null;
    }

    /// <summary>The text of the first QR code in the image; null when there is none or the image isn't one.</summary>
    public static string? DecodeQr(byte[] image)
    {
        // Skia decodes JPEG/PNG/WebP into 32-bit pixels; ZXing reads luminance from those bytes.
        using var data = SKData.CreateCopy(image);
        using var codec = SKCodec.Create(data);
        if (codec is null)
            return null;

        using var bitmap = SKBitmap.Decode(codec);
        if (bitmap is null || bitmap.Width == 0 || bitmap.Height == 0)
            return null;

        using var rgba = bitmap.ColorType == SKColorType.Rgba8888 ? null : bitmap.Copy(SKColorType.Rgba8888);
        var pixels = (rgba ?? bitmap).Bytes;
        var source = new RGBLuminanceSource(pixels, bitmap.Width, bitmap.Height, RGBLuminanceSource.BitmapFormat.RGBA32);

        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = new DecodingOptions { TryHarder = true, PossibleFormats = [BarcodeFormat.QR_CODE] }
        };
        return reader.Decode(source)?.Text;
    }

    private const string Prompt =
        "This is a photo of a shop receipt. Reply with JSON only: " +
        "{\"total\": number (the amount paid, e.g. 1234.5), \"currency\": \"AMD\"|\"USD\"|\"RUB\"|null, " +
        "\"merchant\": string|null (the shop's name as printed), \"date\": \"yyyy-MM-dd\"|null, \"time\": \"HH:mm\"|null, " +
        "\"refund\": boolean}. If it is not a receipt or the total can't be read, reply {\"total\": null}.";

    private async Task<Receipt?> AskModelAsync(byte[] photo, CancellationToken ct)
    {
        try
        {
            var body = new JObject
            {
                ["model"] = Model,
                ["temperature"] = 0,
                ["response_format"] = new JObject { ["type"] = "json_object" },
                ["messages"] = new JArray(new JObject
                {
                    ["role"] = "user",
                    ["content"] = new JArray(
                        new JObject { ["type"] = "text", ["text"] = Prompt },
                        new JObject
                        {
                            ["type"] = "image_url",
                            ["image_url"] = new JObject { ["url"] = "data:image/jpeg;base64," + Convert.ToBase64String(photo) }
                        })
                })
            };

            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
            {
                Content = new StringContent(body.ToString(), System.Text.Encoding.UTF8, "application/json")
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);

            using var response = await httpClientFactory.CreateClient().SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Reading a receipt failed with {Status}", (int)response.StatusCode);
                return null;
            }

            var content = JObject.Parse(await response.Content.ReadAsStringAsync(ct))["choices"]?[0]?["message"]?["content"]?.Value<string>();
            return ParseModelAnswer(content);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or Newtonsoft.Json.JsonException)
        {
            logger.LogWarning(ex, "Reading a receipt failed");
            return null;
        }
    }

    /// <summary>The model's JSON to a receipt; anything that doesn't add up (no total, a negative one) is nothing.</summary>
    public static Receipt? ParseModelAnswer(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
            return null;

        JObject json;
        try
        {
            // Some models wrap the JSON in a code fence.
            var start = content.IndexOf('{');
            var end = content.LastIndexOf('}');
            if (start < 0 || end <= start)
                return null;
            json = JObject.Parse(content[start..(end + 1)]);
        }
        catch (Newtonsoft.Json.JsonException)
        {
            return null;
        }

        if (json["total"] is not { Type: JTokenType.Float or JTokenType.Integer } totalToken)
            return null;

        var total = totalToken.Value<decimal>();
        if (total <= 0 || total > StatementParser.MaxAmount)
            return null;

        var currency = json["currency"]?.Type == JTokenType.String && Currencies.TryNormalize(json["currency"]!.Value<string>(), out var code) ? code : null;
        var merchant = json["merchant"]?.Type == JTokenType.String ? json["merchant"]!.Value<string>()?.Trim() : null;
        DateTime? at = json["date"]?.Type == JTokenType.String &&
                       DateTime.TryParseExact(
                           json["date"]!.Value<string>() + " " + (json["time"]?.Type == JTokenType.String ? json["time"]!.Value<string>() : "12:00"),
                           "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var when)
            ? when
            : null;

        return new Receipt((long)Math.Round(total * 100m, MidpointRounding.AwayFromZero), currency,
            json["refund"]?.Type == JTokenType.Boolean && json["refund"]!.Value<bool>() ? TransactionType.Income : TransactionType.Expense,
            string.IsNullOrWhiteSpace(merchant) ? null : merchant, at);
    }
}
