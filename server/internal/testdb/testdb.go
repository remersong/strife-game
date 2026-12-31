// Package testdb gives each test its own empty Postgres database.
package testdb

import (
	"context"
	"crypto/rand"
	"os"
	"strings"
	"testing"

	"github.com/jackc/pgx/v5"
)

const server = "postgres://strife:strife@127.0.0.1:5433/"

// New returns the URL of a fresh database, dropped when the test ends.
func New(t *testing.T) string {
	t.Helper()
	base := os.Getenv("STRIFE_TEST_DB")
	if base == "" {
		base = server
	}
	ctx := context.Background()
	admin, err := pgx.Connect(ctx, base+"postgres")
	if err != nil {
		t.Fatalf("Postgres is needed for this test; run `docker compose up -d --wait`: %v", err)
	}
	name := "test_" + strings.ToLower(rand.Text())
	if _, err := admin.Exec(ctx, "CREATE DATABASE "+name); err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() {
		if _, err := admin.Exec(ctx, "DROP DATABASE "+name+" WITH (FORCE)"); err != nil {
			t.Error(err)
		}
		admin.Close(ctx)
	})
	return base + name
}
