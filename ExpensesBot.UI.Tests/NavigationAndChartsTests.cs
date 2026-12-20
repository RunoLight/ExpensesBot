using Bunit;
using ExpensesBot.UI.Components;
using ExpensesBot.UI.Models;
using ExpensesBot.UI.Services;
using FluentAssertions;
using Microsoft.AspNetCore.Components;

namespace ExpensesBot.UI.Tests.Components;

public class BackStackTests : BunitContext
{
    [Fact]
    public async Task Back_ClosesTheNewestSheet_AndNothingWhenAllAreClosed()
    {
        var back = new BackStack();
        var closed = new List<string>();
        var changes = 0;
        back.Changed += () => changes++;

        using var first = back.Push(() => { closed.Add("first"); return Task.CompletedTask; });
        var second = back.Push(() => { closed.Add("second"); return Task.CompletedTask; });

        (await back.GoBackAsync()).Should().BeTrue();
        closed.Should().Equal("second");

        second.Dispose();
        first.Dispose();
        back.CanGoBack.Should().BeFalse();
        (await back.GoBackAsync()).Should().BeFalse();
        changes.Should().Be(4, "two opened, two closed");
    }

    [Fact]
    public async Task ADialog_RegistersWhileOpen_SoTelegramsBackClosesIt()
    {
        var back = new BackStack();
        var closed = false;

        var cut = Render<Modal>(p => p
            .AddCascadingValue(back)
            .Add(x => x.Title, "Help")
            .Add(x => x.OnClose, () => closed = true));

        back.CanGoBack.Should().BeTrue();
        await cut.InvokeAsync(() => back.GoBackAsync());
        closed.Should().BeTrue();

        await DisposeComponentsAsync();
        back.CanGoBack.Should().BeFalse();
    }
}

public class RowActionsTests : BunitContext
{
    /// <summary>Stands in for the component that owns the row.</summary>
    private sealed class Owner : IHandleEvent
    {
        public Task HandleEventAsync(EventCallbackWorkItem item, object? arg) => item.InvokeAsync(arg);
    }

    [Fact]
    public void Actions_AreBehindOneButton_AndTheSheetClosesBeforeTheActionRuns()
    {
        var ran = new List<string>();
        var cut = Render<RowActions>(p => p
            .Add(x => x.Owner, new Owner())
            .Add(x => x.Title, "Cash")
            .Add(x => x.Items, [
                new RowAction("History", "trend", () => ran.Add("history"), Write: false),
                new RowAction("Delete", "trash", () => ran.Add("delete"), Danger: true)]));

        cut.FindAll(".action-list__item").Should().BeEmpty();
        cut.Find(".row-actions").ClassList.Should().NotContain("write-action", "one action only reads: the demo keeps the button");

        cut.Find(".row-actions").Click();
        cut.Find(".modal-card h3").TextContent.Should().Be("Cash");
        cut.Find(".action-list__item--danger").ClassList.Should().Contain("write-action");

        cut.Find("button[title='Delete']").Click();
        ran.Should().Equal("delete");
        cut.FindAll(".modal-card").Should().BeEmpty();
    }

    [Fact]
    public void OnlyChangingActions_HideTheWholeButtonInTheDemo()
    {
        var cut = Render<RowActions>(p => p
            .Add(x => x.Owner, new Owner())
            .Add(x => x.Title, "Rent")
            .Add(x => x.Items, [new RowAction("Edit", "edit", () => { })]));

        cut.Find(".row-actions").ClassList.Should().Contain("write-action");
    }
}

public class TrendChartTests : BunitContext
{
    private static readonly List<(DateOnly, long)> NetWorth =
    [
        (new DateOnly(2026, 6, 1), 27_800_000_00),
        (new DateOnly(2026, 9, 1), 29_100_000_00),
        (new DateOnly(2026, 12, 1), 30_800_000_00)
    ];

    [Fact]
    public void TheScale_HugsTheValues_InsteadOfStartingAtZero()
    {
        var cut = Render<TrendChart>(p => p
            .Add(x => x.Title, "Net worth")
            .Add(x => x.Currency, "AMD")
            .Add(x => x.Values, NetWorth));

        var bottom = long.Parse(cut.Find(".trend-chart__scale--bottom").TextContent.Replace(",", ""));
        bottom.Should().BeInRange(27_000_000, 27_800_000, "a 10% rise must be visible, not flattened against zero");
        cut.Find(".trend-chart__value").TextContent.Should().Contain("Dec 2026").And.Contain("30,800,000.00 AMD");
    }

    [Fact]
    public void TappingTheChart_ShowsThatMonthsValue()
    {
        var cut = Render<TrendChart>(p => p
            .Add(x => x.Title, "Net worth")
            .Add(x => x.Currency, "AMD")
            .Add(x => x.Values, NetWorth));

        cut.FindAll(".daily-bars__hit")[0].Click();

        cut.Find(".trend-chart__value").TextContent.Should().Contain("Jun 2026").And.Contain("27,800,000.00 AMD");
    }
}

public class HistoryByDayTests : BunitContext
{
    [Fact]
    public void TheHistory_ReadsAsDays_WithWhatEachAddedUpTo()
    {
        var today = DateTime.Today.AddHours(12).ToUniversalTime();
        var cut = Render<TransactionList>(p => p
            .Add(x => x.Transactions, [
                new TransactionDto(1, 500_00, "AMD", null, "Cafe", today, today, null, TransactionType.Expense),
                new TransactionDto(2, 2_000_00, "AMD", null, "Salary", today.AddMinutes(-5), today, null, TransactionType.Income),
                new TransactionDto(3, 300_00, "AMD", null, "Taxi", today.AddDays(-1), today, null, TransactionType.Expense)])
            .Add(x => x.SelectedCurrency, "AMD"));

        var days = cut.FindAll(".history__day");
        days.Should().HaveCount(2);
        days[0].TextContent.Should().Contain("Today").And.Contain("+1,500.00 AMD");
        days[1].TextContent.Should().Contain("Yesterday").And.Contain("−300.00 AMD");
        cut.Find(".transaction-row__date").TextContent.Should().MatchRegex(@"^\d\d:\d\d$", "the day is in the heading");
    }

    [Fact]
    public void SortedByAmount_TheHistoryIsOneList()
    {
        var now = DateTime.UtcNow;
        var cut = Render<TransactionList>(p => p
            .Add(x => x.Transactions, [new TransactionDto(1, 500_00, "AMD", null, "Cafe", now, now, null, TransactionType.Expense)])
            .Add(x => x.Filter, new HistoryFilter(Sort: "amount-desc")));

        cut.FindAll(".history__day").Should().BeEmpty();
    }
}

public class CategoryColourTests : BunitContext
{
    private static readonly List<CategoryDto> Categories =
    [
        new(10, "Home", "🏠", false),
        new(11, "Food", "🛒", false),
        new(20, "Home", "🏠", false, WalletId: 3)
    ];

    [Fact]
    public void ACategory_HasOneColour_InTheBarsAndInThePie()
    {
        var food = Categories.ColorFor(11);
        var cut = Render<CategoryBreakdown>(p => p
            .Add(x => x.Categories, Categories)
            .Add(x => x.CategoryRows, [new CategoryTotalDto("Food", 11, "AMD", 300_00, 2), new CategoryTotalDto("Home", 10, "AMD", 900_00, 1)]));

        cut.FindAll(".bar-row__fill")[1].GetAttribute("style").Should().Contain(food);
        cut.FindAll(".pie-chart__swatch")[1].GetAttribute("style").Should().Contain(food);
        food.Should().NotBe(Categories.ColorFor(10));
    }

    [Fact]
    public void OwnAndWalletCategoriesOfOneName_AreOneRow()
    {
        var cut = Render<CategoryBreakdown>(p => p
            .Add(x => x.Categories, Categories)
            .Add(x => x.CategoryRows, [new CategoryTotalDto("Home", 10, "AMD", 900_00, 1), new CategoryTotalDto("Home", 20, "AMD", 100_00, 1)]));

        cut.FindAll(".bar-row").Should().ContainSingle().Which.TextContent.Should().Contain("1,000.00 AMD");
    }

    [Fact]
    public void Colours_GoByPlaceInTheirBook_SoTheFirstCategoryOfEachBookMatches()
    {
        Categories.ColorFor(20).Should().Be(Categories.ColorFor(10));
        Categories.ColorFor(null).Should().Be(CategoryListExtensions.NoCategoryColor);
    }
}
