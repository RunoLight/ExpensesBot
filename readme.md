# ExpensesBot

[![CI](https://github.com/runolight/ExpensesBot/actions/workflows/ci.yml/badge.svg)](https://github.com/runolight/ExpensesBot/actions/workflows/ci.yml)
[![Line coverage](https://runolight.github.io/ExpensesBot/coverage/badge_linecoverage.svg)](https://runolight.github.io/ExpensesBot/coverage/)
[![Branch coverage](https://runolight.github.io/ExpensesBot/coverage/badge_branchcoverage.svg)](https://runolight.github.io/ExpensesBot/coverage/)

A personal finance tracker that lives inside Telegram: a chat bot for quick
entries and a Blazor WebAssembly **Telegram Mini App** for everything else.
Built with .NET 10, ASP.NET Core Minimal APIs and EF Core.

> The Mini App and the bot speak English (the default) and Russian; the code and docs are in English.

**[▶ Try the demo](https://runolight.github.io/ExpensesBot/?demo=en)** — the Mini App in a browser with a made-up household
(half a year of entries, accounts in three currencies, a mortgage, a flat, shares by ticker), rebuilt every day and read-only.
[In Russian](https://runolight.github.io/ExpensesBot/?demo=ru).
**[API reference](https://expensesbot.redlightforge.com/docs)** — OpenAPI + Scalar, with requests you can send to the same demo.

![The Mini App: summary, accounts, capital, reports and planning](docs/screenshots/overview.png)

<details>
<summary>A tour of every tab (GIF) and full-size screenshots</summary>

<img src="docs/screenshots/tour.gif" width="360" alt="A tour of the Mini App's tabs">

| | | | |
|---|---|---|---|
| ![Home](docs/screenshots/home.png) | ![History](docs/screenshots/history.png) | ![Accounts](docs/screenshots/accounts.png) | ![Capital](docs/screenshots/capital.png) |
| ![Charts](docs/screenshots/charts.png) | ![Reports](docs/screenshots/reports.png) | ![Planning](docs/screenshots/planning.png) | ![Manage](docs/screenshots/manage.png) |

</details>

## What it does

- **Record in two taps** — send `1500 кофе`, `+50000 зарплата` or `20$ такси` to the bot; it parses amount, currency, type and note, then offers category buttons with its best guess first.
- **Mini App dashboard** — income, expenses and balance converted into one display currency; spending by category and by month; search, filter, sort.
- **Multi-currency** — AMD, USD and RUB; one currency to show totals in and another to record new entries in by default (live on drams, think in dollars) with daily rates from the Central Bank of Russia; every transaction is converted at the rate of its own day.
- **Budgets** per category or overall, every month or for your own dates, with a Telegram alert at 90%.
- **Savings goals** with contributions and progress.
- **Reserves for rare payments** (sinking funds): insurance once a year, a car service, a laptop every three years — how much to put aside this month, what is set aside, an optional savings account the money moves into, “Paid” records the expense and moves the due date on, and a reminder a month before.
- **Regular payments and income** — rent on the 5th, water every 3 months, insurance every 1 March, a loan's 30 payments: the first date fixes the day, a rule ends after a number of payments or on a date, records to an account, and catches up on its own day if the Worker was down; paying early keeps the next payment on its day.
- **Capital** — assets (a flat, a car, investments) with a history of valuations, debts (mortgage, loans, cards) with rate, schedule and early repayment that shortens the term or lowers the payment; a debt's payment is a regular payment that lowers its balance. Net worth (accounts + assets − debts) is kept month by month, per book (yours or a wallet's).
- **Investments by ticker** — shares, bonds and funds from the Moscow Exchange (`SBER`, `SU26238RMFS4`, `TMOS`): the price comes from the exchange's public ISS API every hour, the holding shows units × price and the gain since bought; buying and selling keep the average cost and tell the realised result, money moves to or from an account; the next dividend or coupon is shown and announced a week before the record date, and a received one is recorded as income.
- **Reconciliation** — one screen in the app to bring every number back in line with reality: balances from the bank, money not in any account yet, what assets are worth, what is still owed, reserve and regular payment amounts, budget limits. Only what changed is saved, all of it in one transaction.
- **Reports** — income, spending and the share kept month by month, where the money goes, this month's budgets against spending, the net worth's history and structure by kind and currency, and the balance expected over the next 12 months (the plan plus the usual spending outside it), with how many months the money would last.
- **MCP server** — Claude or any MCP client can do all of the above as you: `/mcp` (Streamable HTTP) with a personal access token made in the app.
- **Shared wallets** — a family budget: invite people by code or `t.me/<bot>?start=join_CODE`, see who spent what; the other members get a message about each entry. The first wallet you create or join becomes where new entries go, from the bot and the app alike; `лично 500 кофе` / `500 coffee personal` or the “→ 👤 Personal” button under a recorded entry keep one personal, `/wallet` changes the default.
- **Tags**, **CSV export and import** (the export can be re-imported).
- **Bank SMS and pushes** — forward a bank's notification to the bot (Sber, T-Bank, Ameriabank, ACBA and others, in Russian, English or Armenian): it reads the amount, direction, merchant, card and balance, records it to the account with that card's last digits, suggests the category the merchant had last time, warns about a likely duplicate and offers to set the account to the balance the bank reported. Phone automations (iOS Shortcuts, MacroDroid) can post the SMS to `/api/v1/capture/bank-message` with a personal token.
- **Who owes whom** — a shared wallet can split its spending: each member's share (equal, or 60/40 and the like), what everyone paid, their balance and the fewest payments that even everybody out; "paid back" is one tap in the app or under `/split` in the bot, and the other side is told.
- **Receipts** — send the bot a photo of a receipt: a Russian fiscal receipt's QR code gives the total, the time and whether it's a refund, exactly and offline; other receipts are read by an OpenAI-compatible vision model when a key is set. The entry then goes the bank message's way: account, duplicate check, the category the shop had last time.
- **Android app** — the same screens as the Mini App in a native app (.NET MAUI Blazor Hybrid), signed in by confirming in the bot. It records bank apps' notifications as they arrive (only from the apps you tick, queued while offline) and takes receipt photos through "Share". See [docs/android.md](docs/android.md).
- **Apple Pay, automatically** — the iPhone's Shortcuts “Transaction” automation posts each phone payment to `/api/v1/capture/payment` (the amount as the phone formats it, the merchant, the card's name); the Manage tab has the step-by-step recipe.
- **First steps** — a newcomer gets three steps in the bot instead of a list of commands, a tip after the first entry, and a checklist in the app (record, accounts, a plan, auto-capture, capital) that ticks itself from the data; the developer's statistics show how far people get.
- **Statement import** — any bank's CSV (columns recognised by the header, UTF-8 or Windows-1251) or the app's own export: a preview of new rows, rows already recorded and unreadable ones, then the import into the statement's account.
- **Voice** — a voice message to the bot (“полторы тысячи кофе”) is transcribed (an OpenAI-compatible service, optional) and recorded like a typed one.
- **Undo** — a ↩️ button under every entry recorded from the chat, and `/undo` for the latest one.
- **English and Russian** — a new account starts in the language of the user's Telegram app; the language switch in the Mini App's profile or `/language` in the bot switches the app, the bot and notifications together.
- **💡 Suggest an idea** — a form in the profile and `/idea` in the bot; the Worker forwards each one to the developer's Telegram chat.
- **Notifications** — evening reminder, weekly and/or monthly report (the monthly one, on the 1st, with a button to reconcile), budget alerts, reserve reminders, shared-wallet entries (each one, an evening digest per wallet, or none — the member's choice); `/report` in chat.

## Frontend

The screens are plain Razor components and two stylesheets in `ExpensesBot.UI` (a Razor class library): no CSS framework, no SCSS, no build step. Two hosts use them: `ExpensesBot.Client` (Blazor WebAssembly, the Telegram Mini App) and `ExpensesBot.Mobile` (the Android app). Static files are served to both at `_content/ExpensesBot.UI/`.

| File | Purpose |
|---|---|
| `wwwroot/css/tokens.css` | Design tokens: colours, typography, radii, shadows. One `.expenses-app.dark` block overrides them for the dark theme; inside Telegram, `html.tg-theme` (in `app.css`) maps them onto the user's Telegram theme. |
| `wwwroot/css/app.css` | Base styles and component styles (BEM: `card`, `card__header`, `btn--primary`), plus Blazor's loading and error UI. |
| `wwwroot/js/telegram.js` | Telegram Mini App bridge (`initData`, start parameter, theme, language, native confirm dialogs, the Back and main buttons, haptics, header colours) and CSV file helpers. Every native call checks that it runs inside Telegram and its Bot API version, so on the site and in the Android app it does nothing and the page keeps its own buttons. |
| `Localization/UiText.cs` | Every UI string in English and Russian; `LanguageState` holds the current one and `App.razor` cascades it to all components. |

`Pages/Home.razor` composes the page and owns the data; each panel in `Components/` owns its own form and open/closed state and reports back through callbacks.

| Component | Purpose |
|---|---|
| `AppHeader` | Title, help and the profile button (showing the display currency) |
| `TabBar` | The sections as a bar along the bottom: Home (summary and history by day), Accounts, Capital, Reports (charts and reports), Planning, More (categories, wallets, MCP, auto-capture) |
| `Icon` | Interface icons as inline SVG in one stroke style (Lucide shapes); emoji stay for categories and accounts |
| `RowActions` | A row's actions behind one “⋯” button, spelled out in a sheet; changing ones are hidden in the read-only demo |
| `TrendChart`, `MonthBars`, `LineChart` | A balance by month as a line on a scale that hugs the values, flows by month as bars; tapping shows a month's value |
| `Accounts` | Accounts of the shown book with balances and the total, ⇄ transfers (exchange with two amounts), ⚖️ reconciling with the bank, recent transfers and corrections |
| `ContextSwitch` | “👤 Mine · 👥 Family”: whose entries the summary, charts and history show (and where new ones go); hidden without wallets |
| `ProfileModal` | Display and entry currencies, where new entries go, “💡 Suggest an idea” (opens `FeedbackModal`), language, theme, CSV import and export, account deletion; at the bottom the open-source note, links to the repository and to issues for feedback, and the app and server versions |
| `HelpModal` | In-app guide: bot notifications, bot commands, currencies, recurring rules, budgets, goals |
| `Modal` | A sheet from the bottom on a phone, a card on a wide screen; registers with `BackStack` so Telegram's Back button closes it |
| `PanelHeader` | Panel title with an add/close toggle and optional extra buttons |
| `TypeToggle`, `CurrencySelect`, `CategorySelect` | Form inputs shared by every form (`@bind-Value`) |
| `ProgressCard`, `ProgressBar` | Budget and goal cards with a coloured progress bar |
| `BarRow`, `PieChart` | Breakdown charts (hand-rolled SVG, culture-invariant); a category has one colour in all of them |
| `TagSelector`, `TagChip` | Tag picking and creation in the transaction form; read-only tag labels in history |
| `TransactionList`, `SearchFilterBar` | History with client-side search, category and tag filters, and sort |
| `EmptyState`, `ErrorBanner` | Placeholders and dismissible errors |

Conventions: colours come from tokens, never inline styles except data-driven values (bar widths, category and tag colours); confirmations go through `IJSRuntime.ConfirmAsync`, which uses Telegram's native dialog inside the Mini App.

## Architecture

```mermaid
flowchart LR
    U([Telegram user]) -- chat --> TG[Telegram Bot API]
    U -- opens Mini App --> C[ExpensesBot.Client<br/>Blazor WASM on GitHub Pages]
    C -- "HTTPS + Authorization: tma &lt;initData&gt;" --> A[ExpensesBot.Api<br/>Minimal API]
    W[ExpensesBot.Worker<br/>Hosted service] -- long polling / sendMessage --> TG
    W -- daily rates --> CBR[(cbr-xml-daily.ru)]
    W -- hourly prices --> MOEX[(iss.moex.com)]
    AI([Claude / MCP client]) -- "Bearer eb_… /mcp" --> A
    P([Phone automation]) -- "Bearer eb_… /capture" --> A
    M[ExpensesBot.Mobile<br/>Android, MAUI Blazor Hybrid] -- "Bearer eb_… (device token)" --> A
    A --> DB[(SQLite)]
    W --> DB
```

| Project | Responsibility |
|---|---|
| `ExpensesBot.Api` | REST API. `Authentication/` — ASP.NET Core authentication handler for Telegram `initData`; `Application/` — one service per feature (transactions, summary, budgets, goals, …) returning `Result<T>`; `Endpoints/` — thin Minimal API mappings; `Contracts/` — request/response records. Applies EF Core migrations on startup. |
| `ExpensesBot.UI` | The app's screens (Razor class library): components, pages, localization, the API client, and the phone's capture queue. |
| `ExpensesBot.Client` | Blazor WebAssembly host of `ExpensesBot.UI`: the Telegram Mini App, deployed to GitHub Pages. |
| `ExpensesBot.Mobile` | Android host of `ExpensesBot.UI` (.NET MAUI Blazor Hybrid): sign-in through the bot, bank notifications, receipts by "Share". Built by its own workflow; not in the solution (needs the MAUI workload). See [docs/android.md](docs/android.md). |
| `ExpensesBot.ServiceDefaults` | Shared host setup (the Aspire "service defaults" pattern): Serilog, OpenTelemetry traces and metrics, `/health` and `/alive`. |
| `ExpensesBot.AppHost` | .NET Aspire AppHost: runs the API, the Worker and the client together with the Aspire dashboard (local development only). |
| `ExpensesBot.Data` | EF Core model, migrations, and shared rules: supported currencies, new-user defaults, database path resolution. |
| `ExpensesBot.Worker` | Telegram bot (long polling), recurring transactions, scheduled notifications, the outbox dispatcher, exchange-rate updates. |
| `*.Tests` | xUnit tests: API integration tests on in-memory SQLite, bUnit component tests, Worker and Data unit tests, and storage scenarios on both SQLite and PostgreSQL (`ExpensesBot.Postgres.Tests`). |

## Design decisions

- **Money is stored as `long` minor units** (cents/luma) together with an ISO currency code. No floating-point rounding errors; conversions round once, explicitly.
- **Authentication without passwords.** The Mini App sends Telegram's signed `initData`; the API checks the HMAC-SHA256 signature with the bot token ([Telegram docs](https://core.telegram.org/bots/webapps#validating-data-received-via-the-mini-app)), rejects stale data, and creates the user on first visit. See `TelegramInitDataValidator`.
- **Standard ASP.NET Core auth pipeline.** `TelegramAuthenticationHandler` turns a valid `initData` into a `ClaimsPrincipal` (creating the user on first visit); route groups use `.RequireAuthorization()` and endpoints just read `user.GetUserId()`.
- **Typed, compile-checked localization.** There are no resource files: `UiText` (Mini App), `BotText` (bot chat) and `MessageText` (texts the API and the Worker share: notifications, default categories, CSV headers, automatic notes) expose one property per string, and each property passes both translations to `Pick(en, ru)`. A missing translation is a compile error, a translator sees both languages side by side, and the Mini App switches language instantly because the current `UiText` is a cascading value. The language lives in the user's profile (`Users.Language`), so scheduled notifications and wallet messages are written in each recipient's language. New accounts take it from Telegram's `language_code` (`ru*` → Russian, anything else → English); accounts created before localization were migrated to Russian, the only language the app had. The bot's parser and category guesser accept both languages regardless of the setting.
- **Thin endpoints, testable services.** Business rules live in application services that return `Result<T>` instead of throwing; endpoints map results to HTTP, and errors are returned as RFC 9457 problem details. Services are unit-tested directly against SQLite, without HTTP.
- **Development login is Development-only.** For local work the API also accepts `X-Dev-User-Id`, but only when `ASPNETCORE_ENVIRONMENT=Development`, and Release builds of the client never send it. A test starts the API as Production and checks that the header is ignored.
- **Cross-currency totals are converted, never summed raw — at the rate of each transaction's day.** The Worker keeps one row per currency pair per day instead of overwriting yesterday's rates, and fills in past days that transactions need from the feed's archive (a few requests per run, skipping weekends and holidays the archive has no rate for). `RateHistory` (in the Data project, shared by the API and the Worker) converts each amount at the latest rate on or before its day, so last January's $100 stays January's dram figure. Summaries, wallet summaries, budgets, goals, reminders and reports all count every currency this way; results are flagged approximate when they had to use built-in fallback rates or a rate more than two weeks away from the day.
- **The bot is stateless.** One handler serves every chat, so type, amount, currency and category travel inside the button's `callback_data` (`tx:e:1500:AMD:12`, at most 64 bytes). The note doesn't fit, so the bot's question is sent as a reply to the user's message and the handler re-parses the note from `reply_to_message`. The confirmation message is edited after recording, so a second tap can't create a duplicate.
- **Free-form input is a pure function.** `BotEntryParser` (regex: amount first or last, sign, currency symbol or English/Russian word, `k`/`к`/`тыс` multiplier) and `CategoryGuesser` (same note before → category name in the note → keywords) have no I/O and are covered by table-driven tests.
- **Resource-level authorization for shared wallets.** Authentication says who the user is; `WalletService` decides per wallet: non-members get 404 (existence isn't revealed), members can read and record, only the owner may rename, re-key the invite, change settings, remove members or delete (403). By default members may also fix and delete each other's entries (`Wallets.MembersEditAll`, the owner can turn it off); moving an entry out of the wallet and its personal tags stay the author's. A transaction keeps its author as owner, so personal statistics and edit rights don't change; leaving or deleting a wallet turns its transactions back into personal ones (`ON DELETE SET NULL`). Joining is shared by the API and the bot (`WalletInvites` in the Data project).
- **Shared by default, personal on request.** A couple keeping a family budget records almost everything into it, so `Users.DefaultWalletId` is set by the first wallet a user creates or joins (and by a migration for existing members) and cleared when they leave; `DefaultWallet.ResolveAsync` decides where a new entry goes for the API and the bot. The bot strips a wallet word at either end of a message (`WalletWords`), and the button under a recorded entry moves it with `mv:{transactionId}:{walletId}`; members are notified through the same outbox code (`WalletNotifications`, now in the Data project) wherever the entry was recorded.
- **A wallet is a book of its own.** Categories carry an optional `WalletId`: personal ones have none, a wallet's are shared by its members, so a family sees one “Groceries” instead of one per person. A new wallet starts with a copy of its creator's categories (existing wallets got theirs once at API start-up, `WalletBooks.UpgradeWalletsAsync`). An entry always takes a category from its own book; whenever it changes books — moved in the edit form or by the bot's button, sent by an older client with a personal category, or returned to its author when they leave or the wallet is deleted — `WalletBooks.MapCategoryAsync` finds the same-named category there or creates it, so nothing ends up uncategorised. Budgets, goals and recurring rules carry the same optional `WalletId`: a wallet's budget counts every member's expenses there and alerts every member, a wallet's goal grows with anyone's contributions, a wallet's rule records into the wallet, and any member may change them. A member who leaves takes their recurring rules back as personal ones.
- **Creating a transaction is idempotent.** `POST /api/v1/transactions` accepts an `Idempotency-Key` header. The key is stored on the transaction under a unique `(UserId, IdempotencyKey)` index: a repeated request returns the original transaction, a concurrent duplicate loses the race on the index and gets the same answer, and reusing a key for a different amount, currency, type, category or wallet is rejected with 422. The Mini App generates one key per form, so a double tap or a network retry can't record the same entry twice.
- **Two processes, no lost money.** The API and the Worker change the same rows, so debts, reserves, holdings and recurring rules carry a version that is an EF Core concurrency token: of two writers that read the same row, the second one fails instead of undoing the first. What happens next depends on the change. A relative one ("100 000 off the debt", "10 000 more set aside") is run again from a fresh read (`ConcurrentWrites.RetryAsync`). "Pay now" isn't: the winner may have recorded that very payment, and a retry would pay the one after it, so the user gets a 409. A unique `(RecurringTransactionId, DueDate)` index says the same thing in the database: one payment, one entry. The bot's buttons are covered too, because Telegram repeats an update the Worker didn't confirm before a restart: an entry is keyed by the question it answers, and buttons that stay on screen are remembered by callback id in the same commit as the change (`ProcessedCallbacks`).
- **A debt's payment is an ordinary regular payment.** Rather than a second scheduler for loans, `RecurringTransaction.LiabilityId` links the payment to its debt: the Worker records it like any other rule (`RecurringRuns`), and the same call lowers the debt by the payment's principal part (`LiabilityPayments`, `LoanMath`). Early repayment and a balance taken from the bank recount the rule's number of payments or its amount, so the plan, the forecast and the capital screen always agree. Schedules are counted from the first date (`PaymentSchedule`), so a payment on the 31st comes back to the 31st after February.
- **Net worth is snapshotted, not recomputed.** Asset values and debts change by hand, so the past can't be derived from transactions alone; `NetWorthSnapshots` keeps one row per book and month in AMD (the month's last state wins), written by the Worker daily and on every capital change, and converted at each month's own rate when shown.
- **MCP over the same services.** The MCP tools (`Mcp/FinanceTools.cs`) are thin wrappers over the application services the HTTP endpoints use, so validation, books and permissions are identical. Programs sign in with personal access tokens (`eb_…`, only the SHA-256 is stored), which can be made and revoked only from the Mini App.
- **Notifications go through a transactional outbox.** Nobody calls Telegram in the middle of business logic: the API and the Worker add an `OutboxMessages` row in the same `SaveChanges` as the change it is about (a wallet transaction, a reminder's `NotificationLogs` entry), so a message exists if and only if that change was committed. `OutboxDispatcher`, a separate hosted service in the Worker, delivers due messages, records each outcome right after sending, retries transient failures (network, 5xx, 429 with Telegram's `retry_after`) with exponential backoff up to 8 attempts, and drops permanent ones (bot blocked). A slow Telegram therefore never blocks the bot or an API request.
- **Scheduled notifications are queued once.** Every reminder, weekly report and budget alert is recorded in `NotificationLogs` with a unique `(UserId, Kind, Key)` index, together with its outbox message. The Worker checks it before queueing, so restarts or a second instance never queue the same message twice.
- **Versioned API.** Endpoints are mapped into an `Asp.Versioning` version set under `/api/v{version}` (`/api/v1/transactions`), so the version is visible in logs, links and caches, and a future v2 can live next to v1. Responses list `api-supported-versions`; an unknown version gets 404. `Asp.Versioning.OpenApi` produces one OpenAPI document per version, and a document transformer declares both authentication schemes so Scalar can send authorised requests.
- **Rate limiting on both entry points.** The API uses ASP.NET Core's `AddRateLimiter` with one token bucket per user (per IP before authentication): a burst of 60 requests, because opening the Mini App fires about ten at once, refilled at 120 per minute. Over the limit it answers 429 with `Retry-After` and a problem-details body; health probes are exempt. The bot has its own per-user bucket (burst 10, 30 updates per minute): extra updates are dropped, pressed buttons are still answered so their spinner stops, and the user is told to slow down at most once a minute.
- **Observability through OpenTelemetry.** Both services log through Serilog (readable lines in Development, compact JSON elsewhere) and export traces, metrics and logs over OTLP whenever `OTEL_EXPORTER_OTLP_ENDPOINT` is set, so any OpenTelemetry backend works and the Aspire dashboard works with no extra setup. Traces cover incoming requests, EF Core queries and outgoing HTTP; the Worker, which has no incoming requests, opens its own spans per bot update, maintenance run and outbox delivery. Custom metrics: `expensesbot.transactions.created` (by source: api, bot, recurring), `expensesbot.outbox.attempts` (by kind and outcome), `expensesbot.bot.updates`. Telegram URLs carry the bot token, so the HTTP instrumentation records them with the token masked.
- **Health checks that mean something.** `/health` returns a JSON report for the database (EF Core), the Telegram Bot API (`getMe`, cached for a minute) and whether the public demo is switched on. Telegram being down makes the API *Degraded*, not *Unhealthy*: the Mini App keeps working, because `initData` is verified offline. `/alive` is a dependency-free liveness probe.
- **Securities are assets with a ticker.** Rather than a separate portfolio model, an `Asset` may carry a Moscow Exchange ticker, units and cost; its value is still a daily `AssetValuation`, so net worth, history, reconciliation and reports need nothing new. `MoexIss` reads ISS answers by column name (columns come and go), finds the primary board, prices bonds at percent of face plus the accrued coupon, and `SecurityQuotes` caches one quote per ticker for everyone. Trades use average cost; buying moves money out of an account as a transfer, not spending.
- **A public demo without a second deployment.** With `Demo:Enabled`, `Authorization: demo ru` signs in as a made-up user (negative Telegram id) that `DemoData` builds deterministically for the day; a middleware turns every non-GET request from it into 403, its visitors are rate-limited by address, the outbox drops anything queued for it, and the usage statistics leave it out. The client sends that header when opened outside Telegram with `?demo=…` and shows a banner.
- **One SQLite file, two processes.** The API and the Worker share the database. Relative paths are resolved against the repository root so both open the same file, and both apply migrations at startup under EF Core's migration lock.

## Getting started

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- A Telegram bot token from [@BotFather](https://t.me/BotFather) (only needed for the bot and for real Mini App logins)

### Configuration

| Setting | Used by | Default | Notes |
|---|---|---|---|
| `Database:Provider` | API, Worker | `Sqlite` | `Sqlite` or `Postgres`. Both must be given the same one. |
| `ConnectionStrings:ExpensesDatabase` | API, Worker | `Data Source=data/expenses.db` | Relative SQLite paths resolve against the repo root. For PostgreSQL: `Host=…;Database=…;Username=…;Password=…`. |
| `Telegram:BotToken` (or env `TELEGRAM_BOT_TOKEN`) | API, Worker | — | Keep it out of git: use user-secrets or environment variables. |
| `Telegram:WebAppUrl` | Worker | GitHub Pages URL | URL the bot's "Open app" buttons point to. |
| `Telegram:DailyReminderHourUtc` | Worker | `17` | Hour (UTC) of the evening reminder. |
| `Telegram:AdminChatId` (env `ADMIN_CHAT_ID` in compose) | Worker, API | — | Your own Telegram user id. The Worker forwards ideas and problem reports from “💡 Suggest an idea” and `/idea` there (reply to a forwarded message to answer its author; without it feedback only stays in the `Feedback` table). The same id unlocks usage statistics: the `/stats` bot command and a “Stats” tab in the Mini App. |
| `Telegram:InitDataMaxAgeHours` | API | `24` | How long a Mini App session stays valid. |
| `Cors:AllowedOrigins` | API | GitHub Pages origin | Add the origin the client is served from. |
| `ApiBaseUrl` (`Client/wwwroot/appsettings*.json`) | Client | `http://localhost:5069/` in Development | Public URL of the API for the deployed client. |
| `RateLimiting:TokenLimit` / `RateLimiting:TokensPerMinute` | API | `60` / `120` | Per-user burst and refill rate. |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | API, Worker | — | Send logs, traces and metrics to an OpenTelemetry collector (the Aspire AppHost sets it). |
| `Serilog:MinimumLevel` | API, Worker | `Information` | Log levels, with per-namespace `Override`s. |
| `BotUsername` (`Client/wwwroot/appsettings.json`) | Client | empty | Bot username for `t.me/<bot>?start=join_CODE` wallet invite links; without it the app shows only the code. |

```bash
# API and Worker share one user-secrets store, so this configures both
# (alternatively export TELEGRAM_BOT_TOKEN)
dotnet user-secrets --project ExpensesBot.Worker set "Telegram:BotToken" "<token>"
```

### Run locally

```bash
dotnet run --project ExpensesBot.Api      # http://localhost:5069 (creates data/expenses.db)
dotnet run --project ExpensesBot.Worker   # bot + background jobs
dotnet run --project ExpensesBot.Client   # http://localhost:5160
```

Or start everything at once with the [.NET Aspire](https://aspire.dev) dashboard, which shows the logs, traces, metrics and health of each service:

```bash
dotnet run --project ExpensesBot.AppHost  # dashboard at http://localhost:15180 (login link in the console)
```

Opened in a normal browser, the Development client signs in as a test user via `X-Dev-User-Id`.
`ExpensesBot.Api/ExpensesBot.Api.http` has ready-made requests.

### Run with Docker

```bash
cp .env.example .env        # set TELEGRAM_BOT_TOKEN (and CLIENT_ORIGIN / WEBAPP_URL if needed)
docker compose up -d --build
```

The API listens on `http://localhost:8080` and the Worker runs the bot; both use one SQLite database on the `expenses-data` volume. Both containers run in Production mode, so the development header is disabled.

### Production: Oracle Cloud + Cloudflare Tunnel

The live backend runs on an Oracle Cloud Always Free VM (x86-64, 1 GB of RAM, Oracle Linux 9) at `https://expensesbot.redlightforge.com`. Until December 2026 it ran on a Raspberry Pi 4 (arm64). The same compose file and multi-arch images work on both, so the move came down to copying the database, `.env` and the tunnel credentials: 40 seconds of downtime.

```mermaid
flowchart LR
    Dev([git push master]) --> CI[GitHub Actions<br/>build + test]
    CI -- linux/amd64 + arm64 images --> GHCR[(ghcr.io)]
    VM[Oracle Cloud VM<br/>systemd timer] -- pull every 2 min --> GHCR
    U([Mini App]) -- HTTPS --> CF[Cloudflare edge] -- tunnel --> CFD[cloudflared container] --> API[api container<br/>127.0.0.1:8080]
```

- **CI/CD.** `ci.yml` runs the tests on every push; on `master` it then builds amd64 and arm64 images and pushes `ghcr.io/runolight/expensesbot-{api,worker}` tagged `latest` and the commit SHA. The server pulls new images itself (`update.sh` on `expensesbot-update.timer`), so CI needs no inbound access, deploy keys or self-hosted runner — a self-hosted runner would run code from a public repository on the production machine.
- **No open ports.** The API binds to `127.0.0.1:8080`; the only way in is the Cloudflare Tunnel (`cloudflared` as a service of the same compose stack, locally managed tunnel, config in `deploy/raspberrypi/cloudflared-config.yml`).
- **After a deploy.** `deploy.yml` waits until the live API reports the new commit on `/version`, then reads `/health` ([`deploy/check-live.sh`](deploy/check-live.sh)): the run fails if the API is unhealthy or the public demo is switched off on the server (`"demo": {"description": "enabled"}` in the report).
- **Data.** SQLite on the `expensesbot_expenses-data` volume, backed up nightly with SQLite's online `.backup` (`backup.sh`, last 14 copies in `/opt/expensesbot/backups`). A machine at home also pulls a fresh copy every day over SSH, with a key that can do nothing else, checks its integrity and keeps 14 days.
- **Rollback.** Set `IMAGE_TAG=<commit sha>` in `/opt/expensesbot/.env` and run `sudo systemctl start expensesbot-update`. Migrations only go forward, so rolling back past one also needs the backup from before it.

All files are in [`deploy/raspberrypi`](deploy/raspberrypi): they are copied to `/opt/expensesbot` (compose file, scripts, `.env`) and `/etc/systemd/system` (units). The folder keeps the name of the first host. **[The runbook](deploy/raspberrypi/README.md)** goes through the setup step by step, on a Raspberry Pi or a small cloud VM — Docker and SQLite, the stack and its secrets, the Cloudflare Tunnel, the timers, public GHCR packages, the bot — and covers logs, rollback and restoring a backup.

### Use it from Telegram

1. Create a bot with @BotFather and set the token as above.
2. Expose the API over HTTPS (in production a Cloudflare Tunnel, see above; for a quick test `cloudflared tunnel --url http://localhost:5069`) and put that URL in `Client/wwwroot/appsettings.json` → `ApiBaseUrl`.
3. **Run the API in Production** (`ASPNETCORE_ENVIRONMENT=Production`) whenever it is reachable from the internet.
4. Deploy the client (the `Deploy` workflow publishes it to GitHub Pages) and register that URL with @BotFather (`/newapp` or the bot's menu button).
5. Send `/start` to the bot.

Bot commands: `/start`, `/help` (every command), `/menu`, `/expenses` (open the app), `/report` (last 7 days), `/capital` and `/reconcile` (open those screens of the app), `/account` (which account new entries come from; a “💳 Account” button under an entry changes its account), `/reserves` (this month's set-asides, with a button to mark each one done), `/split` (who owes whom in shared wallets, with a "paid back" button), `/undo` (delete the latest entry after a confirmation), `/language` (switch between English and Russian; `/language ru` or `/language en` picks one), or just send an amount with an optional note (`1500 coffee`, `+50000 salary`, `20$ taxi`, `700 руб метро`).

## Performance

Measured on a 2-vCPU VM (details and how to re-run: [`benchmarks/`](benchmarks/README.md)):

- **Hot paths are microseconds:** a chat entry parses in ~1 µs, Telegram's `initData` signature check takes ~6.5 µs, a bank SMS ~29 µs (BenchmarkDotNet).
- **The API under load** (k6, Release, SQLite): 25 people repeatedly opening the Mini App — 162 req/s with p95 **17 ms**; flat out with 50 users — **~860 req/s**, p99 338 ms, zero errors.

## Observability

Both services export traces, metrics and logs over OpenTelemetry whenever `OTEL_EXPORTER_OTLP_ENDPOINT` is set.
[`deploy/observability`](deploy/observability) runs Grafana with Prometheus, Tempo and Loki (`grafana/otel-lgtm`) and provisions
the **ExpensesBot** dashboard: requests, p95 latency and errors overall and per route, entries recorded by source,
bot updates and outbox deliveries, the .NET runtime (CPU, memory, GC, thread pool), logs linked to their traces and the slowest traces.

```bash
docker compose -f deploy/observability/docker-compose.yml up -d
export OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317   # then run the API and the Worker
# http://localhost:3000 → Dashboards → ExpensesBot
```

![The ExpensesBot dashboard in Grafana during the k6 load test](docs/screenshots/grafana.png)

## Tests

```bash
dotnet test ExpensesBot.slnx
```

- **Application service tests** exercise summary math, budget and goal progress directly against a migrated in-memory SQLite database with a fixed clock.
- **API integration tests** run the real application (`WebApplicationFactory`) against an in-memory SQLite database created from the migrations. They cover validation, language selection (from Telegram's `language_code` and the profile endpoint), health checks, rate limiting, API versioning and documentation, per-user isolation, idempotent creation (including concurrent duplicates), currency conversion, summary math, goals, CSV export, and authentication with correctly signed, tampered, expired and foreign `initData`.
- **Component tests** (bUnit, `ExpensesBot.UI.Tests`) cover signing in through the bot, the phone panel, the capture queue (offline, retries, order), both languages (dates, plurals, the guide, the language switch), the summary card, history search/filter/sort, the edit and delete-account dialogs, shared form inputs, goal contributions and the help dialog.
- **Storage on two databases** (`ExpensesBot.Postgres.Tests`). The same scenarios run on SQLite, migrated as in production, and on a real PostgreSQL 17 started in Docker by Testcontainers: building and rebuilding the demo household (hundreds of inserts, cascading deletes, the net worth book), keeping it out of the statistics, case-insensitive search in Cyrillic and Latin, the raw `ON CONFLICT DO NOTHING` upsert of daily activity, unique and foreign keys. They keep the data layer free of one database's quirks: the one SQLite-only piece, the Unicode `lower()` registered on each connection, maps to PostgreSQL's own `lower()`. Without Docker the PostgreSQL half is skipped, not failed.
- **End-to-end tests of the demo** (Playwright, [`e2e/`](e2e)). The real API with the demo switched on and the published Blazor client, in a phone-sized Chromium: both languages open with data and without a single 401/403, nothing that would change data is offered, the family wallet is there, Russian numbers are written the Russian way. CI runs them next to the unit tests, and images are published only when both pass. Locally: `cd e2e && npm ci && npx playwright install chromium && npm run publish-client && npx playwright test`.
- **Architecture tests** (NetArchTest, `ExpensesBot.Architecture.Tests`) hold the layering against the compiled assemblies: Data knows nothing of the API, the Worker or HTTP; the Worker never references the API; the client compiles against none of the server; endpoints and MCP tools don't query the database; application services are sealed and free of HTTP types; contracts are immutable and expose no entities; entities carry no EF Core attributes.
- **Worker and Data tests** cover localized texts (and that every example in the bot's hint parses), English and Russian input, recurrence scheduling, outbox delivery, retries and backoff, the bot's rate limiter, CBR rate parsing, bot input parsing, currency rules, and a check that the migrations match the EF model.

GitHub Actions runs build and tests on every push and pull request (`.github/workflows/ci.yml`) and collects coverage (coverlet + ReportGenerator: a summary in the run, an HTML report published with the client at [`/coverage/`](https://runolight.github.io/ExpensesBot/coverage/)); `deploy.yml` publishes the client to GitHub Pages. Line coverage of the product code is about 68% overall — Data 93%, API 84%, the Worker and the Blazor client about 50% (the bot's chat handler and the page that composes the app are tested end to end only in part).

## Rate limiting and idempotency, by example

The Mini App runs on phones with flaky connections, and anyone can script the API, so two things are guaranteed at the HTTP level.

**A retried POST never records twice.** Send an `Idempotency-Key` with `POST /api/v1/transactions`; the key is stored with the transaction under a unique `(UserId, IdempotencyKey)` index.

```http
POST /api/v1/transactions
Idempotency-Key: 3f8e6c1a
Content-Type: application/json

{"amountMinor": 150000, "currency": "AMD", "note": "Coffee", "type": 0}
```

```http
HTTP/1.1 201 Created
Location: /api/v1/transactions/726

{"id": 726, "amountMinor": 150000, "currency": "AMD", "note": "Coffee", "type": 0, …}
```

The same request again (the phone didn't get the answer and retried) returns **the same transaction**, `201` with the same `Location` and `id`. Two identical requests racing each other end the same way: the loser hits the unique index and answers with the winner's result. The same key with a different body is refused:

```http
HTTP/1.1 422 Unprocessable Entity
Content-Type: application/problem+json

{"type": "https://tools.ietf.org/html/rfc4918#section-11.2", "title": "Unprocessable request", "status": 422,
 "detail": "This Idempotency-Key was already used for a different transaction."}
```

**Every caller has a token bucket.** One per user (per address before sign-in, and for the shared demo user): a burst of 60, because opening the Mini App fires about ten requests at once, refilled at 120 a minute. Past it:

```http
HTTP/1.1 429 Too Many Requests
Retry-After: 1
Content-Type: application/problem+json

{"title": "Too many requests", "status": 429, "detail": "Too many requests. Wait a little and try again."}
```

`Retry-After` is the bucket's own answer: the seconds until a token is back. The `detail` is in the caller's language (`Слишком много запросов…` for a Russian profile). `/health` and `/alive` are never limited, so probes keep working while a client misbehaves. Both behaviours are covered by integration tests (`RateLimitingTests`, concurrent duplicate creation in `TransactionsEndpointsTests`) and shown in the [API reference](https://expensesbot.redlightforge.com/docs).

## API overview

| Method | Route | Purpose |
|---|---|---|
| GET/POST/PUT/DELETE | `/api/v1/transactions[/{id}]` | Transactions (paged list with optional `tagId` filter and `currency` to convert into at each day's rate, create with optional `Idempotency-Key`, update, delete) |
| POST | `/api/v1/transactions/bulk` | Create up to 100 transactions, with per-row errors |
| GET | `/api/v1/transactions/summary?mode=all\|30days\|month&currency=AMD[&walletId=3]` | Totals, breakdowns, average and projection — of your own entries or, with `walletId`, of every member's in that wallet |
| GET | `/api/v1/transactions/export` | CSV export |
| GET/POST/PUT/DELETE | `/api/v1/categories[/{id}]`, `POST /{id}/archive` | Categories |
| GET/POST/PUT/DELETE | `/api/v1/budgets[/{id}]` | Budgets with spent amount and progress |
| GET/POST/PUT/DELETE | `/api/v1/goals[/{id}]`, `POST /{id}/contribute` | Savings goals |
| GET/POST/PUT/DELETE | `/api/v1/reserves[/{id}]`, `POST /{id}/set-aside`, `POST /{id}/pay` | Reserves for rare payments: this month's set-aside per reserve and in total (display currency), setting aside (optionally as a transfer into the savings account), paying out |
| GET/POST/PUT/DELETE | `/api/v1/recurring[/{id}]`, `POST /{id}/execute` | Regular payments: first date (the day), frequency, number of payments or end date, account; `execute` pays the next one early |
| GET | `/api/v1/capital[?walletId=]` | Net worth of a book: accounts, assets, debts and the monthly history |
| POST/PUT/DELETE | `/api/v1/assets[/{id}]`, `GET/POST /{id}/valuations` | Assets and what they were worth when |
| POST/PUT/DELETE | `/api/v1/liabilities[/{id}]`, `POST /{id}/repay`, `GET /{id}/schedule` | Debts: the monthly payment goes into the plan; early repayment (shorter term or lower payment); the repayment schedule |
| GET/POST | `/api/v1/reconciliation[?walletId=]` | Every number to check, and saving the ones that changed in one transaction |
| GET | `/api/v1/reports[?walletId=&months=12]` | Months, averages and savings rate, categories, budgets vs spending, net worth, structure, 12-month forecast, runway |
| GET/POST/DELETE | `/api/v1/profile/tokens[/{id}]` | Personal access tokens (MCP, scripts) — only from the Mini App, never with a token |
| POST | `/api/v1/capture/bank-message` | A bank's SMS or push from a phone automation: recorded to the card's account with the remembered category, duplicates skipped, optionally reconciled to the reported balance |
| POST | `/api/v1/capture/receipt` | A receipt photo (base64) from the Android app's "Share": the fiscal QR or a vision model reads it, then it is recorded like a bank message |
| POST | `/api/v1/device-login`, `/api/v1/device-login/poll` | Signing in to the Android app (anonymous): start, then poll until the user confirms in the bot (`/start login_CODE`); the device token is handed out once |
| POST | `/api/v1/capture/payment` | A card payment from the iPhone's Apple Pay automation: amount as formatted by the phone, merchant, card name or last digits |
| GET | `/api/v1/securities/{ticker}` | A Moscow Exchange security: name, price, next dividend or coupon (cached for an hour) |
| POST | `/api/v1/assets/{id}/trades`, `/api/v1/assets/{id}/payouts` | Buying or selling units of a holding (average cost, realised gain, money to or from an account); a dividend, coupon or rent as income |
| GET/PUT | `/api/v1/profile/onboarding` | The first steps and which are done; hiding the checklist |
| POST | `/api/v1/import/statement` | A CSV statement: `commit=false` previews new, duplicate and unreadable rows; `commit=true` imports |
| POST | `/mcp` | MCP server (Streamable HTTP, stateless): ~30 tools over the same services, `Authorization: Bearer eb_…` |
| GET/POST/PUT/DELETE | `/api/v1/tags[/{id}]` | Tags |
| GET/POST/PUT/DELETE | `/api/v1/accounts[/{id}]`, `POST /{id}/reconcile`, `GET /{id}/history?from=&to=` | Accounts (cash, card, deposit) with balances in their currency and converted at today's rate, personal or a wallet's; reconciling records the difference as a correction; the balance at the end of each day |
| GET/POST/DELETE | `/api/v1/transfers[/{id}]` | Money moving between accounts, including currency exchange with two amounts |
| GET/PUT/DELETE | `/api/v1/profile`, `/display-currency`, `/entry-currency`, `/default-wallet`, `/default-account`, `/wallet-alerts`, `/reports`, `/language` | Profile, which reports the bot sends (weekly, monthly), display and entry currencies (`/currency` sets both, for older clients), where new entries go and which account they're paid from, messages about other members' entries (`each`/`digest`/`off`), language (`en`/`ru`), account deletion |
| POST | `/api/v1/feedback` | An idea or problem report (10 per user per day); the Worker forwards it to `Telegram:AdminChatId` |
| GET | `/api/v1/admin/stats` | Usage statistics for the `Telegram:AdminChatId` user only (404 for everyone else): active users per day, weekly retention cohorts, app vs bot, feature adoption — aggregate counts, no one's amounts or notes |
| GET/POST | `/api/v1/exchange/rates`, `/api/v1/exchange/convert` | Exchange rates |
| GET/POST/PUT/DELETE | `/api/v1/wallets[/{id}]`, `POST /join`, `POST /{id}/invite`, `POST /{id}/leave`, `DELETE /{id}/members/{userId}` | Shared wallets and membership |
| GET | `/api/v1/wallets/{id}/transactions`, `/api/v1/wallets/{id}/summary` | Wallet transactions with authors; totals per member and category |
| GET/PUT | `/api/v1/wallets/{id}/split` | Who owes whom in one currency (balances, payments to settle, history); the owner turns splitting on and sets shares |
| POST/DELETE | `/api/v1/wallets/{id}/settlements`, `…/settlements/{settlementId}` | A member paid another back (either side records it, the other is told); taking it back |

Every route is versioned in the path (`/api/v1/…`). The OpenAPI document is served per version at `/openapi/v1.json` and the [Scalar](https://scalar.com) UI at **[`/docs`](https://expensesbot.redlightforge.com/docs)**, in every environment. With the demo on, the `Demo` scheme (`Authorization: demo en`) is selected there, so any GET can be tried against the made-up household; in Development, `DevUser` takes any id. Beyond what's inferred from the code, the document carries worked examples, the `Idempotency-Key` contract, and the 401 and 429 (with `Retry-After`) that every route may answer. `/health` (JSON report: database, Telegram, demo on or off), `/alive` and `/version` (the running build: version and commit, shown in the Mini App's profile next to the client's own) are public and unversioned.

## License

Released under the [MIT License](LICENSE).
