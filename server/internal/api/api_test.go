package api

import (
	"bytes"
	"context"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"os"
	"strings"
	"testing"
	"time"

	"github.com/coder/websocket"
	"github.com/redis/go-redis/v9"

	"strife/server/internal/game"
	"strife/server/internal/live"
	"strife/server/internal/rules"
	"strife/server/internal/testdb"
)

// start runs one server process's worth of the stack.
func start(t *testing.T, url string, dev bool) (*httptest.Server, *game.Game) {
	t.Helper()
	ctx, cancel := context.WithCancel(context.Background())
	t.Cleanup(cancel)
	g, err := game.Open(ctx, url)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(g.Close)
	addr := os.Getenv("STRIFE_TEST_REDIS")
	if addr == "" {
		addr = "127.0.0.1:6380"
	}
	rdb := redis.NewClient(&redis.Options{Addr: addr})
	t.Cleanup(func() { rdb.Close() })
	hub := live.New(ctx, rdb)
	g.Publish = func(ctx context.Context, ch string, u game.Update) { hub.Publish(ctx, ch, u) }
	srv := httptest.NewServer((&Server{Game: g, Hub: hub, Dev: dev}).Handler())
	t.Cleanup(srv.Close)
	return srv, g
}

func call(t *testing.T, srv *httptest.Server, token, method, path string, body any, want int) map[string]any {
	t.Helper()
	data, _ := json.Marshal(body)
	req, _ := http.NewRequest(method, srv.URL+path, bytes.NewReader(data))
	req.Header.Set("Authorization", "Bearer "+token)
	res, err := http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	defer res.Body.Close()
	var out map[string]any
	json.NewDecoder(res.Body).Decode(&out)
	if res.StatusCode != want {
		t.Fatalf("%s %s: status %d, want %d: %v", method, path, res.StatusCode, want, out)
	}
	return out
}

// Two servers share the databases; a capture on one reaches a player on the other.
func TestPlayAcrossTwoServers(t *testing.T) {
	ctx, cancel := context.WithTimeout(context.Background(), 30*time.Second)
	defer cancel()
	url := testdb.New(t)
	one, g := start(t, url, true)
	two, _ := start(t, url, true)

	g.Rules.OpenHour, g.Rules.CloseHour = 0, 0
	g.Rules.NeutralBlock = 5
	spot := rules.LatLng{Lat: 42.3626, Lng: -71.3614}
	area, err := g.NewArea(ctx, "Test", "UTC", spot, 1000, time.Now().Add(-time.Hour))
	if err != nil {
		t.Fatal(err)
	}
	const r = .01
	if _, err := g.AddZone(ctx, area, []rules.LatLng{{Lat: spot.Lat - r, Lng: spot.Lng - r}, {Lat: spot.Lat - r, Lng: spot.Lng + r},
		{Lat: spot.Lat + r, Lng: spot.Lng + r}, {Lat: spot.Lat + r, Lng: spot.Lng - r}}); err != nil {
		t.Fatal(err)
	}
	block, err := g.AddSite(ctx, area, rules.Block, "Block", spot)
	if err != nil {
		t.Fatal(err)
	}
	if err := g.SetAreaOpen(ctx, area, true); err != nil {
		t.Fatal(err)
	}

	red := call(t, one, "", "POST", "/v1/dev/login", map[string]string{"handle": "red"}, 200)["token"].(string)
	blue := call(t, two, "", "POST", "/v1/dev/login", map[string]string{"handle": "blue"}, 200)["token"].(string)
	call(t, one, "wrong", "GET", "/v1/me", nil, 401)
	call(t, one, red, "POST", "/v1/teams", map[string]string{"name": "x"}, 400)
	team := call(t, one, red, "POST", "/v1/teams", map[string]string{"name": "Red Team"}, 200)["id"]

	ws, _, err := websocket.Dial(ctx, strings.Replace(two.URL, "http", "ws", 1)+"/v1/areas/1/live",
		&websocket.DialOptions{HTTPHeader: http.Header{"Authorization": {"Bearer " + blue}}})
	if err != nil {
		t.Fatal(err)
	}
	defer ws.CloseNow()
	next := func() string {
		t.Helper()
		_, msg, err := ws.Read(ctx)
		if err != nil {
			t.Fatal(err)
		}
		return string(msg)
	}
	if msg := next(); msg != string(live.Resync) {
		t.Fatalf("first message: %s", msg)
	}

	view := call(t, one, red, "GET", "/v1/map?lat=42.3626&lng=-71.3614", nil, 200)
	crates := view["areas"].([]any)[0].(map[string]any)["crates"].([]any)
	act := func(req string, body map[string]any, want int) map[string]any {
		t.Helper()
		body["request_id"], body["lat"], body["lng"] = "00000000-0000-4000-8000-00000000000"+req, spot.Lat, spot.Lng
		return call(t, one, red, "POST", "/v1/actions", body, want)
	}
	act("1", map[string]any{"kind": "claim", "crate": crates[0].(map[string]any)["id"]}, 200)
	if e := act("2", map[string]any{"kind": "collect", "site": block, "troops": 1}, 409); e["error"] != "not_owner" {
		t.Fatalf("got %v", e)
	}
	act("3", map[string]any{"kind": "attack", "site": block, "troops": 20}, 200)

	msg := next()
	if !strings.Contains(msg, `"captured"`) || !strings.Contains(msg, team.(string)) {
		t.Fatalf("capture message: %s", msg)
	}
	if strings.Contains(msg, "garrison") || strings.Contains(msg, "troops") {
		t.Fatalf("live update leaks troop counts: %s", msg)
	}
	call(t, one, red, "GET", "/v1/areas/1/scores", nil, 200)
	call(t, one, red, "GET", "/v1/areas/99/scores", nil, 409)
}

func TestDevLoginIsOffByDefault(t *testing.T) {
	srv, _ := start(t, testdb.New(t), false)
	res, err := http.Post(srv.URL+"/v1/dev/login", "application/json", strings.NewReader(`{"handle":"anyone"}`))
	if err != nil {
		t.Fatal(err)
	}
	res.Body.Close()
	if res.StatusCode != 404 {
		t.Fatalf("status %d, want 404", res.StatusCode)
	}
}

func TestDevLoginNeedsItsKey(t *testing.T) {
	h := (&Server{Dev: true, DevKey: "right"}).Handler()
	for _, key := range []string{"", "wrong"} {
		r := httptest.NewRequest("POST", "/v1/dev/login", strings.NewReader(`{"handle":"anyone"}`))
		r.Header.Set("X-Strife-Key", key)
		w := httptest.NewRecorder()
		h.ServeHTTP(w, r)
		if w.Code != 401 {
			t.Fatalf("key %q: status %d, want 401", key, w.Code)
		}
	}
}
