// Command sim compares rule sets over many simulated rounds.
package main

import (
	"flag"
	"fmt"
	"log"
	"os"
	"runtime"
	"sync"
	"text/tabwriter"

	"strife/server/internal/rules"
	"strife/server/internal/sim"
)

type variant struct {
	name string
	cfg  rules.Config
}

func with(edit func(*rules.Config)) rules.Config {
	c := rules.Default()
	edit(&c)
	return c
}

func main() {
	rounds := flag.Int("rounds", 300, "rounds to simulate per rule set")
	flag.Parse()
	if *rounds < 1 {
		log.Fatal("-rounds must be at least 1")
	}
	variants := []variant{
		{"original", rules.Original()},
		{"default", rules.Default()},
		{"default, all visible", with(func(c *rules.Config) { c.ScoutMeters = 0 })},
		{"default, end only", with(func(c *rules.Config) { c.HoldPoints = 0 })},
		{"default, no end bonus", with(func(c *rules.Config) { c.EndPoints = 0 })},
		{"default, final day x2", with(func(c *rules.Config) { c.FinalDayX = 2 })},
		{"default, final day x1", with(func(c *rules.Config) { c.FinalDayX = 1 })},
		{"default, final day x4", with(func(c *rules.Config) { c.FinalDayX = 4 })},
		{"default, final day x6", with(func(c *rules.Config) { c.FinalDayX = 6 })},
		{"default, no caps", with(func(c *rules.Config) { c.BlockCap, c.CityCap = 0, 0 })},
		{"default, block cap 200", with(func(c *rules.Config) { c.BlockCap = 200 })},
		{"default, per-player", with(func(c *rules.Config) { c.PerPlayer = true })},
		{"default, inherit", with(func(c *rules.Config) { c.CaptorInherits = true })},
	}
	out := tabwriter.NewWriter(os.Stdout, 0, 0, 2, ' ', tabwriter.AlignRight)
	fmt.Fprintln(out, "rules\t1st city h\tcities held\ttop share\tcity flips\tblock flips/day\tday3 leader wins\tlast day\tlast hour\tidle\tacts\tkm/day\tgarrison\tpoints/player: solo\t5\t10\t")
	for _, v := range variants {
		m, err := average(v.cfg, *rounds)
		if err != nil {
			log.Fatal(err)
		}
		fmt.Fprintf(out, "%s\t%.0f\t%.0f%%\t%.0f%%\t%.1f\t%.2f\t%.0f%%\t%.0f%%\t%.0f%%\t%.0f%%\t%.1f\t%.1f\t%.0f\t%.1f%%\t%.1f%%\t%.1f%%\t\n",
			v.name, m.FirstCity, 100*m.CitiesHeld, 100*m.TopShare, m.CityFlips, m.BlockFlips,
			100*m.day3.rate(), 100*m.lastDay.rate(), 100*m.lastHour.rate(),
			100*m.IdleSessions, m.Actions, m.KmPerDay, m.MeanGarrison,
			100*m.PointsBySize[1]/2, 100*m.PointsBySize[5]/5, 100*m.PointsBySize[10]/10) // the town has two solo players
	}
	out.Flush()
}

type summary struct {
	sim.Result
	day3, lastDay, lastHour tally
}

// tally is how often a leader at some moment went on to win.
type tally struct{ led, won int }

func (t *tally) add(l sim.Lead) {
	if l.Exists {
		t.led++
	}
	if l.Won {
		t.won++
	}
}

func (t tally) rate() float64 { return float64(t.won) / float64(max(1, t.led)) }

func average(cfg rules.Config, rounds int) (summary, error) {
	results, errs := make([]sim.Result, rounds), make([]error, rounds)
	var wg sync.WaitGroup
	slots := make(chan struct{}, max(1, runtime.NumCPU()-2))
	for i := range results {
		wg.Add(1)
		slots <- struct{}{}
		go func() {
			defer func() { <-slots; wg.Done() }()
			results[i], errs[i] = sim.Run(sim.Town(cfg), int64(i+1))
		}()
	}
	wg.Wait()
	s := summary{Result: sim.Result{PointsBySize: map[int]float64{}}}
	n := float64(rounds)
	for i, r := range results {
		if errs[i] != nil {
			return s, errs[i]
		}
		s.FirstCity += r.FirstCity / n
		s.CitiesHeld += r.CitiesHeld / n
		s.TopShare += r.TopShare / n
		s.CityFlips += r.CityFlips / n
		s.BlockFlips += r.BlockFlips / n
		s.LateFlips += r.LateFlips / n
		s.IdleSessions += r.IdleSessions / n
		s.Actions += r.Actions / n
		s.KmPerDay += r.KmPerDay / n
		s.MeanGarrison += r.MeanGarrison / n
		for size, c := range r.PointsBySize {
			s.PointsBySize[size] += c / n
		}
		s.day3.add(r.Day3)
		s.lastDay.add(r.LastDay)
		s.lastHour.add(r.LastHour)
	}
	return s, nil
}
