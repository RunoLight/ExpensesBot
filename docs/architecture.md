# Architecture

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
    A --> DB[(SQLite or PostgreSQL)]
    W --> DB
```

| Project | Responsibility |
|---|---|
| `ExpensesBot.Api` | REST API. `Authentication/` — ASP.NET Core authentication handler for Telegram `initData`; `Application/` — one service per feature returning `Result<T>`; `Endpoints/` — thin Minimal API mappings; `Contracts/` — request/response records. Applies EF Core migrations on startup. |
| `ExpensesBot.UI` | The app's screens (Razor class library): components, pages, localization, the API client, and the phone's capture queue. |
| `ExpensesBot.Client` | Blazor WebAssembly host of `ExpensesBot.UI`: the Telegram Mini App, deployed to GitHub Pages. |
| `ExpensesBot.Mobile` | Android host of `ExpensesBot.UI` (.NET MAUI Blazor Hybrid): sign-in through the bot, bank notifications, receipts by "Share". Built by its own workflow; not in the solution (needs the MAUI workload). See [android.md](android.md). |
| `ExpensesBot.ServiceDefaults` | Shared host setup (the Aspire "service defaults" pattern): Serilog, OpenTelemetry traces and metrics, `/health` and `/alive`. |
| `ExpensesBot.AppHost` | .NET Aspire AppHost: runs the API, the Worker and the client together with the Aspire dashboard (local development only). |
| `ExpensesBot.Data` | EF Core model, SQLite migrations, the choice of database, and the rules both processes share: rates, schedules, loans, wallets, parsing. |
| `ExpensesBot.Data.Postgres` | The same model's PostgreSQL migrations. |
| `ExpensesBot.Worker` | Telegram bot (long polling; `Bot/`, a handler per feature), recurring transactions, scheduled notifications, the outbox dispatcher, exchange-rate updates. |
| `*.Tests` | xUnit tests per project, see [testing.md](testing.md). `ExpensesBot.Testing` gives each test a database of its own, on SQLite or PostgreSQL. |
