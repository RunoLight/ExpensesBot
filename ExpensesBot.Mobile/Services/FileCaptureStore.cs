using System.Text.Json;
using ExpensesBot.UI.Services;

namespace ExpensesBot.Mobile.Services;

/// <summary>The capture queue in a JSON file in the app's private storage; a broken file starts afresh.</summary>
public sealed class FileCaptureStore : ICaptureStore
{
    private static string Path => System.IO.Path.Combine(FileSystem.AppDataDirectory, "capture.json");

    public CaptureState Load()
    {
        try
        {
            return File.Exists(Path)
                ? JsonSerializer.Deserialize<CaptureState>(File.ReadAllText(Path)) ?? new CaptureState()
                : new CaptureState();
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return new CaptureState();
        }
    }

    public void Save(CaptureState state)
    {
        var temporary = Path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(state));
        File.Move(temporary, Path, overwrite: true);
    }
}
