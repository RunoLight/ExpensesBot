using Microsoft.JSInterop;

namespace ExpensesBot.Client.Services;

/// <summary>Thin wrapper over the Telegram Mini App JS API (wwwroot/js/telegram.js).</summary>
public sealed class TelegramService(IJSRuntime js)
{
    /// <summary>Opens a web page in the browser (Telegram's in-app browser inside the Mini App).</summary>
    public ValueTask OpenLinkAsync(string url) =>
        js.InvokeVoidAsync("telegramApp.openLink", url);

    /// <summary>Tells Telegram the app is ready and expands it to full height.</summary>
    public ValueTask ReadyAsync() =>
        js.InvokeVoidAsync("telegramApp.ready");

    /// <summary>Whether Telegram uses a dark colour scheme. False outside Telegram.</summary>
    public ValueTask<bool> IsDarkThemeAsync() =>
        js.InvokeAsync<bool>("telegramApp.isDarkTheme");

    /// <summary>Applies the theme to the page itself, outside the app container.</summary>
    public ValueTask ApplyThemeAsync(bool dark) =>
        js.InvokeVoidAsync("telegramApp.applyTheme", dark);

    /// <summary>The demo's language ("en"/"ru") when the app was opened as the public demo; null otherwise.</summary>
    public ValueTask<string?> GetDemoLanguageAsync() =>
        js.InvokeAsync<string?>("telegramApp.getDemoLanguage");

    /// <summary>The user's Telegram interface language ("en", "ru", …); null outside Telegram.</summary>
    public ValueTask<string?> GetLanguageCodeAsync() =>
        js.InvokeAsync<string?>("telegramApp.getLanguageCode");

    /// <summary>
    /// Returns the "startapp" deep-link parameter. With a key, "key_value"
    /// is reduced to "value" and parameters for other keys return null.
    /// </summary>
    public ValueTask<string?> GetStartParamAsync(string? key = null) =>
        js.InvokeAsync<string?>("telegramApp.getStartParam", key ?? "");
}
