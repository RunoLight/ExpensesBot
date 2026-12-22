# Production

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
- **After a deploy.** `deploy.yml` waits until the live API reports the new commit on `/version`, then reads `/health` ([`deploy/check-live.sh`](../deploy/check-live.sh)): the run fails if the API is unhealthy or the public demo is switched off on the server (`"demo": {"description": "enabled"}` in the report).
- **Data.** SQLite on the `expensesbot_expenses-data` volume, backed up nightly with SQLite's online `.backup` (`backup.sh`, last 14 copies in `/opt/expensesbot/backups`). A machine at home also pulls a fresh copy every day over SSH, with a key that can do nothing else, checks its integrity and keeps 14 days.
- **Rollback.** Set `IMAGE_TAG=<commit sha>` in `/opt/expensesbot/.env` and run `sudo systemctl start expensesbot-update`. Migrations only go forward, so rolling back past one also needs the backup from before it.

All files are in [`deploy/raspberrypi`](../deploy/raspberrypi): they are copied to `/opt/expensesbot` (compose file, scripts, `.env`) and `/etc/systemd/system` (units). The folder keeps the name of the first host. **[The runbook](../deploy/raspberrypi/README.md)** goes through the setup step by step, on a Raspberry Pi or a small cloud VM — Docker and SQLite, the stack and its secrets, the Cloudflare Tunnel, the timers, public GHCR packages, the bot — and covers logs, rollback and restoring a backup.

## Observability

Both services export traces, metrics and logs over OpenTelemetry whenever `OTEL_EXPORTER_OTLP_ENDPOINT` is set.
[`deploy/observability`](../deploy/observability) runs Grafana with Prometheus, Tempo and Loki (`grafana/otel-lgtm`) and provisions
the **ExpensesBot** dashboard: requests, p95 latency and errors overall and per route, entries recorded by source,
bot updates and outbox deliveries, the .NET runtime (CPU, memory, GC, thread pool), logs linked to their traces and the slowest traces.

```bash
docker compose -f deploy/observability/docker-compose.yml up -d
export OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317   # then run the API and the Worker
# http://localhost:3000 → Dashboards → ExpensesBot
```

![The ExpensesBot dashboard in Grafana during the k6 load test](screenshots/grafana.png)

## Performance

Measured on a 2-vCPU VM (details and how to re-run: [`benchmarks/`](../benchmarks/README.md)):

- **Hot paths are microseconds:** a chat entry parses in ~1 µs, Telegram's `initData` signature check takes ~6.5 µs, a bank SMS ~29 µs (BenchmarkDotNet).
- **The API under load** (k6, Release, SQLite): 25 people repeatedly opening the Mini App — 162 req/s with p95 **17 ms**; flat out with 50 users — **~860 req/s**, p99 338 ms, zero errors.
