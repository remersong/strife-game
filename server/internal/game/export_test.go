package game

import "time"

// SetClock replaces the database clock in tests.
func (g *Game) SetClock(now func() time.Time) { g.now = now }
