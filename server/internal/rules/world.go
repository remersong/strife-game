// Package rules is the authoritative Strife game engine. It is deterministic
// and does no I/O: callers pass in the time and the player's position. A World
// is not safe for concurrent use; the caller must serialize access.
package rules

import (
	"errors"
	"fmt"
	"math"
	"sort"
	"time"
)

type (
	TeamID   string
	PlayerID string
	ZoneID   string
	SiteID   string
	CrateID  int
)

type Kind int

const (
	Block Kind = iota
	City
)

type LatLng struct{ Lat, Lng float64 }

// Distance returns meters between two points (haversine).
func Distance(a, b LatLng) float64 {
	const r, rad = 6371000.0, math.Pi / 180
	dLat, dLng := (b.Lat-a.Lat)*rad, (b.Lng-a.Lng)*rad
	h := math.Pow(math.Sin(dLat/2), 2) +
		math.Cos(a.Lat*rad)*math.Cos(b.Lat*rad)*math.Pow(math.Sin(dLng/2), 2)
	return 2 * r * math.Asin(math.Min(1, math.Sqrt(h)))
}

var (
	ErrUnknown    = errors.New("no such player, team, zone, site or crate")
	ErrDuplicate  = errors.New("already exists")
	ErrTeamFull   = errors.New("team is full")
	ErrNotRunning = errors.New("round is not running")
	ErrClosed     = errors.New("the game is closed at this hour")
	ErrZoneClosed = errors.New("this area is not open yet")
	ErrTooFar     = errors.New("too far away")
	ErrAmount     = errors.New("invalid number of troops")
	ErrNotOwner   = errors.New("your team does not own this")
	ErrOwnSite    = errors.New("your team already owns this")
	ErrCrateDone  = errors.New("crate already claimed")
	ErrCarryFull  = errors.New("cannot carry any more")
	ErrTeammate   = errors.New("not a teammate")
)

// Site is a block or a city. Troops is the garrison as of asOf; use
// World.Site to read the garrison at a given time.
type Site struct {
	ID     SiteID
	Zone   ZoneID
	Kind   Kind
	Loc    LatLng
	Owner  TeamID // empty when unclaimed
	Troops int
	asOf   time.Time
	since  time.Time // when Owner took it
}

type Crate struct {
	ID      CrateID
	Zone    ZoneID
	Loc     LatLng
	claimed map[PlayerID]bool
}

func (c *Crate) ClaimedBy(p PlayerID) bool { return c.claimed[p] }

type batch struct {
	n       int
	expires time.Time
}

type player struct {
	team  TeamID
	carry []batch // sorted by expiry
}

type zone struct {
	open   bool
	crates []*Crate
}

type EventKind string

const (
	Claimed     EventKind = "crate_claimed"
	Collected   EventKind = "collected"
	Deposited   EventKind = "deposited"
	Transferred EventKind = "transferred"
	Captured    EventKind = "captured"
	Repelled    EventKind = "repelled"
)

// Event describes one accepted action.
type Event struct {
	Kind      EventKind
	At        time.Time
	Player    PlayerID
	Team      TeamID
	To        PlayerID // transfers only
	Site      SiteID
	Crate     CrateID
	PrevOwner TeamID // captures only
	Troops    int    // troops moved or committed
	Garrison  int    // garrison afterwards
}

type World struct {
	cfg       Config
	tz        *time.Location
	round     int
	start     time.Time
	teams     map[TeamID][]PlayerID
	players   map[PlayerID]*player
	zones     map[ZoneID]*zone
	sites     map[SiteID]*Site
	siteIDs   []SiteID // insertion order, for deterministic iteration
	nextCrate CrateID
	held      map[TeamID]time.Duration // weighted city time from holdings that have ended
}

// New creates a world whose first round begins at start. tz decides the hours
// the game is open.
func New(cfg Config, tz *time.Location, start time.Time) (*World, error) {
	if err := cfg.Validate(); err != nil {
		return nil, err
	}
	if tz == nil {
		return nil, errors.New("rules: a time zone is required")
	}
	return &World{
		cfg: cfg, tz: tz, round: 1, start: start,
		teams: map[TeamID][]PlayerID{}, players: map[PlayerID]*player{},
		zones: map[ZoneID]*zone{}, sites: map[SiteID]*Site{},
		held: map[TeamID]time.Duration{},
	}, nil
}

func (w *World) Config() Config   { return w.cfg }
func (w *World) Round() int       { return w.round }
func (w *World) Start() time.Time { return w.start }
func (w *World) End() time.Time   { return w.start.Add(w.cfg.RoundLength) }

func (w *World) AddZone(id ZoneID, open bool) error {
	if w.zones[id] != nil {
		return ErrDuplicate
	}
	w.zones[id] = &zone{open: open}
	return nil
}

func (w *World) SetZoneOpen(id ZoneID, open bool) error {
	z := w.zones[id]
	if z == nil {
		return ErrUnknown
	}
	z.open = open
	return nil
}

func (w *World) AddSite(id SiteID, zoneID ZoneID, kind Kind, loc LatLng) error {
	if w.zones[zoneID] == nil {
		return ErrUnknown
	}
	if w.sites[id] != nil {
		return ErrDuplicate
	}
	s := &Site{ID: id, Zone: zoneID, Kind: kind, Loc: loc}
	w.neutralize(s)
	w.sites[id] = s
	w.siteIDs = append(w.siteIDs, id)
	return nil
}

func (w *World) AddTeam(id TeamID) error {
	if id == "" {
		return ErrUnknown
	}
	if _, ok := w.teams[id]; ok {
		return ErrDuplicate
	}
	w.teams[id] = nil
	return nil
}

func (w *World) AddPlayer(now time.Time, id PlayerID, team TeamID) error {
	members, ok := w.teams[team]
	if !ok {
		return ErrUnknown
	}
	if w.players[id] != nil {
		return ErrDuplicate
	}
	if len(members) >= w.cfg.TeamMax {
		return ErrTeamFull
	}
	// Bank production at the old team size before the size changes.
	for _, sid := range w.siteIDs {
		if s := w.sites[sid]; s.Owner == team {
			*s = w.at(*s, now)
		}
	}
	w.teams[team] = append(members, id)
	w.players[id] = &player{team: team}
	return nil
}

func (w *World) neutralize(s *Site) {
	s.Owner, s.asOf, s.Troops = "", w.start, w.cfg.NeutralBlock
	if s.Kind == City {
		s.Troops = w.cfg.NeutralCity
	}
}

// at returns the site with production applied up to now. Garrisons are stored
// as a count and a timestamp, so idle territory costs nothing to simulate.
func (w *World) at(s Site, now time.Time) Site {
	if now.After(w.End()) {
		now = w.End()
	}
	if s.Owner == "" || !now.After(s.asOf) {
		return s
	}
	rate, limit := w.cfg.BlockPerHour, w.cfg.BlockCap
	if s.Kind == City {
		rate, limit = w.cfg.CityPerHour, w.cfg.CityCap
	}
	if w.cfg.PerPlayer {
		rate *= len(w.teams[s.Owner])
	}
	if rate == 0 || (limit > 0 && s.Troops >= limit) {
		s.asOf = now
		return s
	}
	// Whole microseconds, so timestamps survive a round trip through Postgres.
	each := max((time.Hour / time.Duration(rate)).Truncate(time.Microsecond), time.Microsecond)
	made := int(now.Sub(s.asOf) / each)
	s.Troops += made
	s.asOf = s.asOf.Add(time.Duration(made) * each) // keep partial progress
	if limit > 0 && s.Troops >= limit {
		s.Troops, s.asOf = limit, now
	}
	return s
}

// Site returns a site as it stands at now.
func (w *World) Site(id SiteID, now time.Time) (Site, bool) {
	s := w.sites[id]
	if s == nil {
		return Site{}, false
	}
	return w.at(*s, now), true
}

// Sites returns every site as it stands at now, in the order they were added.
func (w *World) Sites(now time.Time) []Site {
	out := make([]Site, len(w.siteIDs))
	for i, id := range w.siteIDs {
		out[i] = w.at(*w.sites[id], now)
	}
	return out
}

// Crates returns a zone's crates, oldest first. Callers must not modify them.
func (w *World) Crates(id ZoneID) []*Crate {
	if z := w.zones[id]; z != nil {
		return z.crates
	}
	return nil
}

// Carrying returns the unexpired troops a player holds.
func (w *World) Carrying(id PlayerID, now time.Time) int {
	n := 0
	if p := w.players[id]; p != nil {
		for _, b := range p.carry {
			if b.expires.After(now) {
				n += b.n
			}
		}
	}
	return n
}

// CarryRoom returns how many more troops a player can pick up.
func (w *World) CarryRoom(id PlayerID, now time.Time) int {
	if w.cfg.CarryCap == 0 {
		return math.MaxInt32
	}
	return max(0, w.cfg.CarryCap-w.Carrying(id, now))
}

func (p *player) add(b batch) {
	i := sort.Search(len(p.carry), func(i int) bool { return p.carry[i].expires.After(b.expires) })
	p.carry = append(p.carry, batch{})
	copy(p.carry[i+1:], p.carry[i:])
	p.carry[i] = b
}

// take removes n troops, soonest to expire first. The caller has checked that
// the player has them.
func (p *player) take(n int, now time.Time) []batch {
	var taken, left []batch
	for _, b := range p.carry {
		if !b.expires.After(now) {
			continue
		}
		t := min(n, b.n)
		if t > 0 {
			taken = append(taken, batch{t, b.expires})
			n -= t
		}
		if b.n > t {
			left = append(left, batch{b.n - t, b.expires})
		}
	}
	p.carry = left
	return taken
}

// running checks the round and the hours; every action goes through it.
func (w *World) running(now time.Time) error {
	if now.Before(w.start) || !now.Before(w.End()) {
		return ErrNotRunning
	}
	if !w.OpenAt(now) {
		return ErrClosed
	}
	return nil
}

func (w *World) reach(z ZoneID, from, to LatLng) error {
	if !w.zones[z].open {
		return ErrZoneClosed
	}
	if !(Distance(from, to) <= w.cfg.ReachMeters) { // also rejects NaN
		return ErrTooFar
	}
	return nil
}

// visit validates an action at a site and brings its garrison up to date.
func (w *World) visit(now time.Time, pid PlayerID, pos LatLng, sid SiteID) (*player, *Site, error) {
	p, s := w.players[pid], w.sites[sid]
	if p == nil || s == nil {
		return nil, nil, ErrUnknown
	}
	if err := w.running(now); err != nil {
		return nil, nil, err
	}
	if err := w.reach(s.Zone, pos, s.Loc); err != nil {
		return nil, nil, err
	}
	*s = w.at(*s, now)
	return p, s, nil
}

// OpenAt reports whether the game is played at this hour.
func (w *World) OpenAt(now time.Time) bool {
	h := now.In(w.tz).Hour()
	return w.cfg.OpenHour == w.cfg.CloseHour || h >= w.cfg.OpenHour && h < w.cfg.CloseHour
}

// DropCrate places a crate. It reports false when the zone is closed or full.
func (w *World) DropCrate(zoneID ZoneID, loc LatLng) (CrateID, bool) {
	z := w.zones[zoneID]
	if z == nil || !z.open || (w.cfg.CrateMax > 0 && len(z.crates) >= w.cfg.CrateMax) {
		return 0, false
	}
	w.nextCrate++
	z.crates = append(z.crates, &Crate{ID: w.nextCrate, Zone: zoneID, Loc: loc, claimed: map[PlayerID]bool{}})
	return w.nextCrate, true
}

func (w *World) ClaimCrate(now time.Time, pid PlayerID, pos LatLng, zoneID ZoneID, id CrateID) (Event, error) {
	p, z := w.players[pid], w.zones[zoneID]
	if p == nil || z == nil {
		return Event{}, ErrUnknown
	}
	if err := w.running(now); err != nil {
		return Event{}, err
	}
	for i, c := range z.crates {
		if c.ID != id {
			continue
		}
		if err := w.reach(zoneID, pos, c.Loc); err != nil {
			return Event{}, err
		}
		if c.claimed[pid] {
			return Event{}, ErrCrateDone
		}
		n := min(w.cfg.CrateTroops, w.CarryRoom(pid, now))
		if n == 0 {
			return Event{}, ErrCarryFull
		}
		p.add(batch{n, now.Add(w.cfg.CarryLife)})
		c.claimed[pid] = true
		if len(c.claimed) >= w.cfg.CrateClaims {
			z.crates = append(z.crates[:i:i], z.crates[i+1:]...)
		}
		return Event{Kind: Claimed, At: now, Player: pid, Team: p.team, Crate: id, Troops: n}, nil
	}
	return Event{}, ErrUnknown
}

// Collect moves troops from an owned site to the player.
func (w *World) Collect(now time.Time, pid PlayerID, pos LatLng, sid SiteID, n int) (Event, error) {
	p, s, err := w.visit(now, pid, pos, sid)
	if err != nil {
		return Event{}, err
	}
	if s.Owner != p.team {
		return Event{}, ErrNotOwner
	}
	if n <= 0 || n > s.Troops {
		return Event{}, ErrAmount
	}
	if n > w.CarryRoom(pid, now) {
		return Event{}, ErrCarryFull
	}
	s.Troops -= n
	p.add(batch{n, now.Add(w.cfg.CarryLife)})
	return Event{Kind: Collected, At: now, Player: pid, Team: p.team, Site: sid, Troops: n, Garrison: s.Troops}, nil
}

// Deposit moves carried troops into an owned site. It may exceed the
// production cap, which only pauses production.
func (w *World) Deposit(now time.Time, pid PlayerID, pos LatLng, sid SiteID, n int) (Event, error) {
	p, s, err := w.visit(now, pid, pos, sid)
	if err != nil {
		return Event{}, err
	}
	if s.Owner != p.team {
		return Event{}, ErrNotOwner
	}
	if n <= 0 || n > w.Carrying(pid, now) {
		return Event{}, ErrAmount
	}
	p.take(n, now)
	s.Troops += n
	return Event{Kind: Deposited, At: now, Player: pid, Team: p.team, Site: sid, Troops: n, Garrison: s.Troops}, nil
}

// Attack commits n carried troops against a site the team does not own. The
// attack succeeds if n is at least the garrison; otherwise it wears the
// garrison down. Committed troops are spent either way.
func (w *World) Attack(now time.Time, pid PlayerID, pos LatLng, sid SiteID, n int) (Event, error) {
	p, s, err := w.visit(now, pid, pos, sid)
	if err != nil {
		return Event{}, err
	}
	if s.Owner == p.team {
		return Event{}, ErrOwnSite
	}
	if n <= 0 || n > w.Carrying(pid, now) {
		return Event{}, ErrAmount
	}
	p.take(n, now)
	e := Event{At: now, Player: pid, Team: p.team, Site: sid, Troops: n}
	if n < s.Troops {
		s.Troops -= n
		e.Kind, e.Garrison = Repelled, s.Troops
		return e, nil
	}
	if !w.cfg.CaptorInherits {
		s.Troops = n - s.Troops
	}
	e.Kind, e.PrevOwner, e.Garrison = Captured, s.Owner, s.Troops
	if s.Kind == City && s.Owner != "" {
		w.held[s.Owner] += w.holdTime(s.since, now)
	}
	s.Owner, s.asOf, s.since = p.team, now, now
	return e, nil
}

// Transfer hands carried troops to a teammate standing nearby. Troops keep
// their original expiry, so passing them around does not refresh them.
func (w *World) Transfer(now time.Time, from PlayerID, fromPos LatLng, to PlayerID, toPos LatLng, n int) (Event, error) {
	a, b := w.players[from], w.players[to]
	if a == nil || b == nil {
		return Event{}, ErrUnknown
	}
	if err := w.running(now); err != nil {
		return Event{}, err
	}
	if from == to || a.team != b.team {
		return Event{}, ErrTeammate
	}
	if !(Distance(fromPos, toPos) <= w.cfg.ReachMeters) {
		return Event{}, ErrTooFar
	}
	if n <= 0 || n > w.Carrying(from, now) {
		return Event{}, ErrAmount
	}
	if n > w.CarryRoom(to, now) {
		return Event{}, ErrCarryFull
	}
	for _, t := range a.take(n, now) {
		b.add(t)
	}
	return Event{Kind: Transferred, At: now, Player: from, Team: a.team, To: to, Troops: n}, nil
}

// openTime returns how much of [from, to) falls within opening hours, so
// cities score nothing while nobody can contest them.
func (w *World) openTime(from, to time.Time) time.Duration {
	if !to.After(from) {
		return 0
	}
	if w.cfg.OpenHour == w.cfg.CloseHour {
		return to.Sub(from)
	}
	var total time.Duration
	y, m, d := from.In(w.tz).Date()
	for ; ; d++ {
		open := time.Date(y, m, d, w.cfg.OpenHour, 0, 0, 0, w.tz)
		shut := time.Date(y, m, d, w.cfg.CloseHour, 0, 0, 0, w.tz)
		if !open.Before(to) {
			return total
		}
		if from.After(open) {
			open = from
		}
		if to.Before(shut) {
			shut = to
		}
		total += max(0, shut.Sub(open))
	}
}

// holdTime is openTime with the last 24 hours of the round weighted up.
func (w *World) holdTime(from, to time.Time) time.Duration {
	total := w.openTime(from, to)
	if final := w.End().Add(-24 * time.Hour); to.After(final) {
		if from.Before(final) {
			from = final
		}
		total += time.Duration(w.cfg.FinalDayX-1) * w.openTime(from, to)
	}
	return total
}

// Scores returns each team's points at now. The end bonus appears once the
// round is over. Teams that never held a city are omitted.
func (w *World) Scores(now time.Time) map[TeamID]float64 {
	over := !now.Before(w.End())
	if over {
		now = w.End()
	}
	held := map[TeamID]time.Duration{}
	for t, d := range w.held {
		held[t] = d
	}
	for _, s := range w.sites {
		if s.Kind == City && s.Owner != "" {
			held[s.Owner] += w.holdTime(s.since, now)
		}
	}
	out := map[TeamID]float64{}
	for t, d := range held {
		out[t] = d.Hours() * float64(w.cfg.HoldPoints)
	}
	if over {
		for t, n := range w.Cities() {
			out[t] += float64(n * w.cfg.EndPoints)
		}
	}
	return out
}

// SiteView is what one player may know about a site. Everyone sees ownership;
// Troops is meaningful only when Known.
type SiteView struct {
	ID     SiteID
	Zone   ZoneID
	Kind   Kind
	Loc    LatLng
	Owner  TeamID
	Troops int
	Known  bool
}

// View returns every site as the player sees it from pos. Servers must send
// clients this rather than Sites, and must not broadcast Event.Garrison.
func (w *World) View(now time.Time, pid PlayerID, pos LatLng) ([]SiteView, error) {
	p := w.players[pid]
	if p == nil {
		return nil, ErrUnknown
	}
	out := make([]SiteView, len(w.siteIDs))
	for i, id := range w.siteIDs {
		s := w.at(*w.sites[id], now)
		v := SiteView{ID: s.ID, Zone: s.Zone, Kind: s.Kind, Loc: s.Loc, Owner: s.Owner}
		if s.Owner == p.team || w.cfg.ScoutMeters == 0 || Distance(pos, s.Loc) <= w.cfg.ScoutMeters {
			v.Troops, v.Known = s.Troops, true
		}
		out[i] = v
	}
	return out, nil
}

// Cities counts the cities each team owns. Teams without one are omitted.
func (w *World) Cities() map[TeamID]int {
	out := map[TeamID]int{}
	for _, s := range w.sites {
		if s.Kind == City && s.Owner != "" {
			out[s.Owner]++
		}
	}
	return out
}

// NextRound resets territory, crates and carried troops. Teams stay together.
func (w *World) NextRound(start time.Time) error {
	if start.Before(w.End()) {
		return fmt.Errorf("rules: next round cannot start before %s", w.End())
	}
	w.round++
	w.start = start
	w.held = map[TeamID]time.Duration{}
	for _, s := range w.sites {
		w.neutralize(s)
	}
	for _, z := range w.zones {
		z.crates = nil
	}
	for _, p := range w.players {
		p.carry = nil
	}
	return nil
}
