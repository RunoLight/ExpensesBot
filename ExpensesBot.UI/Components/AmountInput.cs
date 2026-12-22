using Microsoft.AspNetCore.Components.Forms;

namespace ExpensesBot.UI.Components;

/// <summary>
/// An amount field. An empty amount shows as an empty field with a "0" hint, not a "0" the person
/// has to delete before typing; phones open the number keyboard with a decimal point.
/// </summary>
public sealed class AmountInput : InputNumber<double>
{
    protected override void OnParametersSet()
    {
        var attributes = new Dictionary<string, object>(AdditionalAttributes ?? new Dictionary<string, object>());
        attributes.TryAdd("inputmode", "decimal");
        attributes.TryAdd("placeholder", "0");
        AdditionalAttributes = attributes;
        base.OnParametersSet();
    }

    protected override string? FormatValueAsString(double value) =>
        value == 0 ? null : base.FormatValueAsString(value);
}
