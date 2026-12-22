using ExpensesBot.UI.Services;
using Microsoft.JSInterop;

namespace ExpensesBot.UI.State;

/// <summary>Dark or light: the user's choice, kept on the device, or Telegram's colour scheme until they choose.</summary>
public sealed class AppTheme(IJSRuntime js, TelegramService telegram)
{
    private const string StorageKey = "expensesTheme";

    public bool IsDark { get; private set; }

    public async Task LoadAsync()
    {
        string? saved = null;
        await JsInterop.TryAsync(async () => saved = await js.InvokeAsync<string?>("localStorage.getItem", StorageKey));

        if (saved is "dark" or "light")
            IsDark = saved == "dark";
        else
            await JsInterop.TryAsync(async () => IsDark = await telegram.IsDarkThemeAsync());

        await ApplyAsync();
    }

    public async Task ToggleAsync()
    {
        IsDark = !IsDark;
        await JsInterop.TryAsync(async () => await js.InvokeVoidAsync("localStorage.setItem", StorageKey, IsDark ? "dark" : "light"));
        await ApplyAsync();
    }

    private Task ApplyAsync() => JsInterop.TryAsync(async () => await telegram.ApplyThemeAsync(IsDark));
}
