using System.Globalization;
using ExpensesBot.UI.Models;

namespace ExpensesBot.UI.Services;

/// <summary>
/// Bank notifications on their way to the API. A notification is saved first and sent second, so one
/// that arrives in a tunnel goes out when the phone is back online (the app calls
/// <see cref="SendPendingAsync"/> on start, on resume and with every new notification). The last
/// answers are kept for the phone panel. Lives in the UI library so its rules are tested without a phone.
/// </summary>
public sealed class CaptureQueue(Func<ExpensesApiClient> api, ICaptureStore store, Func<bool> signedIn, TimeProvider clock)
{
    public const int MaxPending = 100;
    public const int MaxRecent = 20;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private CaptureState? _state;

    public event Action? Changed;

    private CaptureState State => _state ??= store.Load();

    /// <summary>Waiting ones first ("queued"), then what the server answered, newest first.</summary>
    public IReadOnlyList<CapturedNotification> Recent
    {
        get
        {
            lock (State)
            {
                return State.Pending.AsEnumerable().Reverse()
                    .Select(p => new CapturedNotification(p.AtUtc.ToLocalTime(), p.App, p.Text, "queued", null))
                    .Concat(State.Recent)
                    .ToList();
            }
        }
    }

    public async Task EnqueueAsync(string app, string text)
    {
        lock (State)
        {
            State.Pending.Add(new PendingCapture(clock.GetUtcNow().UtcDateTime, app, text));
            if (State.Pending.Count > MaxPending)
                State.Pending.RemoveAt(0);
            store.Save(State);
        }

        Changed?.Invoke();
        await SendPendingAsync();
    }

    /// <summary>Records an answer that didn't go through the queue (a shared receipt).</summary>
    public void Remember(string app, string text, CaptureDto answer)
    {
        lock (State)
        {
            AddRecent(new CapturedNotification(clock.GetUtcNow().UtcDateTime.ToLocalTime(), app, text, answer.Status, Summary(answer)));
            store.Save(State);
        }

        Changed?.Invoke();
    }

    /// <summary>Sends what waits, oldest first; stops at the first network failure and keeps the rest.</summary>
    public async Task SendPendingAsync()
    {
        if (!signedIn() || !await _gate.WaitAsync(0))
            return;

        try
        {
            while (true)
            {
                PendingCapture next;
                lock (State)
                {
                    if (State.Pending.Count == 0)
                        return;
                    next = State.Pending[0];
                }

                CapturedNotification? answered;
                try
                {
                    var answer = await api().CaptureBankMessageAsync(next.Text);
                    answered = new CapturedNotification(next.AtUtc.ToLocalTime(), next.App, next.Text, answer.Status, Summary(answer));
                }
                catch (ApiException ex) when (ex.StatusCode is 401 or 429 or >= 500)
                {
                    return; // signed out, or the server is busy: try later
                }
                catch (ApiException ex)
                {
                    answered = new CapturedNotification(next.AtUtc.ToLocalTime(), next.App, next.Text, "error", ex.Message);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    return; // offline: it waits
                }

                lock (State)
                {
                    State.Pending.Remove(next);
                    AddRecent(answered);
                    store.Save(State);
                }

                Changed?.Invoke();
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>"5,000 AMD · SAS Supermarket".</summary>
    public static string? Summary(CaptureDto answer) =>
        answer.Transaction is { } t
            ? $"{(t.AmountMinor / 100m).ToString("#,0.##", CultureInfo.InvariantCulture)} {t.Currency}" + (string.IsNullOrWhiteSpace(t.Note) ? "" : $" · {t.Note}")
            : null;

    private void AddRecent(CapturedNotification item)
    {
        State.Recent.Insert(0, item);
        if (State.Recent.Count > MaxRecent)
            State.Recent.RemoveRange(MaxRecent, State.Recent.Count - MaxRecent);
    }
}

public sealed record PendingCapture(DateTime AtUtc, string App, string Text);

/// <summary>What the queue keeps between runs of the app.</summary>
public sealed class CaptureState
{
    public List<PendingCapture> Pending { get; set; } = [];
    public List<CapturedNotification> Recent { get; set; } = [];
}

/// <summary>Where <see cref="CaptureState"/> is kept: a file in the app's data on the phone, memory in tests.</summary>
public interface ICaptureStore
{
    CaptureState Load();
    void Save(CaptureState state);
}
