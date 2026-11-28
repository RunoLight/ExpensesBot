namespace ExpensesBot.Client.Models;

/// <summary>The first steps and which of them are done; <see cref="Hidden"/> when the user closed the checklist.</summary>
public sealed record OnboardingDto(List<OnboardingStepDto> Steps, bool Hidden);

/// <param name="Step">"entry", "accounts", "plan", "capture" or "capital".</param>
public sealed record OnboardingStepDto(string Step, bool Done);
