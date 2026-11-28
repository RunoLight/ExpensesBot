using System.Globalization;
using ExpensesBot.Data.Entities;

namespace ExpensesBot.Data;

/// <summary>
/// Texts the API and the Worker both write for a user: notifications, automatic
/// notes, default categories, CSV headers. Each one holds both translations next
/// to each other (<see cref="Pick"/>), so a missing translation doesn't compile.
/// Messages are plain text: with parse_mode=Markdown, a "_" or "*" in a user or
/// category name would make Telegram reject the whole message.
/// </summary>
public sealed class MessageText
{
    public static readonly MessageText En = new(Languages.English);
    public static readonly MessageText Ru = new(Languages.Russian);

    public static MessageText For(string? language) => language == Languages.Russian ? Ru : En;

    // "12 345,67" without depending on ICU culture data being installed.
    private static readonly NumberFormatInfo RussianMoney = new()
    {
        NumberGroupSeparator = " ",
        NumberDecimalSeparator = ","
    };

    private MessageText(string language) => Language = language;

    public string Language { get; }

    public bool IsRussian => Language == Languages.Russian;

    private string Pick(string en, string ru) => IsRussian ? ru : en;

    /// <summary>"1,500.00 AMD" / "1 500,00 AMD".</summary>
    public string Money(long amountMinor, string currency) =>
        $"{(amountMinor / 100m).ToString("N2", IsRussian ? RussianMoney : NumberFormatInfo.InvariantInfo)} {currency}";

    public string NoCategory => Pick("No category", "Без категории");

    public string OverallBudget => Pick("Overall", "Общий");

    /// <summary>How to address someone without a display name.</summary>
    public string FallbackName => Pick("there", "друг");

    public string MemberFallbackName(long userId) => Pick($"Member {userId}", $"Участник {userId}");

    public string GoalContributionNote(string goalName) => Pick($"Contribution to goal: {goalName}", $"Вклад в цель: {goalName}");

    public string ReserveSetAsideNote(string reserveName) => Pick($"Set aside for: {reserveName}", $"Отложено на: {reserveName}");

    public string EarlyRepaymentNote(string debtName) => Pick($"Early repayment: {debtName}", $"Досрочное погашение: {debtName}");

    /// <summary>A member paid another back in a split wallet; <paramref name="toYou"/> when the reader received it.</summary>
    public string SettlementRecorded(string from, string to, bool toYou, string wallet, long amountMinor, string currency) => toYou
        ? Pick($"💸 {from} paid you back {Money(amountMinor, currency)} in “{wallet}”. The count of who owes whom is updated.",
            $"💸 {from} вернул(а) вам {Money(amountMinor, currency)} в «{wallet}». Счёт «кто кому должен» обновлён.")
        : Pick($"💸 {to} noted that you paid them back {Money(amountMinor, currency)} in “{wallet}”. The count is updated.",
            $"💸 {to} отметил(а), что вы вернули {Money(amountMinor, currency)} в «{wallet}». Счёт обновлён.");

    /// <summary>Right after the very first entry: what makes the next ones worth it.</summary>
    public string FirstEntryTip => Pick(
        "🎉 Your first entry is in! Three things make the rest effortless:\n\n" +
        "1. 💳 Tell the app where your money is — cards, cash, deposits — so balances stay true.\n" +
        "2. 🗓 Add regular payments (rent, loan, subscriptions): they record themselves on their day.\n" +
        "3. 🏦 Forward me a bank SMS or push — I'll read the amount, the shop and the card. On a phone this can be automatic: the app's Manage tab has a recipe for SMS and Apple Pay.",
        "🎉 Первая запись есть! Чтобы дальше было без усилий:\n\n" +
        "1. 💳 Укажите в приложении, где лежат деньги — карты, наличные, вклады, — тогда балансы будут честными.\n" +
        "2. 🗓 Добавьте регулярные платежи (аренда, кредит, подписки): они запишутся сами в свой день.\n" +
        "3. 🏦 Перешлите мне SMS или пуш банка — я пойму сумму, магазин и карту. На телефоне это можно автоматизировать: рецепт для SMS и Apple Pay — во вкладке «Управление».");

    public string FirstEntryButton => Pick("💳 Add accounts", "💳 Указать счета");

    public string BuyNote(string name) => Pick($"Bought: {name}", $"Покупка: {name}");

    public string SellNote(string name) => Pick($"Sold: {name}", $"Продажа: {name}");

    public string PayoutNote(string name, bool coupon) =>
        coupon ? Pick($"Coupon: {name}", $"Купон: {name}") : Pick($"Dividends: {name}", $"Дивиденды: {name}");

    /// <summary>A reminder a few days before the payout's record date.</summary>
    public string PayoutComing(string name, string ticker, bool coupon, DateOnly date, decimal perUnit, long totalMinor, string currency)
    {
        var unit = perUnit.ToString("0.####", IsRussian ? RussianMoney : NumberFormatInfo.InvariantInfo);
        return Pick(
            $"📈 {name} ({ticker}): {(coupon ? "a coupon" : "dividends")} of {unit} {currency} per unit, record date {date.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}. " +
            $"For your units that's about {Money(totalMinor, currency)} before tax. When it arrives, mark it: Capital → {name} → 💰.",
            $"📈 {name} ({ticker}): {(coupon ? "купон" : "дивиденды")} {unit} {currency} на бумагу, отсечка {date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}. " +
            $"На ваши бумаги — около {Money(totalMinor, currency)} до налога. Когда придут, отметьте: Капитал → {name} → 💰.");
    }

    public string ReconcileNote => Pick("Reconciliation", "Сверка");

    /// <summary>A month before a reserve's payment is due.</summary>
    public string ReserveReminder(string name, DateOnly due, int daysLeft, long savedMinor, long amountMinor, string currency, string? walletName)
    {
        var saved = Money(savedMinor, currency);
        var amount = Money(amountMinor, currency);
        var date = due.ToString(IsRussian ? "dd.MM.yyyy" : "d MMM yyyy", CultureInfo.InvariantCulture);
        var where = walletName is null ? "" : $" ({walletName})";
        var missing = Math.Max(0, amountMinor - savedMinor);

        return missing == 0
            ? Pick($"🗓️ “{name}”{where} is due on {date}, in {daysLeft} days. The reserve is ready: {saved} of {amount}.",
                   $"🗓️ «{name}»{where} — платёж {date}, через {daysLeft} дн. Резерв собран: {saved} из {amount}.")
            : Pick($"🗓️ “{name}”{where} is due on {date}, in {daysLeft} days. Set aside {saved} of {amount}; {Money(missing, currency)} to go.",
                   $"🗓️ «{name}»{where} — платёж {date}, через {daysLeft} дн. Отложено {saved} из {amount}, не хватает {Money(missing, currency)}.");
    }

    /// <summary>Note of a transaction created by a recurring rule.</summary>
    public string AutoNote(string? note, TransactionType type) =>
        note is not null
            ? note + Pick(" (auto)", " (авто)")
            : type == TransactionType.Income ? Pick("Auto income", "Авто-доход") : Pick("Auto expense", "Авто-расход");

    public string TransactionTypeName(TransactionType type) =>
        type == TransactionType.Income ? Pick("Income", "Доход") : Pick("Expense", "Расход");

    /// <summary>Header of the CSV export; the Mini App's import reads either language.</summary>
    public string CsvHeader => Pick("Date (UTC),Type,Category,Amount,Currency,Note", "Дата (UTC),Тип,Категория,Сумма,Валюта,Комментарий");

    /// <summary>Categories every new account starts with.</summary>
    public IReadOnlyList<(string Name, string Icon)> DefaultCategories => IsRussian
        ?
        [
            ("Продукты", "🛒"), ("Транспорт", "🚕"), ("Дом", "🏠"),
            ("Кафе", "☕"), ("Зарплата", "💼"), ("Другое", "📦")
        ]
        :
        [
            ("Groceries", "🛒"), ("Transport", "🚕"), ("Home", "🏠"),
            ("Cafe", "☕"), ("Salary", "💼"), ("Other", "📦")
        ];

    // Notifications

    public string DailyReminder(string displayName, long todaySpentMinor, string currency) =>
        Pick($"🌆 Good evening, {displayName}!\n\n", $"🌆 Добрый вечер, {displayName}!\n\n") +
        (todaySpentMinor > 0
            ? Pick($"Expenses recorded today: {Money(todaySpentMinor, currency)}.\nForgot anything?",
                $"Сегодня записано расходов: {Money(todaySpentMinor, currency)}.\nНичего не забыли?")
            : Pick("No expenses recorded today yet — send an amount to the chat and I'll help.",
                "Сегодня расходов ещё не записано — отправьте сумму в чат, и я помогу."));

    public string WeeklyReport(
        string displayName,
        long weekSpentMinor,
        string currency,
        IReadOnlyList<(string Name, long AmountMinor)> topCategories)
    {
        var lines = new List<string>
        {
            Pick($"📊 Weekly report, {displayName}!", $"📊 Еженедельный отчёт, {displayName}!"),
            "",
            Pick($"💰 Spent this week: {Money(weekSpentMinor, currency)}", $"💰 Расходы за неделю: {Money(weekSpentMinor, currency)}")
        };

        if (topCategories.Count > 0)
        {
            lines.Add("");
            lines.Add(Pick("📂 Top categories:", "📂 Топ категорий:"));
            lines.AddRange(topCategories.Select(c => $"  • {c.Name}: {Money(c.AmountMinor, currency)}"));
        }

        return string.Join("\n", lines);
    }

    private static readonly string[] MonthsEn = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];
    private static readonly string[] MonthsRuNominative = ["январь", "февраль", "март", "апрель", "май", "июнь", "июль", "август", "сентябрь", "октябрь", "ноябрь", "декабрь"];
    private static readonly string[] MonthsRuGenitive = ["января", "февраля", "марта", "апреля", "мая", "июня", "июля", "августа", "сентября", "октября", "ноября", "декабря"];

    /// <summary>What the monthly message is made of.</summary>
    /// <param name="Previous">The month before, to compare spending with; null when there was nothing.</param>
    /// <param name="OverBudgets">Budgets whose limit the month went over.</param>
    /// <param name="NetWorthMinor">The net worth now; null without accounts, assets or debts.</param>
    /// <param name="NetWorthChangeMinor">Since the end of the month before; null without history.</param>
    /// <param name="Next">What the plan expects in the coming month.</param>
    /// <param name="DaysSinceReconciled">Days since the last reconciliation; null if never.</param>
    public sealed record MonthlyReportData(
        DateOnly Month,
        MonthFlow Flow,
        MonthFlow? Previous,
        IReadOnlyList<(string Name, long AmountMinor)> TopCategories,
        IReadOnlyList<string> OverBudgets,
        long? NetWorthMinor,
        long? NetWorthChangeMinor,
        MoneyReports.PlannedMonth? Next,
        int? DaysSinceReconciled,
        string Currency);

    public string MonthlyReport(string displayName, MonthlyReportData d)
    {
        var c = d.Currency;
        var lines = new List<string>
        {
            Pick($"📅 {MonthsEn[d.Month.Month - 1]} in numbers, {displayName}",
                $"📅 Итоги {MonthsRuGenitive[d.Month.Month - 1]}, {displayName}"),
            "",
            Pick($"📈 Income: {Money(d.Flow.IncomeMinor, c)}", $"📈 Доходы: {Money(d.Flow.IncomeMinor, c)}"),
            Pick($"📉 Expenses: {Money(d.Flow.ExpenseMinor, c)}", $"📉 Расходы: {Money(d.Flow.ExpenseMinor, c)}")
        };

        if (d.Flow.SavingsRate is { } rate)
        {
            var saved = Money(d.Flow.SavedMinor, c);
            var percent = rate.ToString("0.#", CultureInfo.InvariantCulture);
            lines.Add(d.Flow.SavedMinor >= 0
                ? Pick($"💰 Kept: {saved} ({percent}% of income)", $"💰 Осталось: {saved} ({percent}% дохода)")
                : Pick($"⚠️ Spent more than earned by {Money(-d.Flow.SavedMinor, c)}", $"⚠️ Потрачено больше, чем заработано, на {Money(-d.Flow.SavedMinor, c)}"));
        }

        if (d.Previous is { ExpenseMinor: > 0 } previous && d.Flow.ExpenseMinor > 0)
        {
            var change = (d.Flow.ExpenseMinor - previous.ExpenseMinor) * 100.0 / previous.ExpenseMinor;
            var text = Math.Abs(change).ToString("0", CultureInfo.InvariantCulture);
            lines.Add(change >= 0
                ? Pick($"   Spending is {text}% higher than the month before.", $"   Расходы на {text}% больше, чем месяцем раньше.")
                : Pick($"   Spending is {text}% lower than the month before.", $"   Расходы на {text}% меньше, чем месяцем раньше."));
        }

        if (d.TopCategories.Count > 0)
        {
            lines.Add("");
            lines.Add(Pick("📂 Where it went:", "📂 Куда ушло:"));
            lines.AddRange(d.TopCategories.Select(x => $"  • {x.Name}: {Money(x.AmountMinor, c)}"));
        }

        if (d.OverBudgets.Count > 0)
        {
            lines.Add("");
            lines.Add(Pick($"🚨 Over budget: {string.Join(", ", d.OverBudgets)}", $"🚨 Превышены бюджеты: {string.Join(", ", d.OverBudgets)}"));
        }

        if (d.NetWorthMinor is { } worth)
        {
            lines.Add("");
            var change = d.NetWorthChangeMinor is { } delta
                ? $" ({(delta >= 0 ? "+" : "−")}{Money(Math.Abs(delta), c)})"
                : "";
            lines.Add(Pick($"💼 Net worth: {Money(worth, c)}{change}", $"💼 Капитал: {Money(worth, c)}{change}"));
        }

        if (d.Next is { } next && (next.PaymentsMinor > 0 || next.ReservesMinor > 0 || next.IncomeMinor > 0))
        {
            var month = d.Month.AddMonths(1).Month - 1;
            lines.Add("");
            lines.Add(Pick($"🗓 Planned for {MonthsEn[month]}:", $"🗓 В плане на {MonthsRuNominative[month]}:"));
            if (next.IncomeMinor > 0)
                lines.Add(Pick($"  • regular income: {Money(next.IncomeMinor, c)}", $"  • регулярные доходы: {Money(next.IncomeMinor, c)}"));
            if (next.PaymentsMinor > 0)
                lines.Add(Pick($"  • regular payments: {Money(next.PaymentsMinor, c)}", $"  • регулярные платежи: {Money(next.PaymentsMinor, c)}"));
            if (next.ReservesMinor > 0)
                lines.Add(Pick($"  • set aside for reserves: {Money(next.ReservesMinor, c)}", $"  • отложить в резервы: {Money(next.ReservesMinor, c)}"));
        }

        lines.Add("");
        lines.Add(d.DaysSinceReconciled switch
        {
            null => Pick("⚖️ Did anything change? Check balances, what assets are worth and planned amounts — it takes a minute.",
                "⚖️ Что-то поменялось? Сверьте остатки, оценку активов и суммы в планах — это минута."),
            var days => Pick($"⚖️ The last reconciliation was {days} days ago. Did anything change — balances, prices, insurance?",
                $"⚖️ Последняя сверка — {days} дн. назад. Что-то поменялось: остатки, цены, страховка?")
        });

        return string.Join("\n", lines);
    }

    public string CapturedFromBank(string amount, string? merchant, string? category, string? account) =>
        Pick("📩 Recorded from the bank: ", "📩 Записано из банка: ") + amount +
        (merchant is null ? "" : $" · {merchant}") +
        (category is null ? Pick(" · no category", " · без категории") : $" · {category}") +
        (account is null ? "" : $" · 💳 {account}");

    public string ReconcileButton => Pick("⚖️ Reconcile", "⚖️ Сверка");

    public string BudgetAlert(string categoryName, long spentMinor, long budgetMinor, string currency)
    {
        var percent = (budgetMinor > 0 ? spentMinor * 100m / budgetMinor : 0m).ToString("F0", CultureInfo.InvariantCulture);
        var spent = Money(spentMinor, currency);
        var limit = Money(budgetMinor, currency);

        return Pick(
            $"⚠️ The “{categoryName}” budget is almost used up!\nSpent {spent} of {limit} ({percent}%).",
            $"⚠️ Бюджет «{categoryName}» почти исчерпан!\nПотрачено {spent} из {limit} ({percent}%).");
    }

    public string WalletTransaction(string author, string walletName, TransactionType type, long amountMinor, string currency,
        string? categoryName, string? note)
    {
        var sign = type == TransactionType.Income ? "➕" : "➖";
        var details = string.Join(" · ", new[] { categoryName, note }.Where(x => !string.IsNullOrWhiteSpace(x)));

        return Pick($"👥 {author} — wallet “{walletName}”\n", $"👥 {author} — кошелёк «{walletName}»\n") +
               $"{sign} {Money(amountMinor, currency)}" +
               (details.Length > 0 ? $" — {details}" : "");
    }

    /// <summary>The developer's answer to an idea or problem the user sent.</summary>
    public string FeedbackReply(string original, string answer)
    {
        var quoted = original.Length > 200 ? original[..200] + "…" : original;
        return Pick($"💬 The developer answered your message\n«{quoted}»\n\n{answer}",
                    $"💬 Разработчик ответил на ваше сообщение\n«{quoted}»\n\n{answer}");
    }

    /// <summary>One line of the evening digest.</summary>
    public sealed record DigestEntry(string Author, TransactionType Type, long AmountMinor, string Currency, string? CategoryName, string? Note);

    public const int MaxDigestLines = 15;

    /// <summary>Other members' entries in one wallet today, and today's expenses converted into the reader's currency.</summary>
    public string WalletDigest(string walletName, IReadOnlyList<DigestEntry> entries, long expensesMinor, string currency)
    {
        var lines = entries.Take(MaxDigestLines).Select(e =>
        {
            var sign = e.Type == TransactionType.Income ? "➕" : "➖";
            var details = string.Join(" · ", new[] { e.CategoryName, e.Note }.Where(x => !string.IsNullOrWhiteSpace(x)));
            return $"{sign} {e.Author}: {Money(e.AmountMinor, e.Currency)}" + (details.Length > 0 ? $" — {details}" : "");
        });

        var more = entries.Count - MaxDigestLines;

        return Pick($"🌆 Today in “{walletName}”:\n", $"🌆 Сегодня в «{walletName}»:\n") +
               string.Join("\n", lines) +
               (more > 0 ? Pick($"\n…and {more} more", $"\n…и ещё {more}") : "") +
               (expensesMinor > 0
                   ? Pick($"\n\nTheir expenses today: {Money(expensesMinor, currency)}", $"\n\nИх расходы за день: {Money(expensesMinor, currency)}")
                   : "");
    }
}
