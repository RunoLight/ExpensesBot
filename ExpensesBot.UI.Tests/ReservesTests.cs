using Bunit;
using ExpensesBot.UI.Components;
using ExpensesBot.UI.Models;
using FluentAssertions;

namespace ExpensesBot.UI.Tests.Components;

public class ReservesTests : BunitContext
{
    private static readonly List<AccountDto> Accounts =
    [
        new(1, "Card", "card", "AMD", 0, 500_000_00, 500_000_00, false, null),
        new(2, "Savings", "deposit", "AMD", 0, 30_000_00, 30_000_00, false, null)
    ];

    private static ReserveDto Insurance(string status = "on-track", long saved = 30_000_00, int daysLeft = 200) =>
        new(5, "Car insurance", "payment", 120_000_00, "AMD", 12, new DateOnly(2027, 5, 28), saved,
            10_000_00, 15_000_00, 6, daysLeft, status, 9, "Car insurance", "🛡️", 2, "Savings", null, 15_000_00);

    private static ReserveDto Laptop() =>
        new(6, "Laptop", "replacement", 720_000_00, "AMD", 36, new DateOnly(2029, 11, 1), 0,
            20_000_00, 20_000_00, 36, 1088, "on-track", null, null, null, null, null, null, 20_000_00);

    private IRenderedComponent<Reserves> RenderReserves(List<ReserveDto> items, Func<ReserveSetAside, Task<bool>>? onSetAside = null,
        Func<ReservePayment, Task<bool>>? onPay = null) =>
        Render<Reserves>(p => p
            .Add(x => x.Items, items)
            .Add(x => x.Accounts, Accounts)
            .Add(x => x.DisplayCurrency, "AMD")
            .Add(x => x.OnSetAside, onSetAside ?? (_ => Task.FromResult(true)))
            .Add(x => x.OnPay, onPay ?? (_ => Task.FromResult(true))));

    [Fact]
    public void ShowsWhatToPutAsideThisMonth_InTotalAndPerReserve()
    {
        var cut = RenderReserves([Insurance(), Laptop()]);

        cut.Find(".reserves__total strong").TextContent.Should().Be($"{Money.Format(35_000_00)} AMD");
        cut.FindAll(".card").Should().HaveCount(2);
        cut.Markup.Should().Contain("every 12 mo").And.Contain("lasts 36 mo").And.Contain("Kept in: Savings");
        cut.Find(".reserves__status").TextContent.Should().Be("on track");
    }

    [Fact]
    public void PuttingAside_CanTransferFromAnotherAccount_IntoTheSavingsOne()
    {
        ReserveSetAside? sent = null;
        var cut = RenderReserves([Insurance()], onSetAside: s =>
        {
            sent = s;
            return Task.FromResult(true);
        });

        cut.FindAll(".reserves__from option").Select(o => o.TextContent).Should().Equal("just mark", "from Card");
        cut.Find(".card__contribute input").Change("150");
        cut.Find(".reserves__from").Change("1");
        cut.Find("button:contains('Put aside')").Click();

        sent.Should().Be(new ReserveSetAside(5, 150_00, 1));
    }

    [Fact]
    public void Paid_IsConfirmed_WithThePlannedAmountWhenNoneIsTyped()
    {
        var confirm = JSInterop.Setup<bool>("telegramApp.confirm", _ => true);
        confirm.SetResult(true);
        ReservePayment? paid = null;
        var cut = RenderReserves([Insurance("due", daysLeft: 12)], onPay: p =>
        {
            paid = p;
            return Task.FromResult(true);
        });

        cut.Find(".reserves__status--due").TextContent.Should().Be("due in 12 days");
        cut.Find("button:contains('Paid')").Click();

        confirm.Invocations.Should().ContainSingle().Which.Arguments[0].Should().BeOfType<string>()
            .Which.Should().Contain($"{Money.Format(120_000_00)} AMD");
        paid.Should().Be(new ReservePayment(5, 120_000_00));
    }

    [Fact]
    public void Form_ShowsTheMonthlyShare_AndSwitchesWordingForAReplacement()
    {
        ReserveForm? created = null;
        var cut = Render<Reserves>(p => p
            .Add(x => x.Items, new List<ReserveDto>())
            .Add(x => x.OnCreate, f =>
            {
                created = f;
                return Task.FromResult(true);
            }));

        cut.Markup.Should().Contain("Insurance once a year");
        cut.Find("button[title='New reserve']").Click();
        cut.Find("button:contains('Replacement')").Click();
        cut.Find("label[for='reserve-interval']").TextContent.Should().Be("Lasts, months");
        cut.Find("#reserve-name").Change("Laptop");
        cut.Find("#reserve-amount").Change("720000");
        cut.Find("#reserve-interval").Change("36");
        cut.Markup.Should().Contain($"That's {Money.Format(20_000_00)} AMD a month.");
        cut.Find("form").Submit();

        created.Should().NotBeNull();
        (created!.Kind, created.Amount, created.IntervalMonths).Should().Be(("replacement", 720000d, 36));
    }
}
