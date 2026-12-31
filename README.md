# Strife

A map-based territory game: teams walk to real landmarks, gather troops, and
fight over blocks and cities in week-long rounds. See [docs/DESIGN.md](docs/DESIGN.md).

- `server/internal/rules`: the game engine. Pure and deterministic, no I/O.
- `server/internal/game`: runs the engine against Postgres.
- `server/internal/live`: live updates between servers, over Redis.
- `server/internal/api`: HTTP and WebSocket interface.
- `server/internal/sim`: simulated players, used to tune the numbers.
- `server/cmd`: `strifed` (server), `devseed` (test area), `sim` (compare rules).

Needs Go and Docker.

```sh
docker compose up -d --wait        # Postgres on 5433, Redis on 6380
cd server
go test ./...
go run ./cmd/devseed -all-hours    # once, for a made-up test area
STRIFE_DEV=1 go run ./cmd/strifed  # http://127.0.0.1:8090
go run ./cmd/sim -rounds 200
```

`STRIFE_DEV=1` lets anyone sign in as anyone. Never set it on a public server.
