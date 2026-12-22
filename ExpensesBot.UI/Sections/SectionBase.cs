using ExpensesBot.UI.Localization;
using ExpensesBot.UI.Services;
using ExpensesBot.UI.State;
using Microsoft.AspNetCore.Components;

namespace ExpensesBot.UI.Sections;

/// <summary>
/// A screen of the app: draws panels from the shared <see cref="HomeState"/> and turns what the user does
/// in them into API calls. The panels themselves (in Components) know neither.
/// </summary>
public abstract class SectionBase : ComponentBase
{
    [CascadingParameter] public UiText T { get; set; } = UiText.En;
    [CascadingParameter] public HomeState State { get; set; } = null!;

    [Inject] protected ExpensesApiClient Api { get; set; } = null!;
}
