package game

import (
	"context"
	"errors"
	"fmt"
	"time"

	"github.com/jackc/pgx/v5"
	h3 "github.com/uber/h3-go/v4"

	"strife/server/internal/rules"
)

// ZoneResolution is the H3 grid size used for zones, about 0.7 km² each.
const ZoneResolution = 8

func cellAt(p rules.LatLng) (h3.Cell, error) {
	return h3.LatLngToCell(h3.NewLatLng(p.Lat, p.Lng), ZoneResolution)
}

// NewArea adds a closed area covering a circle, and its first round.
func (g *Game) NewArea(ctx context.Context, name, timezone string, center rules.LatLng, meters float64, start time.Time) (int64, error) {
	if _, err := time.LoadLocation(timezone); err != nil || timezone == "" {
		return 0, fmt.Errorf("game: unknown time zone %q", timezone)
	}
	var id int64
	err := g.tx(ctx, func(tx pgx.Tx) error {
		err := tx.QueryRow(ctx, `
			INSERT INTO areas (name, timezone, boundary)
			VALUES ($1, $2, ST_Multi(ST_Buffer(ST_MakePoint($3, $4)::geography, $5)::geometry)::geography)
			RETURNING id`, name, timezone, center.Lng, center.Lat, meters).Scan(&id)
		if err != nil {
			return err
		}
		return g.addRound(ctx, tx, id, 1, start)
	})
	return id, err
}

// SetAreaOpen turns play in an area on or off. The map stays visible.
func (g *Game) SetAreaOpen(ctx context.Context, area int64, open bool) error {
	tag, err := g.db.Exec(ctx, `UPDATE areas SET open = $2 WHERE id = $1`, area, open)
	if err == nil && tag.RowsAffected() == 0 {
		return rules.ErrUnknown
	}
	return err
}

// AddSite places a landmark, which must lie inside the area's boundary.
func (g *Game) AddSite(ctx context.Context, area int64, kind rules.Kind, name string, loc rules.LatLng) (int64, error) {
	cell, err := cellAt(loc)
	if err != nil {
		return 0, err
	}
	var id int64
	err = g.tx(ctx, func(tx pgx.Tx) error {
		var inside bool
		if err := tx.QueryRow(ctx, `SELECT ST_Covers(boundary, ST_MakePoint($2, $3)::geography) FROM areas WHERE id = $1`,
			area, loc.Lng, loc.Lat).Scan(&inside); err != nil {
			return err
		}
		if !inside {
			return errors.New("game: site is outside the area")
		}
		var owner int64
		if err := tx.QueryRow(ctx, `
			INSERT INTO zones (h3, area_id) VALUES ($1, $2)
			ON CONFLICT (h3) DO UPDATE SET h3 = excluded.h3 RETURNING area_id`, int64(cell), area).Scan(&owner); err != nil {
			return err
		}
		if owner != area {
			return errors.New("game: this zone belongs to another area")
		}
		return tx.QueryRow(ctx, `
			INSERT INTO sites (zone, kind, name, loc) VALUES ($1, $2, $3, ST_MakePoint($4, $5)::geography) RETURNING id`,
			int64(cell), int(kind), name, loc.Lng, loc.Lat).Scan(&id)
	})
	return id, err
}
