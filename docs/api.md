# The API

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

## Routes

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
