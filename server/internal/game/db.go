// Package game stores Strife in Postgres and runs player actions through the
// rules engine. It keeps no state in memory, so any number of servers can
// share one database.
package game

import (
	"context"
	"embed"
	"errors"
	"fmt"
	"io/fs"
	"time"

	"github.com/jackc/pgx/v5"
	"github.com/jackc/pgx/v5/pgxpool"

	"strife/server/internal/rules"
)

//go:embed migrations/*.sql
var migrations embed.FS

// Game is safe for concurrent use.
type Game struct {
	db *pgxpool.Pool
	// Rules is applied to rounds created from now on.
	Rules rules.Config
	// Publish receives live updates after they are committed. It may be nil.
	Publish func(ctx context.Context, channel string, msg Update)
	// AllowTeleport accepts any movement, for trying the game without walking.
	AllowTeleport bool
	// now overrides the database clock in tests.
	now func() time.Time
}

// Open connects to Postgres and applies any new migrations.
func Open(ctx context.Context, url string) (*Game, error) {
	db, err := pgxpool.New(ctx, url)
	if err != nil {
		return nil, err
	}
	g := &Game{db: db, Rules: rules.Default()}
	if err := g.migrate(ctx); err != nil {
		db.Close()
		return nil, err
	}
	return g, nil
}

func (g *Game) Close()                         { g.db.Close() }
func (g *Game) Ping(ctx context.Context) error { return g.db.Ping(ctx) }

func (g *Game) tx(ctx context.Context, f func(pgx.Tx) error) error {
	return pgx.BeginFunc(ctx, g.db, f)
}

func (g *Game) migrate(ctx context.Context) error {
	files, err := fs.Glob(migrations, "migrations/*.sql") // sorted by name
	if err != nil {
		return err
	}
	return g.tx(ctx, func(tx pgx.Tx) error {
		// Servers starting together take turns.
		if _, err := tx.Exec(ctx, `SELECT pg_advisory_xact_lock(7214001)`); err != nil {
			return err
		}
		if _, err := tx.Exec(ctx, `CREATE TABLE IF NOT EXISTS migrations (name text PRIMARY KEY)`); err != nil {
			return err
		}
		for _, name := range files {
			tag, err := tx.Exec(ctx, `INSERT INTO migrations VALUES ($1) ON CONFLICT DO NOTHING`, name)
			if err != nil {
				return err
			}
			if tag.RowsAffected() == 0 {
				continue
			}
			sql, err := migrations.ReadFile(name)
			if err != nil {
				return err
			}
			if _, err := tx.Exec(ctx, string(sql)); err != nil {
				return fmt.Errorf("%s: %w", name, err)
			}
		}
		return nil
	})
}

// clock reads the database clock, so servers never disagree about the time.
// Call it after taking locks: time spent waiting must not be missed.
func (g *Game) clock(ctx context.Context, tx pgx.Tx) (time.Time, error) {
	if g.now != nil {
		return g.now(), nil
	}
	var t time.Time
	err := tx.QueryRow(ctx, `SELECT clock_timestamp()`).Scan(&t)
	return t, err
}

type round struct {
	ID     int64
	Area   int64
	Number int
	Start  time.Time
	End    time.Time
	cfg    rules.Config
	tz     *time.Location
	open   bool
}

// world returns an engine for this round holding no teams, zones or sites.
func (r round) world() (*rules.World, error) { return rules.New(r.cfg, r.tz, r.Start) }

// currentRound finds the area's round at now, starting the next one if the
// last has ended.
func (g *Game) currentRound(ctx context.Context, tx pgx.Tx, area int64, now time.Time) (round, error) {
	for {
		r := round{Area: area}
		var tz string
		err := tx.QueryRow(ctx, `
			SELECT r.id, r.number, r.starts_at, r.ends_at, r.config, a.timezone, a.open
			FROM rounds r JOIN areas a ON a.id = r.area_id
			WHERE r.area_id = $1 ORDER BY r.number DESC LIMIT 1`, area).
			Scan(&r.ID, &r.Number, &r.Start, &r.End, &r.cfg, &tz, &r.open)
		if errors.Is(err, pgx.ErrNoRows) {
			return r, rules.ErrNotRunning
		}
		if err != nil {
			return r, err
		}
		if r.tz, err = time.LoadLocation(tz); err != nil {
			return r, err
		}
		r.cfg.RoundLength = r.End.Sub(r.Start)
		if now.Before(r.End) {
			return r, nil
		}
		if err := g.addRound(ctx, tx, area, r.Number+1, r.End.In(r.tz)); err != nil {
			return r, err
		}
	}
}

// addRound creates a week-long round. Weeks are counted on the local calendar,
// so rounds keep starting at midnight when the clocks change.
func (g *Game) addRound(ctx context.Context, tx pgx.Tx, area int64, number int, start time.Time) error {
	if err := g.Rules.Validate(); err != nil {
		return err
	}
	if g.Rules.PerPlayer {
		// It would need every site a team owns updated when someone joins.
		return errors.New("game: per-player production is not supported by the server")
	}
	_, err := tx.Exec(ctx, `
		INSERT INTO rounds (area_id, number, starts_at, ends_at, config)
		VALUES ($1, $2, $3, $4, $5) ON CONFLICT (area_id, number) DO NOTHING`,
		area, number, start, start.AddDate(0, 0, 7), g.Rules)
	return err
}
