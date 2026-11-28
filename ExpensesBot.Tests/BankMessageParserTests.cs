using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using FluentAssertions;

namespace ExpensesBot.Tests;

public class BankMessageParserTests
{
    public static TheoryData<string, long, string?, TransactionType, string?, string?, long?> Samples => new()
    {
        // Sber
        { "ECMC1234 28.11.26 12:34 Покупка 1500р PYATEROCHKA Баланс: 12345.67р", 150000, "RUB", TransactionType.Expense, "PYATEROCHKA", "1234", 1234567 },
        { "MIR-5678 09:15 Покупка 2 399р MAGNIT MM Баланс: 10 000р", 239900, "RUB", TransactionType.Expense, "MAGNIT MM", "5678", 1000000 },
        { "СБЕРБАНК. MIR-5678 10:01 зачисление 50000р Баланс: 60000р", 5000000, "RUB", TransactionType.Income, null, "5678", 6000000 },
        // T-Bank
        { "Покупка, карта *4321. 750 RUB. YANDEX.TAXI. Доступно 15 230,50 RUB", 75000, "RUB", TransactionType.Expense, "YANDEX.TAXI", "4321", 1523050 },
        { "Пополнение, счет RUB. 12 000 RUB. Доступно 27 230,50 RUB", 1200000, "RUB", TransactionType.Income, null, null, 2723050 },
        // Armenian banks, in English
        { "PURCHASE 5,000.00 AMD, CARD ****1234, YEREVAN CITY, 28.11.2026 12:34, BALANCE 100,000.00 AMD", 500000, "AMD", TransactionType.Expense, "YEREVAN CITY", "1234", 10000000 },
        { "Ameriabank: Payment AMD 12,500.00 card *9876 at SAS SUPERMARKET 28/11/2026 19:02 Available: AMD 87,500.00", 1250000, "AMD", TransactionType.Expense, "SAS SUPERMARKET", "9876", 8750000 },
        { "Credit 300,000.00 AMD to card *9876. Balance 387,500.00 AMD", 30000000, "AMD", TransactionType.Income, null, "9876", 38750000 },
        { "Cash withdrawal 20.00 USD card *1111 ATM ACBA 27.11.2026 Bal: 480.00 USD", 2000, "USD", TransactionType.Expense, "ATM ACBA", "1111", 48000 },
        // Armenian
        { "Գնում 3,200 AMD քարտ *1234 TASHIR PIZZA մնացորդ 45,800 AMD", 320000, "AMD", TransactionType.Expense, "TASHIR PIZZA", "1234", 4580000 },
        // Words that only look like an operation: a credit card, cashback
        { "Purchase 4,000.00 AMD, credit card *7777, ZOVQ, Balance 96,000.00 AMD", 400000, "AMD", TransactionType.Expense, "ZOVQ", "7777", 9600000 },
        { "Покупка 1500р PYATEROCHKA. Кэшбэк 5р. Баланс 2000р", 150000, "RUB", TransactionType.Expense, "PYATEROCHKA", null, 200000 },
        // A sign wins
        { "Операция по карте *2222: −1 500 ₽, Самокат. Остаток 3 000 ₽", 150000, "RUB", TransactionType.Expense, "Самокат", "2222", 300000 }
    };

    [Theory]
    [MemberData(nameof(Samples))]
    public void ReadsTheOperation(string text, long amount, string? currency, TransactionType type, string? merchant, string? card, long? balance)
    {
        BankMessageParser.TryParse(text, out var message).Should().BeTrue(text);

        message.AmountMinor.Should().Be(amount, text);
        message.Currency.Should().Be(currency, text);
        message.Type.Should().Be(type, text);
        message.Merchant.Should().Be(merchant, text);
        message.CardSuffix.Should().Be(card, text);
        message.BalanceMinor.Should().Be(balance, text);
    }

    [Theory]
    [InlineData("1500 кофе")]
    [InlineData("+50000 зарплата")]
    [InlineData("такси 700 руб")]
    [InlineData("Покупка без суммы")]
    [InlineData("")]
    public void OrdinaryEntries_AreNotBankMessages(string text) =>
        BankMessageParser.TryParse(text, out _).Should().BeFalse();

    [Fact]
    public void ReadsTheDateAndTheBank()
    {
        BankMessageParser.TryParse("Ameriabank: Payment AMD 12,500.00 card *9876 at SAS 28/11/2026 19:02", out var m).Should().BeTrue();
        m.OccurredAt.Should().Be(new DateTime(2026, 11, 28, 19, 2, 0));
        m.Bank.Should().Be("Ameriabank");
    }

    [Theory]
    [InlineData("1 500,00", 1500.00)]
    [InlineData("5,000.00", 5000.00)]
    [InlineData("12,500", 12500)]
    [InlineData("1500.5", 1500.5)]
    [InlineData("100 000", 100000)]
    public void Numbers_InEitherConvention(string raw, double expected)
    {
        BankMessageParser.TryParseNumber(raw, out var value).Should().BeTrue();
        value.Should().Be((decimal)expected);
    }
}

public class StatementParserTests
{
    [Fact]
    public void TBankStyle_SemicolonsSignedAmountsAndStatus()
    {
        const string csv = "Дата операции;Дата платежа;Номер карты;Статус;Сумма операции;Валюта операции;Категория;Описание\n" +
                           "28.11.2026 12:34:56;28.11.2026;*4321;OK;-1 500,00;RUB;Супермаркеты;Пятёрочка\n" +
                           "27.11.2026 09:00:00;27.11.2026;*4321;FAILED;-99,00;RUB;Связь;МТС\n" +
                           "25.11.2026 10:00:00;25.11.2026;*4321;OK;50 000,00;RUB;Пополнения;Зарплата";

        var rows = StatementParser.Parse(csv)!;

        rows.Should().HaveCount(2, "the failed one is left out");
        rows[0].Should().Be(new StatementRow(2, new DateTime(2026, 11, 28, 12, 34, 56, DateTimeKind.Utc), 150000, "RUB",
            TransactionType.Expense, "Пятёрочка", "Супермаркеты"));
        rows[1].Type.Should().Be(TransactionType.Income);
        rows[1].AmountMinor.Should().Be(5000000);
    }

    [Fact]
    public void DebitAndCreditColumns()
    {
        const string csv = "Date,Description,Debit,Credit,Balance\n" +
                           "28/11/2026,SAS SUPERMARKET,\"12,500.00\",,87500\n" +
                           "27/11/2026,Salary,,\"300,000.00\",100000\n" +
                           "bad date,Something,1,,";

        var rows = StatementParser.Parse(csv)!;

        rows.Should().HaveCount(3);
        rows[0].AmountMinor.Should().Be(1250000);
        rows[0].Type.Should().Be(TransactionType.Expense);
        rows[0].Currency.Should().BeNull();
        rows[1].Type.Should().Be(TransactionType.Income);
        rows[2].Error.Should().Be("date");
    }

    [Fact]
    public void TheAppsOwnExport()
    {
        const string csv = "Date,Type,Category,Amount,Currency,Note\n2026-11-28 10:00,Expense,Food,1500.5,AMD,'=lunch";

        var row = StatementParser.Parse(csv)!.Single();

        row.Should().Be(new StatementRow(2, new DateTime(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc), 150050, "AMD",
            TransactionType.Expense, "=lunch", "Food"));
    }

    [Theory]
    [InlineData("₽1,500.00", 150000, "RUB")]
    [InlineData("1 500,00 ₽", 150000, "RUB")]
    [InlineData("AMD 5,000", 500000, "AMD")]
    [InlineData("$12.99", 1299, "USD")]
    [InlineData("-750", 75000, null)]
    public void APhonesAmount(string text, long minor, string? currency)
    {
        BankMessageParser.TryParseAmount(text, out var amount, out var code).Should().BeTrue();
        amount.Should().Be(minor);
        code.Should().Be(currency);
    }

    [Fact]
    public void AnAbsurdAmount_IsAnError_NotACrash()
    {
        var csv = "Date,Amount,Description\n2026-11-28,99999999999999999999999999999999,Huge\n2026-11-28,-500,Coffee";
        var rows = StatementParser.Parse(csv)!;
        rows.Should().HaveCount(2);
        rows[0].Error.Should().NotBeNull();
        rows[1].AmountMinor.Should().Be(50000);
    }

    [Fact]
    public void WithoutDatesOrAmounts_ItIsNotAStatement() =>
        StatementParser.Parse("Name,Phone\nVasya,123").Should().BeNull();
}

public class ReceiptsTests
{
    [Fact]
    public void TheFiscalQr_GivesTheTotalTimeAndKind()
    {
        Receipts.TryParseFnsQr("t=20240115T183012&s=1234.50&fn=9282440300682838&i=23401&fp=1640812440&n=1", out var sale).Should().BeTrue();
        sale.Should().Be(new Receipt(123450, "RUB", TransactionType.Expense, null, new DateTime(2024, 1, 15, 18, 30, 12)));

        Receipts.TryParseFnsQr("t=20240115T1830&s=500.00&fn=1&i=2&fp=3&n=2", out var refund).Should().BeTrue();
        refund.Type.Should().Be(TransactionType.Income);

        Receipts.TryParseFnsQr("https://example.com/?s=5", out _).Should().BeFalse();
        Receipts.TryParseFnsQr("t=20240115T1830&s=500.00&fn=1&n=3", out _).Should().BeFalse("the seller's side isn't the buyer's");
    }

    [Fact]
    public void TheLine_ReadsBackWhatItSaid()
    {
        var receipt = new Receipt(1250000, "AMD", TransactionType.Income, "SAS · Supermarket", new DateTime(2026, 11, 28, 18, 5, 0));
        var line = Receipts.Line(receipt);

        line.Should().Be("🧾 12500.00 AMD · SAS Supermarket · 2026-11-28 18:05 · refund");
        Receipts.TryParseLine(line, out var back).Should().BeTrue();
        back.Should().Be(receipt with { Merchant = "SAS Supermarket" });

        Receipts.TryParseLine("🧾 99.90", out var bare).Should().BeTrue();
        bare.Should().Be(new Receipt(9990, null, TransactionType.Expense, null, null));
        Receipts.TryParseLine("1500 coffee", out _).Should().BeFalse();
    }
}
