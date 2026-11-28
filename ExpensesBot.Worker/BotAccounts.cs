using System.Globalization;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Worker;

/// <summary>
/// Accounts and reserves in the bot: the callbacks of their buttons and which accounts
/// an entry can be recorded to.
/// </summary>
public static class BotAccounts
{
    public const string PickPrefix = "ap:";
    public const string SetPrefix = "ac:";
    public const string DefaultPrefix = "da:";
    public const string SetAsidePrefix = "rs:";
    public const string SettlePrefix = "st:";
    public const string BalancePrefix = "rb:";

    /// <summary>"rb:{transactionId}:{balanceMinor}": the entry's account takes the balance the bank reported after it.</summary>
    public static string Balance(long transactionId, long balanceMinor) => Invariant($"{BalancePrefix}{transactionId}:{balanceMinor}");

    public static bool TryParseBalance(string data, out long transactionId, out long balanceMinor)
    {
        transactionId = 0;
        balanceMinor = 0;
        if (!data.StartsWith(BalancePrefix, StringComparison.Ordinal))
            return false;

        var parts = data[BalancePrefix.Length..].Split(':');
        return parts.Length == 2 &&
               long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out transactionId) &&
               long.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out balanceMinor) &&
               transactionId > 0;
    }

    /// <summary>"ap:{transactionId}" shows the accounts an entry can be moved to.</summary>
    public static string Pick(long transactionId) => Invariant($"{PickPrefix}{transactionId}");

    /// <summary>"ac:{transactionId}:{accountId}" records the entry to the account; 0 for none.</summary>
    public static string Set(long transactionId, long? accountId) => Invariant($"{SetPrefix}{transactionId}:{accountId ?? 0}");

    /// <summary>"da:{accountId}" makes the account the default for new entries; 0 for none.</summary>
    public static string Default(long? accountId) => Invariant($"{DefaultPrefix}{accountId ?? 0}");

    /// <summary>"rs:{reserveId}" sets this month's share of the reserve aside.</summary>
    public static string SetAside(long reserveId) => Invariant($"{SetAsidePrefix}{reserveId}");

    /// <summary>"I paid them back": wallet, whom, how much and in what (≤ 64 bytes for any real ids).</summary>
    public static string Settle(long walletId, long toUserId, long amountMinor, string currency) =>
        Invariant($"{SettlePrefix}{walletId}:{toUserId}:{amountMinor}:{currency}");

    public static bool TryParseSettle(string data, out long walletId, out long toUserId, out long amountMinor, out string currency)
    {
        walletId = toUserId = amountMinor = 0;
        currency = "";
        if (!data.StartsWith(SettlePrefix, StringComparison.Ordinal))
            return false;

        var parts = data[SettlePrefix.Length..].Split(':');
        if (parts.Length != 4 ||
            !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out walletId) ||
            !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out toUserId) ||
            !long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out amountMinor) ||
            !Currencies.TryNormalize(parts[3], out currency))
            return false;

        return walletId > 0 && toUserId > 0 && amountMinor > 0;
    }

    public static bool TryParsePick(string data, out long transactionId) =>
        TryParseId(data, PickPrefix, out transactionId) && transactionId > 0;

    public static bool TryParseDefault(string data, out long? accountId)
    {
        accountId = null;
        if (!TryParseId(data, DefaultPrefix, out var id))
            return false;

        accountId = id == 0 ? null : id;
        return true;
    }

    public static bool TryParseSetAside(string data, out long reserveId) =>
        TryParseId(data, SetAsidePrefix, out reserveId) && reserveId > 0;

    public static bool TryParseSet(string data, out long transactionId, out long? accountId)
    {
        transactionId = 0;
        accountId = null;
        if (!data.StartsWith(SetPrefix, StringComparison.Ordinal))
            return false;

        var parts = data[SetPrefix.Length..].Split(':');
        if (parts.Length != 2 ||
            !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out transactionId) ||
            !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var account))
            return false;

        accountId = account == 0 ? null : account;
        return transactionId > 0;
    }

    /// <summary>
    /// The accounts an entry of a book can be recorded to: the user's own for a personal entry,
    /// the wallet's for a wallet's (or, with <paramref name="includeWallets"/>, all of them).
    /// </summary>
    public static Task<List<Account>> UsableAsync(ExpensesDbContext db, long userId, long? walletId, CancellationToken ct, bool includeWallets = false) =>
        db.Accounts.AsNoTracking()
            .Where(a => !a.IsArchived &&
                        (includeWallets
                            ? (a.WalletId == null && a.UserId == userId) ||
                              (a.WalletId != null && db.WalletMembers.Any(m => m.WalletId == a.WalletId && m.UserId == userId))
                            : walletId == null
                                ? a.WalletId == null && a.UserId == userId
                                : a.WalletId == walletId && db.WalletMembers.Any(m => m.WalletId == walletId && m.UserId == userId)))
            .OrderBy(a => a.Name)
            .ToListAsync(ct);

    public static string Icon(AccountKind kind) => kind switch
    {
        AccountKind.Cash => "💵",
        AccountKind.Card => "💳",
        AccountKind.Deposit => "🏦",
        _ => "📦"
    };

    private static bool TryParseId(string data, string prefix, out long id)
    {
        id = 0;
        return data.StartsWith(prefix, StringComparison.Ordinal) &&
               long.TryParse(data[prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out id);
    }

    private static string Invariant(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
