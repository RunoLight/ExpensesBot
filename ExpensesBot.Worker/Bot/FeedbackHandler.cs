using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Worker.Bot;

/// <summary>/idea and the developer's answers to it.</summary>
public sealed class FeedbackHandler(IConfiguration configuration) : IBotCommands
{
    public IReadOnlyCollection<string> Commands { get; } = ["/idea"];

    public async Task<bool> HandleAsync(BotContext context, BotCommand command, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(command.Argument))
        {
            // Telegram opens a reply to the prompt; the reply arrives as the idea.
            await context.SendAsync(context.Text.IdeaPrompt, ct, new ReplyPrompt(context.Text.IdeaPlaceholder));
        }
        else
        {
            await SubmitAsync(context, command.Argument, ct);
        }

        return true;
    }

    /// <summary>Replies that mean something whatever they say, so they are looked at before commands and entries.</summary>
    public async Task<bool> TryReadReplyAsync(BotContext context, CancellationToken ct)
    {
        var repliedTo = context.Message.ReplyToMessage?.Text;

        // The developer answering forwarded feedback: a reply to "💡 Idea #42 …" in the admin chat.
        if (context.ChatId == FeedbackForwarder.ReadAdminChatId(configuration) &&
            FeedbackForwarder.ReadFeedbackId(repliedTo) is { } feedbackId)
        {
            await AnswerAsync(context, feedbackId, context.Message.Text!, ct);
            return true;
        }

        // A reply to "/idea"'s prompt is the idea itself.
        if (BotText.IsIdeaPrompt(repliedTo))
        {
            await SubmitAsync(context, context.Message.Text!, ct);
            return true;
        }

        return false;
    }

    /// <summary>Saves an idea or problem from the chat; the Worker forwards it to the developer.</summary>
    private static async Task SubmitAsync(BotContext context, string text, CancellationToken ct)
    {
        var user = await context.GetUserAsync(ct);
        var status = await FeedbackInbox.SubmitAsync(context.Db, user.Id, FeedbackKind.Idea, text, "bot", null, context.Now, ct);

        await context.SendAsync(status switch
        {
            FeedbackStatus.Saved => context.Text.FeedbackThanks,
            FeedbackStatus.TooLong => context.Text.FeedbackTooLong(Feedback.MaxTextLength),
            FeedbackStatus.TooMany => context.Text.FeedbackTooMany,
            _ => context.Text.IdeaPrompt
        }, ct);
    }

    /// <summary>Sends the developer's answer to the feedback's author, in their language, through the outbox.</summary>
    private static async Task AnswerAsync(BotContext context, long feedbackId, string answer, CancellationToken ct)
    {
        var feedback = await context.Db.Feedback
            .AsNoTracking()
            .Where(f => f.Id == feedbackId)
            .Select(f => new { f.UserId, f.Text, Language = f.User != null ? f.User.Language : null })
            .FirstOrDefaultAsync(ct);

        if (feedback?.UserId is not { } authorId)
        {
            await context.SendAsync(context.Text.FeedbackAnswerNoAuthor(feedbackId), ct);
            return;
        }

        var reply = MessageText.For(feedback.Language).FeedbackReply(feedback.Text, answer.Trim());
        context.Db.OutboxMessages.Add(OutboxMessage.Create(authorId, OutboxKind.FeedbackReply, reply, context.Now));
        await context.Db.SaveChangesAsync(ct);

        await context.SendAsync(context.Text.FeedbackAnswerSent(feedbackId), ct);
    }
}
