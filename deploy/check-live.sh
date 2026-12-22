#!/bin/sh
# After a deploy: waits until the API runs the expected commit, then checks /health.
# Fails when the API is unhealthy or the public demo the README links to is switched off.
#
#   deploy/check-live.sh https://expensesbot.redlightforge.com [commit-sha]
#
# The server pulls new images on its own (update.sh, every two minutes), so the commit may take a while.
set -eu

api="${1:?usage: check-live.sh <api-url> [commit]}"
api="${api%/}"
commit="${2:-}"
attempts="${ATTEMPTS:-40}"   # 40 x 15 s = 10 minutes
pause="${PAUSE:-15}"

if [ -n "$commit" ]; then
    i=0
    while :; do
        running=$(curl -fsS "$api/version" | sed -n 's/.*"commit":"\([0-9a-f]*\)".*/\1/p' || true)
        case "$running" in "$commit"*) [ -n "$running" ] && break ;; esac
        i=$((i + 1))
        if [ "$i" -ge "$attempts" ]; then
            echo "The API still runs ${running:-an unknown commit}, not $commit." >&2
            exit 1
        fi
        echo "Waiting for $commit (running: ${running:-unknown})..."
        sleep "$pause"
    done
    echo "The API runs $running."
fi

health=$(curl -sS "$api/health")
echo "$health"

status=$(printf '%s' "$health" | sed -n 's/^{"status":"\([A-Za-z]*\)".*/\1/p')
demo=$(printf '%s' "$health" | sed -n 's/.*"demo":{[^}]*"description":"\([a-z]*\)".*/\1/p')

if [ "$status" = "Unhealthy" ] || [ -z "$status" ]; then
    echo "The API is ${status:-not answering}." >&2
    exit 1
fi

if [ "$demo" != "enabled" ]; then
    echo "The public demo is ${demo:-unknown} on the server: set DEMO_ENABLED=true in /opt/expensesbot/.env and run 'docker compose up -d api'." >&2
    exit 1
fi

echo "Healthy enough ($status), demo enabled."
