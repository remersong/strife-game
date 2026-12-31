package game_test

import (
	"context"
	"errors"
	"fmt"
	"math/rand"
	"strconv"
	"sync"
	"testing"
	"time"

	"github.com/jackc/pgx/v5"

	"strife/server/internal/game"
	"strife/server/internal/rules"
	"strife/server/internal/testdb"
)

var (
	ctx  = context.Background()
	t0   = time.Date(2027, 1, 4, 0, 0, 0, 0, time.UTC)
	here = rules.LatLng{Lat: 42.3626, Lng: -71.3614}
	away = rules.LatLng{Lat: 42.3650, Lng: -71.3614} // about 270 m
)

func ok(t *testing.T, err error) {
	t.Helper()
	if err != nil {
		t.Fatal(err)
	}
}

func fails(t *testing.T, err, want error) {
	t.Helper()
	if !errors.Is(err, want) {
		t.Fatalf("got %v, want %v", err, want)
	}
}

type fixture struct {
	*game.Game
	t       *testing.T
	url     string
	area    int64
	city    int64
	block   int64
	players []string // two red, then two blue
	teams   []string // team of each player
	mu      sync.Mutex
	now     time.Time
}

func (f *fixture) clock() time.Time { f.mu.Lock(); defer f.mu.Unlock(); return f.now }
func (f *fixture) set(t time.Time)  { f.mu.Lock(); defer f.mu.Unlock(); f.now = t }

func setup(t *testing.T, edit func(*rules.Config)) *fixture {
	t.Helper()
	t.Parallel()
	f := &fixture{t: t, url: testdb.New(t), now: t0}
	g, err := game.Open(ctx, f.url)
	ok(t, err)
	t.Cleanup(g.Close)
	f.Game = g
	g.SetClock(f.clock)
	g.Rules.OpenHour, g.Rules.CloseHour = 0, 0
	if edit != nil {
		edit(&g.Rules)
	}
	f.area, err = g.NewArea(ctx, "Test", "UTC", here, 2000, t0)
	ok(t, err)
	_, err = g.AddZone(ctx, f.area, square(here, .01))
	ok(t, err)
	f.city, err = g.AddSite(ctx, f.area, rules.City, "City", here)
	ok(t, err)
	f.block, err = g.AddSite(ctx, f.area, rules.Block, "Block", here)
	ok(t, err)
	ok(t, g.SetAreaOpen(ctx, f.area, true))
	for _, team := range []string{"red", "blue"} {
		a := f.login(team + "1")
		id, err := g.CreateTeam(ctx, a.ID, team)
		ok(t, err)
		b := f.login(team + "2")
		_, err = g.JoinTeam(ctx, b.ID, f.login(team+"1").JoinCode)
		ok(t, err)
		f.players = append(f.players, a.ID, b.ID)
		f.teams = append(f.teams, id, id)
	}
	return f
}

// square is a zone reaching so many degrees from its center.
func square(c rules.LatLng, r float64) []rules.LatLng {
	return []rules.LatLng{{Lat: c.Lat - r, Lng: c.Lng - r}, {Lat: c.Lat - r, Lng: c.Lng + r}, {Lat: c.Lat + r, Lng: c.Lng + r}, {Lat: c.Lat + r, Lng: c.Lng - r}}
}

func TestZones(t *testing.T) {
	f := setup(t, nil)
	next := rules.LatLng{Lat: here.Lat, Lng: here.Lng + .02} // shares a side with the first
	_, err := f.AddSite(ctx, f.area, rules.City, "Nowhere", next)
	if err == nil {
		t.Fatal("a site outside every zone was accepted")
	}
	zone, err := f.AddZone(ctx, f.area, square(next, .01))
	ok(t, err)
	id, err := f.AddSite(ctx, f.area, rules.City, "East", next)
	ok(t, err)
	if s := f.site(f.view(0, here), id); s.Zone != zone {
		t.Fatalf("site is in zone %d, want %d", s.Zone, zone)
	}
	if _, err := f.AddSite(ctx, f.area, rules.City, "Second city", next); err == nil {
		t.Fatal("a zone got two cities")
	}
	if _, err := f.AddZone(ctx, f.area, square(here, .004)); err == nil {
		t.Fatal("an overlapping zone was accepted")
	}
	corners := square(rules.LatLng{Lat: 10, Lng: 10}, .01)
	corners[0], corners[1] = corners[1], corners[0]
	if _, err := f.AddZone(ctx, f.area, corners); err == nil {
		t.Fatal("a zone that crosses itself was accepted")
	}
}

func TestTeamColorsDiffer(t *testing.T) {
	f := setup(t, nil)
	if a, b := f.login("red1").Color, f.login("blue1").Color; a == b {
		t.Fatalf("both teams have color %d", a)
	}
}

func (f *fixture) login(handle string) game.Account {
	f.t.Helper()
	token, err := f.DevLogin(ctx, handle)
	ok(f.t, err)
	a, err := f.Authenticate(ctx, token)
	ok(f.t, err)
	return a
}

var (
	requestMu sync.Mutex
	requests  int
)

func request() string {
	requestMu.Lock()
	defer requestMu.Unlock()
	requests++
	return fmt.Sprintf("00000000-0000-4000-8000-%012d", requests)
}

func (f *fixture) act(player int, kind game.ActionKind, site int64, n int) (game.Result, error) {
	return f.Act(ctx, f.players[player], game.Action{RequestID: request(), Kind: kind,
		Lat: here.Lat, Lng: here.Lng, Site: site, Troops: n})
}

// give hands a player troops directly in the database.
func (f *fixture) give(player, n int) {
	f.t.Helper()
	f.exec(`INSERT INTO carries SELECT id, $1, $2 FROM rounds
		ON CONFLICT (round_id, account_id) DO UPDATE SET batches = excluded.batches`,
		f.players[player], []rules.Carried{{Troops: n, Expires: f.clock().Add(96 * time.Hour)}})
}

func (f *fixture) exec(sql string, args ...any) {
	f.t.Helper()
	c, err := pgx.Connect(ctx, f.url)
	ok(f.t, err)
	defer c.Close(ctx)
	_, err = c.Exec(ctx, sql, args...)
	ok(f.t, err)
}

func (f *fixture) view(player int, pos rules.LatLng) game.AreaView {
	f.t.Helper()
	v, err := f.Map(ctx, f.players[player], pos, here)
	ok(f.t, err)
	if len(v) != 1 {
		f.t.Fatalf("got %d areas", len(v))
	}
	return v[0]
}

func (f *fixture) site(v game.AreaView, id int64) game.SiteView {
	f.t.Helper()
	for _, s := range v.Sites {
		if s.ID == id {
			return s
		}
	}
	f.t.Fatalf("site %d missing", id)
	return game.SiteView{}
}

// The same random play must give the same outcome in memory and in Postgres.
func TestServerMatchesEngine(t *testing.T) {
	f := setup(t, nil)
	w, err := rules.New(f.Rules, time.UTC, t0)
	ok(t, err)
	ok(t, w.AddZone("z", true))
	sites := []int64{f.city, f.block}
	name := func(id int64) rules.SiteID { return rules.SiteID(strconv.FormatInt(id, 10)) }
	ok(t, w.AddSite(name(f.city), "z", rules.City, here))
	ok(t, w.AddSite(name(f.block), "z", rules.Block, here))
	for i, p := range f.players {
		if i%2 == 0 {
			ok(t, w.AddTeam(rules.TeamID(f.teams[i])))
		}
		ok(t, w.ImportPlayer(t0, rules.PlayerID(p), rules.TeamID(f.teams[i]),
			[]rules.Carried{{Troops: 3000, Expires: t0.Add(96 * time.Hour)}}))
		f.give(i, 3000)
	}
	r := rand.New(rand.NewSource(3))
	now, accepted := t0, 0
	for i := 0; i < 900; i++ {
		if now.After(w.End().Add(-time.Hour)) {
			break
		}
		now = now.Add(time.Duration(r.Int63n(int64(20 * time.Minute)))).Truncate(time.Microsecond)
		f.set(now)
		p, site, n := r.Intn(4), sites[r.Intn(2)], 1+r.Intn(150)
		pid := rules.PlayerID(f.players[p])
		var want rules.Event
		var wantErr error
		kind := []game.ActionKind{game.Collect, game.Deposit, game.Attack}[r.Intn(3)]
		switch kind {
		case game.Collect:
			want, wantErr = w.Collect(now, pid, here, name(site), n)
		case game.Deposit:
			want, wantErr = w.Deposit(now, pid, here, name(site), n)
		case game.Attack:
			want, wantErr = w.Attack(now, pid, here, name(site), n)
		}
		got, err := f.act(p, kind, site, n)
		if !errors.Is(err, wantErr) {
			t.Fatalf("step %d %s: got error %v, want %v", i, kind, err, wantErr)
		}
		if err != nil {
			continue
		}
		accepted++
		if got.Event != want.Kind || got.Garrison != want.Garrison || got.Carrying != w.Carrying(pid, now) {
			t.Fatalf("step %d: got %+v, want %+v carrying %d", i, got, want, w.Carrying(pid, now))
		}
	}
	if accepted < 200 {
		t.Fatalf("only %d actions accepted", accepted)
	}
	_, scores, err := f.Scores(ctx, f.area, 1)
	ok(t, err)
	want := w.Scores(now)
	if len(scores) != len(want) || len(want) == 0 {
		t.Fatalf("got %d scores, want %d", len(scores), len(want))
	}
	for _, s := range scores {
		if d := s.Points - want[rules.TeamID(s.Team)]; d > 0.01 || d < -0.01 {
			t.Fatalf("%s: got %v points, want %v", s.Name, s.Points, want[rules.TeamID(s.Team)])
		}
	}
}

// Many players hitting one block at once must not create or lose troops.
func TestSimultaneousActions(t *testing.T) {
	f := setup(t, func(c *rules.Config) { c.BlockPerHour, c.CityPerHour = 0, 0 })
	for i := range f.players {
		f.give(i, 1000)
	}
	var mu sync.Mutex
	spent, captures := 0, 0
	var wg sync.WaitGroup
	for i := 0; i < 80; i++ {
		wg.Add(1)
		go func() {
			defer wg.Done()
			kind := []game.ActionKind{game.Attack, game.Attack, game.Deposit, game.Collect}[i/4%4]
			res, err := f.act(i%4, kind, f.block, 30)
			mu.Lock()
			defer mu.Unlock()
			switch {
			case err == nil:
				if res.Event == rules.Captured {
					captures++
					spent += 2 * (30 - res.Garrison)
				} else if res.Event == rules.Repelled {
					spent += 60
				}
			case errors.Is(err, rules.ErrOwnSite), errors.Is(err, rules.ErrNotOwner), errors.Is(err, rules.ErrAmount):
			default:
				t.Error(err)
			}
		}()
	}
	wg.Wait()
	total := 0
	for i := range f.players {
		total += f.view(i, here).Carrying
	}
	total += *f.site(f.view(0, here), f.block).Troops
	if want := 4000 + 50 - spent; total != want {
		t.Fatalf("%d troops left, want %d", total, want)
	}
	if captures == 0 {
		t.Fatal("nobody captured the block")
	}
}

func TestRetryActsOnce(t *testing.T) {
	f := setup(t, nil)
	f.give(0, 100)
	a := game.Action{RequestID: request(), Kind: game.Attack, Lat: here.Lat, Lng: here.Lng, Site: f.block, Troops: 80}
	var wg sync.WaitGroup
	results := make([]game.Result, 10)
	for i := range results {
		wg.Add(1)
		go func() {
			defer wg.Done()
			var err error
			if results[i], err = f.Act(ctx, f.players[0], a); err != nil {
				t.Error(err)
			}
		}()
	}
	wg.Wait()
	for _, r := range results {
		if r.Event != rules.Captured || r.Garrison != 30 || r.Carrying != 20 {
			t.Fatalf("got %+v", r)
		}
	}
	if v := f.view(0, here); v.Carrying != 20 {
		t.Fatalf("carrying %d, want 20", v.Carrying)
	}
}

func TestCrates(t *testing.T) {
	f := setup(t, func(c *rules.Config) { c.CrateClaims = 2; c.CrateMax = 3 })
	if n := len(f.view(0, here).Crates); n != 1 {
		t.Fatalf("%d crates at the start, want 1", n)
	}
	f.set(t0.Add(30 * time.Hour))
	var wg sync.WaitGroup
	for i := range f.players { // simultaneous views must not drop extra crates
		wg.Add(1)
		go func() { defer wg.Done(); f.view(i, here) }()
	}
	wg.Wait()
	v := f.view(0, here)
	if len(v.Crates) != 3 {
		t.Fatalf("%d crates, want 3", len(v.Crates))
	}
	claim := func(p int) error {
		_, err := f.Act(ctx, f.players[p], game.Action{RequestID: request(), Kind: game.Claim,
			Lat: here.Lat, Lng: here.Lng, Crate: v.Crates[0].ID})
		return err
	}
	ok(t, claim(0))
	fails(t, claim(0), rules.ErrCrateDone)
	ok(t, claim(1))
	fails(t, claim(2), rules.ErrCrateDone)
	v = f.view(0, here)
	if len(v.Crates) != 2 || v.Carrying != f.Rules.CrateTroops {
		t.Fatalf("%d crates left, carrying %d", len(v.Crates), v.Carrying)
	}
}

func TestDistantTroopsAreHidden(t *testing.T) {
	f := setup(t, nil)
	f.give(0, 80)
	_, err := f.act(0, game.Attack, f.block, 80)
	ok(t, err)
	if s := f.site(f.view(1, away), f.block); s.Troops == nil || *s.Troops != 30 {
		t.Fatalf("teammate cannot see the garrison: %+v", s)
	}
	if s := f.site(f.view(2, away), f.block); s.Troops != nil || s.Owner != f.teams[0] {
		t.Fatalf("rival sees too much or too little: %+v", s)
	}
	f.set(t0.Add(5 * time.Minute)) // time to walk over
	if s := f.site(f.view(2, here), f.block); s.Troops == nil {
		t.Fatal("rival standing at the block cannot scout it")
	}
}

func TestTransfer(t *testing.T) {
	f := setup(t, nil)
	f.give(0, 50)
	give := func(to int) error {
		_, err := f.Act(ctx, f.players[0], game.Action{RequestID: request(), Kind: game.Transfer,
			Lat: here.Lat, Lng: here.Lng, To: f.players[to], Troops: 20})
		return err
	}
	fails(t, give(1), game.ErrAbsent)
	f.view(1, away)
	fails(t, give(1), rules.ErrTooFar)
	f.set(t0.Add(time.Minute))
	f.view(1, here)
	ok(t, give(1))
	f.view(2, here)
	fails(t, give(2), rules.ErrTeammate)
	fails(t, give(0), rules.ErrTeammate)
	if a, b := f.view(0, here).Carrying, f.view(1, here).Carrying; a != 30 || b != 20 {
		t.Fatalf("carrying %d and %d, want 30 and 20", a, b)
	}
}

func TestPlayIsRefused(t *testing.T) {
	f := setup(t, nil)
	f.give(0, 100)
	ok(t, f.SetAreaOpen(ctx, f.area, false))
	_, err := f.act(0, game.Attack, f.block, 80)
	fails(t, err, rules.ErrZoneClosed)
	if v := f.view(0, here); v.Open || len(v.Sites) != 2 {
		t.Fatal("a closed area should stay visible")
	}
	ok(t, f.SetAreaOpen(ctx, f.area, true))
	f.set(t0.Add(time.Minute))
	_, err = f.Map(ctx, f.players[0], rules.LatLng{Lat: 48.85, Lng: 2.35}, here)
	fails(t, err, game.ErrTooFast)
	_, err = f.act(0, game.Attack, 999999, 1)
	fails(t, err, rules.ErrUnknown)
	loner := f.login("loner")
	_, err = f.Act(ctx, loner.ID, game.Action{RequestID: request(), Kind: game.Attack, Lat: here.Lat, Lng: here.Lng, Site: f.block, Troops: 1})
	fails(t, err, game.ErrNoTeam)
	if v := f.view(0, here); v.Carrying != 100 {
		t.Fatal("refused actions cost troops")
	}
}

func TestNextRoundStartsClean(t *testing.T) {
	f := setup(t, nil)
	f.give(0, 600)
	_, err := f.act(0, game.Attack, f.city, 600)
	ok(t, err)
	f.set(t0.Add(22 * 24 * time.Hour)) // nobody plays for two whole rounds
	var wg sync.WaitGroup
	for i := range f.players {
		wg.Add(1)
		go func() {
			defer wg.Done()
			if v := f.view(i, here); v.Round != 4 || v.Carrying != 0 || f.site(v, f.city).Owner != "" {
				t.Errorf("round %d, carrying %d", v.Round, v.Carrying)
			}
		}()
	}
	wg.Wait()
	_, scores, err := f.Scores(ctx, f.area, 1)
	ok(t, err)
	// Six days, a final day worth triple, and the bonus.
	if len(scores) != 1 || scores[0].Points != 24*6+24*3+10 || scores[0].Name != "red" {
		t.Fatalf("first round scores: %+v", scores)
	}
}

func TestTeamsCannotOverfill(t *testing.T) {
	f := setup(t, func(c *rules.Config) { c.TeamMax = 4 })
	code := f.login("red1").JoinCode
	var ids []string
	for i := 0; i < 8; i++ {
		ids = append(ids, f.login(fmt.Sprintf("extra%d", i)).ID)
	}
	var wg sync.WaitGroup
	var mu sync.Mutex
	joined := 0
	for _, id := range ids {
		wg.Add(1)
		go func() {
			defer wg.Done()
			_, err := f.JoinTeam(ctx, id, code)
			mu.Lock()
			defer mu.Unlock()
			if err == nil {
				joined++
			} else if !errors.Is(err, rules.ErrTeamFull) {
				t.Error(err)
			}
		}()
	}
	wg.Wait()
	if joined != 2 {
		t.Fatalf("%d joined, want 2", joined)
	}
	_, err := f.CreateTeam(ctx, f.login("loner").ID, "RED")
	fails(t, err, game.ErrNameTaken)
}
