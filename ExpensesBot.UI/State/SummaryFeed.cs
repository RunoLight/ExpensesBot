using ExpensesBot.UI.Models;
using ExpensesBot.UI.Services;

namespace ExpensesBot.UI.State;

/// <summary>
/// The totals of a period. Answers for a period the user has already
/// switched away from are dropped, so quick taps never show stale totals.
/// </summary>
public sealed class SummaryFeed(ExpensesApiClient api, HomeState state)
{
    private int request;

    public UserSummaryDto Data { get; private set; } = UserSummaryDto.Empty("AMD");
    public string Mode { get; private set; } = "month";
    public DateTime Month { get; private set; } = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    public bool Loading { get; private set; }

    /// <summary>What the summary covers, as a caption for the charts on the Reports tab.</summary>
    public string PeriodLabel => Mode switch
    {
        "month" => state.T.MonthTitle(Month),
        "30days" => state.T.Last30Days,
        _ => state.T.AllTime
    };

    public async Task FetchAsync()
    {
        var version = ++request;
        try
        {
            var result = await api.GetSummaryAsync(Mode, state.Currency, Month, state.ViewWalletId);
            if (version == request)
                Data = result;
        }
        finally
        {
            if (version == request)
                Loading = false;
        }
    }

    /// <summary>The totals again; a failure goes to the banner and leaves the shown ones.</summary>
    public async Task ReloadAsync()
    {
        var version = request + 1;
        Loading = true;
        state.NotifyChanged();

        try
        {
            await FetchAsync();
            state.NotifyChanged();
        }
        catch (Exception ex)
        {
            if (version == request)
                state.ShowError(state.T.WithReason(state.T.ErrorRefreshSummary, ex));
        }
    }

    public Task ChangeMonthAsync(DateTime month)
    {
        Month = month;
        return ReloadAsync();
    }

    public Task ChangeModeAsync(string mode)
    {
        if (mode == Mode)
            return Task.CompletedTask;

        Mode = mode;
        return ReloadAsync();
    }
}
