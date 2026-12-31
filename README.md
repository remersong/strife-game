# Strife

A map-based territory game: teams walk to real landmarks, gather troops, and
fight over blocks and cities in week-long rounds. See [docs/DESIGN.md](docs/DESIGN.md).

- `server/internal/rules`: the game engine. Pure and deterministic, no I/O.
- `server/internal/game`: runs the engine against Postgres.
- `server/internal/live`: live updates between servers, over Redis.
- `server/internal/api`: HTTP and WebSocket interface.
- `server/internal/sim`: simulated players, used to tune the numbers.
- `server/cmd`: `strifed` (server), `devseed` (test area), `sim` (compare rules),
  `zones` (zone borders from streets), `landmarks` (pick and check landmarks).
- `client`: the Unity app. `Assets/Strife/Editor/ProjectSetup.cs` builds its
  scene from code, and `Preview.Play` plays a short game to test it.

Needs Go and Docker. To play on a phone, run `./play.sh`, which sets up Echo
Park with two practice teams; the phone must be on the same Wi-Fi.
`./play.sh reset` starts that practice game over.

```sh
docker compose up -d --wait        # Postgres on 5433, Redis on 6380
cd server
go test ./...
go run ./cmd/devseed -all-hours    # once, for a made-up test area
STRIFE_DEV=1 go run ./cmd/strifed  # http://127.0.0.1:8090
go run ./cmd/sim -rounds 200
```

`STRIFE_DEV=1` lets anyone sign in as anyone and move at any speed. Never set it
on a public server. Beyond this machine it also needs a `STRIFE_DEV_KEY`, which
`play.sh` creates in `.env` and the app carries.
