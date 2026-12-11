using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Data;

/// <summary>
/// A made-up household for the public demo: half a year of salary, groceries, cafés and taxis on
/// a card and cash, a rouble card, a dollar deposit, a mortgage, a flat, a car and some shares,
/// budgets, regular payments and reserves, and a family wallet shared with a partner, split in half. Built fresh each day (the dates follow today), the same
/// within a day. Demo users have negative Telegram ids, so nothing is ever sent to them and the
/// usage statistics leave them out.
/// </summary>
public static class DemoData
{
    public static long TelegramIdFor(string language) => language == Languages.Russian ? -2 : -1;

    /// <summary>The partner who shares the demo's family wallet; also made up, also never messaged.</summary>
    public static long PartnerTelegramIdFor(string language) => language == Languages.Russian ? -12 : -11;

    public static bool IsDemo(long telegramUserId) => telegramUserId < 0;

    /// <summary>The demo user of a language, built today; rebuilt when it was built on another day.</summary>
    public static async Task<User> EnsureAsync(ExpensesDbContext db, string language, DateTime nowUtc, CancellationToken ct)
    {
        var telegramId = TelegramIdFor(language);
        var today = DateOnly.FromDateTime(nowUtc);
        var existing = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.TelegramUserId == telegramId, ct);
        if (existing is not null && DateOnly.FromDateTime(existing.CreatedAtUtc) == today)
            return existing;

        if (existing is not null)
        {
            // Everything of the user goes with it (cascades), the snapshots are keyed by text.
            // The family wallet has no owner column, so it goes first, with its book.
            var walletIds = await db.WalletMembers.Where(m => m.UserId == existing.Id).Select(m => m.WalletId).ToListAsync(ct);
            var keys = walletIds.Select(id => NetWorthSnapshot.KeyFor(existing.Id, id)).Append(NetWorthSnapshot.KeyFor(existing.Id, null)).ToList();
            await db.NetWorthSnapshots.Where(s => keys.Contains(s.BookKey)).ExecuteDeleteAsync(ct);
            await db.Wallets.Where(w => walletIds.Contains(w.Id)).ExecuteDeleteAsync(ct);
        }

        // The partner may be left over even when the user is not (an older build had none).
        var demoIds = new[] { telegramId, PartnerTelegramIdFor(language) };
        await db.Users.Where(u => demoIds.Contains(u.TelegramUserId)).ExecuteDeleteAsync(ct);

        var user = await BuildAsync(db, language, nowUtc, ct);
        db.ChangeTracker.Clear();
        return user;
    }

    private static async Task<User> BuildAsync(ExpensesDbContext db, string language, DateTime nowUtc, CancellationToken ct)
    {
        var ru = language == Languages.Russian;
        string L(string en, string russian) => ru ? russian : en;
        var today = DateOnly.FromDateTime(nowUtc);
        var random = new Random(today.DayNumber + (ru ? 1 : 0));
        var start = new DateOnly(today.Year, today.Month, 1).AddMonths(-6);

        var user = UserFactory.Create(TelegramIdFor(language), L("Demo", "Демо"), language, nowUtc);
        user.WeeklyReport = false;
        user.MonthlyReport = false;
        user.OnboardingHidden = true;
        user.WalletAlerts = WalletAlertMode.Off;
        user.LastReconciledAtUtc = nowUtc.AddDays(-12);
        user.Categories.AddRange([
            new Category { Name = L("Health", "Здоровье"), Icon = "💊" },
            new Category { Name = L("Fun", "Развлечения"), Icon = "🎬" },
            new Category { Name = L("Subscriptions", "Подписки"), Icon = "📺" }
        ]);
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);

        Category Cat(string icon) => user.Categories.First(c => c.Icon == icon);
        var groceries = Cat("🛒");
        var transport = Cat("🚕");
        var home = Cat("🏠");
        var cafe = Cat("☕");
        var salary = Cat("💼");
        var other = Cat("📦");
        var health = Cat("💊");
        var fun = Cat("🎬");
        var subscriptions = Cat("📺");

        var created = start.ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc);
        var card = new Account { UserId = user.Id, Name = "Ameria Card", Kind = AccountKind.Card, Currency = "AMD", OpeningBalanceMinor = 420_000_00, CardSuffix = "1234", CreatedAtUtc = created };
        var cash = new Account { UserId = user.Id, Name = L("Cash", "Наличные"), Kind = AccountKind.Cash, Currency = "AMD", OpeningBalanceMinor = 60_000_00, CreatedAtUtc = created };
        var rubles = new Account { UserId = user.Id, Name = L("T-Bank (roubles)", "Т-Банк (рубли)"), Kind = AccountKind.Card, Currency = "RUB", OpeningBalanceMinor = 150_000_00, CardSuffix = "5678", CreatedAtUtc = created };
        var deposit = new Account { UserId = user.Id, Name = L("Dollar deposit", "Вклад в долларах"), Kind = AccountKind.Deposit, Currency = "USD", OpeningBalanceMinor = 3_500_00, CreatedAtUtc = created };
        db.Accounts.AddRange(card, cash, rubles, deposit);
        await db.SaveChangesAsync(ct);
        user.DefaultAccountId = card.Id;

        // Debts and things owned
        const long principal = 30_000_000_00;
        const decimal rate = 11m;
        const int term = 240;
        var firstPayment = new DateOnly(today.Year - 3, today.Month, 10);
        var payment = LoanMath.Payment(principal, rate, term);
        var paidBefore = PaymentsBetween(firstPayment, start);
        var mortgage = new Liability
        {
            UserId = user.Id, Name = L("Mortgage, Ameriabank", "Ипотека в Америабанке"), Kind = LiabilityKind.Mortgage, Currency = "AMD",
            PrincipalMinor = principal, AnnualRate = rate, TermMonths = term, FirstPaymentDate = firstPayment,
            MonthlyPaymentMinor = payment, BalanceMinor = LoanMath.BalanceAfter(principal, rate, payment, paidBefore),
            BalanceDate = start, CreatedAtUtc = created
        };
        db.Liabilities.Add(mortgage);

        var flat = new Asset
        {
            UserId = user.Id, Name = L("Flat on Abovyan St.", "Квартира на Абовяна"), Kind = AssetKind.RealEstate, Currency = "AMD", CreatedAtUtc = created,
            Valuations = [new AssetValuation { Date = start, ValueMinor = 43_500_000_00 }, new AssetValuation { Date = today.AddDays(-20), ValueMinor = 45_000_000_00 }]
        };
        var car = new Asset
        {
            UserId = user.Id, Name = "Kia Sportage", Kind = AssetKind.Vehicle, Currency = "AMD", CreatedAtUtc = created,
            Valuations = [new AssetValuation { Date = start, ValueMinor = 9_800_000_00 }, new AssetValuation { Date = today.AddDays(-35), ValueMinor = 9_500_000_00 }]
        };

        var quote = await db.SecurityQuotes.FirstOrDefaultAsync(q => q.Ticker == "SBER", ct);
        if (quote is null)
        {
            quote = new SecurityQuote
            {
                Ticker = "SBER", Name = L("Sberbank", "Сбербанк"), Market = "shares", Board = "TQBR", Currency = "RUB", Price = 310.5m, PriceDate = today,
                NextPayoutDate = today.AddDays(40), NextPayout = 36.5m, UpdatedAtUtc = nowUtc.AddHours(-2)
            };
            db.SecurityQuotes.Add(quote);
        }

        var shares = new Asset
        {
            UserId = user.Id, Name = $"{quote.Name} (SBER)", Kind = AssetKind.Investment, Currency = "RUB", Ticker = "SBER", Quantity = 120,
            CostMinor = 33_600_00, CreatedAtUtc = created,
            Valuations = [new AssetValuation { Date = start, ValueMinor = 34_200_00 }, new AssetValuation { Date = today, ValueMinor = Holdings.ValueMinor(120, quote.Price) }]
        };
        db.Assets.AddRange(flat, car, shares);
        await db.SaveChangesAsync(ct);

        // Regular payments, each with the entries it already recorded
        var entries = new List<Transaction>();
        RecurringTransaction Rule(string note, Category category, TransactionType type, long amount, string currency, Account account, int day, long? liabilityId = null)
        {
            var first = new DateOnly(start.Year, start.Month, Math.Min(day, DateTime.DaysInMonth(start.Year, start.Month)));
            if (first < start)
                first = first.AddMonths(1);

            var rule = new RecurringTransaction
            {
                UserId = user.Id, CategoryId = category.Id, Type = type, AmountMinor = amount, Currency = currency, Note = note,
                Pattern = RecurrencePattern.Monthly, StartDate = first, AccountId = account.Id, LiabilityId = liabilityId, CreatedAtUtc = created
            };

            var index = 0;
            for (var date = first; date <= today; date = PaymentSchedule.Occurrence(RecurrencePattern.Monthly, first, ++index))
            {
                entries.Add(new Transaction
                {
                    UserId = user.Id, CategoryId = category.Id, Type = type, AmountMinor = amount, Currency = currency, Note = note,
                    AccountId = account.Id, OccurredAtUtc = date.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc),
                    CreatedAtUtc = date.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc), Source = TransactionSource.Recurring
                });
                rule.TimesExecuted++;
                rule.LastExecutedAtUtc = date.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc);
            }

            rule.NextRunDate = PaymentSchedule.Occurrence(RecurrencePattern.Monthly, first, index);
            return rule;
        }

        var rules = new[]
        {
            Rule(L("Salary", "Зарплата"), salary, TransactionType.Income, 950_000_00, "AMD", card, 5),
            Rule(L("Mortgage payment", "Платёж по ипотеке"), home, TransactionType.Expense, payment, "AMD", card, 10, mortgage.Id),
            Rule(L("Home internet", "Домашний интернет"), home, TransactionType.Expense, 9_900_00, "AMD", card, 20),
            Rule("Yandex Plus", subscriptions, TransactionType.Expense, 399_00, "RUB", rubles, 12)
        };
        db.RecurringTransactions.AddRange(rules);

        var mortgagePayments = rules[1].TimesExecuted;
        mortgage.BalanceMinor = LoanMath.BalanceAfter(principal, rate, payment, paidBefore + mortgagePayments);
        mortgage.BalanceDate = today;
        rules[1].MaxOccurrences = term - paidBefore;

        // Everyday spending
        (string Note, Category Category, int Min, int Max, double PerWeek)[] habits =
        [
            ("SAS Supermarket", groceries, 6_000, 24_000, 2.2),
            ("Yerevan City", groceries, 3_000, 15_000, 1.5),
            ("Jazzve", cafe, 2_500, 8_000, 1.6),
            ("Tashir Pizza", cafe, 4_000, 11_000, 0.7),
            ("Yandex Go", transport, 900, 3_500, 3.5),
            (L("Pharmacy", "Аптека"), health, 1_500, 9_000, 0.4),
            (L("Cinema", "Кино"), fun, 3_000, 7_000, 0.35),
            ("Wildberries", other, 4_000, 18_000, 0.3)
        ];

        for (var day = start; day <= today; day = day.AddDays(1))
        {
            foreach (var habit in habits)
            {
                if (random.NextDouble() >= habit.PerWeek / 7)
                    continue;

                var at = day.ToDateTime(new TimeOnly(8 + random.Next(13), random.Next(60)), DateTimeKind.Utc);
                if (at > nowUtc)
                    continue;

                var inCash = habit.Category == cafe && random.NextDouble() < 0.3;
                entries.Add(new Transaction
                {
                    UserId = user.Id, CategoryId = habit.Category.Id, Type = TransactionType.Expense,
                    AmountMinor = random.Next(habit.Min / 100, habit.Max / 100 + 1) * 100_00L,
                    Currency = "AMD", Note = habit.Note, AccountId = inCash ? cash.Id : card.Id,
                    OccurredAtUtc = at, CreatedAtUtc = at,
                    Source = random.NextDouble() < 0.5 ? TransactionSource.Bot : random.NextDouble() < 0.6 ? TransactionSource.BankMessage : TransactionSource.App
                });
            }

            // Now and then something from a Russian shop, on the rouble card.
            if (random.NextDouble() < 0.06)
            {
                var at = day.ToDateTime(new TimeOnly(10 + random.Next(10), random.Next(60)), DateTimeKind.Utc);
                if (at <= nowUtc)
                    entries.Add(new Transaction
                    {
                        UserId = user.Id, CategoryId = other.Id, Type = TransactionType.Expense, AmountMinor = random.Next(10, 40) * 100_00L,
                        Currency = "RUB", Note = "Ozon", AccountId = rubles.Id, OccurredAtUtc = at, CreatedAtUtc = at, Source = TransactionSource.BankMessage
                    });
            }
        }

        db.Transactions.AddRange(entries);

        // Cash from the ATM, and a hundred dollars to the deposit each month.
        for (var month = start; month <= today; month = month.AddMonths(1))
        {
            var atm = new DateOnly(month.Year, month.Month, 7).ToDateTime(new TimeOnly(18, 0), DateTimeKind.Utc);
            var save = new DateOnly(month.Year, month.Month, 6).ToDateTime(new TimeOnly(11, 0), DateTimeKind.Utc);
            if (atm <= nowUtc)
                db.Transfers.Add(new Transfer { UserId = user.Id, FromAccountId = card.Id, ToAccountId = cash.Id, FromAmountMinor = 40_000_00, ToAmountMinor = 40_000_00, OccurredAtUtc = atm, CreatedAtUtc = atm });
            if (save <= nowUtc)
                db.Transfers.Add(new Transfer
                {
                    UserId = user.Id, FromAccountId = card.Id, ToAccountId = deposit.Id, FromAmountMinor = 39_400_00, ToAmountMinor = 100_00,
                    Note = L("To savings", "В копилку"), OccurredAtUtc = save, CreatedAtUtc = save
                });
        }

        // Plans
        var monthStart = new DateOnly(today.Year, today.Month, 1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        db.Budgets.AddRange(
            new Budget { UserId = user.Id, CategoryId = groceries.Id, AmountMinor = 250_000_00, Currency = "AMD", Period = BudgetPeriod.Monthly, StartDateUtc = monthStart, EndDateUtc = monthStart.AddMonths(1), CreatedAtUtc = created },
            new Budget { UserId = user.Id, CategoryId = cafe.Id, AmountMinor = 45_000_00, Currency = "AMD", Period = BudgetPeriod.Monthly, StartDateUtc = monthStart, EndDateUtc = monthStart.AddMonths(1), CreatedAtUtc = created },
            new Budget { UserId = user.Id, CategoryId = transport.Id, AmountMinor = 40_000_00, Currency = "AMD", Period = BudgetPeriod.Monthly, StartDateUtc = monthStart, EndDateUtc = monthStart.AddMonths(1), CreatedAtUtc = created });

        db.Reserves.AddRange(
            new Reserve
            {
                UserId = user.Id, Name = L("Car insurance", "Страховка машины"), Kind = ReserveKind.Payment, AmountMinor = 120_000_00, Currency = "AMD",
                IntervalMonths = 12, NextDueDate = today.AddMonths(4), SavedMinor = 70_000_00, CategoryId = transport.Id, CreatedAtUtc = created
            },
            new Reserve
            {
                UserId = user.Id, Name = L("New laptop", "Новый ноутбук"), Kind = ReserveKind.Replacement, AmountMinor = 600_000_00, Currency = "AMD",
                IntervalMonths = 36, NextDueDate = today.AddMonths(20), SavedMinor = 150_000_00, CategoryId = other.Id, CreatedAtUtc = created
            });

        await db.SaveChangesAsync(ct);

        await AddFamilyWalletAsync(db, user, language, today, nowUtc, start, random, ct);

        // The net worth history: a month-end point for each month so far, the current one from the real books.
        var book = await CapitalBook.LoadAsync(db, user.Id, null, nowUtc, ct);
        await book.SnapshotAsync(db, nowUtc, ct);
        await db.SaveChangesAsync(ct);

        var current = await db.NetWorthSnapshots.AsNoTracking().FirstAsync(s => s.BookKey == book.BookKey, ct);
        for (var back = 1; back <= 6; back++)
        {
            var month = current.Month.AddMonths(-back);
            db.NetWorthSnapshots.Add(new NetWorthSnapshot
            {
                BookKey = book.BookKey,
                Month = month,
                AccountsMinor = current.AccountsMinor - back * 210_000_00 + random.Next(-40_000, 40_000) * 100L,
                AssetsMinor = current.AssetsMinor - back * 230_000_00,
                LiabilitiesMinor = current.LiabilitiesMinor + back * (payment - LoanMath.Interest(mortgage.BalanceMinor, rate)),
                UpdatedAtUtc = month.AddMonths(1).AddDays(-1).ToDateTime(new TimeOnly(20, 0), DateTimeKind.Utc)
            });
        }

        await db.SaveChangesAsync(ct);
        return user;
    }

    /// <summary>
    /// "Family": the user and a partner share groceries, home and fun, each paying half. The partner
    /// pays a little more often, so "who owes whom" has something to show, and one settling up is recorded.
    /// </summary>
    private static async Task AddFamilyWalletAsync(
        ExpensesDbContext db, User user, string language, DateOnly today, DateTime nowUtc, DateOnly start, Random random, CancellationToken ct)
    {
        var ru = language == Languages.Russian;
        string L(string en, string russian) => ru ? russian : en;
        var created = start.ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc);

        var partner = UserFactory.Create(PartnerTelegramIdFor(language), L("Anna", "Анна"), language, nowUtc);
        partner.WeeklyReport = false;
        partner.MonthlyReport = false;
        partner.OnboardingHidden = true;
        partner.WalletAlerts = WalletAlertMode.Off;
        db.Users.Add(partner);
        await db.SaveChangesAsync(ct);

        var wallet = new Wallet
        {
            Name = L("Family", "Семья"),
            InviteCode = $"demo-{language}",
            SplitEnabled = true,
            SplitSince = start,
            CreatedAtUtc = created,
            Members =
            [
                new WalletMember { UserId = user.Id, Role = WalletRole.Owner, JoinedAtUtc = created },
                new WalletMember { UserId = partner.Id, Role = WalletRole.Member, JoinedAtUtc = created }
            ]
        };
        db.Wallets.Add(wallet);
        await db.SaveChangesAsync(ct);
        await WalletBooks.SeedAsync(db, wallet.Id, user.Id, ct);

        var categories = await db.Categories.Where(c => c.WalletId == wallet.Id).ToListAsync(ct);
        Category Cat(string icon) => categories.First(c => c.Icon == icon);

        (string Note, Category Category, int Min, int Max, double PerWeek)[] shared =
        [
            ("Carrefour", Cat("🛒"), 12_000, 45_000, 1.3),
            (L("Utilities", "Коммуналка"), Cat("🏠"), 18_000, 32_000, 0.23),
            (L("Restaurant", "Ресторан"), Cat("☕"), 15_000, 40_000, 0.35)
        ];

        var entries = new List<Transaction>();
        for (var day = start; day <= today; day = day.AddDays(1))
        {
            foreach (var habit in shared)
            {
                if (random.NextDouble() >= habit.PerWeek / 7)
                    continue;

                var at = day.ToDateTime(new TimeOnly(10 + random.Next(11), random.Next(60)), DateTimeKind.Utc);
                if (at > nowUtc)
                    continue;

                var author = random.NextDouble() < 0.6 ? partner : user;
                entries.Add(new Transaction
                {
                    UserId = author.Id, WalletId = wallet.Id, CategoryId = habit.Category.Id, Type = TransactionType.Expense,
                    AmountMinor = random.Next(habit.Min / 100, habit.Max / 100 + 1) * 100_00L, Currency = "AMD", Note = habit.Note,
                    OccurredAtUtc = at, CreatedAtUtc = at, Source = TransactionSource.Bot
                });
            }
        }

        db.Transactions.AddRange(entries);

        var settledAt = today.AddDays(-14).ToDateTime(new TimeOnly(19, 0), DateTimeKind.Utc);
        db.WalletSettlements.Add(new WalletSettlement
        {
            WalletId = wallet.Id, FromUserId = user.Id, ToUserId = partner.Id, AmountMinor = 50_000_00, Currency = "AMD",
            OccurredAtUtc = settledAt, CreatedByUserId = user.Id, CreatedAtUtc = settledAt
        });

        db.Budgets.Add(new Budget
        {
            UserId = user.Id, WalletId = wallet.Id, CategoryId = Cat("🛒").Id, AmountMinor = 200_000_00, Currency = "AMD", Period = BudgetPeriod.Monthly,
            StartDateUtc = new DateOnly(today.Year, today.Month, 1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            EndDateUtc = new DateOnly(today.Year, today.Month, 1).AddMonths(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), CreatedAtUtc = created
        });

        await db.SaveChangesAsync(ct);
    }

    /// <summary>Monthly payments made from <paramref name="first"/> up to (not including) <paramref name="until"/>.</summary>
    private static int PaymentsBetween(DateOnly first, DateOnly until)
    {
        var count = 0;
        while (PaymentSchedule.Occurrence(RecurrencePattern.Monthly, first, count) < until)
            count++;
        return count;
    }
}
