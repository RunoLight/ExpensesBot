using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using FluentAssertions;
using Newtonsoft.Json.Linq;

namespace ExpensesBot.Worker.Tests;

public class RecurrenceScheduleTests
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    [Fact]
    public void Monthly_KeepsTheDay_EvenAfterAShortMonth()
    {
        var start = D(2026, 1, 31);

        PaymentSchedule.Occurrence(RecurrencePattern.Monthly, start, 1).Should().Be(D(2026, 2, 28));
        PaymentSchedule.Occurrence(RecurrencePattern.Monthly, start, 2).Should().Be(D(2026, 3, 31));
        PaymentSchedule.After(RecurrencePattern.Monthly, start, D(2026, 2, 28)).Should().Be(D(2026, 3, 31));
    }

    [Theory]
    [InlineData(RecurrencePattern.Daily, "2026-10-17")]
    [InlineData(RecurrencePattern.Weekly, "2026-10-23")]
    [InlineData(RecurrencePattern.Monthly, "2026-11-16")]
    [InlineData(RecurrencePattern.Yearly, "2027-10-16")]
    public void After_MovesOnePeriod(RecurrencePattern pattern, string expected) =>
        PaymentSchedule.After(pattern, D(2026, 10, 16), D(2026, 10, 16)).Should().Be(DateOnly.Parse(expected));

    [Fact]
    public void FirstOnOrAfter_SkipsDatesInThePast()
    {
        PaymentSchedule.FirstOnOrAfter(RecurrencePattern.Monthly, D(2026, 1, 15), D(2026, 11, 28)).Should().Be(D(2026, 12, 15));
        PaymentSchedule.FirstOnOrAfter(RecurrencePattern.Monthly, D(2026, 1, 15), D(2026, 11, 15)).Should().Be(D(2026, 11, 15));
    }

    [Fact]
    public void ThirtyPayments_EndTwentyNineMonthsAfterTheFirst()
    {
        var start = D(2026, 12, 15);

        PaymentSchedule.LastDate(RecurrencePattern.Monthly, start, 30, null).Should().Be(D(2029, 5, 15));
        PaymentSchedule.Remaining(RecurrencePattern.Monthly, start, start, 30, null).Should().Be(30);
        PaymentSchedule.Remaining(RecurrencePattern.Monthly, start, D(2029, 5, 15), 30, null).Should().Be(1);
        PaymentSchedule.Remaining(RecurrencePattern.Monthly, start, start, null, null).Should().BeNull();
    }

    [Fact]
    public void Quarterly_SkipsTwoMonthsBetweenPayments()
    {
        var start = D(2026, 1, 31);

        PaymentSchedule.Occurrence(RecurrencePattern.Monthly, start, 1, 3).Should().Be(D(2026, 4, 30));
        PaymentSchedule.After(RecurrencePattern.Monthly, start, D(2026, 4, 30), 3).Should().Be(D(2026, 7, 31));
        PaymentSchedule.FirstOnOrAfter(RecurrencePattern.Monthly, start, D(2026, 5, 1), 3).Should().Be(D(2026, 7, 31));
        PaymentSchedule.LastDate(RecurrencePattern.Monthly, start, 4, null, 3).Should().Be(D(2026, 10, 31));
        PaymentSchedule.Remaining(RecurrencePattern.Monthly, start, D(2026, 7, 31), 4, null, 3).Should().Be(2);
    }

    [Fact]
    public void EndDate_EndsOnTheLastPaymentBeforeIt() =>
        PaymentSchedule.LastDate(RecurrencePattern.Monthly, D(2026, 1, 20), null, D(2026, 6, 10)).Should().Be(D(2026, 5, 20));

    [Fact]
    public void Dates_ListsPaymentsInARangeUpToTheEnd()
    {
        var rule = new RecurringTransaction
        {
            Pattern = RecurrencePattern.Monthly,
            StartDate = D(2026, 1, 10),
            NextRunDate = D(2026, 12, 10),
            MaxOccurrences = 13,
            IsActive = true
        };

        PaymentSchedule.Dates(rule, D(2026, 12, 1), D(2027, 6, 1)).Should().Equal(D(2026, 12, 10), D(2027, 1, 10));
    }

    [Fact]
    public void AutoNote_DependsOnTransactionTypeAndLanguage()
    {
        MessageText.En.AutoNote(null, TransactionType.Income).Should().Be("Auto income");
        MessageText.En.AutoNote("Rent", TransactionType.Expense).Should().Be("Rent (auto)");

        MessageText.Ru.AutoNote(null, TransactionType.Income).Should().Be("Авто-доход");
        MessageText.Ru.AutoNote("Аренда", TransactionType.Expense).Should().Be("Аренда (авто)");
    }
}

public class ExchangeRateParsingTests
{
    [Fact]
    public void ParseDate_KeepsThePublishedDay()
    {
        var json = ExchangeRateService.ParseJson("""{ "Date": "2025-01-11T00:30:00+03:00", "PreviousDate": "2025-01-10T11:30:00+03:00" }""");

        ExchangeRateService.ParseDate(json, "Date").Should().Be(new DateOnly(2025, 1, 11), "the Moscow date, not the UTC one");
        ExchangeRateService.ParseDate(json, "PreviousDate").Should().Be(new DateOnly(2025, 1, 10));
        ExchangeRateService.ParseDate(json, "Missing").Should().BeNull();
    }

    [Fact]
    public void ArchiveUrl_HasZeroPaddedDate()
    {
        ExchangeRateService.ArchiveUrl(new DateOnly(2025, 1, 9))
            .Should().Be("https://www.cbr-xml-daily.ru/archive/2025/01/09/daily_json.js");
    }

    [Fact]
    public void MissingDays_SkipsCoveredWeekendsKnownGapsAndFutureDays()
    {
        var today = new DateOnly(2026, 11, 2);
        var stored = new HashSet<DateOnly> { new(2026, 10, 30), new(2026, 10, 1) };
        var notInArchive = new HashSet<DateOnly> { new(2026, 9, 6) };
        var days = new[]
        {
            new DateOnly(2026, 11, 1),  // Sunday: Friday 30 Oct is within the window
            new DateOnly(2026, 11, 2),  // Monday: also covered by Friday
            new DateOnly(2026, 10, 20), // nothing near: needed
            new DateOnly(2026, 10, 20), // duplicates are requested once
            new DateOnly(2026, 9, 6),   // archive has nothing for it
            new DateOnly(2026, 10, 5),  // 4 days after 1 Oct: outside the window
            new DateOnly(2026, 12, 1)   // future
        };

        ExchangeRateService.MissingDays(days, stored, notInArchive, today)
            .Should().Equal(new DateOnly(2026, 10, 20), new DateOnly(2026, 10, 5));
    }

    // Shape of https://www.cbr-xml-daily.ru/daily_json.js (trimmed).
    private const string CbrSample = """
        {
          "Date": "2026-10-16T11:30:00+03:00",
          "Valute": {
            "USD": { "CharCode": "USD", "Nominal": 1, "Value": 81.5 },
            "AMD": { "CharCode": "AMD", "Nominal": 100, "Value": 21.0 }
          }
        }
        """;

    [Fact]
    public void ParseRubPerUnit_AppliesNominal()
    {
        var rubPerUnit = ExchangeRateService.ParseRubPerUnit(JObject.Parse(CbrSample));

        rubPerUnit.Should().NotBeNull();
        rubPerUnit!["RUB"].Should().Be(1m);
        rubPerUnit["USD"].Should().Be(81.5m);
        rubPerUnit["AMD"].Should().Be(0.21m);
    }

    [Fact]
    public void CrossRates_AreDerivedFromRoubleValues()
    {
        var rubPerUnit = ExchangeRateService.ParseRubPerUnit(JObject.Parse(CbrSample))!;

        var usdToAmd = rubPerUnit["USD"] / rubPerUnit["AMD"];
        var rubToAmd = rubPerUnit["RUB"] / rubPerUnit["AMD"];

        decimal.Round(usdToAmd, 2).Should().Be(388.10m);
        decimal.Round(rubToAmd, 4).Should().Be(4.7619m);
    }

    [Fact]
    public void ParseRubPerUnit_MissingCurrency_ReturnsNull()
    {
        var json = JObject.Parse("""{ "Valute": { "USD": { "Nominal": 1, "Value": 81.5 } } }""");

        ExchangeRateService.ParseRubPerUnit(json).Should().BeNull();
    }
}

public class TelegramBotHandlerParsingTests
{
    [Theory]
    [InlineData("1500", 1500)]
    [InlineData(" 99,90 ", 99.90)]
    [InlineData("1 250.5", 1250.5)]
    public void TryParseAmount_AcceptsCommonFormats(string text, double expected)
    {
        TelegramBotHandler.TryParseAmount(text, out var amount).Should().BeTrue();
        amount.Should().Be((decimal)expected);
    }

    [Theory]
    [InlineData("hello")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("10.001")]
    [InlineData("2000000000")]
    public void TryParseAmount_RejectsInvalidInput(string text)
    {
        TelegramBotHandler.TryParseAmount(text, out _).Should().BeFalse();
    }

    [Theory]
    [InlineData(TransactionType.Expense)]
    [InlineData(TransactionType.Income)]
    public void RecordCallback_RoundTripsTypeAndAmount(TransactionType type)
    {
        var data = TelegramBotHandler.BuildRecordCallback(type, 1234.5m);

        TelegramBotHandler.TryParseRecordCallback(data, out var parsedType, out var amount).Should().BeTrue();
        parsedType.Should().Be(type);
        amount.Should().Be(1234.5m);
        data.Length.Should().BeLessThanOrEqualTo(64, "Telegram limits callback_data to 64 bytes");
    }

    [Fact]
    public void LegacyConfirmCallback_IsTreatedAsExpense()
    {
        TelegramBotHandler.TryParseRecordCallback("confirm:500", out var type, out var amount).Should().BeTrue();

        type.Should().Be(TransactionType.Expense);
        amount.Should().Be(500m);
    }

    [Theory]
    [InlineData("tx:x:100")]
    [InlineData("tx:e:abc")]
    [InlineData("menu_stats")]
    public void UnknownCallback_IsRejected(string data)
    {
        TelegramBotHandler.TryParseRecordCallback(data, out _, out _).Should().BeFalse();
    }
}

public class FeedbackTests
{
    [Fact]
    public void Format_SaysWhatWhoAndWhere()
    {
        var feedback = new Feedback
        {
            Id = 42,
            UserId = 7,
            Kind = FeedbackKind.Problem,
            Source = "app",
            AppVersion = "1.0.0 · abc1234",
            Text = "Chart is empty",
            User = new User { DisplayName = "Анна", TelegramUserId = 42, Language = "ru" }
        };

        FeedbackForwarder.Format(feedback).Should().Be(
            "🐞 Problem #42 · app 1.0.0 · abc1234\nFrom: Анна (Telegram 42, ru)\n\nChart is empty\n\n↩️ Reply to this message to answer.");
    }

    [Fact]
    public void Format_WithoutAuthor_SaysTheAccountIsGone()
    {
        FeedbackForwarder.Format(new Feedback { Id = 5, Kind = FeedbackKind.Idea, Source = "bot", Text = "x" })
            .Should().Be("💡 Idea #5 · bot\nFrom: deleted account\n\nx", "there's nobody to answer");
    }

    [Fact]
    public void ReplyToAForwardedMessage_FindsTheFeedback()
    {
        var forwarded = FeedbackForwarder.Format(new Feedback { Id = 42, UserId = 7, Kind = FeedbackKind.Idea, Source = "app", Text = "Add #tags to the bot" });

        FeedbackForwarder.ReadFeedbackId(forwarded).Should().Be(42, "the id is read from the first line only");
        FeedbackForwarder.ReadFeedbackId("1500 coffee").Should().BeNull();
        FeedbackForwarder.ReadFeedbackId(null).Should().BeNull();
    }

    [Fact]
    public void Answer_QuotesTheOriginalInTheAuthorsLanguage()
    {
        MessageText.Ru.FeedbackReply("Добавьте графики", "Уже в работе!")
            .Should().Be("💬 Разработчик ответил на ваше сообщение\n«Добавьте графики»\n\nУже в работе!");
    }

    [Fact]
    public void IdeaPrompt_IsRecognisedInBothLanguages()
    {
        BotText.IsIdeaPrompt(BotText.En.IdeaPrompt).Should().BeTrue();
        BotText.IsIdeaPrompt(BotText.Ru.IdeaPrompt).Should().BeTrue();
        BotText.IsIdeaPrompt("1500 кофе").Should().BeFalse();
        BotText.IsIdeaPrompt(null).Should().BeFalse();
    }
}
