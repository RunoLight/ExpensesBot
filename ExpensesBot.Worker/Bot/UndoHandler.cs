namespace ExpensesBot.Worker.Bot;

/// <summary>/undo shows the latest entry and asks before deleting it; ↩️ under a recorded entry deletes that one.</summary>
public sealed class UndoHandler : IBotCommands, IBotButtons
{
    private const string Keep = "keep";

    public IReadOnlyCollection<string> Commands { get; } = ["/undo"];

    public async Task<bool> HandleAsync(BotContext context, BotCommand command, CancellationToken ct)
    {
        await OfferAsync(context, ct);
        return true;
    }

    public async Task<bool> TryPressAsync(BotContext context, string data, CancellationToken ct)
    {
        if (data == Keep)
        {
            await context.ShowAsync(context.Text.Kept, ct);
            return true;
        }

        if (!BotUndo.TryParseCallback(data, out var transactionId))
            return false;

        var deleted = await BotUndo.DeleteAsync(context.Db, context.Sender.Id, transactionId, ct);
        await context.ShowAsync(deleted is not null ? context.Text.Undone(deleted.Describe(context.Text)) : context.Text.AlreadyDeleted, ct);
        return true;
    }

    public async Task OfferAsync(BotContext context, CancellationToken ct)
    {
        var t = context.Text;
        if (await BotUndo.FindLastAsync(context.Db, context.Sender.Id, ct) is not { } last)
        {
            await context.SendAsync(t.NothingToUndo, ct);
            return;
        }

        await context.SendAsync(t.ConfirmUndo(last.Describe(t)), ct, Keyboard.Row(
            Button.Press(t.DeleteButton, BotUndo.BuildCallback(last.Id)),
            Button.Press(t.KeepButton, Keep)));
    }
}
