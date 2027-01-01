#!/usr/bin/env python3
"""Two players meet on one tile, on the container alone. Usage: fight.py <its address>"""
import json, sys, time, urllib.request


def ask(path, **body):
    r = urllib.request.Request(sys.argv[1] + path, json.dumps(body).encode(), {"Content-Type": "application/json"})
    with urllib.request.urlopen(r, timeout=30) as a:
        return json.load(a)


def that(ok, what):
    print("ok   " if ok else "FAIL ", what)
    if not ok:
        sys.exit(1)


a = ask("/make", code="AAAAA", ask={"name": "Ada"})
b = ask("/join", kept=a["kept"], ask={"name": "Bo"})
ada, bo = a["body"]["key"], b["body"]["key"]
kept = ask("/play", kept=b["kept"], key=ada, ask={"act": "start", "homes": [20, 55], "hours": 12})["kept"]


def look(key, **what):
    global kept
    r = ask("/play", kept=kept, key=key, ask=what)
    kept = r["kept"]
    return [p["army"] for p in r["body"]["view"]["state"]["people"]], r["body"]["ok"]


tile = next(i for i, t in enumerate(kept["state"]["tiles"]) if t["owner"] < 0 and t["troops"] == 150)
people = kept["state"]["people"]
people[0]["at"], people[0]["army"] = tile, 400
that(look(ada)[0][1] == 0, "she can't tell where he is")
people = kept["state"]["people"]
people[1]["at"], people[1]["army"] = tile, 100
look(ada)
time.sleep(5)
(hers, his), _ = look(ada)
that(365 < hers < 382 and 65 < his < 82, f"after five seconds she has {hers:.0f} and sees his {his:.0f}")
(mine, other), _ = look(bo)
that(abs(mine - his) < 6 and abs(other - hers) < 6, "he sees the same fight")
time.sleep(16)
(hers, his), _ = look(ada)
that(his == 0 and 290 < hers < 310, f"she overpowers him with {hers:.0f} left")
kept["state"]["drop"] = tile
had = look(ada)[0][0]
armies, ok = look(ada, act="take")
that(ok and abs(armies[0] - had - 200) < 1 and kept["state"]["drop"] == -1, "she picks up the troops that were left there")
that(not look(ada, act="take")[1], "but only once")
that(look(ada, act="attack", troops=250)[1] and kept["state"]["tiles"][tile]["owner"] == 0, "and can go on to take the tile")
