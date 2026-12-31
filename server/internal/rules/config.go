package rules

import (
	"errors"
	"time"
)

// Config holds every tunable number in the game. Nothing in the engine is
// hardcoded, so the simulator can compare rule sets.
type Config struct {
	RoundLength time.Duration

	NeutralBlock int // troops guarding an unclaimed block
	NeutralCity  int // troops guarding an unclaimed city

	BlockPerHour int // troops an owned block produces per hour
	CityPerHour  int
	BlockCap     int // production pauses at this garrison; 0 means no cap
	CityCap      int
	// PerPlayer multiplies production by the owning team's size.
	PerPlayer bool
	// CaptorInherits gives the captor the defending garrison instead of the
	// attackers left over after subtraction.
	CaptorInherits bool

	CrateTroops   int           // troops each claimant receives
	CrateClaims   int           // distinct players who can claim one crate
	CrateInterval time.Duration // time between drops in each zone
	CrateMax      int           // unclaimed crates allowed per zone; 0 means no limit

	CarryCap    int           // most troops one player can carry; 0 means no limit
	CarryLife   time.Duration // how long carried troops last
	TeamMax     int
	ReachMeters float64 // how close a player must be to act

	// Actions are accepted from OpenHour up to CloseHour, local time.
	// Equal values mean the game never closes.
	OpenHour, CloseHour int
}

// Original is the rule set in the first design doc, with offense and defense
// merged into one troop pool.
func Original() Config {
	return Config{
		RoundLength:  7 * 24 * time.Hour,
		NeutralBlock: 50, NeutralCity: 10000,
		BlockPerHour: 24, CityPerHour: 24, // 2 troops every 5 minutes
		PerPlayer: true, CaptorInherits: true,
		CrateTroops: 5, CrateClaims: 10, CrateInterval: 5 * time.Minute,
		CarryLife: 4 * 24 * time.Hour, TeamMax: 10, ReachMeters: 60,
	}
}

// Default is the current recommended rule set, tuned with cmd/sim.
func Default() Config {
	return Config{
		RoundLength:  7 * 24 * time.Hour,
		NeutralBlock: 50, NeutralCity: 300,
		BlockPerHour: 15, CityPerHour: 10,
		BlockCap: 200, CityCap: 1000,
		CrateTroops: 20, CrateClaims: 10, CrateInterval: time.Hour, CrateMax: 3,
		CarryLife: 4 * 24 * time.Hour, TeamMax: 10, ReachMeters: 60,
		OpenHour: 7, CloseHour: 22,
	}
}

func (c Config) Validate() error {
	switch {
	case c.RoundLength <= 0, c.CarryLife <= 0, c.CrateInterval <= 0:
		return errors.New("rules: durations must be positive")
	case c.NeutralBlock < 0, c.NeutralCity < 0, c.BlockPerHour < 0, c.CityPerHour < 0,
		c.BlockCap < 0, c.CityCap < 0, c.CrateMax < 0, c.CarryCap < 0:
		return errors.New("rules: troop numbers cannot be negative")
	case c.CrateTroops <= 0, c.CrateClaims <= 0, c.TeamMax <= 0, c.ReachMeters <= 0:
		return errors.New("rules: crate, team and reach values must be positive")
	case c.OpenHour < 0, c.CloseHour > 24, c.OpenHour > c.CloseHour:
		return errors.New("rules: opening hours must satisfy 0 <= open <= close <= 24")
	}
	return nil
}
