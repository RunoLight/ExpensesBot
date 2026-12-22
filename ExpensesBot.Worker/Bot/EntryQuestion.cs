using ExpensesBot.Data;
using ExpensesBot.Data.Entities;

namespace ExpensesBot.Worker.Bot;

/// <summary>
/// What the message behind the bot's question said. A button carries the amount and the category, but
/// not the note (64 bytes at most), so the message the question replies to is read again: the user's
/// text or bank SMS, or the bot's own line with a voice message's transcript or a receipt.
/// </summary>
public sealed record EntryQuestion(string? Note, WalletChoice Wallet, BankMessage? Bank, TransactionSource Source)
{
    /// <summary>Starts the bot's message with a voice message's transcript.</summary>
    public const string VoicePrefix = "🎙 ";

    public static EntryQuestion Read(string? original)
    {
        if (Receipts.TryParseLine(original, out var receipt))
            return new EntryQuestion(receipt.Merchant, WalletChoice.Default, Receipts.AsBankMessage(receipt), TransactionSource.Receipt);

        if (original is not null && BankMessageParser.TryParse(original, out var bank))
            return new EntryQuestion(bank.Merchant, WalletChoice.Default, bank, TransactionSource.BankMessage);

        var spoken = original?.StartsWith(VoicePrefix, StringComparison.Ordinal) == true;
        var source = spoken ? TransactionSource.Voice : TransactionSource.Bot;
        return BotEntryParser.TryParseMessage(spoken ? original![VoicePrefix.Length..] : original, out var entry)
            ? new EntryQuestion(entry.Note, entry.Wallet, null, source)
            : new EntryQuestion(null, WalletChoice.Default, null, source);
    }
}
