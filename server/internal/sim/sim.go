// Package sim plays full rounds of Strife with simulated people, to tune the
// rules before anyone builds a client. Players are greedy and do not plan or
// coordinate, so treat results as comparisons between rule sets, not forecasts.
package sim

import (
	"container/heap"
	"errors"
	"fmt"
	"math"
	"math/rand"
	"time"

	"strife/server/internal/rules"
)

const (
	walkSpeed    = 1.3  // meters per second
	zoneSpacing  = 900. // meters between city centers
	blockRing    = 300. // meters from a city to its blocks
	metersPerLat = 111195.
)

var (
	origin = rules.LatLng{Lat: 42.3626, Lng: -71.3614}
	start  = time.Date(2027, 1, 4, 0, 0, 0, 0, time.UTC) // a Monday
)

type Setup struct {
	Zones int
	Teams []int // players on each team
	Rules rules.Config
}

// Town is a 40-person community release.
func Town(cfg rules.Config) Setup {
	return Setup{Zones: 7, Teams: []int{10, 8, 6, 5, 4, 3, 2, 1, 1}, Rules: cfg}
}

type Result struct {
	FirstCity     float64 // hours until any city falls; the full round if none does
	CitiesHeld    float64 // share of cities owned at the end
	TopShare      float64 // share of owned cities held by the leading team
	CityFlips     float64 // captures from another team, per city per round
	BlockFlips    float64 // captures from another team, per block per day
	LateFlips     float64 // share of block flips in the last two days
	Day3LeaderWon bool    // the leader after three days also finished first
	HadDay3Leader bool
	IdleSessions  float64 // share of sessions with nothing worth doing
	Actions       float64 // actions per session
	KmPerDay      float64 // walked per player
	MeanGarrison  float64 // per owned block at the end
	CitiesBySize  map[int]float64
}

type agent struct {
	id         rules.PlayerID
	team       rules.TeamID
	home, pos  rules.LatLng
	perDay     float64
	minutes    float64
	sessionEnd time.Time
	goal       goal
	acted      int
}

type goalKind int

const (
	none goalKind = iota
	crate
	collect
	attack
	reinforce
)

type goal struct {
	kind  goalKind
	site  rules.SiteID
	zone  rules.ZoneID
	crate rules.CrateID
	loc   rules.LatLng
	score float64
}

type event struct {
	at  time.Time
	seq int
	run func(now time.Time)
}

type queue []event

func (q queue) Len() int { return len(q) }
func (q queue) Less(i, j int) bool {
	if q[i].at.Equal(q[j].at) {
		return q[i].seq < q[j].seq
	}
	return q[i].at.Before(q[j].at)
}
func (q queue) Swap(i, j int) { q[i], q[j] = q[j], q[i] }
func (q *queue) Push(x any)   { *q = append(*q, x.(event)) }
func (q *queue) Pop() any {
	old := *q
	e := old[len(old)-1]
	*q = old[:len(old)-1]
	return e
}

type sim struct {
	w      *rules.World
	r      *rand.Rand
	q      queue
	seq    int
	zones  []rules.ZoneID
	center map[rules.ZoneID]rules.LatLng

	sessions, idle, actions        int
	cityFlips, blockFlips, lateBlk int
	firstCity                      time.Time
	meters                         float64
	err                            error // first refusal that a bot should never cause
}

func (s *sim) at(t time.Time, run func(time.Time)) {
	if t.Before(s.w.End()) {
		s.seq++
		heap.Push(&s.q, event{t, s.seq, run})
	}
}

func offset(p rules.LatLng, x, y float64) rules.LatLng {
	return rules.LatLng{
		Lat: p.Lat + y/metersPerLat,
		Lng: p.Lng + x/(metersPerLat*math.Cos(p.Lat*math.Pi/180)),
	}
}

var metersPerLng = metersPerLat * math.Cos(origin.Lat*math.Pi/180)

// dist is a flat-earth distance, accurate at town scale and far cheaper than
// rules.Distance. Bots stand exactly on their target, so it never affects reach.
func dist(a, b rules.LatLng) float64 {
	x, y := (a.Lng-b.Lng)*metersPerLng, (a.Lat-b.Lat)*metersPerLat
	return math.Sqrt(x*x + y*y)
}

func (s *sim) scatter(p rules.LatLng, radius float64) rules.LatLng {
	d, a := radius*math.Sqrt(s.r.Float64()), 2*math.Pi*s.r.Float64()
	return offset(p, d*math.Cos(a), d*math.Sin(a))
}

// hexes returns n axial coordinates spiraling out from the origin.
func hexes(n int) [][2]int {
	out := [][2]int{{0, 0}}
	dirs := [][2]int{{-1, 1}, {-1, 0}, {0, -1}, {1, -1}, {1, 0}, {0, 1}}
	for ring := 1; len(out) < n; ring++ {
		q, r := ring, 0
		for _, d := range dirs {
			for i := 0; i < ring; i++ {
				q, r = q+d[0], r+d[1]
				out = append(out, [2]int{q, r})
			}
		}
	}
	return out[:n]
}

// Run plays one round. The same setup and seed always give the same result.
func Run(setup Setup, seed int64) (Result, error) {
	w, err := rules.New(setup.Rules, time.UTC, start)
	if err != nil {
		return Result{}, err
	}
	s := &sim{w: w, r: rand.New(rand.NewSource(seed)), center: map[rules.ZoneID]rules.LatLng{}}

	for i, h := range hexes(setup.Zones) {
		z := rules.ZoneID(fmt.Sprintf("z%d", i))
		c := offset(origin, zoneSpacing*(float64(h[0])+float64(h[1])/2), zoneSpacing*math.Sqrt(3)/2*float64(h[1]))
		s.zones, s.center[z] = append(s.zones, z), c
		if err := w.AddZone(z, true); err != nil {
			return Result{}, err
		}
		if err := w.AddSite(rules.SiteID(z+"-city"), z, rules.City, c); err != nil {
			return Result{}, err
		}
		for b := 0; b < 6; b++ {
			a := float64(b) * math.Pi / 3
			loc := s.scatter(offset(c, blockRing*math.Cos(a), blockRing*math.Sin(a)), 80)
			if err := w.AddSite(rules.SiteID(fmt.Sprintf("%s-b%d", z, b)), z, rules.Block, loc); err != nil {
				return Result{}, err
			}
		}
	}

	size := map[rules.TeamID]int{}
	players := 0
	for i, n := range setup.Teams {
		team := rules.TeamID(fmt.Sprintf("t%d", i))
		size[team] = n
		if err := w.AddTeam(team); err != nil {
			return Result{}, err
		}
		for j := 0; j < n; j++ {
			a := &agent{id: rules.PlayerID(fmt.Sprintf("%s-p%d", team, j)), team: team}
			if err := w.AddPlayer(start, a.id, team); err != nil {
				return Result{}, err
			}
			players++
			a.home = s.scatter(s.center[s.zones[s.r.Intn(len(s.zones))]], zoneSpacing/2)
			switch x := s.r.Float64(); { // casual, regular, devoted
			case x < 0.5:
				a.perDay, a.minutes = 0.6, 25
			case x < 0.85:
				a.perDay, a.minutes = 1.3, 35
			default:
				a.perDay, a.minutes = 3, 45
			}
			for day := 0; day < 7; day++ {
				s.scheduleDay(a, start.AddDate(0, 0, day))
			}
		}
	}

	for _, z := range s.zones {
		z := z
		var drop func(time.Time)
		drop = func(now time.Time) {
			w.DropCrate(z, s.scatter(s.center[z], zoneSpacing/2))
			s.at(now.Add(setup.Rules.CrateInterval), drop)
		}
		s.at(start, drop)
	}

	var day3 rules.TeamID
	s.at(start.Add(72*time.Hour), func(time.Time) { day3, _ = leader(w.Cities()) })

	for s.q.Len() > 0 {
		e := heap.Pop(&s.q).(event)
		e.run(e.at)
	}
	if s.err != nil {
		return Result{}, s.err
	}

	end := w.End()
	res := Result{CitiesBySize: map[int]float64{}, HadDay3Leader: day3 != ""}
	cities := w.Cities()
	top, held := leader(cities)
	total := 0
	for t, n := range cities {
		total += n
		res.CitiesBySize[size[t]] += float64(n)
	}
	res.CitiesHeld = float64(total) / float64(setup.Zones)
	if total > 0 {
		res.TopShare = float64(held) / float64(total)
	}
	res.Day3LeaderWon = day3 != "" && day3 == top
	res.FirstCity = setup.Rules.RoundLength.Hours()
	if !s.firstCity.IsZero() {
		res.FirstCity = s.firstCity.Sub(start).Hours()
	}
	days := setup.Rules.RoundLength.Hours() / 24
	res.CityFlips = float64(s.cityFlips) / float64(setup.Zones)
	res.BlockFlips = float64(s.blockFlips) / float64(setup.Zones*6) / days
	if s.blockFlips > 0 {
		res.LateFlips = float64(s.lateBlk) / float64(s.blockFlips)
	}
	if s.sessions > 0 {
		res.IdleSessions = float64(s.idle) / float64(s.sessions)
		res.Actions = float64(s.actions) / float64(s.sessions)
	}
	res.KmPerDay = s.meters / 1000 / float64(players) / days
	troops, owned := 0, 0
	for _, site := range w.Sites(end) {
		if site.Kind == rules.Block && site.Owner != "" {
			troops += site.Troops
			owned++
		}
	}
	if owned > 0 {
		res.MeanGarrison = float64(troops) / float64(owned)
	}
	return res, nil
}

// leader returns the team with strictly the most cities, or "" on a tie.
func leader(cities map[rules.TeamID]int) (rules.TeamID, int) {
	var best rules.TeamID
	most, tied := 0, false
	for t, n := range cities {
		if n > most {
			best, most, tied = t, n, false
		} else if n == most {
			tied = true
		}
	}
	if tied {
		return "", most
	}
	return best, most
}

// scheduleDay books a player's sessions, weighted toward the late afternoon.
// All rule sets see the same daytime schedule, so they stay comparable.
func (s *sim) scheduleDay(a *agent, day time.Time) {
	n := int(a.perDay)
	if s.r.Float64() < a.perDay-float64(n) {
		n++
	}
	for i := 0; i < n; i++ {
		// Split the day so one player's sessions cannot overlap.
		slot := 13.0 / float64(n)
		x := (s.r.Float64() + s.r.Float64()) / 2
		if n == 1 {
			x = math.Max(x, s.r.Float64())
		}
		from := day.Add(time.Duration((7.5 + slot*(float64(i)+x*0.7)) * float64(time.Hour)))
		length := time.Duration(a.minutes * (0.6 + 0.8*s.r.Float64()) * float64(time.Minute))
		s.at(from, func(now time.Time) {
			a.pos, a.sessionEnd, a.acted = a.home, now.Add(length), 0
			s.sessions++
			s.next(a, now)
		})
	}
}

// next picks a goal and walks to it, or ends the session.
func (s *sim) next(a *agent, now time.Time) {
	g := s.choose(a, now)
	if g.kind == none {
		if a.acted == 0 {
			s.idle++
		}
		s.meters += dist(a.pos, a.home)
		return
	}
	d := dist(a.pos, g.loc)
	s.meters += d
	a.goal = g
	s.at(now.Add(walk(d)+20*time.Second), func(now time.Time) {
		a.pos = g.loc
		s.act(a, now)
		s.next(a, now)
	})
}

func walk(meters float64) time.Duration {
	return time.Duration(meters / walkSpeed * float64(time.Second))
}

// choose scores everything in range by value per minute of walking.
func (s *sim) choose(a *agent, now time.Time) goal {
	var best goal
	carrying, room := s.w.Carrying(a.id, now), s.w.CarryRoom(a.id, now)
	budget := a.sessionEnd.Sub(now).Seconds() * walkSpeed // meters left, including the walk home
	inRange := func(loc rules.LatLng) bool { return dist(a.pos, loc)+dist(loc, a.home) <= budget }
	consider := func(g goal, value float64) {
		if !inRange(g.loc) {
			return
		}
		d := dist(a.pos, g.loc)
		g.score = value / (walk(d).Minutes() + 1) * (0.7 + 0.6*s.r.Float64())
		if g.score > best.score {
			best = g
		}
	}
	for _, z := range s.zones {
		for _, c := range s.w.Crates(z) {
			if room > 0 && inRange(c.Loc) && !c.ClaimedBy(a.id) {
				consider(goal{kind: crate, zone: z, crate: c.ID, loc: c.Loc}, float64(min(room, s.w.Config().CrateTroops)))
			}
		}
	}
	for _, t := range s.w.Sites(now) {
		g := goal{site: t.ID, zone: t.Zone, loc: t.Loc}
		switch {
		case t.Owner != a.team:
			// Leave a margin for production while walking there.
			if carrying >= t.Troops+t.Troops/10+1 {
				g.kind = attack
				value := 100.
				if t.Kind == rules.City {
					value = 1000
				}
				consider(g, value)
			}
		case t.Kind == rules.Block:
			if n := min(surplus(t), room); n >= 10 {
				g.kind = collect
				consider(g, 0.7*float64(n))
			}
		default:
			if carrying >= 20 {
				g.kind = reinforce
				consider(g, 0.25*float64(carrying))
			}
		}
	}
	return best
}

// surplus is what a player takes from a block, leaving a token guard.
func surplus(t rules.Site) int { return t.Troops - max(10, t.Troops/5) }

func (s *sim) act(a *agent, now time.Time) {
	g := a.goal
	var e rules.Event
	var err error
	carrying := s.w.Carrying(a.id, now)
	site, _ := s.w.Site(g.site, now)
	switch g.kind {
	case crate:
		e, err = s.w.ClaimCrate(now, a.id, a.pos, g.zone, g.crate)
	case collect:
		e, err = s.w.Collect(now, a.id, a.pos, g.site, min(surplus(site), s.w.CarryRoom(a.id, now)))
	case reinforce:
		e, err = s.w.Deposit(now, a.id, a.pos, g.site, carrying)
	case attack:
		if site.Owner == a.team || carrying < site.Troops {
			return // a teammate got here first, or it was reinforced
		}
		// Commit enough to win, then half of what is left as a garrison.
		n := max(1, site.Troops+(carrying-site.Troops)/2)
		if site.Kind == rules.City {
			n = max(1, carrying)
		}
		e, err = s.w.Attack(now, a.id, a.pos, g.site, n)
	}
	switch {
	case err == nil:
	case errors.Is(err, rules.ErrUnknown), errors.Is(err, rules.ErrNotOwner), errors.Is(err, rules.ErrAmount):
		return // someone else changed the map during the walk
	default:
		if s.err == nil {
			s.err = fmt.Errorf("sim: %s at %s: %w", a.id, now, err)
		}
		return
	}
	a.acted++
	s.actions++
	if e.Kind != rules.Captured {
		return
	}
	if site.Kind == rules.City {
		if s.firstCity.IsZero() {
			s.firstCity = now
		}
		if e.PrevOwner != "" {
			s.cityFlips++
		}
	} else if e.PrevOwner != "" {
		s.blockFlips++
		if s.w.End().Sub(now) < 48*time.Hour {
			s.lateBlk++
		}
	}
}
