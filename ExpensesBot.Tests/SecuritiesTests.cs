using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using FluentAssertions;

namespace ExpensesBot.Tests;

/// <summary>The Moscow Exchange's answers as ISS gives them, and what holding units does to cost and value.</summary>
public class SecuritiesTests
{
    public const string SberBoards = """
        {"boards": {"columns": ["secid", "boardid", "market", "engine", "is_primary", "is_traded", "currencyid"],
          "data": [["SBER", "SMAL", "shares", "stock", 0, 1, "RUB"], ["SBER", "TQBR", "shares", "stock", 1, 1, "RUB"]]}}
        """;

    public const string SberQuote = """
        {"securities": {"columns": ["SECID", "SHORTNAME", "PREVPRICE", "FACEVALUE", "CURRENCYID"],
           "data": [["SBER", "Сбербанк", 305.1, 3, "SUR"]]},
         "marketdata": {"columns": ["SECID", "LAST", "MARKETPRICE", "LCURRENTPRICE"],
           "data": [["SBER", 310.55, 309.9, 310.5]]}}
        """;

    public const string SberDividends = """
        {"dividends": {"columns": ["secid", "isin", "registryclosedate", "value", "currencyid"],
          "data": [["SBER", "RU0009029540", "2025-07-18", 34.84, "RUB"], ["SBER", "RU0009029540", "2026-12-10", 36.5, "RUB"]]}}
        """;

    public const string OfzBoards = """
        {"boards": {"columns": ["secid", "boardid", "market", "engine", "is_primary", "is_traded", "currencyid"],
          "data": [["SU26238RMFS4", "TQOB", "bonds", "stock", 1, 1, "RUB"]]}}
        """;

    public const string OfzQuote = """
        {"securities": {"columns": ["SECID", "SHORTNAME", "PREVPRICE", "FACEVALUE", "FACEUNIT", "ACCRUEDINT", "CURRENCYID"],
           "data": [["SU26238RMFS4", "ОФЗ 26238", 58.1, 1000, "SUR", 12.34, "SUR"]]},
         "marketdata": {"columns": ["SECID", "LAST", "MARKETPRICE", "LCURRENTPRICE"],
           "data": [["SU26238RMFS4", null, 58.4, null]]}}
        """;

    public const string OfzCoupons = """
        {"coupons": {"columns": ["coupondate", "value", "faceunit"],
          "data": [["2026-06-03", 35.4, "SUR"], ["2026-12-02", 35.4, "SUR"]]}}
        """;

    [Fact]
    public void TheBoard_IsThePrimaryOne()
    {
        MoexIss.ParseBoards(SberBoards).Should().Be(new MoexIss.Board("stock", "shares", "TQBR"));
        MoexIss.ParseBoards("""{"boards": {"columns": ["secid"], "data": []}}""").Should().BeNull();
    }

    [Fact]
    public void AShare_IsPricedAtTheLastTrade_InRoubles()
    {
        var quote = MoexIss.ParseQuote(SberQuote, "shares")!;
        quote.Should().Be(new MoexIss.Quote("Сбербанк", 310.55m, "RUB"));
    }

    [Fact]
    public void ABond_IsAPercentOfItsFace_PlusTheAccruedCoupon()
    {
        // No trade yet today: the market price, 58.4% of 1000, plus 12.34 accrued.
        MoexIss.ParseQuote(OfzQuote, "bonds")!.Price.Should().Be(596.34m);
    }

    [Fact]
    public void TheNextPayout_IsTheFirstNotYetPast()
    {
        var today = new DateOnly(2026, 11, 28);
        MoexIss.Next(MoexIss.ParseDividends(SberDividends), today).Should().Be(new MoexIss.Payout(new DateOnly(2026, 12, 10), 36.5m, "RUB"));
        MoexIss.Next(MoexIss.ParseCoupons(OfzCoupons), today)!.Date.Should().Be(new DateOnly(2026, 12, 2));
        MoexIss.Next(MoexIss.ParseDividends(SberDividends), new DateOnly(2027, 1, 1)).Should().BeNull();
    }

    [Theory]
    [InlineData("SBER", true)]
    [InlineData("SU26238RMFS4", true)]
    [InlineData("sber", false)]
    [InlineData("SB ER", false)]
    [InlineData("../x", false)]
    public void Tickers(string ticker, bool valid) => MoexIss.IsTicker(ticker).Should().Be(valid);

    [Fact]
    public void BuyingAndSelling_KeepTheCostOfWhatIsLeft()
    {
        var asset = new Asset { Ticker = "SBER" };

        Holdings.Trade(asset, 100, 30_000_00).Ok.Should().BeTrue();
        Holdings.Trade(asset, 50, 16_500_00).Ok.Should().BeTrue();
        asset.Quantity.Should().Be(150);
        asset.CostMinor.Should().Be(46_500_00);

        var (ok, soldCost) = Holdings.Trade(asset, -30, 10_000_00);
        ok.Should().BeTrue();
        soldCost.Should().Be(9_300_00, "a fifth of the units takes a fifth of the cost");
        asset.CostMinor.Should().Be(37_200_00);

        Holdings.Trade(asset, -500, 1).Ok.Should().BeFalse("more than is held can't be sold");
        Holdings.Trade(asset, -120, 40_000_00).Ok.Should().BeTrue();
        asset.Quantity.Should().Be(0);
        asset.CostMinor.Should().Be(0);
    }

    [Fact]
    public void TheValue_IsUnitsTimesPrice() =>
        Holdings.ValueMinor(150, 310.55m).Should().Be(46_582_50);
}
