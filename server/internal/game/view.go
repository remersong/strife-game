package game

import (
	"cmp"
	"context"
	"errors"
	"fmt"
	"math"
	"math/rand/v2"
	"slices"
	"strconv"
	"time"

	"github.com/jackc/pgx/v5"
	h3 "github.com/uber/h3-go/v4"

	"strife/server/internal/rules"
)

const (
	viewRings = 2   // zones shown around the center, in rings
	maxCrates = 100 // per zone, for rule sets with no limit of their own
)

// AreaView is everything a player may know about nearby zones in one area.
type AreaView struct {
	ID       int64             `json:"id"`
	Name     string            `json:"name"`
	Open     bool              `json:"open"`
	Round    int               `json:"round"`
	StartsAt time.Time         `json:"starts_at"`
	EndsAt   time.Time         `json:"ends_at"`
	Carrying int               `json:"carrying"`
	Zones    []ZoneView        `json:"zones"`
	Sites    []SiteView        `json:"sites"`
	Crates   []CrateView       `json:"crates"`
	Teams    map[string]string `json:"teams"` // names of teams that own something here
}

type ZoneView struct {
	ID       string       `json:"id"`       // H3 index
	Boundary [][2]float64 `json:"boundary"` // latitude, longitude
}

type SiteView struct {
	ID     int64   `json:"id"`
	Zone   string  `json:"zone"`
	City   bool    `json:"city"`
	Name   string  `json:"name"`
	Lat    float64 `json:"lat"`
	Lng    float64 `json:"lng"`
	Owner  string  `json:"owner,omitempty"`
	Troops *int    `json:"troops"` // null when too far away to see
}

type CrateView struct {
	ID      int64   `json:"id"`
	Lat     float64 `json:"lat"`
	Lng     float64 `json:"lng"`
	Left    int     `json:"left"` // claims remaining
	Claimed bool    `json:"claimed"`
}

// Map records where the player is and returns the zones around center.
// Troop counts depend on where the player is, never on where they look.
func (g *Game) Map(ctx context.Context, account string, pos, center rules.LatLng) ([]AreaView, error) {
	if !validPos(pos) || !validPos(center) {
		return nil, ErrPosition
	}
	cell, err := cellAt(center)
	if err != nil {
		return nil, ErrPosition
	}
	disk, err := cell.GridDisk(viewRings)
	if err != nil {
		return nil, err
	}
	cells := make([]int64, len(disk))
	for i, c := range disk {
		cells[i] = int64(c)
	}

	var me person
	err = g.tx(ctx, func(tx pgx.Tx) error {
		people, err := lockPeople(ctx, tx, account)
		if err != nil {
			return err
		}
		var ok bool
		if me, ok = people[account]; !ok {
			return rules.ErrUnknown
		}
		now, err := g.clock(ctx, tx)
		if err != nil {
			return err
		}
		if me.tooFast(pos, now) {
			return ErrTooFast
		}
		return see(ctx, tx, account, pos, now)
	})
	if err != nil {
		return nil, err
	}

	rows, err := g.db.Query(ctx, `
		SELECT a.id, a.name, array_agg(z.h3 ORDER BY z.h3) FROM zones z JOIN areas a ON a.id = z.area_id
		WHERE z.h3 = ANY($1) GROUP BY a.id ORDER BY a.id`, cells)
	if err != nil {
		return nil, err
	}
	type found struct {
		id    int64
		name  string
		zones []int64
	}
	areas, err := pgx.CollectRows(rows, func(row pgx.CollectableRow) (f found, err error) {
		return f, row.Scan(&f.id, &f.name, &f.zones)
	})
	if err != nil {
		return nil, err
	}
	out := []AreaView{}
	for _, a := range areas {
		v := AreaView{ID: a.id, Name: a.name}
		if err := g.tx(ctx, func(tx pgx.Tx) error { return g.viewArea(ctx, tx, &v, a.zones, me, pos) }); err != nil {
			return nil, err
		}
		out = append(out, v)
	}
	return out, nil
}

func (g *Game) viewArea(ctx context.Context, tx pgx.Tx, v *AreaView, zones []int64, me person, pos rules.LatLng) error {
	now, err := g.clock(ctx, tx)
	if err != nil {
		return err
	}
	r, err := g.currentRound(ctx, tx, v.ID, now)
	if err != nil {
		return err
	}
	v.Open, v.Round, v.StartsAt, v.EndsAt = r.open, r.Number, r.Start, r.End
	v.Zones, v.Sites, v.Crates, v.Teams = []ZoneView{}, []SiteView{}, []CrateView{}, map[string]string{}
	if err := g.dropCrates(ctx, tx, r, zones, now); err != nil {
		return err
	}
	w, err := r.world()
	if err != nil {
		return err
	}
	for _, z := range zones {
		if err := w.AddZone(zoneID(z), r.open); err != nil {
			return err
		}
		boundary, err := h3.Cell(z).Boundary()
		if err != nil {
			return err
		}
		zv := ZoneView{ID: h3.Cell(z).String()}
		for _, p := range boundary {
			zv.Boundary = append(zv.Boundary, [2]float64{p.Lat, p.Lng})
		}
		v.Zones = append(v.Zones, zv)
	}
	names, err := loadSites(ctx, tx, w, r, `s.zone = ANY($5)`, zones)
	if err != nil {
		return err
	}
	team := rules.TeamID("")
	if me.team != nil {
		team = rules.TeamID(*me.team)
	}
	for _, s := range w.Sites(now) {
		if s.Owner != "" {
			v.Teams[string(s.Owner)] = ""
		}
	}
	// A player without a team sees what any rival would.
	if err := w.AddTeam(cmp.Or(team, "none")); err != nil {
		return err
	}
	if err := loadCarry(ctx, tx, w, r.ID, now, me.id, cmp.Or(team, "none")); err != nil {
		return err
	}
	pid := rules.PlayerID(me.id)
	v.Carrying = w.Carrying(pid, now)
	seen, err := w.View(now, pid, pos)
	if err != nil {
		return err
	}
	for _, s := range seen {
		id, _ := strconv.ParseInt(string(s.ID), 10, 64)
		z, _ := strconv.ParseInt(string(s.Zone), 10, 64)
		sv := SiteView{ID: id, Zone: h3.Cell(z).String(), City: s.Kind == rules.City, Name: names[id],
			Lat: s.Loc.Lat, Lng: s.Loc.Lng, Owner: string(s.Owner)}
		if s.Known {
			sv.Troops = &s.Troops
		}
		v.Sites = append(v.Sites, sv)
	}
	if err := teamNames(ctx, tx, v.Teams); err != nil {
		return err
	}
	rows, err := tx.Query(ctx, `
		SELECT c.id, ST_Y(s.loc::geometry), ST_X(s.loc::geometry), $3 - cardinality(c.claimed_by), $4::uuid = ANY(c.claimed_by)
		FROM crates c JOIN sites s ON s.id = c.site_id
		WHERE c.round_id = $1 AND s.zone = ANY($2) AND NOT c.done ORDER BY c.id`, r.ID, zones, r.cfg.CrateClaims, me.id)
	if err != nil {
		return err
	}
	var c CrateView
	_, err = pgx.ForEachRow(rows, []any{&c.ID, &c.Lat, &c.Lng, &c.Left, &c.Claimed}, func() error {
		v.Crates = append(v.Crates, c)
		return nil
	})
	return err
}

func teamNames(ctx context.Context, tx pgx.Tx, teams map[string]string) error {
	ids := make([]string, 0, len(teams))
	for id := range teams {
		ids = append(ids, id)
	}
	rows, err := tx.Query(ctx, `SELECT id::text, name FROM teams WHERE id = ANY($1::uuid[])`, ids)
	if err != nil {
		return err
	}
	var id, name string
	_, err = pgx.ForEachRow(rows, []any{&id, &name}, func() error { teams[id] = name; return nil })
	return err
}

// loadSites fills the engine with sites as they stand this round. The filter
// is a trusted SQL fragment that uses $5.
func loadSites(ctx context.Context, tx pgx.Tx, w *rules.World, r round, filter string, arg any) (map[int64]string, error) {
	rows, err := tx.Query(ctx, `
		SELECT s.id, s.zone, s.kind, s.name, ST_Y(s.loc::geometry), ST_X(s.loc::geometry),
		       coalesce(t.owner::text, ''), coalesce(t.troops, CASE s.kind WHEN 1 THEN $2::int ELSE $3::int END),
		       coalesce(t.as_of, $4), coalesce(t.since, $4)
		FROM sites s LEFT JOIN site_states t ON t.site_id = s.id AND t.round_id = $1
		WHERE `+filter+` ORDER BY s.id`, r.ID, r.cfg.NeutralCity, r.cfg.NeutralBlock, r.Start, arg)
	if err != nil {
		return nil, err
	}
	names := map[int64]string{}
	var id, zone int64
	var kind int
	var name string
	var s rules.SiteState
	_, err = pgx.ForEachRow(rows, []any{&id, &zone, &kind, &name, &s.Loc.Lat, &s.Loc.Lng, &s.Owner, &s.Troops, &s.AsOf, &s.Since}, func() error {
		names[id] = name
		s.ID, s.Zone, s.Kind = siteID(id), zoneID(zone), rules.Kind(kind)
		return w.ImportSite(s)
	})
	return names, err
}

// dropCrates adds the crates that have fallen since anyone last looked. A
// crate can only be claimed after it is seen, so catching up on demand gives
// the same result as a timer, without one running for the whole planet.
func (g *Game) dropCrates(ctx context.Context, tx pgx.Tx, r round, zones []int64, now time.Time) error {
	if !r.open || now.Before(r.Start) {
		return nil
	}
	slot := int64(now.Sub(r.Start) / r.cfg.CrateInterval)
	limit := r.cfg.CrateMax
	if limit == 0 {
		limit = maxCrates
	}
	for _, zone := range zones { // sorted, so concurrent views cannot deadlock
		// The row lock taken by the upsert makes simultaneous views take turns.
		var last int64
		err := tx.QueryRow(ctx, `
			INSERT INTO crate_drops AS d VALUES ($1, $2, -1)
			ON CONFLICT (round_id, zone) DO UPDATE SET last_slot = d.last_slot WHERE d.last_slot < $3
			RETURNING last_slot`, r.ID, zone, slot).Scan(&last)
		if errors.Is(err, pgx.ErrNoRows) {
			continue // up to date
		}
		if err != nil {
			return err
		}
		rows, err := tx.Query(ctx, `SELECT id FROM sites WHERE zone = $1 ORDER BY id`, zone)
		if err != nil {
			return err
		}
		sites, err := pgx.CollectRows(rows, pgx.RowTo[int64])
		if err != nil {
			return err
		}
		var active int
		if err := tx.QueryRow(ctx, `
			SELECT count(*) FROM crates c JOIN sites s ON s.id = c.site_id
			WHERE c.round_id = $1 AND s.zone = $2 AND NOT c.done`, r.ID, zone).Scan(&active); err != nil {
			return err
		}
		n := int(min(slot-last, int64(max(0, limit-active))))
		for ; n > 0 && len(sites) > 0; n-- {
			if _, err := tx.Exec(ctx, `INSERT INTO crates (round_id, site_id) VALUES ($1, $2)`,
				r.ID, sites[rand.IntN(len(sites))]); err != nil {
				return err
			}
		}
		if _, err := tx.Exec(ctx, `UPDATE crate_drops SET last_slot = $3 WHERE round_id = $1 AND zone = $2`, r.ID, zone, slot); err != nil {
			return err
		}
	}
	return nil
}

type Score struct {
	Team   string  `json:"team"`
	Name   string  `json:"name"`
	Points float64 `json:"points"`
	Cities int     `json:"cities"`
}

// Scores returns a round's standings, best first. Round 0 means the current one.
func (g *Game) Scores(ctx context.Context, area int64, number int) (int, []Score, error) {
	out := []Score{}
	err := g.tx(ctx, func(tx pgx.Tx) error {
		now, err := g.clock(ctx, tx)
		if err != nil {
			return err
		}
		r, err := g.currentRound(ctx, tx, area, now)
		if err != nil {
			return err
		}
		if number != 0 && number != r.Number {
			err := tx.QueryRow(ctx, `SELECT id, number, starts_at, ends_at, config FROM rounds WHERE area_id = $1 AND number = $2`,
				area, number).Scan(&r.ID, &r.Number, &r.Start, &r.End, &r.cfg)
			if errors.Is(err, pgx.ErrNoRows) {
				return rules.ErrUnknown
			}
			if err != nil {
				return err
			}
			r.cfg.RoundLength = r.End.Sub(r.Start)
		}
		number = r.Number
		w, err := r.world()
		if err != nil {
			return err
		}
		rows, err := tx.Query(ctx, `SELECT team_id::text, held_us FROM team_banks WHERE round_id = $1`, r.ID)
		if err != nil {
			return err
		}
		var team rules.TeamID
		var held int64
		if _, err := pgx.ForEachRow(rows, []any{&team, &held}, func() error {
			return w.ImportTeam(team, time.Duration(held)*time.Microsecond)
		}); err != nil {
			return err
		}
		rows, err = tx.Query(ctx, `SELECT h3 FROM zones WHERE area_id = $1`, area)
		if err != nil {
			return err
		}
		var zone int64
		if _, err := pgx.ForEachRow(rows, []any{&zone}, func() error { return w.AddZone(zoneID(zone), r.open) }); err != nil {
			return err
		}
		if _, err := loadSites(ctx, tx, w, r, `s.kind = 1 AND s.zone IN (SELECT h3 FROM zones WHERE area_id = $5)`, area); err != nil {
			return err
		}
		names, cities := map[string]string{}, w.Cities()
		scores := w.Scores(now)
		for t := range scores {
			names[string(t)] = ""
		}
		if err := teamNames(ctx, tx, names); err != nil {
			return err
		}
		for t, p := range scores {
			out = append(out, Score{string(t), names[string(t)], math.Round(p*100) / 100, cities[t]})
		}
		return nil
	})
	slices.SortFunc(out, func(a, b Score) int {
		return cmp.Or(cmp.Compare(b.Points, a.Points), cmp.Compare(a.Name, b.Name))
	})
	if err != nil {
		return 0, nil, fmt.Errorf("scores: %w", err)
	}
	return number, out, nil
}
