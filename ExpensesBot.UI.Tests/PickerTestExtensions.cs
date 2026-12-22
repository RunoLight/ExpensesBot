using Bunit;
using Microsoft.AspNetCore.Components;

namespace ExpensesBot.UI.Tests;

/// <summary>Picks an option of a Picker the way a person does: open the field, tap the option.</summary>
public static class PickerTestExtensions
{
    public static void Pick<T>(this IRenderedComponent<T> cut, string picker, string value) where T : IComponent
    {
        cut.Find(picker).Click();
        cut.Find($"button.picker__option[data-value='{value}']").Click();
    }

    public static void Pick<T>(this IRenderedComponent<T> cut, int index, string picker, string value) where T : IComponent
    {
        cut.FindAll(picker)[index].Click();
        cut.Find($"button.picker__option[data-value='{value}']").Click();
    }

    /// <summary>The labels a Picker offers, read by opening it.</summary>
    public static List<string> PickerLabels<T>(this IRenderedComponent<T> cut, string picker) where T : IComponent
    {
        cut.Find(picker).Click();
        return cut.FindAll("button.picker__option").Select(o => o.TextContent.Trim()).ToList();
    }
}
