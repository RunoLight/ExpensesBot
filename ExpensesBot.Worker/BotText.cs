using System.Globalization;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;

namespace ExpensesBot.Worker;

/// <summary>
/// The bot's chat texts in English and Russian side by side (<see cref="Pick"/>
/// takes both, so a missing translation doesn't compile). Texts shared with the
/// API, such as notifications, live in <see cref="MessageText"/>.
/// </summary>
public sealed class BotText
{
    public static readonly BotText En = new(MessageText.En);
    public static readonly BotText Ru = new(MessageText.Ru);

    public static BotText For(string? language) => language == Languages.Russian ? Ru : En;

    private BotText(MessageText shared) => Shared = shared;

    /// <summary>Texts shared with the API in the same language.</summary>
    public MessageText Shared { get; }

    public string Language => Shared.Language;

    private string Pick(string en, string ru) => Shared.IsRussian ? ru : en;

    public string Money(long amountMinor, string currency) => Shared.Money(amountMinor, currency);

    /// <summary>A bare number, "1500" or "99.9": for the entry just typed and for buttons, where every character counts.</summary>
    public static string Amount(decimal amount) => amount.ToString("0.##", CultureInfo.InvariantCulture);

    public static string AmountOf(long amountMinor) => Amount(amountMinor / 100m);

    /// <summary>Ticks the current choice among buttons.</summary>
    public static string Mark(bool selected) => selected ? "✅ " : "";

    public string Date(DateTime value) =>
        value.ToString(Shared.IsRussian ? "dd.MM.yyyy" : "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public string EntryHint => Pick(
        "✏️ Send an amount and, if you like, a description:\n" +
        "• 1500 coffee\n" +
        "• +50000 salary — plus means income\n" +
        "• 20$ taxi or taxi 700 rub — another currency\n" +
        "• 1.5k groceries — thousands",
        "✏️ Отправьте сумму и, если хотите, описание:\n" +
        "• 1500 кофе\n" +
        "• +50000 зарплата — плюс значит доход\n" +
        "• 20$ такси или такси 700 руб — другая валюта\n" +
        "• 1,5к продукты — тысячи");

    public string AmountNotUnderstood => Pick("I didn't get the amount. ", "Не понял сумму. ") + EntryHint;

    public string TooManyMessages => Pick("⏳ Too many messages in a row — please wait a little.", "⏳ Слишком много сообщений подряд — подождите немного.");

    /// <summary>/start for someone new: three steps, not every command (those are in /help).</summary>
    public string Welcome(string? firstName) => Pick(
        $"Hi, {firstName ?? "there"}! 👋 I keep track of your money — spending, income, plans and capital.\n\n" +
        "Start right here: send me an amount with a word, like “1500 coffee”. I'll pick a category and record it. " +
        "Income goes with a plus: “+50000 salary”.\n\n" +
        "Then:\n" +
        "• forward me a bank SMS — I'll record it myself;\n" +
        "• open the app below for accounts, budgets, regular payments and capital.\n\n" +
        "All commands: /help",
        $"Привет, {firstName ?? "друг"}! 👋 Я веду учёт денег — траты, доходы, планы и капитал.\n\n" +
        "Начните прямо здесь: пришлите сумму со словом, например «1500 кофе». Я подберу категорию и запишу. " +
        "Доход — с плюсом: «+50000 зарплата».\n\n" +
        "Дальше:\n" +
        "• перешлите мне SMS банка — запишу сам;\n" +
        "• откройте приложение кнопкой ниже: счета, бюджеты, регулярные платежи и капитал.\n\n" +
        "Все команды: /help");

    public string Start(string? firstName) => Pick(
        $"Hi, {firstName ?? "there"}! 👋\n\n" +
        "I'm a personal finance tracker. Here's what I can do:\n\n" +
        "/menu — main menu\n" +
        "/help — this list\n" +
        "/expenses — open the app\n" +
        "/report — summary for 7 days\n" +
        "/undo — delete the latest entry\n" +
        "/wallet — personal or shared: where new entries go\n" +
        "/account — which account new entries come from\n" +
        "/reserves — what to set aside for rare payments\n" +
        "/split — who owes whom in shared wallets\n" +
        "/capital — net worth, assets and debts\n" +
        "/reconcile — check balances and plans against reality\n" +
        "/idea — suggest an idea or report a problem\n" +
        "/language — Русский язык\n\n" +
        "Or just send an amount with a description, like “1500 coffee” or “+50000 salary”, and I'll pick a category and record it.",
        $"Привет, {firstName ?? "друг"}! 👋\n\n" +
        "Я — трекер личных финансов. Вот что я умею:\n\n" +
        "/menu — главное меню\n" +
        "/help — этот список\n" +
        "/expenses — открыть приложение\n" +
        "/report — сводка за 7 дней\n" +
        "/undo — удалить последнюю запись\n" +
        "/wallet — лично или в общий кошелёк: куда записывать\n" +
        "/account — с какого счёта записывать\n" +
        "/reserves — сколько отложить на редкие платежи\n" +
        "/split — кто кому должен в общих кошельках\n" +
        "/capital — капитал, активы и долги\n" +
        "/reconcile — сверить балансы и планы с реальностью\n" +
        "/idea — предложить идею или сообщить о проблеме\n" +
        "/language — English\n\n" +
        "Или просто отправьте сумму с описанием, например «1500 кофе» или «+50000 зарплата», — я подберу категорию и запишу.");

    public string LanguageChanged => Pick(
        "🌐 Language: English. The app and notifications use it too.\nПереключить на русский: /language",
        "🌐 Язык: русский. Приложение и уведомления тоже будут на нём.\nSwitch to English: /language");

    // Opening the Mini App

    public string OpenAppPrompt => Pick("📊 Open the finance app:", "📊 Откройте приложение для учёта финансов:");
    public string OpenAppButton => Pick("Open ExpensesBot", "Открыть ExpensesBot");
    public string RecordIncomePrompt => Pick("📈 Open the app to record income:", "📈 Откройте приложение, чтобы записать доход:");
    public string RecordIncomeButton => Pick("📈 Record income", "📈 Записать доход");
    public string ReconcileInApp => Pick(
        "⚖️ Reconciliation: update account balances, what assets are worth, debts and planned amounts — all on one screen in the app.",
        "⚖️ Сверка: обновите остатки на счетах, оценку активов, долги и суммы в планах — всё на одном экране в приложении.");
    public string ReconcileButton => Pick("⚖️ Reconcile", "⚖️ Сверка");
    public string CapitalInApp => Pick("💼 Net worth, assets and debts are in the app:", "💼 Капитал, активы и долги — в приложении:");
    public string CapitalButton => Pick("💼 Capital", "💼 Капитал");
    public string GoalsInApp => Pick("Goals and categories are set up in the app:", "Цели и категории настраиваются в приложении:");

    // Menu

    public string MenuTitle => Pick("📱 Main menu:\n\nChoose an action or open the app.", "📱 Главное меню:\n\nВыберите действие или откройте приложение.");
    public string MenuSummary => Pick("📊 Summary", "📊 Сводка");
    public string MenuRecord => Pick("✏️ Record", "✏️ Записать");
    public string MenuGoals => Pick("🎯 Goals", "🎯 Цели");
    public string MenuCategories => Pick("📁 Categories", "📁 Категории");
    public string MenuUndo => Pick("↩️ Undo the latest entry", "↩️ Отменить последнюю запись");
    public string MenuOpenApp => Pick("📱 Open the app", "📱 Открыть приложение");

    // Recording

    public string ExpenseOrIncome => Pick("Is this an expense or income?", "Это расход или доход?");
    public string ExpenseButton => Pick("➖ Expense", "➖ Расход");
    public string IncomeButton => Pick("➕ Income", "➕ Доход");
    public string CancelButton => Pick("❌ Cancel", "❌ Отмена");
    public string NoCategoryButton => Pick("🚫 No category", "🚫 Без категории");
    public string ChooseCategory(TransactionType type) =>
        (type == TransactionType.Income ? IncomeButton : ExpenseButton) + Pick(" — choose a category:", " — выберите категорию:");
    public string Cancelled => Pick("Cancelled.", "Отменено.");
    public string RecordFailed => Pick("Couldn't record it. Open the app with /expenses and try again.",
        "Не удалось записать. Откройте приложение /expenses и попробуйте снова.");

    /// <summary>"✅ Expense 1500 AMD recorded · 🛒 Groceries · coffee.", then where it went ("👥 Family").</summary>
    public string Recorded(TransactionType type, string amount, string? category, string? note, string? place = null) =>
        Pick(type == TransactionType.Income ? "✅ Income " : "✅ Expense ", type == TransactionType.Income ? "✅ Доход " : "✅ Расход ") +
        amount + Pick(" recorded", " записан") +
        (category is not null ? $" · {category}" : "") +
        (note is not null ? $" · {note}" : "") +
        "." + (place is not null ? $"\n{place}" : "") +
        Pick("\n\nDetailed statistics are in the app: /expenses", "\n\nПодробная статистика — в приложении: /expenses");

    /// <summary>Note of an entry recorded without a description.</summary>
    public string DefaultNote(TransactionType type) =>
        type == TransactionType.Income ? Pick("Income from Telegram", "Доход из Telegram") : Pick("From Telegram", "Из Telegram");

    // Undo

    public string UndoButton => Pick("↩️ Undo", "↩️ Отменить");
    public string DeleteButton => Pick("🗑 Delete", "🗑 Удалить");
    public string KeepButton => Pick("Keep", "Оставить");
    public string NothingToUndo => Pick("Nothing to undo yet: there are no entries.", "Пока нечего отменять: записей нет.");
    public string ConfirmUndo(string entry) => Pick($"Delete the latest entry?\n{entry}", $"Удалить последнюю запись?\n{entry}");
    public string Undone(string entry) => Pick($"↩️ Entry deleted:\n{entry}", $"↩️ Запись удалена:\n{entry}");
    public string AlreadyDeleted => Pick("This entry is already deleted.", "Эта запись уже удалена.");
    public string Kept => Pick("OK, the entry stays.", "Хорошо, запись осталась.");

    // Report

    public string NoDataYet => Pick("No data yet. Send an expense amount, for example: 1500", "Пока нет данных. Отправьте сумму расхода, например: 1500");
    public string ReportTitle => Pick("📊 Last 7 days", "📊 Последние 7 дней");
    public string ReportExpenses(string amount) => Pick($"➖ Expenses: {amount}", $"➖ Расходы: {amount}");
    public string ReportIncome(string amount) => Pick($"➕ Income: {amount}", $"➕ Доходы: {amount}");
    public string TopCategories => Pick("📂 Top categories:", "📂 Топ категорий:");
    public string ReportFooter(string currency) => Pick(
        $"All currencies converted into {currency} at the rate of each day. Full statistics — /expenses",
        $"Все валюты пересчитаны в {currency} по курсу на день операции. Полная статистика — /expenses");

    // Usage statistics (the developer only)

    public string StatsReport(UsageReport r)
    {
        static string Percent(int part, int whole) => whole == 0 ? "—" : $"{part * 100 / whole}%";
        var lastWeek = r.Cohorts.FirstOrDefault(c => c.Users > 0 && c.Retention.Count > 0);

        return Pick("📊 Usage\n\n", "📊 Статистика\n\n") +
               Pick($"👥 Users: {r.TotalUsers} (+{r.NewUsers7} in 7 days, +{r.NewUsers30} in 30)\n",
                    $"👥 Пользователей: {r.TotalUsers} (+{r.NewUsers7} за 7 дней, +{r.NewUsers30} за 30)\n") +
               Pick($"🔥 Active: today {r.ActiveToday} · 7 days {r.Active7} · 30 days {r.Active30}\n",
                    $"🔥 Активных: сегодня {r.ActiveToday} · за 7 дней {r.Active7} · за 30 дней {r.Active30}\n") +
               Pick($"   stickiness (7/30): {Percent(r.Active7, r.Active30)}\n", $"   «липкость» (7/30): {Percent(r.Active7, r.Active30)}\n") +
               Pick($"📱 In 30 days: app {r.AppUsers30} · bot {r.BotUsers30}\n", $"📱 За 30 дней: приложение {r.AppUsers30} · бот {r.BotUsers30}\n") +
               Pick($"🧾 Entries: {r.Entries30} in 30 days, {r.EntriesTotal} in all\n", $"🧾 Записей: {r.Entries30} за 30 дней, всего {r.EntriesTotal}\n") +
               "   " + string.Join(" · ", r.EntriesBySource30.OrderByDescending(x => x.Value).Select(x => $"{x.Key} {x.Value}")) + "\n" +
               Pick($"👨‍👩‍👧 Wallets: {r.Wallets}, shared {r.SharedWallets}, active families {r.ActiveFamilies7}\n",
                    $"👨‍👩‍👧 Кошельков: {r.Wallets}, общих {r.SharedWallets}, активных семей {r.ActiveFamilies7}\n") +
               (lastWeek is null
                   ? ""
                   : Pick($"↩️ Came back the week after signing up: {Math.Round(lastWeek.Retention[0] * 100):0}% of {lastWeek.Users} (week of {lastWeek.WeekStart:dd.MM})\n",
                          $"↩️ Вернулись через неделю после регистрации: {Math.Round(lastWeek.Retention[0] * 100):0}% из {lastWeek.Users} (неделя {lastWeek.WeekStart:dd.MM})\n")) +
               Pick("🪜 First steps: ", "🪜 Первые шаги: ") +
               string.Join(" → ", r.Funnel.Select(s => $"{FunnelStep(s.Step)} {s.Users}")) + "\n" +
               Pick($"💡 Feedback in 30 days: {r.Feedback30}", $"💡 Отзывов за 30 дней: {r.Feedback30}");
    }

    private string FunnelStep(string step) => step switch
    {
        "signup" => Pick("signed up", "пришли"),
        "entry" => Pick("recorded", "записали"),
        "accounts" => Pick("accounts", "счета"),
        "plan" => Pick("plan", "план"),
        "capture" => Pick("auto-capture", "автосбор"),
        "capital" => Pick("capital", "капитал"),
        _ => step
    };

    // Feedback

    public string IdeaPrompt => Pick(
        "💡 What should the app do better? Describe your idea or the problem in one message as a reply — it goes straight to the developer.",
        "💡 Что стоит улучшить? Опишите идею или проблему одним сообщением в ответ — оно попадёт прямо к разработчику.");
    public string IdeaPlaceholder => Pick("Your idea or problem", "Ваша идея или проблема");
    public string FeedbackThanks => Pick("🙏 Thank you! The developer will read it.", "🙏 Спасибо! Разработчик прочитает.");
    public string FeedbackTooMany => Pick("That's a lot of ideas for one day — thank you! Please send the rest tomorrow.",
        "Много идей за один день — спасибо! Остальные, пожалуйста, пришлите завтра.");
    public string FeedbackTooLong(int max) => Pick($"Please keep it under {max} characters.", $"Пожалуйста, уложитесь в {max} символов.");

    public string FeedbackAnswerSent(long feedbackId) => Pick($"✅ Answer to #{feedbackId} sent.", $"✅ Ответ на #{feedbackId} отправлен.");
    public string FeedbackAnswerNoAuthor(long feedbackId) => Pick($"#{feedbackId}: the author deleted their account.", $"#{feedbackId}: автор удалил аккаунт.");

    /// <summary>Whether a message is the bot's idea prompt, in either language: the reply to it is the idea.</summary>
    public static bool IsIdeaPrompt(string? text) => text is not null && (text == En.IdeaPrompt || text == Ru.IdeaPrompt);

    // Shared wallets

    public string WalletsButton => Pick("👥 Open wallets", "👥 Открыть кошельки");
    public string JoinedWallet(string wallet) => Pick(
        $"👥 You joined the shared wallet “{wallet}”.\n\nEvery member sees the transactions recorded into it. The shared summary is in the app.",
        $"👥 Вы присоединились к общему кошельку «{wallet}».\n\nОперации, записанные в него, видят все участники. Общая сводка — в приложении.");

    public string NowRecordingInto(string wallet) => Pick(
        $"New entries from the chat and the app now go to “{wallet}”. For a personal one, start the message with “personal”: «personal 500 coffee». Change the default: /wallet",
        $"Новые записи из чата и приложения теперь идут в «{wallet}». Чтобы записать лично, начните сообщение со слова «лично»: «лично 500 кофе». Поменять: /wallet");

    // Where entries go

    public string PersonalPlace => Pick("👤 Personal", "👤 Лично");
    public string WalletPlace(string wallet) => $"👥 {wallet}";
    public string MoveToPersonalButton => Pick("→ 👤 Personal", "→ 👤 Лично");
    public string MoveToWalletButton(string wallet) => $"→ 👥 {wallet}";
    public string WalletUnavailable => Pick("You're no longer a member of that wallet.", "Вы больше не участник этого кошелька.");

    public string DefaultWalletPrompt(string current) => Pick(
        $"Where should new entries go? Now: {current}.\n\nFor one entry, start or end the message with “personal” or “shared”: «personal 500 coffee».",
        $"Куда записывать новые операции? Сейчас: {current}.\n\nДля одной записи начните или закончите сообщение словом «лично» или «общее»: «лично 500 кофе».");

    // Voice

    public string VoiceOff => Pick("Voice messages aren't set up in this bot yet: write it as text, “1500 coffee”.",
        "Голосовые в этом боте пока не настроены: напишите текстом, «1500 кофе».");
    public string VoiceTooLong(int seconds) => Pick($"Keep it under {seconds} seconds: “fifteen hundred, coffee”.",
        $"Уложитесь в {seconds} секунд: «полторы тысячи, кофе».");
    public string VoiceNotUnderstood(string? heard) => heard is null
        ? Pick("Couldn't make out the voice message. Try again or write it as text.", "Не удалось разобрать голосовое. Попробуйте ещё раз или напишите текстом.")
        : Pick($"Heard “{heard}”, but no amount in it. Say the number first: “1500 coffee”.",
            $"Услышал «{heard}», но суммы там нет. Скажите сначала число: «1500 кофе».");

    // Signing in to the Android app

    public string DeviceLoginAsk(string device, string checkCode) => Pick(
        $"📱 Sign in to the app on “{device}”?\n\nThe app should show the code {checkCode}. If it doesn't, or you didn't start this, tap “Not me”.",
        $"📱 Войти в приложение на «{device}»?\n\nВ приложении должен быть код {checkCode}. Если кода нет или вход начинали не вы — нажмите «Это не я».");
    public string DeviceLoginApprove => Pick("✅ Sign in", "✅ Войти");
    public string DeviceLoginDeny => Pick("Not me", "Это не я");
    public string DeviceLoginApproved(string device) => Pick(
        $"✅ Signed in on “{device}”. To sign it out, revoke “📱 {device}” in the app: More → Access tokens.",
        $"✅ Вход на «{device}» выполнен. Чтобы выйти, отзовите «📱 {device}» в приложении: Ещё → Токены доступа.");
    public string DeviceLoginDenied => Pick("Sign-in refused. Nothing was given to the device.", "Вход отклонён. Устройство ничего не получило.");
    public string DeviceLoginExpired => Pick("This sign-in link has expired. Start again in the app.", "Ссылка для входа устарела. Начните вход в приложении заново.");

    // Bank messages

    public string FromBank(string? bank, string? account, DateTime? at) =>
        "📩 " + Pick("From the bank", "Из банка") + (bank is null ? "" : $" {bank}") +
        (account is null ? "" : $" · 💳 {account}") +
        (at is { } when ? $" · {when.ToString("dd.MM HH:mm", CultureInfo.InvariantCulture)}" : "");
    public string FromReceipt(string? account, DateTime? at) =>
        "🧾 " + Pick("From the receipt", "Из чека") +
        (account is null ? "" : $" · 💳 {account}") +
        (at is { } when ? $" · {when.ToString("dd.MM HH:mm", CultureInfo.InvariantCulture)}" : "");
    public string ReceiptNotRead(bool modelOn) => modelOn
        ? Pick("Couldn't read the total off this photo. Try a sharper one, or write it as text: “1500 groceries”.",
            "Не получилось прочитать сумму с фото. Попробуйте снимок почётче или напишите текстом: «1500 продукты».")
        : Pick("No receipt QR code on this photo. Russian receipts' QR codes are read; other receipts need a vision model set up in the bot. Write it as text: “1500 groceries”.",
            "На фото не нашёл QR-кода чека. Читаются QR российских чеков; для остальных в боте нужно подключить модель. Напишите текстом: «1500 продукты».");
    public string PossibleDuplicate(DateTime at, string? note) => Pick(
        $"⚠️ Looks already recorded: {at.ToString("dd.MM HH:mm", CultureInfo.InvariantCulture)}{(note is null ? "" : $" · {note}")}. Record it only if it's another operation.",
        $"⚠️ Похоже, уже записано: {at.ToString("dd.MM HH:mm", CultureInfo.InvariantCulture)}{(note is null ? "" : $" · {note}")}. Записывайте, только если это другая операция.");
    public string BankCurrencyUnsupported(string currency, string supported) => Pick(
        $"The bank's message is in {currency}; the bot records {supported}. Write the amount in one of them: “1500 AMD coffee”.",
        $"Сообщение банка в {currency}, а бот записывает в {supported}. Напишите сумму в одной из них: «1500 AMD кофе».");
    public string ReconcileToBankButton(string balance, string currency) => Pick($"⚖️ Bank says {balance} {currency} — set it", $"⚖️ Банк: {balance} {currency} — сверить");
    public string ReconciledToBank(string account, string balance, string currency) => Pick(
        $"⚖️ {account} now shows {balance} {currency}, as the bank does. The difference is a correction.",
        $"⚖️ На «{account}» теперь {balance} {currency}, как в банке. Разница записана корректировкой.");

    // Accounts and reserves in the bot

    public string AccountButton => Pick("💳 Account", "💳 Счёт");
    public string NoAccountButton => Pick("No account", "Без счёта");
    public string PickAccount => Pick("Which account was it?", "С какого счёта?");
    public string AccountUnavailable => Pick("That account isn't available any more.", "Этот счёт больше недоступен.");
    public string NoAccountsYet => Pick(
        "You have no accounts yet. Add your cards and cash in the app — then entries can be recorded to them.",
        "Счетов пока нет. Добавьте карты и наличные в приложении — тогда записи можно будет привязывать к ним.");
    public string AccountsButton => Pick("💳 Open accounts", "💳 Открыть счета");
    public string DefaultAccountPrompt => Pick("Which account do new entries come from?", "С какого счёта записывать новые операции?");
    public string DefaultAccountSet(string? name) => name is null
        ? Pick("New entries won't be tied to an account.", "Новые операции не будут привязаны к счёту.")
        : Pick($"New entries come from 💳 {name}.", $"Новые операции — со счёта 💳 {name}.");

    public string SplitTitle => Pick("👥 Who owes whom:", "👥 Кто кому должен:");
    public string NoSplitWallets => Pick(
        "No shared wallet splits its spending yet. The wallet's owner turns it on in the app: More → Wallets → open the wallet.",
        "Ни в одном общем кошельке траты пока не делятся. Владелец кошелька включает это в приложении: «Ещё» → кошелёк → «Кто кому должен».");
    public string SplitWallet(string wallet) => $"\n«{wallet}»";
    public string SplitYouOwe(string to, string amount, string currency) => Pick($"you owe {to} {amount} {currency}", $"вы должны {to}: {amount} {currency}");
    public string SplitOwesYou(string from, string amount, string currency) => Pick($"{from} owes you {amount} {currency}", $"{from} должен(а) вам: {amount} {currency}");
    public string SplitOthers(string from, string to, string amount, string currency) => $"{from} → {to}: {amount} {currency}";
    public string SplitEven => Pick("all square ✅", "все в расчёте ✅");
    public string SettleButton(string to, string amount, string currency) => Pick($"✅ I paid {to} {amount} {currency}", $"✅ Я вернул(а) {to} {amount} {currency}");
    public string SplitButton => Pick("👥 Open wallets", "👥 Открыть кошельки");
    public string ReservesTitle => Pick("🗓 Reserves for rare payments:", "🗓 Резервы на редкие платежи:");
    public string ReserveLine(string name, string saved, string amount, string currency, DateTime due, string? thisMonth) =>
        Pick($"• {name}: {saved} of {amount} {currency}, due {Date(due)}" + (thisMonth is null ? " ✅" : $" — set aside {thisMonth} this month"),
            $"• {name}: {saved} из {amount} {currency}, к {Date(due)}" + (thisMonth is null ? " ✅" : $" — отложить {thisMonth} в этом месяце"));
    public string SetAsideButton(string name, string amount, string currency) =>
        Pick($"✅ Set aside {amount} {currency}: {name}", $"✅ Отложил {amount} {currency}: {name}");
    public string NoReservesYet => Pick(
        "No reserves yet. Add insurance, a car service or a new laptop in the app's Planning — it will say how much to set aside each month.",
        "Резервов пока нет. Добавьте страховку, ТО или новый ноутбук в «Планировании» приложения — оно подскажет, сколько откладывать в месяц.");
    public string ReservesButton => Pick("🗓 Open planning", "🗓 Открыть планирование");

    public string NoWalletsYet => Pick(
        "Everything you record is personal: you have no shared wallets yet. Create one in the app and send the invite to your partner.",
        "Всё записывается лично: общих кошельков пока нет. Создайте кошелёк в приложении и отправьте приглашение партнёру.");

    public string DefaultWalletSet(string place) => Pick($"✅ New entries go to: {place}.", $"✅ Новые записи идут в: {place}.");

    public string WalletAlertsTitle => Pick("Other members' entries:", "Записи других участников:");
    public string AlertEachButton => Pick("🔔 Each", "🔔 Каждая");
    public string AlertDigestButton => Pick("🌆 Evening", "🌆 Вечером");
    public string AlertOffButton => Pick("🔕 Off", "🔕 Выкл");

    public string WalletAlertsSet(WalletAlertMode mode) => mode switch
    {
        WalletAlertMode.Digest => Pick("🌆 Other members' entries now come as one summary in the evening.",
            "🌆 Записи других участников теперь приходят одной сводкой вечером."),
        WalletAlertMode.Off => Pick("🔕 No more messages about other members' entries. They're still in the app.",
            "🔕 Сообщений о записях других участников больше не будет. В приложении они по-прежнему видны."),
        _ => Pick("🔔 You'll get a message about each entry other members record.",
            "🔔 Будет приходить сообщение о каждой записи других участников.")
    };
    public string AlreadyWalletMember(string wallet) => Pick($"You're already a member of “{wallet}”.", $"Вы уже участник кошелька «{wallet}».");
    public string WalletFull(string wallet, int max) => Pick(
        $"“{wallet}” already has {max} members — no more can be added.",
        $"В кошельке «{wallet}» уже {max} участников — больше добавить нельзя.");
    public string InviteNotFound => Pick("Invitation not found: the owner may have changed the code. Ask for a new link.",
        "Приглашение не найдено: возможно, владелец сменил код. Попросите новую ссылку.");
}
