namespace ExpensesBot.UI.Models;

/// <summary>One action in a row's "⋯" sheet.</summary>
/// <param name="Icon">An <c>Icon</c> name.</param>
/// <param name="Write">Changes something: hidden in the read-only demo.</param>
/// <param name="Danger">Deletes something: drawn in red.</param>
public sealed record RowAction(string Label, string Icon, Func<Task> Run, bool Write = true, bool Danger = false)
{
    // Same parameter names as the primary constructor, so "Danger: true" reads the same for both.
    public RowAction(string Label, string Icon, Action Run, bool Write = true, bool Danger = false)
        : this(Label, Icon, () => { Run(); return Task.CompletedTask; }, Write, Danger)
    {
    }
}
