# Strife

A map-based territory game: teams walk to real landmarks, gather troops, and
fight over blocks and cities in week-long rounds. See [docs/DESIGN.md](docs/DESIGN.md).

- `server/internal/rules`: the game engine. Pure and deterministic, no I/O.
- `server/internal/sim`: simulated players, used to tune the numbers.
- `server/cmd/sim`: compares rule sets.

```sh
cd server
go test ./...
go run ./cmd/sim -rounds 300
```
