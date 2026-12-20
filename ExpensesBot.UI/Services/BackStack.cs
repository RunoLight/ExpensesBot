namespace ExpensesBot.UI.Services;

/// <summary>
/// What "back" closes, newest first: open sheets and dialogs register themselves while they are shown.
/// Inside Telegram the native Back button follows it; elsewhere every sheet keeps its own close button.
/// </summary>
public sealed class BackStack
{
    private readonly List<Entry> entries = [];

    /// <summary>Raised when something opens or closes.</summary>
    public event Action? Changed;

    /// <summary>Whether something is open that back would close.</summary>
    public bool CanGoBack => entries.Count > 0;

    /// <summary>Registers a sheet; disposing the result takes it off again.</summary>
    public IDisposable Push(Func<Task> close)
    {
        var entry = new Entry(this, close);
        entries.Add(entry);
        Changed?.Invoke();
        return entry;
    }

    /// <summary>Closes the newest sheet. False when nothing was open.</summary>
    public async Task<bool> GoBackAsync()
    {
        if (entries.Count == 0)
            return false;

        await entries[^1].Close();
        return true;
    }

    private void Remove(Entry entry)
    {
        if (entries.Remove(entry))
            Changed?.Invoke();
    }

    private sealed class Entry(BackStack owner, Func<Task> close) : IDisposable
    {
        public Func<Task> Close { get; } = close;

        public void Dispose() => owner.Remove(this);
    }
}
