# Benchmarks and load tests

## Micro-benchmarks (BenchmarkDotNet)

```bash
dotnet run -c Release --project benchmarks/ExpensesBot.Benchmarks -- --filter '*'
```

The pure functions every chat message and request passes through. Measured on a 2-vCPU cloud VM
(Intel Xeon 2.1 GHz, .NET 10, `ShortRun` job, so the error margins are wide — read them as orders of magnitude):

| What | Mean | Allocated |
|---|---:|---:|
| Bot entry `1500 кофе` | 0.9 µs | 1.0 KB |
| Bot entry `+50к зарплата $` | 1.3 µs | 1.2 KB |
| Category guess against 200 past notes | 2.8 µs | 5.7 KB |
| Telegram `initData` HMAC-SHA256 check | 6.5 µs | 2.6 KB |
| MOEX bond quote (ISS JSON) | 5.5 µs | 5.0 KB |
| Bank SMS, English / Russian | 29 µs | 8–12 KB |
| Mortgage schedule, 240 months | 46 µs | 20 KB |
| Bank statement CSV, 1 000 rows | 1.1 ms | 819 KB |

Even the slowest per-message step, reading a bank SMS (a dozen regular expressions), costs about 1/30 000
of a second: the bot's latency is Telegram's network, not the parsing.

## Load test (k6)

[`load/open-app.js`](load/open-app.js) plays people opening the Mini App: each virtual user sends the
16 requests the client fires on start (profile, categories, the first page of history, the summary,
plans, accounts, capital, …) plus the reports tab, against the public demo's household
(~800 entries, four accounts, a mortgage, three assets).

```bash
# API with the demo on and the per-address rate limit raised (all virtual users are one visitor):
Demo__Enabled=true RateLimiting__TokenLimit=100000000 RateLimiting__TokensPerMinute=100000000 dotnet ExpensesBot.Api.dll
docker run --rm --network host -v "$PWD/benchmarks/load:/scripts" grafana/k6 run /scripts/open-app.js -e API=http://localhost:8080
docker run --rm --network host -v "$PWD/benchmarks/load:/scripts" grafana/k6 run /scripts/open-app.js -e API=http://localhost:8080 -e MODE=stress
```

Release build, Production environment, SQLite, on the same 2-vCPU VM as k6 itself:

| Scenario | Requests/s | Median | p95 | p99 | Errors |
|---|---:|---:|---:|---:|---:|
| 25 people opening the app every 1–3 s | 162 | 6 ms | 17 ms | 25 ms | 0 of 14 768 |
| Stress: 50 users, no pauses | 859 | 222 ms | 279 ms | 338 ms | 0 of 39 200 |

At the realistic load a whole app start (16 requests, six at a time) takes about 30 ms on the server side.
Under stress the API saturates both cores at ~860 requests/s without a single error; latency grows
because requests queue, not because anything fails. In production the rate limiter (60 at once,
120/min per user) keeps one user well below that.
