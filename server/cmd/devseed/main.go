// Command devseed creates an open area in a development database, from an area
// file or with made-up landmarks.
package main

import (
	"context"
	"crypto/rand"
	"encoding/json"
	"flag"
	"fmt"
	"log"
	"os"
	"strings"
	"time"

	h3 "github.com/uber/h3-go/v4"

	"strife/server/internal/game"
	"strife/server/internal/rules"
)

func main() {
	lat := flag.Float64("lat", 42.3626, "center latitude")
	lng := flag.Float64("lng", -71.3614, "center longitude")
	name := flag.String("name", "Test area", "area name")
	tz := flag.String("tz", "America/New_York", "time zone")
	allHours := flag.Bool("all-hours", false, "allow play at night in this area's first round")
	file := flag.String("area", "", "area file to load, such as ../areas/echo-park.json")
	rivals := flag.Bool("rivals", false, "with -area, add two practice teams that have already taken some land")
	flag.Parse()
	if *file != "" {
		if err := load(*file, *allHours, *rivals); err != nil {
			log.Fatal(err)
		}
		return
	}
	if err := seed(rules.LatLng{Lat: *lat, Lng: *lng}, *name, *tz, *allHours); err != nil {
		log.Fatal(err)
	}
}

func seed(center rules.LatLng, name, tz string, allHours bool) error {
	ctx := context.Background()
	g, err := open(ctx, allHours)
	if err != nil {
		return err
	}
	defer g.Close()
	start, err := monday(tz)
	if err != nil {
		return err
	}
	area, err := g.NewArea(ctx, name, tz, center, 3000, start)
	if err != nil {
		return err
	}
	cell, err := h3.LatLngToCell(h3.NewLatLng(center.Lat, center.Lng), 8)
	if err != nil {
		return err
	}
	zones, err := cell.GridDisk(1)
	if err != nil {
		return err
	}
	for i, z := range zones {
		mid, err := z.LatLng()
		if err != nil {
			return err
		}
		corners, err := z.Boundary()
		if err != nil {
			return err
		}
		var ring []rules.LatLng
		for _, c := range corners {
			ring = append(ring, rules.LatLng{Lat: c.Lat, Lng: c.Lng})
		}
		if _, err := g.AddZone(ctx, area, ring); err != nil {
			return err
		}
		city := rules.LatLng{Lat: mid.Lat, Lng: mid.Lng}
		if _, err := g.AddSite(ctx, area, rules.City, fmt.Sprintf("Test city %d", i+1), city); err != nil {
			return err
		}
		for j, c := range corners {
			// Halfway to each corner, safely inside the zone.
			block := rules.LatLng{Lat: (mid.Lat + c.Lat) / 2, Lng: (mid.Lng + c.Lng) / 2}
			if _, err := g.AddSite(ctx, area, rules.Block, fmt.Sprintf("Test block %d.%d", i+1, j+1), block); err != nil {
				return err
			}
		}
	}
	if err := g.SetAreaOpen(ctx, area, true); err != nil {
		return err
	}
	fmt.Printf("Area %d %q is open with %d zones.\n", area, name, len(zones))
	return nil
}

func open(ctx context.Context, allHours bool) (*game.Game, error) {
	url := os.Getenv("STRIFE_DB")
	if url == "" {
		url = "postgres://strife:strife@127.0.0.1:5433/strife"
	}
	g, err := game.Open(ctx, url)
	if err == nil && allHours {
		g.Rules.OpenHour, g.Rules.CloseHour = 0, 0
	}
	return g, err
}

// monday returns the start of the current week in a time zone.
func monday(tz string) (time.Time, error) {
	loc, err := time.LoadLocation(tz)
	if err != nil {
		return time.Time{}, err
	}
	now := time.Now().In(loc)
	return time.Date(now.Year(), now.Month(), now.Day()-(int(now.Weekday())+6)%7, 0, 0, 0, 0, loc), nil
}

func load(path string, allHours, rivals bool) error {
	data, err := os.ReadFile(path)
	if err != nil {
		return err
	}
	var a struct {
		Name, Timezone   string
		Lat, Lng, Meters float64
		Zones            []struct{ Boundary string }
		Sites            []struct {
			Name     string
			City     bool
			Lat, Lng float64
		}
	}
	if err := json.Unmarshal(data, &a); err != nil {
		return err
	}
	ctx := context.Background()
	g, err := open(ctx, allHours)
	if err != nil {
		return err
	}
	defer g.Close()
	start, err := monday(a.Timezone)
	if err != nil {
		return err
	}
	area, err := g.NewArea(ctx, a.Name, a.Timezone, rules.LatLng{Lat: a.Lat, Lng: a.Lng}, a.Meters, start)
	if err != nil {
		return err
	}
	for _, z := range a.Zones {
		var ring []rules.LatLng
		for _, corner := range strings.Fields(z.Boundary) {
			var p rules.LatLng
			if _, err := fmt.Sscanf(corner, "%g,%g", &p.Lat, &p.Lng); err != nil {
				return fmt.Errorf("bad zone corner %q: %w", corner, err)
			}
			ring = append(ring, p)
		}
		if _, err := g.AddZone(ctx, area, ring); err != nil {
			return err
		}
	}
	for _, s := range a.Sites {
		kind := rules.Block
		if s.City {
			kind = rules.City
		}
		if _, err := g.AddSite(ctx, area, kind, s.Name, rules.LatLng{Lat: s.Lat, Lng: s.Lng}); err != nil {
			return fmt.Errorf("%s: %w", s.Name, err)
		}
	}
	if err := g.SetAreaOpen(ctx, area, true); err != nil {
		return err
	}
	fmt.Printf("Area %d %q is open with %d landmarks.\n", area, a.Name, len(a.Sites))
	if rivals {
		return practice(ctx, g, rules.LatLng{Lat: a.Lat, Lng: a.Lng})
	}
	return nil
}

// practice adds two teams that gather crates and take land by the same rules
// as anyone else, except that they need not walk.
func practice(ctx context.Context, g *game.Game, center rules.LatLng) error {
	g.AllowTeleport = true
	for t, name := range []string{"The Gondoliers", "Night Herons"} {
		var players []string
		code := ""
		for i := range 3 {
			token, err := g.DevLogin(ctx, fmt.Sprintf("practice_%d_%d", t+1, i+1))
			if err != nil {
				return err
			}
			a, err := g.Authenticate(ctx, token)
			if err != nil {
				return err
			}
			switch {
			case a.Team != "":
			case code == "":
				_, err = g.CreateTeam(ctx, a.ID, name)
			default:
				_, err = g.JoinTeam(ctx, a.ID, code)
			}
			if err != nil {
				return err
			}
			if a, err = g.Authenticate(ctx, token); err != nil {
				return err
			}
			code = a.JoinCode
			players = append(players, a.ID)
		}
		taken := 0
		for _, p := range players {
			n, err := campaign(ctx, g, p, center, t)
			if err != nil {
				return err
			}
			taken += n
		}
		fmt.Printf("%s hold %d landmarks.\n", name, taken)
	}
	return nil
}

// campaign has one player claim every crate, then take the weakest landmarks
// in the zones their team is after, until their troops run out.
func campaign(ctx context.Context, g *game.Game, player string, center rules.LatLng, team int) (int, error) {
	areas, err := g.Map(ctx, player, center, center)
	if err != nil || len(areas) == 0 {
		return 0, err
	}
	act := func(a game.Action) error {
		a.RequestID = uuid()
		_, err := g.Act(ctx, player, a)
		return err
	}
	for _, c := range areas[0].Crates {
		if c.Claimed {
			continue
		}
		if err := act(game.Action{Kind: game.Claim, Lat: c.Lat, Lng: c.Lng, Crate: c.ID}); err != nil {
			return 0, err
		}
	}
	taken := 0
	for _, s := range areas[0].Sites {
		if s.Zone%3 != int64(team) || s.Owner != "" {
			continue
		}
		at := rules.LatLng{Lat: s.Lat, Lng: s.Lng}
		near, err := g.Map(ctx, player, at, at)
		if err != nil {
			return taken, err
		}
		for _, n := range near[0].Sites {
			if n.ID != s.ID || n.Troops == nil || near[0].Carrying <= *n.Troops {
				continue
			}
			send := min(near[0].Carrying, *n.Troops+25)
			if err := act(game.Action{Kind: game.Attack, Lat: s.Lat, Lng: s.Lng, Site: s.ID, Troops: send}); err != nil {
				return taken, err
			}
			taken++
		}
	}
	return taken, nil
}

func uuid() string {
	b := make([]byte, 16)
	rand.Read(b)
	b[6], b[8] = b[6]&0x0f|0x40, b[8]&0x3f|0x80
	return fmt.Sprintf("%x-%x-%x-%x-%x", b[:4], b[4:6], b[6:8], b[8:10], b[10:])
}
