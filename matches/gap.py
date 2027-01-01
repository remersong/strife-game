#!/usr/bin/env python3
"""Times coming back to a match after half a day, on the container alone. Usage: gap.py <its address>"""
import json, sys, time, urllib.request


def ask(path, body):
    r = urllib.request.Request(sys.argv[1] + path, json.dumps(body).encode(), {"Content-Type": "application/json"})
    with urllib.request.urlopen(r, timeout=120) as a:
        return json.load(a)


kept = ask("/make", {"code": "AAAAA", "ask": {"name": "Ada"}})
key = kept["body"]["key"]
for name in ("Bo", "Cy", "Di"):
    kept = ask("/join", {"kept": kept["kept"], "ask": {"name": name}})
play = lambda kept, **what: ask("/play", {"kept": kept, "key": key, "ask": what})
kept = play(kept["kept"], act="start", homes=[20, 55], hours=12)["kept"]
print(f"a match is {len(json.dumps(kept)) // 1024} KB")
started = time.time()
for _ in range(20):
    kept = play(kept)["kept"]
print(f"one look takes {(time.time() - started) / 20 * 1000:.0f} ms")
for hours in (1, 13):
    late = dict(kept, at=kept["at"] - hours * 3600_000)
    started = time.time()
    view = play(late)["body"]["view"]
    print(f"{hours} hours away takes {time.time() - started:.1f} s, over: {view['over']}, land taken: {sum(t['owner'] >= 0 for t in view['state']['tiles'])}")
