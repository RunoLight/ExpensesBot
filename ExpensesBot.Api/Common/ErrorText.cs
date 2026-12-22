using ExpensesBot.Data;

namespace ExpensesBot.Api.Common;

/// <summary>
/// Error messages the API returns in problem details, in English and Russian.
/// Services describe an <see cref="Error"/> with one of these; the message is picked
/// in the caller's language only when the response is written (see
/// <see cref="ResultHttpExtensions.ToProblem"/>), so services stay language-agnostic.
/// </summary>
public sealed class ErrorText
{
    public static readonly ErrorText En = new(Languages.English);
    public static readonly ErrorText Ru = new(Languages.Russian);

    public static ErrorText For(string? language) => language == Languages.Russian ? Ru : En;

    private ErrorText(string language) => IsRussian = language == Languages.Russian;

    private bool IsRussian { get; }

    private string Pick(string en, string ru) => IsRussian ? ru : en;

    // Generic

    public string NotFound => Pick("Not found.", "Не найдено.");

    public string ChangedMeanwhile => Pick("This was changed at the same moment by someone else. Refresh and check before trying again.",
        "Эти данные только что изменились. Обновите экран и проверьте, прежде чем повторять.");

    public string ReceiptImageInvalid => Pick("Send the receipt as a JPEG, PNG or WebP image up to 10 MB.",
        "Пришлите чек картинкой JPEG, PNG или WebP до 10 МБ.");

    public string TooManyRequests => Pick("Too many requests. Wait a little and try again.",
        "Слишком много запросов. Подождите немного и попробуйте снова.");

    public string UnknownWalletAlertMode => Pick("Choose “each”, “digest” or “off”.", "Выберите «each», «digest» или «off».");

    // Accounts

    public string UnknownAccountKind => Pick("Account kinds: cash, card, deposit, other.", "Виды счетов: cash, card, deposit, other.");
    public string AccountUnavailable => Pick("Pick an active account you can use.", "Выберите активный доступный счёт.");
    public string TransferToSameAccount => Pick("Pick two different accounts.", "Выберите два разных счёта.");

    public string CardSuffixInvalid => Pick("The card's last four digits, like 1234.", "Последние четыре цифры карты, например 1234.");

    public string StatementUnreadable => Pick(
        "Couldn't read the statement: it needs a CSV header with a date and an amount (or debit and credit) column.",
        "Не удалось прочитать выписку: нужен CSV с заголовком, где есть дата и сумма (или списание и зачисление).");

    // Capital

    public string DemoReadOnly => Pick("This is the demo: look around, but nothing can be changed here. Open the bot to keep your own.",
        "Это демо: смотрите сколько угодно, но менять здесь ничего нельзя. Чтобы вести свои финансы, откройте бота.");
    public string TickerInvalid => Pick("A ticker is letters and digits as on the exchange: SBER, SU26238RMFS4, TMOS.",
        "Тикер — буквы и цифры, как на бирже: SBER, SU26238RMFS4, TMOS.");
    public string TickerUnknown => Pick("The Moscow Exchange doesn't know this ticker, or has no price for it in AMD, USD or RUB.",
        "Мосбиржа не знает такой тикер или не даёт по нему цену в AMD, USD или RUB.");
    public string NotASecurity => Pick("This asset has no ticker: change its value by hand.",
        "У этого актива нет тикера — меняйте его стоимость вручную.");
    public string TradeInvalid => Pick("Say how many units were bought (more than 0) or sold (less than 0, no more than you hold), and for how much.",
        "Укажите, сколько бумаг куплено (больше 0) или продано (меньше 0, не больше, чем есть), и на какую сумму.");
    public string UnknownAssetKind => Pick("Asset kinds: realestate, vehicle, investment, valuables, other.",
        "Виды активов: realestate, vehicle, investment, valuables, other.");
    public string UnknownLiabilityKind => Pick("Debt kinds: mortgage, loan, creditcard, other.",
        "Виды долгов: mortgage, loan, creditcard, other.");
    public string LiabilityTermInvalid(int max) => Pick($"The term must be 0–{max} months.", $"Срок должен быть от 0 до {max} месяцев.");
    public string RateInvalid(decimal max) => Pick($"The rate must be 0–{max}% a year.", $"Ставка должна быть от 0 до {max}% годовых.");
    public string LiabilityClosed => Pick("The debt is already repaid.", "Долг уже погашен.");
    public string RepayModeUnknown => Pick("Choose “term” (shorter term) or “payment” (lower payment).",
        "Выберите «term» (сократить срок) или «payment» (уменьшить платёж).");

    // Access tokens

    public string TooManyTokens(int max) => Pick($"At most {max} access tokens; delete one you don't use.",
        $"Не больше {max} токенов доступа — удалите ненужный.");
    public string TokensFromAppOnly => Pick("Only in the app: an access token can't do this.",
        "Только в приложении: токеном доступа этого сделать нельзя.");

    // Feedback

    public string FeedbackEmpty => Pick("Write a few words about your idea or the problem.",
        "Напишите пару слов об идее или проблеме.");

    public string FeedbackTooLong(int max) => Pick($"Please keep it under {max} characters.",
        $"Пожалуйста, уложитесь в {max} символов.");

    public string FeedbackTooMany => Pick("That's a lot of ideas for one day — thank you! Please send the rest tomorrow.",
        "Много идей за один день — спасибо! Остальные, пожалуйста, пришлите завтра.");

    // Amounts, currencies, notes, names

    public string AmountInvalid => Pick("The amount must be positive and within the allowed limit.",
        "Сумма должна быть положительной и не больше допустимой.");

    public string TargetAmountInvalid => Pick("The target amount must be positive and within the allowed limit.",
        "Целевая сумма должна быть положительной и не больше допустимой.");

    public string ContributionInvalid => Pick("The contribution must be positive and within the allowed limit.",
        "Взнос должен быть положительным и не больше допустимого.");

    public string UnsupportedCurrency => Pick($"Supported currencies: {Currencies.SupportedList}.",
        $"Поддерживаемые валюты: {Currencies.SupportedList}.");

    public string UnsupportedLanguage => Pick($"Supported languages: {string.Join(", ", Languages.Supported)}.",
        $"Поддерживаемые языки: {string.Join(", ", Languages.Supported)}.");

    public string NoteTooLong(int max) => Pick($"A note can't be longer than {max} characters.",
        $"Заметка не может быть длиннее {max} символов.");

    public string NameLength(int max) => Pick($"The name must be 1–{max} characters.",
        $"Название должно быть от 1 до {max} символов.");

    public string DateNotUtc => Pick("The date must be specified in UTC.", "Дата должна быть указана в UTC.");

    public string EndBeforeStart => Pick("The end date must be after the start date.",
        "Дата окончания должна быть позже даты начала.");

    // Transactions

    public string UnknownTransactionType => Pick("Unknown transaction type.", "Неизвестный тип операции.");

    public string CategoryNotFound => Pick("Category not found.", "Категория не найдена.");

    public string CategoryUnavailable => Pick("The category doesn't exist or is archived.",
        "Категория не существует или в архиве.");

    public string NotWalletMember => Pick("The wallet doesn't exist or you are not its member.",
        "Кошелёк не существует или вы не его участник.");

    public string IdempotencyKeyInvalid(int max) => Pick($"Idempotency-Key must be 1 to {max} visible ASCII characters.",
        $"Idempotency-Key должен состоять из 1–{max} видимых ASCII-символов.");

    public string IdempotencyKeyReused => Pick("This Idempotency-Key was already used for a different transaction.",
        "Этот Idempotency-Key уже использован для другой операции.");

    public string NoTransactions => Pick("No transactions provided.", "Нет операций для сохранения.");

    public string TooManyTransactions(int max) => Pick($"At most {max} transactions per batch.",
        $"Не больше {max} операций за раз.");

    // Recurring rules, goals, tags

    public string UnknownPattern => Pick("The schedule must be daily, weekly, monthly or yearly.",
        "Расписание должно быть ежедневным, еженедельным, ежемесячным или ежегодным.");

    public string UnknownBudgetPeriod => Pick("A budget is for its own dates (custom) or every month (monthly).",
        "Бюджет бывает на свои даты (custom) или на каждый месяц (monthly).");

    public string RecurringStartInvalid => Pick("Pick the date of the first payment.", "Укажите дату первого платежа.");

    public string RecurringCountInvalid(int max) => Pick($"The number of payments must be 1–{max}.",
        $"Число платежей должно быть от 1 до {max}.");

    public string RecurringEndBeforeStart => Pick("The last payment can't be before the first one.",
        "Последний платёж не может быть раньше первого.");

    public string RecurringIntervalInvalid(int max) => Pick($"A payment repeats every 1–{max} periods.",
        $"Платёж повторяется каждые 1–{max} периодов.");

    public string RecurringInactive => Pick("The recurring rule is paused.", "Повторяющееся правило приостановлено.");

    public string RecurringEnded => Pick("The recurring rule has ended.", "Повторяющееся правило завершилось.");

    public string GoalInactive => Pick("The goal is closed.", "Цель закрыта.");

    public string ReserveKindUnknown => Pick("A reserve is for a payment or a replacement.", "Резерв бывает на платёж или на замену вещи.");

    public string ReserveIntervalInvalid(int max) => Pick($"The interval must be 1–{max} months.",
        $"Интервал должен быть от 1 до {max} месяцев.");

    public string TagExists => Pick("A tag with this name already exists.", "Тег с таким названием уже есть.");

    // Exchange

    public string NoRate(string from, string to) => Pick($"No exchange rate for {from} → {to}.",
        $"Нет курса для {from} → {to}.");

    // Wallets

    public string TooManyWallets(int max) => Pick($"You can be in at most {max} wallets.",
        $"Можно состоять не больше чем в {max} кошельках.");

    public string InviteNotFound => Pick("Invite code not found.", "Код приглашения не найден.");

    public string WalletFull(int max) => Pick($"The wallet already has {max} members.",
        $"В кошельке уже {max} участников.");

    public string OwnerCantLeave => Pick("The owner can't leave the wallet; delete it instead.",
        "Владелец не может выйти из кошелька — его можно только удалить.");

    public string OwnerCantRemoveSelf => Pick("The owner can't remove themselves; delete the wallet instead.",
        "Владелец не может удалить себя — удалите кошелёк целиком.");

    public string MemberNotFound => Pick("Member not found.", "Участник не найден.");

    public string SplitWeightInvalid => Pick("A share is a whole number from 0 to 100, for members of this wallet.",
        "Доля — целое число от 0 до 100, и только для участников этого кошелька.");
    public string SettlementInvalid => Pick("Both sides must be members of the wallet, and different people.",
        "Обе стороны должны быть участниками кошелька, и это должны быть разные люди.");
    public string OwnerOnly => Pick("Only the wallet owner can do this.", "Это может сделать только владелец кошелька.");
}
