# Setup and configuration

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- A Telegram bot token from [@BotFather](https://t.me/BotFather) (only needed for the bot and for real Mini App logins)

## Configuration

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

## Run locally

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

## Run with Docker

```bash
cp .env.example .env        # set TELEGRAM_BOT_TOKEN (and CLIENT_ORIGIN / WEBAPP_URL if needed)
docker compose up -d --build
```

To run the same on PostgreSQL, set `POSTGRES_PASSWORD` in `.env` too (it starts empty: SQLite data isn't carried over):

```bash
docker compose -f docker-compose.yml -f docker-compose.postgres.yml up -d --build
```

The API listens on `http://localhost:8080` and the Worker runs the bot; by default both use one SQLite database on the `expenses-data` volume. Both containers run in Production mode, so the development header is disabled.

## Use it from Telegram

1. Create a bot with @BotFather and set the token as above.
2. Expose the API over HTTPS (in production a Cloudflare Tunnel, see [production.md](production.md); for a quick test `cloudflared tunnel --url http://localhost:5069`) and put that URL in `Client/wwwroot/appsettings.json` → `ApiBaseUrl`.
3. **Run the API in Production** (`ASPNETCORE_ENVIRONMENT=Production`) whenever it is reachable from the internet.
4. Deploy the client (the `Deploy` workflow publishes it to GitHub Pages) and register that URL with @BotFather (`/newapp` or the bot's menu button).
5. Send `/start` to the bot.

Bot commands: `/start`, `/help` (every command), `/menu`, `/expenses` (open the app), `/report` (last 7 days), `/capital` and `/reconcile` (open those screens of the app), `/account` (which account new entries come from; a “💳 Account” button under an entry changes its account), `/reserves` (this month's set-asides, with a button to mark each one done), `/split` (who owes whom in shared wallets, with a "paid back" button), `/undo` (delete the latest entry after a confirmation), `/language` (switch between English and Russian; `/language ru` or `/language en` picks one), or just send an amount with an optional note (`1500 coffee`, `+50000 salary`, `20$ taxi`, `700 руб метро`).

## Changing the model

Each database has its own migrations. After changing an entity, add one to both; a test fails until you do.

```bash
dotnet ef migrations add <Name> --project ExpensesBot.Data --startup-project ExpensesBot.Api
dotnet ef migrations add <Name> --project ExpensesBot.Data.Postgres --startup-project ExpensesBot.Data.Postgres
```
