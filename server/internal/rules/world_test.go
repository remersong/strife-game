package rules

import (
	"errors"
	"math"
	"math/rand"
	"testing"
	"time"
)

var (
	t0   = time.Date(2027, 1, 4, 12, 0, 0, 0, time.UTC)
	here = LatLng{42.3626, -71.3614}
	far  = LatLng{42.3726, -71.3614}
)

func world(t *testing.T, edit func(*Config)) *World {
	t.Helper()
	cfg := Default()
	cfg.OpenHour, cfg.CloseHour = 0, 0
	// Fixed numbers, so that tuning Default does not break these tests.
	cfg.NeutralBlock, cfg.NeutralCity = 50, 500
	cfg.BlockPerHour, cfg.BlockCap = 10, 200
	cfg.CrateTroops, cfg.FinalDayX = 10, 1
	if edit != nil {
		edit(&cfg)
	}
	w, err := New(cfg, time.UTC, t0)
	ok(t, err)
	ok(t, w.AddZone("z", true))
	ok(t, w.AddSite("b", "z", Block, here))
	ok(t, w.AddSite("c", "z", City, here))
	for _, team := range []TeamID{"red", "blue"} {
		ok(t, w.AddTeam(team))
		ok(t, w.AddPlayer(t0, PlayerID(team+"1"), team))
		ok(t, w.AddPlayer(t0, PlayerID(team+"2"), team))
	}
	return w
}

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

func eq(t *testing.T, what string, got, want int) {
	t.Helper()
	if got != want {
		t.Fatalf("%s: got %d, want %d", what, got, want)
	}
}

func give(w *World, p PlayerID, n int, now time.Time) {
	w.players[p].add(batch{n, now.Add(w.cfg.CarryLife)})
}

func garrison(w *World, s SiteID, now time.Time) int {
	site, _ := w.Site(s, now)
	return site.Troops
}

func TestCombat(t *testing.T) {
	w := world(t, nil)
	give(w, "red1", 80, t0)
	e, err := w.Attack(t0, "red1", here, "b", 30)
	ok(t, err)
	if e.Kind != Repelled || e.Garrison != 20 {
		t.Fatalf("partial attack: %+v", e)
	}
	e, err = w.Attack(t0, "red1", here, "b", 20) // exact match captures
	ok(t, err)
	if e.Kind != Captured || e.Garrison != 0 || e.PrevOwner != "" {
		t.Fatalf("exact attack: %+v", e)
	}
	_, err = w.Attack(t0, "red1", here, "b", 5)
	fails(t, err, ErrOwnSite)
	give(w, "blue1", 80, t0)
	_, err = w.Attack(t0, "blue1", here, "b", 0) // an empty block still needs a troop
	fails(t, err, ErrAmount)
	_, err = w.Deposit(t0, "red1", here, "b", 30)
	ok(t, err)
	e, err = w.Attack(t0, "blue1", here, "b", 80)
	ok(t, err)
	if e.Kind != Captured || e.Garrison != 50 || e.PrevOwner != "red" {
		t.Fatalf("subtraction: %+v", e)
	}
}

func TestCaptorInherits(t *testing.T) {
	w := world(t, func(c *Config) { c.CaptorInherits = true })
	give(w, "red1", 90, t0)
	_, err := w.Attack(t0, "red1", here, "b", 90)
	ok(t, err)
	eq(t, "garrison", garrison(w, "b", t0), 50)
}

func TestProduction(t *testing.T) {
	w := world(t, nil)
	eq(t, "unclaimed never grows", garrison(w, "b", t0.Add(48*time.Hour)), 50)
	give(w, "red1", 50, t0)
	_, err := w.Attack(t0, "red1", here, "b", 50)
	ok(t, err)
	eq(t, "before first troop", garrison(w, "b", t0.Add(6*time.Minute-1)), 0)
	eq(t, "one hour", garrison(w, "b", t0.Add(time.Hour)), 10)
	eq(t, "cap", garrison(w, "b", t0.Add(90*time.Hour)), 200)

	// Time spent at the cap must not be banked.
	now := t0.Add(90 * time.Hour)
	_, err = w.Collect(now, "red1", here, "b", 200)
	ok(t, err)
	eq(t, "after emptying", garrison(w, "b", now.Add(time.Hour)), 10)

	// Deposits may exceed the cap, which pauses production.
	give(w, "red1", 300, now)
	_, err = w.Deposit(now, "red1", here, "b", 300)
	ok(t, err)
	eq(t, "over cap", garrison(w, "b", now.Add(10*time.Hour)), 300)
}

func TestFrequentVisitsDoNotChangeProduction(t *testing.T) {
	w := world(t, nil)
	give(w, "red1", 1050, t0)
	_, err := w.Attack(t0, "red1", here, "b", 50)
	ok(t, err)
	now, deposited := t0, 0
	for i := 0; i < 100; i++ {
		now = now.Add(97 * time.Second)
		_, err := w.Deposit(now, "red1", here, "b", 1)
		ok(t, err)
		deposited++
	}
	eq(t, "garrison", garrison(w, "b", now)-deposited, int(now.Sub(t0)/(6*time.Minute)))
}

func TestPerPlayerProductionAndJoining(t *testing.T) {
	w := world(t, func(c *Config) { c.PerPlayer = true; c.BlockCap = 0 })
	give(w, "red1", 50, t0)
	_, err := w.Attack(t0, "red1", here, "b", 50)
	ok(t, err)
	ok(t, w.AddPlayer(t0.Add(time.Hour), "red3", "red"))
	eq(t, "no retroactive production", garrison(w, "b", t0.Add(2*time.Hour)), 20+30)
}

func TestCarriedTroopsExpire(t *testing.T) {
	w := world(t, nil)
	give(w, "red1", 10, t0)
	give(w, "red1", 5, t0.Add(time.Hour))
	life := w.cfg.CarryLife
	eq(t, "before", w.Carrying("red1", t0.Add(life-1)), 15)
	eq(t, "after first batch", w.Carrying("red1", t0.Add(life)), 5)

	// Passing troops to a teammate must not refresh them.
	_, err := w.Transfer(t0.Add(2*time.Hour), "red1", here, "red2", here, 10)
	ok(t, err)
	eq(t, "transferred", w.Carrying("red2", t0.Add(life)), 0)
	eq(t, "kept", w.Carrying("red1", t0.Add(life)), 5)
}

func TestCarryCap(t *testing.T) {
	w := world(t, func(c *Config) { c.CarryCap = 15 })
	id, dropped := w.DropCrate("z", here)
	if !dropped {
		t.Fatal("crate not dropped")
	}
	give(w, "red1", 8, t0)
	e, err := w.ClaimCrate(t0, "red1", here, "z", id)
	ok(t, err)
	eq(t, "partial crate", e.Troops, 7)
	give(w, "red2", 5, t0)
	_, err = w.Transfer(t0, "red2", here, "red1", here, 1)
	fails(t, err, ErrCarryFull)
}

func TestCrates(t *testing.T) {
	w := world(t, func(c *Config) { c.CrateClaims = 2; c.CrateMax = 1 })
	id, _ := w.DropCrate("z", here)
	if _, dropped := w.DropCrate("z", here); dropped {
		t.Fatal("zone limit ignored")
	}
	_, err := w.ClaimCrate(t0, "red1", far, "z", id)
	fails(t, err, ErrTooFar)
	_, err = w.ClaimCrate(t0, "red1", here, "z", id)
	ok(t, err)
	_, err = w.ClaimCrate(t0, "red1", here, "z", id)
	fails(t, err, ErrCrateDone)
	_, err = w.ClaimCrate(t0, "blue1", here, "z", id)
	ok(t, err)
	_, err = w.ClaimCrate(t0, "blue2", here, "z", id)
	fails(t, err, ErrUnknown)
	eq(t, "crate removed", len(w.Crates("z")), 0)
}

func TestActionsAreRefused(t *testing.T) {
	w := world(t, func(c *Config) { c.OpenHour, c.CloseHour = 7, 22 })
	give(w, "red1", 100, t0)
	try := func(now time.Time, pos LatLng) error {
		_, err := w.Attack(now, "red1", pos, "b", 1)
		return err
	}
	fails(t, try(t0.Add(-1), here), ErrNotRunning)
	fails(t, try(w.End(), here), ErrNotRunning)
	fails(t, try(t0.Add(10*time.Hour), here), ErrClosed) // 22:00
	fails(t, try(t0, far), ErrTooFar)
	fails(t, try(t0, LatLng{math.NaN(), 0}), ErrTooFar)
	ok(t, w.SetZoneOpen("z", false))
	fails(t, try(t0, here), ErrZoneClosed)
	ok(t, w.SetZoneOpen("z", true))
	_, err := w.Attack(t0, "red1", here, "b", 101)
	fails(t, err, ErrAmount)
	_, err = w.Collect(t0, "red1", here, "b", 1)
	fails(t, err, ErrNotOwner)
	_, err = w.Transfer(t0, "red1", here, "blue1", here, 1)
	fails(t, err, ErrTeammate)
	eq(t, "refused actions cost nothing", w.Carrying("red1", t0), 100)
}

func TestNextRound(t *testing.T) {
	w := world(t, nil)
	give(w, "red1", 700, t0)
	_, err := w.Attack(t0, "red1", here, "c", 600)
	ok(t, err)
	eq(t, "cities", w.Cities()["red"], 1)
	if w.NextRound(t0) == nil {
		t.Fatal("round restarted early")
	}
	ok(t, w.NextRound(w.End()))
	eq(t, "cities after reset", len(w.Cities()), 0)
	eq(t, "city guard", garrison(w, "c", w.Start()), 500)
	eq(t, "carried", w.Carrying("red1", w.Start()), 0)
}

// Random play must never create or destroy troops outside the rules.
func TestTroopsAreConserved(t *testing.T) {
	r := rand.New(rand.NewSource(1))
	w := world(t, func(c *Config) { c.BlockPerHour, c.CityPerHour = 0, 0; c.CarryLife = 1000 * time.Hour })
	ids := []PlayerID{"red1", "red2", "blue1", "blue2"}
	for _, p := range ids {
		give(w, p, 2000, t0)
	}
	total := func() int {
		n := garrison(w, "b", t0) + garrison(w, "c", t0)
		for _, p := range ids {
			n += w.Carrying(p, t0)
		}
		return n
	}
	want, accepted := total(), 0
	for i := 0; i < 20000; i++ {
		p, s, n := ids[r.Intn(4)], []SiteID{"b", "c"}[r.Intn(2)], r.Intn(200)-5
		before := garrison(w, s, t0)
		var err error
		switch r.Intn(4) {
		case 0:
			var e Event
			e, err = w.Attack(t0, p, here, s, n)
			if err == nil {
				want -= 2 * min(n, before) // both sides lose equally
			}
			_ = e
		case 1:
			_, err = w.Collect(t0, p, here, s, n)
		case 2:
			_, err = w.Deposit(t0, p, here, s, n)
		case 3:
			_, err = w.Transfer(t0, p, here, ids[r.Intn(4)], here, n)
		}
		if err == nil {
			accepted++
		}
		if got := total(); got != want {
			t.Fatalf("step %d: %d troops, want %d", i, got, want)
		}
	}
	if accepted < 100 {
		t.Fatalf("only %d actions accepted; test is not exercising the rules", accepted)
	}
}

func TestScoresCountOpenHoursOnly(t *testing.T) {
	w := world(t, func(c *Config) {
		c.OpenHour, c.CloseHour, c.HoldPoints, c.EndPoints = 7, 22, 1, 10
	})
	give(w, "red1", 600, t0)
	give(w, "blue1", 3000, t0)
	_, err := w.Attack(t0, "red1", here, "c", 600) // Monday noon
	ok(t, err)
	score := func(team TeamID, now time.Time, want float64) {
		t.Helper()
		if got := w.Scores(now)[team]; math.Abs(got-want) > 1e-9 {
			t.Fatalf("%s at %s: got %v, want %v", team, now, got, want)
		}
	}
	score("red", t0.Add(4*time.Hour), 4)
	score("red", t0.Add(10*time.Hour), 10) // 22:00
	score("red", t0.Add(19*time.Hour), 10) // 07:00, nothing overnight
	flip := t0.Add(21 * time.Hour)         // Tuesday 09:00
	_, err = w.Attack(flip, "blue1", here, "c", 3000)
	ok(t, err)
	score("red", w.End(), 12) // no longer growing, no bonus
	score("blue", flip.Add(time.Hour), 1)
	// Tuesday 13h, five full days of 15h, Monday 07:00 to noon.
	score("blue", w.End().Add(-1*time.Nanosecond), 13+75+5)
	score("blue", w.End(), 13+75+5+10)
	score("blue", w.End().Add(100*time.Hour), 13+75+5+10)
	ok(t, w.NextRound(w.End()))
	eq(t, "scores after reset", len(w.Scores(w.Start())), 0)
}

func TestOpenTimeAcrossDaylightSaving(t *testing.T) {
	ny, err := time.LoadLocation("America/New_York")
	ok(t, err)
	cfg := Default()
	cfg.OpenHour, cfg.CloseHour = 7, 22
	w, err := New(cfg, ny, t0)
	ok(t, err)
	from := time.Date(2027, 3, 13, 12, 0, 0, 0, ny) // clocks change on the 14th
	if got := w.openTime(from, from.AddDate(0, 0, 2)); got != 30*time.Hour {
		t.Fatalf("got %s, want 30h", got)
	}
}

func TestViewHidesDistantGarrisons(t *testing.T) {
	w := world(t, func(c *Config) { c.ScoutMeters = 150 })
	give(w, "red1", 80, t0)
	_, err := w.Attack(t0, "red1", here, "b", 80)
	ok(t, err)
	check := func(p PlayerID, pos LatLng, known bool, troops int) {
		t.Helper()
		views, err := w.View(t0, p, pos)
		ok(t, err)
		if v := views[0]; v.Owner != "red" || v.Known != known || v.Troops != troops {
			t.Fatalf("%s sees %+v", p, v)
		}
	}
	check("red2", far, true, 30)
	check("blue1", here, true, 30)
	check("blue1", far, false, 0)
	check("blue1", LatLng{math.NaN(), 0}, false, 0)
	_, err = w.View(t0, "nobody", here)
	fails(t, err, ErrUnknown)
}

func TestFinalDayCountsMore(t *testing.T) {
	w := world(t, func(c *Config) { c.HoldPoints, c.EndPoints, c.FinalDayX = 1, 0, 3 })
	final := w.End().Add(-24 * time.Hour)
	take := final.Add(-2 * time.Hour)
	give(w, "red1", 600, take)
	_, err := w.Attack(take, "red1", here, "c", 600)
	ok(t, err)
	eq(t, "before the final day", int(w.Scores(final)["red"]), 2)
	eq(t, "one hour in", int(w.Scores(final.Add(time.Hour))["red"]), 2+3)
	give(w, "blue1", 5000, take)
	_, err = w.Attack(final.Add(4*time.Hour), "blue1", here, "c", 5000)
	ok(t, err)
	eq(t, "red banked", int(w.Scores(w.End())["red"]), 2+12)
	eq(t, "blue", int(w.Scores(w.End())["blue"]), 60)
}
