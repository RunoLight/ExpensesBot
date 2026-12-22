namespace ExpensesBot.Worker.Bot;

/// <summary>A typed "/command argument".</summary>
public sealed record BotCommand(string Name, string Text)
{
    /// <summary>"/Report@ExpensesBot now" is "/report".</summary>
    public static BotCommand Read(string text) => new(text.Trim().Split(' ', '@')[0].ToLowerInvariant(), text);

    /// <summary>Everything after the command, or null.</summary>
    public string? Argument => Text.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1);
}

/// <summary>Answers some of the bot's commands.</summary>
public interface IBotCommands
{
    IReadOnlyCollection<string> Commands { get; }

    /// <summary>False when the command isn't for this user, who then gets the answer to an unknown one.</summary>
    Task<bool> HandleAsync(BotContext context, BotCommand command, CancellationToken ct);
}

/// <summary>
/// Answers some of the bot's buttons. Everything a button needs travels in its data
/// (type, amount, ids), so an old message keeps working after a restart.
/// </summary>
public interface IBotButtons
{
    /// <summary>False when the button belongs to another handler.</summary>
    Task<bool> TryPressAsync(BotContext context, string data, CancellationToken ct);
}

public static class BotRegistration
{
    /// <summary>The bot: the router, its handlers and Telegram's API.</summary>
    public static IServiceCollection AddTelegramBot(this IServiceCollection services)
    {
        services.AddSingleton<TelegramApi>();
        services.AddSingleton<BotRateLimiter>();
        services.AddSingleton<TelegramBotHandler>();
        services.AddSingleton<SpeechToText>();
        services.AddSingleton<ReceiptReader>();
        services.AddSingleton<EntryRecorder>();

        services.AddHandler<EntryHandler>();
        services.AddHandler<AccountHandler>();
        services.AddHandler<WalletHandler>();
        services.AddHandler<SplitHandler>();
        services.AddHandler<ReserveHandler>();
        services.AddHandler<UndoHandler>();
        services.AddHandler<ReportHandler>();
        services.AddHandler<FeedbackHandler>();
        services.AddHandler<LanguageHandler>();
        services.AddHandler<DeviceLoginHandler>();
        services.AddHandler<MenuHandler>();
        return services;
    }

    private static void AddHandler<T>(this IServiceCollection services) where T : class
    {
        services.AddSingleton<T>();
        if (typeof(T).IsAssignableTo(typeof(IBotCommands)))
            services.AddSingleton(sp => (IBotCommands)sp.GetRequiredService<T>());
        if (typeof(T).IsAssignableTo(typeof(IBotButtons)))
            services.AddSingleton(sp => (IBotButtons)sp.GetRequiredService<T>());
    }
}
