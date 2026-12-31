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
		{"default, per-player", with(func(c *rules.Config) { c.PerPlayer = true })},
		{"default, no caps", with(func(c *rules.Config) { c.BlockCap, c.CityCap = 0, 0 })},
		{"default, inherit", with(func(c *rules.Config) { c.CaptorInherits = true })},
		{"default, carry 600", with(func(c *rules.Config) { c.CarryCap = 600 })},
		{"default, city 500", with(func(c *rules.Config) { c.NeutralCity = 500 })},
		{"default, crates of 10", with(func(c *rules.Config) { c.CrateTroops = 10 })},
		{"default, block cap 100", with(func(c *rules.Config) { c.BlockCap = 100 })},
	}
	out := tabwriter.NewWriter(os.Stdout, 0, 0, 2, ' ', tabwriter.AlignRight)
	fmt.Fprintln(out, "rules\t1st city h\tcities held\ttop share\tcity flips\tblock flips/day\tlate flips\thad day3 leader\tand it won\tidle\tacts\tkm/day\tgarrison\tcities/player: solo\t5\t10\t")
	for _, v := range variants {
		m, err := average(v.cfg, *rounds)
		if err != nil {
			log.Fatal(err)
		}
		fmt.Fprintf(out, "%s\t%.0f\t%.0f%%\t%.0f%%\t%.1f\t%.2f\t%.0f%%\t%.0f%%\t%.0f%%\t%.0f%%\t%.1f\t%.1f\t%.0f\t%.2f\t%.2f\t%.2f\t\n",
			v.name, m.FirstCity, 100*m.CitiesHeld, 100*m.TopShare, m.CityFlips, m.BlockFlips, 100*m.LateFlips,
			100*m.led, 100*m.leaderWins, 100*m.IdleSessions, m.Actions, m.KmPerDay, m.MeanGarrison,
			m.CitiesBySize[1]/2, m.CitiesBySize[5]/5, m.CitiesBySize[10]/10) // the town has two solo players
	}
	out.Flush()
}

type summary struct {
	sim.Result
	led, leaderWins float64
}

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
	s := summary{Result: sim.Result{CitiesBySize: map[int]float64{}}}
	n := float64(rounds)
	led, won := 0., 0.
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
		for size, c := range r.CitiesBySize {
			s.CitiesBySize[size] += c / n
		}
		if r.HadDay3Leader {
			led++
		}
		if r.Day3LeaderWon {
			won++
		}
	}
	s.led = led / n
	if led > 0 {
		s.leaderWins = won / led
	}
	return s, nil
}
