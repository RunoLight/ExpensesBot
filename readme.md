# ExpensesBot

[![CI](https://github.com/runolight/ExpensesBot/actions/workflows/ci.yml/badge.svg)](https://github.com/runolight/ExpensesBot/actions/workflows/ci.yml)
[![CodeQL](https://github.com/runolight/ExpensesBot/actions/workflows/codeql.yml/badge.svg)](https://github.com/runolight/ExpensesBot/actions/workflows/codeql.yml)
[![Line coverage](https://runolight.github.io/ExpensesBot/coverage/badge_linecoverage.svg)](https://runolight.github.io/ExpensesBot/coverage/)

A family's money, kept inside Telegram: `1500 coffee` to a chat bot records an expense, and a Mini App shows the rest,
from budgets and shared wallets to a mortgage and net worth, in three currencies. It runs in production on a free server with 1 GB of memory.

.NET 10, ASP.NET Core Minimal APIs, EF Core on SQLite or PostgreSQL, Blazor WebAssembly, .NET MAUI for Android.

**[▶ Try the demo](https://runolight.github.io/ExpensesBot/?demo=en)** ([in Russian](https://runolight.github.io/ExpensesBot/?demo=ru)): the live app with a made-up household, no sign-in, read-only.
**[API reference](https://expensesbot.redlightforge.com/docs)**: send requests to the same demo.

![The Mini App: summary, accounts, capital, reports and planning](docs/screenshots/overview.png)

```mermaid
flowchart LR
    U([Telegram user]) -- chat --> TG[Telegram]
    TG <-- long polling --> W[Worker<br/>bot, schedules, outbox]
    U -- Mini App --> C[Blazor WASM<br/>GitHub Pages]
    M[Android app] --> A
    C -- signed initData --> A[API<br/>Minimal API]
    AI([Claude, any MCP client]) -- personal token --> A
    A --> DB[(SQLite or<br/>PostgreSQL)]
    W --> DB
```

## The hard parts

### Two processes write the same money

The API and the bot's Worker share a database. Both used to read a debt, subtract and save. Two repayments of 100,000 at once left
a debt of 1,000,000 at 900,000, and pressing "pay now" while the Worker was recording that same payment recorded it twice.

Debts, reserves, holdings and recurring rules now carry a version that EF Core checks on every update, so the second writer fails instead of undoing the first.
What happens next depends on what was asked. "100,000 off the debt" is true whatever the balance is, so it runs again from a fresh read.
"Pay the next one" is not: the winner may have paid that very one, and a retry would pay the one after it. That gets a 409.
A unique index on *(rule, due date)* says it once more in the database: one payment, one entry.
[`ConcurrentWrites`](ExpensesBot.Data/ConcurrentWrites.cs), [the tests that lose the race on purpose](ExpensesBot.Api.Tests/Application/ConcurrentWritesTests.cs)

### A message exists exactly when the change does

Adding an entry to a shared wallet tells the other members, and Telegram may be slow, down or rate-limiting at that moment.
So nobody calls it from business logic: the message is a row saved in the same transaction as the entry, and a dispatcher delivers it later, with backoff and Telegram's own `retry_after`.
Incoming traffic gets the same care, because phones and Telegram both repeat themselves: a repeated `POST` with the same `Idempotency-Key` returns the first answer, and a button press delivered twice after a restart counts once.
[`OutboxDispatcher`](ExpensesBot.Worker/OutboxDispatcher.cs), [idempotency by example](docs/api.md#rate-limiting-and-idempotency-by-example)

### Last January's $100 stays last January's

Totals mix drams, dollars and rubles. Converted at today's rate, a closed month would change every morning.
Each amount is converted at the rate of its own day instead, the Worker fills in the days that are missing, and a total that had to use a rate from more than two weeks away is marked approximate.
Money is a `long` in minor units, rounded once. [`RateHistory`](ExpensesBot.Data/ExchangeRates.cs)

### Production has 1 GB of memory and updates itself

The live instance moved from a Raspberry Pi to a free Oracle Cloud VM with 40 seconds of downtime: the images are built for both architectures.
The server pulls new ones itself, so CI has no key to it, and the API has no open port: requests reach it through an outbound Cloudflare Tunnel.
After each deploy, CI waits for the new commit to answer on `/version` and fails if the health report isn't right.
In 1 GB, SQLite is a feature: there is no database server to feed. [How it runs](docs/production.md)

## How it is checked

| | |
|---|---|
| **Unit and integration** | About 650 tests. The real API and the whole bot over a fake Telegram, each test on a database made by the real migrations. |
| **Both databases** | CI runs every server test twice, on SQLite and on a real PostgreSQL. |
| **In a browser** | Playwright opens the demo in a phone-sized Chromium before anything is published. |
| **Architecture** | The layering is a test: endpoints don't query, services don't know HTTP, the client doesn't compile against the server. |
| **Build** | .NET analyzers with warnings as errors, CodeQL, Dependabot. |
| **Load** | About 860 requests a second on 2 vCPUs with SQLite, p99 338 ms ([k6 and BenchmarkDotNet](benchmarks/README.md)). |

## Run it

```bash
dotnet run --project ExpensesBot.AppHost   # the API, the Worker and the app, with the Aspire dashboard
dotnet test ExpensesBot.slnx
```

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download); the bot also needs a token from [@BotFather](https://t.me/BotFather).
Settings, Docker, PostgreSQL and connecting your own bot: [docs/setup.md](docs/setup.md).

## More

| | |
|---|---|
| [What it does](docs/features.md) | Every feature: bank SMS, receipts, voice, investments, reserves, who owes whom, MCP |
| [Architecture](docs/architecture.md) | The projects and what each is responsible for |
| [Design decisions](docs/design-decisions.md) | Why it is built this way |
| [The API](docs/api.md) | Routes, idempotency and rate limits by example |
| [Frontend](docs/frontend.md) | Components, design tokens, the Telegram bridge |
| [Tests](docs/testing.md) | What each suite covers |
| [Production](docs/production.md) | Deployment, observability, performance; [the runbook](deploy/raspberrypi/README.md) |
| [Android](docs/android.md) | The native app: bank notifications, receipts by "Share" |

The app and the bot speak English and Russian.

<details>
<summary>A tour of every tab (GIF) and full-size screenshots</summary>

<img src="docs/screenshots/tour.gif" width="360" alt="A tour of the Mini App's tabs">

| | | | |
|---|---|---|---|
| ![Home](docs/screenshots/home.png) | ![History](docs/screenshots/history.png) | ![Accounts](docs/screenshots/accounts.png) | ![Capital](docs/screenshots/capital.png) |
| ![Charts](docs/screenshots/charts.png) | ![Reports](docs/screenshots/reports.png) | ![Planning](docs/screenshots/planning.png) | ![Manage](docs/screenshots/manage.png) |

</details>

[MIT License](LICENSE)
