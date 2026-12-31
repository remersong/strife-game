# Strife design

Marked **decided** when Rob has agreed, **proposed** when it is a working
default that can still change. Numbers live in `server/internal/rules/config.go`.

## Decided
- One world map from the start. Areas are switched on individually, and the
  first release is one small community.
- Choose the stack for the finished game, not for ease of writing.
- **Scoring**: a team earns points for every hour it holds a city, plus a bonus
  for each city it owns when the round ends. Closed hours do not count, so a
  capture just before closing earns nothing overnight.
- **Scouting**: everyone sees who owns what. Troop counts are visible only for
  your own sites or ones you are near (150 m for now).

## Proposed rules
- **Rounds** last 7 days. Territory, crates and carried troops all reset.
- **Zones** contain one city and several blocks, each a real landmark.
- **One troop type**, with no offense/defense split.
- **Attacking** subtracts: 80 against 50 leaves 30. Matching the garrison
  captures. A failed attack still wears the garrison down.
- **Production** is per block, not per player, and pauses at a cap.
- **Crates** give troops to several players, once each.
- **Carrying** replaces rallies: collect, walk, deposit or attack. Carried
  troops expire after 4 days. They can cross zones.
- **Sharing** troops happens in person, and does not extend their life.
- **Safety**: public places only, closed 10pm to 7am, and no live player
  locations shown to anyone.

## Proposed stack
Unity 6.3 LTS with the Mapbox Unity SDK behind our own map interface; Go
server; Postgres with PostGIS; Redis; containers on Google Cloud. The server
still uses H3 hexagons for zones; `server/cmd/zones` will replace them with
zones of about 0.75 km2 whose borders follow big streets, water, rail and park
edges, worked out automatically from OpenStreetMap.

## How the server works
- Servers hold no game state. An action locks the player and one site or crate,
  runs the rules engine, and commits, so any server can handle any player.
- Garrisons are a count and a timestamp; crates appear when someone looks. No
  timers run for places nobody is playing.
- Rounds belong to an area, so each community has its own week, time zone and
  standings. Carried troops do not cross between areas. (**proposed**)
- Crates land only at landmarks, so they never pull people somewhere unvetted.
- Only a player's latest position is stored, and it is never shown to others.
- Live updates never include troop counts.

## Before a public release
Real sign-in (Apple and Google), rate limits, stronger GPS spoofing checks,
leaving or removing people from teams, reviewed landmark data, account deletion.

## Open
- How does the final day stay exciting? City hours count triple then, but in
  simulation whoever leads going into it still wins about 94% of the time (96%
  at x1, 90% at x6). The leader is hard to dislodge, so points alone will not
  fix it.
- Should small teams and solo players compete separately?
- How do sparse places work, where a zone has too few landmarks?
- Later: golden zones, landmark prestige, troop types, AR.

## What the simulator can and cannot say
Its players are greedy and never coordinate, save up for a final push, or hand
off troops. They guess at garrisons they cannot see, and never scout on purpose. Use it to compare rule sets, not to predict real behavior.
