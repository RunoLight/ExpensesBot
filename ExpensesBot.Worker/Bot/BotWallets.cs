using System.Globalization;
using ExpensesBot.Data.Entities;

namespace ExpensesBot.Worker.Bot;

/// <summary>The data of the buttons that are about shared wallets; wallet 0 means personal.</summary>
public static class BotWallets
{
    public const string MovePrefix = "mv:";
    public const string DefaultPrefix = "dw:";
    public const string AlertsPrefix = "wa:";

    /// <summary>"mv:{transactionId}:{walletId}" moves a recorded entry.</summary>
    public static string Move(long transactionId, long? walletId) =>
        string.Create(CultureInfo.InvariantCulture, $"{MovePrefix}{transactionId}:{walletId ?? 0}");

    /// <summary>"dw:{walletId}" sets where new entries go.</summary>
    public static string Default(long? walletId) =>
        string.Create(CultureInfo.InvariantCulture, $"{DefaultPrefix}{walletId ?? 0}");

    /// <summary>"wa:{0|1|2}" sets how the user hears about other members' entries.</summary>
    public static string Alerts(WalletAlertMode mode) =>
        string.Create(CultureInfo.InvariantCulture, $"{AlertsPrefix}{(int)mode}");

    public static bool TryParseMove(string data, out long transactionId, out long? walletId)
    {
        transactionId = 0;
        walletId = null;

        if (!data.StartsWith(MovePrefix, StringComparison.Ordinal))
            return false;

        var parts = data[MovePrefix.Length..].Split(':');
        return parts.Length == 2 &&
               long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out transactionId) &&
               TryParseWallet(parts[1], out walletId) &&
               transactionId > 0;
    }

    public static bool TryParseDefault(string data, out long? walletId)
    {
        walletId = null;
        return data.StartsWith(DefaultPrefix, StringComparison.Ordinal) &&
               TryParseWallet(data[DefaultPrefix.Length..], out walletId);
    }

    public static bool TryParseAlerts(string data, out WalletAlertMode mode)
    {
        mode = WalletAlertMode.Each;

        if (!data.StartsWith(AlertsPrefix, StringComparison.Ordinal) ||
            !int.TryParse(data[AlertsPrefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var value) ||
            !Enum.IsDefined((WalletAlertMode)value))
        {
            return false;
        }

        mode = (WalletAlertMode)value;
        return true;
    }

    private static bool TryParseWallet(string text, out long? walletId)
    {
        var parsed = long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id);
        walletId = parsed && id > 0 ? id : null;
        return parsed;
    }
}
