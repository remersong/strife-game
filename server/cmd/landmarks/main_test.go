package main

import (
	"testing"

	"strife/server/internal/rules"
)

func node(id int64, lat, lng float64, tags ...string) element {
	e := element{Type: "node", ID: id, Lat: lat, Lon: lng, Tags: map[string]string{}}
	for i := 0; i < len(tags); i += 2 {
		e.Tags[tags[i]] = tags[i+1]
	}
	return e
}

func TestUnsuitablePlacesScoreNothing(t *testing.T) {
	for _, e := range []element{
		node(1, 0, 0, "tourism", "attraction", "name", "Innes House"),
		node(2, 0, 0, "historic", "memorial", "name", "Four Level Interchange"),
		node(3, 0, 0, "leisure", "park", "name", "Hidden Park", "access", "private"),
		node(4, 0, 0, "leisure", "playground", "name", "Playground"),
		node(5, 0, 0, "leisure", "park"),
		node(6, 0, 0, "highway", "residential", "historic", "monument", "name", "Old Road"),
	} {
		if kind, score := rate(e); score != 0 {
			t.Errorf("%v rated %s %v", e.Tags, kind, score)
		}
	}
}

func TestDraft(t *testing.T) {
	c := rules.LatLng{Lat: 34.0765, Lng: -118.258}
	path := element{Geom: []point{{c.Lat, c.Lng - .02}, {c.Lat, c.Lng + .02}}}
	at := func(id int64, north, east float64, tags ...string) element {
		return node(id, c.Lat+north/111195, c.Lng+east/92100, tags...)
	}
	places := []element{
		at(1, 60, 0, "leisure", "park", "name", "Lake", "wikidata", "Q1"), // in the water
		at(2, 0, 30, "amenity", "cafe", "name", "Too Close"),
		at(3, 0, 120, "tourism", "artwork", "name", "Statue"),
		at(4, 0, -120, "highway", "steps", "name", "Stairs"),
		at(5, 0, -200, "highway", "steps", "name", "Stairs"),
		at(6, 0, 250, "amenity", "library", "name", "Corner Library"),
		at(7, 400, 0, "tourism", "viewpoint", "name", "Cliff"),
	}
	sites, dropped, err := draft(c, 1000, places, []element{at(9, 0, 270)}, []element{path})
	if err != nil {
		t.Fatal(err)
	}
	if len(sites) != 3 || dropped["too close to a school"] != 1 || dropped["no public path nearby"] != 1 || dropped["too close to a better one"] != 2 {
		t.Fatalf("got %+v, dropped %v", sites, dropped)
	}
	if s := sites[0]; s.Name != "Lake" || !s.City || s.Lat != c.Lat {
		t.Fatalf("the lake should be the city, moved onto the path: %+v", s)
	}
}

func TestCheckRefusesBadEdits(t *testing.T) {
	c := rules.LatLng{Lat: 34.0765, Lng: -118.258}
	path := element{Geom: []point{{c.Lat, c.Lng - .02}, {c.Lat, c.Lng + .02}}}
	area := func(sites ...Site) *Area { return &Area{Lat: c.Lat, Lng: c.Lng, Meters: 1000, Sites: sites} }
	city := Site{Name: "City", City: true, Lat: c.Lat + .0005, Lng: c.Lng}
	good := area(city, Site{Name: "Block", Lat: c.Lat, Lng: c.Lng + .001})
	if err := check(good, nil, []element{path}); err != nil {
		t.Fatal(err)
	}
	if good.Sites[0].Lat != c.Lat || good.Sites[0].Zone == "" {
		t.Fatalf("new site was not moved to the path: %+v", good.Sites[0])
	}
	for name, a := range map[string]*Area{
		"no city":    area(Site{Name: "Block", Lat: c.Lat, Lng: c.Lng}),
		"two cities": area(city, Site{Name: "Other", City: true, Lat: c.Lat, Lng: c.Lng + .001}),
		"crowded":    area(city, Site{Name: "Near", Lat: c.Lat, Lng: c.Lng + .0002}),
		"off path":   area(Site{Name: "Hill", City: true, Lat: c.Lat + .003, Lng: c.Lng}),
		"outside":    area(Site{Name: "Far", City: true, Lat: c.Lat, Lng: c.Lng + .015}),
	} {
		if check(a, nil, []element{path}) == nil {
			t.Errorf("%s was accepted", name)
		}
	}
	if check(area(city), []element{node(1, c.Lat, c.Lng)}, []element{path}) == nil {
		t.Error("a site at a school was accepted")
	}
}
