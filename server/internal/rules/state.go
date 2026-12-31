package rules

import "time"

// The Import and Export functions let a server run one action against just the
// rows involved: load a few records into an empty World, act, write them back.

// SiteState is the stored form of a site.
type SiteState struct {
	ID     SiteID
	Zone   ZoneID
	Kind   Kind
	Loc    LatLng
	Owner  TeamID
	Troops int
	AsOf   time.Time // Troops is the garrison at this moment
	Since  time.Time // when Owner took the site
}

// Carried is a group of carried troops that expire together.
type Carried struct {
	Troops  int
	Expires time.Time
}

func (w *World) ImportSite(s SiteState) error {
	if err := w.AddSite(s.ID, s.Zone, s.Kind, s.Loc); err != nil {
		return err
	}
	site := w.sites[s.ID]
	site.Owner, site.Troops, site.asOf, site.since = s.Owner, s.Troops, s.AsOf, s.Since
	return nil
}

func (w *World) ExportSite(id SiteID) (SiteState, bool) {
	s := w.sites[id]
	if s == nil {
		return SiteState{}, false
	}
	return SiteState{s.ID, s.Zone, s.Kind, s.Loc, s.Owner, s.Troops, s.asOf, s.since}, true
}

// ImportTeam adds a team with city time it has already banked.
func (w *World) ImportTeam(id TeamID, banked time.Duration) error {
	if err := w.AddTeam(id); err != nil {
		return err
	}
	if banked > 0 {
		w.held[id] = banked
	}
	return nil
}

// Banked is the weighted city time a team has earned from past holdings.
func (w *World) Banked(id TeamID) time.Duration { return w.held[id] }

func (w *World) ImportPlayer(now time.Time, id PlayerID, team TeamID, carry []Carried) error {
	if err := w.AddPlayer(now, id, team); err != nil {
		return err
	}
	for _, c := range carry {
		w.players[id].add(batch{c.Troops, c.Expires})
	}
	return nil
}

func (w *World) ExportCarry(id PlayerID) []Carried {
	out := []Carried{}
	if p := w.players[id]; p != nil {
		for _, b := range p.carry {
			out = append(out, Carried{b.n, b.expires})
		}
	}
	return out
}

func (w *World) ImportCrate(id CrateID, zone ZoneID, loc LatLng, claimed []PlayerID) error {
	z := w.zones[zone]
	if z == nil {
		return ErrUnknown
	}
	c := &Crate{ID: id, Zone: zone, Loc: loc, claimed: map[PlayerID]bool{}}
	for _, p := range claimed {
		c.claimed[p] = true
	}
	z.crates = append(z.crates, c)
	return nil
}
