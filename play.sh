#!/bin/zsh
# Runs a practice server for a phone on the same Wi-Fi. The first run sets up
# Echo Park with two practice teams. Usage: play.sh [reset]
cd ${0:h}
# Anyone who knows this key can sign in as anyone, so it stays in .env.
grep -q '^STRIFE_DEV_KEY=' .env 2>/dev/null || printf '\n# Lets the app sign in to the practice server.\nSTRIFE_DEV_KEY=%s\n' $(openssl rand -hex 24) >> .env
export STRIFE_DEV_KEY=$(sed -n 's/^STRIFE_DEV_KEY=//p' .env)
docker compose up -d --wait || exit 1
sql() { docker compose exec -T db psql -qtA -U strife -d postgres -c "$1" }
game=${STRIFE_GAME:-strife_play} # its database
[ "$1" = reset ] && sql "DROP DATABASE IF EXISTS $game WITH (FORCE)"
export STRIFE_DB=postgres://strife:strife@127.0.0.1:5433/$game
cd server
if [ -z "$(sql "SELECT 1 FROM pg_database WHERE datname = '$game'")" ]; then
  sql "CREATE DATABASE $game" && go run ./cmd/devseed -area ../areas/echo-park.json -all-hours -rivals || exit 1
fi
mkdir -p bin && go build -o bin/$game ./cmd/strifed || exit 1
STRIFE_DEV=1 STRIFE_ADDR=${STRIFE_ADDR:-0.0.0.0:8090} exec bin/$game
