# Strife design

Marked **decided** when Rob has agreed, **proposed** when it is a working
default that can still change. Numbers live in `server/internal/rules/config.go`.

## Decided
- One world map from the start. Areas are switched on individually, and the
  first release is one small community.
- Choose the stack for the finished game, not for ease of writing.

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
- **Winning**: own the most cities when the round ends.
- **Safety**: public places only, closed 10pm to 7am, and no live player
  locations shown to anyone.

## Proposed stack
Unity 6.3 LTS with the Mapbox Unity SDK behind our own map interface; Go
server; Postgres with PostGIS; Redis; containers on Google Cloud; H3 hexagons
for zones.

## Open
- Should a team need to hold a city over time, rather than own it at the final
  minute? The last hour may otherwise decide everything.
- Can players see enemy garrisons from anywhere, only nearby, or never?
- Should small teams and solo players compete separately?
- How do sparse places work, where a zone has too few landmarks?
- Later: golden zones, landmark prestige, troop types, AR.

## What the simulator can and cannot say
Its players are greedy and never coordinate, save up for a final push, or hand
off troops. Use it to compare rule sets, not to predict real behavior.
