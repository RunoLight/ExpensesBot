using ExpensesBot.UI.Models;
using ExpensesBot.UI.Services;

namespace ExpensesBot.UI.State;

/// <summary>The history: the pages loaded so far under a filter. An answer for a filter already changed is dropped.</summary>
public sealed class HistoryFeed(ExpensesApiClient api, HomeState state)
{
    private int request;

    public List<TransactionDto> Items { get; private set; } = [];
    public HistoryFilter Filter { get; private set; } = new();
    public bool HasMore { get; private set; }
    public bool LoadingMore { get; private set; }

    /// <summary>The first page.</summary>
    public async Task FetchAsync()
    {
        var version = ++request;
        var page = await api.GetTransactionsAsync(Filter, currency: state.Currency, walletId: state.ViewWalletId);
        if (version != request)
            return;

        Items = page;
        HasMore = page.Count == HistoryFilter.PageSize;
    }

    /// <summary>The first page again; a failure goes to the banner and leaves the shown entries.</summary>
    public async Task ReloadAsync()
    {
        var version = request + 1;
        try
        {
            await FetchAsync();
            state.NotifyChanged();
        }
        catch (Exception ex)
        {
            if (version == request)
                state.ShowError(state.T.WithReason(state.T.ErrorRefresh, ex));
        }
    }

    public Task ChangeFilterAsync(HistoryFilter filter)
    {
        Filter = filter;
        return ReloadAsync();
    }

    public async Task LoadMoreAsync()
    {
        var version = request;
        LoadingMore = true;

        try
        {
            var page = await api.GetTransactionsAsync(Filter, offset: Items.Count, currency: state.Currency, walletId: state.ViewWalletId);
            if (version != request)
                return;

            // A transaction added meanwhile shifts the pages: skip what is already shown.
            Items = [.. Items, .. page.Where(t => Items.All(shown => shown.Id != t.Id))];
            HasMore = page.Count == HistoryFilter.PageSize;
        }
        catch (Exception ex)
        {
            state.ShowError(state.T.WithReason(state.T.ErrorRefresh, ex));
        }
        finally
        {
            LoadingMore = false;
            state.NotifyChanged();
        }
    }
}
