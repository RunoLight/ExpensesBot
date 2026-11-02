using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using FluentAssertions;

namespace ExpensesBot.Tests;

public class RateHistoryTests
{
    private static readonly DateOnly Today = new(2026, 11, 2);

    private static IEnumerable<ExchangeRate> Day(DateOnly day, decimal usdInAmd) =>
    [
        new() { Date = day, FromCurrency = "USD", ToCurrency = "AMD", Rate = usdInAmd, FetchedAtUtc = day.ToDateTime(TimeOnly.MinValue) },
        new() { Date = day, FromCurrency = "AMD", ToCurrency = "USD", Rate = 1m / usdInAmd, FetchedAtUtc = day.ToDateTime(TimeOnly.MinValue) },
        new() { Date = day, FromCurrency = "RUB", ToCurrency = "AMD", Rate = 4.8m, FetchedAtUtc = day.ToDateTime(TimeOnly.MinValue) },
        new() { Date = day, FromCurrency = "AMD", ToCurrency = "RUB", Rate = 1m / 4.8m, FetchedAtUtc = day.ToDateTime(TimeOnly.MinValue) },
        new() { Date = day, FromCurrency = "USD", ToCurrency = "RUB", Rate = usdInAmd / 4.8m, FetchedAtUtc = day.ToDateTime(TimeOnly.MinValue) },
        new() { Date = day, FromCurrency = "RUB", ToCurrency = "USD", Rate = 4.8m / usdInAmd, FetchedAtUtc = day.ToDateTime(TimeOnly.MinValue) }
    ];

    private static DateTime At(int year, int month, int day) => new(year, month, day, 12, 0, 0, DateTimeKind.Utc);

    private static RateHistory History() =>
        RateHistory.FromRows([.. Day(new DateOnly(2026, 1, 9), 400m), .. Day(new DateOnly(2026, 10, 30), 380m)], Today);

    [Fact]
    public void UsesTheRateOfTheTransactionsDay()
    {
        var history = History();

        history.Convert(100, "USD", "AMD", At(2026, 1, 9)).Should().Be(40_000);
        history.Convert(100, "USD", "AMD", At(2026, 10, 30)).Should().Be(38_000);
        history.UsedApproximateRates.Should().BeFalse();
    }

    [Fact]
    public void DayWithoutRate_UsesTheLatestEarlierDay()
    {
        var history = History();

        // Sunday 1 November: Friday's rate.
        history.Convert(100, "USD", "AMD", At(2026, 11, 1)).Should().Be(38_000);
        history.UsedApproximateRates.Should().BeFalse();
    }

    [Fact]
    public void RateFarFromTheDay_IsFlaggedApproximate()
    {
        var history = History();

        history.Convert(100, "USD", "AMD", At(2026, 6, 1)).Should().Be(40_000, "January is the latest known rate before June");
        history.UsedApproximateRates.Should().BeTrue();
    }

    [Fact]
    public void DayBeforeAnyRate_UsesTheEarliestAndIsApproximate()
    {
        var history = History();

        history.Convert(100, "USD", "AMD", At(2025, 12, 1)).Should().Be(40_000);
        history.UsedApproximateRates.Should().BeTrue();
    }

    [Fact]
    public void FutureDay_UsesTodaysRate()
    {
        var history = History();

        history.Convert(100, "USD", "AMD", At(2027, 1, 1)).Should().Be(38_000);
        history.UsedApproximateRates.Should().BeFalse();
    }

    [Fact]
    public void WithoutRows_FallsBackAndIsApproximate()
    {
        var history = RateHistory.Empty(Today);

        history.Convert(100, "USD", "AMD", At(2026, 10, 1)).Should().BeGreaterThan(0);
        history.UsedApproximateRates.Should().BeTrue();
    }

    [Fact]
    public void SameCurrency_IsNotConvertedOrFlagged()
    {
        var history = RateHistory.Empty(Today);

        history.Convert(123, "AMD", "AMD", At(2026, 10, 1)).Should().Be(123);
        history.UsedApproximateRates.Should().BeFalse();
    }
}
