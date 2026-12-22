using System.Globalization;
namespace ExpensesBot.UI.Localization;

/// <summary>
/// Every user-visible string of the Mini App, in English and Russian side by side.
/// <see cref="Pick"/> takes both translations, so a missing one is a compile error
/// rather than a blank label. Components receive the current instance as a
/// cascading value (see <see cref="LanguageState"/>); English is the default.
/// </summary>
public sealed class UiText
{
    public const string English = "en";
    public const string Russian = "ru";

    public static readonly UiText En = new(English);
    public static readonly UiText Ru = new(Russian);

    public static UiText For(string? language) => language == Russian ? Ru : En;

    /// <summary>Supported language for a Telegram language_code ("ru", "en-US", …); English otherwise.</summary>
    public static string LanguageFromTelegram(string? code) =>
        code?.StartsWith(Russian, StringComparison.OrdinalIgnoreCase) == true ? Russian : English;

    private UiText(string language) => Language = language;

    public string Language { get; }

    public bool IsRussian => Language == Russian;

    private string Pick(string en, string ru) => IsRussian ? ru : en;

    /// <summary>Number style of the language: "1,500.5" in English, "1 500,5" in Russian (a no-break space between groups).</summary>
    public System.Globalization.NumberFormatInfo Numbers => IsRussian ? RussianNumbers : System.Globalization.NumberFormatInfo.InvariantInfo;

    // Built by hand: the WebAssembly build loads culture data only for a few western languages.
    private static readonly System.Globalization.NumberFormatInfo RussianNumbers = CreateRussianNumbers();

    private static System.Globalization.NumberFormatInfo CreateRussianNumbers()
    {
        var numbers = (System.Globalization.NumberFormatInfo)System.Globalization.NumberFormatInfo.InvariantInfo.Clone();
        numbers.NumberGroupSeparator = "\u00A0";
        numbers.NumberDecimalSeparator = ",";
        numbers.PercentGroupSeparator = "\u00A0";
        numbers.PercentDecimalSeparator = ",";
        return System.Globalization.NumberFormatInfo.ReadOnly(numbers);
    }

    /// <summary>A plain number ("0.#" and the like) in the language's style.</summary>
    public string Number(double value, string format) => value.ToString(format, Numbers);

    public string Number(decimal value, string format) => value.ToString(format, Numbers);

    /// <summary>Russian has three plural forms (1 операция, 2 операции, 5 операций), English two.</summary>
    private string Count(long n, string enOne, string enMany, string ruOne, string ruFew, string ruMany)
    {
        if (!IsRussian)
            return $"{n} {(n == 1 ? enOne : enMany)}";

        var word = (n % 100) is >= 11 and <= 14 ? ruMany
            : (n % 10) switch { 1 => ruOne, >= 2 and <= 4 => ruFew, _ => ruMany };
        return $"{n} {word}";
    }

    // Dates

    private static readonly string[] MonthsEn = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];
    private static readonly string[] MonthsRu = ["янв", "фев", "мар", "апр", "мая", "июн", "июл", "авг", "сен", "окт", "ноя", "дек"];
    private static readonly string[] MonthTitlesRu = ["Янв", "Фев", "Мар", "Апр", "Май", "Июн", "Июл", "Авг", "Сен", "Окт", "Ноя", "Дек"];
    private static readonly string[] MonthNamesEn = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];
    private static readonly string[] MonthNamesRu = ["Январь", "Февраль", "Март", "Апрель", "Май", "Июнь", "Июль", "Август", "Сентябрь", "Октябрь", "Ноябрь", "Декабрь"];

    /// <summary>"16 Oct" / "16 окт".</summary>
    public string DayMonth(DateTime date) => $"{date.Day} {(IsRussian ? MonthsRu : MonthsEn)[date.Month - 1]}";

    /// <summary>Chart label for a month: "Oct 2026" / "Окт 2026".</summary>
    public string MonthYear(int year, int month) => $"{(IsRussian ? MonthTitlesRu : MonthsEn)[month - 1]} {year}";

    /// <summary>A month in a narrow table column: "Dec ’26" / "Дек ’26".</summary>
    public string MonthYearShort(int year, int month) => $"{(IsRussian ? MonthTitlesRu : MonthsEn)[month - 1]} ’{year % 100:00}";

    /// <summary>Month picker title: "October 2026" / "Октябрь 2026".</summary>
    public string MonthTitle(DateTime month) => $"{(IsRussian ? MonthNamesRu : MonthNamesEn)[month.Month - 1]} {month.Year}";

    /// <summary>"16 Oct 2026" / "16.10.2026".</summary>
    public string Date(DateTime date) =>
        IsRussian ? date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : $"{DayMonth(date)} {date.Year}";

    public string DateTime(DateTime value) => $"{Date(value)} {value:HH:mm}";

    /// <summary>A date range inside one year: "1 Oct – 16 Oct 2026".</summary>
    public string DateRange(DateTime from, DateTime to) =>
        IsRussian
            ? $"{from:dd.MM} – {to:dd.MM.yyyy}"
            : $"{DayMonth(from)} – {DayMonth(to)} {to.Year}";

    // App shell

    public string AppTitle => Pick("My finances", "Мои финансы");
    public string AppEyebrow => Pick("Personal finance", "Личные финансы");
    public string Help => Pick("How it works", "Как это работает");
    public string LightTheme => Pick("Light theme", "Светлая тема");
    public string DarkTheme => Pick("Dark theme", "Тёмная тема");
    public string ImportCsv => Pick("Import CSV", "Импорт CSV");
    public string DeleteAccount => Pick("Delete account", "Удалить аккаунт");

    // Profile

    public string Profile => Pick("Profile", "Профиль");
    public string DisplayCurrencyLabel => Pick("Show amounts in", "Показывать суммы в");
    public string DisplayCurrencyHint => Pick("Totals, charts, the ~ amounts in the history and notifications are converted into it.",
        "В неё пересчитываются итоги, графики, суммы с ~ в истории и уведомления.");
    public string EntryCurrencyLabel => Pick("Record new entries in", "Записывать новые операции в");
    public string EntryCurrencyHint => Pick("Used when you don't name a currency: in the bot (“1500 coffee”) and in the add form.",
        "Используется, когда валюта не указана: в боте («1500 кофе») и в форме добавления.");
    public string LanguageLabel => Pick("Language", "Язык");
    public string Theme => Pick("Theme", "Тема");
    public string YourData => Pick("Your data", "Ваши данные");
    public string ExportCsvLabel => Pick("Export CSV", "Экспорт CSV");
    public string DangerZone => Pick("Danger zone", "Опасная зона");
    public string OpenSource => Pick("ExpensesBot is open source under the MIT license.",
        "ExpensesBot — проект с открытым исходным кодом под лицензией MIT.");
    public string SourceCode => Pick("Source code", "Исходный код");
    public string LeaveFeedback => Pick("Issues on GitHub", "Issues на GitHub");
    public string FeedbackHint => Pick("Developers are welcome to open issues and pull requests on GitHub.",
        "Разработчикам — issues и pull requests на GitHub.");

    // Feedback

    public string SuggestIdea => Pick("💡 Suggest an idea", "💡 Предложить идею");
    public string SuggestIdeaHint => Pick("Missing something, or something's broken? Write — it goes straight to the developer.",
        "Чего-то не хватает или что-то сломалось? Напишите — сообщение придёт прямо разработчику.");
    public string FeedbackTitle => Pick("Suggest an idea", "Предложить идею");
    public string FeedbackKindIdea => Pick("💡 Idea", "💡 Идея");
    public string FeedbackKindProblem => Pick("🐞 Problem", "🐞 Проблема");
    public string FeedbackKindOther => Pick("💬 Other", "💬 Другое");
    public string FeedbackPlaceholder => Pick("What would make the app better for you?", "Что сделало бы приложение удобнее для вас?");
    public string Send => Pick("Send", "Отправить");
    public string FeedbackSent => Pick("🙏 Thank you! The developer will read it.", "🙏 Спасибо! Разработчик прочитает.");
    public string ErrorSendFeedback => Pick("Couldn't send", "Не удалось отправить");
    public string AppVersion => Pick("App", "Приложение");
    public string ServerVersion => Pick("Server", "Сервер");
    public string DeleteAccountHint => Pick("Deletes every transaction, category, budget, goal and tag. This can't be undone.",
        "Удаляет все операции, категории, бюджеты, цели и теги. Отменить нельзя.");
    public string Loading => Pick("Loading…", "Загружаем данные...");
    public string LoadingShort => Pick("Loading…", "Загружаем...");
    public string NotFoundTitle => Pick("Page not found", "Страница не найдена");
    public string NotFoundPageTitle => Pick("Not found", "Не найдено");
    public string BackHome => Pick("Back to the main page", "Вернуться на главную");

    // Common

    public string Close => Pick("Close", "Закрыть");
    public string Cancel => Pick("Cancel", "Отмена");
    public string Save => Pick("Save", "Сохранить");
    public string Add => Pick("Add", "Добавить");
    public string Edit => Pick("Edit", "Изменить");
    public string Rename => Pick("Rename", "Переименовать");
    public string Delete => Pick("Delete", "Удалить");
    public string Done => Pick("Done", "Готово");
    public string GotIt => Pick("Got it", "Понятно");
    public string Name => Pick("Name", "Название");
    public string Amount => Pick("Amount", "Сумма");
    public string Currency => Pick("Currency", "Валюта");
    public string Category => Pick("Category", "Категория");
    public string Note => Pick("Note", "Комментарий");
    public string TransactionDate => Pick("Date", "Дата");
    public string NoCategory => Pick("No category", "Без категории");
    public string Expense => Pick("Expense", "Расход");
    public string Income => Pick("Income", "Доход");
    public string Empty => Pick("Nothing here yet", "Пока пусто");
    public string CannotBeUndone => Pick("This cannot be undone.", "Это действие нельзя отменить.");

    // Summary

    public string Period => Pick("Period", "Период");
    public string ThisMonth => Pick("This month", "Этот месяц");
    public string Month => Pick("Month", "Месяц");
    public string PreviousMonth => Pick("Previous month", "Предыдущий месяц");
    public string NextMonth => Pick("Next month", "Следующий месяц");
    public string Last30Days => Pick("30 days", "30 дней");
    public string AllTime => Pick("All time", "Всё время");
    public string AllTimeRange => Pick("all time", "за всё время");
    public string Balance => Pick("Balance", "Баланс");
    public string IncomeTotal => Pick("📈 Income", "📈 Доходы");
    public string ExpenseTotal => Pick("📉 Expenses", "📉 Расходы");
    public string AveragePerDay => Pick("Average per day", "В среднем в день");
    public string MonthlyProjection => Pick("Projected spending this month", "Прогноз расходов на месяц");
    public string Last30DaysSpending => Pick("Spending over the last 30 days", "Расходы за последние 30 дней");
    public string ApproximateRates => Pick("Exchange rates are approximate: fresh rates haven't been loaded yet.",
        "Курсы валют приблизительные — свежие курсы ещё не загружены.");
    public string NoOperations => Pick("no transactions", "операций нет");
    public string Operations(long n) => Count(n, "transaction", "transactions", "операция", "операции", "операций");

    // Breakdown

    public string ByPeriod => Pick("By period", "По периодам");
    public string ByCategory => Pick("By category", "По категориям");
    public string SpendingStructure => Pick("Spending structure", "Структура расходов");
    public string SpendingChart => Pick("Spending by category chart", "Диаграмма расходов по категориям");

    // Categories

    public string Categories => Pick("Categories", "Категории");
    public string NewCategory => Pick("New category", "Новая категория");
    public string ManageCategories => Pick("Manage categories", "Управление категориями");
    public string Icon => Pick("Icon", "Иконка");
    public string Unarchive => Pick("Restore from archive", "Вернуть из архива");
    public string ArchiveHint => Pick("Archive — hide from forms", "Архивировать — скрыть из форм");
    public string Archived => Pick("archived", "архив");
    public string ConfirmArchiveCategory(string name) => Pick(
        $"Archive the category “{name}”? It disappears from forms but stays in the history.",
        $"Архивировать категорию «{name}»? Она пропадёт из форм, но останется в истории.");
    public string ConfirmUnarchiveCategory(string name) => Pick(
        $"Restore the category “{name}” from the archive?",
        $"Вернуть категорию «{name}» из архива?");
    public string ConfirmDeleteCategory(string name) => Pick(
        $"Delete the category “{name}”? Its transactions stay, without a category.",
        $"Удалить категорию «{name}»? Операции останутся, но без категории.");

    // Recurring

    public string Recurring => Pick("Recurring payments", "Регулярные платежи");
    public string NewRecurring => Pick("New recurring payment", "Новый регулярный платёж");
    public string RecurringIntro => Pick(
        "Rent, salary, subscriptions, a loan's monthly payment: they are recorded by themselves on their day.",
        "Аренда, зарплата, подписки, платёж по кредиту — записываются сами в свой день.");
    public string FirstPayment => Pick("First payment", "Первый платёж");
    public string FirstPaymentHint(string pattern) => pattern switch
    {
        "Monthly" => Pick("Its day is the day of every payment.", "Его число — день каждого платежа."),
        "Yearly" => Pick("Every year on this day.", "Каждый год в этот день."),
        "Weekly" => Pick("Every week on this weekday.", "Каждую неделю в этот день недели."),
        _ => ""
    };
    public string Ends => Pick("Ends", "Окончание");
    public string EndsNever => Pick("Never — until stopped", "Никогда — пока не остановлю");
    public string EndsAfterCount => Pick("After a number of payments", "После числа платежей");
    public string EndsOnDate => Pick("On a date", "В дату");
    public string PaymentsInAll => Pick("Payments in all", "Всего платежей");
    public string PaymentsInAllHint => Pick("Counting those already made: a 30-month loan is 30.",
        "Вместе с уже сделанными: кредит на 30 месяцев — это 30.");
    public string LastPaymentDate => Pick("Last payment no later than", "Последний платёж не позже");
    public string PausedRule => Pick("Paused — records nothing", "На паузе — ничего не записывает");
    public string RecurringInactiveTitle => Pick("Paused and finished", "На паузе и завершённые");
    public string Next(DateOnly date) => Pick($"next {Date(date.ToDateTime(TimeOnly.MinValue))}", $"след. {Date(date.ToDateTime(TimeOnly.MinValue))}");
    public string PaymentsLeft(int left, int? total) => total is { } all
        ? Pick($"{left} of {all} left", $"осталось {left} из {all}")
        : Count(left, "payment left", "payments left", "платёж остался", "платежа осталось", "платежей осталось");
    public string UntilDate(DateOnly date) => Pick($"until {Date(date.ToDateTime(TimeOnly.MinValue))}", $"до {Date(date.ToDateTime(TimeOnly.MinValue))}");
    public string Finished => Pick("finished", "завершён");
    public string Paused => Pick("paused", "на паузе");
    public string PerMonthAbout(string amount) => Pick($"≈ {amount} a month", $"≈ {amount} в месяц");

    /// <summary>The label of "every N …" in the form.</summary>
    public string EveryN(string pattern) => pattern switch
    {
        "Yearly" => Pick("Every N years", "Раз в N лет"),
        "Weekly" => Pick("Every N weeks", "Раз в N недель"),
        _ => Pick("Every N months", "Раз в N месяцев")
    };

    /// <summary>"Monthly on the 15th", "Every 3 months on the 15th" / "Ежемесячно, 15-го", "Раз в 3 мес., 15-го".</summary>
    public string ScheduleLabel(string pattern, DateOnly start, int every = 1) => every > 1
        ? pattern switch
        {
            "Monthly" => Pick($"Every {every} months on the {Ordinal(start.Day)}", $"Раз в {every} мес., {start.Day}-го"),
            "Yearly" => Pick($"Every {every} years on {DayMonth(start.ToDateTime(TimeOnly.MinValue))}", $"Раз в {every} г., {DayMonth(start.ToDateTime(TimeOnly.MinValue))}"),
            "Weekly" => Pick($"Every {every} weeks on {start.DayOfWeek}", $"Раз в {every} нед., {WeekdayRu(start.DayOfWeek)}"),
            _ => PatternLabel(pattern)
        }
        : pattern switch
    {
        "Monthly" => Pick($"Monthly on the {Ordinal(start.Day)}", $"Ежемесячно, {start.Day}-го"),
        "Yearly" => Pick($"Yearly on {DayMonth(start.ToDateTime(TimeOnly.MinValue))}", $"Ежегодно, {DayMonth(start.ToDateTime(TimeOnly.MinValue))}"),
        "Weekly" => Pick($"Weekly on {start.DayOfWeek}", $"Еженедельно, {WeekdayRu(start.DayOfWeek)}"),
        _ => PatternLabel(pattern)
    };

    private static string Ordinal(int day) => day + ((day % 100) is 11 or 12 or 13 ? "th" : (day % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    private static string WeekdayRu(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "по понедельникам",
        DayOfWeek.Tuesday => "по вторникам",
        DayOfWeek.Wednesday => "по средам",
        DayOfWeek.Thursday => "по четвергам",
        DayOfWeek.Friday => "по пятницам",
        DayOfWeek.Saturday => "по субботам",
        _ => "по воскресеньям"
    };
    public string RecurringNotePlaceholder => Pick("For example, rent or salary", "Например, аренда или зарплата");
    public string Frequency => Pick("Frequency", "Периодичность");
    public string SortLabel => Pick("Sort", "Сортировка");
    public string Daily => Pick("Daily", "Ежедневно");
    public string Weekly => Pick("Weekly", "Еженедельно");
    public string Monthly => Pick("Monthly", "Ежемесячно");
    public string Yearly => Pick("Yearly", "Ежегодно");
    public string RunNow => Pick("Pay the next one now", "Оплатить следующий сейчас");
    public string ConfirmRunRecurring(string name) => Pick(
        $"Record the next payment of “{name}” now? The one after it stays on its own day.",
        $"Записать следующий платёж «{name}» сейчас? Платёж после него останется в свой день.");
    public string ConfirmDeleteRecurring(string name) => Pick(
        $"Delete the recurring transaction “{name}”? Transactions created so far stay.",
        $"Удалить повторяющуюся операцию «{name}»? Уже созданные операции останутся.");

    public string PatternLabel(string pattern) => pattern switch
    {
        "Daily" => Daily,
        "Weekly" => Weekly,
        "Monthly" => Monthly,
        "Yearly" => Yearly,
        _ => pattern
    };

    // Goals

    public string Goals => Pick("Goals", "Цели");
    public string NewGoal => Pick("New goal", "Новая цель");
    public string Until(DateTime date) => Pick($"by {Date(date)}", $"до {Date(date)}");
    public string AmountIn(string currency) => Pick($"Amount, {currency}", $"Сумма, {currency}");
    public string Contribute => Pick("➕ Add", "➕ Внести");
    public string GoalName => Pick("Goal name", "Название цели");
    public string GoalNamePlaceholder => Pick("For example, a new phone", "Например, новый телефон");
    public string TargetAmount => Pick("Target amount", "Целевая сумма");
    public string NewGoalCategory => Pick("New category for the goal", "Новая категория для цели");
    public string GoalFixedFields => Pick("The goal's currency and category can't change: contributions are recorded in them.",
        "Валюта и категория цели не меняются: уже внесённые взносы записаны в них.");
    public string GoalDate => Pick("Target date (optional)", "Дата цели (необязательно)");
    public string CreateGoal => Pick("Create goal", "Создать цель");
    public string ConfirmContribute(string amount, string goal) => Pick(
        $"Add {amount} to the goal “{goal}”? The contribution is recorded as income in the goal's category.",
        $"Внести {amount} в цель «{goal}»? Взнос будет записан как доход в категории цели.");
    public string ConfirmDeleteGoal(string name) => Pick(
        $"Delete the goal “{name}”? Contributions made so far stay in the history.",
        $"Удалить цель «{name}»? Уже внесённые взносы останутся в истории.");

    // Reserves (sinking funds)

    public string Reserves => Pick("Reserves for rare payments", "Резервы на редкие платежи");
    public string NewReserve => Pick("New reserve", "Новый резерв");
    public string ReservesHint => Pick(
        "Insurance once a year, a car service, a new laptop every three years: add them here and see how much to put aside each month so the money is ready when they come.",
        "Страховка раз в год, ТО машины, новый ноутбук раз в три года — добавьте их сюда и увидите, сколько откладывать каждый месяц, чтобы деньги были к сроку.");
    public string SetAsideThisMonth => Pick("Put aside this month:", "Отложить в этом месяце:");
    public string PutAsideThisMonth => Pick("this month:", "в этом месяце:");
    public string ReserveWhen(DateTime due, int months, bool replacement) => replacement
        ? Pick($"replace by {Date(due)} · lasts {months} mo", $"замена к {Date(due)} · служит {months} мес.")
        : Pick($"due {Date(due)} · every {months} mo", $"платёж {Date(due)} · раз в {months} мес.");
    public string ReserveStatus(string status, int daysLeft) => status switch
    {
        "funded" => Pick("✓ ready", "✓ собрано"),
        "due" => daysLeft < 0
            ? Pick("overdue", "срок прошёл")
            : Pick($"due in {daysLeft} days", $"через {daysLeft} дн."),
        "behind" => Pick("behind plan", "отстаёт от плана"),
        _ => Pick("on track", "по плану")
    };
    public string LiesIn(string account) => Pick($"Kept in: {account}", $"Лежит на: {account}");
    public string SetAside => Pick("Put aside", "Отложить");
    public string Paid => Pick("Paid", "Оплачено");
    public string PaidHint => Pick("Record the payment from the reserve: the typed amount, or the planned one",
        "Записать платёж из резерва: введённую сумму или плановую");
    public string NoTransfer => Pick("just mark", "просто отметить");
    public string FromAccount(string account) => Pick($"from {account}", $"с {account}");
    public string ConfirmPayReserve(string amount, string name) => Pick(
        $"Record the payment of {amount} for “{name}”? It goes to the history as an expense, and the next due date moves on.",
        $"Записать платёж {amount} за «{name}»? Он попадёт в историю как расход, а срок сдвинется на следующий период.");
    public string ConfirmDeleteReserve(string name) => Pick(
        $"Delete the reserve “{name}”? Payments already recorded stay in the history.",
        $"Удалить резерв «{name}»? Уже записанные платежи останутся в истории.");
    public string ReserveKind => Pick("What it is for", "На что резерв");
    public string ReservePayment => Pick("Payment", "Платёж");
    public string ReserveReplacement => Pick("Replacement", "Замена вещи");
    public string ReservePaymentHint => Pick("A bill that comes once in a while.", "Счёт, который приходит раз в несколько месяцев.");
    public string ReserveReplacementHint => Pick("A thing that wears out and will be bought again.", "Вещь, которая износится и её придётся покупать заново.");
    public string ReserveName => Pick("Name", "Название");
    public string ReservePaymentPlaceholder => Pick("Car insurance", "Страховка машины");
    public string ReserveReplacementPlaceholder => Pick("Laptop", "Ноутбук");
    public string PaymentAmount => Pick("Payment", "Сумма платежа");
    public string ReplacementPrice => Pick("Price of a new one", "Цена новой");
    public string EveryMonths => Pick("Every, months", "Раз в, месяцев");
    public string LastsMonths => Pick("Lasts, months", "Служит, месяцев");
    public string NextPayment => Pick("Next payment", "Следующий платёж");
    public string ReplaceBy => Pick("Replace by", "Заменить к");
    public string EvenShare(string amount) => Pick($"That's {amount} a month.", $"Это {amount} в месяц.");
    public string AlreadySaved => Pick("Already put aside", "Уже отложено");
    public string NewReserveCategory => Pick("New category with the reserve's name", "Новая категория с названием резерва");
    public string SavingsAccount => Pick("Savings account (optional)", "Счёт-копилка (необязательно)");
    public string NoSavingsAccount => Pick("Not kept separately", "Отдельно не храню");
    public string CreateReserve => Pick("Create reserve", "Создать резерв");
    public string EnterReserveName => Pick("Enter the reserve's name", "Введите название резерва");
    public string EnterReserveDate => Pick("Pick the date of the next payment", "Укажите дату следующего платежа");
    public string ErrorReserves => Pick("Couldn't save the reserve", "Не удалось сохранить резерв");

    // Budgets

    public string Budgets => Pick("Budgets", "Бюджеты");
    public string NewBudget => Pick("New budget", "Новый бюджет");
    public string OverallBudget => Pick("Overall", "Общий");
    public string OverallBudgetOption => Pick("Overall (all categories)", "Общий (без категории)");
    public string Exceeded => Pick("⚠️ Over budget!", "⚠️ Превышен!");
    public string Limit => Pick("Limit", "Лимит");
    public string From => Pick("From", "С");
    public string To => Pick("To", "По");
    public string CreateBudget => Pick("Create budget", "Создать бюджет");
    public string BudgetPeriod => Pick("Period", "Период");
    public string BudgetMonthly => Pick("Every month", "Каждый месяц");
    public string BudgetCustom => Pick("Own dates", "Свои даты");
    public string BudgetStartsMonth => Pick("Starts with", "Начиная с");
    public string BudgetEndsOptional => Pick("Last day (optional)", "Последний день (необязательно)");
    public string BudgetMonthlyHint => Pick("The limit starts again on the 1st of every month.", "Лимит начинается заново 1-го числа каждого месяца.");
    public string BudgetThisMonth(DateTime month) => Pick($"Monthly · {MonthTitle(month)}", $"Ежемесячно · {MonthTitle(month)}");
    public string BudgetsIntro => Pick("A limit for a category or for all spending: monthly, or for your own dates.",
        "Лимит на категорию или на все траты: ежемесячный или на свои даты.");
    public string ConfirmDeleteBudget(string name) => Pick($"Delete the budget “{name}”?", $"Удалить бюджет «{name}»?");

    // Transaction form and history

    public string RecordInto => Pick("Record into", "Куда записать");
    public string PersonalTransaction => Pick("👤 Personal transaction", "👤 Личная операция");
    public string DefaultWalletLabel => Pick("New entries go to", "Новые записи — в");
    public string DefaultWalletHint => Pick(
        "The bot and the add form use it. In the bot, start a message with “personal” or “shared” to choose for one entry.",
        "Его используют бот и форма добавления. В боте для одной записи начните сообщение со слова «лично» или «общее».");
    public string PersonalPlace => Pick("👤 Personal", "👤 Лично");
    public string WalletAlertsLabel => Pick("Other members' entries", "Записи других участников");
    public string WalletAlertsEach => Pick("🔔 A message for each", "🔔 Сообщение о каждой");
    public string WalletAlertsDigest => Pick("🌆 One summary in the evening", "🌆 Одна сводка вечером");
    public string WalletAlertsOff => Pick("🔕 No messages", "🔕 Без сообщений");
    public string ErrorChangeWalletAlerts => Pick("Couldn't change the notifications", "Не удалось изменить уведомления");
    public string ContextLabel => Pick("Whose entries to show", "Чьи записи показывать");
    public string Mine => Pick("Mine", "Мои");
    public string AnotherMember => Pick("Another member", "Другой участник");
    public string MembersEditAll => Pick("Members can fix and delete each other's entries", "Участники могут исправлять и удалять записи друг друга");
    public string ErrorWalletSettings => Pick("Couldn't change the wallet's settings", "Не удалось изменить настройки кошелька");
    public string NotePlaceholder => Pick("For example, lunch", "Например, обед");
    public string Saving => Pick("Saving…", "Сохраняем...");
    public string AddIncome => Pick("Add income", "Добавить доход");
    public string AddExpense => Pick("Add expense", "Добавить расход");
    public string EditIncome => Pick("Edit income", "Редактировать доход");
    public string EditExpense => Pick("Edit expense", "Редактировать расход");
    public string History => Pick("History", "История");
    public string Refresh => Pick("Refresh", "Обновить");
    public string HistoryEmpty => Pick("Add your first transaction with the + button or send an amount to the bot.",
        "Добавьте первую операцию кнопкой + или отправьте сумму боту.");
    public string NothingFound => Pick("Nothing found", "Ничего не найдено");

    // Sections

    public string Sections => Pick("Sections", "Разделы");
    public string Charts => Pick("Charts", "Графики");
    public string Home => Pick("Home", "Главная");
    public string More => Pick("More", "Ещё");
    public string Actions => Pick("Actions", "Действия");
    public string AddEntry => Pick("Add an entry", "Добавить запись");
    public string NewEntry => Pick("New entry", "Новая запись");

    /// <summary>A day in the history: "Today", "Yesterday", or "Wednesday, 16 Dec".</summary>
    public string DayHeading(DateOnly day, DateOnly today)
    {
        if (day == today)
            return Pick("Today", "Сегодня");
        if (day == today.AddDays(-1))
            return Pick("Yesterday", "Вчера");

        var date = day.ToDateTime(TimeOnly.MinValue);
        var weekday = IsRussian ? WeekdaysRu[(int)date.DayOfWeek] : WeekdaysEn[(int)date.DayOfWeek];
        var text = $"{weekday}, {DayMonth(date)}";
        return day.Year == today.Year ? text : $"{text} {day.Year}";
    }

    private static readonly string[] WeekdaysEn = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];
    private static readonly string[] WeekdaysRu = ["Воскресенье", "Понедельник", "Вторник", "Среда", "Четверг", "Пятница", "Суббота"];

    /// <summary>Hint under a chart: tap a point to see its value.</summary>
    public string TapForValue => Pick("Tap the chart for a month's value", "Нажмите на график, чтобы увидеть значение");

    // Usage statistics (developer only)

    public string Stats => Pick("Stats", "Статистика");
    public string StatsLoadError => Pick("Couldn't load the statistics.", "Не удалось загрузить статистику.");
    public string StatsUsers => Pick("Users", "Пользователи");
    public string StatsNewIn(int days) => Pick($"new in {days} days", $"новых за {days} дн.");
    public string StatsActiveToday => Pick("Active today", "Активны сегодня");
    public string StatsActive7 => Pick("Active in 7 days", "Активны за 7 дней");
    public string StatsActive30 => Pick("Active in 30 days", "Активны за 30 дней");
    public string StatsStickiness => Pick("of monthly users come back within a week", "месячной аудитории заходят каждую неделю");
    public string StatsEntries30 => Pick("Entries in 30 days", "Записей за 30 дней");
    public string StatsEntriesTotal(int total) => Pick($"{total} in total", $"всего {total}");
    public string StatsActivePerDay => Pick("Active users per day", "Активные пользователи по дням");
    public string StatsEntriesPerDay => Pick("Entries per day", "Записи по дням");
    public string Max => Pick("max", "макс.");
    public string Retry => Pick("Try again", "Повторить");
    public string StatsChannels => Pick("Where people work (30 days)", "Где работают (30 дней)");
    public string StatsChannelApp => Pick("Mini App", "Mini App");
    public string StatsChannelBot => Pick("Bot chat", "Чат с ботом");
    public string StatsEntrySources => Pick("Entries by source (30 days)", "Записи по источнику (30 дней)");
    public string StatsSource(string key) => key switch
    {
        "app" => Pick("Mini App", "Mini App"),
        "bot" => Pick("Bot chat", "Чат с ботом"),
        "recurring" => Pick("Recurring rules", "Регулярные"),
        "import" => Pick("Import", "Импорт"),
        _ => Pick("Before tracking", "До учёта источника")
    };
    public string StatsRetention => Pick("Weekly cohorts: who came back", "Недельные когорты: кто вернулся");
    public string StatsCohortWeek => Pick("Signed up", "Пришли");
    public string StatsCohortUsers => Pick("Users", "Людей");
    public string StatsWeekN(int n) => Pick($"W{n}", $"Н{n}");
    public string StatsRetentionHint => Pick("Share of each week's newcomers active N weeks later.", "Доля пришедших за неделю, кто был активен через N недель.");
    public string StatsFeatures => Pick("Features in use (users)", "Чем пользуются (людей)");
    public string StatsFeature(string key) => key switch
    {
        "wallets" => Pick("Shared wallets", "Общие кошельки"),
        "accounts" => Pick("Accounts", "Счета"),
        "budgets" => Pick("Budgets", "Бюджеты"),
        "goals" => Pick("Goals", "Цели"),
        "reserves" => Pick("Reserves", "Резервы"),
        "recurring" => Pick("Recurring", "Регулярные"),
        "tags" => Pick("Tags", "Теги"),
        "10+ entries" => Pick("10+ entries", "10+ записей"),
        _ => key
    };
    public string StatsWallets => Pick("Wallets", "Кошельки");
    public string StatsWalletsLine(int wallets, int shared, int families) => Pick(
        $"{wallets} wallets, {shared} with several members, {families} of them active this week",
        $"{wallets} кошельков, {shared} с несколькими участниками, {families} из них активны на этой неделе");
    public string StatsAudience => Pick("Audience", "Аудитория");
    public string StatsLanguages => Pick("Languages", "Языки");
    public string StatsCurrencies => Pick("Display currencies", "Валюты отображения");
    public string StatsFeedback(int count) => Pick($"Feature suggestions in 30 days: {count}", $"Предложений за 30 дней: {count}");
    public string StatsGenerated(DateTime at) => Pick($"Updated {at:HH:mm} UTC", $"Обновлено в {at:HH:mm} UTC");
    public string Planning => Pick("Planning", "Планы");

    // Capital

    public string Capital => Pick("Capital", "Капитал");
    public string CapitalIntro => Pick(
        "Add what you own (a flat, a car, investments) and what you owe (a mortgage, loans): the net worth is the money in accounts plus assets minus debts, and its history builds up month by month.",
        "Добавьте, что у вас есть (квартира, машина, вложения) и что вы должны (ипотека, кредиты): чистый капитал — это деньги на счетах плюс активы минус долги, а его история копится по месяцам.");
    public string NewAsset => Pick("New asset", "Новый актив");
    public string NewLiability => Pick("New debt: mortgage, loan", "Новый долг: ипотека, кредит");
    public string NetWorth => Pick("Net worth", "Чистый капитал");
    public string NetWorthByMonth => Pick("Net worth by month", "Капитал по месяцам");
    public string InAccounts => Pick("In accounts", "На счетах");
    public string AssetsTitle => Pick("Assets", "Активы");
    public string LiabilitiesTitle => Pick("Debts", "Обязательства");
    public string DebtPaymentsAMonth(string amount, string currency) => Pick(
        $"Debt payments: {amount} {currency} a month — they are in the plan.",
        $"Платежи по долгам: {amount} {currency} в месяц — они уже в плане.");
    public string AssetNamePlaceholder => Pick("Flat on Abovyan St.", "Квартира на Абовяна");
    public string AssetKindLabel(string kind) => kind switch
    {
        "realestate" => Pick("Real estate", "Недвижимость"),
        "vehicle" => Pick("Vehicle", "Транспорт"),
        "investment" => Pick("Investments", "Вложения"),
        "valuables" => Pick("Valuables", "Ценности"),
        _ => Pick("Other", "Другое")
    };
    public string WorthNow => Pick("Worth now", "Стоит сейчас");
    public string WorthNowIn(string currency) => Pick($"Worth now, {currency}", $"Стоит сейчас, {currency}");
    public string ValuedOn(DateOnly date) => Pick($"valued {Date(date.ToDateTime(TimeOnly.MinValue))}", $"оценка {Date(date.ToDateTime(TimeOnly.MinValue))}");
    public string UpdateValue => Pick("Update the value", "Обновить оценку");
    public string AssetArchived => Pick("Sold or written off: out of the net worth", "Продан или списан: не входит в капитал");

    // Securities held by ticker
    public string Ticker => Pick("Moscow Exchange ticker", "Тикер на Мосбирже");
    public string TickerHint => Pick("SBER, SU26238RMFS4, TMOS — the price will update by itself. Leave empty to value it by hand.",
        "SBER, SU26238RMFS4, TMOS — цена будет обновляться сама. Оставьте пустым, чтобы оценивать вручную.");
    public string FindTicker => Pick("Find", "Найти");
    public string SecurityFound(string name, string price, string currency, string market) =>
        Pick($"{name}: {price} {currency} per {(market == "bonds" ? "bond" : "unit")}", $"{name}: {price} {currency} за {(market == "bonds" ? "облигацию" : "бумагу")}");
    public string Units => Pick("Units", "Количество, шт.");
    public string CostOfUnits => Pick("Paid in all (empty — today's value)", "Заплачено всего (пусто — по текущей цене)");
    public string HoldingLine(string ticker, string quantity, string? price, string currency) =>
        price is null ? $"{ticker} · {quantity} {Pick("units", "шт.")}" : $"{ticker} · {quantity} × {price} {currency}";
    public string Gain(string sign, string amount, string? percent) =>
        Pick($"{sign}{amount}{(percent is null ? "" : $" ({sign}{percent}%)")} since bought", $"{sign}{amount}{(percent is null ? "" : $" ({sign}{percent}%)")} с покупки");
    public string NextPayout(bool coupon, DateOnly date, string amount, string currency) => Pick(
        $"{(coupon ? "Coupon" : "Dividends")} on {Date(date.ToDateTime(TimeOnly.MinValue))}: ≈ {amount} {currency}",
        $"{(coupon ? "Купон" : "Дивиденды")} {Date(date.ToDateTime(TimeOnly.MinValue))}: ≈ {amount} {currency}");
    public string BuyOrSell => Pick("Buy or sell", "Купить или продать");
    public string Buy => Pick("Bought", "Купил");
    public string Sell => Pick("Sold", "Продал");
    public string AmountInAll(string currency) => Pick($"For how much in all, {currency}", $"На какую сумму всего, {currency}");
    public string MoneyAccount => Pick("Account", "Счёт");
    public string RecordIncome => Pick("Record a dividend, coupon or rent", "Отметить дивиденды, купон или аренду");
    public string IncomeArrived(string currency) => Pick($"What arrived after tax, {currency}", $"Пришло после налога, {currency}");
    public string RealizedGain(string sign, string amount, string currency) =>
        Pick($"Sale result: {sign}{amount} {currency}", $"Результат продажи: {sign}{amount} {currency}");
    public string LiabilityNamePlaceholder => Pick("Mortgage at Ameriabank", "Ипотека в Америабанке");
    public string LiabilityKindLabel(string kind) => kind switch
    {
        "mortgage" => Pick("Mortgage", "Ипотека"),
        "loan" => Pick("Loan", "Кредит"),
        "creditcard" => Pick("Credit card", "Кредитная карта"),
        _ => Pick("Other debt", "Другой долг")
    };
    public string AnnualRate => Pick("Rate, % a year", "Ставка, % годовых");
    public string Borrowed => Pick("Borrowed", "Сумма кредита");
    public string TermMonths => Pick("Term, months", "Срок, месяцев");
    public string MonthlyPayment => Pick("Monthly payment", "Ежемесячный платёж");
    public string MonthlyPaymentOptional => Pick("Monthly payment (optional)", "Платёж в месяц (необязательно)");
    public string OwedNow => Pick("Owed now", "Остаток долга");
    public string OwedNowOptional => Pick("Owed now (optional)", "Остаток сейчас (необязательно)");
    public string LiabilityFormHint => Pick(
        "Leave the payment empty to count it as an annuity; leave the balance empty to count it from the payments already made.",
        "Без платежа он посчитается как аннуитетный; без остатка — по уже прошедшим платежам.");
    public string LiabilityEditHint => Pick(
        "The balance from the bank: the payment stays and the number of payments left is recounted.",
        "Остаток из банка: платёж останется, число оставшихся платежей пересчитается.");
    public string AddPaymentToPlan => Pick("Add the monthly payment to the regular payments", "Добавить ежемесячный платёж в регулярные платежи");
    public string PaidFrom => Pick("Paid from", "Списывать со счёта");
    public string LiabilityClosedLabel => Pick("Repaid: out of the net worth, payments stop", "Погашен: не входит в капитал, платежи остановятся");
    public string RepayEarly => Pick("Repay early", "Погасить досрочно");
    public string ShorterTerm => Pick("Shorter term", "Сократить срок");
    public string LowerPayment => Pick("Lower payment", "Уменьшить платёж");
    public string PaymentSchedule => Pick("Schedule", "График");
    public string InterestLeft(string amount, string currency) => Pick($"Interest still to pay: {amount} {currency}", $"Ещё заплатить процентов: {amount} {currency}");
    public string DateLabel => Pick("Date", "Дата");
    public string Payment => Pick("Payment", "Платёж");
    public string Interest => Pick("Interest", "Проценты");
    public string OwedAfter => Pick("Owed after", "Остаток");
    public string ShowAll => Pick("Show all", "Показать все");
    public string PerMonth(string amount, string currency) => Pick($"{amount} {currency}/month", $"{amount} {currency}/мес");
    public string ConfirmDeleteAsset(string name) => Pick($"Delete the asset “{name}” and its valuations?", $"Удалить актив «{name}» и его оценки?");
    public string ConfirmDeleteLiability(string name) => Pick(
        $"Delete the debt “{name}” and its regular payment? Payments already recorded stay.",
        $"Удалить долг «{name}» и его регулярный платёж? Уже записанные платежи останутся.");
    public string McpAccess => Pick("Access for AI assistants (MCP)", "Доступ для ИИ-ассистентов (MCP)");
    public string CreateToken => Pick("Create a token", "Создать токен");
    public string Copy => Pick("Copy", "Скопировать");
    public string McpIntro => Pick(
        "Connect Claude or another MCP client: it can read and change everything here as you — transactions, accounts, capital, plans, reports, reconciliation. Make a token for each program and revoke it when you no longer need it.",
        "Подключите Claude или другой MCP-клиент: он сможет читать и менять всё здесь от вашего имени — операции, счета, капитал, планы, отчёты, сверку. Сделайте отдельный токен для каждой программы и отзовите, когда он больше не нужен.");
    public string SmsAutomationTitle => Pick("Record bank SMS automatically", "Записывать SMS банка автоматически");
    public string SmsAutomationHint => Pick(
        "On iPhone: a Shortcuts automation “When I get a message from the bank” → “Get contents of URL” with this request. On Android: MacroDroid or Tasker, “SMS received” → HTTP request. The entry goes to the account with the card's last digits, a duplicate is skipped, and the bot tells you what was recorded. Or just forward the SMS to the bot.",
        "На iPhone: автоматизация в «Командах» «Когда получаю сообщение от банка» → «Получить содержимое URL» с этим запросом. На Android: MacroDroid или Tasker, «Получено SMS» → HTTP-запрос. Запись попадёт на счёт с последними цифрами карты, дубль пропустится, а бот напишет, что записано. Или просто перешлите SMS боту.");
    public string StatsFunnel => Pick("How far people get", "Докуда доходят");
    public string StatsFunnelStep(string step) => step == "signup" ? Pick("Signed up", "Пришли") : OnboardingStep(step);

    public string DemoBanner => Pick(
        "Demo: a made-up household, rebuilt every day. Look around — nothing here can be changed.",
        "Демо: выдуманная семья, данные обновляются каждый день. Смотрите всё — менять здесь ничего нельзя.");
    public string DemoOpenBot => Pick("Keep your own", "Вести свои");
    public string GoalsEmptyHint => Pick(
        "Saving up for something? Add a goal (+) and put money towards it: the bar shows how far there is to go.",
        "Копите на что-то? Добавьте цель (+) и откладывайте в неё — полоска покажет, сколько осталось.");
    public string DemoUnavailableTitle => Pick("The demo is switched off right now", "Демо сейчас выключено");
    public string DemoUnavailableText => Pick(
        "The server isn't showing the made-up household at the moment. Open the bot to keep your own finances.",
        "Сервер сейчас не показывает выдуманную семью. Откройте бота, чтобы вести свои финансы.");
    public string SignInNeededTitle => Pick("Open the app from the bot", "Откройте приложение из бота");
    public string SignInNeededText => Pick(
        "The app knows who you are through Telegram. Open it with the bot's button, or look around the demo.",
        "Приложение узнаёт вас через Telegram. Откройте его кнопкой в боте или посмотрите демо.");
    public string OpenBot => Pick("Open the bot", "Открыть бота");
    public string TryDemo => Pick("Try the demo", "Посмотреть демо");

    // Splitting a wallet's spending
    public string SplitTitle => Pick("Who owes whom", "Кто кому должен");
    public string SplitOffHint => Pick(
        "Off: one shared pot, nobody counts. Turn it on to split spending by shares and see who owes whom.",
        "Выключено: общий котёл, никто не считает. Включите, чтобы делить траты по долям и видеть, кто кому должен.");
    public string SplitSince(DateOnly? since, string total, string currency) => since is { } d
        ? Pick($"Since {Date(d.ToDateTime(TimeOnly.MinValue))}: {total} {currency} of shared spending", $"С {Date(d.ToDateTime(TimeOnly.MinValue))}: общих трат на {total} {currency}")
        : Pick($"Shared spending: {total} {currency}", $"Общих трат: {total} {currency}");
    public string SplitPaidShare(string paid, string share) => Pick($"paid {paid}, share {share}", $"заплатил(а) {paid}, доля {share}");
    public string SplitEven => Pick("All square ✅", "Все в расчёте ✅");
    public string SplitPays(string from, string to, string amount, string currency) => $"{from} → {to}: {amount} {currency}";
    public string SplitMarkPaid => Pick("Paid back", "Вернул(а)");
    public string SplitHistory(int count) => Pick($"Paid back: {count}", $"Возвраты: {count}");
    public string SplitEnable => Pick("Split spending between members", "Делить траты между участниками");
    public string SplitShares => Pick("Shares (1 and 1 = halves, 3 and 2 = 60/40):", "Доли (1 и 1 = пополам, 3 и 2 = 60/40):");

    // First steps
    public string OnboardingTitle => Pick("First steps", "Первые шаги");
    public string OnboardingProgress(int done, int all) => Pick($"{done} of {all}", $"{done} из {all}");
    public string OnboardingHide => Pick("Hide the checklist", "Скрыть список");
    public string OnboardingGo => Pick("Go", "Перейти");
    public string OnboardingStep(string step) => step switch
    {
        "entry" => Pick("Record an expense", "Записать трату"),
        "accounts" => Pick("Say where your money is", "Указать, где лежат деньги"),
        "plan" => Pick("Plan regular payments or a budget", "Запланировать платежи или бюджет"),
        "capture" => Pick("Let the bank's messages record themselves", "Подключить автосбор трат"),
        "capital" => Pick("Add what you own and owe", "Добавить имущество и долги"),
        _ => step
    };
    public string OnboardingStepHint(string step) => step switch
    {
        "entry" => Pick("Here, or send “1500 coffee” to the bot.", "Здесь или отправьте боту «1500 кофе»."),
        "accounts" => Pick("Cards, cash, deposits with today's balances.", "Карты, наличные, вклады с сегодняшними остатками."),
        "plan" => Pick("Rent, a loan, subscriptions record themselves on their day.", "Аренда, кредит, подписки запишутся сами в свой день."),
        "capture" => Pick("Forward a bank SMS to the bot, or set up SMS / Apple Pay automation.", "Перешлите SMS банка боту или настройте автоматизацию SMS / Apple Pay."),
        "capital" => Pick("A flat, a car, shares by ticker, a mortgage — your net worth.", "Квартира, машина, акции по тикеру, ипотека — ваш капитал."),
        _ => ""
    };

    public string ApplePayTitle => Pick("Record Apple Pay payments automatically (iPhone)", "Записывать оплаты Apple Pay автоматически (iPhone)");
    public IReadOnlyList<string> ApplePaySteps => IsRussian
        ? [
            "Создайте токен выше и скопируйте его.",
            "«Команды» → «Автоматизация» → «+» → «Транзакция»: выберите карты, «Запускать сразу».",
            "Действие «Получить содержимое URL»: метод POST, заголовок Authorization «Bearer ваш_токен», тело JSON с полями ниже — подставьте переменные «Сумма», «Продавец» и «Карта или пропуск».",
            "Готово: после каждой оплаты телефоном бот напишет, что записано, с категорией, как у этого магазина в прошлый раз. Карта найдёт счёт по названию или последним цифрам."
        ]
        : [
            "Create a token above and copy it.",
            "Shortcuts → Automation → + → Transaction: pick your cards, “Run Immediately”.",
            "Add “Get Contents of URL”: method POST, header Authorization “Bearer your_token”, a JSON body with the fields below — insert the Amount, Merchant and Card or Pass variables.",
            "Done: after each phone payment the bot tells you what was recorded, with the category this merchant had last time. The card finds its account by name or last digits."
        ];
    public string ApplePayAmount => Pick("Amount", "Сумма");
    public string ApplePayMerchant => Pick("Merchant", "Продавец");
    public string ApplePayCard => Pick("Card or Pass", "Карта или пропуск");
    public string McpServerUrl => Pick("MCP server address", "Адрес MCP-сервера");
    public string TokenName => Pick("What it is for", "Для чего");
    public string Create => Pick("Create", "Создать");
    public string TokenShownOnce => Pick("Your token — copy it now, it is shown only once", "Ваш токен — скопируйте сейчас, он показывается один раз");
    public string UsedOn(DateTime when) => Pick($"used {Date(when)}", $"использован {Date(when)}");
    public string NeverUsed => Pick("not used yet", "ещё не использовался");
    public string Revoke => Pick("Revoke", "Отозвать");
    public string ConfirmRevokeToken(string name) => Pick($"Revoke “{name}”? Programs using it lose access at once.",
        $"Отозвать «{name}»? Программы с ним сразу потеряют доступ.");
    public string ErrorTokens => Pick("Couldn't change access tokens", "Не удалось изменить токены доступа");
    public string CardLastDigits => Pick("Card's last 4 digits (optional)", "Последние 4 цифры карты (необязательно)");
    public string CardLastDigitsHint => Pick("Bank messages about this card, forwarded to the bot, are recorded to this account.",
        "Сообщения банка об этой карте, пересланные боту, запишутся на этот счёт.");
    public string ErrorLoadAccounts => Pick("Couldn't load the account's balances", "Не удалось загрузить остатки счёта");
    public string BalanceHistory => Pick("Balance over time", "Остаток по дням");
    public string BalanceOnDate => Pick("Balance at the end of", "Остаток на конец дня");
    public string MinMax(string min, string max, string currency) => Pick($"{min} – {max} {currency}", $"{min} – {max} {currency}");
    public string Reports => Pick("Reports", "Отчёты");
    public string ReportPeriod => Pick("Period", "Период");
    public string MonthsShort(int months) => Pick($"{months} mo", $"{months} мес");
    public string AverageIncome => Pick("Income a month", "Доход в месяц");
    public string AverageExpense => Pick("Spending a month", "Траты в месяц");
    public string SavingsRateLabel => Pick("Kept", "Норма сбережений");
    public string Runway(double months) => Pick(
        $"The money in accounts would last {Number(months, "0.#")} months at the usual spending.",
        $"Денег на счетах хватит на {Number(months, "0.#")} мес. при обычных тратах.");
    public string ByMonth => Pick("By month", "По месяцам");
    public string KeptByMonth => Pick("Kept each month", "Остаток каждого месяца");
    public string MonthLabel => Pick("Month", "Месяц");
    public string IncomeShort => Pick("Income", "Доходы");
    public string ExpenseShort => Pick("Spent", "Расходы");
    public string Kept => Pick("Kept", "Осталось");
    public string WhereItGoes => Pick("Where it goes", "Куда уходят деньги");
    public string PlanVsActual => Pick("Plan and fact this month", "План и факт в этом месяце");
    public string WhatItIsMadeOf => Pick("What it is made of", "Из чего состоит");
    public string StructureLabel(string key) => key switch
    {
        "cash" => "💵 " + KindCash,
        "card" => "💳 " + KindCard,
        "deposit" => "🏦 " + KindDeposit,
        "debt" => Pick("➖ Debts", "➖ Долги"),
        "realestate" or "vehicle" or "investment" or "valuables" => AssetKindLabel(key),
        _ => KindOther
    };
    public string Forecast => Pick("The next 12 months", "Прогноз на 12 месяцев");
    public string ForecastBalance => Pick("Money in accounts, expected", "Деньги на счетах, ожидается");
    public string ForecastHint => Pick(
        "Regular income and payments on their days, plus the average spending and income outside them over the complete months. “Free” leaves out what reserves hold.",
        "Регулярные доходы и платежи в свои дни плюс средние траты и доходы вне плана за полные месяцы. «Свободно» — без денег, отложенных в резервы.");
    public string Free => Pick("Free", "Свободно");
    public string ErrorLoadReports => Pick("Couldn't load the reports", "Не удалось загрузить отчёты");
    public string ReportsInBot => Pick("Reports in the bot", "Отчёты в боте");
    public string WeeklyReportOption => Pick("Weekly — on Sundays", "Еженедельный — по воскресеньям");
    public string MonthlyReportOption => Pick("Monthly — on the 1st, with a reconciliation reminder", "Ежемесячный — 1-го числа, с напоминанием о сверке");
    public string ReportsHint => Pick("The full reports are on the Reports tab at any time.", "Подробные отчёты всегда на вкладке «Отчёты».");
    public string ErrorChangeReports => Pick("Couldn't change the reports", "Не удалось изменить отчёты");
    public string ReconcileTitle => Pick("Reconciliation", "Сверка");
    public string ReconcileOpen => Pick("Check balances and plans", "Сверить балансы и планы");
    public string ReconcileIntro => Pick(
        "Change only what differs from reality: a balance from the bank, what the flat is worth, a new insurance price. The rest stays as it is.",
        "Поменяйте только то, что расходится с реальностью: остаток из банка, оценку квартиры, новую цену страховки. Остальное останется как есть.");
    public string LastReconciled(DateTime when) => Pick($"Last reconciled {Date(when)}.", $"Последняя сверка — {Date(when)}.");
    public string MoneyElsewhere => Pick("Money not in any account yet", "Деньги, которых ещё нет в счетах");
    public string ReconcileDebtsHint => Pick("Owed now and the monthly payment, as the bank shows them.", "Остаток долга и платёж в месяц — как в банке.");
    public string ReconcileReservesHint => Pick("The payment's size and what is already set aside.", "Размер платежа и сколько уже отложено.");
    public string ReservePaymentAmount => Pick("Payment", "Платёж");
    public string ReserveSavedAmount => Pick("Set aside", "Отложено");
    public string NothingChangedSave => Pick("All correct — mark as checked", "Всё верно — отметить сверку");
    public string SaveChanges(int count) => Pick($"Save {count} change{(count == 1 ? "" : "s")}", $"Сохранить изменения: {count}");
    public string ErrorReconcile => Pick("Couldn't save the reconciliation", "Не удалось сохранить сверку");
    public string EnterName => Pick("Enter a name", "Введите название");
    public string ErrorCapital => Pick("Couldn't save", "Не удалось сохранить");
    public string ErrorLoadCapital => Pick("Couldn't load the capital", "Не удалось загрузить капитал");

    // Accounts

    public string Accounts => Pick("Accounts", "Счета");
    public string NewAccount => Pick("New account", "Новый счёт");
    public string CreateAccount => Pick("Add account", "Добавить счёт");
    public string AccountsIntro => Pick(
        "Add where your money is — cash, cards, deposits — and pick the account when recording: the balances follow. Transfers between accounts and currency exchange aren't counted as spending.",
        "Добавьте, где лежат деньги — наличные, карты, вклады — и выбирайте счёт при записи: остатки будут считаться сами. Переводы между счетами и обмен валюты не считаются тратами.");
    public string TotalBalance => Pick("Total", "Всего");
    public string AccountKind => Pick("Kind", "Вид");
    public string KindCash => Pick("Cash", "Наличные");
    public string KindCard => Pick("Card", "Карта");
    public string KindDeposit => Pick("Deposit", "Вклад");
    public string KindOther => Pick("Other", "Другое");
    public string AccountNamePlaceholder => Pick("Ameriabank card", "Карта Америабанка");
    public string OpeningBalance => Pick("Balance before the first entry", "Остаток до первой записи");
    public string ArchiveAccount => Pick("Archived: hidden from forms and the total", "В архиве: скрыт из форм и из итога");
    public string Reconcile => Pick("Reconcile with the bank", "Сверить с банком");
    public string ActualBalance(string currency) => Pick($"What the bank shows, {currency}", $"Сколько показывает банк, {currency}");
    public string ReconcileHint => Pick("The difference is recorded as a correction, not as spending.",
        "Разница запишется как корректировка, а не как трата.");
    public string NewTransfer => Pick("Transfer between accounts", "Перевод между счетами");
    public string TransferFrom => Pick("From", "Откуда");
    public string TransferTo => Pick("To", "Куда");
    public string Received(string currency) => Pick($"Received, {currency}", $"Получено, {currency}");
    public string ExchangeHint => Pick("Leave “Received” at 0 to use the central bank's rate of the day.",
        "Оставьте «Получено» равным 0 — посчитаем по курсу ЦБ на сегодня.");
    public string Transfer => Pick("Transfer", "Перевести");
    public string RecentTransfers => Pick("Transfers and corrections", "Переводы и корректировки");
    public string ConfirmDeleteAccountOf(string name) => Pick(
        $"Delete the account “{name}”? Its entries stay, without an account.",
        $"Удалить счёт «{name}»? Операции останутся, но без счёта.");
    public string ConfirmDeleteTransfer => Pick("Delete this transfer?", "Удалить этот перевод?");
    public string AccountLabel => Pick("Account", "Счёт");
    public string NoAccount => Pick("— not specified", "— не указан");
    public string DefaultAccountLabel => Pick("Default account", "Счёт по умолчанию");
    public string DefaultAccountHint => Pick("New entries from the bot and the add form are recorded to it.",
        "На него записываются новые операции из бота и формы добавления.");
    public string ErrorAccounts => Pick("Couldn't save the account", "Не удалось сохранить счёт");
    public string ErrorTransfer => Pick("Couldn't make the transfer", "Не удалось сделать перевод");
    public string Manage => Pick("Manage", "Управление");
    public string NoChartData => Pick("No expenses in this period", "Нет расходов за этот период");
    public string NoChartDataHint => Pick("Pick another period above or add an expense.",
        "Выберите другой период выше или добавьте расход.");
    public string ShowMore => Pick("Show more", "Показать ещё");
    public string ChangeSearch => Pick("Try different search settings.", "Попробуйте изменить параметры поиска.");
    public string SharedWallet => Pick("shared wallet", "общий кошелёк");
    public string ConfirmDeleteTransaction(string name) => Pick(
        $"Delete the transaction “{name}”? This cannot be undone.",
        $"Удалить операцию «{name}»? Это действие нельзя отменить.");

    // Search and filters

    public string SearchPlaceholder => Pick("Search notes or categories…", "Поиск по заметке или категории...");
    public string AllCategories => Pick("All categories", "Все категории");
    public string TagsLabel => Pick("Tags:", "Теги:");
    public string ClearTags => Pick("Clear tags", "Сбросить теги");
    public string Clear => Pick("Clear", "Сбросить");
    public string NewestFirst => Pick("Newest first", "Сначала новые");
    public string OldestFirst => Pick("Oldest first", "Сначала старые");
    public string AmountDesc => Pick("Amount ↓", "По сумме ↓");
    public string AmountAsc => Pick("Amount ↑", "По сумме ↑");
    public string CategoryAz => Pick("Category A–Z", "По категории А-Я");
    public string CategoryZa => Pick("Category Z–A", "По категории Я-А");

    // Tags

    public string Tags => Pick("Tags", "Теги");
    public string NewTag => Pick("New tag", "Новый тег");
    public string TagPlaceholder => Pick("For example, vacation", "Например, отпуск");
    public string ChangeColor => Pick("Change colour", "Сменить цвет");
    public string AddTag => Pick("Add tag", "Добавить тег");
    public string SaveTag => Pick("Save tag", "Сохранить тег");
    public string EditTag => Pick("Edit tag", "Изменить тег");
    public string DeleteTag => Pick("Delete tag", "Удалить тег");
    public string ConfirmDeleteTag(string name) => Pick(
        $"Delete the tag “{name}”? This cannot be undone.",
        $"Удалить тег «{name}»? Это действие нельзя отменить.");

    // Shared wallets

    public string Wallets => Pick("Shared wallets", "Общие кошельки");
    public string CreateWallet => Pick("Create wallet", "Создать кошелёк");
    public string JoinByCode => Pick("Join with a code", "Присоединиться по коду");
    public string WalletNamePlaceholder => Pick("For example, family", "Например, семья");
    public string InviteCode => Pick("Invite code", "Код приглашения");
    public string Join => Pick("Join", "Присоединиться");
    public string WalletsIntro => Pick(
        "A shared wallet is for a family, a couple or flatmates: every member sees the transactions recorded into it, and the summary shows who spent what. Create a wallet (+) or join with a code (🔑).",
        "Общий кошелёк — для семьи, пары или соседей: операции, записанные в него, видят все участники, а сводка показывает, кто сколько потратил. Создайте кошелёк (+) или войдите по коду (🔑).");
    public string Members(int n) => Count(n, "member", "members", "участник", "участника", "участников");
    public string YouOwn => Pick("you own it", "вы владелец");
    public string YouAreMember => Pick("you're a member", "вы участник");
    public string Hide => Pick("Hide", "Скрыть");
    public string Open => Pick("Open", "Открыть");
    public string ThisMonthColon => Pick("This month:", "Этот месяц:");
    public string WalletApproximateRates => Pick("Rates are approximate: no fresh central bank rates yet.",
        "Курсы приблизительные: свежих курсов ЦБ пока нет.");
    public string MembersTitle => Pick("Members", "Участники");
    public string YouSuffix => Pick(" (you)", " (вы)");
    public string OwnerSuffix => Pick(" · owner", " · владелец");
    public string RemoveMember => Pick("Remove", "Исключить");
    public string ExpensesByCategory => Pick("Spending by category", "Расходы по категориям");
    public string Invitation => Pick("Invitation", "Приглашение");
    public string CodeLabel => Pick("Code:", "Код:");
    public string NewCodeHint => Pick("Change the code — old links stop working", "Сменить код — старые ссылки перестанут работать");
    public string NewCode => Pick("🔄 New code", "🔄 Новый код");
    public string InviteLinkLabel => Pick("Invite link:", "Ссылка для приглашения:");
    public string SendCodeBefore => Pick("Send the code: it's entered here (🔑) or sent to the bot as", "Отправьте код: его вводят здесь (🔑) или пишут боту");
    public string LatestTransactions => Pick("Latest transactions", "Последние операции");
    public string WalletEmpty => Pick("Nothing here yet. To record a transaction here, pick the wallet in the add form.",
        "Пока пусто. Чтобы записать операцию сюда, выберите кошелёк в форме добавления.");
    public string DeleteWallet => Pick("Delete wallet", "Удалить кошелёк");
    public string LeaveWallet => Pick("Leave wallet", "Выйти из кошелька");
    public string ConfirmRegenerate(string wallet) => Pick(
        $"Change the code of “{wallet}”? Old invitations stop working.",
        $"Сменить код кошелька «{wallet}»? Старые приглашения перестанут работать.");
    public string ConfirmRemoveMember(string member, string wallet) => Pick(
        $"Remove {member} from “{wallet}”? Their transactions stay with them as personal ones.",
        $"Исключить {member} из «{wallet}»? Его операции останутся у него как личные.");
    public string ConfirmLeave(string wallet) => Pick(
        $"Leave “{wallet}”? Your transactions in it become personal.",
        $"Выйти из «{wallet}»? Ваши операции в нём станут личными.");
    public string ConfirmDeleteWallet(string wallet) => Pick(
        $"Delete the wallet “{wallet}”? Members keep their transactions as personal ones.",
        $"Удалить кошелёк «{wallet}»? Операции участников сохранятся у них как личные.");

    // Import

    public string ImportTitle => Pick("📥 Import a statement", "📥 Импорт выписки");
    public string StatementIntro => Pick("Upload a bank statement in CSV — or a file exported from here.", "Загрузите выписку банка в CSV — или файл, выгруженный отсюда.");
    public string StatementColumns => Pick(
        "Columns are recognised by the header: a date, an amount (minus is spending) or debit and credit, and optionally currency, description, category, status.",
        "Столбцы узнаются по заголовку: дата, сумма (минус — расход) или списание и зачисление, по желанию валюта, описание, категория, статус.");
    public string StatementDuplicates => Pick(
        "Operations already recorded (the same amount around the same time) are found and skipped; categories come from how you categorised the same description before.",
        "Уже записанные операции (та же сумма примерно в то же время) находятся и пропускаются; категории берутся из того, как вы раньше разносили то же описание.");
    public string StatementOwnExport => Pick("Windows-1251 and UTF-8 files both work; failed operations are left out.", "Подходят файлы и в UTF-8, и в Windows-1251; неуспешные операции пропускаются.");
    public string StatementAccount => Pick("The statement's account", "Счёт выписки");
    public string StatementCheck => Pick("Check the file", "Проверить файл");
    public string StatementNew => Pick("New", "Новые");
    public string StatementAlready => Pick("Already recorded", "Уже записаны");
    public string StatementAlreadyShort => Pick("already recorded", "уже есть");
    public string StatementUnreadableRows => Pick("Unreadable", "Не прочитаны");
    public string StatementRowError(string? error) => error switch
    {
        "date" => Pick("no date", "нет даты"),
        "amount" => Pick("no amount", "нет суммы"),
        "currency" => Pick("currency", "валюта"),
        _ => Pick("error", "ошибка")
    };
    public string SkipDuplicates => Pick("Skip the ones already recorded", "Пропустить уже записанные");
    public string ImportRows(int count) => Pick($"Import {count}", $"Импортировать: {count}");
    public string AndMoreRows(int count) => Pick($"…and {count} more", $"…и ещё {count}");
    public string ImportIntro => Pick("Upload a CSV file in the same format as the export:", "Загрузите CSV-файл в том же формате, что и при экспорте:");
    public string ImportDateRule => Pick("Date", "Дата");
    public string ImportDateFormat => Pick("(UTC) or", "(UTC) или");
    public string ImportTypeRule => Pick("Type", "Тип");
    public string ImportTypeValues => Pick("“Expense” or “Income”", "«Расход» или «Доход»");
    public string ImportCategoryValues => Pick("the name of an existing category; unknown ones are imported without a category",
        "название существующей категории; неизвестные импортируются без категории");
    public string ImportAmountValues => Pick("a number with a dot, for example 1500.50", "число с точкой, например 1500.50");
    public string ImportNoteValues => Pick("optional", "необязательно");
    public string Importing => Pick("Importing…", "Импорт...");
    public string RowsProgress(int done, int total) => Pick($"{done} of {total} rows", $"{done} из {total} строк");
    public string ImportedCount => Pick("✅ Transactions added:", "✅ Добавлено операций:");
    public string SkippedCount => Pick("Rows skipped because of errors:", "Пропущено строк с ошибками:");
    public string Upload => Pick("Upload", "Загрузить");
    public string ConfirmImport => Pick("The import creates many transactions at once. Continue?", "Импорт создаст сразу много операций. Продолжить?");
    public string CannotReadFile(string reason) => Pick($"Couldn't read the file: {reason}", $"Не удалось прочитать файл: {reason}");
    public string NoRows => Pick("The file has no transaction rows.", "В файле нет строк с операциями.");
    public string NothingImported => Pick("No transaction could be imported. Check the file format.",
        "Не удалось импортировать ни одной операции. Проверьте формат файла.");

    /// <summary>Header and two example rows; the header matches what the export writes in this language.</summary>
    public string SampleCsv => Pick(
        "Date (UTC),Type,Category,Amount,Currency,Note\n" +
        "2026-01-15 14:30,Expense,Groceries,1500.50,AMD,Vegetables\n" +
        "2026-01-16 09:00,Income,Salary,500000.00,AMD,January",
        "Дата (UTC),Тип,Категория,Сумма,Валюта,Комментарий\n" +
        "2026-01-15 14:30,Расход,Продукты,1500.50,AMD,Овощи\n" +
        "2026-01-16 09:00,Доход,Зарплата,500000.00,AMD,Январь");

    // Account

    public string DeleteAccountTitle => Pick("⚠️ Delete account", "⚠️ Удалить аккаунт");
    public string DeleteAccountQuestion => Pick("Delete the account and all data on the server: transactions, categories, budgets, goals and tags?",
        "Удалить аккаунт и все данные на сервере: операции, категории, бюджеты, цели и теги?");
    public string TypeToConfirmBefore => Pick("Type", "Введите");
    public string TypeToConfirmAfter => Pick("to confirm", "для подтверждения");
    public string ConfirmWord => Pick("DELETE", "УДАЛИТЬ");

    // Errors shown in the banner: "<what failed>: <server message>"

    public string WithReason(string what, string reason) => $"{what}: {reason}";

    /// <summary>
    /// "&lt;what failed&gt;: &lt;why&gt;". API errors already arrive in the user's language;
    /// network failures and anything unexpected get a translated reason instead of the
    /// framework's English exception text.
    /// </summary>
    public string WithReason(string what, Exception error) => WithReason(what, error switch
    {
        Services.ApiException api => api.StatusCode == 429 ? TooManyRequests : api.Message,
        HttpRequestException => NoConnection,
        _ => UnexpectedError
    });

    public string NoConnection => Pick("no connection to the server", "нет связи с сервером");
    public string TooManyRequests => Pick("too many requests, wait a little", "слишком много запросов, подождите немного");
    public string UnexpectedError => Pick("unexpected error", "непредвиденная ошибка");
    public string ErrorLoadProfile => Pick("Couldn't load the profile", "Не удалось загрузить профиль");
    public string ErrorLoadData => Pick("Couldn't load data", "Не удалось загрузить данные");
    public string ErrorRefresh => Pick("Couldn't refresh", "Не удалось обновить");
    public string ErrorRefreshSummary => Pick("Couldn't refresh the summary", "Не удалось обновить сводку");
    public string ErrorChangeCurrency => Pick("Couldn't change the currency", "Не удалось сменить валюту");
    public string ErrorChangeDefaultWallet => Pick("Couldn't change where new entries go", "Не удалось сменить, куда идут новые записи");
    public string ErrorChangeLanguage => Pick("Couldn't change the language", "Не удалось сменить язык");
    public string ErrorSaveTransaction => Pick("Couldn't save the transaction", "Не удалось сохранить операцию");
    public string ErrorUpdateTransaction => Pick("Couldn't update the transaction", "Не удалось обновить операцию");
    public string ErrorDeleteTransaction => Pick("Couldn't delete the transaction", "Не удалось удалить операцию");
    public string ErrorExport => Pick("Couldn't export", "Не удалось экспортировать");
    public string ErrorCreateRecurring => Pick("Couldn't create the recurring transaction", "Не удалось создать повторяющуюся операцию");
    public string ErrorUpdateRecurring => Pick("Couldn't save the recurring transaction", "Не удалось сохранить повторяющуюся операцию");
    public string ErrorRunRecurring => Pick("Couldn't record it", "Не удалось выполнить");
    public string ErrorDelete => Pick("Couldn't delete", "Не удалось удалить");
    public string ErrorCreateCategory => Pick("Couldn't create the category", "Не удалось создать категорию");
    public string ErrorUpdateCategory => Pick("Couldn't rename the category", "Не удалось переименовать категорию");
    public string ErrorDeleteCategory => Pick("Couldn't delete the category", "Не удалось удалить категорию");
    public string ErrorArchive => Pick("Couldn't archive", "Не удалось архивировать");
    public string ErrorCreateBudget => Pick("Couldn't create the budget", "Не удалось создать бюджет");
    public string ErrorUpdateBudget => Pick("Couldn't change the budget", "Не удалось изменить бюджет");
    public string ErrorDeleteBudget => Pick("Couldn't delete the budget", "Не удалось удалить бюджет");
    public string ErrorCreateGoal => Pick("Couldn't create the goal", "Не удалось создать цель");
    public string ErrorUpdateGoal => Pick("Couldn't change the goal", "Не удалось изменить цель");
    public string ErrorDeleteGoal => Pick("Couldn't delete the goal", "Не удалось удалить цель");
    public string ErrorContribute => Pick("Couldn't add the contribution", "Не удалось внести вклад");
    public string ErrorCreateTag => Pick("Couldn't create the tag", "Не удалось создать тег");
    public string ErrorUpdateTag => Pick("Couldn't change the tag", "Не удалось изменить тег");
    public string ErrorDeleteTag => Pick("Couldn't delete the tag", "Не удалось удалить тег");
    public string ErrorCreateWallet => Pick("Couldn't create the wallet", "Не удалось создать кошелёк");
    public string ErrorJoin => Pick("Couldn't join", "Не удалось присоединиться");
    public string ErrorLoadWallet => Pick("Couldn't load the wallet", "Не удалось загрузить кошелёк");
    public string ErrorRegenerate => Pick("Couldn't change the code", "Не удалось сменить код");
    public string ErrorRemoveMember => Pick("Couldn't remove the member", "Не удалось исключить участника");
    public string ErrorLeave => Pick("Couldn't leave the wallet", "Не удалось выйти из кошелька");
    public string ErrorDeleteWallet => Pick("Couldn't delete the wallet", "Не удалось удалить кошелёк");
    public string ErrorJoinFromLink => Pick("Couldn't join the wallet", "Не удалось присоединиться к кошельку");
    public string ErrorDeleteAccount => Pick("Couldn't delete the account", "Не удалось удалить аккаунт");

    public string EnterCategoryName => Pick("Enter a category name.", "Введите название категории.");
    public string EnterGoalName => Pick("Enter a goal name.", "Введите название цели.");
    public string EnterTagName => Pick("Enter a tag name.", "Введите название тега.");
    public string EnterWalletName => Pick("Enter a wallet name.", "Введите название кошелька.");
    public string EnterInviteCode => Pick("Enter the invite code.", "Введите код приглашения.");
    public string EndAfterStart => Pick("The end date must be after the start date.", "Дата окончания должна быть позже даты начала.");
    public string AmountMustBePositive => Pick("The amount must be greater than zero.", "Сумма должна быть больше нуля.");
    public string AmountTooLarge => Pick("The amount is too large.", "Слишком большая сумма.");

    // The Android app: signing in through the bot and the phone's own capture
    public string SignInTitle => Pick("Sign in with Telegram", "Вход через Telegram");
    public string SignInIntro => Pick(
        "Your data lives with the bot. Open it, check that it shows the same code, and tap “Sign in”.",
        "Ваши данные живут в боте. Откройте его, проверьте, что там тот же код, и нажмите «Войти».");
    public string SignInOpenBot => Pick("Open the bot", "Открыть бота");
    public string SignInCode => Pick("Code", "Код");
    public string SignInWaiting => Pick("Waiting for you in the bot…", "Жду подтверждения в боте…");
    public string SignInExpired => Pick("The sign-in expired or was refused. Start again.", "Вход истёк или отклонён. Начните заново.");
    public string SignInAgain => Pick("Start again", "Начать заново");
    public string SignInStart => Pick("Sign in", "Войти");
    public string SignInNoBot => Pick("The bot's name isn't set in this build (BotUsername).", "В этой сборке не задано имя бота (BotUsername).");
    public string PhoneTitle => Pick("📱 This phone", "📱 Этот телефон");
    public string PhoneIntro => Pick(
        "Bank apps' notifications become entries by themselves: pick the apps, and only their notifications are sent. Share a photo of a receipt to the app to record it.",
        "Уведомления банковских приложений сами становятся записями: выберите приложения — отправляются только их уведомления. Чтобы записать чек, поделитесь его фото с приложением.");
    public string PhoneAccessOff => Pick("Notification access is off.", "Доступ к уведомлениям выключен.");
    public string PhoneAccessOn => Pick("Notification access is on.", "Доступ к уведомлениям включён.");
    public string PhoneAccessOpen => Pick("Allow in settings", "Разрешить в настройках");
    public string PhoneApps => Pick("Bank apps", "Банковские приложения");
    public string PhoneAppsSearch => Pick("Search apps", "Поиск приложений");
    public string PhoneAppsShowAll => Pick("Show all apps", "Показать все приложения");
    public string PhoneRecent => Pick("Recently sent", "Недавно отправлено");
    public string PhoneNothingYet => Pick("Nothing sent yet.", "Пока ничего не отправлено.");
    public string PhoneStatus(string status) => status switch
    {
        "created" => Pick("recorded", "записано"),
        "duplicate" => Pick("already recorded", "уже было"),
        "not_understood" => Pick("not a payment", "не платёж"),
        "queued" => Pick("waiting for the internet", "ждёт интернета"),
        "error" => Pick("refused", "отклонено"),
        _ => status
    };
    public string PhoneSignOut => Pick("Sign out on this phone", "Выйти на этом телефоне");
    public string ConfirmPhoneSignOut => Pick("Sign out? Notifications stop being recorded until you sign in again.",
        "Выйти? Уведомления перестанут записываться, пока вы снова не войдёте.");
}
