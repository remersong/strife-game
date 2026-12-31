// Command zones divides a place into zones along its real streets, water,
// parks and rail lines, using OpenStreetMap data and PostGIS.
package main

import (
	"context"
	"encoding/json"
	"flag"
	"fmt"
	"io"
	"log"
	"math"
	"net/http"
	"net/url"
	"os"
	"sort"
	"strings"
	"time"

	"github.com/jackc/pgx/v5"

	"strife/server/internal/zoning"
)

type lonlat struct{ Lat, Lon float64 }

type element struct {
	Type    string
	Tags    map[string]string
	Geom    []lonlat `json:"geometry"`
	Members []struct {
		Role string
		Geom []lonlat `json:"geometry"`
	}
}

// Cost per meter of a border along each kind of line. See zoning.Costs.
var roads = map[string]float64{
	"motorway": .12, "trunk": .15, "primary": .25, "secondary": .4, "tertiary": .75,
	"unclassified": 1.3, "residential": 1.5, "living_street": 1.5, "pedestrian": 1.5,
}

const (
	waterCost, railCost, parkCost = .15, .3, .45
	waterSize                     = .1 // how much an open water face counts toward a zone's size
)

func (e element) cost() (float64, bool) {
	if c, ok := roads[e.Tags["highway"]]; ok {
		return c, e.Tags["tunnel"] != "yes"
	}
	switch {
	case e.Tags["railway"] != "":
		return railCost, e.Tags["tunnel"] != "yes"
	case e.Tags["natural"] != "", e.Tags["waterway"] != "":
		return waterCost, e.Tags["tunnel"] != "yes"
	case e.Tags["leisure"] != "", e.Tags["landuse"] != "":
		return parkCost, true
	}
	return 0, false
}

func fetch(cache string, lat, lng, meters float64) ([]element, error) {
	data, err := os.ReadFile(cache)
	if err != nil {
		at := fmt.Sprintf("(around:%.0f,%f,%f)", meters, lat, lng)
		q := `[out:json][timeout:120];(way[highway~"^(motorway|trunk|primary|secondary|tertiary|unclassified|residential|living_street|pedestrian)$"]` + at +
			`;way[railway~"^(rail|light_rail)$"][service!~"."]` + at + `;way[waterway~"^(river|canal)$"]` + at + `;way[natural=coastline]` + at +
			`;wr[natural=water]` + at + `;wr[leisure~"^(park|golf_course|nature_reserve)$"]` + at + `;wr[landuse=cemetery]` + at + `;);out tags geom;`
		req, err := http.NewRequest("POST", "https://overpass-api.de/api/interpreter", strings.NewReader(url.Values{"data": {q}}.Encode()))
		if err != nil {
			return nil, err
		}
		req.Header.Set("Content-Type", "application/x-www-form-urlencoded")
		req.Header.Set("User-Agent", "landmark-import/0.1")
		res, err := (&http.Client{Timeout: 150 * time.Second}).Do(req)
		if err != nil {
			return nil, err
		}
		defer res.Body.Close()
		if data, err = io.ReadAll(res.Body); err != nil {
			return nil, err
		}
		if res.StatusCode != 200 {
			return nil, fmt.Errorf("overpass: %s", res.Status)
		}
	}
	var out struct {
		Elements []element
		Remark   string
	}
	if err := json.Unmarshal(data, &out); err != nil {
		return nil, err
	}
	if out.Remark != "" {
		return nil, fmt.Errorf("overpass: %s", out.Remark)
	}
	return out.Elements, os.WriteFile(cache, data, 0o644)
}

type flat struct{ lat, lng, kx, ky float64 }

func flatten(lat, lng float64) flat {
	return flat{lat, lng, 111320 * math.Cos(lat*math.Pi/180), 110574}
}
func (f flat) wkt(line []lonlat) string {
	var b strings.Builder
	for i, p := range line {
		if i > 0 {
			b.WriteByte(',')
		}
		fmt.Fprintf(&b, "%.1f %.1f", (p.Lon-f.lng)*f.kx, (p.Lat-f.lat)*f.ky)
	}
	return b.String()
}
func (f flat) back(p zoning.Point) [2]float64 {
	return [2]float64{f.lng + p.X/f.kx, f.lat + p.Y/f.ky}
}

// split cuts the land along every line and measures the faces in between.
func split(ctx context.Context, db *pgx.Conn, f flat, elements []element, meters float64) ([]zoning.Face, zoning.Costs, error) {
	var lines, water []string
	var costs []float64
	for _, e := range elements {
		c, ok := e.cost()
		if !ok {
			continue
		}
		parts := [][]lonlat{e.Geom}
		for _, m := range e.Members {
			parts = append(parts, m.Geom)
		}
		var rings []string
		for _, p := range parts {
			if len(p) < 2 {
				continue
			}
			lines = append(lines, "LINESTRING("+f.wkt(p)+")")
			costs = append(costs, c)
			rings = append(rings, "("+f.wkt(p)+")")
		}
		if e.Tags["natural"] == "water" && len(rings) > 0 {
			water = append(water, "MULTILINESTRING("+strings.Join(rings, ",")+")")
		}
	}
	tx, err := db.Begin(ctx)
	if err != nil {
		return nil, nil, err
	}
	defer tx.Rollback(ctx) // only temporary tables
	for _, step := range []struct {
		sql  string
		args []any
	}{
		{`CREATE TEMP TABLE line ON COMMIT DROP AS SELECT ST_GeomFromText(g) g, c FROM unnest($1::text[], $2::float8[]) t(g, c)`, []any{lines, costs}},
		{`CREATE INDEX ON line USING gist (g)`, nil},
		{`CREATE TEMP TABLE water ON COMMIT DROP AS SELECT ST_BuildArea(ST_Node(ST_GeomFromText(g))) g FROM unnest($1::text[]) t(g)`, []any{water}},
		{`CREATE TEMP TABLE edge ON COMMIT DROP AS WITH disc AS (SELECT ST_Buffer('POINT(0 0)'::geometry, $1::float8, 32) d)
			SELECT (ST_Dump(ST_UnaryUnion(ST_Collect(g), 0.1))).geom g FROM (
				SELECT ST_Intersection(g, d) g FROM line, disc WHERE ST_Intersects(g, d) UNION ALL SELECT ST_Boundary(d) FROM disc) x`, []any{meters}},
	} {
		if _, err := tx.Exec(ctx, step.sql, step.args...); err != nil {
			return nil, nil, err
		}
	}
	out := zoning.Costs{}
	rows, err := tx.Query(ctx, `SELECT ST_AsGeoJSON(e.g, 3), (SELECT min(c) FROM line l WHERE ST_DWithin(l.g, ST_LineInterpolatePoint(e.g, 0.5), 0.3)) FROM edge e WHERE ST_GeometryType(e.g) = 'ST_LineString'`)
	if err != nil {
		return nil, nil, err
	}
	for rows.Next() {
		var g string
		var c *float64
		if err := rows.Scan(&g, &c); err != nil {
			return nil, nil, err
		}
		var line struct{ Coordinates [][2]float64 }
		if err := json.Unmarshal([]byte(g), &line); err != nil {
			return nil, nil, err
		}
		for i := 1; c != nil && i < len(line.Coordinates); i++ {
			a, b := line.Coordinates[i-1], line.Coordinates[i]
			out.Set(zoning.Point{X: a[0], Y: a[1]}, zoning.Point{X: b[0], Y: b[1]}, *c)
		}
	}
	if err := rows.Err(); err != nil {
		return nil, nil, err
	}
	rows, err = tx.Query(ctx, `SELECT ST_AsGeoJSON(g, 3), ST_Area(g), EXISTS (SELECT 1 FROM water w WHERE ST_Intersects(w.g, ST_PointOnSurface(f.g)))
		FROM (SELECT (ST_Dump(ST_Polygonize(g))).geom g FROM edge) f ORDER BY ST_XMin(g), ST_YMin(g), ST_Area(g)`)
	if err != nil {
		return nil, nil, err
	}
	var faces []zoning.Face
	for rows.Next() {
		var g string
		var face zoning.Face
		var wet bool
		if err := rows.Scan(&g, &face.Size, &wet); err != nil {
			return nil, nil, err
		}
		if wet {
			face.Size *= waterSize
		}
		var poly struct{ Coordinates [][][2]float64 }
		if err := json.Unmarshal([]byte(g), &poly); err != nil {
			return nil, nil, err
		}
		for _, r := range poly.Coordinates {
			ring := make([]zoning.Point, len(r))
			for i, p := range r {
				ring[i] = zoning.Point{X: p[0], Y: p[1]}
			}
			face.Rings = append(face.Rings, ring)
		}
		faces = append(faces, face)
	}
	return faces, out, rows.Err()
}

func main() {
	name := flag.String("name", "", "place name")
	lat := flag.Float64("lat", 0, "center latitude")
	lng := flag.Float64("lng", 0, "center longitude")
	meters := flag.Float64("meters", 3200, "how far to look; zones cut off by the edge are dropped")
	target := flag.Float64("km2", .75, "zone size in square kilometers")
	cache := flag.String("cache", "", "file to keep the map data in")
	out := flag.String("out", "", "GeoJSON file to write")
	flag.Float64Var(&zoning.SizeWeight, "equal", zoning.SizeWeight, "how much equal sizes matter against good borders")
	flag.Parse()
	if err := run(*name, *lat, *lng, *meters, *target*1e6, *cache, *out); err != nil {
		log.Fatal(err)
	}
}

func run(name string, lat, lng, meters, target float64, cache, out string) error {
	if name == "" || cache == "" || out == "" {
		return fmt.Errorf("-name, -cache and -out are required")
	}
	elements, err := fetch(cache, lat, lng, meters)
	if err != nil {
		return err
	}
	ctx := context.Background()
	dbURL := os.Getenv("STRIFE_DB")
	if dbURL == "" {
		dbURL = "postgres://strife:strife@127.0.0.1:5433/strife"
	}
	db, err := pgx.Connect(ctx, dbURL)
	if err != nil {
		return err
	}
	defer db.Close(ctx)
	f, start := flatten(lat, lng), time.Now()
	faces, costs, err := split(ctx, db, f, elements, meters)
	if err != nil {
		return err
	}
	cut := time.Since(start)
	zones := zoning.Divide(faces, costs, target, 4_000_000)

	size, rim := map[int]float64{}, map[int]bool{}
	pieces := map[int][][][][2]float64{}
	for i, z := range zones {
		size[z] += faces[i].Size
		var poly [][][2]float64
		for _, r := range faces[i].Rings {
			ring := make([][2]float64, len(r))
			for j, p := range r {
				rim[z] = rim[z] || math.Hypot(p.X, p.Y) > meters*.99
				ring[j] = f.back(p)
			}
			poly = append(poly, ring)
		}
		pieces[z] = append(pieces[z], poly)
	}
	var features []any
	var sizes []float64
	for z := range len(size) {
		if rim[z] {
			continue
		}
		data, err := json.Marshal(map[string]any{"type": "MultiPolygon", "coordinates": pieces[z]})
		if err != nil {
			return err
		}
		// Rounding leaves pinholes, which are filled in.
		var g string
		var filled float64
		if err := db.QueryRow(ctx, `WITH u AS (SELECT (ST_Dump(ST_UnaryUnion(ST_Collect(d.geom), 0.0000001))).geom g FROM ST_Dump(ST_GeomFromGeoJSON($1)) d)
			SELECT ST_AsGeoJSON(ST_MakePolygon(ST_ExteriorRing(g))), (ST_Area(ST_MakePolygon(ST_ExteriorRing(g))) - ST_Area(g)) / ST_Area(g) FROM u ORDER BY ST_Area(g) DESC LIMIT 1`, string(data)).Scan(&g, &filled); err != nil {
			return err
		}
		if filled > .02 {
			return fmt.Errorf("zone %d has a real hole in it, %.0f%% of its size", z, 100*filled)
		}
		sizes = append(sizes, size[z]/1e6)
		features = append(features, map[string]any{"type": "Feature", "properties": map[string]any{"zone": z, "km2": size[z] / 1e6}, "geometry": json.RawMessage(g)})
	}
	if len(sizes) == 0 {
		return fmt.Errorf("no whole zones; look further with -meters")
	}
	sort.Float64s(sizes)
	fmt.Printf("%s: %d faces, %d whole zones, km2 min %.2f median %.2f max %.2f; cut %.1fs, group %.1fs\n", name, len(faces), len(sizes),
		sizes[0], sizes[len(sizes)/2], sizes[len(sizes)-1], cut.Seconds(), (time.Since(start) - cut).Seconds())
	data, err := json.Marshal(map[string]any{"type": "FeatureCollection", "features": features})
	if err != nil {
		return err
	}
	return os.WriteFile(out, data, 0o644)
}
