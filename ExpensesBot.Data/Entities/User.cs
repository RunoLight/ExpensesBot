namespace ExpensesBot.Data.Entities;

/// <summary>How a wallet member hears about the other members' entries.</summary>
public enum WalletAlertMode
{
    /// <summary>A message for every entry.</summary>
    Each = 0,

    /// <summary>One evening summary per wallet, at the daily reminder hour.</summary>
    Digest = 1,

    Off = 2
}

public sealed class User
{
    public long Id { get; set; }

    /// <summary>Telegram user id (also the private chat id).</summary>
    public long TelegramUserId { get; set; }

    public string? DisplayName { get; set; }

    /// <summary>Totals, conversions and notifications are shown in it.</summary>
    public string DisplayCurrency { get; set; } = Currencies.Default;

    /// <summary>New transactions are recorded in it when no currency is named (bot and Mini App).</summary>
    public string EntryCurrency { get; set; } = Currencies.Default;

    /// <summary>"en" or "ru": the language of the Mini App, the bot and notifications.</summary>
    public string Language { get; set; } = Languages.Default;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Shared wallet new entries go into when none is picked (bot and Mini App);
    /// null means personal. Set by the first wallet the user creates or joins.
    /// </summary>
    public long? DefaultWalletId { get; set; }

    public Wallet? DefaultWallet { get; set; }

    /// <summary>The account new entries are recorded to when none is picked (bot and Mini App); null for none.</summary>
    public long? DefaultAccountId { get; set; }

    public Account? DefaultAccount { get; set; }

    /// <summary>Messages about other members' entries in shared wallets.</summary>
    public WalletAlertMode WalletAlerts { get; set; } = WalletAlertMode.Each;

    /// <summary>The Sunday summary of the week, in the bot.</summary>
    public bool WeeklyReport { get; set; } = true;

    /// <summary>The summary of the month on the 1st, with a suggestion to reconcile, in the bot.</summary>
    public bool MonthlyReport { get; set; } = true;

    /// <summary>The first-steps checklist was hidden in the app.</summary>
    public bool OnboardingHidden { get; set; }

    /// <summary>When the user last checked their balances and plans against reality (the reconciliation screen).</summary>
    public DateTime? LastReconciledAtUtc { get; set; }

    public List<Category> Categories { get; set; } = [];

    public List<Transaction> Transactions { get; set; } = [];

    public List<RecurringTransaction> RecurringTransactions { get; set; } = [];

    public List<Budget> Budgets { get; set; } = [];
}