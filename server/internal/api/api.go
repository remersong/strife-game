// Package api is the HTTP and WebSocket interface used by the game client.
package api

import (
	"context"
	"crypto/subtle"
	"encoding/json"
	"errors"
	"log/slog"
	"net/http"
	"strconv"
	"strings"
	"time"

	"github.com/coder/websocket"

	"strife/server/internal/game"
	"strife/server/internal/live"
	"strife/server/internal/rules"
)

type Server struct {
	Game *game.Game
	Hub  *live.Hub
	// Dev enables signing in as anyone. Never set it in production.
	Dev bool
	// DevKey, if set, must be sent to use the development sign-in.
	DevKey string
}

// problems maps errors a player can cause to a status and a stable code.
var problems = []struct {
	err    error
	status int
	code   string
}{
	{game.ErrSession, 401, "not_signed_in"},
	{game.ErrHandle, 400, "bad_handle"},
	{game.ErrTeamName, 400, "bad_team_name"},
	{game.ErrNameTaken, 409, "name_taken"},
	{game.ErrHasTeam, 409, "has_team"},
	{game.ErrNoTeam, 409, "no_team"},
	{game.ErrJoinCode, 404, "bad_join_code"},
	{game.ErrRequest, 400, "bad_request"},
	{game.ErrPosition, 400, "bad_position"},
	{game.ErrTooFast, 409, "too_fast"},
	{game.ErrAbsent, 409, "teammate_absent"},
	{rules.ErrUnknown, 404, "not_found"},
	{rules.ErrTeamFull, 409, "team_full"},
	{rules.ErrNotRunning, 409, "round_not_running"},
	{rules.ErrClosed, 409, "closed_hours"},
	{rules.ErrZoneClosed, 409, "area_closed"},
	{rules.ErrTooFar, 409, "too_far"},
	{rules.ErrAmount, 409, "bad_amount"},
	{rules.ErrNotOwner, 409, "not_owner"},
	{rules.ErrOwnSite, 409, "own_site"},
	{rules.ErrCrateDone, 409, "crate_claimed"},
	{rules.ErrCarryFull, 409, "carry_full"},
	{rules.ErrTeammate, 409, "not_teammate"},
}

func reply(w http.ResponseWriter, status int, v any) {
	w.Header().Set("Content-Type", "application/json")
	w.WriteHeader(status)
	json.NewEncoder(w).Encode(v)
}

type problem struct {
	Error   string `json:"error"`
	Message string `json:"message"`
}

func fail(w http.ResponseWriter, r *http.Request, err error) {
	for _, p := range problems {
		if errors.Is(err, p.err) {
			reply(w, p.status, problem{p.code, p.err.Error()})
			return
		}
	}
	slog.Error("request failed", "path", r.URL.Path, "err", err)
	reply(w, 500, problem{"internal", "something went wrong"})
}

func read(w http.ResponseWriter, r *http.Request, v any) error {
	d := json.NewDecoder(http.MaxBytesReader(w, r.Body, 4096))
	d.DisallowUnknownFields()
	if d.Decode(v) != nil {
		return game.ErrRequest
	}
	return nil
}

func (s *Server) Handler() http.Handler {
	mux := http.NewServeMux()
	mux.HandleFunc("GET /healthz", func(w http.ResponseWriter, r *http.Request) {
		if err := s.Game.Ping(r.Context()); err != nil {
			reply(w, 503, problem{"unavailable", "database unreachable"})
			return
		}
		reply(w, 200, map[string]bool{"ok": true})
	})
	if s.Dev {
		mux.HandleFunc("POST /v1/dev/login", func(w http.ResponseWriter, r *http.Request) {
			if subtle.ConstantTimeCompare([]byte(r.Header.Get("X-Strife-Key")), []byte(s.DevKey)) != 1 {
				fail(w, r, game.ErrSession)
				return
			}
			var in struct {
				Handle string `json:"handle"`
			}
			if err := read(w, r, &in); err != nil {
				fail(w, r, err)
				return
			}
			token, err := s.Game.DevLogin(r.Context(), in.Handle)
			if err != nil {
				fail(w, r, err)
				return
			}
			reply(w, 200, map[string]string{"token": token})
		})
	}
	mux.HandleFunc("GET /v1/me", s.signedIn(func(w http.ResponseWriter, r *http.Request, a game.Account) (any, error) {
		return a, nil
	}))
	mux.HandleFunc("POST /v1/teams", s.signedIn(func(w http.ResponseWriter, r *http.Request, a game.Account) (any, error) {
		var in struct {
			Name string `json:"name"`
		}
		if err := read(w, r, &in); err != nil {
			return nil, err
		}
		id, err := s.Game.CreateTeam(r.Context(), a.ID, in.Name)
		return map[string]string{"id": id}, err
	}))
	mux.HandleFunc("POST /v1/teams/join", s.signedIn(func(w http.ResponseWriter, r *http.Request, a game.Account) (any, error) {
		var in struct {
			Code string `json:"code"`
		}
		if err := read(w, r, &in); err != nil {
			return nil, err
		}
		id, err := s.Game.JoinTeam(r.Context(), a.ID, in.Code)
		return map[string]string{"id": id}, err
	}))
	mux.HandleFunc("GET /v1/map", s.signedIn(func(w http.ResponseWriter, r *http.Request, a game.Account) (any, error) {
		pos, err := position(r, "lat", "lng")
		if err != nil {
			return nil, err
		}
		center := pos
		if r.URL.Query().Has("center_lat") {
			if center, err = position(r, "center_lat", "center_lng"); err != nil {
				return nil, err
			}
		}
		areas, err := s.Game.Map(r.Context(), a.ID, pos, center)
		return map[string]any{"areas": areas}, err
	}))
	mux.HandleFunc("POST /v1/actions", s.signedIn(func(w http.ResponseWriter, r *http.Request, a game.Account) (any, error) {
		var in game.Action
		if err := read(w, r, &in); err != nil {
			return nil, err
		}
		return s.Game.Act(r.Context(), a.ID, in)
	}))
	mux.HandleFunc("GET /v1/areas/{id}/scores", s.signedIn(func(w http.ResponseWriter, r *http.Request, a game.Account) (any, error) {
		id, err := strconv.ParseInt(r.PathValue("id"), 10, 64)
		if err != nil {
			return nil, game.ErrRequest
		}
		number := 0
		if q := r.URL.Query().Get("round"); q != "" {
			if number, err = strconv.Atoi(q); err != nil || number < 1 {
				return nil, game.ErrRequest
			}
		}
		number, scores, err := s.Game.Scores(r.Context(), id, number)
		return map[string]any{"round": number, "scores": scores}, err
	}))
	mux.HandleFunc("GET /v1/areas/{id}/live", s.live)
	return mux
}

func position(r *http.Request, lat, lng string) (rules.LatLng, error) {
	a, err1 := strconv.ParseFloat(r.URL.Query().Get(lat), 64)
	b, err2 := strconv.ParseFloat(r.URL.Query().Get(lng), 64)
	if err1 != nil || err2 != nil {
		return rules.LatLng{}, game.ErrPosition
	}
	return rules.LatLng{Lat: a, Lng: b}, nil
}

func (s *Server) account(r *http.Request) (game.Account, error) {
	token, ok := strings.CutPrefix(r.Header.Get("Authorization"), "Bearer ")
	if !ok {
		return game.Account{}, game.ErrSession
	}
	return s.Game.Authenticate(r.Context(), token)
}

func (s *Server) signedIn(f func(http.ResponseWriter, *http.Request, game.Account) (any, error)) http.HandlerFunc {
	return func(w http.ResponseWriter, r *http.Request) {
		ctx, cancel := context.WithTimeout(r.Context(), 10*time.Second)
		defer cancel()
		r = r.WithContext(ctx)
		a, err := s.account(r)
		if err != nil {
			fail(w, r, err)
			return
		}
		out, err := f(w, r, a)
		if err != nil {
			fail(w, r, err)
			return
		}
		reply(w, 200, out)
	}
}

// live streams an area's captures, and attacks on the player's own team.
func (s *Server) live(w http.ResponseWriter, r *http.Request) {
	a, err := s.account(r)
	if err != nil {
		fail(w, r, err)
		return
	}
	id, err := strconv.ParseInt(r.PathValue("id"), 10, 64)
	if err != nil {
		fail(w, r, game.ErrRequest)
		return
	}
	conn, err := websocket.Accept(w, r, nil)
	if err != nil {
		return // Accept has already replied
	}
	defer conn.CloseNow()
	channels := []string{game.AreaChannel(id)}
	if a.Team != "" {
		channels = append(channels, game.TeamChannel(a.Team))
	}
	client, err := s.Hub.Join(r.Context(), channels...)
	if err != nil {
		slog.Error("live join failed", "err", err)
		conn.Close(websocket.StatusTryAgainLater, "try again")
		return
	}
	defer s.Hub.Leave(client)
	ctx := conn.CloseRead(r.Context()) // clients only listen
	ping := time.NewTicker(30 * time.Second)
	defer ping.Stop()
	for {
		step, cancel := context.WithTimeout(ctx, 10*time.Second)
		select {
		case <-ctx.Done():
			cancel()
			return
		case msg, ok := <-client.C:
			if !ok {
				cancel()
				conn.Close(websocket.StatusTryAgainLater, "fell behind")
				return
			}
			err = conn.Write(step, websocket.MessageText, msg)
		case <-ping.C:
			err = conn.Ping(step)
		}
		cancel()
		if err != nil {
			return
		}
	}
}
