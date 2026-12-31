package game

import (
	"context"
	"errors"
	"fmt"
	"slices"
	"strings"
	"time"

	"github.com/jackc/pgx/v5"

	"strife/server/internal/rules"
)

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

// AddZone adds a zone and extends the area to cover it. The boundary is one
// ring without its closing point.
func (g *Game) AddZone(ctx context.Context, area int64, boundary []rules.LatLng) (int64, error) {
	if len(boundary) < 3 {
		return 0, errors.New("game: a zone needs at least 3 corners")
	}
	var ring strings.Builder
	for _, p := range append(slices.Clone(boundary), boundary[0]) {
		if !validPos(p) {
			return 0, ErrPosition
		}
		if ring.Len() > 0 {
			ring.WriteByte(',')
		}
		fmt.Fprintf(&ring, "%.7f %.7f", p.Lng, p.Lat)
	}
	shape := "POLYGON((" + ring.String() + "))"
	var id int64
	err := g.tx(ctx, func(tx pgx.Tx) error {
		var valid, clash bool
		// Neighbors share a border, and rounding may make them overlap by a hair.
		if err := tx.QueryRow(ctx, `
			SELECT ST_IsValid(g), EXISTS (SELECT 1 FROM zones z WHERE ST_Intersects(z.boundary, g::geography)
				AND ST_Area(ST_Intersection(z.boundary::geometry, g)) > ST_Area(g) / 100)
			FROM ST_GeomFromText($1, 4326) g`, shape).Scan(&valid, &clash); err != nil {
			return err
		}
		if !valid {
			return errors.New("game: the zone's boundary crosses itself")
		}
		if clash {
			return errors.New("game: the zone overlaps another")
		}
		if err := tx.QueryRow(ctx, `INSERT INTO zones (area_id, boundary) VALUES ($1, ST_GeomFromText($2, 4326)::geography) RETURNING id`,
			area, shape).Scan(&id); err != nil {
			return err
		}
		_, err := tx.Exec(ctx, `
			UPDATE areas SET boundary = ST_Multi(ST_Union(boundary::geometry, ST_GeomFromText($2, 4326)))::geography WHERE id = $1`, area, shape)
		return err
	})
	return id, err
}

// AddSite places a landmark, which must lie inside one of the area's zones.
func (g *Game) AddSite(ctx context.Context, area int64, kind rules.Kind, name string, loc rules.LatLng) (int64, error) {
	var id int64
	err := g.db.QueryRow(ctx, `
		INSERT INTO sites (zone, kind, name, loc)
		SELECT id, $4, $5, ST_MakePoint($2, $3)::geography FROM zones
		WHERE area_id = $1 AND ST_Covers(boundary, ST_MakePoint($2, $3)::geography) ORDER BY id LIMIT 1
		RETURNING id`, area, loc.Lng, loc.Lat, int(kind), name).Scan(&id)
	if errors.Is(err, pgx.ErrNoRows) {
		return 0, errors.New("game: site is outside every zone")
	}
	return id, err
}
