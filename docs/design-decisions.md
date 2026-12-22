# Design decisions

Why the code is the way it is. The four that took the most thought are told in the [README](../readme.md#the-hard-parts).

## Money and time

### Money is `long` minor units

Amounts are cents or luma in a `long`, together with an ISO currency code. No floating-point rounding errors; conversions round once, explicitly.

### Totals are converted at the rate of each transaction's day

Amounts in different currencies are never summed raw. The Worker keeps one row per currency pair per day instead of overwriting yesterday's rates, and fills in past days that transactions need from the feed's archive (a few requests per run, skipping weekends and holidays the archive has no rate for). `RateHistory` (in the Data project, shared by the API and the Worker) converts each amount at the latest rate on or before its day, so last January's $100 stays January's dram figure. Summaries, wallet summaries, budgets, goals, reminders and reports all count every currency this way; results are flagged approximate when they had to use built-in fallback rates or a rate more than two weeks away from the day.

### A debt's payment is an ordinary regular payment

Rather than a second scheduler for loans, `RecurringTransaction.LiabilityId` links the payment to its debt: the Worker records it like any other rule (`RecurringRuns`), and the same call lowers the debt by the payment's principal part (`LiabilityPayments`, `LoanMath`). Early repayment and a balance taken from the bank recount the rule's number of payments or its amount, so the plan, the forecast and the capital screen always agree. Schedules are counted from the first date (`PaymentSchedule`), so a payment on the 31st comes back to the 31st after February.

### Net worth is snapshotted, not recomputed

Asset values and debts change by hand, so the past can't be derived from transactions alone; `NetWorthSnapshots` keeps one row per book and month in AMD (the month's last state wins), written by the Worker daily and on every capital change, and converted at each month's own rate when shown.

### Securities are assets with a ticker

Rather than a separate portfolio model, an `Asset` may carry a Moscow Exchange ticker, units and cost; its value is still a daily `AssetValuation`, so net worth, history, reconciliation and reports need nothing new. `MoexIss` reads ISS answers by column name (columns come and go), finds the primary board, prices bonds at percent of face plus the accrued coupon, and `SecurityQuotes` caches one quote per ticker for everyone. Trades use average cost; buying moves money out of an account as a transfer, not spending.

## Two processes, one database

### Two processes, no lost money

The API and the Worker change the same rows, so debts, reserves, holdings and recurring rules carry a version that is an EF Core concurrency token: of two writers that read the same row, the second one fails instead of undoing the first. What happens next depends on the change. A relative one ("100 000 off the debt", "10 000 more set aside") is run again from a fresh read (`ConcurrentWrites.RetryAsync`). "Pay now" isn't: the winner may have recorded that very payment, and a retry would pay the one after it, so the user gets a 409. A unique `(RecurringTransactionId, DueDate)` index says the same thing in the database: one payment, one entry. The bot's buttons are covered too, because Telegram repeats an update the Worker didn't confirm before a restart: an entry is keyed by the question it answers, and buttons that stay on screen are remembered by callback id in the same commit as the change (`ProcessedCallbacks`).

### Creating a transaction is idempotent

`POST /api/v1/transactions` accepts an `Idempotency-Key` header. The key is stored on the transaction under a unique `(UserId, IdempotencyKey)` index: a repeated request returns the original transaction, a concurrent duplicate loses the race on the index and gets the same answer, and reusing a key for a different amount, currency, type, category or wallet is rejected with 422. The Mini App generates one key per form, so a double tap or a network retry can't record the same entry twice.

### Notifications go through a transactional outbox

Nobody calls Telegram in the middle of business logic: the API and the Worker add an `OutboxMessages` row in the same `SaveChanges` as the change it is about (a wallet transaction, a reminder's `NotificationLogs` entry), so a message exists if and only if that change was committed. `OutboxDispatcher`, a separate hosted service in the Worker, delivers due messages, records each outcome right after sending, retries transient failures (network, 5xx, 429 with Telegram's `retry_after`) with exponential backoff up to 8 attempts, and drops permanent ones (bot blocked). A slow Telegram therefore never blocks the bot or an API request.

### Scheduled notifications are queued once

Every reminder, weekly report and budget alert is recorded in `NotificationLogs` with a unique `(UserId, Kind, Key)` index, together with its outbox message. The Worker checks it before queueing, so restarts or a second instance never queue the same message twice.

### Two databases, one model

SQLite is the default and what production runs on: two processes on one machine, a file to back up, nothing to install in 1 GB of memory. `Database:Provider=Postgres` opens PostgreSQL instead. A migration spells out column types, so each database has its own set (`ExpensesBot.Data/Migrations`, `ExpensesBot.Data.Postgres/Migrations`), and a test fails when a changed entity is missing from either. The differences are held in two places: times are "timestamp with time zone" there, which accepts only UTC, and the Unicode `lower()` that SQLite lacks is registered on each of its connections. CI runs every server test on both. Both processes apply migrations at startup under EF Core's migration lock, whichever comes first; a relative SQLite path is resolved against the repository root, so both open the same file.

## Who may do what

### Authentication without passwords

The Mini App sends Telegram's signed `initData`; the API checks the HMAC-SHA256 signature with the bot token ([Telegram docs](https://core.telegram.org/bots/webapps#validating-data-received-via-the-mini-app)), rejects stale data, and creates the user on first visit. See `TelegramInitDataValidator`.

### Standard ASP.NET Core auth pipeline

`TelegramAuthenticationHandler` turns a valid `initData` into a `ClaimsPrincipal` (creating the user on first visit); route groups use `.RequireAuthorization()` and endpoints just read `user.GetUserId()`.

### Development login is Development-only

For local work the API also accepts `X-Dev-User-Id`, but only when `ASPNETCORE_ENVIRONMENT=Development`, and Release builds of the client never send it. A test starts the API as Production and checks that the header is ignored.

### Resource-level authorization for shared wallets

Authentication says who the user is; `WalletService` decides per wallet: non-members get 404 (existence isn't revealed), members can read and record, only the owner may rename, re-key the invite, change settings, remove members or delete (403). By default members may also fix and delete each other's entries (`Wallets.MembersEditAll`, the owner can turn it off); moving an entry out of the wallet and its personal tags stay the author's. A transaction keeps its author as owner, so personal statistics and edit rights don't change; leaving or deleting a wallet turns its transactions back into personal ones (`ON DELETE SET NULL`). Joining is shared by the API and the bot (`WalletInvites` in the Data project).

### A public demo without a second deployment

With `Demo:Enabled`, `Authorization: demo ru` signs in as a made-up user (negative Telegram id) that `DemoData` builds deterministically for the day; a middleware turns every non-GET request from it into 403, its visitors are rate-limited by address, the outbox drops anything queued for it, and the usage statistics leave it out. The client sends that header when opened outside Telegram with `?demo=…` and shows a banner.

## A family's books

### A wallet is a book of its own

Categories carry an optional `WalletId`: personal ones have none, a wallet's are shared by its members, so a family sees one “Groceries” instead of one per person. A new wallet starts with a copy of its creator's categories (existing wallets got theirs once at API start-up, `WalletBooks.UpgradeWalletsAsync`). An entry always takes a category from its own book; whenever it changes books — moved in the edit form or by the bot's button, sent by an older client with a personal category, or returned to its author when they leave or the wallet is deleted — `WalletBooks.MapCategoryAsync` finds the same-named category there or creates it, so nothing ends up uncategorised. Budgets, goals and recurring rules carry the same optional `WalletId`: a wallet's budget counts every member's expenses there and alerts every member, a wallet's goal grows with anyone's contributions, a wallet's rule records into the wallet, and any member may change them. A member who leaves takes their recurring rules back as personal ones.

### Shared by default, personal on request

A couple keeping a family budget records almost everything into it, so `Users.DefaultWalletId` is set by the first wallet a user creates or joins (and by a migration for existing members) and cleared when they leave; `DefaultWallet.ResolveAsync` decides where a new entry goes for the API and the bot. The bot strips a wallet word at either end of a message (`WalletWords`), and the button under a recorded entry moves it with `mv:{transactionId}:{walletId}`; members are notified through the same outbox code (`WalletNotifications`, now in the Data project) wherever the entry was recorded.

## The bot and its texts

### The bot is stateless, one class per feature

`TelegramBotHandler` only routes: each feature (`EntryHandler`, `SplitHandler`, `ReserveHandler`…) lists the commands and the buttons it answers, and a test per conversation runs them over a fake Telegram. Nothing about a chat is kept in memory: type, amount, currency and category travel inside the button's `callback_data` (`tx:e:1500:AMD:12`, at most 64 bytes). The note doesn't fit, so the bot's question is sent as a reply to the user's message and the handler re-parses the note from `reply_to_message`. The confirmation message is edited after recording, so a second tap can't create a duplicate.

### Free-form input is a pure function

`BotEntryParser` (regex: amount first or last, sign, currency symbol or English/Russian word, `k`/`к`/`тыс` multiplier) and `CategoryGuesser` (same note before → category name in the note → keywords) have no I/O and are covered by table-driven tests.

### Typed, compile-checked localization

There are no resource files: `UiText` (Mini App), `BotText` (bot chat) and `MessageText` (texts the API and the Worker share: notifications, default categories, CSV headers, automatic notes) expose one property per string, and each property passes both translations to `Pick(en, ru)`. A missing translation is a compile error, a translator sees both languages side by side, and the Mini App switches language instantly because the current `UiText` is a cascading value. The language lives in the user's profile (`Users.Language`), so scheduled notifications and wallet messages are written in each recipient's language. New accounts take it from Telegram's `language_code` (`ru*` → Russian, anything else → English); accounts created before localization were migrated to Russian, the only language the app had. The bot's parser and category guesser accept both languages regardless of the setting.

## The API

### Thin endpoints, testable services

Business rules live in application services that return `Result<T>` instead of throwing; endpoints map results to HTTP, and errors are returned as RFC 9457 problem details. Services are unit-tested directly against SQLite, without HTTP.

### Versioned API

Endpoints are mapped into an `Asp.Versioning` version set under `/api/v{version}` (`/api/v1/transactions`), so the version is visible in logs, links and caches, and a future v2 can live next to v1. Responses list `api-supported-versions`; an unknown version gets 404. `Asp.Versioning.OpenApi` produces one OpenAPI document per version, and a document transformer declares both authentication schemes so Scalar can send authorised requests.

### Rate limiting on both entry points

The API uses ASP.NET Core's `AddRateLimiter` with one token bucket per user (per IP before authentication): a burst of 60 requests, because opening the Mini App fires about ten at once, refilled at 120 per minute. Over the limit it answers 429 with `Retry-After` and a problem-details body; health probes are exempt. The bot has its own per-user bucket (burst 10, 30 updates per minute): extra updates are dropped, pressed buttons are still answered so their spinner stops, and the user is told to slow down at most once a minute.

### MCP over the same services

The MCP tools (`Mcp/FinanceTools.cs`) are thin wrappers over the application services the HTTP endpoints use, so validation, books and permissions are identical. Programs sign in with personal access tokens (`eb_…`, only the SHA-256 is stored), which can be made and revoked only from the Mini App.

## Seeing what happens

### Observability through OpenTelemetry

Both services log through Serilog (readable lines in Development, compact JSON elsewhere) and export traces, metrics and logs over OTLP whenever `OTEL_EXPORTER_OTLP_ENDPOINT` is set, so any OpenTelemetry backend works and the Aspire dashboard works with no extra setup. Traces cover incoming requests, EF Core queries and outgoing HTTP; the Worker, which has no incoming requests, opens its own spans per bot update, maintenance run and outbox delivery. Custom metrics: `expensesbot.transactions.created` (by source: api, bot, recurring), `expensesbot.outbox.attempts` (by kind and outcome), `expensesbot.bot.updates`. Telegram URLs carry the bot token, so the HTTP instrumentation records them with the token masked.

### Health checks that mean something

`/health` returns a JSON report for the database (EF Core), the Telegram Bot API (`getMe`, cached for a minute) and whether the public demo is switched on. Telegram being down makes the API *Degraded*, not *Unhealthy*: the Mini App keeps working, because `initData` is verified offline. `/alive` is a dependency-free liveness probe.
