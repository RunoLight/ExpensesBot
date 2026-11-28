using System.Net.Http.Headers;
using Newtonsoft.Json.Linq;

namespace ExpensesBot.Worker;

/// <summary>
/// Voice messages to text through an OpenAI-compatible transcription endpoint (OpenAI Whisper,
/// Groq, a local whisper server). Off unless <c>Speech:ApiKey</c> is set; <c>Speech:Endpoint</c>
/// and <c>Speech:Model</c> pick the service.
/// </summary>
public sealed class SpeechToText(IHttpClientFactory httpClientFactory, IConfiguration configuration, ILogger<SpeechToText> logger)
{
    /// <summary>Longer messages aren't entries; they would only cost transcription time.</summary>
    public const int MaxSeconds = 60;

    public bool IsEnabled => !string.IsNullOrWhiteSpace(configuration["Speech:ApiKey"]);

    private string Endpoint => configuration["Speech:Endpoint"] ?? "https://api.openai.com/v1/audio/transcriptions";
    private string Model => configuration["Speech:Model"] ?? "whisper-1";

    /// <summary>The text of a Telegram voice message, or null when it couldn't be transcribed.</summary>
    /// <param name="language">"ru" or "en": a hint that makes short phrases with numbers more accurate.</param>
    public async Task<string?> TranscribeAsync(string botToken, string fileId, string? language, CancellationToken ct)
    {
        if (!IsEnabled)
            return null;

        try
        {
            var http = httpClientFactory.CreateClient();

            var file = JObject.Parse(await http.GetStringAsync(
                $"https://api.telegram.org/bot{botToken}/getFile?file_id={Uri.EscapeDataString(fileId)}", ct));
            if (file["result"]?["file_path"]?.Value<string>() is not { } path)
                return null;

            var audio = await http.GetByteArrayAsync($"https://api.telegram.org/file/bot{botToken}/{path}", ct);

            using var form = new MultipartFormDataContent();
            var content = new ByteArrayContent(audio);
            content.Headers.ContentType = new MediaTypeHeaderValue("audio/ogg");
            form.Add(content, "file", "voice.ogg");
            form.Add(new StringContent(Model), "model");
            if (language is "ru" or "en")
                form.Add(new StringContent(language), "language");

            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = form };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", configuration["Speech:ApiKey"]);

            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Transcription failed with {Status}", (int)response.StatusCode);
                return null;
            }

            var text = JObject.Parse(await response.Content.ReadAsStringAsync(ct))["text"]?.Value<string>()?.Trim();
            return string.IsNullOrWhiteSpace(text) ? null : text.TrimEnd('.');
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or Newtonsoft.Json.JsonException)
        {
            logger.LogWarning(ex, "Couldn't transcribe a voice message");
            return null;
        }
    }
}
