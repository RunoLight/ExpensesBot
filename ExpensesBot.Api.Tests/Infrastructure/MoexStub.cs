using System.Net;

namespace ExpensesBot.Api.Tests.Infrastructure;

/// <summary>
/// The Moscow Exchange as the tests see it: SBER at 300 roubles with a dividend coming, and
/// nothing else. Requests are answered by what their URL asks for.
/// </summary>
public sealed class MoexStub : HttpMessageHandler
{
    public static decimal SberPrice { get; set; } = 300m;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var url = request.RequestUri!.ToString();
        var json =
            url.Contains("/iss/securities/SBER.json") ? """
                {"boards": {"columns": ["secid", "boardid", "market", "engine", "is_primary", "is_traded", "currencyid"],
                  "data": [["SBER", "TQBR", "shares", "stock", 1, 1, "RUB"]]}}
                """ :
            url.Contains("/boards/TQBR/securities/SBER.json") ? $$$"""
                {"securities": {"columns": ["SECID", "SHORTNAME", "PREVPRICE", "CURRENCYID"], "data": [["SBER", "Сбербанк", 290, "SUR"]]},
                 "marketdata": {"columns": ["SECID", "LAST"], "data": [["SBER", {{{SberPrice.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}]]}}
                """ :
            url.Contains("/securities/SBER/dividends.json") ? """
                {"dividends": {"columns": ["secid", "isin", "registryclosedate", "value", "currencyid"],
                  "data": [["SBER", "RU0009029540", "2099-07-18", 35, "RUB"]]}}
                """ :
            url.Contains("/securities/") && url.Contains(".json?iss.meta=off&iss.only=boards") ? """
                {"boards": {"columns": ["secid", "boardid", "market", "engine", "is_primary", "is_traded", "currencyid"], "data": []}}
                """ :
            null;

        return Task.FromResult(json is null
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
    }
}
