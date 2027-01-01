#!/usr/bin/env python3
"""Plays a little of a real match through the server. Usage: test.py <address> <key>
With "again" and a saved key after that, checks that a restart lost nothing."""
import json, sys, time, urllib.error, urllib.request

address, app = sys.argv[1:3]


def ask(path, body, key=None, door=app):
    r = urllib.request.Request(address + path, json.dumps(body).encode(), {"Content-Type": "application/json", "X-Strife-Key": door, "User-Agent": "strife-test", "Authorization": f"Bearer {key}"})
    try:
        with urllib.request.urlopen(r, timeout=30) as a:
            return a.status, json.load(a)
    except urllib.error.HTTPError as e:
        return e.code, json.loads(e.read() or b"{}")


def that(ok, what):
    print("ok   " if ok else "FAIL ", what)
    if not ok:
        sys.exit(1)


def do(key, **what):
    return ask("/match", what, key)[1]


if sys.argv[3:4] == ["again"]:
    view = do(sys.argv[4])["view"]
    that(view["started"] and sum(t["owner"] == 0 for t in view["state"]["tiles"]) >= 2, "a restart loses nothing")
    sys.exit()

that(ask("/matches", {"name": "Ada"}, door="wrong")[0] == 403, "strangers' apps are turned away")
that(ask("/matches", {"name": "<b>Ada</b>"})[0] == 400, "odd names are refused")
that(ask("/match", {}, "nonsense")[0] == 401, "a made up key opens nothing")
status, made = ask("/matches", {"name": "Ada"})
that(status == 200, "a match can be made")
ada = made["key"]
code = do(ada)["view"]["code"]
bo = ask(f"/matches/{code.lower()}/join", {"name": "Bo"})[1]["key"]
cy = ask(f"/matches/{code}/join", {"name": "Cy"})[1]["key"]
di = ask(f"/matches/{code}/join", {"name": "Di"})[1]["key"]
seats = lambda: [(s["name"], s["team"]) for s in do(ada)["view"]["seats"]]
that(seats() == [("Ada", 0), ("Bo", 1), ("Cy", 0), ("Di", 1)], "friends join with the code, and the teams fill evenly")
that(ask("/matches/ZZZZZ/join", {"name": "Di"})[0] == 404, "a wrong code finds nothing")
that(not do(bo, act="team", kind=0, team=1)["ok"], "only the host sorts the teams")
that(do(ada, act="team", kind=2, team=1)["ok"] and seats()[2] == ("Cy", 1), "the host moves someone across")
do(di, act="drop", kind=-1)
that(len(seats()) == 3 and ask("/match", {}, di)[0] == 401, "someone leaves before the start")
board = json.load(open(__file__.rsplit("/", 1)[0] + "/../client/Assets/Strife/Resources/practice.json"))["blocks"]
lake = next(i for i, b in enumerate(board) if b.get("name"))
homes = [20, 55]
that(lake not in homes and not do(ada, act="start", homes=[lake, 55], hours=12)["ok"] and not do(ada, act="start", homes=[3, 3], hours=12)["ok"], "a landmark is nobody's home, and nobody shares one")
that(not do(bo, act="start", homes=homes, hours=12)["ok"] and do(ada, act="start", homes=homes, hours=12)["ok"], "only the host can start it")
that(ask(f"/matches/{code}/join", {"name": "Di"})[0] == 409, "nobody joins after the start")

view = do(ada)["view"]
state = view["state"]
that(view["started"] and 43100 < view["ends"] - time.time() <= 43200, "it lasts twelve hours")
that([p["team"] for p in state["people"]] == [0, 1, 1] and state["people"][0]["name"] == "Ada", "she is first, her team is first")
that(all(state["tiles"][h]["makes"] == -1 for h in homes) and [state["tiles"][h]["home"] for h in homes] == [0, 1], "the homes are where the host put them, without a resource")
that(sum(t["makes"] >= 0 for t in state["tiles"]) == 30, "resources are dealt")
that(state["people"][0]["army"] == 0 and state["tiles"][homes[0]]["troops"] >= 1000, "the troops wait at home")
theirs = do(bo)["view"]["state"]
that(theirs["people"][0]["name"] == "Bo" and theirs["people"][0]["team"] == 0 and theirs["tiles"][homes[1]]["home"] == 0, "so is he, for himself")
that(all(p["x"] == p["y"] == 0 for p in state["people"][1:]), "nobody learns where others are")
that(all(p["at"] == -1 and p["army"] == 0 for p in state["people"][1:]), "least of all the rivals")

home = state["people"][0]["at"]
free = next(n for n in board[home]["next"] if state["tiles"][n]["owner"] < 0 and not board[n].get("city") and not board[n].get("name"))
apart = lambda i: (board[i]["lat"] - board[home]["lat"]) ** 2 * 1.45 + (board[i]["lng"] - board[home]["lng"]) ** 2
far = max(range(len(board)), key=apart)
that(do(ada, at=far)["ok"], "she can be anywhere when it starts")
that(not do(ada, at=home)["ok"], "but nobody jumps across the map after that")
that(not do(ada, at=free, act="attack", troops=50)["ok"], "nor acts where they are not")
ada, home, free, state = bo, homes[1], None, theirs  # he goes on from home
free = next(n for n in board[home]["next"] if state["tiles"][n]["owner"] < 0 and not board[n].get("city") and not board[n].get("name"))
bo = cy
that(do(ada, at=home, act="move", troops=400, tile=home)["ok"], "he picks his troops up at home")
that(do(ada, at=free)["ok"], "walking next door works")
that(not do(ada, at=free, act="build", kind=0)["ok"], "nothing is built on land that isn't hers")
that(not do(ada, at=free, act="attack", troops=-50)["ok"], "nobody attacks with less than nothing")
was = state["tiles"][free]["troops"]
state = do(ada, at=free, act="attack", troops=50)["view"]["state"]
that(abs(state["tiles"][free]["troops"] - was + 50) < .1, "she attacks, and fifty of them fall")
ok = [do(ada, at=t)["ok"] for t in [home, free] * 16]
that(not all(ok), "running back and forth is stopped")
deadline = time.time() + 120
while True:  # until she has had the time to walk back
    time.sleep(5)
    state = do(ada, at=free)["view"]["state"]
    if state["people"][0]["at"] == free:
        break
    that(time.time() < deadline, "she gets back")
that(abs(state["tiles"][free]["troops"] - was + 50) < .1, "resting costs her nothing")
state = do(ada, at=free, act="attack", troops=500)["view"]["state"]
that(state["tiles"][free]["owner"] == 0, "and the tile falls with its last defender")
that(not do(ada, at=free, act="take")["ok"] and state["drop"] == -1, "nothing lies ready to pick up in the first hour")
that(do(ada, at=free, act="move", troops=-5, tile=free)["ok"], "she leaves troops")
that(not do(ada, at=free, act="move", troops=9999, tile=free)["ok"], "but can't grab what isn't there")
that(any(n["tile"] == free and n["by"] == 0 for n in do(ada)["view"]["news"]), "her team hears of it")
that(not any(n["tile"] == free for n in do(made["key"])["view"]["news"]), "the rivals don't")
print("key", ada)
