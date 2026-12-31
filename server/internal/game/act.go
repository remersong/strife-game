package game

import (
	"context"
	"errors"
	"math"
	"strconv"
	"time"

	"github.com/jackc/pgx/v5"
	"github.com/jackc/pgx/v5/pgtype"

	"strife/server/internal/rules"
)

var (
	ErrRequest  = errors.New("malformed request")
	ErrTooFast  = errors.New("moved too fast to be real")
	ErrAbsent   = errors.New("that teammate has not been seen nearby")
	ErrPosition = errors.New("invalid position")
)

const (
	maxSpeed     = 70.0  // meters per second; faster than any car trip
	jitterMeters = 200.0 // GPS can jump this far at any time
	nearbyFor    = 2 * time.Minute
)

type ActionKind string

const (
	Claim    ActionKind = "claim"
	Collect  ActionKind = "collect"
	Deposit  ActionKind = "deposit"
	Attack   ActionKind = "attack"
	Transfer ActionKind = "transfer"
)

// Action is something a player asks to do from where they are standing.
type Action struct {
	RequestID string     `json:"request_id"` // chosen by the client; reuse it when retrying
	Kind      ActionKind `json:"kind"`
	Lat       float64    `json:"lat"`
	Lng       float64    `json:"lng"`
	Site      int64      `json:"site,omitempty"`
	Crate     int64      `json:"crate,omitempty"`
	To        string     `json:"to,omitempty"` // account receiving a transfer
	Troops    int        `json:"troops,omitempty"`
}

// Result is what the acting player learns.
type Result struct {
	Event    rules.EventKind `json:"event"`
	At       time.Time       `json:"at"`
	Site     int64           `json:"site,omitempty"`
	Troops   int             `json:"troops"`
	Garrison int             `json:"garrison"`
	Carrying int             `json:"carrying"`
}

// Update is a live message. Captures go to the whole area without troop
// counts; attacks on a team's own site go to that team only.
type Update struct {
	Type string    `json:"type"`
	Site int64     `json:"site,omitempty"`
	Team string    `json:"team,omitempty"`
	Prev string    `json:"prev,omitempty"`
	At   time.Time `json:"at,omitzero"`
}

func AreaChannel(id int64) string    { return "area:" + strconv.FormatInt(id, 10) }
func TeamChannel(team string) string { return "team:" + team }

func siteID(id int64) rules.SiteID { return rules.SiteID(strconv.FormatInt(id, 10)) }
func zoneID(h int64) rules.ZoneID  { return rules.ZoneID(strconv.FormatInt(h, 10)) }
func validUUID(s string) bool      { var u pgtype.UUID; return u.Scan(s) == nil && u.Valid }
func canonical(s string) string    { var u pgtype.UUID; u.Scan(s); return u.String() }
func validPos(p rules.LatLng) bool { return math.Abs(p.Lat) <= 90 && math.Abs(p.Lng) <= 180 }

type person struct {
	id   string
	team *string
	lat  *float64
	lng  *float64
	seen *time.Time
}

func (g *Game) tooFast(p person, to rules.LatLng, now time.Time) bool {
	if g.AllowTeleport || p.seen == nil {
		return false
	}
	d := rules.Distance(rules.LatLng{Lat: *p.lat, Lng: *p.lng}, to)
	return d > jitterMeters && d/math.Max(1, now.Sub(*p.seen).Seconds()) > maxSpeed
}

// lockPeople locks accounts in ID order, so two actions cannot deadlock.
func lockPeople(ctx context.Context, tx pgx.Tx, ids ...string) (map[string]person, error) {
	rows, err := tx.Query(ctx, `
		SELECT id, team_id, last_lat, last_lng, last_seen FROM accounts
		WHERE id = ANY($1::uuid[]) ORDER BY id FOR NO KEY UPDATE`, ids)
	if err != nil {
		return nil, err
	}
	out := map[string]person{}
	var p person
	_, err = pgx.ForEachRow(rows, []any{&p.id, &p.team, &p.lat, &p.lng, &p.seen}, func() error {
		out[p.id] = p
		p = person{}
		return nil
	})
	return out, err
}

func see(ctx context.Context, tx pgx.Tx, id string, pos rules.LatLng, now time.Time) error {
	_, err := tx.Exec(ctx, `UPDATE accounts SET last_lat = $2, last_lng = $3, last_seen = $4 WHERE id = $1`,
		id, pos.Lat, pos.Lng, now)
	return err
}

// Act runs one action. It locks the player, then the site or crate, applies
// the rules, and saves everything in a single transaction. Repeating a
// request ID returns the first result without acting again.
func (g *Game) Act(ctx context.Context, account string, a Action) (Result, error) {
	pos := rules.LatLng{Lat: a.Lat, Lng: a.Lng}
	if !validPos(pos) {
		return Result{}, ErrPosition
	}
	if !validUUID(a.RequestID) || (a.Kind == Transfer && !validUUID(a.To)) {
		return Result{}, ErrRequest
	}
	var res Result
	var updates map[string]Update
	err := g.tx(ctx, func(tx pgx.Tx) error {
		ids := []string{account}
		if a.Kind == Transfer {
			a.To = canonical(a.To)
			ids = append(ids, a.To)
		}
		people, err := lockPeople(ctx, tx, ids...)
		if err != nil {
			return err
		}
		me, ok := people[account]
		if !ok {
			return rules.ErrUnknown
		}
		err = tx.QueryRow(ctx, `SELECT result FROM actions WHERE account_id = $1 AND request_id = $2`,
			account, a.RequestID).Scan(&res)
		if err == nil || !errors.Is(err, pgx.ErrNoRows) {
			return err
		}
		if me.team == nil {
			return ErrNoTeam
		}
		res, updates, err = g.apply(ctx, tx, people, me, a, pos)
		return err
	})
	if err != nil {
		return Result{}, err
	}
	if g.Publish != nil {
		for channel, u := range updates {
			g.Publish(ctx, channel, u)
		}
	}
	return res, nil
}

func (g *Game) apply(ctx context.Context, tx pgx.Tx, people map[string]person, me person, a Action, pos rules.LatLng) (Result, map[string]Update, error) {
	fail := func(err error) (Result, map[string]Update, error) {
		if errors.Is(err, pgx.ErrNoRows) {
			err = rules.ErrUnknown
		}
		return Result{}, nil, err
	}

	// Find the zone, then the round being played there.
	var zone, area, crateSite int64
	var err error
	switch a.Kind {
	case Claim:
		err = tx.QueryRow(ctx, `
			SELECT z.id, z.area_id, s.id FROM crates c JOIN sites s ON s.id = c.site_id JOIN zones z ON z.id = s.zone
			WHERE c.id = $1`, a.Crate).Scan(&zone, &area, &crateSite)
	case Collect, Deposit, Attack:
		err = tx.QueryRow(ctx, `SELECT z.id, z.area_id FROM sites s JOIN zones z ON z.id = s.zone WHERE s.id = $1`,
			a.Site).Scan(&zone, &area)
	case Transfer:
		// Carried troops belong to a round, so the hand-off needs an area too.
		err = tx.QueryRow(ctx, `SELECT 0, id FROM areas WHERE ST_Covers(boundary, ST_MakePoint($1, $2)::geography) ORDER BY id LIMIT 1`,
			a.Lng, a.Lat).Scan(&zone, &area)
	default:
		err = ErrRequest
	}
	if err != nil {
		return fail(err)
	}
	early, err := g.clock(ctx, tx)
	if err != nil {
		return fail(err)
	}
	r, err := g.currentRound(ctx, tx, area, early)
	if err != nil {
		return fail(err)
	}
	if a.Kind == Transfer && !r.open {
		return fail(rules.ErrZoneClosed)
	}

	w, err := r.world()
	if err != nil {
		return fail(err)
	}
	if err := w.AddZone(zoneID(zone), r.open); err != nil {
		return fail(err)
	}
	var claimed []string
	switch a.Kind {
	case Claim:
		var done bool
		var loc rules.LatLng
		err = tx.QueryRow(ctx, `
			SELECT c.done, c.claimed_by::text[], ST_Y(s.loc::geometry), ST_X(s.loc::geometry)
			FROM crates c JOIN sites s ON s.id = c.site_id
			WHERE c.id = $1 AND c.round_id = $2 FOR UPDATE OF c`, a.Crate, r.ID).Scan(&done, &claimed, &loc.Lat, &loc.Lng)
		if err != nil {
			return fail(err)
		}
		if done {
			return fail(rules.ErrCrateDone)
		}
		by := make([]rules.PlayerID, len(claimed))
		for i, id := range claimed {
			by[i] = rules.PlayerID(id)
		}
		err = w.ImportCrate(rules.CrateID(a.Crate), zoneID(zone), loc, by)
	case Collect, Deposit, Attack:
		err = lockSite(ctx, tx, w, r, a.Site)
	}
	if err != nil {
		return fail(err)
	}

	// Everything that can change is locked, so this is the moment of the action.
	now, err := g.clock(ctx, tx)
	if err != nil {
		return fail(err)
	}
	if g.tooFast(me, pos, now) {
		return fail(ErrTooFast)
	}
	team := rules.TeamID(*me.team)
	if site, ok := w.ExportSite(siteID(a.Site)); ok && site.Owner != "" && site.Owner != team {
		if err := w.AddTeam(site.Owner); err != nil {
			return fail(err)
		}
	}
	if err := w.AddTeam(team); err != nil {
		return fail(err)
	}
	if err := loadCarry(ctx, tx, w, r.ID, now, me.id, team); err != nil {
		return fail(err)
	}

	pid := rules.PlayerID(me.id)
	var e rules.Event
	switch a.Kind {
	case Claim:
		e, err = w.ClaimCrate(now, pid, pos, zoneID(zone), rules.CrateID(a.Crate))
	case Collect:
		e, err = w.Collect(now, pid, pos, siteID(a.Site), a.Troops)
	case Deposit:
		e, err = w.Deposit(now, pid, pos, siteID(a.Site), a.Troops)
	case Attack:
		e, err = w.Attack(now, pid, pos, siteID(a.Site), a.Troops)
	case Transfer:
		to, ok := people[a.To]
		if !ok || a.To == me.id || to.team == nil || *to.team != *me.team {
			return fail(rules.ErrTeammate)
		}
		if to.seen == nil || now.Sub(*to.seen) > nearbyFor {
			return fail(ErrAbsent)
		}
		if err := loadCarry(ctx, tx, w, r.ID, now, to.id, team); err != nil {
			return fail(err)
		}
		e, err = w.Transfer(now, pid, pos, rules.PlayerID(to.id), rules.LatLng{Lat: *to.lat, Lng: *to.lng}, a.Troops)
	}
	if err != nil {
		return fail(err)
	}

	// Save what changed.
	if err := see(ctx, tx, me.id, pos, now); err != nil {
		return fail(err)
	}
	for id := range people {
		if _, err := tx.Exec(ctx, `
			INSERT INTO carries VALUES ($1, $2, $3)
			ON CONFLICT (round_id, account_id) DO UPDATE SET batches = excluded.batches`,
			r.ID, id, w.ExportCarry(rules.PlayerID(id))); err != nil {
			return fail(err)
		}
	}
	updates := map[string]Update{}
	switch a.Kind {
	case Claim:
		_, err = tx.Exec(ctx, `UPDATE crates SET claimed_by = array_append(claimed_by, $2::uuid), done = $3 WHERE id = $1`,
			a.Crate, me.id, len(w.Crates(zoneID(zone))) == 0)
	case Collect, Deposit, Attack:
		s, _ := w.ExportSite(siteID(a.Site))
		var owner *rules.TeamID
		if s.Owner != "" {
			owner = &s.Owner
		}
		_, err = tx.Exec(ctx, `
			UPDATE site_states SET owner = $3, troops = $4, as_of = $5, since = $6 WHERE round_id = $1 AND site_id = $2`,
			r.ID, a.Site, owner, s.Troops, s.AsOf, s.Since)
		if err == nil && e.PrevOwner != "" {
			if held := w.Banked(e.PrevOwner); held > 0 {
				_, err = tx.Exec(ctx, `
					INSERT INTO team_banks VALUES ($1, $2, $3)
					ON CONFLICT (round_id, team_id) DO UPDATE SET held_us = team_banks.held_us + excluded.held_us`,
					r.ID, e.PrevOwner, held.Microseconds())
			}
		}
		if e.Kind == rules.Captured {
			updates[AreaChannel(area)] = Update{Type: "captured", Site: a.Site, Team: string(team), Prev: string(e.PrevOwner), At: now}
		} else if e.Kind == rules.Repelled && s.Owner != "" {
			updates[TeamChannel(string(s.Owner))] = Update{Type: "attacked", Site: a.Site, Team: string(team), At: now}
		}
	}
	if err != nil {
		return fail(err)
	}
	res := Result{Event: e.Kind, At: now, Site: a.Site, Troops: e.Troops, Garrison: e.Garrison, Carrying: w.Carrying(pid, now)}
	if a.Kind == Claim {
		res.Site = crateSite
	}
	if _, err := tx.Exec(ctx, `INSERT INTO actions VALUES ($1, $2, $3, $4, $5)`, me.id, a.RequestID, r.ID, now, res); err != nil {
		return fail(err)
	}
	return res, updates, nil
}

// lockSite locks a site's state for this round and loads it into the engine.
func lockSite(ctx context.Context, tx pgx.Tx, w *rules.World, r round, id int64) error {
	// The first touch in a round writes the unclaimed state.
	if _, err := tx.Exec(ctx, `
		INSERT INTO site_states (round_id, site_id, troops, as_of, since)
		SELECT $1, id, CASE kind WHEN 1 THEN $3::int ELSE $4::int END, $5, $5 FROM sites WHERE id = $2
		ON CONFLICT DO NOTHING`, r.ID, id, r.cfg.NeutralCity, r.cfg.NeutralBlock, r.Start); err != nil {
		return err
	}
	s := rules.SiteState{ID: siteID(id)}
	var zone int64
	var kind int
	err := tx.QueryRow(ctx, `
		SELECT s.zone, s.kind, ST_Y(s.loc::geometry), ST_X(s.loc::geometry), coalesce(t.owner::text, ''), t.troops, t.as_of, t.since
		FROM site_states t JOIN sites s ON s.id = t.site_id
		WHERE t.round_id = $1 AND t.site_id = $2 FOR UPDATE OF t`, r.ID, id).
		Scan(&zone, &kind, &s.Loc.Lat, &s.Loc.Lng, &s.Owner, &s.Troops, &s.AsOf, &s.Since)
	if err != nil {
		return err
	}
	s.Zone, s.Kind = zoneID(zone), rules.Kind(kind)
	return w.ImportSite(s)
}

func loadCarry(ctx context.Context, tx pgx.Tx, w *rules.World, round int64, now time.Time, id string, team rules.TeamID) error {
	var carry []rules.Carried
	err := tx.QueryRow(ctx, `SELECT batches FROM carries WHERE round_id = $1 AND account_id = $2`, round, id).Scan(&carry)
	if err != nil && !errors.Is(err, pgx.ErrNoRows) {
		return err
	}
	return w.ImportPlayer(now, rules.PlayerID(id), team, carry)
}
