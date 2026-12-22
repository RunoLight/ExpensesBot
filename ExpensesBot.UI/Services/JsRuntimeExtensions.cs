using Microsoft.JSInterop;

namespace ExpensesBot.UI.Services;

public static class JsRuntimeExtensions
{
    /// <summary>
    /// Asks the user to confirm an action. Uses Telegram's native dialog inside
    /// the Mini App (window.confirm is not available in every Telegram client)
    /// and the browser dialog elsewhere.
    /// </summary>
    public static ValueTask<bool> ConfirmAsync(this IJSRuntime js, string message) =>
        js.InvokeAsync<bool>("telegramApp.confirm", message);

    /// <summary>Scrolls to the element with <paramref name="id"/> and focuses it.</summary>
    public static ValueTask FocusAsync(this IJSRuntime js, string id) =>
        js.InvokeVoidAsync("expensesUtils.focus", id);
}

public static class JsInterop
{
    /// <summary>For what is nice to have (haptics, themes, stored settings): does nothing where the page's scripts can't.</summary>
    public static async Task TryAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (JSException)
        {
            // Not running inside Telegram or storage is unavailable.
        }
        catch (InvalidOperationException)
        {
            // JS interop not available (e.g. during prerendering or tests).
        }
    }
}
