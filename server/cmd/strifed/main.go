// Command strifed is the Strife game server.
package main

import (
	"context"
	"errors"
	"log"
	"log/slog"
	"net"
	"net/http"
	"os"
	"os/signal"
	"syscall"
	"time"

	"github.com/redis/go-redis/v9"

	"strife/server/internal/api"
	"strife/server/internal/game"
	"strife/server/internal/live"
)

func env(name, fallback string) string {
	if v := os.Getenv(name); v != "" {
		return v
	}
	return fallback
}

func main() {
	if err := run(); err != nil {
		log.Fatal(err)
	}
}

func run() error {
	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer stop()

	g, err := game.Open(ctx, env("STRIFE_DB", "postgres://strife:strife@127.0.0.1:5433/strife"))
	if err != nil {
		return err
	}
	defer g.Close()
	opts, err := redis.ParseURL(env("STRIFE_REDIS", "redis://127.0.0.1:6380"))
	if err != nil {
		return err
	}
	rdb := redis.NewClient(opts)
	defer rdb.Close()
	if err := rdb.Ping(ctx).Err(); err != nil {
		return err
	}
	hub := live.New(ctx, rdb)
	g.Publish = func(ctx context.Context, channel string, u game.Update) { hub.Publish(ctx, channel, u) }

	s := &api.Server{Game: g, Hub: hub, Dev: os.Getenv("STRIFE_DEV") == "1", DevKey: os.Getenv("STRIFE_DEV_KEY")}
	addr := env("STRIFE_ADDR", "127.0.0.1:8090")
	if host, _, err := net.SplitHostPort(addr); err != nil {
		return err
	} else if ip := net.ParseIP(host); s.Dev && s.DevKey == "" && (ip == nil || !ip.IsLoopback()) {
		return errors.New("STRIFE_DEV lets anyone sign in as anyone, so other machines need a STRIFE_DEV_KEY")
	}
	g.AllowTeleport = s.Dev
	srv := &http.Server{
		// Local only by default. Use 0.0.0.0:8090 to test from a phone.
		Addr:              addr,
		Handler:           s.Handler(),
		ReadHeaderTimeout: 5 * time.Second,
		IdleTimeout:       2 * time.Minute,
	}
	go func() {
		<-ctx.Done()
		stop, cancel := context.WithTimeout(context.Background(), 10*time.Second)
		defer cancel()
		srv.Shutdown(stop)
	}()
	slog.Info("listening", "addr", srv.Addr, "dev", s.Dev)
	if err := srv.ListenAndServe(); !errors.Is(err, http.ErrServerClosed) {
		return err
	}
	return nil
}
