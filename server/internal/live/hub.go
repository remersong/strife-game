// Package live fans updates out to connected players. Redis carries them
// between servers, so players on different servers see the same captures.
package live

import (
	"context"
	"encoding/json"
	"log/slog"
	"sync"
	"time"

	"github.com/redis/go-redis/v9"
)

// Resync tells a client it may have missed updates and should reload the map.
var Resync = []byte(`{"type":"resync"}`)

const buffer = 64

type Client struct {
	C        chan []byte // closed when the client falls too far behind
	channels []string
	closed   bool
}

type Hub struct {
	rdb  *redis.Client
	ps   *redis.PubSub
	mu   sync.Mutex
	subs map[string]map[*Client]bool
}

// New starts a hub that runs until ctx ends.
func New(ctx context.Context, rdb *redis.Client) *Hub {
	h := &Hub{rdb: rdb, ps: rdb.Subscribe(ctx), subs: map[string]map[*Client]bool{}}
	go h.receive(ctx)
	return h
}

// Publish sends a message to every server. Updates are hints: a lost one is
// repaired by the next map load, so failures are only logged.
func (h *Hub) Publish(ctx context.Context, channel string, msg any) {
	data, err := json.Marshal(msg)
	if err == nil {
		ctx, cancel := context.WithTimeout(context.WithoutCancel(ctx), 2*time.Second)
		defer cancel()
		err = h.rdb.Publish(ctx, channel, data).Err()
	}
	if err != nil {
		slog.Warn("publish failed", "channel", channel, "err", err)
	}
}

// Join subscribes a client. It receives Resync once Redis confirms each
// channel, so loading the map after that misses nothing.
func (h *Hub) Join(ctx context.Context, channels ...string) (*Client, error) {
	c := &Client{C: make(chan []byte, buffer), channels: channels}
	h.mu.Lock()
	defer h.mu.Unlock()
	for _, ch := range channels {
		if h.subs[ch] == nil {
			h.subs[ch] = map[*Client]bool{}
		}
		h.subs[ch][c] = true
	}
	// Subscribing again is harmless and always produces a confirmation.
	if err := h.ps.Subscribe(ctx, channels...); err != nil {
		h.drop(c)
		return nil, err
	}
	return c, nil
}

func (h *Hub) Leave(c *Client) {
	h.mu.Lock()
	defer h.mu.Unlock()
	h.drop(c)
}

func (h *Hub) drop(c *Client) {
	if c.closed {
		return
	}
	c.closed = true
	close(c.C)
	for _, ch := range c.channels {
		delete(h.subs[ch], c)
		if len(h.subs[ch]) == 0 {
			delete(h.subs, ch)
			ctx, cancel := context.WithTimeout(context.Background(), 2*time.Second)
			if err := h.ps.Unsubscribe(ctx, ch); err != nil {
				slog.Warn("unsubscribe failed", "channel", ch, "err", err)
			}
			cancel()
		}
	}
}

func (h *Hub) send(channel string, data []byte) {
	h.mu.Lock()
	defer h.mu.Unlock()
	for c := range h.subs[channel] {
		select {
		case c.C <- data:
		default:
			h.drop(c)
		}
	}
}

func (h *Hub) receive(ctx context.Context) {
	defer h.ps.Close()
	for ctx.Err() == nil {
		msg, err := h.ps.Receive(ctx) // reconnects and resubscribes by itself
		if err != nil {
			select {
			case <-ctx.Done():
			case <-time.After(200 * time.Millisecond):
			}
			continue
		}
		switch m := msg.(type) {
		case *redis.Subscription:
			if m.Kind == "subscribe" {
				h.send(m.Channel, Resync)
			}
		case *redis.Message:
			h.send(m.Channel, []byte(m.Payload))
		}
	}
}
