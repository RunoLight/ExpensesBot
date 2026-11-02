namespace ExpensesBot.Api.Contracts.Feedback;

/// <param name="Kind">"idea", "problem" or "other"; anything else counts as an idea.</param>
/// <param name="AppVersion">The Mini App build it was sent from, to reproduce problems.</param>
public sealed record SendFeedbackRequest(string? Kind, string? Text, string? AppVersion = null);
