using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Worker.Bot;

/// <summary>
/// Turns what the user sends (a text, a voice message, a receipt photo, a bank's SMS) into an entry:
/// asks "expense or income?" when it isn't clear, offers categories, and records on the last tap.
/// </summary>
public sealed class EntryHandler(EntryRecorder recorder, SpeechToText speech, ReceiptReader receipts) : IBotButtons
{
    private const string Cancel = "cancel";
    private const int UsageDays = 90;
    private const int HistoryForGuess = 200;

    /// <summary>A voice message or a photo; false when there is neither.</summary>
    public async Task<bool> TryReadAttachmentAsync(BotContext context, CancellationToken ct)
    {
        if (context.Message.Voice is { } voice)
            await ReadVoiceAsync(context, voice, ct);
        else if (PhotoId(context.Message) is { } photoId)
            await ReadReceiptAsync(context, photoId, ct);
        else
            return false;

        return true;
    }

    /// <summary>A bank's message or an entry typed by hand. False for a text that isn't about money.</summary>
    public async Task<bool> TryReadTextAsync(BotContext context, CancellationToken ct)
    {
        var text = context.Message.Text!;
        if (BankMessageParser.TryParse(text, out var bank))
            await OfferBankMessageAsync(context, bank, context.Message.MessageId, ct);
        else if (BotEntryParser.TryParseMessage(text, out var entry))
            await AskToConfirmAsync(context, entry, context.Message.MessageId, ct);
        else if (text.Any(char.IsDigit))
            await context.SendAsync(context.Text.AmountNotUnderstood, ct); // looks like an attempt: explain the format
        else
            return false;

        return true;
    }

    public async Task<bool> TryPressAsync(BotContext context, string data, CancellationToken ct)
    {
        if (data is Cancel or "cancel_expense")
            await context.ShowAsync(context.Text.Cancelled, ct);
        else if (RecordCallback.TryParseTypeStep(data, out var typeStep))
            await AskCategoryAsync(context, typeStep, ct);
        else if (RecordCallback.TryParse(data, out var request))
            await RecordAsync(context, request, ct);
        else
            return false;

        return true;
    }

    /// <summary>
    /// The transcript is shown as the bot's message and the rest goes on from it as if typed
    /// (the questions reply to that message, so the note is read back from it).
    /// </summary>
    private async Task ReadVoiceAsync(BotContext context, Voice voice, CancellationToken ct)
    {
        var t = context.Text;
        if (!speech.IsEnabled)
        {
            await context.SendAsync(t.VoiceOff, ct);
            return;
        }

        if (voice.Duration > SpeechToText.MaxSeconds)
        {
            await context.SendAsync(t.VoiceTooLong(SpeechToText.MaxSeconds), ct);
            return;
        }

        var user = await context.GetUserAsync(ct);
        var heard = await speech.TranscribeAsync(voice.FileId, user.Language, ct);
        var spoken = heard is null ? null : SpokenNumbers.Normalize(heard);
        if (!BotEntryParser.TryParseMessage(spoken, out var entry))
        {
            await context.SendAsync(t.VoiceNotUnderstood(spoken), ct);
            return;
        }

        var transcript = await context.SendAsync(EntryQuestion.VoicePrefix + spoken, ct, replyTo: context.Message.MessageId);
        await AskToConfirmAsync(context, entry, transcript ?? context.Message.MessageId, ct);
    }

    /// <summary>
    /// The receipt's line is shown as the bot's message and goes the bank message's way from it:
    /// account, duplicates, the category it had last time.
    /// </summary>
    private async Task ReadReceiptAsync(BotContext context, string photoId, CancellationToken ct)
    {
        if (await receipts.ReadAsync(photoId, ct) is not { } receipt)
        {
            await context.SendAsync(context.Text.ReceiptNotRead(receipts.VisionEnabled), ct);
            return;
        }

        var line = await context.SendAsync(Receipts.Line(receipt), ct, replyTo: context.Message.MessageId);
        await OfferBankMessageAsync(context, Receipts.AsBankMessage(receipt), line ?? context.Message.MessageId, ct, fromReceipt: true);
    }

    /// <summary>The photo's largest size, or an image sent as a file; null for any other message.</summary>
    private static string? PhotoId(Message message) =>
        message.Photo is { Count: > 0 } sizes ? sizes[^1].FileId
        : message.Document is { MimeType: { } type } document && type.StartsWith("image/", StringComparison.Ordinal) ? document.FileId
        : null;

    /// <summary>
    /// A bank's message: the account comes from the card's digits, the category from what this
    /// merchant was last time, and a possible duplicate is pointed out before anything is recorded.
    /// The usual category picker follows, so one tap records it.
    /// </summary>
    private static async Task OfferBankMessageAsync(
        BotContext context, BankMessage bank, long replyTo, CancellationToken ct, bool fromReceipt = false)
    {
        var db = context.Db;
        var t = context.Text;
        var user = await context.GetUserAsync(ct);

        var account = await Capture.AccountForCardAsync(db, user.Id, bank.CardSuffix, ct);
        if (!Currencies.TryNormalize(bank.Currency ?? account?.Currency ?? user.EntryCurrency, out var currency))
        {
            await context.SendAsync(t.BankCurrencyUnsupported(bank.Currency ?? "?", Currencies.SupportedList), ct);
            return;
        }

        var walletId = account is not null ? account.WalletId : await DefaultWallet.ResolveAsync(db, user.Id, WalletChoice.Default, ct);
        var duplicate = await Capture.FindDuplicateAsync(db, user.Id, walletId, bank.AmountMinor, currency, bank.Type,
            Capture.OccurredAt(bank, context.Now), ct);

        var remembered = await Capture.RememberedCategoryAsync(db, user.Id, walletId, bank.Merchant, bank.Type, ct);
        var categories = await LoadCategoriesAsync(db, user.Id, walletId, ct);
        var categoryId = remembered ?? (await GuessCategoryAsync(db, user.Id, walletId, bank.Merchant, categories, ct))?.Id;

        var request = new RecordCallback(bank.Type, bank.AmountMinor / 100m, currency, categoryId);
        var heading = (fromReceipt ? t.FromReceipt(account?.Name, bank.OccurredAt) : t.FromBank(bank.Bank, account?.Name, bank.OccurredAt)) +
                      (duplicate is not null ? "\n" + t.PossibleDuplicate(duplicate.OccurredAtUtc, duplicate.Note) : "");

        await ShowCategoryPickerAsync(context, request, bank.Merchant, walletId, categories, ct, replyTo, heading);
    }

    /// <summary>
    /// First answer to an entry: asks "expense or income?" unless the sign
    /// already said it, in which case it goes straight to the category picker.
    /// </summary>
    private static async Task AskToConfirmAsync(BotContext context, BotEntry entry, long replyTo, CancellationToken ct)
    {
        var t = context.Text;
        var user = await context.GetUserAsync(ct);
        var currency = entry.Currency ?? user.EntryCurrency;

        // Categories come from the book the entry will go into: personal or the shared wallet's.
        var walletId = await DefaultWallet.ResolveAsync(context.Db, user.Id, entry.Wallet, ct);
        var categories = await LoadCategoriesAsync(context.Db, user.Id, walletId, ct);
        var guess = await GuessCategoryAsync(context.Db, user.Id, walletId, entry.Note, categories, ct);
        var request = new RecordCallback(entry.Type ?? TransactionType.Expense, entry.Amount, currency, guess?.Id);

        if (entry.Type is not null)
        {
            await ShowCategoryPickerAsync(context, request, entry.Note, walletId, categories, ct, replyTo);
            return;
        }

        // Replying to the user's message lets the button handlers read the note back.
        await context.SendAsync(DescribeEntry(entry.Amount, currency, entry.Note, guess) + "\n\n" + t.ExpenseOrIncome, ct, new Keyboard(
        [
            [
                Button.Press(t.ExpenseButton, request.BuildTypeStep()),
                Button.Press(t.IncomeButton, (request with { Type = TransactionType.Income }).BuildTypeStep())
            ],
            [Button.Press(t.CancelButton, Cancel)]
        ]), replyTo);
    }

    /// <summary>"Expense" or "income" was pressed: the category is next.</summary>
    private static async Task AskCategoryAsync(BotContext context, RecordCallback request, CancellationToken ct)
    {
        var user = await context.GetUserAsync(ct);
        var question = EntryQuestion.Read(context.Message.ReplyToMessage?.Text);
        var walletId = await DefaultWallet.ResolveAsync(context.Db, user.Id, question.Wallet, ct);
        var categories = await LoadCategoriesAsync(context.Db, user.Id, walletId, ct);
        await ShowCategoryPickerAsync(context, request, question.Note, walletId, categories, ct);
    }

    private async Task RecordAsync(BotContext context, RecordCallback request, CancellationToken ct)
    {
        var question = EntryQuestion.Read(context.Message.ReplyToMessage?.Text);
        if (await recorder.RecordAsync(context, request, question, ct) is { } transaction)
            await recorder.ShowRecordedAsync(context, transaction, ct, question.Bank);
        else
            await context.ShowAsync(context.Text.RecordFailed, ct);
    }

    /// <summary>Offers the guessed category and the user's most used ones as buttons that record the entry.</summary>
    private static async Task ShowCategoryPickerAsync(
        BotContext context, RecordCallback request, string? note, long? walletId, List<CategoryOption> categories, CancellationToken ct,
        long? replyTo = null, string? heading = null)
    {
        var t = context.Text;
        var user = await context.GetUserAsync(ct);
        var since = context.Now.AddDays(-UsageDays);

        var usage = await BookTransactions(context.Db, user.Id, walletId)
            .AsNoTracking()
            .Where(x => x.Type == request.Type && x.CategoryId != null && x.CreatedAtUtc >= since)
            .GroupBy(x => x.CategoryId!.Value)
            .Select(g => new { CategoryId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.CategoryId, x => x.Count, ct);

        var guess = categories.FirstOrDefault(c => c.Id == request.CategoryId);

        string Record(long? categoryId) => (request with { CategoryId = categoryId }).Build();

        var rows = CategoryGuesser.Suggest(categories, usage, guess?.Id)
            .Select(c => Button.Press((c.Id == guess?.Id ? "⭐ " : "") + $"{c.Icon ?? "📁"} {c.Name}", Record(c.Id)))
            .Chunk(2)
            .Append([Button.Press(t.NoCategoryButton, Record(null)), Button.Press(t.CancelButton, Cancel)])
            .ToArray();

        var text = (heading is null ? "" : heading + "\n") +
                   DescribeEntry(request.Amount, request.Currency ?? user.EntryCurrency, note, guess) +
                   "\n\n" + t.ChooseCategory(request.Type);
        await context.ShowAsync(text, ct, new Keyboard(rows), replyTo);
    }

    private static string DescribeEntry(decimal amount, string currency, string? note, CategoryOption? category) =>
        $"💰 {BotText.Amount(amount)} {currency}" +
        (note is not null ? $" · {note}" : "") +
        (category is not null ? $"\n📂 {category.Icon ?? "📁"} {category.Name}" : "");

    private static async Task<CategoryOption?> GuessCategoryAsync(
        ExpensesDbContext db, long userId, long? walletId, string? note, List<CategoryOption> categories, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(note))
            return null;

        // In a wallet every member's notes teach the guesser.
        var history = await BookTransactions(db, userId, walletId)
            .AsNoTracking()
            .Where(t => t.Note != null && t.CategoryId != null)
            .OrderByDescending(t => t.Id)
            .Take(HistoryForGuess)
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
}
