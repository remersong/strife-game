// Command devseed creates an open test area with made-up landmarks in a
// development database. Real areas will be built from reviewed landmark data.
package main

import (
	"context"
	"flag"
	"fmt"
	"log"
	"os"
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
	flag.Parse()
	if err := seed(rules.LatLng{Lat: *lat, Lng: *lng}, *name, *tz, *allHours); err != nil {
		log.Fatal(err)
	}
}

func seed(center rules.LatLng, name, tz string, allHours bool) error {
	ctx := context.Background()
	url := os.Getenv("STRIFE_DB")
	if url == "" {
		url = "postgres://strife:strife@127.0.0.1:5433/strife"
	}
	g, err := game.Open(ctx, url)
	if err != nil {
		return err
	}
	defer g.Close()
	if allHours {
		g.Rules.OpenHour, g.Rules.CloseHour = 0, 0
	}
	loc, err := time.LoadLocation(tz)
	if err != nil {
		return err
	}
	now := time.Now().In(loc)
	monday := time.Date(now.Year(), now.Month(), now.Day()-(int(now.Weekday())+6)%7, 0, 0, 0, 0, loc)
	area, err := g.NewArea(ctx, name, tz, center, 3000, monday)
	if err != nil {
		return err
	}
	cell, err := h3.LatLngToCell(h3.NewLatLng(center.Lat, center.Lng), game.ZoneResolution)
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
		city := rules.LatLng{Lat: mid.Lat, Lng: mid.Lng}
		if _, err := g.AddSite(ctx, area, rules.City, fmt.Sprintf("Test city %d", i+1), city); err != nil {
			return err
		}
		corners, err := z.Boundary()
		if err != nil {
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
