using System.Globalization;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using ExpensesBot.ServiceDefaults;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ExpensesBot.Worker;

/// <summary>
/// Handles Telegram updates. The handler is a singleton shared by all chats,
/// so it keeps no per-user state: everything a button needs (type, amount,
/// currency, category) travels inside its callback_data, and the note is read
/// back from the user's message that the bot's question replies to.
/// </summary>
public sealed class TelegramBotHandler(
    ILogger<TelegramBotHandler> logger,
    IHttpClientFactory httpClientFactory,
    IServiceProvider serviceProvider,
    IConfiguration configuration,
    BotRateLimiter rateLimiter,
    TimeProvider clock)
{
    private const decimal MaxAmount = BotEntryParser.MaxAmount;
    private const string LegacyConfirmPrefix = "confirm:"; // buttons sent by older versions
    private const string CancelData = "cancel";
    private const string KeepData = "keep";

    /// <summary>Starts the bot's message with a voice message's transcript.</summary>
    public const string VoicePrefix = "🎙 ";

    private string WebAppUrl =>
        configuration["Telegram:WebAppUrl"] ?? "https://runolight.github.io/ExpensesBot/";

    public async Task<bool> ProcessUpdateAsync(
        string botToken,
        JObject update,
        CancellationToken ct)
    {
        var type = update["callback_query"] is not null ? "callback" : update["message"] is not null ? "message" : "other";

        // The Worker has no incoming HTTP requests, so each update is a trace root.
        using var activity = Telemetry.ActivitySource.StartActivity("bot.update");
        activity?.SetTag("telegram.update.type", type);
        Telemetry.BotUpdates.Add(1, new KeyValuePair<string, object?>("type", type));

        try
        {
            if (!await TryPassRateLimitAsync(botToken, update, ct))
            {
                activity?.SetTag("bot.rate_limited", true);
                return false;
            }

            await MarkActiveAsync(update, ct);

            if (update["callback_query"] is JObject callbackQuery)
                return await HandleCallbackQueryAsync(botToken, callbackQuery, ct);

            if (update["message"] is JObject message)
                return await HandleMessageAsync(botToken, message, ct);

            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            activity?.SetStatus(System.Diagnostics.ActivityStatusCode.Error, ex.Message);
            logger.LogError(ex, "Error processing update {UpdateId}", update["update_id"]);
            return false;
        }
    }

    /// <summary>
    /// Drops updates from a user who sends too many. A pressed button is still
    /// answered (so its spinner stops); the user hears why once in a while.
    /// </summary>
    private async Task<bool> TryPassRateLimitAsync(string botToken, JObject update, CancellationToken ct)
    {
        var source = update["callback_query"] ?? update["message"];
        if (source?["from"]?["id"]?.Value<long>() is not { } telegramUserId ||
            rateLimiter.TryAcquire(telegramUserId, out var shouldWarn))
        {
            return true;
        }

        logger.LogWarning("Rate limit exceeded by Telegram user {TelegramUserId}", telegramUserId);

        if (update["callback_query"] is JObject callbackQuery)
            await AnswerCallbackQueryAsync(botToken, callbackQuery["id"]?.Value<string>() ?? "", ct);

        // No database round trip on this path: answer in the language of the user's Telegram app.
        var t = BotText.For(Languages.FromTelegram(source["from"]?["language_code"]?.Value<string>()));
        var chatId = source["chat"]?["id"]?.Value<long>() ?? source["message"]?["chat"]?["id"]?.Value<long>();
        if (shouldWarn && chatId is { } id)
            await SendMessageAsync(botToken, id, t.TooManyMessages, null, ct);

        return false;
    }

    /// <summary>Usage statistics: the first message or button of a day marks the user active in the bot.</summary>
    private async Task MarkActiveAsync(JObject update, CancellationToken ct)
    {
        if (serviceProvider.GetService<ActivityTracker>() is not { } tracker ||
            (update["callback_query"] ?? update["message"])?["from"]?["id"]?.Value<long>() is not { } telegramUserId)
        {
            return;
        }

        try
        {
            await using var scope = serviceProvider.CreateAsyncScope();
            await tracker.MarkTelegramUserAsync(scope.ServiceProvider.GetRequiredService<ExpensesDbContext>(),
                telegramUserId, ActivityChannel.Bot, clock.GetUtcNow().UtcDateTime, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Couldn't record bot activity");
        }
    }

    private async Task<bool> HandleMessageAsync(
        string botToken,
        JObject message,
        CancellationToken ct)
    {
        var text = message["text"]?.Value<string>();
        var chatId = message["chat"]?["id"]?.Value<long>();
        var messageId = message["message_id"]?.Value<long>();
        var telegramUserId = message["from"]?["id"]?.Value<long>();
        var firstName = message["from"]?["first_name"]?.Value<string>();
        var languageCode = message["from"]?["language_code"]?.Value<string>();

        // A voice message: transcribed, the text is shown as the bot's message and the rest goes
        // on from it as if typed (the questions reply to that message, so the note is read back from it).
        if (message["voice"] is JObject voice && chatId is not null && telegramUserId is not null)
        {
            var vt = await TextForAsync(telegramUserId, languageCode, ct);
            var speech = serviceProvider.GetService<SpeechToText>();
            if (speech is not { IsEnabled: true })
            {
                await SendMessageAsync(botToken, chatId.Value, vt.VoiceOff, null, ct);
                return true;
            }

            if (voice["duration"]?.Value<int>() > SpeechToText.MaxSeconds)
            {
                await SendMessageAsync(botToken, chatId.Value, vt.VoiceTooLong(SpeechToText.MaxSeconds), null, ct);
                return true;
            }

            var language = (await GetOrCreateUserAsync(telegramUserId.Value, firstName, languageCode, ct)).Language;
            var spoken = voice["file_id"]?.Value<string>() is { } fileId
                ? await speech.TranscribeAsync(botToken, fileId, language, ct) is { } heard ? SpokenNumbers.Normalize(heard) : null
                : null;
            if (spoken is null || !TryParseEntry(spoken, out var spokenEntry))
            {
                await SendMessageAsync(botToken, chatId.Value, vt.VoiceNotUnderstood(spoken), null, ct);
                return true;
            }

            var transcript = await SendTextForIdAsync(botToken, chatId.Value, VoicePrefix + spoken, messageId, ct);
            await AskToConfirmAsync(botToken, vt, chatId.Value, transcript ?? messageId, telegramUserId.Value, firstName, languageCode,
                spokenEntry, ct);
            return true;
        }

        // A photo of a receipt (or an image sent as a file): its line is shown as the bot's message and
        // goes the bank message's way from it — account, duplicates, the category it had last time.
        if (chatId is not null && telegramUserId is not null && ReceiptPhotoId(message) is { } photoId)
        {
            var rt = await TextForAsync(telegramUserId, languageCode, ct);
            var reader = serviceProvider.GetService<ReceiptReader>();
            var receipt = reader is null ? null : await reader.ReadAsync(botToken, photoId, ct);
            if (receipt is null)
            {
                await SendMessageAsync(botToken, chatId.Value, rt.ReceiptNotRead(reader?.VisionEnabled == true), null, ct);
                return true;
            }

            var line = await SendTextForIdAsync(botToken, chatId.Value, Receipts.Line(receipt), messageId, ct);
            await OfferBankMessageAsync(botToken, rt, chatId.Value, line ?? messageId, telegramUserId.Value, firstName, languageCode,
                Receipts.AsBankMessage(receipt), ct, fromReceipt: true);
            return true;
        }

        if (string.IsNullOrWhiteSpace(text) || chatId is null)
            return false;

        var t = await TextForAsync(telegramUserId, languageCode, ct);

        // The developer answering forwarded feedback: a reply to "💡 Idea #42 …" in the admin chat.
        if (chatId == FeedbackForwarder.ReadAdminChatId(configuration) &&
            FeedbackForwarder.ReadFeedbackId(message["reply_to_message"]?["text"]?.Value<string>()) is { } feedbackId)
        {
            await AnswerFeedbackAsync(botToken, t, chatId.Value, feedbackId, text, ct);
            return true;
        }

        // A reply to "/idea"'s prompt is the idea itself, whatever it says.
        if (telegramUserId.HasValue && BotText.IsIdeaPrompt(message["reply_to_message"]?["text"]?.Value<string>()))
        {
            await SubmitIdeaAsync(botToken, t, chatId.Value, telegramUserId.Value, firstName, languageCode, text, ct);
            return true;
        }

        var command = text.Trim().Split(' ', '@')[0].ToLowerInvariant();

        switch (command)
        {
            case "/start":
                // t.me/<bot>?start=join_CODE arrives as "/start join_CODE".
                if (DeviceLogins.TryReadLinkCode(text, out var loginCode) && telegramUserId.HasValue)
                    await AskDeviceLoginAsync(botToken, t, chatId.Value, loginCode, ct);
                else if (TryReadJoinCode(text, out var inviteCode) && telegramUserId.HasValue)
                    await JoinWalletAsync(botToken, t, chatId.Value, telegramUserId.Value, firstName, languageCode, inviteCode, ct);
                else if (telegramUserId.HasValue && await IsNewcomerAsync(telegramUserId.Value, ct))
                    await SendWebAppMessageAsync(botToken, chatId.Value, t.Welcome(firstName), t.OpenAppButton, WebAppUrl, ct);
                else
                    await SendMessageAsync(botToken, chatId.Value, t.Start(firstName), null, ct);
                return true;

            case "/help":
                await SendMessageAsync(botToken, chatId.Value, t.Start(firstName), null, ct);
                return true;

            case "/expenses":
                await SendWebAppMessageAsync(botToken, chatId.Value, t.OpenAppPrompt, t.OpenAppButton, WebAppUrl, ct);
                return true;

            // Reconciliation and capital live in the app: the bot only opens them.
            case "/reconcile" or "/сверка":
                await SendWebAppMessageAsync(botToken, chatId.Value, t.ReconcileInApp, t.ReconcileButton, MiniAppLinks.Open(WebAppUrl, MiniAppLinks.Reconcile), ct);
                return true;

            case "/capital":
                await SendWebAppMessageAsync(botToken, chatId.Value, t.CapitalInApp, t.CapitalButton, MiniAppLinks.Open(WebAppUrl, MiniAppLinks.Capital), ct);
                return true;

            case "/income":
                await SendWebAppMessageAsync(botToken, chatId.Value, t.RecordIncomePrompt, t.RecordIncomeButton, WebAppUrl, ct);
                return true;

            case "/report":
                if (telegramUserId.HasValue)
                    await SendWeeklyReportAsync(botToken, t, chatId.Value, telegramUserId.Value, ct);
                return true;

            case "/menu":
                await SendMenuMessageAsync(botToken, t, chatId.Value, ct);
                return true;

            case "/undo":
                if (telegramUserId.HasValue)
                    await OfferUndoAsync(botToken, t, chatId.Value, telegramUserId.Value, ct);
                return true;

            case "/language":
                if (telegramUserId.HasValue)
                    await SwitchLanguageAsync(botToken, chatId.Value, telegramUserId.Value, firstName, languageCode, text, ct);
                return true;

            case "/stats" when AdminAccess.IsAdmin(configuration, telegramUserId):
                await SendStatsAsync(botToken, t, chatId.Value, ct);
                return true;

            case "/account" or "/счёт" or "/счет":
                if (telegramUserId.HasValue)
                    await ShowDefaultAccountChoiceAsync(botToken, t, chatId.Value, telegramUserId.Value, firstName, languageCode, ct);
                return true;

            case "/split":
                if (telegramUserId.HasValue)
                    await ShowSplitAsync(botToken, t, chatId.Value, null, telegramUserId.Value, firstName, languageCode, ct);
                return true;

            case "/reserves":
                if (telegramUserId.HasValue)
                    await ShowReservesAsync(botToken, t, chatId.Value, null, telegramUserId.Value, firstName, languageCode, ct);
                return true;

            case "/wallet":
                if (telegramUserId.HasValue)
                    await ShowWalletChoiceAsync(botToken, t, chatId.Value, telegramUserId.Value, firstName, languageCode, ct);
                return true;

            case "/idea":
                var idea = text.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1);
                if (!telegramUserId.HasValue)
                    return true;

                if (string.IsNullOrWhiteSpace(idea))
                {
                    // Telegram opens a reply to the prompt; the reply arrives as the idea.
                    await SendMessageAsync(botToken, chatId.Value, t.IdeaPrompt,
                        new { force_reply = true, input_field_placeholder = t.IdeaPlaceholder }, ct);
                }
                else
                {
                    await SubmitIdeaAsync(botToken, t, chatId.Value, telegramUserId.Value, firstName, languageCode, idea, ct);
                }

                return true;
        }

        // A bank's SMS or push, forwarded or pasted: read it and offer it as an entry.
        if (telegramUserId.HasValue && BankMessageParser.TryParse(text, out var bankMessage))
        {
            await OfferBankMessageAsync(botToken, t, chatId.Value, messageId, telegramUserId.Value, firstName, languageCode, bankMessage, ct);
            return true;
        }

        if (telegramUserId.HasValue && TryParseEntry(text, out var entry))
        {
            await AskToConfirmAsync(botToken, t, chatId.Value, messageId, telegramUserId.Value, firstName, languageCode, entry, ct);
            return true;
        }

        // Looks like an attempt to record something: explain the format.
        if (text.Any(char.IsDigit))
        {
            await SendMessageAsync(botToken, chatId.Value, t.AmountNotUnderstood, null, ct);
            return true;
        }

        return false;
    }

    /// <summary>The invite code from "/start join_ABCD2345".</summary>
    public static bool TryReadJoinCode(string text, out string code)
    {
        var parts = text.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        code = parts.Length == 2 && parts[1].StartsWith(WalletInvites.DeepLinkPrefix, StringComparison.Ordinal)
            ? parts[1][WalletInvites.DeepLinkPrefix.Length..]
            : string.Empty;

        return WalletInvites.Normalize(code) is not null;
    }

    private const string DeviceLoginCallbackPrefix = "dl:";

    /// <summary>"dl:42:1" approves login 42, "dl:42:0" refuses it.</summary>
    public static bool TryParseDeviceLoginCallback(string data, out long loginId, out bool approve)
    {
        loginId = 0;
        approve = false;
        if (!data.StartsWith(DeviceLoginCallbackPrefix, StringComparison.Ordinal))
            return false;

        var parts = data[DeviceLoginCallbackPrefix.Length..].Split(':');
        if (parts.Length != 2 || !long.TryParse(parts[0], out loginId) || parts[1] is not ("0" or "1"))
            return false;

        approve = parts[1] == "1";
        return true;
    }

    /// <summary>"/start login_CODE" from the Android app: show the device and its check code, ask to confirm.</summary>
    private async Task AskDeviceLoginAsync(string botToken, BotText t, long chatId, string code, CancellationToken ct)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
        var login = await DeviceLogins.FindWaitingAsync(db, code, clock.GetUtcNow().UtcDateTime, ct);
        if (login is null)
        {
            await SendMessageAsync(botToken, chatId, t.DeviceLoginExpired, null, ct);
            return;
        }

        var keyboard = new
        {
            inline_keyboard = new object[][]
            {
                [
                    new { text = t.DeviceLoginApprove, callback_data = $"{DeviceLoginCallbackPrefix}{login.Id}:1" },
                    new { text = t.DeviceLoginDeny, callback_data = $"{DeviceLoginCallbackPrefix}{login.Id}:0" }
                ]
            }
        };
        await SendMessageAsync(botToken, chatId, t.DeviceLoginAsk(login.DeviceName, login.CheckCode), keyboard, ct);
    }

    private async Task AnswerDeviceLoginAsync(
        string botToken, BotText t, long chatId, long? messageId, long telegramUserId, string? firstName, string? languageCode,
        long loginId, bool approve, CancellationToken ct)
    {
        var user = await GetOrCreateUserAsync(telegramUserId, firstName, languageCode, ct);

        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
        var device = await db.DeviceLogins.AsNoTracking().Where(x => x.Id == loginId).Select(x => x.DeviceName).FirstOrDefaultAsync(ct);
        var answered = await DeviceLogins.AnswerAsync(db, loginId, user.Id, approve, clock.GetUtcNow().UtcDateTime, ct);

        var text = !answered ? t.DeviceLoginExpired
            : approve ? t.DeviceLoginApproved(device ?? "Android")
            : t.DeviceLoginDenied;
        await EditOrSendAsync(botToken, chatId, messageId, text, ct);
    }

    private async Task JoinWalletAsync(
        string botToken, BotText t, long chatId, long telegramUserId, string? firstName, string? languageCode, string code,
        CancellationToken ct)
    {
        var user = await GetOrCreateUserAsync(telegramUserId, firstName, languageCode, ct);

        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var result = await WalletInvites.JoinAsync(db, user.Id, code, clock.GetUtcNow().UtcDateTime, ct);

        var text = result.Status switch
        {
            JoinWalletStatus.Joined when result.BecameDefault =>
                t.JoinedWallet(result.Wallet!.Name) + "\n\n" + t.NowRecordingInto(result.Wallet.Name),
            JoinWalletStatus.Joined => t.JoinedWallet(result.Wallet!.Name),
            JoinWalletStatus.AlreadyMember => t.AlreadyWalletMember(result.Wallet!.Name),
            JoinWalletStatus.Full => t.WalletFull(result.Wallet!.Name, WalletInvites.MaxMembers),
            _ => t.InviteNotFound
        };

        await SendWebAppMessageAsync(botToken, chatId, text, t.WalletsButton, WebAppUrl, ct);
    }

    /// <summary>
    /// /language switches between English and Russian; "/language en" or "/language ru"
    /// picks one. Saved in the profile, so the Mini App and notifications follow.
    /// </summary>
    private async Task SwitchLanguageAsync(
        string botToken, long chatId, long telegramUserId, string? firstName, string? languageCode, string text, CancellationToken ct)
    {
        var user = await GetOrCreateUserAsync(telegramUserId, firstName, languageCode, ct);
        var argument = text.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1);
        var language = Languages.TryNormalize(argument, out var requested)
            ? requested
            : user.Language == Languages.Russian ? Languages.English : Languages.Russian;

        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
        await db.Users
            .Where(u => u.Id == user.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.Language, language), ct);

        await SendMessageAsync(botToken, chatId, BotText.For(language).LanguageChanged, null, ct);
    }

    /// <summary>
    /// A bare amount ("1 500,50") or a free-form entry ("1500 coffee", "+20$ refund"),
    /// optionally starting or ending with a wallet word ("лично 500 кофе").
    /// </summary>
    public static bool TryParseEntry(string text, out BotEntry entry)
    {
        var rest = WalletWords.Strip(text, out var wallet);

        if (TryParseAmount(rest, out var amount))
        {
            entry = new BotEntry(amount, null, null, null, wallet);
            return true;
        }

        if (!BotEntryParser.TryParse(rest, out entry))
            return false;

        entry = entry with { Wallet = wallet };
        return true;
    }

    private async Task<bool> HandleCallbackQueryAsync(
        string botToken,
        JObject callbackQuery,
        CancellationToken ct)
    {
        var callbackId = callbackQuery["id"]?.Value<string>() ?? "";
        var data = callbackQuery["data"]?.Value<string>() ?? "";
        var chatId = callbackQuery["message"]?["chat"]?["id"]?.Value<long>();
        var messageId = callbackQuery["message"]?["message_id"]?.Value<long>();
        var sender = callbackQuery["from"];
        var telegramUserId = sender?["id"]?.Value<long>();
        var firstName = sender?["first_name"]?.Value<string>();
        var languageCode = sender?["language_code"]?.Value<string>();

        try
        {
            if (chatId is null)
                return false;

            var t = await TextForAsync(telegramUserId, languageCode, ct);

            switch (data)
            {
                case CancelData:
                case "cancel_expense":
                    await EditOrSendAsync(botToken, chatId.Value, messageId, t.Cancelled, ct);
                    return true;

                case KeepData:
                    await EditOrSendAsync(botToken, chatId.Value, messageId, t.Kept, ct);
                    return true;

                case "menu_stats":
                    await SendWeeklyReportAsync(botToken, t, chatId.Value, telegramUserId ?? 0, ct);
                    return true;

                case "menu_undo":
                    if (telegramUserId.HasValue)
                        await OfferUndoAsync(botToken, t, chatId.Value, telegramUserId.Value, ct);
                    return true;

                case "menu_income":
                case "menu_expense":
                    await SendMessageAsync(botToken, chatId.Value, t.EntryHint, null, ct);
                    return true;

                case "menu_goals":
                case "menu_categories":
                    await SendWebAppMessageAsync(botToken, chatId.Value, t.GoalsInApp, t.OpenAppButton, WebAppUrl, ct);
                    return true;
            }

            if (telegramUserId is not null && TryParseMoveCallback(data, out var moveId, out var moveTo))
            {
                await MoveTransactionAsync(botToken, t, chatId.Value, messageId, telegramUserId.Value, moveId, moveTo, ct);
                return true;
            }

            if (telegramUserId is not null && BotAccounts.TryParsePick(data, out var pickFor))
            {
                await ShowAccountPickerAsync(botToken, t, chatId.Value, messageId, telegramUserId.Value, pickFor, ct);
                return true;
            }

            if (telegramUserId is not null && BotAccounts.TryParseSet(data, out var setFor, out var setAccount))
            {
                await SetEntryAccountAsync(botToken, t, chatId.Value, messageId, telegramUserId.Value, setFor, setAccount, ct);
                return true;
            }

            if (telegramUserId is not null && BotAccounts.TryParseDefault(data, out var defaultAccount))
            {
                await SetDefaultAccountAsync(botToken, t, chatId.Value, messageId, telegramUserId.Value, firstName, languageCode, defaultAccount, ct);
                return true;
            }

            if (telegramUserId is not null && BotAccounts.TryParseBalance(data, out var balanceEntry, out var balanceMinor))
            {
                await ReconcileToBankAsync(botToken, t, chatId.Value, messageId, telegramUserId.Value, balanceEntry, balanceMinor, ct);
                return true;
            }

            if (telegramUserId is not null && BotAccounts.TryParseSettle(data, out var splitWallet, out var settleTo, out var settleMinor, out var settleCurrency))
            {
                await SettleFromBotAsync(botToken, t, chatId.Value, messageId, telegramUserId.Value, firstName, languageCode,
                    splitWallet, settleTo, settleMinor, settleCurrency, callbackId, ct);
                return true;
            }

            if (telegramUserId is not null && TryParseDeviceLoginCallback(data, out var loginId, out var approveLogin))
            {
                await AnswerDeviceLoginAsync(botToken, t, chatId.Value, messageId, telegramUserId.Value, firstName, languageCode,
                    loginId, approveLogin, ct);
                return true;
            }

            if (telegramUserId is not null && BotAccounts.TryParseSetAside(data, out var reserveId))
            {
                await SetAsideFromBotAsync(botToken, t, chatId.Value, messageId, telegramUserId.Value, firstName, languageCode, reserveId, callbackId, ct);
                return true;
            }

            if (telegramUserId is not null && TryParseWalletAlertsCallback(data, out var alerts))
            {
                await SetWalletAlertsAsync(botToken, t, chatId.Value, messageId, telegramUserId.Value, firstName, languageCode, alerts, ct);
                return true;
            }

            if (telegramUserId is not null && TryParseDefaultWalletCallback(data, out var defaultWallet))
            {
                await SetDefaultWalletAsync(botToken, t, chatId.Value, messageId, telegramUserId.Value, firstName, languageCode, defaultWallet, ct);
                return true;
            }

            if (telegramUserId is not null && BotUndo.TryParseCallback(data, out var undoId))
            {
                await UndoAsync(botToken, t, chatId.Value, messageId, telegramUserId.Value, undoId, ct);
                return true;
            }

            if (telegramUserId is not null && RecordCallback.TryParseTypeStep(data, out var typeStep))
            {
                var stepUser = await GetOrCreateUserAsync(telegramUserId.Value, firstName, languageCode, ct);
                var stepEntry = ReadEntryFromQuestion(callbackQuery);
                await ShowCategoryPickerAsync(botToken, t, chatId.Value, stepUser, typeStep,
                    stepEntry?.Note, await ResolveWalletAsync(stepUser.Id, stepEntry?.Wallet ?? WalletChoice.Default, ct),
                    messageId, null, ct);
                return true;
            }

            if (telegramUserId is null || !TryParseRecord(data, out var request))
                return false;

            var user = await GetOrCreateUserAsync(telegramUserId.Value, firstName, languageCode, ct);
            var question = ReadEntryFromQuestion(callbackQuery);
            var bank = ReadBankFromQuestion(callbackQuery);
            var asked = callbackQuery["message"]?["reply_to_message"]?["text"]?.Value<string>();
            var spokenEntry = asked?.StartsWith(VoicePrefix, StringComparison.Ordinal) == true;
            var receiptEntry = asked?.StartsWith(Receipts.LinePrefix, StringComparison.Ordinal) == true;
            var recorded = await RecordTransactionAsync(t, user, request, question?.Note, question?.Wallet ?? WalletChoice.Default, ct, bank,
                spokenEntry ? TransactionSource.Voice : receiptEntry ? TransactionSource.Receipt : null,
                QuestionKey(chatId.Value, messageId, callbackId));

            if (recorded is not { } entry)
            {
                await EditOrSendAsync(botToken, chatId.Value, messageId, t.RecordFailed, ct);
                return true;
            }

            // The record buttons are replaced with "undo" and "move", so the same
            // transaction can't be recorded twice by tapping again.
            var (result, keyboard) = await DescribeRecordedAsync(t, user.Id, entry.Transaction,
                entry.Category is { } category ? $"{category.Icon} {category.Name}" : null, ct, bank);

            if (messageId is { } recordedMessageId)
                await EditMessageAsync(botToken, chatId.Value, recordedMessageId, result, keyboard, ct);
            else
                await SendMessageAsync(botToken, chatId.Value, result, keyboard, ct);

            return true;
        }
        finally
        {
            await AnswerCallbackQueryAsync(botToken, callbackId, ct);
        }
    }

    public static bool TryParseAmount(string text, out decimal amount)
    {
        var normalized = text.Trim().Replace(" ", "").Replace(',', '.');

        return decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out amount) &&
               amount > 0 &&
               amount <= MaxAmount &&
               decimal.Round(amount, 2) == amount;
    }

    public static string BuildRecordCallback(TransactionType type, decimal amount) =>
        new RecordCallback(type, amount).Build();

    public static bool TryParseRecordCallback(string data, out TransactionType type, out decimal amount)
    {
        var parsed = TryParseRecord(data, out var request);
        type = parsed ? request.Type : TransactionType.Expense;
        amount = parsed ? request.Amount : 0;
        return parsed;
    }

    /// <summary>Current <see cref="RecordCallback"/> buttons plus "confirm:500" from older versions (expenses).</summary>
    public static bool TryParseRecord(string data, out RecordCallback request)
    {
        if (RecordCallback.TryParse(data, out request))
            return true;

        if (data.StartsWith(LegacyConfirmPrefix, StringComparison.Ordinal) &&
            TryParseAmount(data[LegacyConfirmPrefix.Length..], out var amount))
        {
            request = new RecordCallback(TransactionType.Expense, amount);
            return true;
        }

        return false;
    }

    /// <summary>The note from the user's message the bot's question was a reply to.</summary>
    private static string? ReadNoteFromQuestion(JObject callbackQuery) => ReadEntryFromQuestion(callbackQuery)?.Note;

    /// <summary>The user's message the bot's question was a reply to: its note and wallet word.</summary>
    private static BotEntry? ReadEntryFromQuestion(JObject callbackQuery)
    {
        var original = callbackQuery["message"]?["reply_to_message"]?["text"]?.Value<string>();

        // The transcript of a voice message: "🎙 1500 coffee".
        if (original?.StartsWith(VoicePrefix, StringComparison.Ordinal) == true)
            original = original[VoicePrefix.Length..];

        if (Receipts.TryParseLine(original, out var receipt))
            return new BotEntry(receipt.AmountMinor / 100m, receipt.Currency, receipt.Type, receipt.Merchant);

        if (original is not null && BankMessageParser.TryParse(original, out var bank))
            return new BotEntry(bank.AmountMinor / 100m, bank.Currency, bank.Type, bank.Merchant);

        return original is not null && TryParseEntry(original, out var entry) ? entry : null;
    }

    /// <summary>The bank's message the bot's question was a reply to, if it was one.</summary>
    private static BankMessage? ReadBankFromQuestion(JObject callbackQuery) =>
        callbackQuery["message"]?["reply_to_message"]?["text"]?.Value<string>() is not { } original ? null
        : Receipts.TryParseLine(original, out var receipt) ? Receipts.AsBankMessage(receipt)
        : BankMessageParser.TryParse(original, out var bank) ? bank
        : null;

    /// <summary>The photo's largest size, or an image sent as a file; null for any other message.</summary>
    private static string? ReceiptPhotoId(JObject message) =>
        message["photo"] is JArray { Count: > 0 } sizes ? sizes[sizes.Count - 1]?["file_id"]?.Value<string>()
        : message["document"] is JObject document && document["mime_type"]?.Value<string>()?.StartsWith("image/", StringComparison.Ordinal) == true
            ? document["file_id"]?.Value<string>()
            : null;

    /// <summary>
    /// A bank's message: the account comes from the card's digits, the category from what this
    /// merchant was last time, and a possible duplicate is pointed out before anything is recorded.
    /// The usual category picker follows, so one tap records it.
    /// </summary>
    private async Task OfferBankMessageAsync(
        string botToken, BotText t, long chatId, long? messageId, long telegramUserId, string? firstName, string? languageCode,
        BankMessage bank, CancellationToken ct, bool fromReceipt = false)
    {
        var user = await GetOrCreateUserAsync(telegramUserId, firstName, languageCode, ct);

        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var account = await Capture.AccountForCardAsync(db, user.Id, bank.CardSuffix, ct);
        var currency = bank.Currency ?? account?.Currency ?? user.EntryCurrency;
        if (!Currencies.TryNormalize(currency, out currency))
        {
            await SendMessageAsync(botToken, chatId, t.BankCurrencyUnsupported(bank.Currency ?? "?", Currencies.SupportedList), null, ct);
            return;
        }

        var walletId = account is not null ? account.WalletId : await ResolveWalletAsync(user.Id, WalletChoice.Default, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var duplicate = await Capture.FindDuplicateAsync(db, user.Id, walletId, bank.AmountMinor, currency, bank.Type,
            Capture.OccurredAt(bank, now), ct);

        var remembered = await Capture.RememberedCategoryAsync(db, user.Id, walletId, bank.Merchant, bank.Type, ct);
        var guess = remembered is { } id
            ? await db.Categories.AsNoTracking().Where(c => c.Id == id).Select(c => new CategoryOption(c.Id, c.Name, c.Icon)).FirstOrDefaultAsync(ct)
            : await GuessCategoryAsync(user.Id, walletId, bank.Merchant, ct);

        var request = new RecordCallback(bank.Type, bank.AmountMinor / 100m, currency, guess?.Id);
        var heading = (fromReceipt ? t.FromReceipt(account?.Name, bank.OccurredAt) : t.FromBank(bank.Bank, account?.Name, bank.OccurredAt)) +
                      (duplicate is not null ? "\n" + t.PossibleDuplicate(duplicate.OccurredAtUtc, duplicate.Note) : "");

        await ShowCategoryPickerAsync(botToken, t, chatId, user, request, bank.Merchant, walletId, null, messageId, ct, heading);
    }

    /// <summary>
    /// First answer to an entry: asks "expense or income?" unless the sign
    /// already said it, in which case it goes straight to the category picker.
    /// </summary>
    private async Task AskToConfirmAsync(
        string botToken,
        BotText t,
        long chatId,
        long? replyToMessageId,
        long telegramUserId,
        string? firstName,
        string? languageCode,
        BotEntry entry,
        CancellationToken ct)
    {
        var user = await GetOrCreateUserAsync(telegramUserId, firstName, languageCode, ct);
        var currency = entry.Currency ?? user.EntryCurrency;

        // Categories come from the book the entry will go into: personal or the shared wallet's.
        var walletId = await ResolveWalletAsync(user.Id, entry.Wallet, ct);
        var guess = await GuessCategoryAsync(user.Id, walletId, entry.Note, ct);

        if (entry.Type is { } knownType)
        {
            var request = new RecordCallback(knownType, entry.Amount, currency, guess?.Id);
            await ShowCategoryPickerAsync(botToken, t, chatId, user, request, entry.Note, walletId, null, replyToMessageId, ct);
            return;
        }

        string TypeStep(TransactionType type) =>
            new RecordCallback(type, entry.Amount, currency, guess?.Id).BuildTypeStep();

        var keyboard = new
        {
            inline_keyboard = new object[][]
            {
                [
                    new { text = t.ExpenseButton, callback_data = TypeStep(TransactionType.Expense) },
                    new { text = t.IncomeButton, callback_data = TypeStep(TransactionType.Income) }
                ],
                [
                    new { text = t.CancelButton, callback_data = CancelData }
                ]
            }
        };

        var text = DescribeEntry(entry.Amount, currency, entry.Note, guess) + "\n\n" + t.ExpenseOrIncome;

        // Replying to the user's message lets the button handlers read the note back.
        await SendMessageAsync(botToken, chatId, text, keyboard, ct, replyToMessageId);
    }

    /// <summary>
    /// Offers the guessed category and the user's most used ones as buttons.
    /// Edits the "expense or income?" message when there is one, so the chat
    /// keeps a single message per entry.
    /// </summary>
    private async Task ShowCategoryPickerAsync(
        string botToken,
        BotText t,
        long chatId,
        User user,
        RecordCallback request,
        string? note,
        long? walletId,
        long? messageIdToEdit,
        long? replyToMessageId,
        CancellationToken ct,
        string? heading = null)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var categories = await LoadCategoriesAsync(db, user.Id, walletId, ct);
        var since = clock.GetUtcNow().UtcDateTime.AddDays(-90);

        var usage = await BookTransactions(db, user.Id, walletId)
            .AsNoTracking()
            .Where(t => t.Type == request.Type &&
                        t.CategoryId != null &&
                        t.CreatedAtUtc >= since)
            .GroupBy(t => t.CategoryId!.Value)
            .Select(g => new { CategoryId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.CategoryId, x => x.Count, ct);

        var guess = categories.FirstOrDefault(c => c.Id == request.CategoryId);
        var options = CategoryGuesser.Suggest(categories, usage, guess?.Id);

        string Record(long? categoryId) => (request with { CategoryId = categoryId }).Build();

        var rows = options
            .Select(c => new
            {
                text = (c.Id == guess?.Id ? "⭐ " : "") + $"{c.Icon ?? "📁"} {c.Name}",
                callback_data = Record(c.Id)
            })
            .Chunk(2)
            .Select(row => row.Cast<object>().ToArray())
            .Append(new object[]
            {
                new { text = t.NoCategoryButton, callback_data = Record(null) },
                new { text = t.CancelButton, callback_data = CancelData }
            })
            .ToArray();

        var text = (heading is null ? "" : heading + "\n") +
                   DescribeEntry(request.Amount, request.Currency ?? user.EntryCurrency, note, guess) +
                   "\n\n" + t.ChooseCategory(request.Type);
        var keyboard = new { inline_keyboard = rows };

        if (messageIdToEdit is { } messageId)
            await EditMessageAsync(botToken, chatId, messageId, text, keyboard, ct);
        else
            await SendMessageAsync(botToken, chatId, text, keyboard, ct, replyToMessageId);
    }

    public static string DescribeEntry(decimal amount, string currency, string? note, CategoryOption? category) =>
        $"💰 {FormatAmount(amount)} {currency}" +
        (note is not null ? $" · {note}" : "") +
        (category is not null ? $"\n📂 {category.Icon ?? "📁"} {category.Name}" : "");

    private async Task<CategoryOption?> GuessCategoryAsync(long userId, long? walletId, string? note, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(note))
            return null;

        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var categories = await LoadCategoriesAsync(db, userId, walletId, ct);

        // In a wallet every member's notes teach the guesser.
        var history = await BookTransactions(db, userId, walletId)
            .AsNoTracking()
            .Where(t => t.Note != null && t.CategoryId != null)
            .OrderByDescending(t => t.Id)
            .Take(200)
            .Select(t => new { t.Note, t.CategoryId })
            .ToListAsync(ct);

        return CategoryGuesser.Guess(note, categories, history.Select(h => (h.Note!, h.CategoryId!.Value)));
    }

    private static Task<List<CategoryOption>> LoadCategoriesAsync(ExpensesDbContext db, long userId, long? walletId, CancellationToken ct) =>
        WalletBooks.CategoriesOf(db, userId, walletId)
            .AsNoTracking()
            .Where(c => !c.IsArchived)
            .OrderBy(c => c.Name)
            .Select(c => new CategoryOption(c.Id, c.Name, c.Icon))
            .ToListAsync(ct);

    /// <summary>The transactions of one book: a wallet's (every member's) or the user's personal ones.</summary>
    private static IQueryable<Transaction> BookTransactions(ExpensesDbContext db, long userId, long? walletId) =>
        walletId is { } wallet
            ? db.Transactions.Where(t => t.WalletId == wallet)
            : db.Transactions.Where(t => t.UserId == userId && t.WalletId == null);

    private async Task<long?> ResolveWalletAsync(long userId, WalletChoice choice, CancellationToken ct)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
        return await DefaultWallet.ResolveAsync(db, userId, choice, ct);
    }

    /// <summary>Texts in the user's saved language, or in their Telegram app's language before the first entry.</summary>
    private async Task<BotText> TextForAsync(long? telegramUserId, string? languageCode, CancellationToken ct)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var saved = telegramUserId is { } id
            ? await db.Users.Where(u => u.TelegramUserId == id).Select(u => u.Language).FirstOrDefaultAsync(ct)
            : null;

        return BotText.For(saved ?? Languages.FromTelegram(languageCode));
    }

    private async Task<User> GetOrCreateUserAsync(long telegramUserId, string? firstName, string? languageCode, CancellationToken ct)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(x => x.TelegramUserId == telegramUserId, ct);

        if (user is not null)
            return user;

        user = UserFactory.Create(telegramUserId, firstName, Languages.FromTelegram(languageCode), clock.GetUtcNow().UtcDateTime);
        db.Users.Add(user);

        try
        {
            await db.SaveChangesAsync(ct);
            return user;
        }
        catch (DbUpdateException)
        {
            // Created concurrently by the API (first Mini App launch).
            db.ChangeTracker.Clear();
            return await db.Users.AsNoTracking().FirstAsync(x => x.TelegramUserId == telegramUserId, ct);
        }
    }

    private sealed record RecordedEntry(Transaction Transaction, CategoryOption? Category);

    private async Task<RecordedEntry?> RecordTransactionAsync(
        BotText t, User user, RecordCallback request, string? note, WalletChoice wallet, CancellationToken ct, BankMessage? bank = null,
        TransactionSource? source = null, string? questionKey = null)
    {
        var amountMinor = decimal.ToInt64(decimal.Round(request.Amount * 100m, 0, MidpointRounding.AwayFromZero));
        if (amountMinor <= 0)
            return null;

        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        if (questionKey is not null && await FindRecordedAsync(db, user.Id, questionKey, ct) is { } earlier)
            return earlier;

        // A bank's message goes to the account of its card, and into that account's book.
        var bankAccount = bank is null ? null : await Capture.AccountForCardAsync(db, user.Id, bank.CardSuffix, ct);
        var walletId = bankAccount is not null ? bankAccount.WalletId : await DefaultWallet.ResolveAsync(db, user.Id, wallet, ct);

        // The id comes from a button, so check that the user can still see the category and
        // it's active; one from another book (the default wallet changed meanwhile) follows by name.
        var visibleId = request.CategoryId is { } categoryId
            ? await WalletBooks.VisibleCategories(db, user.Id)
                .Where(c => c.Id == categoryId && !c.IsArchived)
                .Select(c => (long?)c.Id)
                .FirstOrDefaultAsync(ct)
            : null;

        var bookCategoryId = await WalletBooks.MapCategoryAsync(db, visibleId, user.Id, walletId, ct);
        var category = bookCategoryId is { } bookId
            ? await db.Categories.AsNoTracking()
                .Where(c => c.Id == bookId)
                .Select(c => new CategoryOption(c.Id, c.Name, c.Icon))
                .FirstAsync(ct)
            : null;

        var now = clock.GetUtcNow().UtcDateTime;
        var transaction = new Transaction
        {
            UserId = user.Id,
            CategoryId = category?.Id,
            AmountMinor = amountMinor,
            Currency = request.Currency ?? user.EntryCurrency,
            Type = request.Type,
            Note = note ?? t.DefaultNote(request.Type),
            OccurredAtUtc = bank is null ? now : Capture.OccurredAt(bank, now),
            CreatedAtUtc = now,
            Source = source ?? (bank is null ? TransactionSource.Bot : TransactionSource.BankMessage),
            WalletId = walletId,
            IdempotencyKey = questionKey,
            // The card's account, or the default one if it's still active and the user can still use it (e.g. a wallet they left).
            AccountId = bankAccount?.Id ??
                        (user.DefaultAccountId is { } accountId &&
                         await WalletBooks.VisibleAccounts(db, user.Id).AnyAsync(a => a.Id == accountId && !a.IsArchived, ct)
                            ? accountId
                            : null)
        };

        // The very first entry: a word on what makes the next ones worth it, after the confirmation.
        if (!await db.Transactions.AnyAsync(x => x.UserId == user.Id && x.Source != TransactionSource.Recurring, ct))
        {
            var texts = MessageText.For(user.Language);
            db.OutboxMessages.Add(OutboxMessage.Create(user.Id, OutboxKind.Onboarding, texts.FirstEntryTip, now.AddSeconds(2))
                .WithButton(texts.FirstEntryButton, MiniAppLinks.Accounts));
        }

        db.Transactions.Add(transaction);

        // The other members hear about it in the same commit, as with entries from the app.
        await WalletNotifications.QueueTransactionAsync(db, transaction, category?.Name, now, ct);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException) when (questionKey is not null)
        {
            // Another Worker handled the same question first (the unique index): answer with its entry.
            db.ChangeTracker.Clear();
            if (await FindRecordedAsync(db, user.Id, questionKey, ct) is { } recorded)
                return recorded;

            throw;
        }

        Telemetry.TransactionsCreated.Add(1,
            new KeyValuePair<string, object?>("source", "bot"),
            new KeyValuePair<string, object?>("type", transaction.Type.ToString()));

        return new RecordedEntry(transaction, category);
    }

    /// <summary>
    /// One question, one entry. Telegram repeats an update the Worker didn't get to confirm (a deploy
    /// restarts it), and people tap twice; the buttons disappear only after the entry is saved.
    /// </summary>
    private static string QuestionKey(long chatId, long? messageId, string callbackId) =>
        messageId is { } id
            ? string.Create(CultureInfo.InvariantCulture, $"tg:{chatId}:{id}")
            : $"tg:cb:{callbackId}";

    private static async Task<RecordedEntry?> FindRecordedAsync(ExpensesDbContext db, long userId, string questionKey, CancellationToken ct)
    {
        var entry = await db.Transactions.AsNoTracking()
            .Include(x => x.Category)
            .FirstOrDefaultAsync(x => x.UserId == userId && x.IdempotencyKey == questionKey, ct);

        return entry is null
            ? null
            : new RecordedEntry(entry, entry.Category is { } c ? new CategoryOption(c.Id, c.Name, c.Icon) : null);
    }

    /// <summary>
    /// For buttons that move money and stay on screen: false when this very press was handled before.
    /// The mark is saved by the caller together with the change.
    /// </summary>
    private async Task<bool> TryMarkCallbackAsync(ExpensesDbContext db, string callbackId, CancellationToken ct)
    {
        if (await db.ProcessedCallbacks.AnyAsync(x => x.Id == callbackId, ct))
            return false;

        db.ProcessedCallbacks.Add(new ProcessedCallback { Id = callbackId, CreatedAtUtc = clock.GetUtcNow().UtcDateTime });
        return true;
    }

    /// <summary>Someone who hasn't recorded anything yet gets the first steps rather than every command.</summary>
    private async Task<bool> IsNewcomerAsync(long telegramUserId, CancellationToken ct)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
        return !await db.Transactions.AnyAsync(t => t.User.TelegramUserId == telegramUserId && t.Source != TransactionSource.Recurring, ct);
    }

    /// <summary>/stats for the developer: who uses the app and how much. The Mini App's More tab has the details.</summary>
    private async Task SendStatsAsync(string botToken, BotText t, long chatId, CancellationToken ct)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
        var report = await UsageStats.BuildAsync(db, clock.GetUtcNow().UtcDateTime, ct);
        await SendWebAppMessageAsync(botToken, chatId, t.StatsReport(report), t.OpenAppButton, WebAppUrl, ct);
    }

    /// <summary>Sends the developer's answer to the feedback's author, in their language, through the outbox.</summary>
    private async Task AnswerFeedbackAsync(string botToken, BotText t, long chatId, long feedbackId, string answer, CancellationToken ct)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var feedback = await db.Feedback
            .AsNoTracking()
            .Where(f => f.Id == feedbackId)
            .Select(f => new { f.UserId, f.Text, Language = f.User != null ? f.User.Language : null })
            .FirstOrDefaultAsync(ct);

        if (feedback?.UserId is not { } authorId)
        {
            await SendMessageAsync(botToken, chatId, t.FeedbackAnswerNoAuthor(feedbackId), null, ct);
            return;
        }

        var reply = MessageText.For(feedback.Language).FeedbackReply(feedback.Text, answer.Trim());
        db.OutboxMessages.Add(OutboxMessage.Create(authorId, OutboxKind.FeedbackReply, reply, clock.GetUtcNow().UtcDateTime));
        await db.SaveChangesAsync(ct);

        await SendMessageAsync(botToken, chatId, t.FeedbackAnswerSent(feedbackId), null, ct);
    }

    /// <summary>Saves an idea or problem from the chat; the Worker forwards it to the developer.</summary>
    private async Task SubmitIdeaAsync(
        string botToken, BotText t, long chatId, long telegramUserId, string? firstName, string? languageCode, string text,
        CancellationToken ct)
    {
        var user = await GetOrCreateUserAsync(telegramUserId, firstName, languageCode, ct);

        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var status = await FeedbackInbox.SubmitAsync(db, user.Id, FeedbackKind.Idea, text, "bot", null,
            clock.GetUtcNow().UtcDateTime, ct);

        var reply = status switch
        {
            FeedbackStatus.Saved => t.FeedbackThanks,
            FeedbackStatus.TooLong => t.FeedbackTooLong(Feedback.MaxTextLength),
            FeedbackStatus.TooMany => t.FeedbackTooMany,
            _ => t.IdeaPrompt
        };

        await SendMessageAsync(botToken, chatId, reply, null, ct);
    }

    public const string MovePrefix = "mv:";
    public const string DefaultWalletPrefix = "dw:";

    /// <summary>"mv:{transactionId}:{walletId}" moves a recorded entry; wallet 0 means personal.</summary>
    public static string BuildMoveCallback(long transactionId, long? walletId) =>
        string.Create(CultureInfo.InvariantCulture, $"{MovePrefix}{transactionId}:{walletId ?? 0}");

    public static bool TryParseMoveCallback(string data, out long transactionId, out long? walletId)
    {
        transactionId = 0;
        walletId = null;

        if (!data.StartsWith(MovePrefix, StringComparison.Ordinal))
            return false;

        var parts = data[MovePrefix.Length..].Split(':');
        if (parts.Length != 2 ||
            !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out transactionId) ||
            !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var wallet))
        {
            return false;
        }

        walletId = wallet == 0 ? null : wallet;
        return transactionId > 0;
    }

    public const string WalletAlertsPrefix = "wa:";

    /// <summary>"wa:{0|1|2}" sets how the user hears about other members' entries.</summary>
    public static string BuildWalletAlertsCallback(WalletAlertMode mode) =>
        string.Create(CultureInfo.InvariantCulture, $"{WalletAlertsPrefix}{(int)mode}");

    public static bool TryParseWalletAlertsCallback(string data, out WalletAlertMode mode)
    {
        mode = WalletAlertMode.Each;

        if (!data.StartsWith(WalletAlertsPrefix, StringComparison.Ordinal) ||
            !int.TryParse(data[WalletAlertsPrefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var value) ||
            !Enum.IsDefined((WalletAlertMode)value))
        {
            return false;
        }

        mode = (WalletAlertMode)value;
        return true;
    }

    private async Task SetWalletAlertsAsync(
        string botToken, BotText t, long chatId, long? messageId, long telegramUserId, string? firstName, string? languageCode,
        WalletAlertMode mode, CancellationToken ct)
    {
        var user = await GetOrCreateUserAsync(telegramUserId, firstName, languageCode, ct);

        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
        await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.WalletAlerts, mode), ct);

        await EditOrSendAsync(botToken, chatId, messageId, t.WalletAlertsSet(mode), ct);
    }

    /// <summary>"dw:{walletId}" sets where new entries go; 0 means personal.</summary>
    public static string BuildDefaultWalletCallback(long? walletId) =>
        string.Create(CultureInfo.InvariantCulture, $"{DefaultWalletPrefix}{walletId ?? 0}");

    public static bool TryParseDefaultWalletCallback(string data, out long? walletId)
    {
        walletId = null;

        if (!data.StartsWith(DefaultWalletPrefix, StringComparison.Ordinal) ||
            !long.TryParse(data[DefaultWalletPrefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var wallet))
        {
            return false;
        }

        walletId = wallet == 0 ? null : wallet;
        return true;
    }

    /// <summary>
    /// The "recorded" message: what was recorded and where it went, with "undo"
    /// and, for a member of a shared wallet, a button that moves the entry
    /// between personal and shared.
    /// </summary>
    private async Task<(string Text, object Keyboard)> DescribeRecordedAsync(
        BotText t, long userId, Transaction transaction, string? category, CancellationToken ct, BankMessage? bank = null)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var wallets = await db.WalletMembers
            .AsNoTracking()
            .Where(m => m.UserId == userId)
            .OrderBy(m => m.JoinedAtUtc)
            .Select(m => new { m.WalletId, m.Wallet.Name })
            .ToListAsync(ct);

        var current = wallets.FirstOrDefault(w => w.WalletId == transaction.WalletId);
        var place = current is not null ? t.WalletPlace(current.Name) : wallets.Count > 0 ? t.PersonalPlace : null;

        var account = transaction.AccountId is { } accountId
            ? await db.Accounts.Where(a => a.Id == accountId).Select(a => a.Name).FirstOrDefaultAsync(ct)
            : null;
        if (account is not null)
            place = place is null ? $"💳 {account}" : $"{place} · 💳 {account}";

        var text = t.Recorded(
            transaction.Type,
            $"{FormatAmount(transaction.AmountMinor / 100m)} {transaction.Currency}",
            category,
            transaction.Note == t.DefaultNote(transaction.Type) ? null : transaction.Note,
            place);

        var buttons = new List<object> { new { text = t.UndoButton, callback_data = BotUndo.BuildCallback(transaction.Id) } };

        // With more than one account to choose from, the entry's account can be changed here too.
        if (await BotAccounts.UsableAsync(db, userId, transaction.WalletId, ct) is { Count: > 1 })
            buttons.Add(new { text = t.AccountButton, callback_data = BotAccounts.Pick(transaction.Id) });

        if (current is not null)
        {
            buttons.Add(new { text = t.MoveToPersonalButton, callback_data = BuildMoveCallback(transaction.Id, null) });
        }
        else if (wallets.Count > 0)
        {
            var targetId = await DefaultWallet.ResolveAsync(db, userId, WalletChoice.Shared, ct);
            var target = wallets.FirstOrDefault(w => w.WalletId == targetId) ?? wallets[0];
            buttons.Add(new { text = t.MoveToWalletButton(target.Name), callback_data = BuildMoveCallback(transaction.Id, target.WalletId) });
        }

        var rows = new List<object[]> { buttons.ToArray() };

        // The bank told the balance after it: offer to bring the account in line when it differs.
        if (bank is { BalanceMinor: { } bankBalance } && transaction.AccountId is { } recordedAccount &&
            await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == recordedAccount, ct) is { } bankAccount &&
            (bank.BalanceCurrency ?? bankAccount.Currency) == bankAccount.Currency)
        {
            var then = await AccountBalances.AtAsync(db, bankAccount, transaction.OccurredAtUtc, clock.GetUtcNow().UtcDateTime, ct);
            if (then != bankBalance)
                rows.Add([new { text = t.ReconcileToBankButton(FormatAmount(bankBalance / 100m), bankAccount.Currency), callback_data = BotAccounts.Balance(transaction.Id, bankBalance) }]);
        }

        return (text, new { inline_keyboard = rows.ToArray() });
    }

    /// <summary>
    /// "⚖️ Bank says 12 345 — set it": the entry's account takes the balance the bank reported right after
    /// that entry; whatever was recorded later still counts on top.
    /// </summary>
    private async Task ReconcileToBankAsync(
        string botToken, BotText t, long chatId, long? messageId, long telegramUserId, long transactionId, long balanceMinor, CancellationToken ct)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.TelegramUserId == telegramUserId, ct);
        var entry = user is null
            ? null
            : await db.Transactions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == transactionId && x.UserId == user.Id, ct);
        var account = entry?.AccountId is { } accountId
            ? await WalletBooks.VisibleAccounts(db, user!.Id).AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId && !a.IsArchived, ct)
            : null;
        if (user is null || entry is null || account is null)
        {
            await SendMessageAsync(botToken, chatId, t.AccountUnavailable, null, ct);
            return;
        }

        await Capture.ReconcileAsync(db, account, balanceMinor, user.Id, MessageText.For(user.Language).ReconcileNote,
            entry.OccurredAtUtc, clock.GetUtcNow().UtcDateTime, ct);
        await db.SaveChangesAsync(ct);

        if (messageId is { } id)
            await CallTelegramAsync(botToken, "editMessageReplyMarkup",
                new { chat_id = chatId, message_id = id, reply_markup = new { inline_keyboard = Array.Empty<object[]>() } }, ct);
        await SendMessageAsync(botToken, chatId, t.ReconciledToBank(account.Name, FormatAmount(balanceMinor / 100m), account.Currency), null, ct);
    }

    /// <summary>The "→ 👤 Personal" / "→ 👥 Family" button under a recorded entry.</summary>
    private async Task MoveTransactionAsync(
        string botToken, BotText t, long chatId, long? messageId, long telegramUserId, long transactionId, long? walletId,
        CancellationToken ct)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var transaction = await db.Transactions
            .Include(x => x.Category)
            .FirstOrDefaultAsync(x => x.Id == transactionId && x.User.TelegramUserId == telegramUserId, ct);

        if (transaction is null)
        {
            await EditOrSendAsync(botToken, chatId, messageId, t.AlreadyDeleted, ct);
            return;
        }

        if (walletId is { } id &&
            !await db.WalletMembers.AnyAsync(m => m.WalletId == id && m.UserId == transaction.UserId, ct))
        {
            await SendMessageAsync(botToken, chatId, t.WalletUnavailable, null, ct);
            return;
        }

        if (transaction.WalletId != walletId)
        {
            transaction.WalletId = walletId;
            transaction.CategoryId = await WalletBooks.MapCategoryAsync(db, transaction.CategoryId, transaction.UserId, walletId, ct);
            transaction.Category = transaction.CategoryId is { } movedCategory
                ? await db.Categories.FirstAsync(c => c.Id == movedCategory, ct)
                : null;
            await WalletNotifications.QueueTransactionAsync(db, transaction, transaction.Category?.Name,
                clock.GetUtcNow().UtcDateTime, ct);
            await db.SaveChangesAsync(ct);
        }

        var category = transaction.Category is { } c ? $"{c.Icon} {c.Name}" : null;
        var (text, keyboard) = await DescribeRecordedAsync(t, transaction.UserId, transaction, category, ct);

        if (messageId is { } id2)
            await EditMessageAsync(botToken, chatId, id2, text, keyboard, ct);
        else
            await SendMessageAsync(botToken, chatId, text, keyboard, ct);
    }

    /// <summary>"💳 Account" under a recorded entry: the accounts of its book as buttons.</summary>
    private async Task ShowAccountPickerAsync(
        string botToken, BotText t, long chatId, long? messageId, long telegramUserId, long transactionId, CancellationToken ct)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var transaction = await db.Transactions.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == transactionId && x.User.TelegramUserId == telegramUserId, ct);
        if (transaction is null)
        {
            await EditOrSendAsync(botToken, chatId, messageId, t.AlreadyDeleted, ct);
            return;
        }

        var accounts = await BotAccounts.UsableAsync(db, transaction.UserId, transaction.WalletId, ct);
        string Mark(bool selected) => selected ? "✅ " : "";

        var rows = accounts
            .Select(a => new object[] { new { text = $"{Mark(a.Id == transaction.AccountId)}{BotAccounts.Icon(a.Kind)} {a.Name} ({a.Currency})", callback_data = BotAccounts.Set(transactionId, a.Id) } })
            .Append(new object[] { new { text = Mark(transaction.AccountId is null) + t.NoAccountButton, callback_data = BotAccounts.Set(transactionId, null) } })
            .ToArray();

        if (messageId is { } id)
            await CallTelegramAsync(botToken, "editMessageReplyMarkup",
                new { chat_id = chatId, message_id = id, reply_markup = new { inline_keyboard = rows } }, ct);
        else
            await SendMessageAsync(botToken, chatId, t.PickAccount, new { inline_keyboard = rows }, ct);
    }

    private async Task SetEntryAccountAsync(
        string botToken, BotText t, long chatId, long? messageId, long telegramUserId, long transactionId, long? accountId, CancellationToken ct)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var transaction = await db.Transactions
            .Include(x => x.Category)
            .FirstOrDefaultAsync(x => x.Id == transactionId && x.User.TelegramUserId == telegramUserId, ct);
        if (transaction is null)
        {
            await EditOrSendAsync(botToken, chatId, messageId, t.AlreadyDeleted, ct);
            return;
        }

        if (accountId is { } id && !(await BotAccounts.UsableAsync(db, transaction.UserId, transaction.WalletId, ct)).Any(a => a.Id == id))
        {
            await SendMessageAsync(botToken, chatId, t.AccountUnavailable, null, ct);
            return;
        }

        transaction.AccountId = accountId;
        await db.SaveChangesAsync(ct);

        var category = transaction.Category is { } c ? $"{c.Icon} {c.Name}" : null;
        var (text, keyboard) = await DescribeRecordedAsync(t, transaction.UserId, transaction, category, ct);
        if (messageId is { } message)
            await EditMessageAsync(botToken, chatId, message, text, keyboard, ct);
        else
            await SendMessageAsync(botToken, chatId, text, keyboard, ct);
    }

    /// <summary>/account: which account new entries from the bot are paid from.</summary>
    private async Task ShowDefaultAccountChoiceAsync(
        string botToken, BotText t, long chatId, long telegramUserId, string? firstName, string? languageCode, CancellationToken ct)
    {
        var user = await GetOrCreateUserAsync(telegramUserId, firstName, languageCode, ct);

        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var accounts = await BotAccounts.UsableAsync(db, user.Id, null, ct, includeWallets: true);
        if (accounts.Count == 0)
        {
            await SendWebAppMessageAsync(botToken, chatId, t.NoAccountsYet, t.AccountsButton, WebAppUrl, ct);
            return;
        }

        var current = await db.Users.Where(u => u.Id == user.Id).Select(u => u.DefaultAccountId).FirstAsync(ct);
        string Mark(bool selected) => selected ? "✅ " : "";

        var rows = accounts
            .Select(a => new object[] { new { text = $"{Mark(a.Id == current)}{BotAccounts.Icon(a.Kind)} {a.Name} ({a.Currency})", callback_data = BotAccounts.Default(a.Id) } })
            .Append(new object[] { new { text = Mark(current is null) + t.NoAccountButton, callback_data = BotAccounts.Default(null) } })
            .ToArray();

        await SendMessageAsync(botToken, chatId, t.DefaultAccountPrompt, new { inline_keyboard = rows }, ct);
    }

    private async Task SetDefaultAccountAsync(
        string botToken, BotText t, long chatId, long? messageId, long telegramUserId, string? firstName, string? languageCode,
        long? accountId, CancellationToken ct)
    {
        var user = await GetOrCreateUserAsync(telegramUserId, firstName, languageCode, ct);

        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var account = accountId is { } id
            ? (await BotAccounts.UsableAsync(db, user.Id, null, ct, includeWallets: true)).FirstOrDefault(a => a.Id == id)
            : null;
        if (accountId is not null && account is null)
        {
            await SendMessageAsync(botToken, chatId, t.AccountUnavailable, null, ct);
            return;
        }

        await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.DefaultAccountId, accountId), ct);
        await EditOrSendAsync(botToken, chatId, messageId, t.DefaultAccountSet(account?.Name), ct);
    }

    /// <summary>
    /// /reserves: what each reserve asks to set aside this month, with a button that records it
    /// as set aside (money moving into a savings account is done in the app).
    /// </summary>
    /// <summary>
    /// /split: in every wallet that splits its spending, who owes whom, in the user's display currency,
    /// with a "✅ I paid them back" button for each payment the user owes.
    /// </summary>
    private async Task ShowSplitAsync(
        string botToken, BotText t, long chatId, long? messageId, long telegramUserId, string? firstName, string? languageCode, CancellationToken ct)
    {
        var user = await GetOrCreateUserAsync(telegramUserId, firstName, languageCode, ct);

        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var wallets = await db.Wallets.AsNoTracking()
            .Where(w => w.SplitEnabled && w.Members.Any(m => m.UserId == user.Id))
            .OrderBy(w => w.Name)
            .Select(w => new { w.Id, w.Name })
            .ToListAsync(ct);

        if (wallets.Count == 0)
        {
            await SendWebAppMessageAsync(botToken, chatId, t.NoSplitWallets, t.SplitButton, WebAppUrl, ct);
            return;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var lines = new List<string> { t.SplitTitle };
        var buttons = new List<object[]>();
        foreach (var wallet in wallets)
        {
            var split = (await WalletSplit.ComputeAsync(db, wallet.Id, user.DisplayCurrency, now, ct))!;
            string Name(long id) => split.Members.FirstOrDefault(m => m.UserId == id)?.Name is { Length: > 0 } n ? n : $"#{id}";

            lines.Add(t.SplitWallet(wallet.Name));
            if (split.ToSettle.Count == 0)
                lines.Add(t.SplitEven);

            foreach (var p in split.ToSettle)
            {
                var amount = FormatAmount(p.AmountMinor / 100m);
                if (p.FromUserId == user.Id)
                {
                    lines.Add(t.SplitYouOwe(Name(p.ToUserId), amount, split.Currency));
                    buttons.Add([new { text = t.SettleButton(Name(p.ToUserId), amount, split.Currency), callback_data = BotAccounts.Settle(wallet.Id, p.ToUserId, p.AmountMinor, split.Currency) }]);
                }
                else if (p.ToUserId == user.Id)
                    lines.Add(t.SplitOwesYou(Name(p.FromUserId), amount, split.Currency));
                else
                    lines.Add(t.SplitOthers(Name(p.FromUserId), Name(p.ToUserId), amount, split.Currency));
            }
        }

        var keyboard = buttons.Count > 0 ? new { inline_keyboard = buttons.ToArray() } : null;
        if (messageId is { } id)
            await EditMessageAsync(botToken, chatId, id, string.Join("\n", lines), keyboard ?? (object)new { inline_keyboard = Array.Empty<object[]>() }, ct);
        else
            await SendMessageAsync(botToken, chatId, string.Join("\n", lines), keyboard, ct);
    }

    /// <summary>"✅ I paid them back" under /split: the settlement is recorded, the other side told, the count redrawn.</summary>
    private async Task SettleFromBotAsync(
        string botToken, BotText t, long chatId, long? messageId, long telegramUserId, string? firstName, string? languageCode,
        long walletId, long toUserId, long amountMinor, string currency, string callbackId, CancellationToken ct)
    {
        var user = await GetOrCreateUserAsync(telegramUserId, firstName, languageCode, ct);

        await using (var scope = serviceProvider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
            var members = await db.WalletMembers.Where(m => m.WalletId == walletId && m.Wallet.SplitEnabled)
                .Select(m => m.UserId).ToListAsync(ct);
            if (members.Contains(user.Id) && members.Contains(toUserId) && toUserId != user.Id &&
                await TryMarkCallbackAsync(db, callbackId, ct))
            {
                var now = clock.GetUtcNow().UtcDateTime;
                var settlement = new WalletSettlement
                {
                    WalletId = walletId, FromUserId = user.Id, ToUserId = toUserId, AmountMinor = amountMinor, Currency = currency,
                    OccurredAtUtc = now, CreatedByUserId = user.Id, CreatedAtUtc = now
                };
                db.WalletSettlements.Add(settlement);
                await WalletNotifications.QueueSettlementAsync(db, settlement, now, ct);
                await db.SaveChangesAsync(ct);
            }
        }

        await ShowSplitAsync(botToken, t, chatId, messageId, telegramUserId, firstName, languageCode, ct);
    }

    private async Task ShowReservesAsync(
        string botToken, BotText t, long chatId, long? messageId, long telegramUserId, string? firstName, string? languageCode, CancellationToken ct)
    {
        var user = await GetOrCreateUserAsync(telegramUserId, firstName, languageCode, ct);

        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var reserves = await db.Reserves.AsNoTracking()
            .Where(r => (r.WalletId == null && r.UserId == user.Id) ||
                        (r.WalletId != null && db.WalletMembers.Any(m => m.WalletId == r.WalletId && m.UserId == user.Id)))
            .OrderBy(r => r.NextDueDate)
            .ToListAsync(ct);

        if (reserves.Count == 0)
        {
            await SendWebAppMessageAsync(botToken, chatId, t.NoReservesYet, t.ReservesButton, WebAppUrl, ct);
            return;
        }

        var lines = new List<string> { t.ReservesTitle };
        var buttons = new List<object[]>();
        foreach (var r in reserves)
        {
            var plan = ReservePlan.For(r.AmountMinor, r.SavedMinor, r.IntervalMonths, r.NextDueDate, today);
            lines.Add(t.ReserveLine(r.Name, FormatAmount(r.SavedMinor / 100m), FormatAmount(r.AmountMinor / 100m), r.Currency,
                r.NextDueDate.ToDateTime(TimeOnly.MinValue), plan.MonthlyNow > 0 ? FormatAmount(plan.MonthlyNow / 100m) : null));
            if (plan.MonthlyNow > 0)
                buttons.Add([new { text = t.SetAsideButton(r.Name, FormatAmount(plan.MonthlyNow / 100m), r.Currency), callback_data = BotAccounts.SetAside(r.Id) }]);
        }

        var keyboard = buttons.Count > 0 ? new { inline_keyboard = buttons.ToArray() } : null;
        if (messageId is { } id)
            await EditMessageAsync(botToken, chatId, id, string.Join("\n", lines), keyboard ?? (object)new { inline_keyboard = Array.Empty<object[]>() }, ct);
        else
            await SendMessageAsync(botToken, chatId, string.Join("\n", lines), keyboard, ct);
    }

    /// <summary>"Set aside 2 500" under /reserves: this month's share counts as set aside.</summary>
    private async Task SetAsideFromBotAsync(
        string botToken, BotText t, long chatId, long? messageId, long telegramUserId, string? firstName, string? languageCode,
        long reserveId, string callbackId, CancellationToken ct)
    {
        var user = await GetOrCreateUserAsync(telegramUserId, firstName, languageCode, ct);

        await using (var scope = serviceProvider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
            var found = await ConcurrentWrites.RetryAsync(db, async () =>
            {
                var reserve = await db.Reserves.FirstOrDefaultAsync(r => r.Id == reserveId &&
                    ((r.WalletId == null && r.UserId == user.Id) ||
                     (r.WalletId != null && db.WalletMembers.Any(m => m.WalletId == r.WalletId && m.UserId == user.Id))), ct);
                if (reserve is null)
                    return false;

                var plan = ReservePlan.For(reserve.AmountMinor, reserve.SavedMinor, reserve.IntervalMonths, reserve.NextDueDate,
                    DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));
                if (plan.MonthlyNow > 0 && await TryMarkCallbackAsync(db, callbackId, ct))
                {
                    reserve.SavedMinor += plan.MonthlyNow;
                    await db.SaveChangesAsync(ct);
                }

                return true;
            });

            if (!found)
            {
                await SendMessageAsync(botToken, chatId, t.AlreadyDeleted, null, ct);
                return;
            }
        }

        await ShowReservesAsync(botToken, t, chatId, messageId, telegramUserId, firstName, languageCode, ct);
    }

    /// <summary>/wallet: personal or one of the user's shared wallets as the default for new entries.</summary>
    private async Task ShowWalletChoiceAsync(
        string botToken, BotText t, long chatId, long telegramUserId, string? firstName, string? languageCode, CancellationToken ct)
    {
        var user = await GetOrCreateUserAsync(telegramUserId, firstName, languageCode, ct);

        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var wallets = await db.WalletMembers
            .AsNoTracking()
            .Where(m => m.UserId == user.Id)
            .OrderBy(m => m.JoinedAtUtc)
            .Select(m => new { m.WalletId, m.Wallet.Name })
            .ToListAsync(ct);

        if (wallets.Count == 0)
        {
            await SendWebAppMessageAsync(botToken, chatId, t.NoWalletsYet, t.WalletsButton, WebAppUrl, ct);
            return;
        }

        var current = await DefaultWallet.ResolveAsync(db, user.Id, WalletChoice.Default, ct);
        string Mark(bool selected) => selected ? "✅ " : "";

        var rows = new List<object[]>
        {
            new object[] { new { text = Mark(current is null) + t.PersonalPlace, callback_data = BuildDefaultWalletCallback(null) } }
        };
        rows.AddRange(wallets.Select(w => new object[]
        {
            new { text = Mark(current == w.WalletId) + t.WalletPlace(w.Name), callback_data = BuildDefaultWalletCallback(w.WalletId) }
        }));

        var currentName = wallets.FirstOrDefault(w => w.WalletId == current) is { } selected
            ? t.WalletPlace(selected.Name)
            : t.PersonalPlace;

        // How the user hears about the other members' entries, on one row.
        rows.Add(new object[]
        {
            new { text = Mark(user.WalletAlerts == WalletAlertMode.Each) + t.AlertEachButton, callback_data = BuildWalletAlertsCallback(WalletAlertMode.Each) },
            new { text = Mark(user.WalletAlerts == WalletAlertMode.Digest) + t.AlertDigestButton, callback_data = BuildWalletAlertsCallback(WalletAlertMode.Digest) },
            new { text = Mark(user.WalletAlerts == WalletAlertMode.Off) + t.AlertOffButton, callback_data = BuildWalletAlertsCallback(WalletAlertMode.Off) }
        });

        await SendMessageAsync(botToken, chatId, t.DefaultWalletPrompt(currentName) + "\n\n" + t.WalletAlertsTitle,
            new { inline_keyboard = rows }, ct);
    }

    private async Task SetDefaultWalletAsync(
        string botToken, BotText t, long chatId, long? messageId, long telegramUserId, string? firstName, string? languageCode,
        long? walletId, CancellationToken ct)
    {
        var user = await GetOrCreateUserAsync(telegramUserId, firstName, languageCode, ct);

        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        if (!await DefaultWallet.SetAsync(db, user.Id, walletId, ct))
        {
            await EditOrSendAsync(botToken, chatId, messageId, t.WalletUnavailable, ct);
            return;
        }

        var place = walletId is { } id
            ? t.WalletPlace(await db.Wallets.Where(w => w.Id == id).Select(w => w.Name).FirstAsync(ct))
            : t.PersonalPlace;

        await EditOrSendAsync(botToken, chatId, messageId, t.DefaultWalletSet(place), ct);
    }

    /// <summary>/undo: shows the latest transaction and asks before deleting it.</summary>
    private async Task OfferUndoAsync(string botToken, BotText t, long chatId, long telegramUserId, CancellationToken ct)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var last = await BotUndo.FindLastAsync(db, telegramUserId, ct);
        if (last is null)
        {
            await SendMessageAsync(botToken, chatId, t.NothingToUndo, null, ct);
            return;
        }

        var keyboard = new
        {
            inline_keyboard = new[]
            {
                new[]
                {
                    new { text = t.DeleteButton, callback_data = BotUndo.BuildCallback(last.Id) },
                    new { text = t.KeepButton, callback_data = KeepData }
                }
            }
        };

        await SendMessageAsync(botToken, chatId, t.ConfirmUndo(last.Describe(t)), keyboard, ct);
    }

    private async Task UndoAsync(string botToken, BotText t, long chatId, long? messageId, long telegramUserId, long transactionId, CancellationToken ct)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var deleted = await BotUndo.DeleteAsync(db, telegramUserId, transactionId, ct);

        var text = deleted is not null
            ? t.Undone(deleted.Describe(t))
            : t.AlreadyDeleted;

        await EditOrSendAsync(botToken, chatId, messageId, text, ct);
    }

    private async Task SendWeeklyReportAsync(string botToken, BotText t, long chatId, long telegramUserId, CancellationToken ct)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(x => x.TelegramUserId == telegramUserId, ct);

        if (user is null)
        {
            await SendMessageAsync(botToken, chatId, t.NoDataYet, null, ct);
            return;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var weekAgo = now.AddDays(-7);
        var currency = user.DisplayCurrency;

        var week = await ConvertedTotals.LoadAsync(db,
            db.Transactions.Where(t => t.UserId == user.Id && t.OccurredAtUtc >= weekAgo),
            currency, now, ct);

        var expense = week.Where(e => e.Type == TransactionType.Expense).Sum(e => e.AmountMinor);
        var income = week.Where(e => e.Type == TransactionType.Income).Sum(e => e.AmountMinor);
        var topCategories = ConvertedTotals.TopExpenseCategories(week, 5);

        var lines = new List<string>
        {
            t.ReportTitle,
            "",
            t.ReportExpenses(t.Money(expense, currency)),
            t.ReportIncome(t.Money(income, currency))
        };

        if (topCategories.Count > 0)
        {
            lines.Add("");
            lines.Add(t.TopCategories);
            lines.AddRange(topCategories.Select(c => $"  • {c.Name ?? t.Shared.NoCategory}: {t.Money(c.Total, currency)}"));
        }

        lines.Add("");
        lines.Add(t.ReportFooter(currency));

        await SendMessageAsync(botToken, chatId, string.Join("\n", lines), null, ct);
    }

    private Task SendWebAppMessageAsync(
        string botToken, long chatId, string text, string buttonText, string url, CancellationToken ct)
    {
        var keyboard = new
        {
            inline_keyboard = new[]
            {
                new[] { new { text = buttonText, web_app = new { url } } }
            }
        };

        return SendMessageAsync(botToken, chatId, text, keyboard, ct);
    }

    private Task SendMenuMessageAsync(string botToken, BotText t, long chatId, CancellationToken ct)
    {
        var keyboard = new
        {
            inline_keyboard = new object[][]
            {
                [
                    new { text = t.MenuSummary, callback_data = "menu_stats" },
                    new { text = t.MenuRecord, callback_data = "menu_expense" }
                ],
                [
                    new { text = t.MenuGoals, callback_data = "menu_goals" },
                    new { text = t.MenuCategories, callback_data = "menu_categories" }
                ],
                [
                    new { text = t.MenuUndo, callback_data = "menu_undo" }
                ],
                [
                    new { text = t.MenuOpenApp, web_app = new { url = WebAppUrl } }
                ]
            }
        };

        return SendMessageAsync(botToken, chatId, t.MenuTitle, keyboard, ct);
    }

    public static string FormatAmount(decimal amount) =>
        amount.ToString("0.##", CultureInfo.InvariantCulture);

    private Task SendMessageAsync(
        string botToken,
        long chatId,
        string text,
        object? replyMarkup,
        CancellationToken ct,
        long? replyToMessageId = null) =>
        CallTelegramAsync(botToken, "sendMessage", new
        {
            chat_id = chatId,
            text,
            reply_markup = replyMarkup,
            reply_parameters = replyToMessageId is { } messageId
                ? new { message_id = messageId, allow_sending_without_reply = true }
                : null
        }, ct);

    private Task EditMessageAsync(string botToken, long chatId, long messageId, string text, object? replyMarkup, CancellationToken ct) =>
        CallTelegramAsync(botToken, "editMessageText",
            new { chat_id = chatId, message_id = messageId, text, reply_markup = replyMarkup }, ct);

    private Task EditOrSendAsync(string botToken, long chatId, long? messageId, string text, CancellationToken ct) =>
        messageId is null
            ? SendMessageAsync(botToken, chatId, text, null, ct)
            : CallTelegramAsync(botToken, "editMessageText", new { chat_id = chatId, message_id = messageId.Value, text }, ct);

    private Task AnswerCallbackQueryAsync(string botToken, string callbackId, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(callbackId)
            ? Task.CompletedTask
            : CallTelegramAsync(botToken, "answerCallbackQuery", new { callback_query_id = callbackId }, ct);

    /// <summary>Sends a text and returns the new message's id (null when Telegram refused).</summary>
    private async Task<long?> SendTextForIdAsync(string botToken, long chatId, string text, long? replyToMessageId, CancellationToken ct)
    {
        try
        {
            var http = httpClientFactory.CreateClient();
            var json = JsonConvert.SerializeObject(new
            {
                chat_id = chatId,
                text,
                reply_parameters = replyToMessageId is { } id ? new { message_id = id, allow_sending_without_reply = true } : null
            }, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });

            using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
            using var response = await http.PostAsync($"https://api.telegram.org/bot{botToken}/sendMessage", content, ct);
            return response.IsSuccessStatusCode
                ? JObject.Parse(await response.Content.ReadAsStringAsync(ct))["result"]?["message_id"]?.Value<long>()
                : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Telegram sendMessage call failed");
            return null;
        }
    }

    private async Task CallTelegramAsync(string botToken, string method, object payload, CancellationToken ct)
    {
        try
        {
            var http = httpClientFactory.CreateClient();
            var json = JsonConvert.SerializeObject(
                payload,
                new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });

            using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
            using var response = await http.PostAsync($"https://api.telegram.org/bot{botToken}/{method}", content, ct);

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Telegram {Method} failed: {Status} {Body}",
                    method, (int)response.StatusCode, await response.Content.ReadAsStringAsync(ct));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Telegram {Method} call failed", method);
        }
    }
}
