package game

import (
	"context"
	"crypto/rand"
	"crypto/sha256"
	"encoding/base64"
	"errors"
	"regexp"
	"strings"
	"time"
	"unicode/utf8"

	"github.com/jackc/pgx/v5"
	"github.com/jackc/pgx/v5/pgconn"

	"strife/server/internal/rules"
)

var (
	ErrSession   = errors.New("not signed in")
	ErrHandle    = errors.New("handles are 3 to 20 letters, digits or underscores")
	ErrTeamName  = errors.New("team names are 3 to 24 characters")
	ErrNameTaken = errors.New("that name is taken")
	ErrHasTeam   = errors.New("already on a team")
	ErrNoTeam    = errors.New("join a team first")
	ErrJoinCode  = errors.New("no team has that code")
)

const sessionLife = 90 * 24 * time.Hour

var handlePattern = regexp.MustCompile(`^[A-Za-z0-9_]{3,20}$`)

type Account struct {
	ID       string `json:"id"`
	Handle   string `json:"handle"`
	Team     string `json:"team,omitempty"`
	TeamName string `json:"team_name,omitempty"`
	Color    int    `json:"color"`
	JoinCode string `json:"join_code,omitempty"`
}

func taken(err error) bool {
	var pg *pgconn.PgError
	return errors.As(err, &pg) && pg.Code == "23505" // unique_violation
}

// DevLogin signs in as any handle, creating it if needed. It proves nothing
// about who is asking, so it must never be reachable in production.
func (g *Game) DevLogin(ctx context.Context, handle string) (token string, err error) {
	if !handlePattern.MatchString(handle) {
		return "", ErrHandle
	}
	raw := make([]byte, 32)
	rand.Read(raw)
	token = base64.RawURLEncoding.EncodeToString(raw)
	hash := sha256.Sum256([]byte(token))
	err = g.tx(ctx, func(tx pgx.Tx) error {
		var id string
		if err := tx.QueryRow(ctx, `
			INSERT INTO accounts (handle) VALUES ($1)
			ON CONFLICT (lower(handle)) DO UPDATE SET handle = accounts.handle RETURNING id`, handle).Scan(&id); err != nil {
			return err
		}
		_, err := tx.Exec(ctx, `INSERT INTO sessions VALUES ($1, $2, now() + $3)`, hash[:], id, sessionLife)
		return err
	})
	return token, err
}

// Authenticate returns the account a session token belongs to.
func (g *Game) Authenticate(ctx context.Context, token string) (Account, error) {
	hash := sha256.Sum256([]byte(token))
	var a Account
	err := g.db.QueryRow(ctx, `
		SELECT a.id, a.handle, coalesce(t.id::text, ''), coalesce(t.name, ''), coalesce(t.color, 0), coalesce(t.join_code, '')
		FROM sessions s JOIN accounts a ON a.id = s.account_id LEFT JOIN teams t ON t.id = a.team_id
		WHERE s.token_hash = $1 AND s.expires_at > now()`, hash[:]).
		Scan(&a.ID, &a.Handle, &a.Team, &a.TeamName, &a.Color, &a.JoinCode)
	if errors.Is(err, pgx.ErrNoRows) {
		return a, ErrSession
	}
	return a, err
}

// lockTeamless locks an account and checks that it has no team yet.
func lockTeamless(ctx context.Context, tx pgx.Tx, account string) error {
	var has bool
	err := tx.QueryRow(ctx, `SELECT team_id IS NOT NULL FROM accounts WHERE id = $1 FOR UPDATE`, account).Scan(&has)
	if err == nil && has {
		return ErrHasTeam
	}
	return err
}

func (g *Game) CreateTeam(ctx context.Context, account, name string) (id string, err error) {
	name = strings.Join(strings.Fields(name), " ")
	if n := utf8.RuneCountInString(name); n < 3 || n > 24 {
		return "", ErrTeamName
	}
	err = g.tx(ctx, func(tx pgx.Tx) error {
		if err := lockTeamless(ctx, tx, account); err != nil {
			return err
		}
		if err := tx.QueryRow(ctx, `
			INSERT INTO teams (name, join_code, color) VALUES ($1, $2, (
				-- The color fewest teams have.
				SELECT c FROM generate_series(0, 7) c LEFT JOIN teams t ON t.color = c GROUP BY c ORDER BY count(t.id), c LIMIT 1))
			RETURNING id`,
			name, rand.Text()[:10]).Scan(&id); err != nil {
			return err
		}
		_, err := tx.Exec(ctx, `UPDATE accounts SET team_id = $2 WHERE id = $1`, account, id)
		return err
	})
	if taken(err) {
		err = ErrNameTaken
	}
	return id, err
}

func (g *Game) JoinTeam(ctx context.Context, account, code string) (id string, err error) {
	err = g.tx(ctx, func(tx pgx.Tx) error {
		if err := lockTeamless(ctx, tx, account); err != nil {
			return err
		}
		// Locking the team makes simultaneous joins take turns.
		err := tx.QueryRow(ctx, `SELECT id FROM teams WHERE join_code = $1 FOR NO KEY UPDATE`,
			strings.ToUpper(strings.TrimSpace(code))).Scan(&id)
		if errors.Is(err, pgx.ErrNoRows) {
			return ErrJoinCode
		}
		if err != nil {
			return err
		}
		var members int
		if err := tx.QueryRow(ctx, `SELECT count(*) FROM accounts WHERE team_id = $1`, id).Scan(&members); err != nil {
			return err
		}
		if members >= g.Rules.TeamMax {
			return rules.ErrTeamFull
		}
		_, err = tx.Exec(ctx, `UPDATE accounts SET team_id = $2 WHERE id = $1`, account, id)
		return err
	})
	return id, err
}
