// Command landmarks drafts a game area from OpenStreetMap: it finds public
// landmarks, drops unsuitable ones, moves each to the nearest walkable path,
// and groups them into zones. A person must review the draft before it opens.
package main

import (
	"bufio"
	"cmp"
	_ "embed"
	"encoding/json"
	"errors"
	"flag"
	"fmt"
	"html/template"
	"io"
	"log"
	"math"
	"net/http"
	"net/url"
	"os"
	"regexp"
	"slices"
	"strconv"
	"strings"
	"time"

	h3 "github.com/uber/h3-go/v4"

	"strife/server/internal/rules"
)

const (
	spacing     = 70.  // meters between landmarks
	schoolSpace = 50.  // meters kept clear around schools and childcare
	maxSnap     = 150. // further than this from a path is not reachable
	maxBlocks   = 10
	minSites    = 3 // smaller zones are left out
	fillTo      = 6 // shops and cafes are used only up to this many
	notable     = 4 // scores below this count as filler
)

type element struct {
	Type   string            `json:"type"`
	ID     int64             `json:"id"`
	Lat    float64           `json:"lat"`
	Lon    float64           `json:"lon"`
	Center *point            `json:"center"`
	Bounds *bounds           `json:"bounds"`
	Geom   []point           `json:"geometry"`
	Tags   map[string]string `json:"tags"`
}

type point struct {
	Lat float64 `json:"lat"`
	Lon float64 `json:"lon"`
}

type bounds struct{ Minlat, Minlon, Maxlat, Maxlon float64 }

func (e element) loc() rules.LatLng {
	if e.Center != nil {
		return rules.LatLng{Lat: e.Center.Lat, Lng: e.Center.Lon}
	}
	if e.Bounds != nil {
		return rules.LatLng{Lat: (e.Bounds.Minlat + e.Bounds.Maxlat) / 2, Lng: (e.Bounds.Minlon + e.Bounds.Maxlon) / 2}
	}
	return rules.LatLng{Lat: e.Lat, Lng: e.Lon}
}

// span is the diagonal size of the element in meters.
func (e element) span() float64 {
	if b := e.Bounds; b != nil {
		return rules.Distance(rules.LatLng{Lat: b.Minlat, Lng: b.Minlon}, rules.LatLng{Lat: b.Maxlat, Lng: b.Maxlon})
	}
	return 0
}

// distance from p to the element's bounding box, or to its point.
func (e element) distance(p rules.LatLng) float64 {
	if b := e.Bounds; b != nil {
		return rules.Distance(p, rules.LatLng{
			Lat: min(max(p.Lat, b.Minlat), b.Maxlat), Lng: min(max(p.Lng, b.Minlon), b.Maxlon)})
	}
	return rules.Distance(p, e.loc())
}

// Area is the reviewed file format. Coordinates are where players stand.
type Area struct {
	Name     string  `json:"name"`
	Timezone string  `json:"timezone"`
	Lat      float64 `json:"lat"`
	Lng      float64 `json:"lng"`
	Meters   float64 `json:"meters"`
	Reviewed bool    `json:"reviewed"`
	Source   string  `json:"source"`
	Zones    []Zone  `json:"zones,omitempty"` // from cmd/zones; until then sites are grouped by hexagon
	Sites    []Site  `json:"sites"`
}

// Zone is a street zone. Its boundary is "lat,lng lat,lng ..." without the
// closing point, which keeps the file short enough to read.
type Zone struct {
	ID       string `json:"id"`
	Boundary string `json:"boundary"`
}

func (z Zone) corners() ([]point, error) {
	var out []point
	for _, c := range strings.Fields(z.Boundary) {
		var p point
		if _, err := fmt.Sscanf(c, "%g,%g", &p.Lat, &p.Lon); err != nil {
			return nil, fmt.Errorf("zone %s: bad corner %q", z.ID, c)
		}
		out = append(out, p)
	}
	return out, nil
}

func inside(ring []point, p rules.LatLng) bool {
	in := false
	for i, a := range ring {
		b := ring[(i+1)%len(ring)]
		if (a.Lat > p.Lat) != (b.Lat > p.Lat) && p.Lng < (b.Lon-a.Lon)*(p.Lat-a.Lat)/(b.Lat-a.Lat)+a.Lon {
			in = !in
		}
	}
	return in
}

// hexagons is the H3 grid size that spreads out landmarks before an area has
// zones of its own, about 0.7 km² each.
const hexagons = 8

func hexagon(p rules.LatLng) (string, error) {
	c, err := h3.LatLngToCell(h3.NewLatLng(p.Lat, p.Lng), hexagons)
	return c.String(), err
}

// zoneOf finds the zone a spot is in.
func (a Area) zoneOf(p rules.LatLng) (string, error) {
	if len(a.Zones) == 0 {
		return hexagon(p)
	}
	for _, z := range a.Zones {
		ring, err := z.corners()
		if err != nil {
			return "", err
		}
		if inside(ring, p) {
			return z.ID, nil
		}
	}
	return "", errors.New("outside every zone")
}

// outline returns a zone's corners.
func (a Area) outline(id string) ([]point, error) {
	for _, z := range a.Zones {
		if z.ID == id {
			return z.corners()
		}
	}
	b, err := h3.CellFromString(id).Boundary()
	var out []point
	for _, p := range b {
		out = append(out, point{p.Lat, p.Lng})
	}
	return out, err
}

// adopt gives the area the street zones that contain its landmarks, and each
// zone one city: the one already chosen that is closest to its other landmarks.
func (a *Area) adopt(path string) error {
	data, err := os.ReadFile(path)
	if err != nil {
		return err
	}
	var file struct {
		Features []struct {
			Geometry struct{ Coordinates [][][2]float64 }
		}
	}
	if err := json.Unmarshal(data, &file); err != nil {
		return err
	}
	a.Zones = nil
	for _, f := range file.Features {
		var ring []point
		var text []string
		corners := f.Geometry.Coordinates[0]
		for _, c := range corners[:len(corners)-1] {
			ring = append(ring, point{c[1], c[0]})
			text = append(text, fmt.Sprintf("%.6f,%.6f", c[1], c[0]))
		}
		var in []*Site
		for i := range a.Sites {
			if inside(ring, rules.LatLng{Lat: a.Sites[i].Lat, Lng: a.Sites[i].Lng}) {
				in = append(in, &a.Sites[i])
			}
		}
		if len(in) == 0 {
			continue
		}
		a.Zones = append(a.Zones, Zone{ID: strconv.Itoa(len(a.Zones) + 1), Boundary: strings.Join(text, " ")})
		middle := func(s *Site) (sum float64) {
			for _, o := range in {
				sum += rules.Distance(rules.LatLng{Lat: s.Lat, Lng: s.Lng}, rules.LatLng{Lat: o.Lat, Lng: o.Lng})
			}
			return sum
		}
		city := slices.MinFunc(in, func(x, y *Site) int {
			if x.City != y.City {
				if x.City {
					return -1
				}
				return 1
			}
			return cmp.Compare(middle(x), middle(y))
		})
		for _, s := range in {
			s.City = s == city
		}
	}
	return nil
}

type Site struct {
	Name  string  `json:"name"`
	City  bool    `json:"city,omitempty"`
	Kind  string  `json:"kind"`
	Lat   float64 `json:"lat"`
	Lng   float64 `json:"lng"`
	Zone  string  `json:"zone"` // empty on a hand-added site until -edit checks it
	OSM   string  `json:"osm,omitempty"`
	score float64
}

// scores ranks landmark types. Types not listed are never used. Playgrounds,
// bars, places of worship and homes are left out on purpose.
var scores = map[string]float64{
	"leisure=park": 8, "leisure=garden": 6, "leisure=dog_park": 5, "leisure=pitch": 4,
	"leisure=sports_centre": 4, "leisure=fitness_station": 4,
	"tourism=attraction": 9, "tourism=viewpoint": 8, "tourism=museum": 8, "tourism=artwork": 7, "tourism=gallery": 5,
	"historic=monument": 9, "historic=memorial": 8, "historic=gateway": 7,
	"amenity=library": 8, "amenity=theatre": 6, "amenity=cinema": 6, "amenity=arts_centre": 6,
	"amenity=music_venue": 6, "amenity=marketplace": 6, "amenity=community_centre": 5, "amenity=fountain": 4,
	"highway=steps": 7,
	"shop=books":    3, "shop=music": 3, "amenity=post_office": 2, "amenity=ice_cream": 2, "amenity=cafe": 2, "amenity=restaurant": 1,
}

var unsuitable = regexp.MustCompile(`(?i)\b(house|residence|apartments?|interchange|freeway|route \d+|school|preschool|daycare|cemetery|hospital|clinic|shelter|recovery)\b`)

func rate(e element) (kind string, score float64) {
	t := e.Tags
	if t["name"] == "" || unsuitable.MatchString(t["name"]) || t["access"] == "private" || t["access"] == "no" ||
		(t["highway"] != "" && t["highway"] != "steps") || t["building"] == "house" || t["historic"] == "house" || t["historic"] == "building" {
		return "", 0
	}
	for _, k := range []string{"leisure", "tourism", "historic", "amenity", "highway", "shop"} {
		if s := scores[k+"="+t[k]]; s > score {
			kind, score = strings.ReplaceAll(t[k], "_", " "), s
		}
	}
	if score == 0 {
		return "", 0
	}
	if t["wikidata"] != "" || t["wikipedia"] != "" {
		score += 3
	}
	if t["leisure"] == "park" {
		score += min(3, e.span()/200)
	}
	return kind, score
}

func fetch(center rules.LatLng, meters float64) (places, schools, paths []element, err error) {
	around := fmt.Sprintf("(around:%.0f,%f,%f)", meters, center.Lat, center.Lng)
	byKey := map[string][]string{}
	for k := range scores {
		key, value, _ := strings.Cut(k, "=")
		byKey[key] = append(byKey[key], value)
	}
	q := "[out:json][timeout:60];("
	for key, values := range byKey {
		q += fmt.Sprintf(`nwr[%s~"^(%s)$"][name]%s;`, key, strings.Join(values, "|"), around)
	}
	q += `)->.a;nwr[amenity~"^(school|kindergarten|childcare)$"]` + around + `->.b;
		way[highway~"^(footway|path|pedestrian|steps|living_street|residential|tertiary|secondary|primary|unclassified)$"][access!~"^(private|no)$"][foot!="no"]` + around + `->.c;
		.a out tags center bb;.b out ids bb;.c out ids geom;`
	req, err := http.NewRequest("POST", "https://overpass-api.de/api/interpreter", strings.NewReader(url.Values{"data": {q}}.Encode()))
	if err != nil {
		return
	}
	req.Header.Set("Content-Type", "application/x-www-form-urlencoded")
	req.Header.Set("User-Agent", "landmark-import/0.1")
	res, err := (&http.Client{Timeout: 90 * time.Second}).Do(req)
	if err != nil {
		return
	}
	defer res.Body.Close()
	if res.StatusCode != 200 {
		msg, _ := io.ReadAll(io.LimitReader(res.Body, 500))
		return nil, nil, nil, fmt.Errorf("overpass: %s: %s", res.Status, msg)
	}
	var out struct {
		Elements []element
		Remark   string
	}
	if err = json.NewDecoder(res.Body).Decode(&out); err != nil {
		return
	}
	if out.Remark != "" { // partial results after a server-side error
		return nil, nil, nil, fmt.Errorf("overpass: %s", out.Remark)
	}
	for _, e := range out.Elements {
		switch {
		case e.Geom != nil:
			paths = append(paths, e)
		case e.Tags != nil:
			places = append(places, e)
		default:
			schools = append(schools, e)
		}
	}
	return
}

// snap returns the nearest point on any walkable path.
func snap(p rules.LatLng, paths []element) (rules.LatLng, float64) {
	best, far := p, math.Inf(1)
	kx := math.Cos(p.Lat * math.Pi / 180)
	for _, w := range paths {
		for i := 1; i < len(w.Geom); i++ {
			a, b := w.Geom[i-1], w.Geom[i]
			dx, dy := (b.Lon-a.Lon)*kx, b.Lat-a.Lat
			t := 0.
			if l := dx*dx + dy*dy; l > 0 {
				t = min(1, max(0, ((p.Lng-a.Lon)*kx*dx+(p.Lat-a.Lat)*dy)/l))
			}
			q := rules.LatLng{Lat: a.Lat + t*(b.Lat-a.Lat), Lng: a.Lon + t*(b.Lon-a.Lon)}
			if d := rules.Distance(p, q); d < far {
				best, far = q, d
			}
		}
	}
	return best, far
}

// title makes stairways recognizable, since most are named after a street.
func title(name, kind string) string {
	if kind == "steps" && !strings.Contains(name, "Stair") && !strings.Contains(name, "Steps") {
		return name + " Stairs"
	}
	return name
}

// check validates a hand-edited area. New sites, which have no zone yet, are
// moved to the nearest path and kept away from schools.
func check(a *Area, schools, paths []element) error {
	cities := map[string]string{}
	for i := range a.Sites {
		s := &a.Sites[i]
		at := rules.LatLng{Lat: s.Lat, Lng: s.Lng}
		if s.Zone == "" {
			moved := 0.
			if at, moved = snap(at, paths); moved > maxSnap {
				return fmt.Errorf("%s: no public path nearby", s.Name)
			}
			s.Lat, s.Lng = math.Round(at.Lat*1e6)/1e6, math.Round(at.Lng*1e6)/1e6
		}
		if slices.ContainsFunc(schools, func(e element) bool { return e.distance(at) < schoolSpace }) {
			return fmt.Errorf("%s: too close to a school", s.Name)
		}
		if rules.Distance(at, rules.LatLng{Lat: a.Lat, Lng: a.Lng}) > a.Meters {
			return fmt.Errorf("%s: outside the area", s.Name)
		}
		for _, o := range a.Sites[:i] {
			if d := rules.Distance(at, rules.LatLng{Lat: o.Lat, Lng: o.Lng}); d < spacing {
				return fmt.Errorf("%s: only %.0f m from %s", s.Name, d, o.Name)
			}
		}
		var err error
		if s.Zone, err = a.zoneOf(rules.LatLng{Lat: s.Lat, Lng: s.Lng}); err != nil {
			return fmt.Errorf("%s: %w", s.Name, err)
		}
		if s.City {
			if cities[s.Zone] != "" {
				return fmt.Errorf("%s: zone %s already has a city, %s", s.Name, s.Zone, cities[s.Zone])
			}
			cities[s.Zone] = s.Name
		}
	}
	for _, s := range a.Sites {
		if cities[s.Zone] == "" {
			return fmt.Errorf("%s: zone %s has no city", s.Name, s.Zone)
		}
	}
	slices.SortStableFunc(a.Sites, func(x, y Site) int {
		if x.Zone == y.Zone && x.City != y.City {
			if x.City {
				return -1
			}
			return 1
		}
		return cmp.Compare(x.Zone, y.Zone)
	})
	return nil
}

// export writes the area for the game client, with zone borders worked out.
func export(path string, a Area) error {
	type zone struct {
		ID     string  `json:"id"`
		Points []point `json:"points"`
	}
	out := struct {
		Name  string  `json:"name"`
		Lat   float64 `json:"lat"`
		Lng   float64 `json:"lng"`
		Sites []Site  `json:"sites"`
		Zones []zone  `json:"zones"`
	}{a.Name, a.Lat, a.Lng, a.Sites, nil}
	for i, s := range a.Sites { // sorted by zone
		if i > 0 && a.Sites[i-1].Zone == s.Zone {
			continue
		}
		z := zone{ID: s.Zone}
		var err error
		if z.Points, err = a.outline(s.Zone); err != nil {
			return err
		}
		out.Zones = append(out.Zones, z)
	}
	data, err := json.Marshal(out)
	if err != nil {
		return err
	}
	return os.WriteFile(path, append(data, '\n'), 0o644)
}

func edit(path, zones, page, client, env string) error {
	data, err := os.ReadFile(path)
	if err != nil {
		return err
	}
	var a Area
	if err := json.Unmarshal(data, &a); err != nil {
		return err
	}
	if zones != "" {
		if err := a.adopt(zones); err != nil {
			return err
		}
	}
	_, schools, paths, err := fetch(rules.LatLng{Lat: a.Lat, Lng: a.Lng}, a.Meters)
	if err != nil {
		return err
	}
	if err := check(&a, schools, paths); err != nil {
		return err
	}
	if data, err = json.MarshalIndent(a, "", "  "); err != nil {
		return err
	}
	if err := os.WriteFile(path, append(data, '\n'), 0o644); err != nil {
		return err
	}
	list(a.Sites)
	if client != "" {
		if err := export(client, a); err != nil {
			return err
		}
	}
	if page == "" {
		return nil
	}
	token, err := publicToken(env)
	if err != nil {
		return err
	}
	return review(page, a, token)
}

func list(sites []Site) {
	zone := ""
	for _, s := range sites {
		if s.Zone != zone {
			zone = s.Zone
			fmt.Println()
		}
		mark := "   "
		if s.City {
			mark = " * "
		}
		fmt.Printf("%s%-45s %s\n", mark, s.Name, s.Kind)
	}
}

// draft picks landmarks for each zone and reports why others were dropped.
func draft(center rules.LatLng, meters float64, places, schools, paths []element) ([]Site, map[string]int, error) {
	dropped := map[string]int{}
	var found []Site
	for _, e := range places {
		kind, score := rate(e)
		if score == 0 {
			dropped["unsuitable"]++
			continue
		}
		loc, moved := snap(e.loc(), paths)
		if moved > maxSnap {
			dropped["no public path nearby"]++
			continue
		}
		if rules.Distance(loc, center) > meters {
			dropped["outside the area"]++
			continue
		}
		if slices.ContainsFunc(schools, func(s element) bool { return s.distance(loc) < schoolSpace }) {
			dropped["too close to a school"]++
			continue
		}
		zone, err := hexagon(loc)
		if err != nil {
			return nil, nil, err
		}
		found = append(found, Site{Name: title(e.Tags["name"], kind), Kind: kind, Lat: math.Round(loc.Lat*1e6) / 1e6, Lng: math.Round(loc.Lng*1e6) / 1e6,
			Zone: zone, OSM: fmt.Sprintf("%s/%d", e.Type, e.ID), score: score})
	}
	slices.SortFunc(found, func(a, b Site) int {
		return cmp.Or(cmp.Compare(b.score, a.score), cmp.Compare(a.Name, b.Name), cmp.Compare(a.OSM, b.OSM))
	})
	var picked []Site
	count := map[string]int{}
	for _, s := range found {
		at := rules.LatLng{Lat: s.Lat, Lng: s.Lng}
		if slices.ContainsFunc(picked, func(p Site) bool {
			d := rules.Distance(at, rules.LatLng{Lat: p.Lat, Lng: p.Lng})
			return d < spacing || (d < 400 && strings.EqualFold(p.Name, s.Name))
		}) {
			dropped["too close to a better one"]++
			continue
		}
		if n := count[s.Zone]; n > maxBlocks || (s.score < notable && n >= fillTo) {
			dropped["zone is full"]++
			continue
		}
		s.City = count[s.Zone] == 0 // the best landmark becomes the city
		count[s.Zone]++
		picked = append(picked, s)
	}
	picked = slices.DeleteFunc(picked, func(s Site) bool {
		if count[s.Zone] < minSites {
			dropped["zone too sparse"]++
			return true
		}
		return false
	})
	slices.SortStableFunc(picked, func(a, b Site) int { return cmp.Compare(a.Zone, b.Zone) })
	return picked, dropped, nil
}

//go:embed review.html
var reviewPage string

// review writes a local map page. It contains the public Mapbox token, so it
// goes in an ignored folder.
func review(path string, a Area, token string) error {
	zones := map[string][][2]float64{}
	for _, s := range a.Sites {
		if zones[s.Zone] != nil {
			continue
		}
		b, err := a.outline(s.Zone)
		if err != nil {
			return err
		}
		for _, p := range append(b, b[0]) {
			zones[s.Zone] = append(zones[s.Zone], [2]float64{p.Lon, p.Lat})
		}
	}
	page, err := template.New("review").Parse(reviewPage)
	if err != nil {
		return err
	}
	f, err := os.OpenFile(path, os.O_CREATE|os.O_WRONLY|os.O_TRUNC, 0o600)
	if err != nil {
		return err
	}
	defer f.Close()
	return page.Execute(f, map[string]any{"Area": a, "Zones": zones, "Token": token})
}

func publicToken(path string) (string, error) {
	f, err := os.Open(path)
	if err != nil {
		return "", err
	}
	defer f.Close()
	for in := bufio.NewScanner(f); in.Scan(); {
		if v, ok := strings.CutPrefix(in.Text(), "MAPBOX_PUBLIC_TOKEN="); ok && strings.HasPrefix(v, "pk.") {
			return v, nil
		}
	}
	return "", fmt.Errorf("MAPBOX_PUBLIC_TOKEN is not set in %s", path)
}

func main() {
	name := flag.String("name", "", "area name")
	tz := flag.String("tz", "", "time zone, such as America/Los_Angeles")
	lat := flag.Float64("lat", 0, "center latitude")
	lng := flag.Float64("lng", 0, "center longitude")
	meters := flag.Float64("meters", 1500, "radius")
	out := flag.String("out", "", "area file to write; an existing file is never replaced")
	page := flag.String("review", "", "review map to write")
	env := flag.String("env", "../.env", "file holding MAPBOX_PUBLIC_TOKEN")
	client := flag.String("client", "", "with -edit, also write the area for the game client")
	change := flag.String("edit", "", "check a hand-edited area file instead of drafting one")
	zones := flag.String("zones", "", "with -edit, a file from cmd/zones whose zones the area should use")
	flag.Parse()
	if *change != "" {
		if err := edit(*change, *zones, *page, *client, *env); err != nil {
			log.Fatal(err)
		}
		return
	}
	if *name == "" || *tz == "" || *out == "" || (*lat == 0 && *lng == 0) {
		flag.Usage()
		os.Exit(2)
	}
	if err := run(*name, *tz, rules.LatLng{Lat: *lat, Lng: *lng}, *meters, *out, *page, *env); err != nil {
		log.Fatal(err)
	}
}

func run(name, tz string, center rules.LatLng, meters float64, out, page, env string) error {
	places, schools, paths, err := fetch(center, meters)
	if err != nil {
		return err
	}
	sites, dropped, err := draft(center, meters, places, schools, paths)
	if err != nil {
		return err
	}
	a := Area{Name: name, Timezone: tz, Lat: center.Lat, Lng: center.Lng, Meters: meters,
		Source: "© OpenStreetMap contributors, ODbL 1.0", Sites: sites}
	data, err := json.MarshalIndent(a, "", "  ")
	if err != nil {
		return err
	}
	f, err := os.OpenFile(out, os.O_CREATE|os.O_WRONLY|os.O_EXCL, 0o644) // keep reviewed edits
	if err != nil {
		return err
	}
	if _, err := f.Write(append(data, '\n')); err != nil {
		return err
	}
	if err := f.Close(); err != nil {
		return err
	}
	list(sites)
	fmt.Printf("\n%d landmarks from %d candidates. Dropped: %v\n", len(sites), len(places), dropped)
	if page == "" {
		return nil
	}
	token, err := publicToken(env)
	if err != nil {
		return err
	}
	return review(page, a, token)
}
