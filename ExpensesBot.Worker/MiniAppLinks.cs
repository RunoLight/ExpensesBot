namespace ExpensesBot.Worker;

/// <summary>Links from the bot's buttons to a screen of the Mini App (read by the app's Home page).</summary>
public static class MiniAppLinks
{
    public const string Reconcile = "reconcile";
    public const string Capital = "capital";
    public const string Reports = "reports";
    public const string Accounts = "accounts";

    /// <summary>"https://…/ExpensesBot/?open=reconcile".</summary>
    public static string Open(string webAppUrl, string screen) =>
        webAppUrl + (webAppUrl.Contains('?') ? "&" : "?") + "open=" + Uri.EscapeDataString(screen);
}
