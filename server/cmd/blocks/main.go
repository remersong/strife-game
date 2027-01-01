// Command blocks cuts one zone into patches of street for the practice round:
// each block surrounds a street corner, and stops at water.
package main

import (
	"cmp"
	"context"
	"encoding/json"
	"flag"
	"fmt"
	"log"
	"math"
	"os"
	"slices"
	"strings"

	"github.com/jackc/pgx/v5"
)

type point struct{ Lat, Lon float64 }

type area struct {
	Zones []struct{ ID, Boundary string }
	Sites []struct {
		Name, Zone string
		City       bool
		Lat, Lng   float64
	}
}

type block struct {
	Name string    `json:"name,omitempty"` // its landmark, if it has one
	City bool      `json:"city,omitempty"`
	Lat  float64   `json:"lat"`
	Lng  float64   `json:"lng"`
	Ring []float64 `json:"ring"` // lat, lng, lat, lng, ...
	Next []int     `json:"next"` // the blocks it touches
}

func main() {
	in := flag.String("area", "../areas/echo-park.json", "area file")
	zone := flag.String("zone", "5", "zone to cut up")
	osm := flag.String("osm", "", "map data, such as cmd/zones caches; several files may be given, separated by commas")
	spacing := flag.Float64("spacing", 125, "meters between the middles of blocks")
	out := flag.String("out", "", "file for the game client")
	flag.Parse()
	if err := run(*in, *zone, *osm, *out, *spacing); err != nil {
		log.Fatal(err)
	}
}

func load(path string, v any) error {
	data, err := os.ReadFile(path)
	if err != nil {
		return err
	}
	return json.Unmarshal(data, v)
}

func run(in, zone, osm, out string, spacing float64) error {
	var a area
	if err := load(in, &a); err != nil {
		return err
	}
	type element struct {
		Tags    map[string]string
		Geom    []point `json:"geometry"`
		Members []struct {
			Geom []point `json:"geometry"`
		}
	}
	var streets struct{ Elements []element }
	var all []element
	for _, path := range strings.Split(osm, ",") {
		if err := load(path, &streets); err != nil {
			return err
		}
		all = append(all, streets.Elements...)
		streets.Elements = nil
	}
	var ring []point
	for _, z := range a.Zones {
		for _, c := range strings.Fields(z.Boundary) {
			var p point
			if _, err := fmt.Sscanf(c, "%g,%g", &p.Lat, &p.Lon); err != nil {
				return err
			}
			if z.ID == zone {
				ring = append(ring, p)
			}
		}
	}
	if len(ring) == 0 {
		return fmt.Errorf("no zone %q", zone)
	}
	// Flat meters around the zone's first corner.
	o := ring[0]
	kx, ky := 111320*math.Cos(o.Lat*math.Pi/180), 110574.
	flat := func(p point) [2]float64 { return [2]float64{(p.Lon - o.Lon) * kx, (p.Lat - o.Lat) * ky} }
	wkt := func(line []point) string {
		s := make([]string, len(line))
		for i, p := range line {
			f := flat(p)
			s[i] = fmt.Sprintf("%.2f %.2f", f[0], f[1])
		}
		return "(" + strings.Join(s, ",") + ")"
	}

	ctx := context.Background()
	url := os.Getenv("STRIFE_DB")
	if url == "" {
		url = "postgres://strife:strife@127.0.0.1:5433/strife"
	}
	db, err := pgx.Connect(ctx, url)
	if err != nil {
		return err
	}
	defer db.Close(ctx)

	var water, lines []string
	corners := map[point]int{}
	for _, e := range all {
		if e.Tags["natural"] == "water" {
			parts := []string{}
			for _, g := range append([][]point{e.Geom}, func() (m [][]point) {
				for _, x := range e.Members {
					m = append(m, x.Geom)
				}
				return
			}()...) {
				if len(g) > 1 {
					parts = append(parts, wkt(g))
				}
			}
			if len(parts) > 0 {
				water = append(water, "MULTILINESTRING("+strings.Join(parts, ",")+")")
			}
		}
		if h := e.Tags["highway"]; h != "" && h != "motorway" && e.Tags["tunnel"] != "yes" && len(e.Geom) > 1 {
			lines = append(lines, "LINESTRING"+wkt(e.Geom))
			for i, p := range e.Geom {
				corners[p]++
				if i > 0 && i < len(e.Geom)-1 {
					corners[p]++
				}
			}
		}
	}
	tx, err := db.Begin(ctx)
	if err != nil {
		return err
	}
	defer tx.Rollback(ctx) // only temporary tables
	if _, err := tx.Exec(ctx, `CREATE TEMP TABLE land ON COMMIT DROP AS SELECT ST_Difference(
		ST_MakeValid(ST_GeomFromText($1)), coalesce((SELECT ST_Union(ST_BuildArea(ST_Node(ST_GeomFromText(w)))) FROM unnest($2::text[]) w), 'POLYGON EMPTY')) g`,
		"POLYGON("+wkt(append(ring, ring[0]))+")", water); err != nil {
		return err
	}
	// Candidate middles: landmarks first, then corners, then points along streets.
	type seed struct {
		at     [2]float64
		weight float64
		name   string
		city   bool
	}
	var seeds []seed
	for _, s := range a.Sites {
		if s.Zone == zone {
			w := 90.
			if s.City {
				w = 100
			}
			seeds = append(seeds, seed{flat(point{s.Lat, s.Lng}), w, s.Name, s.City})
		}
	}
	for p, n := range corners {
		if n > 2 {
			seeds = append(seeds, seed{at: flat(p), weight: float64(n)})
		}
	}
	rows, err := tx.Query(ctx, `SELECT ST_X(p), ST_Y(p) FROM (SELECT (ST_DumpPoints(ST_Segmentize(ST_GeomFromText(l), 25))).geom p FROM unnest($1::text[]) l) x`, lines)
	if err != nil {
		return err
	}
	var x, y float64
	if _, err := pgx.ForEachRow(rows, []any{&x, &y}, func() error { seeds = append(seeds, seed{at: [2]float64{x, y}}); return nil }); err != nil {
		return err
	}
	var xs, ys []float64
	for _, s := range seeds {
		xs, ys = append(xs, s.at[0]), append(ys, s.at[1])
	}
	inside := make([]bool, len(seeds))
	rows, err = tx.Query(ctx, `SELECT i, ST_DWithin(g, ST_Point(x, y), 0) AND (ST_Distance(ST_Boundary(g), ST_Point(x, y)) > 20) FROM land, unnest($1::float8[], $2::float8[]) WITH ORDINALITY t(x, y, i)`, xs, ys)
	if err != nil {
		return err
	}
	var i int
	var ok bool
	if _, err := pgx.ForEachRow(rows, []any{&i, &ok}, func() error { inside[i-1] = ok || seeds[i-1].name != ""; return nil }); err != nil {
		return err
	}
	var usable []seed
	for i, s := range seeds {
		if inside[i] {
			usable = append(usable, s)
		}
	}
	slices.SortFunc(usable, func(a, b seed) int {
		return cmp.Or(cmp.Compare(b.weight, a.weight), cmp.Compare(a.at[0], b.at[0]), cmp.Compare(a.at[1], b.at[1]))
	})
	var picked []seed
	for _, s := range usable {
		if !slices.ContainsFunc(picked, func(p seed) bool { return math.Hypot(p.at[0]-s.at[0], p.at[1]-s.at[1]) < spacing }) {
			picked = append(picked, s)
		}
	}
	xs, ys = nil, nil
	for _, s := range picked {
		xs, ys = append(xs, s.at[0]), append(ys, s.at[1])
	}
	// Of each cell, only the piece around its middle counts, so none spans water.
	if _, err := tx.Exec(ctx, `CREATE TEMP TABLE cell ON COMMIT DROP AS
		WITH s AS (SELECT i::int - 1 i, ST_Point(x, y) p FROM unnest($1::float8[], $2::float8[]) WITH ORDINALITY t(x, y, i)),
		v AS (SELECT (ST_Dump(ST_VoronoiPolygons(ST_Collect(p), 0, (SELECT ST_Expand(g, 200) FROM land)))).geom g FROM s)
		SELECT s.i, (SELECT d.geom FROM ST_Dump(ST_Intersection(v.g, land.g)) d WHERE ST_Dimension(d.geom) = 2 ORDER BY ST_Distance(d.geom, s.p), ST_Area(d.geom) DESC LIMIT 1) g
		FROM s JOIN v ON ST_Contains(v.g, s.p), land`, xs, ys); err != nil {
		return err
	}
	blocks := make([]block, len(picked))
	rows, err = tx.Query(ctx, `SELECT i, ST_AsGeoJSON(ST_ExteriorRing(ST_SimplifyPreserveTopology(g, 1)), 2), ST_Area(g) FROM cell ORDER BY i`)
	if err != nil {
		return err
	}
	var g string
	var size float64
	smallest, largest := math.Inf(1), 0.
	if _, err := pgx.ForEachRow(rows, []any{&i, &g, &size}, func() error {
		var line struct{ Coordinates [][2]float64 }
		if err := json.Unmarshal([]byte(g), &line); err != nil {
			return err
		}
		s := picked[i]
		round := func(v float64) float64 { return math.Round(v*1e6) / 1e6 }
		b := block{Name: s.name, City: s.city, Lat: round(o.Lat + s.at[1]/ky), Lng: round(o.Lon + s.at[0]/kx), Next: []int{}}
		for _, p := range line.Coordinates[:len(line.Coordinates)-1] {
			b.Ring = append(b.Ring, round(o.Lat+p[1]/ky), round(o.Lon+p[0]/kx))
		}
		blocks[i] = b
		smallest, largest = min(smallest, size), max(largest, size)
		return nil
	}); err != nil {
		return err
	}
	rows, err = tx.Query(ctx, `SELECT a.i, b.i FROM cell a JOIN cell b ON a.i <> b.i AND ST_DWithin(a.g, b.g, .1)
		WHERE ST_Length(ST_Intersection(ST_Boundary(a.g), ST_Buffer(b.g, .5))) > 15 ORDER BY 1, 2`)
	if err != nil {
		return err
	}
	var j int
	if _, err := pgx.ForEachRow(rows, []any{&i, &j}, func() error { blocks[i].Next = append(blocks[i].Next, j); return nil }); err != nil {
		return err
	}
	// Everything must be reachable on foot.
	seen, queue := map[int]bool{0: true}, []int{0}
	for len(queue) > 0 {
		for _, n := range blocks[queue[0]].Next {
			if !seen[n] {
				seen[n], queue = true, append(queue, n)
			}
		}
		queue = queue[1:]
	}
	if len(seen) != len(blocks) {
		return fmt.Errorf("only %d of %d blocks are connected", len(seen), len(blocks))
	}
	links := 0
	for _, b := range blocks {
		links += len(b.Next)
	}
	fmt.Printf("%d blocks of %.0f to %.0f m2, touching %.1f others on average\n", len(blocks), smallest, largest, float64(links)/float64(len(blocks)))
	data, err := json.Marshal(map[string]any{"blocks": blocks})
	if err != nil {
		return err
	}
	return os.WriteFile(out, append(data, '\n'), 0o644)
}
